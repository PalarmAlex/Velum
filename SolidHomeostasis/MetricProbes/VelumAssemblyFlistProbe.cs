using System;
using System.Collections.Generic;
using System.IO;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.ReactiveCore.Export;

namespace Velum.SolidHomeostasis
{
  /// <summary>
  /// Пробы файла пакетной печати FinePrint <c>*.flist</c> активной сборки
  /// (<c>Velum.Assembly.Flist.FileExists</c> и <c>Velum.Assembly.Flist.IsOutdated</c>).
  /// <para>
  /// Обе пробы работают СТРОГО со сборкой: для чертежа, детали или отсутствующего документа они
  /// не опрашиваются (<see cref="VelumSolidWorksHomeostasisMetrics.IsProbeAllowedForDocumentContext"/>
  /// возвращает false), и оркестратор отпускает параметр P10.
  /// </para>
  /// <para>
  /// Сборка со свойством «Нужен чертеж = Нет» в метрике не учитывается: пакет чертежей для неё
  /// не собирается, поэтому пробы возвращают «хорошо» независимо от наличия <c>*.flist</c>.
  /// </para>
  /// <para>
  /// Пересбор выполняется только по категории <see cref="VelumSolidProbeCategory.AssemblyPrintList"/>:
  /// скан состава сборки дорогой, поэтому он привязан к событиям Save/Update сборки, смене документа,
  /// старту пульса и выполнению рецепта <c>build_print_list</c> — но НЕ к «тихой» пульсации.
  /// </para>
  /// </summary>
  internal static class VelumAssemblyFlistProbe
  {
    /// <summary>Ключ пробы «файл пакетной печати существует».</summary>
    internal const string ProbeKeyFileExists = "Velum.Assembly.Flist.FileExists";

    /// <summary>Ключ пробы «состав файла пакетной печати устарел».</summary>
    internal const string ProbeKeyIsOutdated = "Velum.Assembly.Flist.IsOutdated";

    /// <summary>true, если ключ относится к пробе файла пакетной печати.</summary>
    /// <param name="key">Ключ пробы.</param>
    /// <returns>true — ключ FLIST.</returns>
    internal static bool IsFlistProbeKey(string key)
    {
      string k = (key ?? string.Empty).Trim();
      return string.Equals(k, ProbeKeyFileExists, StringComparison.Ordinal)
          || string.Equals(k, ProbeKeyIsOutdated, StringComparison.Ordinal);
    }

    /// <summary>
    /// Опрашивает одну пробу <c>*.flist</c> по активной модели.
    /// Неприменимые случаи (не сборка, «Нужен чертеж = Нет», несохранённая сборка,
    /// нерешённые lightweight-компоненты, сбой скана) возвращают «хорошо», чтобы не создавать
    /// ложного давления; отсутствие файла фиксирует проба <see cref="ProbeKeyFileExists"/>.
    /// </summary>
    /// <param name="modelDoc">Активная модель (ожидается сохранённая сборка).</param>
    /// <param name="probeKey">Один из ключей <see cref="ProbeKeyFileExists"/> / <see cref="ProbeKeyIsOutdated"/>.</param>
    /// <param name="value">Значение 0…100 (шкала метрик среды).</param>
    /// <param name="detail">Пояснение для подсказки.</param>
    /// <returns>true, если ключ распознан и значение вычислено.</returns>
    internal static bool TrySample(ModelDoc2 modelDoc, string probeKey, out float value, out string detail)
    {
      value = VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
      detail = string.Empty;

      string key = (probeKey ?? string.Empty).Trim();
      bool isFileExists = string.Equals(key, ProbeKeyFileExists, StringComparison.Ordinal);
      bool isOutdated = string.Equals(key, ProbeKeyIsOutdated, StringComparison.Ordinal);
      if (!isFileExists && !isOutdated)
        return false;

      if (modelDoc == null || !IsAssembly(modelDoc))
      {
        // Не сборка — отпускаем давление (в оркестраторе проба дополнительно отфильтруется по контексту).
        detail = "FLIST:" + System.Environment.NewLine + "Применимо только при активной сборке.";
        return true;
      }

      // Явный «Нужен чертеж = Нет» у самой сборки — пакет чертежей для неё не собирается,
      // файл пакетной печати не требуется. Не учитываем сборку в метрике (не давим).
      if (VelumDrawingPathPropertyHelper.TryReadNeedDrawing(modelDoc, out bool needDrawing) && !needDrawing)
      {
        detail = "FLIST:" + System.Environment.NewLine +
                 "У сборки «Нужен чертеж = Нет» — пакет чертежей не требуется.";
        return true;
      }

      // Явный «Пакетная печать = Нет» у сборки — она исключена из пакетной печати,
      // файл *.flist для неё не требуется. Не учитываем сборку в метрике (не давим).
      if (VelumDrawingPathPropertyHelper.TryReadBatchPrint(modelDoc, out bool batchPrint) && !batchPrint)
      {
        detail = "FLIST:" + System.Environment.NewLine +
                 "У сборки «Пакетная печать = Нет» — пакет не требуется.";
        return true;
      }

      string assemblyPath = SafePathName(modelDoc);
      if (string.IsNullOrWhiteSpace(assemblyPath))
      {
        // Несохранённая сборка: каталог и имя неизвестны — искать файл негде. Не давим,
        // иначе метрика горела бы вечно до первого сохранения.
        detail = "FLIST:" + System.Environment.NewLine + "Сборка не сохранена — файл пакетной печати не проверяется.";
        return true;
      }

      string flistPath = BuildFlistPath(assemblyPath);
      if (string.IsNullOrWhiteSpace(flistPath))
      {
        detail = "FLIST:" + System.Environment.NewLine + "Не удалось определить путь файла пакетной печати из пути сборки.";
        return true;
      }

      // Трёхзначная проверка: таймаут (Unknown) на сетевом томе через VPN — НЕ «файла нет»
      // (см. DEBUG_CASEBOOK_1, случай 10 / E27). Иначе метрика ложно давила бы при живом файле.
      VelumPathExists.Result probe = VelumPathExists.Check(false, flistPath);
      if (probe == VelumPathExists.Result.Unknown)
      {
        detail = "FLIST:" + System.Environment.NewLine +
                 "Не удалось проверить файл пакетной печати (таймаут доступа) — давление не создаём.";
        value = VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
        return true;
      }

      bool exists = probe == VelumPathExists.Result.Yes;

      if (isFileExists)
      {
        if (exists)
        {
          detail = "FLIST (наличие):" + System.Environment.NewLine + "Файл найден: " + flistPath;
          value = VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
        }
        else
        {
          detail = "FLIST (наличие):" + System.Environment.NewLine +
                   "Файл пакетной печати не найден: " + flistPath;
          value = VelumSolidWorksHomeostasisMetrics.PartNoMaterialScore;
        }

        return true;
      }

      // IsOutdated.
      if (!exists)
      {
        // Файла нет — сверять нечего; давление уже даёт проба наличия. Не дублируем его.
        detail = "FLIST (версия):" + System.Environment.NewLine +
                 "Файл пакетной печати отсутствует — проверка состава не выполняется.";
        value = VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
        return true;
      }

      AssemblyDoc assemblyDoc = modelDoc as AssemblyDoc;
      if (assemblyDoc != null && VelumPrintListAssemblyScanner.CountUnresolvedLightweight(assemblyDoc) > 0)
      {
        // Состав раскрыт частично — скан дал бы ложное расхождение. Не проверяем, не меняем сборку.
        detail = "FLIST (версия):" + System.Environment.NewLine +
                 "В сборке есть нерешённые упрощённые компоненты — состав не проверяется (решите их и сохраните).";
        value = VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
        return true;
      }

      if (!VelumPrintListAssemblyScanner.TryScan(
              modelDoc, out VelumPrintListAssemblyScanner.ScanResult scan, out string scanError))
      {
        detail = "FLIST (версия):" + System.Environment.NewLine +
                 "Не удалось просканировать состав сборки: " + scanError;
        value = VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
        return true;
      }

      IReadOnlyList<string> filePaths = ReadFlistPaths(flistPath);
      PrintListDiff diff = VelumPrintListFlistRules.Compare(filePaths, scan.PdfPaths);

      if (diff.IsEmpty)
      {
        detail = "FLIST (версия):" + System.Environment.NewLine +
                 "Состав файла пакетной печати совпадает с составом сборки.";
        value = VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
      }
      else
      {
        detail = "FLIST (версия):" + System.Environment.NewLine +
                 "Состав файла пакетной печати расходится со сборкой:" + System.Environment.NewLine +
                 "в сборке и ещё нет в файле: " + diff.OnlyInAssembly.Count + System.Environment.NewLine +
                 "в файле, но нет в сборке: " + diff.OnlyInFile.Count;
        value = VelumSolidWorksHomeostasisMetrics.PartNoMaterialScore;
      }

      return true;
    }

    /// <summary>Собирает целевой путь <c>{каталог сборки}\{имя сборки}.flist</c>.</summary>
    /// <param name="assemblyPath">Путь сохранённой сборки.</param>
    /// <returns>Путь файла пакетной печати или пустая строка при недопустимом пути сборки.</returns>
    internal static string BuildFlistPath(string assemblyPath)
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

    private static bool IsAssembly(ModelDoc2 modelDoc)
    {
      try
      {
        return modelDoc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY;
      }
      catch
      {
        return false;
      }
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

    private static IReadOnlyList<string> ReadFlistPaths(string flistPath)
    {
      try
      {
        return VelumPrintListFlistRules.ParsePaths(File.ReadAllText(flistPath));
      }
      catch
      {
        return new List<string>();
      }
    }
  }
}
