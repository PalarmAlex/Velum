using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.ReactiveCore.Export;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Обработчик рецепта <c>build_print_list</c>: по активной сборке собирает PDF-пути
  /// компонентов с флагом «Нужен чертеж = Yes» (и самой сборки), формирует файл
  /// пакетной печати FinePrint <c>*.flist</c> в каталоге сборки и синхронизирует его
  /// с текущим составом при повторном запуске.
  /// </summary>
  internal static class RecipeExecutorHandlersPrintList
  {
    /// <summary>Идентификатор шага-рефлекса построения файла пакетной печати.</summary>
    public const string BuildPrintListHandlerId = "build_print_list";

    private const string Caption = "Файл пакетной печати";
    private const int MaxListLines = 20;

    /// <summary>
    /// Исполняет шаг <c>build_print_list</c> на UI-потоке SolidWorks.
    /// </summary>
    /// <param name="index">Индекс шага.</param>
    /// <param name="modelDoc">Активный документ (ожидается сохранённая сборка).</param>
    /// <param name="result">Результат шага.</param>
    /// <returns>true — шаг выполнен успешно (файл создан/синхронизирован/совпал).</returns>
    public static bool TryExecuteBuildPrintList(
        int index,
        ModelDoc2 modelDoc,
        out RecipeStepExecutionResult result)
    {
      if (modelDoc == null)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "no_active_model_doc");
        return false;
      }

      int docType;
      try
      {
        docType = modelDoc.GetType();
      }
      catch (Exception ex)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "GetType: " + ex.Message);
        return false;
      }

      if (docType != (int)swDocumentTypes_e.swDocASSEMBLY)
      {
        const string msg = "not_assembly";
        MessageBox.Show(
            "Рецепт доступен только при активной сборке. Откройте сборку.",
            Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        Logger.Info("Velum build_print_list: " + msg);
        result = new RecipeStepExecutionResult(index, "invoke", false, false, msg);
        return false;
      }

      string assemblyPath = SafePathName(modelDoc);
      if (string.IsNullOrWhiteSpace(assemblyPath))
      {
        const string msg = "assembly_not_saved";
        MessageBox.Show(
            "Сборка не сохранена — невозможно определить каталог и имя файла пакетной печати.",
            Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        Logger.Info("Velum build_print_list: " + msg);
        result = new RecipeStepExecutionResult(index, "invoke", false, false, msg);
        return false;
      }

      AssemblyDoc assemblyDoc = modelDoc as AssemblyDoc;
      if (assemblyDoc == null)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "not_assembly");
        return false;
      }

      // П.1: нерешённые (упрощённые) компоненты — предложить решить.
      int unresolved = VelumPrintListAssemblyScanner.CountUnresolvedLightweight(assemblyDoc);
      if (unresolved > 0)
      {
        DialogResult resolve = MessageBox.Show(
            "В сборке " + unresolved +
            " упрощённых (нерешённых) компонентов. Для полного сканирования состава их нужно решить.\n\n" +
            "Решить упрощённые компоненты и продолжить?",
            Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question);

        if (resolve != DialogResult.Yes)
        {
          const string msg = "lightweight_not_resolved";
          Logger.Info("Velum build_print_list: " + msg);
          result = new RecipeStepExecutionResult(index, "invoke", false, false, msg, false);
          return false;
        }

        VelumPrintListAssemblyScanner.ResolveLightweight(assemblyDoc);
      }

      // П.2: сканирование состава.
      VelumPrintListAssemblyScanner.ScanResult scan;
      string scanError;
      if (!VelumPrintListAssemblyScanner.TryScan(modelDoc, out scan, out scanError))
      {
        MessageBox.Show(
            "Не удалось просканировать состав сборки:\n" + scanError,
            Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
        result = new RecipeStepExecutionResult(index, "invoke", false, false, scanError);
        return false;
      }

      // П.2: ненайденные PDF больше не выносятся отдельным модальным окном перед
      // итогом — это выглядело как ложное «файл не обнаружен» непосредственно перед
      // «Создан файл пакетной печати». Счётчик пропущенных добавляется в финальное
      // success-сообщение (см. BuildNotFoundSuffix); полный список остаётся в логе.
      LogSkipReasons(scan);

      // П.3: если ничего не найдено — прервать.
      if (scan.PdfPaths.Count == 0)
      {
        const string msg = "no_pdf_found";
        MessageBox.Show(
            "По компонентам сборки с флагом «Нужен чертеж = Yes» не найдено ни одного PDF.\n" +
            "Файл пакетной печати не создан.",
            Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        Logger.Info("Velum build_print_list: " + msg);
        result = new RecipeStepExecutionResult(index, "invoke", false, false, msg);
        return false;
      }

      // П.4: целевой путь — каталог и имя активной сборки.
      string targetPath = BuildTargetPath(assemblyPath);
      if (string.IsNullOrWhiteSpace(targetPath))
      {
        const string msg = "target_path_undetermined";
        MessageBox.Show(
            "Не удалось определить путь файла пакетной печати из пути сборки.",
            Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
        result = new RecipeStepExecutionResult(index, "invoke", false, false, msg);
        return false;
      }

      bool exists = VelumPathExists.FileExists(targetPath);
      if (!exists)
      {
        // П.3/П.4: файла нет — создаём.
        if (!TryWriteFlist(targetPath, scan.PdfPaths, out string writeError))
        {
          MessageBox.Show(
              "Не удалось создать файл пакетной печати:\n" + writeError,
              Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
          result = new RecipeStepExecutionResult(index, "invoke", false, false, "write_failed:" + writeError);
          return false;
        }

        MessageBox.Show(
            "Создан файл пакетной печати:\n" + targetPath + "\n\nPDF-файлов: " + scan.PdfPaths.Count +
            BuildNotFoundSuffix(scan.NotFound.Count),
            Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        Logger.Info("Velum build_print_list: created " + targetPath + " items=" + scan.PdfPaths.Count);
        Velum.UI.ProductRegistry.VelumProductRegistryFlistMirrorSync
            .TrySyncFromKnownState(assemblyPath, true, false);
        PublishPrintListProbesGoodInGate();
        NotifyPrintListProbeStale();
        result = new RecipeStepExecutionResult(
            index, "invoke", true, false, "created:" + targetPath, true);
        return true;
      }

      // П.5: файл есть — сравниваем состав.
      IReadOnlyList<string> filePaths = ReadFlistPaths(targetPath);
      PrintListDiff diff = VelumPrintListFlistRules.Compare(filePaths, scan.PdfPaths);

      if (diff.IsEmpty)
      {
        MessageBox.Show(
            "Файл пакетной печати соответствует текущему составу сборки.\n" + targetPath,
            Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        Logger.Info("Velum build_print_list: in-sync " + targetPath);
        Velum.UI.ProductRegistry.VelumProductRegistryFlistMirrorSync
            .TrySyncFromKnownState(assemblyPath, true, false);
        PublishPrintListProbesGoodInGate();
        NotifyPrintListProbeStale();
        result = new RecipeStepExecutionResult(index, "invoke", true, false, "in_sync:" + targetPath, true);
        return true;
      }

      string diffText = FormatDiff(diff);
      DialogResult sync = MessageBox.Show(
          diffText + "\n\nСинхронизировать файл пакетной печати с текущим составом сборки?",
          Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question);

      if (sync != DialogResult.Yes)
      {
        const string msg = "sync_declined";
        Logger.Info("Velum build_print_list: " + msg + " " + targetPath);
        // Файл есть, но оператор отказался синхронизировать — фиксируем расхождение состава.
        Velum.UI.ProductRegistry.VelumProductRegistryFlistMirrorSync
            .TrySyncFromKnownState(assemblyPath, true, true);
        result = new RecipeStepExecutionResult(index, "invoke", true, false, msg + ":" + targetPath, false);
        return true;
      }

      if (!TryWriteFlist(targetPath, scan.PdfPaths, out string syncError))
      {
        MessageBox.Show(
            "Не удалось обновить файл пакетной печати:\n" + syncError,
            Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "write_failed:" + syncError);
        return false;
      }

      MessageBox.Show(
          "Файл пакетной печати синхронизирован с составом сборки:\n" + targetPath +
          "\n\nPDF-файлов: " + scan.PdfPaths.Count + BuildNotFoundSuffix(scan.NotFound.Count),
          Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
      Logger.Info("Velum build_print_list: synced " + targetPath + " items=" + scan.PdfPaths.Count);
      Velum.UI.ProductRegistry.VelumProductRegistryFlistMirrorSync
          .TrySyncFromKnownState(assemblyPath, true, false);
      PublishPrintListProbesGoodInGate();
      NotifyPrintListProbeStale();
      result = new RecipeStepExecutionResult(index, "invoke", true, false, "synced:" + targetPath, true);
      return true;
    }

    /// <summary>
    /// Пишет в лог причины, по которым компоненты не попали в файл пакетной печати:
    /// ненайденные PDF (включая недоступную модель компонента и пустой путь чертежа)
    /// и осознанно исключённые («Нужен чертеж = Нет»). Раньше в лог шёл только счётчик,
    /// из-за чего по логу нельзя было установить, почему конкретный чертёж пропущен.
    /// </summary>
    private static void LogSkipReasons(VelumPrintListAssemblyScanner.ScanResult scan)
    {
      try
      {
        if (scan.NotFound.Count > 0)
        {
          Logger.Info("Velum build_print_list: PDF not found near drawing count=" +
              scan.NotFound.Count);
          foreach (string reason in scan.NotFound)
            Logger.Info("Velum build_print_list: skipped: " + reason);
        }

        if (scan.Excluded.Count > 0)
        {
          Logger.Info("Velum build_print_list: excluded by «Нужен чертеж = Нет» count=" +
              scan.Excluded.Count);
          foreach (string reason in scan.Excluded)
            Logger.Info("Velum build_print_list: excluded: " + reason);
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum build_print_list: лог пропусков: " + ex.Message);
      }
    }

    /// <summary>Собирает целевой путь <c>{каталог сборки}\{имя сборки}.flist</c>.</summary>
    private static string BuildTargetPath(string assemblyPath)
    {
      try
      {
        string directory = Path.GetDirectoryName(assemblyPath);
        string name = Path.GetFileNameWithoutExtension(assemblyPath);
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(name))
          return string.Empty;
        return Path.Combine(directory, name + ".flist");
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>Записывает <c>.flist</c> в кодировке UTF-16LE с BOM (как эталон).</summary>
    private static bool TryWriteFlist(string targetPath, IReadOnlyList<string> pdfPaths, out string error)
    {
      error = string.Empty;
      try
      {
        string content = VelumPrintListFlistRules.BuildContent(pdfPaths);
        File.WriteAllText(targetPath, content, new UnicodeEncoding(false, true));
        // Файл записан самим Velum — забываем закешированный ответ «нет файла», иначе
        // ближайшая проба метрики *.flist в том же TTL-окне прочитает устаревшее «нет»
        // и давление не снимется.
        VelumPathExists.Invalidate(false, targetPath);
        return true;
      }
      catch (Exception ex)
      {
        error = ex.Message;
        return false;
      }
    }

    /// <summary>Читает пути из существующего <c>.flist</c> (ошибка чтения → пустой список).</summary>
    private static IReadOnlyList<string> ReadFlistPaths(string targetPath)
    {
      try
      {
        return VelumPrintListFlistRules.ParsePaths(File.ReadAllText(targetPath));
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum build_print_list: не удалось прочитать " + targetPath + ": " + ex.Message);
        return new List<string>();
      }
    }

    private static string FormatDiff(PrintListDiff diff)
    {
      var sb = new StringBuilder();
      sb.Append("Состав сборки отличается от файла пакетной печати.");
      if (diff.OnlyInAssembly.Count > 0)
        sb.Append("\n\nНовые в сборке (нет в файле):\n").Append(JoinLimited(diff.OnlyInAssembly));
      if (diff.OnlyInFile.Count > 0)
        sb.Append("\n\nВ файле, но отсутствуют в сборке:\n").Append(JoinLimited(diff.OnlyInFile));
      return sb.ToString();
    }

    /// <summary>
    /// Хвост к финальному success-сообщению: сколько PDF не найдено рядом с чертежами.
    /// Пустая строка, если пропусков нет. Заменяет прежнее отдельное модальное окно,
    /// которое перед «Создан файл…» читалось как ложное «файл не обнаружен».
    /// </summary>
    private static string BuildNotFoundSuffix(int notFoundCount)
    {
      if (notFoundCount <= 0)
        return string.Empty;

      return "\n\nПропущено PDF (не найдены рядом с чертежом): " + notFoundCount;
    }

    private static string JoinLimited(IReadOnlyList<string> items)
    {
      var sb = new StringBuilder();
      int limit = Math.Min(items.Count, MaxListLines);
      for (int i = 0; i < limit; i++)
      {
        if (i > 0)
          sb.Append("\n");
        sb.Append(items[i]);
      }

      if (items.Count > MaxListLines)
        sb.Append("\n… и ещё ").Append(items.Count - MaxListLines);

      return sb.ToString();
    }

    private static string SafePathName(ModelDoc2 modelDoc)
    {
      try
      {
        return (modelDoc.GetPathName() ?? string.Empty).Trim();
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Помечает пробы <c>*.flist</c> устаревшими, чтобы метрика наличия/версии пересобралась
    /// после создания или синхронизации файла (иначе давление не снимется до следующего Save/Update сборки).
    /// </summary>
    private static void NotifyPrintListProbeStale()
    {
      try
      {
        Velum.SolidHomeostasis.VelumSolidProbeRefreshPlanner
            .MarkStale(Velum.SolidHomeostasis.VelumSolidProbeCategory.AssemblyPrintList);
      }
      catch
      {
        // Метрика среды не должна влиять на успех рецепта.
      }
    }

    /// <summary>
    /// Публикует обе FLIST-пробы сборки как «хорошо» прямо в снимок gate сразу после удачного
    /// создания/синхронизации файла. Рецепт только что записал <c>*.flist</c> и сверил его состав
    /// со сборкой — он авторитетно знает состояние, поэтому ждать COM-пересбора на пульсе не нужно.
    /// Без этого дешёвая проба наличия остаётся заложницей дорогой пробы устаревания: при таймауте
    /// скана состава на сетевом томе (<c>Z:\</c>) сбор снимка помечается partial-timeout и
    /// публикация отменяется целиком (gate=unchanged) → P10 продолжает держать bad-проба →
    /// состояние «Плохо» залипает до смены документа / кнопки «Н».
    /// </summary>
    private static void PublishPrintListProbesGoodInGate()
    {
      try
      {
        var values = new Dictionary<string, float>(StringComparer.Ordinal)
        {
          { Velum.SolidHomeostasis.VelumAssemblyFlistProbe.ProbeKeyFileExists,
            Velum.SolidHomeostasis.VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore },
          { Velum.SolidHomeostasis.VelumAssemblyFlistProbe.ProbeKeyIsOutdated,
            Velum.SolidHomeostasis.VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore }
        };
        var contexts = new Dictionary<string, Velum.SolidHomeostasis.VelumSolidProbeInfluenceContext>(StringComparer.Ordinal)
        {
          { Velum.SolidHomeostasis.VelumAssemblyFlistProbe.ProbeKeyFileExists,
            Velum.SolidHomeostasis.VelumSolidProbeInfluenceContext.BinaryNeutral },
          { Velum.SolidHomeostasis.VelumAssemblyFlistProbe.ProbeKeyIsOutdated,
            Velum.SolidHomeostasis.VelumSolidProbeInfluenceContext.BinaryNeutral }
        };
        Velum.SolidHomeostasis.VelumSolidEnvironmentGate
            .MergePublishedProbeValues(values, contexts);
      }
      catch
      {
        // Метрика среды не должна влиять на успех рецепта.
      }
    }
  }
}
