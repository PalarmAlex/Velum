using System;
using System.Collections.Generic;
using System.Windows.Forms;
using ISIDA.Common;
using ISIDA.Psychic.Automatism;
using ISIDA.Reflexes;
using ISIDA.Sensors;
using SolidWorks.Interop.sldworks;
using Velum.Configuration;
using Velum.ReactiveCore;
using Velum.SolidHomeostasis;
using Xarial.XCad.SolidWorks;

namespace Velum.UI.Cad
{
  /// <summary>
  /// Хост записи живой Cad-сессии (Слой 2 ТЗ <c>velum_tz_cadops_replay.md</c>):
  /// по клику «CadLog» на панели задач начинает/останавливает сессию и держит
  /// такт съёма, пока сессия идёт.
  /// </summary>
  /// <remarks>
  /// COM SolidWorks вызывается только в UI-потоке SolidWorks
  /// (<see cref="VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread"/>); подписки на события
  /// детали навешивает <see cref="CadSessionCapture"/>, а съём выполняется тактом таймера
  /// панели задач — обработчики событий SolidWorks приходят из чужого потока и COM-документ
  /// в этом потоке читать нельзя.
  /// <para>
  /// Состояние — статическое: сессия записи принадлежит процессу, а не кнопке; повторный
  /// вызов <see cref="Toggle"/> останавливает текущую сессию и сообщает её итог.
  /// </para>
  /// <para>
  /// С ревизии 6.5 (фаза B ТЗ CadOps): при остановке сессии токены CadOps-сессии вводятся
  /// в канал движка (<see cref="CadOpsTokenBridge"/>) при разрешённой записи
  /// (<see cref="IsCadCaptureAllowed"/>, R4/R6/Q9) — дерево токенов и паттернов <c>CadOpPhrases</c>
  /// строится вживую, а по распознанному узлу создаётся CAD-образ восприятия с <c>ChannelId = CadOps</c>.
  /// </para>
  /// </remarks>
  internal static class VelumCadSessionCaptureHost
  {
    /// <summary>Период такта съёма, мс.</summary>
    private const int TickIntervalMs = 1000;

    /// <summary>Порог таймаута неактивности сессии, тактов (терминатор R7). ~60 с при такте 1 с.</summary>
    private const int InactivityTimeoutTicks = 60;

    /// <summary>Режим агента, записываемый в заголовок сессии.</summary>
    private const string AgentMode = "pulse-on";

    /// <summary>
    /// Минимальная стадия эволюции, с которой ведётся запись CadOps-сессий. На более ранних
    /// стадиях CAD-канал не обучается (см. <c>CadChainBuilder</c> — цепочки автоматизмов тоже
    /// с этой же стадии), поэтому флажок «Авторитарная запись» работает только для вербального
    /// и командного каналов и сессию не начинает.
    /// </summary>
    private const int MinCadTeachingStage = 2;

    /// <summary>
    /// Разрешена ли запись CAD-сессии сейчас.
    /// </summary>
    /// <remarks>
    /// Со стадии <see cref="MinCadTeachingStage"/> запись авторитарна сама по себе: сама стадия 2
    /// означает авторитарную запись, поэтому сессия идёт без флажка «Авторитарная запись».
    /// Флажок с этой стадии нужен только для обхода песочницы вербального и командного каналов
    /// (новые слова и фразы попадают в каналы сразу, а не после повторного распознавания)
    /// и на запись CadOps-сессий больше не влияет.
    /// </remarks>
    /// <returns><c>true</c> — запись CAD-сессий разрешена.</returns>
    private static bool IsCadCaptureAllowed()
    {
      return AppGlobalState.EvolutionStage >= MinCadTeachingStage;
    }

    /// <summary>Текущая сессия записи (<c>null</c> — сессия не идёт).</summary>
    private static CadSessionCapture _capture;

    /// <summary>Таймер такта съёма (UI-поток панели задач).</summary>
    private static Timer _tickTimer;

    /// <summary>Число тактов без новых операций (таймаут неактивности, терминатор R7).</summary>
    private static int _idleTicks;

    /// <summary>Число операций на предыдущем такте (для детекта новых операций и сброса таймаута).</summary>
    private static int _lastOperationCount;

    /// <summary>
    /// Была ли запись CAD-сессии разрешена на момент её старта (<see cref="IsCadCaptureAllowed"/>).
    /// Условие <em>разрешения записи</em> фиксируется при старте: понижение стадии эволюции во
    /// время сессии не должно блокировать ввод уже записанных токенов в канал движка.
    /// </summary>
    private static bool _teachingEnabledAtStart;

    /// <summary>Идёт ли сейчас запись сессии.</summary>
    internal static bool IsRunning
    {
      get { return _capture != null; }
    }

    /// <summary>
    /// Синхронизирует запись сессии с разрешением на запись (<see cref="IsCadCaptureAllowed"/>:
    /// со стадии <see cref="MinCadTeachingStage"/> запись авторитарна сама по себе, флажок
    /// «Авторитарная запись» на неё не влияет). Разрешение есть и сессии нет — начинает запись
    /// на потоке UI SolidWorks (без диалога, если SolidWorks или активная деталь недоступны —
    /// только лог). Разрешения нет — запущенную сессию останавливает сразу с терминатором
    /// <c>стадия эволюции ниже N</c> (итог показывается при ненулевом <paramref name="owner"/>,
    /// иначе только логируется).
    /// </summary>
    /// <remarks>
    /// Вызывается не только из обработчика флажка: <c>VelumAgentTaskPane.ApplyAuthoritativeModesFromPanel</c>
    /// дёргает его из <c>RefreshFromEngineSafe</c>, то есть на каждом обновлении панели (пульс,
    /// гомеостаз). Поэтому старт сессии обязан быть молчаливым — любой модальный диалог здесь
    /// повторился бы на следующем обновлении и заблокировал пульт (случай 126).
    /// <para>
    /// Запись CAD-сессий включена только со стадии эволюции <see cref="MinCadTeachingStage"/>:
    /// на более ранних стадиях флажок работает лишь для вербального и командного каналов.
    /// </para>
    /// </remarks>
    /// <param name="owner">Окно-владелец для сообщений при остановке флажком (может быть <c>null</c>).</param>
    internal static void SyncWithTeachingSwitch(IWin32Window owner)
    {
      if (IsRunning)
      {
        if (!IsCadCaptureAllowed())
        {
          Logger.Info("CadLog: терминатор сессии — стадия эволюции ниже " + MinCadTeachingStage);
          Stop(owner, "стадия эволюции ниже " + MinCadTeachingStage);
        }

        return;
      }

      if (!IsCadCaptureAllowed())
      {
        LogStartFailure("стадия эволюции " + AppGlobalState.EvolutionStage + " < " + MinCadTeachingStage
            + " — запись CadOps-сессий выключена");
        return;
      }

      if (VelumSolidEnvironmentBridge.TryGetSolidWorksApplication() == null)
      {
        LogStartFailure("разрешена запись CadOps, но SolidWorks недоступен — сессия не начата");
        return;
      }

      VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread(() => Start());
    }

    /// <summary>
    /// Переключает запись сессии: если записи нет — начинает, если есть — останавливает
    /// и показывает итог. Все вызовы COM выполняются в UI-потоке SolidWorks.
    /// </summary>
    /// <param name="owner">Окно-владелец для диалогов и сообщений (может быть <c>null</c>).</param>
    internal static void Toggle(IWin32Window owner)
    {
      if (IsRunning)
      {
        Stop(owner);
        return;
      }

      Start();
    }

    /// <summary>
    /// Начинает сессию записи на активной детали SolidWorks и запускает такт съёма.
    /// </summary>
    /// <remarks>
    /// Модальных сообщений нет намеренно: старт вызывается автоматически из
    /// <see cref="SyncWithTeachingSwitch"/> на каждом обновлении панели задач, поэтому
    /// «SolidWorks недоступен», «стадия эволюции ниже <see cref="MinCadTeachingStage"/>»
    /// и «активный документ — не деталь» должны уходить в лог, а не в диалог (иначе пульт
    /// блокируется до следующего обновления). Причина отказа логируется один раз — до первой
    /// неудачи и до первого успешного старта.
    /// </remarks>
    internal static void Start()
    {
      try
      {
        if (AppGlobalState.EvolutionStage < MinCadTeachingStage)
        {
          LogStartFailure("стадия эволюции " + AppGlobalState.EvolutionStage + " < " + MinCadTeachingStage
              + " — запись CadOps-сессий выключена, флажок работает только для вербального и командного каналов");
          return;
        }

        SldWorks sw = TryGetSolidWorks();
        if (sw == null)
        {
          LogStartFailure("SolidWorks недоступен — сессия не начата");
          return;
        }

        // Фильтр документов агента (ТЗ CadOps R14): capture не подписывается на собственные
        // реплеи агента, иначе контур обучения замыкается на самого себя. Маркер ставит
        // реплей-движок (CadReplayDocumentMarker), здесь сверяется заголовок активного документа.
        if (IsReplayDocument(sw))
        {
          Logger.Info("CadLog: сессия не начата — активный документ является реплеем агента (velum_replay_*)");
          return;
        }

        var capture = new CadSessionCapture(sw, VelumAppConfig.BaseDataPath, AgentMode);
        bool started = capture.StartOnUiThread();
        if (!started)
        {
          LogStartFailure("сессия не начата: " + DescribeCaptureErrors(capture));
          return;
        }

        _capture = capture;
        _idleTicks = 0;
        _lastOperationCount = 0;
        _teachingEnabledAtStart = IsCadCaptureAllowed();
        // Гейт пуша и признак созданного образа относятся к предыдущей сессии — сбрасываем:
        // иначе образ прошлой сессии блокировал бы и пуш, и fallback при остановке новой.
        _pushGuard.Reset();
        LastCadOpImageId = 0;
        LastCadOpPhraseId = 0;
        PreviousCadOpImageId = 0;
        LastCadStepRecipeImageId = 0;
        _lastStartFailure = null;
        StartTickTimer();
        Logger.Info("CadLog: сессия начата, лог " + capture.LogPath);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: старт сессии — " + ex.Message);
      }
    }

    /// <summary>
    /// Причина последнего неудачного старта сессии (<c>null</c> — последний старт успешен
    /// или попыток не было). Нужна, чтобы не логировать одну и ту же причину на каждом
    /// обновлении панели задач.
    /// </summary>
    private static string _lastStartFailure;

    /// <summary>
    /// Логирует причину, по которой сессия не началась; повтор одной и той же причины
    /// пропускается (старт вызывается на каждом обновлении панели).
    /// </summary>
    /// <param name="reason">Текст причины для лога.</param>
    private static void LogStartFailure(string reason)
    {
      if (_lastStartFailure == reason)
        return;

      _lastStartFailure = reason;
      Logger.Warning("CadLog: " + reason);
    }

    /// <summary>
    /// Ошибки съёма сессии одной строкой (для лога отказа старта).
    /// </summary>
    /// <param name="capture">Сессия, у которой не стартовал съём.</param>
    /// <returns>Текст ошибок либо <c>«съём не выполнен»</c>, если ошибок нет.</returns>
    private static string DescribeCaptureErrors(CadSessionCapture capture)
    {
      List<string> errors = capture.Errors;
      return errors.Count == 0
          ? "съём не выполнен"
          : string.Join("; ", errors.ToArray());
    }

    /// <summary>
    /// Останавливает сессию записи: снимает такт и подписки, вводит токены в канал движка
    /// (при разрешённой записи — <see cref="IsCadCaptureAllowed"/>), показывает итог
    /// (число операций, признак <c>dirty</c>, путь к логу).
    /// </summary>
    /// <param name="owner">Окно-владелец для сообщений.</param>
    internal static void Stop(IWin32Window owner)
    {
      StopSession(owner, null);
    }

    /// <summary>
    /// Останавливает сессию записи с указанием причины-терминатора (ТЗ CadOps R7).
    /// При <paramref name="owner"/> == <c>null</c> (авто-остановка по терминатору) итог
    /// только логируется, диалог оператору не показывается.
    /// </summary>
    /// <param name="owner">Окно-владелец для сообщений (<c>null</c> — авто-остановка, без диалога).</param>
    /// <param name="reason">Причина-терминатор сессии (для лога).</param>
    internal static void Stop(IWin32Window owner, string reason)
    {
      StopSession(owner, reason);
    }

    /// <summary>
    /// Общая реализация остановки сессии: финальный съём, ввод токенов в канал движка,
    /// образ рецепта, остановка подписок. Итог показывается диалогом только при
    /// ненулевом <paramref name="owner"/>; при авто-остановке по терминатору итог логируется.
    /// </summary>
    /// <param name="owner">Окно-владелец для сообщений (<c>null</c> — без диалога).</param>
    /// <param name="reason">Причина-терминатор сессии (для лога, может быть <c>null</c>).</param>
    private static void StopSession(IWin32Window owner, string reason)
    {
      CadSessionCapture capture = _capture;
      if (capture == null)
        return;

      _capture = null;
      StopTickTimer();

      // Финальный съём истории построения по дереву (§3.2): если тактовый съём
      // по событиям ничего не записал, история снимается обходом дерева фич.
      try
      {
        capture.CaptureFullHistoryOnUiThread();
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: финальный съём истории — " + ex.Message);
      }

      // Фаза B ТЗ CadOps (R6/Q9): ввод токенов сессии в канал движка и создание CAD-образа.
      // Гейт — разрешение на запись на момент старта сессии: без него агент не плодит
      // образы на каждую сессию оператора.
      string bridgeSummary = BridgeTokensToEngine(capture);

      // Этап «Образ сессии» (§3.7): образ рецепта, imageId в заголовок, provenance, эпизод.
      CadSessionFinalizeResult finalize = FinalizeSessionImage(capture);

      // Фаза E ТЗ CadOps (R9): ретроспективный конструктор цепочки — сегменты дельт,
      // сдвиг-автоматизмы и цепочка. Идёт после образа сессии: звенья ссылаются на образы
      // дельт, а не на образ всей сессии.
      string chainSummary = BuildChainsFromSession(capture);

      // Снимок итога ДО остановки: StopOnUiThread закрывает writer, и LogPath после неё пуст.
      string logPath = capture.LogPath;
      int operationsWritten = capture.OperationsWritten;
      bool isDirty = capture.IsDirty;
      List<string> errors = capture.Errors;

      try
      {
        capture.StopOnUiThread(null);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: остановка сессии — " + ex.Message);
      }

      string text =
          "Операций записано: " + operationsWritten
          + System.Environment.NewLine + "Сессия dirty: " + isDirty
          + System.Environment.NewLine + "Лог: " + logPath;

      if (!string.IsNullOrEmpty(bridgeSummary))
        text += System.Environment.NewLine + bridgeSummary;

      string imageSummary = DescribeImageResult(finalize);
      if (!string.IsNullOrEmpty(imageSummary))
        text += System.Environment.NewLine + imageSummary;

      if (!string.IsNullOrEmpty(chainSummary))
        text += System.Environment.NewLine + chainSummary;

      if (errors.Count > 0)
        text += System.Environment.NewLine + string.Join(System.Environment.NewLine, errors.ToArray());

      if (!string.IsNullOrEmpty(reason))
        text += System.Environment.NewLine + "Терминатор: " + reason;

      // Итог в лог всегда (не только при авто-остановке): по нему проверяется провод токенов,
      // который иначе виден лишь в модальном диалоге.
      Logger.Info("CadLog: сессия остановлена. " + text);

      if (owner == null)
        return;

      MessageBox.Show(owner, text, "CadLog", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>
    /// Текущий CadOp-образ восприятия (imageId), созданный при последнем нажатии "Отправить".
    /// Используется на стадии 3 как триггер для следующего сдвиг-автоматизма; при остановке
    /// сессии служит признаком «токены уже введены нажатием» (см. <see cref="BridgeTokensToEngine"/>).
    /// </summary>
    internal static int LastCadOpImageId { get; private set; }

    /// <summary>
    /// Узел дерева <c>CadOpPhrases</c>, распознанный при последнем нажатии "Отправить"
    /// (<c>CadPhraseId</c> CAD-образа, PLAN-4 D21/D27). Нужен для <b>активации</b> дерева
    /// автоматизмов по CAD-контексту (фаза D): образ восприятия сам по себе автоматизм не
    /// активирует — <c>cadPhraseId</c> должен дойти до
    /// <c>PsychicSystem.SensorActivation(..., cadId)</c>, иначе CAD-канал только пишет в дерево.
    /// 0 — CAD-фразы в сессии нет.
    /// </summary>
    internal static int LastCadOpPhraseId { get; private set; }

    /// <summary>
    /// CadOp-образ восприятия (imageId), созданный при <b>предыдущем</b> нажатии "Отправить"
    /// (PLAN-4 D22, живой сдвиг стадии 3). Контекст условий сдвига: обёртка
    /// <c>CreateShiftAutomatizmWithContext</c> читает из него <c>CadPhraseId</c> предыдущего шага.
    /// 0 — предыдущего образа в сессии нет (первое нажатие) или сессия только что начата.
    /// </summary>
    internal static int PreviousCadOpImageId { get; private set; }

    /// <summary>
    /// Образ действий — рецепт текущего шага CadOps-сессии (PLAN-4 D22, мотор живого сдвига).
    /// Строится при успешном пуше токенов: последний самодостаточный сегмент лога →
    /// <c>ActionsImagesSystem.CreateDeltaRecipeImage</c>. Движок рецепт сам не строит:
    /// сегментация CAD-сессии — зона хоста. 0 — рецепт не создан.
    /// </summary>
    internal static int LastCadStepRecipeImageId { get; private set; }

    /// <summary>
    /// Гейт повторного пуша токенов: дедуп по содержимому набора операций, а не по факту
    /// «уже было нажатие» (иначе второй клик в той же сессии не давал своего образа).
    /// </summary>
    private static readonly CadOpsPushGuard _pushGuard = new CadOpsPushGuard();

    /// <summary>
    /// Вводит токены CadOps-сессии в канал движка и создаёт CAD-образ восприятия
    /// (вызывается при нажатии "Отправить" на панели задач). Условие — активная сессия записи.
    /// Возвращает imageId созданного/существующего образа.
    /// </summary>
    /// <param name="duplicateSkipped">
    /// True — набор операций не изменился с прошлой отправки, второй образ не создавался
    /// (вернулся существующий <see cref="LastCadOpImageId"/>). Нужен UI, чтобы отличить
    /// «образ уже отправлен» от «образ создан сейчас»: иначе одно и то же сообщение
    /// «CadOps-образ: imageId=N» вводит оператора в заблуждение (E182(д)).
    /// </param>
    /// <returns>imageId созданного образа; 0 — если образ не создан.</returns>
    internal static int PushTokensOnSend(out bool duplicateSkipped)
    {
      duplicateSkipped = false;

      if (_capture == null)
      {
        Logger.Info("CadOps-токены: нет активной сессии — пропущено");
        return 0;
      }

      // Гейта по флажку «Авторитарная запись» больше нет: сессия существует только при
      // разрешённой записи (стадия ≥ MinCadTeachingStage), поэтому наличие сессии —
      // достаточное условие пуша.

      if (!SensorySystem.IsInitialized || !PerceptionImagesSystem.IsInitialized)
      {
        Logger.Warning("CadOps-токены: системы движка не инициализированы");
        return 0;
      }

      try
      {
        // Съём по требованию ДО разбора лога: промежуточные такты операций не пишут,
        // а финальный обход срабатывает только при остановке сессии — без этого шага
        // лог пуст и «нет операций в контракте MVP» вылезало на эскизе, уже нарисованном
        // оператором. Съём идемпотентен: повторный вызов ничего не дописывает.
        _capture.CaptureHistoryOnDemandOnUiThread();

        // Токены сессии — из записанных операций лога (детерминированный порядок, §3.5).
        CadParseResult parsed = CadLogParser.ParseFile(_capture.LogPath);
        List<string> tokens = CadLogTokenizer.TokenizeSession(parsed);
        if (tokens.Count == 0)
        {
          Logger.Info("CadOps-токены: нет операций в контракте MVP");
          return 0;
        }

        // Дедуп по содержимому: тот же набор операций уже отправлен — второй образ не нужен.
        // Изменённый набор (добавили вытяжку после эскиза) — проходит, это новый шаг обучения.
        if (_pushGuard.IsDuplicate(tokens))
        {
          duplicateSkipped = true;
          Logger.Info("CadOps-токены: тот же набор операций уже отправлен — пропущено (imageId="
              + LastCadOpImageId + ")");
          return LastCadOpImageId;
        }

        var channel = SensorySystem.Instance.CadOpsChannel;
        if (channel == null)
        {
          Logger.Warning("CadOps-токены: канал CadOps не создан");
          return 0;
        }

        Logger.Info("CadOps-токены: пуш " + tokens.Count + " токенов в канал CadOps (нажатие Отправить)");

        bool originalMode = channel.AuthoritativeMode;
        int branchNodeId;
        try
        {
          channel.AuthoritativeMode = true;
          branchNodeId = CadOpsTokenBridge.PushTokens(channel, tokens);
        }
        finally
        {
          channel.AuthoritativeMode = originalMode;
        }

        if (branchNodeId <= 0)
        {
          Logger.Warning("CadOps-токены: фраза не собрана (узел не распознан)");
          return 0;
        }

        int imageId = CadOpsTokenBridge.CreateCadOpImage(
            PerceptionImagesSystem.Instance, branchNodeId);

        // PLAN-4 D22: предыдущий образ — контекст условий живого сдвига; фиксируется ДО
        // обновления LastCadOpImageId. Рецепт текущего шага — мотор сдвига (сегментация — здесь).
        PreviousCadOpImageId = LastCadOpImageId;
        LastCadOpImageId = imageId;
        LastCadOpPhraseId = branchNodeId;
        LastCadStepRecipeImageId = CreateLiveStepRecipeImage(parsed);
        _pushGuard.MarkPushed(tokens);

        // Диагностика живого сдвига (PLAN-4 D22): видно, какой контекст реально уйдёт в движок.
        // prev=0 при первом пуше в сессии — сдвиг невозможен (контекста предыдущего образа нет).
        Logger.Info("CadOps-сдвиг: prev=" + PreviousCadOpImageId + ", imageId=" + imageId
            + ", recipe=" + LastCadStepRecipeImageId + ", branchNode=" + branchNodeId
            + (PreviousCadOpImageId == 0 ? " (prev=0 — первый пуш в сессии, сдвиг не создастся)" : string.Empty));

        Logger.Info("CadOps-образ: imageId=" + imageId + " (узел=" + branchNodeId + ")");
        return imageId;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-токены: сбой — " + ex.Message);
        return 0;
      }
    }

    /// <summary>
    /// Создаёт рецепт-образ текущего шага CadOps-сессии (PLAN-4 D22, мотор живого сдвига).
    /// </summary>
    /// <param name="parsed">Разбор лога сессии (как в <see cref="PushTokensOnSend"/>).</param>
    /// <returns>ID образа действий (рецепта дельты); 0 — рецепт не создан.</returns>
    /// <remarks>
    /// Сегментация и валидация — те же, что у ретроспективной сборки цепочки
    /// (<c>CadChainBuilder</c>, R10): берётся последний самодостаточный сегмент, рецепт строится
    /// <c>ActionsImagesSystem.CreateDeltaRecipeImage</c> по границам слайса и токен-последовательности
    /// плана реплея. Движок рецепт сам не строит: сегментация CAD-сессии — зона хоста, а образ
    /// восприятия CAD-стимула пуст по спискам действий (<c>CreateActionsImage</c> вернул бы 0).
    /// </remarks>
    private static int CreateLiveStepRecipeImage(CadParseResult parsed)
    {
      try
      {
        if (parsed == null || parsed.Header == null)
          return 0;

        List<CadChainSegment> segments = CadChainSegmentationRules.Split(parsed.Operations);
        if (segments.Count == 0)
        {
          Logger.Info("CadOps-токены: рецепт шага не создан — сегментов нет (операций="
              + (parsed.Operations?.Count ?? 0) + ")");
          return 0;
        }

        // Текущий шаг — последний самодостаточный сегмент (эскиз + фича этого эскиза): сегмент
        // без фичи (голый эскиз) не выполняется автоматически (D12/R9), рецепт для него не нужен.
        for (int i = segments.Count - 1; i >= 0; i--)
        {
          CadChainSegment segment = segments[i];
          string reason;
          if (!CadChainSegmentationRules.IsSelfContained(segment, out reason))
          {
            Logger.Info("CadOps-токены: сегмент [" + segment.SeqFrom + ".." + segment.SeqTo
                + "] не самодостаточен — " + reason);
            continue;
          }

          CadReplayPlan plan = CadReplayPlanner.BuildPlan(
              CadChainSegmentationRules.Slice(parsed, segment));
          if (!plan.CanReplay)
          {
            Logger.Info("CadOps-токены: рецепт шага не создан — план реплея не построен ("
                + (plan.Errors.Count > 0 ? plan.Errors[0] : "план пуст") + ")");
            return 0;
          }

          var (recipeId, _) = ActionsImagesSystem.Instance.CreateDeltaRecipeImage(
              parsed.Header.SessionId ?? string.Empty,
              plan.Pattern,
              CadChainSegmentationRules.ResolveLastFingerprint(segment),
              segment.SeqFrom,
              segment.SeqTo,
              checkUnicum: true);

          if (recipeId > 0)
            Logger.Info("CadOps-токены: рецепт шага imageId=" + recipeId
                + " [" + segment.SeqFrom + ".." + segment.SeqTo + "]");

          return recipeId;
        }

        Logger.Info("CadOps-токены: рецепт шага не создан — нет самодостаточного сегмента (сегментов="
            + segments.Count + ", операций=" + (parsed.Operations?.Count ?? 0) + ")");
        return 0;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-токены: рецепт шага — " + ex.Message);
        return 0;
      }
    }

    /// <summary>
    /// Фиксирует данные CadOps-сессии на диске после «Послать»: канал (дерево фраз), дерево
    /// автоматизмов, автоматизмы и образы действий (PLAN-4 D22, шаг 6).
    /// </summary>
    /// <remarks>
    /// Порядок соответствует выгрузке движка и <c>CadChainBuilder.PersistCreatedData</c>: канал
    /// первым — сдвиг-автоматизмы хранят фразы по ID, и без записи дерева фраз эти ID после
    /// перезапуска хоста указывают в пустоту. Сохранение в движке привязано к Dispose контекста,
    /// а выгрузка при закрытии SolidWorks не гарантирована (грабли случая 117 / E178) — поэтому
    /// явно. Отказ записи не считается сбоем: данные остаются в памяти до следующей выгрузки.
    /// </remarks>
    internal static void PersistCadOpsData()
    {
      try
      {
        SensorySystem.Instance.CadOpsChannel?.Save();

        var tree = AutomatizmTreeSystem.Instance.SaveAutomatizmTree();
        if (!tree.Success)
          Logger.Warning("CadOps: дерево автоматизмов не сохранено: " + tree.ErrorMessage);

        var automatizms = AutomatizmSystem.Instance.SaveAutomatizm();
        if (!automatizms.Success)
          Logger.Warning("CadOps: автоматизмы не сохранены: " + automatizms.ErrorMessage);

        var images = ActionsImagesSystem.Instance.SaveAllActionsImages();
        if (!images.Success)
          Logger.Warning("CadOps: образы действий не сохранены: " + images.ErrorMessage);

        if (tree.Success && automatizms.Success && images.Success)
          Logger.Info("CadOps: данные живого сдвига сохранены на диск");
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps: сохранение данных живого сдвига — " + ex.Message);
      }
    }

    /// <summary>
    /// Есть ли в CadOps-канале что-то, ради чего имеет смысл нажимать «Отправить»:
    /// идёт сессия записи и в логе сессии есть операции контракта MVP
    /// (то есть токены, которые можно пушить).
    /// </summary>
    /// <remarks>
    /// Нужен для валидации кнопки «Отправить»: без этого условия кнопка требует текст
    /// или буфер команд SolidWorks и отклоняет нажатие, хотя CAD-токены уже есть
    /// (симптом — пуш происходил только fallback'ом при остановке сессии).
    /// Проверка намеренно дешёвая: только наличие сессии и ненулевое число токенов,
    /// без разбора дерева — дерево разбирает сам <see cref="PushTokensOnSend"/>.
    /// </remarks>
    /// <returns><c>true</c> — CAD-канал даёт стимул, нажатие «Отправить» осмысленно.</returns>
    internal static bool HasPushableCadTokens()
    {
      if (_capture == null)
        return false;

      try
      {
        // Съём по требованию — иначе предикат смотрит в лог, который до остановки сессии
        // пуст, и кнопка отказывает, хотя оператор уже нарисовал эскиз или сделал вытяжку.
        _capture.CaptureHistoryOnDemandOnUiThread();

        CadParseResult parsed = CadLogParser.ParseFile(_capture.LogPath);
        return CadLogTokenizer.TokenizeSession(parsed).Count > 0;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadOps-токены: проверка доступности — " + ex.Message);
        return false;
      }
    }

    /// <summary>
    /// Вводит токены CadOps-сессии в канал движка и создаёт CAD-образ восприятия
    /// (фаза B ТЗ CadOps, R6/Q9). Условие — разрешение на запись на момент <em>старта</em> сессии
    /// (<see cref="_teachingEnabledAtStart"/>): без него агент не плодит образы на каждую сессию
    /// оператора. Проверять разрешение на остановке недопустимо — при понижении стадии ввод
    /// уже записанных токенов блокировался бы всегда.
    /// Сбой ввода не мешает остановке записи.
    /// </summary>
    /// <param name="capture">Останавливаемая сессия (источник лога для токенизации).</param>
    /// <returns>Строка итога ввода токенов либо пустая строка.</returns>
    private static string BridgeTokensToEngine(CadSessionCapture capture)
    {
      if (!_teachingEnabledAtStart)
      {
        Logger.Info("CadOps-токены: пропущено (запись была запрещена на старте сессии)");
        return string.Empty;
      }

      // Токены уже отправлены при нажатии "Отправить" и дали образ — не дублировать.
      // Признак именно созданный образ, а не сам факт нажатия: если нажатие было, но фраза
      // не распознана (imageId == 0), fallback при остановке отработать должен.
      if (LastCadOpImageId > 0)
      {
        Logger.Info("CadOps-токены: уже отправлены через PushTokensOnSend — пропущено в StopSession");
        return "CadOps-токены: уже отправлены нажатием Отправить (imageId=" + LastCadOpImageId + ")";
      }

      if (!SensorySystem.IsInitialized || !PerceptionImagesSystem.IsInitialized)
      {
        string notReady = "CadOps-токены: системы движка не инициализированы (sensory="
            + SensorySystem.IsInitialized + ", images=" + PerceptionImagesSystem.IsInitialized + ")";
        Logger.Warning("CadLog: " + notReady);
        return notReady;
      }

      try
      {
        // Токены сессии — из записанных операций лога (детерминированный порядок, §3.5).
        CadParseResult parsed = CadLogParser.ParseFile(capture.LogPath);
        List<string> tokens = CadLogTokenizer.TokenizeSession(parsed);
        if (tokens.Count == 0)
        {
          string empty = "CadOps-токены: нет операций в контракте MVP (лог " + capture.LogPath + ")";
          Logger.Warning("CadLog: " + empty);
          return empty;
        }

        var channel = SensorySystem.Instance.CadOpsChannel;
        if (channel == null)
        {
          string noChannel = "CadOps-токены: канал CadOps не создан (SensorySystem.CadOpsChannel = null)";
          Logger.Warning("CadLog: " + noChannel);
          return noChannel;
        }

        Logger.Info("CadOps-токены: пуш " + tokens.Count + " токенов в канал CadOps (fallback при остановке сессии)");

        bool originalMode = channel.AuthoritativeMode;
        int branchNodeId;
        try
        {
          channel.AuthoritativeMode = true;
          branchNodeId = CadOpsTokenBridge.PushTokens(channel, tokens);
        }
        finally
        {
          channel.AuthoritativeMode = originalMode;
        }

        if (branchNodeId <= 0)
        {
          string noPhrase = "CadOps-токены: фраза не собрана (узел не распознан) — "
              + string.Join(" ", tokens.ToArray());
          Logger.Warning("CadLog: " + noPhrase);
          return noPhrase;
        }

        int imageId = CadOpsTokenBridge.CreateCadOpImage(
            PerceptionImagesSystem.Instance, branchNodeId);

        string ok = imageId > 0
            ? "CadOps-образ: imageId=" + imageId + " (узел=" + branchNodeId + ")"
            : "CadOps-образ: не создан (узел=" + branchNodeId + ")";
        Logger.Info("CadLog: " + ok);
        return ok;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: ввод токенов в канал — " + ex.Message);
        return "CadOps-токены: сбой — " + ex.Message;
      }
    }

    /// <summary>
    /// Завершает сессию как образ рецепта (§3.7): создаёт образ, пишет <c>imageId</c>
    /// в заголовок лога, provenance и эпизод. Сбой сервиса не мешает остановке записи.
    /// </summary>
    /// <param name="capture">Останавливаемая сессия.</param>
    /// <returns>Результат завершения либо <c>null</c>.</returns>
    private static CadSessionFinalizeResult FinalizeSessionImage(CadSessionCapture capture)
    {
      try
      {
        int triggerId = AppGlobalState.LastTriggerStimulusID;
        bool? replayOk = ResolveReplayOutcome(capture.SessionId);

        using (var service = new CadSessionImageService(VelumAppConfig.BaseDataPath))
          return service.FinalizeSession(capture.LogPath, triggerId, replayOk);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: образ сессии — " + ex.Message);
        return null;
      }
    }

    /// <summary>
    /// Итог завершения сессии для сообщения оператору: <c>imageId</c> образа рецепта
    /// и признак пропуска эпизода (<c>episode_skipped</c>).
    /// </summary>
    /// <param name="finalize">Результат завершения (может быть <c>null</c>).</param>
    /// <returns>Строка итога либо пустая строка.</returns>
    private static string DescribeImageResult(CadSessionFinalizeResult finalize)
    {
      if (finalize == null)
        return string.Empty;

      string text;
      if (finalize.ImageAlreadyExists)
        text = "Образ рецепта: уже существует (imageId=" + finalize.ImageId + ")";
      else if (finalize.ImageCreated)
        text = "Образ рецепта: imageId=" + finalize.ImageId;
      else if (!string.IsNullOrEmpty(finalize.Error))
        text = "Образ рецепта: не создан — " + finalize.Error;
      else
        text = string.Empty;

      if (!string.IsNullOrEmpty(finalize.EpisodeSkipped))
        text += System.Environment.NewLine + "Эпизод: пропущен (" + finalize.EpisodeSkipped + ")";
      else if (finalize.EpisodeWritten)
        text += System.Environment.NewLine + "Эпизод: записан";

      return text;
    }

    /// <summary>
    /// Ретроспективно собирает цепочку автоматизмов по логу завершённой сессии
    /// (фаза E ТЗ CadOps, R9–R11): сегменты самодостаточных дельт → рецепты дельт →
    /// сдвиг-автоматизмы → цепочка + <c>ValidateChain</c>.
    /// </summary>
    /// <param name="capture">Останавливаемая сессия (источник лога).</param>
    /// <returns>Строка итога сборки либо пустая строка (сборка не требуется).</returns>
    /// <remarks>
    /// Условие — тот же <see cref="_teachingEnabledAtStart"/>: без разрешённой записи агент
    /// не доучивается по сессиям оператора. Сбой сборки не мешает остановке записи.
    /// </remarks>
    private static string BuildChainsFromSession(CadSessionCapture capture)
    {
      if (!_teachingEnabledAtStart)
        return string.Empty;

      if (!AutomatizmSystem.IsInitialized || !AutomatizmChainsSystem.IsInitialized)
      {
        Logger.Info("CadOps-цепочка: пропущено (системы автоматизмов не инициализированы)");
        return string.Empty;
      }

      try
      {
        var channel = SensorySystem.IsInitialized ? SensorySystem.Instance.CadOpsChannel : null;
        CadChainBuildResult built = new CadChainBuilder().BuildFromSession(
            capture.LogPath,
            channel,
            LastCadStepRecipeImageId);

        if (built.ChainId <= 0)
        {
          Logger.Info("CadOps-цепочка: не собрана — " + built.Error);
          return "Цепочка: не собрана (" + built.Error + ")";
        }

        string text = "Цепочка: chainId=" + built.ChainId + ", звеньев=" + built.LinkCount
            + ", прикреплена к автоматизму " + built.AttachedAutomatizmId
            + ", валидна=" + built.IsValid;

        if (built.Skipped.Count > 0)
          text += System.Environment.NewLine + "Сегменты пропущены: "
              + string.Join("; ", built.Skipped.ToArray());

        // Предупреждения конструктора (в т.ч. отказ записи на диск, случай 117/E178) — в итог:
        // валидность цепочки они не меняют, но оператор должен видеть, что данные не сохранены.
        if (built.Issues.Count > 0)
          text += System.Environment.NewLine + "Замечания: "
              + string.Join("; ", built.Issues.ToArray());

        Logger.Info("CadLog: " + text);
        return text;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: цепочка автоматизмов — " + ex.Message);
        return "Цепочка: сбой — " + ex.Message;
      }
    }

    /// <summary>
    /// Исход последнего реплея сессии из <c>replay_results.jsonl</c> (<c>null</c> — нет данных).
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <returns><c>true</c> — <c>ok</c>, <c>false</c> — иной вердикт, <c>null</c> — записей нет.</returns>
    private static bool? ResolveReplayOutcome(string sessionId)
    {
      if (string.IsNullOrEmpty(sessionId))
        return null;

      try
      {
        string path = CadReplayResultsLog.ResolvePath(VelumAppConfig.BaseDataPath);
        List<string> lines = CadReplayResultsLog.ReadLines(path);
        return CadSessionImageRules.ResolveReplayVerdict(lines, sessionId);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: чтение исходов реплея — " + ex.Message);
        return null;
      }
    }

    /// <summary>
    /// Такт съёма по таймеру: если событие SolidWorks изменило документ — пишет операции
    /// в лог. Вызывается только из UI-потока панели задач.
    /// </summary>
    private static void Tick()
    {
      CadSessionCapture capture = _capture;
      if (capture == null)
      {
        StopTickTimer();
        return;
      }

      try
      {
        capture.TickOnUiThread();
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: такт съёма — " + ex.Message);
      }

      // Терминаторы сессии (ТЗ CadOps R7), опрашиваемые на такте UI-потока:
      // запрет записи, закрытие документа, таймаут неактивности.
      string terminator = ResolveSessionTerminator(capture);
      if (terminator != null)
      {
        Logger.Info("CadLog: терминатор сессии — " + terminator);
        Stop(null, terminator);
      }
    }

    /// <summary>
    /// Определяет сработавший терминатор сессии (ТЗ CadOps R7): понижение стадии эволюции ниже
    /// <see cref="MinCadTeachingStage"/> (запись больше не разрешена), закрытие документа сессии
    /// или таймаут неактивности. Вызывается на такте UI-потока. Сбрасывает счётчик бездействия
    /// при новых операциях.
    /// </summary>
    /// <param name="capture">Текущая сессия.</param>
    /// <returns>Причина-терминатор либо <c>null</c>, если сессия продолжается.</returns>
    private static string ResolveSessionTerminator(CadSessionCapture capture)
    {
      // 1. Запись больше не разрешена: сессия стартовала при стадии ≥ MinCadTeachingStage, а стадия
      // стала ниже — записывать дальше нельзя. Выключение флажка «Авторитарная запись» терминатором
      // не является: с этой стадии запись CAD-сессий авторитарна сама по себе.
      if (!IsCadCaptureAllowed())
        return "стадия эволюции ниже " + MinCadTeachingStage;

      // 2. Закрытие документа сессии (R7): документ больше не открыт в SolidWorks.
      if (!capture.IsSessionDocumentOpen())
        return "закрытие документа";

      // 3. Таймаут неактивности (R7): нет новых операций дольше порога.
      int operations = capture.OperationsWritten;
      if (operations > _lastOperationCount)
      {
        _lastOperationCount = operations;
        _idleTicks = 0;
      }
      else
      {
        _idleTicks++;
        if (_idleTicks >= InactivityTimeoutTicks)
          return "таймаут неактивности";
      }

      return null;
    }

    /// <summary>
    /// Помечает ручную правку мимо DSL (<c>manual_patch</c>) и помечает сессию <c>dirty</c> (§3.2).
    /// </summary>
    /// <param name="owner">Окно-владелец для сообщений.</param>
    /// <param name="description">Краткое описание правки.</param>
    /// <returns><c>true</c>, если запись сделана.</returns>
    internal static bool MarkManualPatch(IWin32Window owner, string description)
    {
      CadSessionCapture capture = _capture;
      if (capture == null)
      {
        MessageBox.Show(owner, "Сессия CadLog не идёт.", "CadLog",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
      }

      try
      {
        if (!capture.MarkManualPatchOnUiThread(description))
          return false;

        Logger.Info("CadLog: manual_patch — " + description);
        return true;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: manual_patch — " + ex.Message);
        MessageBox.Show(owner, "CadLog: не удалось записать manual_patch: " + ex.Message, "CadLog",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
        return false;
      }
    }

    /// <summary>
    /// Принудительно останавливает сессию записи по терминатору «сброс» (ТЗ CadOps R7).
    /// Вызывается из кода SolidWorks или из обработчиков команд, когда нужно прервать
    /// сессию независимо от других условий. Сброс — обязательный терминатор.
    /// </summary>
    /// <param name="owner">Окно-владелец для сообщений (<c>null</c> — авто-остановка, без диалога).</param>
    internal static void StopByReset(IWin32Window owner)
    {
      if (_capture == null)
        return;

      Logger.Info("CadLog: терминатор сессии — сброс");
      StopSession(owner, "сброс");
    }

    /// <summary>
    /// Принудительно останавливает сессию записи по терминатору «команда оператора»
    /// (ТЗ CadOps R7). Вызывается из обработчиков команд SolidWorks, когда оператор
    /// вводит команду, прерывающую сессию записи.
    /// </summary>
    /// <param name="owner">Окно-владелец для сообщений (<c>null</c> — авто-остановка, без диалога).</param>
    internal static void StopByOperatorCommand(IWin32Window owner)
    {
      if (_capture == null)
        return;

      Logger.Info("CadLog: терминатор сессии — команда оператора");
      StopSession(owner, "команда оператора");
    }

    /// <summary>
    /// Является ли активный документ реплеем агента (ТЗ CadOps R14): заголовок начинается
    /// с <see cref="CadReplayDocumentMarker.Prefix"/>. Вызывается в UI-потоке SolidWorks.
    /// </summary>
    /// <param name="sw">COM-объект SolidWorks.</param>
    /// <returns><c>true</c> — активный документ создан реплеем агента.</returns>
    private static bool IsReplayDocument(SldWorks sw)
    {
      if (sw == null)
        return false;

      try
      {
        ModelDoc2 doc = sw.IActiveDoc2 as ModelDoc2;
        return doc != null && CadReplayDocumentMarker.IsReplayDocumentTitle(doc.GetTitle());
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: проверка документа-реплея — " + ex.Message);
        return false;
      }
    }

    /// <summary>COM-объект SolidWorks процесса надстройки (<c>null</c>, если связи нет).</summary>
    /// <returns>Объект SolidWorks либо <c>null</c>.</returns>
    private static SldWorks TryGetSolidWorks()
    {
      ISwApplication application = VelumSolidEnvironmentBridge.TryGetSolidWorksApplication();
      return application == null ? null : application.Sw as SldWorks;
    }

    /// <summary>Запускает такт съёма (интервал — <see cref="TickIntervalMs"/>).</summary>
    private static void StartTickTimer()
    {
      StopTickTimer();
      _tickTimer = new Timer { Interval = TickIntervalMs };
      _tickTimer.Tick += OnTick;
      _tickTimer.Start();
    }

    /// <summary>Останавливает и освобождает такт съёма.</summary>
    private static void StopTickTimer()
    {
      if (_tickTimer == null)
        return;

      _tickTimer.Stop();
      _tickTimer.Tick -= OnTick;
      _tickTimer.Dispose();
      _tickTimer = null;
    }

    /// <summary>Обработчик такта съёма.</summary>
    /// <param name="sender">Источник события.</param>
    /// <param name="e">Аргументы события.</param>
    private static void OnTick(object sender, EventArgs e)
    {
      Tick();
    }
  }
}