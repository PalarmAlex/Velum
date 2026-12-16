using System;
using System.Collections.Generic;
using System.Windows.Forms;
using ISIDA.Common;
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
  /// </remarks>
  internal static class VelumCadSessionCaptureHost
  {
    /// <summary>Период такта съёма, мс.</summary>
    private const int TickIntervalMs = 1000;

    /// <summary>Режим агента, записываемый в заголовок сессии.</summary>
    private const string AgentMode = "pulse-on";

    /// <summary>Текущая сессия записи (<c>null</c> — сессия не идёт).</summary>
    private static CadSessionCapture _capture;

    /// <summary>Таймер такта съёма (UI-поток панели задач).</summary>
    private static Timer _tickTimer;

    /// <summary>Идёт ли сейчас запись сессии.</summary>
    internal static bool IsRunning
    {
      get { return _capture != null; }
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

      Start(owner);
    }

    /// <summary>
    /// Начинает сессию записи на активной детали SolidWorks и запускает такт съёма.
    /// </summary>
    /// <param name="owner">Окно-владелец для сообщений.</param>
    internal static void Start(IWin32Window owner)
    {
      try
      {
        SldWorks sw = TryGetSolidWorks();
        if (sw == null)
        {
          MessageBox.Show(owner, "SolidWorks недоступен.", "CadLog",
              MessageBoxButtons.OK, MessageBoxIcon.Warning);
          return;
        }

        var capture = new CadSessionCapture(sw, VelumAppConfig.BaseDataPath, AgentMode);
        bool started = capture.StartOnUiThread();
        if (!started)
        {
          ShowErrors("CadLog: сессия не начата", capture, owner);
          return;
        }

        _capture = capture;
        StartTickTimer();
        Logger.Info("CadLog: сессия начата, лог " + capture.LogPath);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: старт сессии — " + ex.Message);
        MessageBox.Show(owner, "CadLog: не удалось начать сессию: " + ex.Message, "CadLog",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
      }
    }

    /// <summary>
    /// Останавливает сессию записи: снимает такт и подписки, показывает итог
    /// (число операций, признак <c>dirty</c>, путь к логу).
    /// </summary>
    /// <param name="owner">Окно-владелец для сообщений.</param>
    internal static void Stop(IWin32Window owner)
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

      // Этап «Образ сессии» (§3.7): образ рецепта, imageId в заголовок, provenance, эпизод.
      CadSessionFinalizeResult finalize = FinalizeSessionImage(capture);

      try
      {
        capture.StopOnUiThread(null);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: остановка сессии — " + ex.Message);
      }

      string text =
          "Операций записано: " + capture.OperationsWritten
          + System.Environment.NewLine + "Сессия dirty: " + capture.IsDirty
          + System.Environment.NewLine + "Лог: " + capture.LogPath;

      string imageSummary = DescribeImageResult(finalize);
      if (!string.IsNullOrEmpty(imageSummary))
        text += System.Environment.NewLine + imageSummary;

      List<string> errors = capture.Errors;
      if (errors.Count > 0)
        text += System.Environment.NewLine + string.Join(System.Environment.NewLine, errors.ToArray());

      MessageBox.Show(owner, text, "CadLog", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

    /// <summary>
    /// Показывает накопленные ошибки съёма (если они есть) отдельным сообщением.
    /// </summary>
    /// <param name="title">Заголовок сообщения.</param>
    /// <param name="capture">Сессия, по которой собираются ошибки.</param>
    /// <param name="owner">Окно-владелец сообщения.</param>
    private static void ShowErrors(string title, CadSessionCapture capture, IWin32Window owner)
    {
      List<string> errors = capture.Errors;
      string text = errors.Count == 0
          ? "Съём не выполнен."
          : string.Join(System.Environment.NewLine, errors.ToArray());

      MessageBox.Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
  }
}