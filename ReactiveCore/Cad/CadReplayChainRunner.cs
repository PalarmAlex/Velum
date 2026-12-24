using System;
using System.Collections.Generic;
using ISIDA.Actions;
using ISIDA.Common;
using ISIDA.Psychic;
using ISIDA.Psychic.Automatism;
using Velum.Configuration;
using Velum.ReactiveCore.Export;
using Velum.SolidHomeostasis;
using SolidWorks.Interop.sldworks;
using Xarial.XCad.SolidWorks;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Исполнение звена CadOps-цепочки в Velum (фаза F ТЗ CadOps, R10/R12/R14): принимает моторное
  /// действие-носитель с <c>Params</c> звена (<c>session_id</c>, <c>seq_from</c>, <c>seq_to</c>,
  /// <c>fingerprint_after</c>), исполняет слайс в SolidWorks и возвращает вердикт звену цепочки
  /// (<see cref="AutomatismResultTracker.NotifyMotorCompletedWithAssessment"/>).
  /// </summary>
  /// <remarks>
  /// Движок о CAD не знает: он лишь переносит <c>Params</c> образа звена в активное действие
  /// (<c>ApplyAction(..., imageParams)</c>), а здесь слайс разбирается и реплеится.
  /// <para>
  /// Состояние сессии реплея — статическое: документ агента живёт между звеньями (звено N
  /// продолжает состояние звена N−1, R7/R10) и закрывается при переходе к другой сессии
  /// (<see cref="CloseChainDocument"/>) — документ-реплей помечен заголовком
  /// <c>velum_replay_&lt;sessionId&gt;</c>, чтобы хост записи не принимал его за сессию оператора (R14).
  /// </para>
  /// <para>
  /// COM SolidWorks вызывается только в UI-потоке SolidWorks
  /// (<see cref="VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread"/>).
  /// </para>
  /// </remarks>
  internal static class CadReplayChainRunner
  {
    /// <summary>Движок реплея текущей сессии цепочки (<c>null</c> — сессии нет).</summary>
    private static CadReplayEngine _engine;

    /// <summary>Идентификатор сессии текущего документа-реплея.</summary>
    private static string _currentSessionId = string.Empty;

    /// <summary>
    /// Ключи уже исполненных звеньев (<c>actionId|activationPulse|seqFrom</c>): защита от повторного
    /// реплея, пока действие не убрано из активных (мотор ещё не закрыт <c>NotifyMotorCompleted</c>).
    /// </summary>
    private static readonly HashSet<string> _dispatchedLinks = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Идёт ли сейчас исполнение цепочки (открыт документ-реплей).</summary>
    internal static bool IsChainRunning
    {
      get { return _engine != null; }
    }

    /// <summary>Идентификатор сессии текущего документа-реплея (пусто — документа нет).</summary>
    internal static string CurrentSessionId
    {
      get { return _currentSessionId; }
    }

    /// <summary>
    /// Режим «Cad-обучение» (флажок на панели задач). Включён — звено в активном документе
    /// оператора исполняется полностью: создаётся новый эскиз (с уникальным именем) и признак,
    /// поэтому автоматизм работает и на пустом дереве построения. Выключен — как раньше:
    /// шаги создания эскиза пропускаются, профилем служит последний свободный эскиз дерева.
    /// </summary>
    internal static bool CadTrainingMode { get; set; }

    /// <summary>
    /// Пытается исполнить моторное действие как звено CadOps-цепочки.
    /// </summary>
    /// <param name="action">Активное моторное действие движка (с <c>Params</c> образа звена).</param>
    /// <returns>
    /// <c>true</c> — действие обработано как звено цепочки (реплей исполнен либо зафиксирован пропуск);
    /// <c>false</c> — действие не является звеном CadOps, вызывающему стоит обработать его штатно.
    /// </returns>
    internal static bool TryRunLink(AdaptiveActionsSystem.AdaptiveAction action)
    {
      if (action == null)
        return false;

      string sessionId;
      int seqFrom;
      int seqTo;
      string fingerprintAfter;

      if (!CadOpsLinkContract.TryResolve(action.Params, out sessionId, out seqFrom, out seqTo, out fingerprintAfter))
        return false;

      string linkKey = action.Id + "|" + action.ActivationPulse + "|" + seqFrom;
      if (_dispatchedLinks.Contains(linkKey))
      {
        Logger.Info("CadOps-звено: повторный диспатч пропущен (" + linkKey + ")");
        return true;
      }

      _dispatchedLinks.Add(linkKey);

      Logger.Info("CadOps-звено: запуск слайса [" + seqFrom + ".." + seqTo + "] сессии " + sessionId);

      CadReplayOutcome outcome = RunSliceOnUiThread(sessionId, seqFrom, seqTo);

      ReportAssessment(action, outcome);

      return true;
    }

    /// <summary>
    /// Исполняет слайс звена в UI-потоке SolidWorks.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии звена.</param>
    /// <param name="seqFrom">Первая операция слайса (включительно).</param>
    /// <param name="seqTo">Последняя операция слайса (включительно).</param>
    /// <returns>Результат реплея звена; при недоступности SolidWorks/лога — сбойный вердикт.</returns>
    private static CadReplayOutcome RunSliceOnUiThread(string sessionId, int seqFrom, int seqTo)
    {
      CadReplayOutcome outcome = null;

      try
      {
        VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread(() =>
        {
          outcome = RunSlice(sessionId, seqFrom, seqTo);
        });
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-звено: реплей звена — " + ex.Message);
      }

      if (outcome == null)
      {
        outcome = new CadReplayOutcome
        {
          SessionId = sessionId ?? string.Empty,
          Verdict = CadReplayVerdict.ReplayException
        };
        outcome.Errors.Add("реплей звена не выполнен: задача UI-потока не отработала");
      }

      return outcome;
    }

    /// <summary>
    /// Реплей слайса в UI-потоке: разбор лога сессии, резолв шаблона, запуск слайса в общем документе.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии звена.</param>
    /// <param name="seqFrom">Первая операция слайса.</param>
    /// <param name="seqTo">Последняя операция слайса.</param>
    /// <returns>Результат реплея звена.</returns>
    private static CadReplayOutcome RunSlice(string sessionId, int seqFrom, int seqTo)
    {
      string logPath = CadSessionLogRules.ResolvePath(VelumAppConfig.BaseDataPath, sessionId);

      if (!VelumPathExists.FileExists(logPath))
      {
        var missing = FailedOutcome(sessionId, "лог сессии не найден: " + logPath);
        return missing;
      }

      CadParseResult parsed = CadLogParser.ParseFile(logPath);
      if (parsed == null || parsed.Header == null)
      {
        var broken = FailedOutcome(sessionId, "лог сессии не читается: " + logPath);
        return broken;
      }

      // Живой сдвиг стадии 3 (не звено цепочки) исполняется в активном документе оператора:
      // оператор нарисовал эскиз и нажал «Отправить» — агент достраивает выученный шаг в том же
      // окне. Звено цепочки (фаза E/F) по-прежнему реплеится в отдельном документе агента.
      SldWorks sw = TryGetSolidWorks();
      if (sw == null)
      {
        var noSw = FailedOutcome(sessionId, "SolidWorks недоступен");
        return noSw;
      }

      ModelDoc2 activeDoc = sw.IActiveDoc2 as ModelDoc2;
      if (CadActiveDocumentReplayRules.ShouldReplayInActiveDocument(
              IsChainExecutionActive(),
              activeDoc is PartDoc,
              activeDoc != null ? activeDoc.GetTitle() : null))
      {
        Logger.Info("CadOps-звено: исполнение в активном документе оператора [" + seqFrom + ".." + seqTo + "]");
        var activeEngine = new CadReplayEngine(
            sw,
            null,
            CadReplayResultsLog.ResolvePath(VelumAppConfig.BaseDataPath))
        {
          SessionId = sessionId
        };
        return activeEngine.ReplaySliceInActiveDocument(parsed, seqFrom, seqTo, CadTrainingMode);
      }

      // Заголовок сессии хранит путь активной детали оператора; у несохранённой детали он пуст.
      // Тогда реплей создаёт документ из дефолтного шаблона детали SolidWorks (E189).
      string template;
      string templateSource;
      string templateReason;
      if (!CadReplayTemplateRules.TryResolve(
          parsed.Header.Template, ResolveDefaultPartTemplate(), out template, out templateSource, out templateReason))
      {
        var noTemplate = FailedOutcome(sessionId, "шаблон сессии недоступен: " + templateReason);
        return noTemplate;
      }

      if (!VelumPathExists.FileExists(template))
      {
        var missingTemplate = FailedOutcome(sessionId, "шаблон сессии недоступен: " + template
            + " (source=" + templateSource + ")");
        return missingTemplate;
      }

      Logger.Info("CadOps-звено: шаблон сессии — source=" + templateSource + ", path=" + template);

      CadReplayEngine engine = EnsureEngine(sessionId, template);
      if (engine == null)
      {
        var noSw = FailedOutcome(sessionId, "SolidWorks недоступен");
        return noSw;
      }

      return engine.ReplaySlice(parsed, seqFrom, seqTo);
    }

    /// <summary>
    /// Возвращает движок реплея текущей сессии; при смене сессии закрывает документ предыдущей.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии звена.</param>
    /// <param name="template">Полный путь к шаблону детали.</param>
    /// <returns>Движок реплея либо <c>null</c>, если SolidWorks недоступен.</returns>
    private static CadReplayEngine EnsureEngine(string sessionId, string template)
    {
      if (_engine != null && string.Equals(_currentSessionId, sessionId, StringComparison.Ordinal))
        return _engine;

      // Новая сессия — документ-реплей предыдущей цепочки больше не нужен (R10: закрывается
      // после завершения цепочки; здесь — при переходе к другой сессии).
      CloseChainDocument();

      SldWorks sw = TryGetSolidWorks();
      if (sw == null)
        return null;

      string resultsLogPath = CadReplayResultsLog.ResolvePath(VelumAppConfig.BaseDataPath);

      _engine = new CadReplayEngine(sw, template, resultsLogPath)
      {
        SessionId = sessionId
      };

      _currentSessionId = sessionId;
      return _engine;
    }

    /// <summary>
    /// Закрывает документ-реплей текущей цепочки (без сохранения) и сбрасывает состояние.
    /// </summary>
    internal static void CloseChainDocument()
    {
      CadReplayEngine engine = _engine;
      _engine = null;
      _currentSessionId = string.Empty;
      _dispatchedLinks.Clear();

      if (engine == null)
        return;

      try
      {
        VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread(engine.CloseChainDocument);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-звено: закрытие документа цепочки — " + ex.Message);
      }
    }

    /// <summary>
    /// Сообщает движку вердикт звена (<c>ok</c> → +1, <c>fingerprint_mismatch</c> → −1,
    /// сбой исполнения → 0) и закрывает моторное действие.
    /// </summary>
    /// <param name="action">Действие-носитель звена.</param>
    /// <param name="outcome">Результат реплея звена.</param>
    private static void ReportAssessment(AdaptiveActionsSystem.AdaptiveAction action, CadReplayOutcome outcome)
    {
      int assessment = CadReplayOutcome.ToAssessment(outcome.Verdict);

      try
      {
        if (AutomatismResultTracker.IsInitialized)
        {
          bool applied = AutomatismResultTracker.Instance.NotifyMotorCompletedWithAssessment(
              ResolveStartAutomatizmId(), assessment);

          Logger.Info("CadOps-звено: вердикт=" + CadReplayOutcome.VerdictToString(outcome.Verdict)
              + ", оценка=" + assessment + ", применена=" + applied);
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-звено: вердикт не передан — " + ex.Message);
      }

      try
      {
        if (AdaptiveActionsSystem.IsInitialized)
          AdaptiveActionsSystem.Instance.NotifyMotorCompleted(action.Id,
              outcome.Verdict != CadReplayVerdict.Ok && outcome.Verdict != CadReplayVerdict.AlreadyBuilt);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-звено: мотор не закрыт — " + ex.Message);
      }
    }

    /// <summary>
    /// Резолвит ID стартового автоматизма активной цепочки: вердикт звена адресован именно ему
    /// (<c>TryApplyChainAssessment</c> сверяет ID). 0 — применить к текущему звену без сверки.
    /// </summary>
    /// <returns>ID стартового автоматизма либо 0.</returns>
    private static int ResolveStartAutomatizmId()
    {
      try
      {
        if (!AutomatismExecutionService.IsInitialized)
          return 0;

        int chainId = AutomatismExecutionService.Instance.GetActiveAutomatizmChainId();
        if (chainId <= 0 || !AutomatizmChainsSystem.IsInitialized)
          return 0;

        var chain = AutomatizmChainsSystem.Instance.GetChain(chainId);
        return chain != null ? chain.StartAutomatizmId : 0;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-звено: резолв стартового автоматизма — " + ex.Message);
        return 0;
      }
    }

    /// <summary>
    /// Активна ли цепочка автоматизмов (фаза E/F): её звенья реплеятся в документе агента,
    /// а не в активном документе оператора.
    /// </summary>
    /// <returns><c>true</c>, если сейчас исполняется звено цепочки автоматизмов.</returns>
    private static bool IsChainExecutionActive()
    {
      try
      {
        if (!AutomatismExecutionService.IsInitialized)
          return false;

        return AutomatismExecutionService.Instance.GetActiveAutomatizmChainId() > 0;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-звено: проверка активной цепочки — " + ex.Message);
        return false;
      }
    }

    /// <summary>Собирает результат со сбойным вердиктом и одной ошибкой.</summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="error">Текст ошибки.</param>
    /// <returns>Результат реплея звена.</returns>
    private static CadReplayOutcome FailedOutcome(string sessionId, string error)
    {
      var outcome = new CadReplayOutcome
      {
        SessionId = sessionId ?? string.Empty,
        Verdict = CadReplayVerdict.SwError
      };

      outcome.Errors.Add(error);
      Logger.Warning("CadOps-звено: " + error);
      return outcome;
    }

    /// <summary>
    /// Дефолтный шаблон детали SolidWorks (путь к <c>.prtdot</c>) — фолбэк шаблона, когда в
    /// заголовке лога сессии путь не записан (старые сессии и несохранённая деталь оператора).
    /// </summary>
    /// <returns>Полный путь к шаблону либо пустая строка.</returns>
    private static string ResolveDefaultPartTemplate()
    {
      try
      {
        SldWorks sw = TryGetSolidWorks();
        if (sw == null)
          return string.Empty;

        string path = sw.GetUserPreferenceStringValue(
            (int)SolidWorks.Interop.swconst.swUserPreferenceStringValue_e.swDefaultTemplatePart);
        return string.IsNullOrEmpty(path) ? string.Empty : path.Trim();
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-звено: дефолтный шаблон детали недоступен — " + ex.Message);
        return string.Empty;
      }
    }

    /// <summary>COM-объект SolidWorks процесса надстройки (<c>null</c>, если связи нет).</summary>
    /// <returns>Объект SolidWorks либо <c>null</c>.</returns>
    private static SldWorks TryGetSolidWorks()
    {
      ISwApplication application = VelumSolidEnvironmentBridge.TryGetSolidWorksApplication();
      return application == null ? null : application.Sw as SldWorks;
    }
  }
}