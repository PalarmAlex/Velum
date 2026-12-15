using System;
using System.IO;
using System.Windows.Forms;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.Configuration;
using Velum.ReactiveCore;
using Velum.ReactiveCore.Export;
using Velum.SolidHomeostasis;
using Xarial.XCad.SolidWorks;

namespace Velum.UI.Cad
{
  /// <summary>
  /// Точка входа проверки Слоя 4 (реплей Cad-лога) из UI: берёт лог
  /// <c>velum.cadlog/1.0</c>, шаблон детали, прогоняет реплей на живом SolidWorks
  /// и показывает вердикт (§6.1 ТЗ <c>velum_tz_cadops_replay.md</c>).
  /// </summary>
  /// <remarks>
  /// Логика вынесена из форм, чтобы кнопка панели задач и любые будущие точки входа
  /// (например отладочная команда) не дублировали вызовы COM. Все проверки путей —
  /// через <see cref="VelumPathExists"/>: код вызывается из UI-потока SolidWorks.
  /// </remarks>
  internal static class VelumCadReplayQuickRun
  {
    /// <summary>Последний выбранный лог Cad-сессии (запоминается между запусками).</summary>
    private static string _lastLogPath;

    /// <summary>
    /// Прогоняет реплей выбранного лога и показывает результат. Исключения глотит:
    /// команда запускается из UI и не должна ронять панель задач.
    /// </summary>
    /// <param name="owner">Окно-владелец для диалогов и сообщений (может быть <c>null</c>).</param>
    internal static void Run(IWin32Window owner)
    {
      try
      {
        ISwApplication swApp = VelumSolidEnvironmentBridge.TryGetSolidWorksApplication();
        SldWorks sw = swApp == null ? null : swApp.Sw as SldWorks;
        if (sw == null)
        {
          MessageBox.Show(owner, "SolidWorks недоступен.", "CadReplay",
              MessageBoxButtons.OK, MessageBoxIcon.Warning);
          return;
        }

        string logPath = ResolveLogPath(owner);
        if (logPath == null)
          return;

        string templatePath = ResolveTemplatePath(sw, owner);
        if (templatePath == null)
          return;

        CadParseResult parsed = CadLogParser.ParseFile(logPath);
        string resultsPath = CadReplayResultsLog.ResolvePath(VelumAppConfig.BaseDataPath);

        CadReplayOutcome outcome = CadReplayEngine.ReplayOnUiThread(sw, templatePath, resultsPath, parsed);
        Show(outcome, resultsPath, owner);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadReplay quick run: " + ex.Message);
        MessageBox.Show(owner, "Ошибка реплея: " + ex.Message, "CadReplay",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
      }
    }

    /// <summary>
    /// Путь к логу: запоминается между запусками; если файла нет — диалог выбора
    /// (начальный каталог — <c>CadFixtures</c> рядом со сборкой, если он есть).
    /// </summary>
    /// <param name="owner">Окно-владелец диалога.</param>
    /// <returns>Путь к логу либо <c>null</c> (пользователь отменил выбор).</returns>
    private static string ResolveLogPath(IWin32Window owner)
    {
      if (!string.IsNullOrEmpty(_lastLogPath) && VelumPathExists.FileExists(_lastLogPath))
        return _lastLogPath;

      using (var dialog = new OpenFileDialog())
      {
        dialog.Title = "Лог Cad-сессии (velum.cadlog/1.0)";
        dialog.Filter = "Cad-лог (*.jsonl)|*.jsonl|Все файлы (*.*)|*.*";

        string fixtures = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CadFixtures");
        if (VelumPathExists.DirectoryExists(fixtures))
          dialog.InitialDirectory = fixtures;

        if (dialog.ShowDialog(owner) != DialogResult.OK)
          return null;

        _lastLogPath = dialog.FileName;
        return _lastLogPath;
      }
    }

    /// <summary>
    /// Путь к шаблону детали: preference SolidWorks «Шаблон детали по умолчанию»
    /// (<c>swDefaultTemplatePart</c>); если он пуст или файла нет — диалог выбора.
    /// </summary>
    /// <param name="sw">COM-объект SolidWorks.</param>
    /// <param name="owner">Окно-владелец диалога.</param>
    /// <returns>Путь к шаблону либо <c>null</c> (пользователь отменил выбор).</returns>
    private static string ResolveTemplatePath(SldWorks sw, IWin32Window owner)
    {
      string templatePath = null;
      try
      {
        templatePath = sw.GetUserPreferenceStringValue(
            (int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadReplay: swDefaultTemplatePart недоступен — " + ex.Message);
      }

      if (!string.IsNullOrEmpty(templatePath) && VelumPathExists.FileExists(templatePath))
        return templatePath;

      using (var dialog = new OpenFileDialog())
      {
        dialog.Title = "Шаблон детали (*.prtdot)";
        dialog.Filter = "Шаблон детали (*.prtdot)|*.prtdot";

        if (dialog.ShowDialog(owner) != DialogResult.OK)
          return null;

        return dialog.FileName;
      }
    }

    /// <summary>Показывает вердикт реплея и путь к логу исходов.</summary>
    /// <param name="outcome">Результат реплея.</param>
    /// <param name="resultsPath">Полный путь к <c>replay_results.jsonl</c>.</param>
    /// <param name="owner">Окно-владелец сообщения.</param>
    private static void Show(CadReplayOutcome outcome, string resultsPath, IWin32Window owner)
    {
      string text =
          "verdict=" + CadReplayOutcome.VerdictToString(outcome.Verdict)
          + System.Environment.NewLine + "seq_failed=" + outcome.SeqFailed
          + System.Environment.NewLine + "fingerprint_ok=" + outcome.FingerprintOk
          + System.Environment.NewLine + "closed_contour_ok=" + outcome.ClosedContourOk
          + System.Environment.NewLine + "dof_ok=" + outcome.DofOk
          + System.Environment.NewLine + "Лог исходов: " + resultsPath;

      if (outcome.Errors.Count > 0)
        text += System.Environment.NewLine + string.Join(System.Environment.NewLine, outcome.Errors.ToArray());

      MessageBox.Show(
          owner,
          text,
          "CadReplay",
          MessageBoxButtons.OK,
          outcome.Verdict == CadReplayVerdict.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }
  }
}