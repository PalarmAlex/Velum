using System;
using System.IO;

namespace Velum.UI.ProductRegistry
{
  /// <summary>
  /// Чистые (без COM, файловой системы и реестра) правила определения типа файла
  /// реестра по расширению. Вынесено из <see cref="VelumProductRegistryIntegrityRules"/>,
  /// чтобы регресс-тест мог линковать класс без внешних зависимостей.
  /// </summary>
  internal static class VelumProductRegistryExtensionRules
  {
    internal static bool IsPartOrAssemblyPath(string filePath)
    {
      string ext = GetExtension(filePath);
      return string.Equals(ext, ".sldprt", StringComparison.OrdinalIgnoreCase)
          || string.Equals(ext, ".sldasm", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsPartPath(string filePath)
    {
      return string.Equals(GetExtension(filePath), ".sldprt", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsAssemblyPath(string filePath)
    {
      return string.Equals(GetExtension(filePath), ".sldasm", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsDrawingPath(string filePath)
    {
      return string.Equals(GetExtension(filePath), ".slddrw", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsPdfPath(string filePath)
    {
      return string.Equals(GetExtension(filePath), ".pdf", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsDxfPath(string filePath)
    {
      return string.Equals(GetExtension(filePath), ".dxf", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Файл пакетной печати FinePrint (*.flist) сборки.</summary>
    internal static bool IsFlistPath(string filePath)
    {
      return string.Equals(GetExtension(filePath), ".flist", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Чертёж, PDF, DXF или файл пакетной печати (*.flist) — цели копирования
    /// «Наименование» с одноименной детали/сборки. Для *.flist ключ сопоставления
    /// совпадает с именем сборки (файл лежит рядом со сборкой как «ИмяСборки.flist»),
    /// поэтому отсечки по «:» (как у DXF) не требуется.
    /// </summary>
    internal static bool IsRelatedDocumentPath(string filePath)
    {
      return IsDrawingPath(filePath) || IsPdfPath(filePath) || IsDxfPath(filePath)
          || IsFlistPath(filePath);
    }

    internal static string GetExtension(string filePath)
    {
      // Расширение не зависит от корневого каталога — полная нормализация
      // (развертывание относительного пути + GetFullPath) здесь не нужна:
      // она читала Settings.xml/резолвила корень на каждую проверку типа.
      string path = (filePath ?? string.Empty).Trim();
      // Литералы — с ДВУМЯ обратными слэшами: одиночный «\» делает префикс
      // недостижимым (мёртвый код), см. CASEBOOK-2, случай 23.
      if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        path = @"\\" + path.Substring(8);
      else if (path.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
        path = path.Substring(4);

      if (string.IsNullOrEmpty(path))
        return string.Empty;
      try
      {
        return (Path.GetExtension(path) ?? string.Empty).Trim().ToLowerInvariant();
      }
      catch
      {
        return string.Empty;
      }
    }
  }
}
