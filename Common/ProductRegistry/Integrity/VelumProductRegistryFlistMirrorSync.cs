using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.ReactiveCore.Export;

namespace Velum.UI.ProductRegistry
{
  /// <summary>
  /// Синхронизация зеркал файла пакетной печати (*.flist) из COM в реестр.
  /// Вызывается из OnModelFileSavePostNotify при сохранении .sldasm.
  /// <para>
  /// Зеркала FlistFileExists и FlistOutdated заполняются на момент сохранения сборки.
  /// Фоновый флот-сканер (VelumProductRegistryFlistFleetScanner) читает только эти
  /// поля — файлы не поднимаются и не сканируются.
  /// </para>
  /// </summary>
  internal static class VelumProductRegistryFlistMirrorSync
  {
    private static readonly object DiskSyncGate = new object();

    /// <summary>
    /// Синхронизация зеркал FLIST для сохранённой сборки.
    /// Вызывается сразу после обновления штампов при сохранении.
    /// </summary>
    internal static void TrySyncAfterSave(ModelDoc2 modelDoc)
    {
      if (modelDoc == null)
        return;

      try
      {
        int docType = modelDoc.GetType();
        if (docType != (int)swDocumentTypes_e.swDocASSEMBLY)
          return;

        string path = VelumProductRegistryStore.NormalizeFilePathKey(modelDoc.GetPathName());
        if (string.IsNullOrEmpty(path))
          return;

        lock (DiskSyncGate)
        {
          TrySyncAssembly(modelDoc, path);
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum registry flist mirror sync after save: " + ex.Message);
      }
    }

    /// <summary>
    /// Записывает зеркала FLIST из уже известного состояния файла и состава
    /// (например, после рецепта «Файл пакетной печати», где скан и сравнение уже выполнены —
    /// повторно сборку не сканируем).
    /// </summary>
    /// <param name="assemblyPath">Путь сохранённой сборки.</param>
    /// <param name="fileExists">Существует ли <c>*.flist</c> сейчас.</param>
    /// <param name="outdated">Расходится ли состав (null — файла нет / не проверялось).</param>
    internal static void TrySyncFromKnownState(string assemblyPath, bool fileExists, bool? outdated)
    {
      if (string.IsNullOrWhiteSpace(assemblyPath))
        return;

      try
      {
        string path = VelumProductRegistryStore.NormalizeFilePathKey(assemblyPath);
        if (string.IsNullOrEmpty(path))
          return;

        lock (DiskSyncGate)
        {
          UpsertFlistMirrors(path, fileExists, outdated);
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum registry flist mirror sync known state: " + ex.Message);
      }
    }

    /// <summary>
    /// Сканирует сборку и записывает зеркала FLIST в реестр.
    /// </summary>
    private static void TrySyncAssembly(ModelDoc2 modelDoc, string assemblyPath)
    {
      string ext = VelumProductRegistryStore.GetDocumentTypeKey(assemblyPath);
      if (!string.Equals(ext, ".sldasm", StringComparison.OrdinalIgnoreCase))
        return;

      AssemblyDoc assemblyDoc = modelDoc as AssemblyDoc;
      if (assemblyDoc == null)
        return;

      // Сборка с явным «Нужен чертеж = Нет» не требует пакета чертежей: снимаем зеркала
      // в состояние «проблемы нет», чтобы флот-сканер не держал FLIST-проблему.
      if (VelumDrawingPathPropertyHelper.TryReadNeedDrawing(modelDoc, out bool needDrawing) && !needDrawing)
      {
        UpsertFlistMirrors(assemblyPath, true, null);
        Logger.Info(
            "Velum registry flist mirror: у сборки «Нужен чертеж = Нет» — пакет не требуется: " +
            assemblyPath);
        return;
      }

      // Сборка с явным «Пакетная печать = Нет» исключена из пакетной печати: снимаем зеркала
      // в состояние «проблемы нет», чтобы флот-сканер не держал FLIST-проблему.
      if (VelumDrawingPathPropertyHelper.TryReadBatchPrint(modelDoc, out bool batchPrint) && !batchPrint)
      {
        UpsertFlistMirrors(assemblyPath, true, null);
        Logger.Info(
            "Velum registry flist mirror: у сборки «Пакетная печать = Нет» — пакет не требуется: " +
            assemblyPath);
        return;
      }

      // Определяем путь flist-файла.
      string flistPath = BuildFlistPath(assemblyPath);
      if (string.IsNullOrEmpty(flistPath))
        return;

      // Проверяем наличие файла (дешёвая проверка через VelumPathExists).
      bool fileExists = VelumPathExists.FileExists(flistPath);

      // Если файла нет — пишем зеркало отсутствия.
      if (!fileExists)
      {
        UpsertFlistMirrors(assemblyPath, false, null);
        return;
      }

      // НЕ решаем lightweight-компоненты и НЕ перестраиваем сборку. Post-save хук обязан
      // быть read-only: ResolveAllLightWeightComponents + EditRebuild3 поднимают
      // GetUpdateStamp сборки, который на следующем сохранении пишется в ModelGeometryStamp
      // сборки и ложно помечает PDF чертежа сборки «устаревшим» (метрика «PDF устарел»
      // без реальной правки геометрии). При частично раскрытом составе версию не проверяем —
      // так же, как это делает проба VelumAssemblyFlistProbe.
      if (VelumPrintListAssemblyScanner.CountUnresolvedLightweight(assemblyDoc) > 0)
      {
        UpsertFlistMirrors(assemblyPath, true, null);
        Logger.Info(
            "Velum registry flist mirror: нерешённые lightweight-компоненты — состав не проверяется: " +
            assemblyPath);
        return;
      }

      // Сканируем состав сборки (PDF-пути компонентов с NeedDrawing=Yes).
      if (!VelumPrintListAssemblyScanner.TryScan(modelDoc, out VelumPrintListAssemblyScanner.ScanResult scan,
              out string scanError))
      {
        Logger.Warning("Velum flist mirror: scan failed: " + scanError);
        return;
      }

      // Файл есть — читаем его состав и сравниваем со сканом сборки.
      IReadOnlyList<string> filePaths = ReadFlistPaths(flistPath);
      PrintListDiff diff = VelumPrintListFlistRules.Compare(filePaths, scan.PdfPaths);

      // diff.IsEmpty == true означает, что состав совпадает.
      UpsertFlistMirrors(assemblyPath, true, !diff.IsEmpty);

      Logger.Info(
          "Velum registry flist mirror synced: path=\"" + assemblyPath +
          "\" fileExists=" + fileExists + " outdated=" + !diff.IsEmpty +
          " assemblyItems=" + scan.PdfPaths.Count + " fileItems=" + filePaths.Count);
    }

    /// <summary>
    /// Обновляет зеркала FLIST в реестре для указанной сборки.
    /// </summary>
    private static void UpsertFlistMirrors(string assemblyPath, bool fileExists, bool? outdated)
    {
      try
      {
        var store = new VelumProductRegistryStore();
        store.Load();

        VelumProductItem item = store.FindItemByFilePath(assemblyPath);
        if (item == null)
          return;

        bool changed = false;

        // Обновляем FlistFileExists, если значение изменилось.
        if (item.FlistFileExists != fileExists)
        {
          item.FlistFileExists = fileExists;
          changed = true;
        }

        // Обновляем FlistOutdated, если значение изменилось.
        // Если файла нет, outdated = null (бессмысленно).
        bool? expectedOutdated = fileExists ? outdated : (bool?)null;
        if (item.FlistOutdated != expectedOutdated)
        {
          item.FlistOutdated = expectedOutdated;
          changed = true;
        }

        if (changed)
        {
          store.UpdateItem(item, persist: true);
          VelumProductRegistryIntegrityScheduler.NotifyRegistryChanged();
          Logger.Info(
              "Velum registry flist mirrors updated: assemblyPath=\"" + assemblyPath +
              "\" fileExists=" + fileExists + " outdated=" + (outdated?.ToString() ?? "null"));
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum registry flist mirror upsert: " + ex.Message);
      }
    }

    /// <summary>Собирает целевой путь <c>{каталог сборки}\{имя сборки}.flist</c>.</summary>
    private static string BuildFlistPath(string assemblyPath)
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

    /// <summary>Читает пути из существующего <c>.flist</c> (ошибка чтения → пустой список).</summary>
    private static IReadOnlyList<string> ReadFlistPaths(string targetPath)
    {
      try
      {
        return VelumPrintListFlistRules.ParsePaths(File.ReadAllText(targetPath));
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum flist mirror: не удалось прочитать " + targetPath + ": " + ex.Message);
        return new List<string>();
      }
    }
  }
}
