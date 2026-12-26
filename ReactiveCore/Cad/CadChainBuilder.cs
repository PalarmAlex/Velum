using System;
using System.Collections.Generic;
using System.Linq;
using ISIDA.Common;
using ISIDA.Psychic.Automatism;
using ISIDA.Sensors;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Результат ретроспективной сборки цепочки из учебной CAD-сессии (ТЗ CadOps R9).
  /// </summary>
  internal sealed class CadChainBuildResult
  {
    /// <summary>ID собранной цепочки (0 — цепочка не собрана).</summary>
    public int ChainId { get; set; }

    /// <summary>Число звеньев в собранной цепочке.</summary>
    public int LinkCount { get; set; }

    /// <summary>ID автоматизма-эхо, к которому прикреплена цепочка (0 — не прикреплена).</summary>
    public int AttachedAutomatizmId { get; set; }

    /// <summary>Цепочка прошла <c>ValidateChain</c> (гейт приёмки фазы E).</summary>
    public bool IsValid { get; set; }

    /// <summary>Замечания <c>ValidateChain</c> и предупреждения конструктора.</summary>
    public List<string> Issues { get; } = new List<string>();

    /// <summary>Пропущенные сегменты с причинами (R10: невалидное звено не создаётся).</summary>
    public List<string> Skipped { get; } = new List<string>();

    /// <summary>Ошибка сборки (пусто — сборка выполнена или не требовалась).</summary>
    public string Error { get; set; }

    /// <summary>
    /// Добавляет предупреждение конструктора (не влияет на <see cref="IsValid"/>:
    /// валидность определяется только <c>ValidateChain</c>).
    /// </summary>
    /// <param name="message">Текст предупреждения.</param>
    public void Warning(string message)
    {
      if (!string.IsNullOrWhiteSpace(message))
        Issues.Add(message);
    }
  }

  /// <summary>
  /// Ретроспективный конструктор цепочек (ТЗ CadOps R9/D15): по логу завершённой учебной
  /// сессии строит цепочку звеньев — сегменты самодостаточных дельт (D12) → рецепты дельт
  /// → <c>AddAutomatizmChain</c> + звенья → <c>ValidateChain</c>.
  /// </summary>
  /// <remarks>
  /// Конструктор — интеграция, а не разработка: <see cref="AutomatizmChainsSystem"/>
  /// реализован полностью, здесь только обвязка. Звено цепочки = валидированный
  /// <see cref="CadReplayPlanner.BuildPlan"/> слайса сегмента (R10): сегмент, чей план
  /// реплея не строится, пропускается с фиксацией причины.
  /// <para>
  /// Прогон-верификация перед штатным запуском не требуется (R9/Q5): <c>ChainUsefulness</c>
  /// стартует с 0, первый реплей даёт вердикт и обновляет звено штатным контуром (R12).
  /// </para>
  /// <para>
  /// Системы движка принимаются параметрами (не через <c>*.Instance</c> внутри логики):
  /// конструктор вызывается из хоста записи сессии в момент остановки.
  /// </para>
  /// <para>
  /// Цепочка прикреплена к CAD-эхо автоматизму, созданному движком на пульсе обучения
  /// (через <c>GetMotorsAutomatizmListFromTreeId</c> по вербальному узлу + CAD-рецепту).
  /// Сдвиг-автоматизмы для сегментов не создаются — они не участвуют в исполнении.
  /// </para>
  /// </remarks>
  internal sealed class CadChainBuilder
  {
    /// <summary>Операция создания эскиза (для описания звена).</summary>
    private const string OpSketchCreate = CadChainSegmentationRules.OpSketchCreate;

    /// <summary>
    /// Собирает цепочку по логу учебной сессии. Повторный вызов на той же сессии создаёт
    /// новую цепочку (образы дедуплицируются <see cref="ActionsImagesSystem"/>), поэтому
    /// вызывается один раз за остановку сессии — из хоста записи.
    /// </summary>
    /// <param name="logPath">Путь к JSONL-логу сессии.</param>
    /// <param name="channel">CadOps-канал (<see cref="SensorySystem.CadOpsChannel"/>) — источник фраз сегментов.</param>
    /// <param name="lastCadStepRecipeImageId">
    /// ID CAD-рецепта, переданного в <c>ApplyMultipleInfluenceActions</c> на пульсе обучения.
    /// Используется для поиска CAD-эхо автоматизма, созданного движком.
    /// </param>
    /// <returns>Результат сборки; при недоступности движка — с заполненной <see cref="CadChainBuildResult.Error"/>.</returns>
    internal CadChainBuildResult BuildFromSession(string logPath, VerbalSensorChannel channel, int lastCadStepRecipeImageId = 0)
    {
      var result = new CadChainBuildResult();

      if (string.IsNullOrEmpty(logPath))
      {
        result.Error = "лог сессии не задан";
        return result;
      }

      if (AppGlobalState.EvolutionStage < 2)
      {
        result.Error = "стадия эволюции < 2 — цепочки автоматизмов недоступны";
        return result;
      }

      if (!AutomatizmSystem.IsInitialized || !AutomatizmChainsSystem.IsInitialized
          || !ActionsImagesSystem.IsInitialized)
      {
        result.Error = "системы автоматизмов не инициализированы";
        return result;
      }

      CadParseResult parsed = CadLogParser.ParseFile(logPath);
      if (parsed == null || parsed.Header == null)
      {
        result.Error = "лог сессии не читается";
        return result;
      }

      string sessionId = parsed.Header.SessionId ?? string.Empty;
      List<CadChainSegment> segments = CadChainSegmentationRules.Split(parsed.Operations);
      if (segments.Count == 0)
      {
        result.Error = "в сессии нет операций — цепочка не собрана";
        return result;
      }

      var links = new List<AutomatizmChainsSystem.ChainLink>();
      int linkNumber = 0;

      foreach (CadChainSegment segment in segments)
      {
        string reason;
        if (!CadChainSegmentationRules.IsSelfContained(segment, out reason))
        {
          result.Skipped.Add("сегмент [" + segment.SeqFrom + ".." + segment.SeqTo + "]: " + reason);
          continue;
        }

        // R10: звено = валидированный план реплея слайса; невалидный сегмент не создаётся.
        CadReplayPlan plan = CadReplayPlanner.BuildPlan(
            CadChainSegmentationRules.Slice(parsed, segment));
        if (!plan.CanReplay)
        {
          string why = plan.Errors.Count > 0 ? plan.Errors[0] : "план реплея пуст";
          result.Skipped.Add("сегмент [" + segment.SeqFrom + ".." + segment.SeqTo + "]: " + why);
          continue;
        }

        int deltaImageId = CreateDeltaImage(sessionId, segment, plan.Pattern);
        if (deltaImageId <= 0)
        {
          result.Skipped.Add("сегмент [" + segment.SeqFrom + ".." + segment.SeqTo + "]: образ дельты не создан");
          continue;
        }

        linkNumber++;
        links.Add(new AutomatizmChainsSystem.ChainLink
        {
          ActionsImageId = deltaImageId,
          Description = DescribeSegment(segment, linkNumber)
        });
      }

      if (links.Count == 0)
      {
        result.Error = "нет самодостаточных сегментов — цепочка не собрана";
        return result;
      }

      // Находим CAD-эхо автоматизм, созданный движком на пульсе обучения.
      // Он имеет ActionsImageID == lastCadStepRecipeImageId и BranchID == вербальный узел.
      int cadEchoAutomatizmId = 0;
      if (lastCadStepRecipeImageId > 0 && AutomatizmSystem.IsInitialized)
      {
        cadEchoAutomatizmId = FindCadEchoAutomatizm(lastCadStepRecipeImageId);
      }

      // Последнее звено — конечное (SuccessNextLink/FailureNextLink = 0): иначе
      // ValidateChain забракует цепочку как бесконечный цикл.
      int chainStartAutomatizmId = cadEchoAutomatizmId > 0 ? cadEchoAutomatizmId : 0;
      var created = AutomatizmChainsSystem.Instance.AddAutomatizmChain(
          BuildChainName(sessionId),
          "Ретроспективная цепочка CadOps-сессии " + sessionId,
          links,
          treeNodeId: 0,
          startAutomatizmId: chainStartAutomatizmId);

      result.ChainId = created.ChainId;
      result.LinkCount = links.Count;
      result.AttachedAutomatizmId = cadEchoAutomatizmId;
      result.Issues.AddRange(created.Warnings ?? new string[0]);

      // AddAutomatizmChain со списком звеньев не связывает их последовательно
      // (SuccessNextLink остаётся 0 — каждое звено «конечное»), поэтому линейность
      // проставляется отдельным проходом: успех ведёт к следующему звену (R12, фаза F).
      LinkSequentialLinks(created.ChainId);

      var (isValid, issues) = AutomatizmChainsSystem.Instance.ValidateChain(created.ChainId);
      result.IsValid = isValid;
      result.Issues.AddRange(issues ?? new string[0]);

      // Прикрепляем цепочку к CAD-эхо автоматизму, если найден.
      if (cadEchoAutomatizmId > 0)
      {
        AutomatizmSystem.Instance.AttachChainToAutomatizm(cadEchoAutomatizmId, created.ChainId);
      }

      // Данные сессии фиксируются на диске сразу: сохранение цепочек/автоматизмов/образов
      // в движке привязано только к Dispose контекста, а выгрузка при закрытии SolidWorks
      // не гарантирована — без этого шага собранная цепочка жила бы одну сессию
      // (живой прогон 2026-12-17: файлы не обновились, цепочка пропала).
      PersistCreatedData(created.ChainId, result, channel);

      Logger.Info("CadChainBuilder: цепочка " + created.ChainId + " — звеньев " + links.Count
          + ", прикреплена к автоматизму " + cadEchoAutomatizmId
          + ", валидна=" + isValid
          + ", пропущено сегментов " + result.Skipped.Count);

      return result;
    }

    /// <summary>
    /// Находит CAD-эхо автоматизм по ID CAD-рецепта.
    /// CAD-эхо — автоматизм, созданный движком на пульсе обучения,
    /// у которого ActionsImageID == recipeImageId.
    /// </summary>
    /// <param name="recipeImageId">ID CAD-рецепта (LastAppliedCadStepRecipeImageId).</param>
    /// <returns>ID автоматизма; 0 — не найден.</returns>
    private static int FindCadEchoAutomatizm(int recipeImageId)
    {
      if (!AutomatizmSystem.IsInitialized)
        return 0;

      try
      {
        var allAutomatizms = AutomatizmSystem.Instance.GetAllAutomatizms();
        return allAutomatizms
            .FirstOrDefault(a => a.ActionsImageID == recipeImageId)?.ID ?? 0;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadChainBuilder: поиск CAD-эхо — " + ex.Message);
        return 0;
      }
    }

    /// <summary>
    /// Сохраняет созданные данные (канал, цепочки, автоматизмы, образы) на диск.
    /// </summary>
    /// <param name="chainId">ID созданной цепочки (для сообщения в логе).</param>
    /// <param name="result">Результат сборки — сюда попадают предупреждения о неудачной записи.</param>
    /// <param name="channel">CadOps-канал сессии (деревья слов/фраз и песочницы).</param>
    /// <remarks>
    /// Порядок соответствует выгрузке движка: канал (фразы, на которые ссылаются звенья) →
    /// цепочки → автоматизмы → образы. Отказ записи не считается сбоем сборки — цепочка
    /// остаётся валидной в памяти, а причина уходит в лог и в <see cref="CadChainBuildResult.Issues"/>.
    /// </remarks>
    private static void PersistCreatedData(int chainId, CadChainBuildResult result, VerbalSensorChannel channel)
    {
      try
      {
        // Канал — первым: цепочка и сдвиг-автоматизмы хранят фразы по ID, и без записи
        // дерева фраз эти ID после перезапуска хоста указывают в пустоту.
        channel?.Save();

        var chains = AutomatizmChainsSystem.Instance.SaveAutomatizmChains();
        if (!chains.Success)
          result.Warning("цепочки не сохранены: " + chains.ErrorMessage);

        var automatizms = AutomatizmSystem.Instance.SaveAutomatizm();
        if (!automatizms.Success)
          result.Warning("автоматизмы не сохранены: " + automatizms.ErrorMessage);

        var images = ActionsImagesSystem.Instance.SaveAllActionsImages();
        if (!images.Success)
          result.Warning("образы не сохранены: " + images.ErrorMessage);

        if (chains.Success && automatizms.Success && images.Success)
          Logger.Info("CadChainBuilder: цепочка " + chainId + " сохранена на диск");
      }
      catch (Exception ex)
      {
        result.Warning("сохранение данных цепочки " + chainId + " — " + ex.Message);
        Logger.Warning("CadChainBuilder: сохранение данных — " + ex.Message);
      }
    }

    /// <summary>
    /// Проставляет линейные связи «успех → следующее звено» в созданной цепочке.
    /// </summary>
    /// <param name="chainId">ID цепочки.</param>
    /// <remarks>
    /// Порядок звеньев берётся из <c>GetChainLinks</c> (IDs назначает движок), поэтому
    /// нумерация не угадывается. Последнее звено остаётся конечным — иначе <c>ValidateChain</c>
    /// забракует цепочку как бесконечный цикл.
    /// </remarks>
    private static void LinkSequentialLinks(int chainId)
    {
      try
      {
        List<AutomatizmChainsSystem.ChainLink> stored =
            AutomatizmChainsSystem.Instance.GetChainLinks(chainId);

        for (int i = 0; i < stored.Count - 1; i++)
        {
          AutomatizmChainsSystem.ChainLink current = stored[i];
          int nextId = stored[i + 1].ID;

          var (success, warnings) = AutomatizmChainsSystem.Instance.UpdateChainLink(
              chainId,
              current.ID,
              current.ActionsImageId,
              nextId,
              0,
              current.Description,
              current.ChainUsefulness);

          if (!success)
            Logger.Warning("CadChainBuilder: связь звена " + current.ID + " не проставлена");

          if (warnings != null && warnings.Length > 0)
            Logger.Warning("CadChainBuilder: звено " + current.ID + " — " + string.Join("; ", warnings));
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("CadChainBuilder: линейные связи — " + ex.Message);
      }
    }

    /// <summary>
    /// Создаёт образ звена — рецепт дельты сегмента (ТЗ CadOps R10: <c>Params</c> =
    /// <c>session_id</c>, <c>token_sequence</c>, <c>seq_from</c>, <c>seq_to</c>,
    /// <c>fingerprint_after</c>). Дедупликация — на стороне движка.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="segment">Сегмент-дельта.</param>
    /// <param name="pattern">Токен-последовательность сегмента.</param>
    /// <returns>ID образа; 0 — образ не создан.</returns>
    private static int CreateDeltaImage(string sessionId, CadChainSegment segment, string pattern)
    {
      try
      {
        string fingerprint = CadChainSegmentationRules.ResolveLastFingerprint(segment);
        var created = ActionsImagesSystem.Instance.CreateDeltaRecipeImage(
            sessionId,
            pattern,
            fingerprint,
            segment.SeqFrom,
            segment.SeqTo,
            checkUnicum: true);

        return created.Id;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadChainBuilder: образ дельты — " + ex.Message);
        return 0;
      }
    }

    /// <summary>
    /// Резолвит фразу сегмента в дереве <c>CadOpPhrases</c> (порядок вызова R8:
    /// <c>ResolvePrimaryIds</c> → <c>ProcessPhrase</c> → <c>phraseId</c>).
    /// </summary>
    /// <param name="channel">CadOps-канал; <c>null</c> — фраза не резолвится.</param>
    /// <param name="segment">Сегмент-дельта.</param>
    /// <returns>ID узла фразы; 0 — фраза не собрана.</returns>
    private static int ResolvePhraseId(VerbalSensorChannel channel, CadChainSegment segment)
    {
      if (channel == null)
        return 0;

      try
      {
        var tokens = new List<string>();
        foreach (CadLogRecord record in segment.Records)
          tokens.AddRange(CadLogTokenizer.Tokenize(record));

        if (tokens.Count == 0)
          return 0;

        bool originalMode = channel.AuthoritativeMode;
        try
        {
          channel.AuthoritativeMode = true;
          return CadOpsTokenBridge.PushTokens(channel, tokens);
        }
        finally
        {
          channel.AuthoritativeMode = originalMode;
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("CadChainBuilder: резолв фразы сегмента — " + ex.Message);
        return 0;
      }
    }

    /// <summary>
    /// Имя цепочки: сессия и число звеньев — по нему цепочку видно в отладке движка.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <returns>Имя цепочки.</returns>
    private static string BuildChainName(string sessionId)
    {
      return "CadOps " + (string.IsNullOrEmpty(sessionId) ? "сессия" : sessionId);
    }

    /// <summary>
    /// Описание звена: номер, границы <c>seq</c> и вид первой операции.
    /// </summary>
    /// <param name="segment">Сегмент-дельта.</param>
    /// <param name="linkNumber">Порядковый номер звена.</param>
    /// <returns>Описание звена.</returns>
    private static string DescribeSegment(CadChainSegment segment, int linkNumber)
    {
      string op = segment.Records.Count > 0 ? segment.Records[0].Op : "?";
      bool isSketch = string.Equals(op, OpSketchCreate, StringComparison.Ordinal);

      return "Звено " + linkNumber + ": [" + segment.SeqFrom + ".." + segment.SeqTo + "] "
          + (isSketch ? "эскиз" : "фича");
    }
  }
}