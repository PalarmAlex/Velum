using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Velum.ReactiveCore.Export
{
  /// <summary>
  /// Чистая (без COM и файловой системы) логика файла пакетной печати FinePrint
  /// <c>*.flist</c>: сборка содержимого, разбор существующего файла и сравнение составов.
  /// Формат — INI-подобный, UTF-16LE; см. эталон <c>docs\Двухтрубная калитка 1200 СБ.flist</c>.
  /// </summary>
  internal static class VelumPrintListFlistRules
  {
    /// <summary>Версия формата FinePrint из эталонного файла.</summary>
    internal const string FormatVersion = "f7.0";

    /// <summary>Имя секции-шапки.</summary>
    internal const string HeaderSection = "FileList-PC";

    /// <summary>Префикс секций файлов (<c>F_0</c>, <c>F_1</c>, ...).</summary>
    internal const string FileSectionPrefix = "F_";

    // Служебные поля секции файла — константы из эталона (профиль/состояние FinePrint).
    private const string AttachmentsValue = "-1";
    private const string LastPrintTimeValue = "0";
    private const string PrintedValue = "0";
    private const string RcValue = "0x00000000";
    private const string RootValue = "91";
    private const string TypeValue = "\"File\",\"Waiting\"";

    private const string CrLf = "\r\n";

    /// <summary>
    /// Собирает текстовое содержимое <c>.flist</c> по списку путей PDF
    /// (порядок сохраняется). Кодировку (UTF-16LE) добавляет вызывающий при записи.
    /// </summary>
    /// <param name="pdfPaths">Пути к PDF; пустые/пробельные пропускаются.</param>
    /// <returns>Текст файла без BOM (CRLF-переносы).</returns>
    internal static string BuildContent(IReadOnlyList<string> pdfPaths)
    {
      var sb = new StringBuilder();
      sb.Append('[').Append(HeaderSection).Append(']').Append(CrLf);
      sb.Append("FLVersion=").Append(FormatVersion).Append(CrLf);

      List<string> paths = Sanitize(pdfPaths);
      sb.Append("Items=").Append(paths.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(CrLf);
      sb.Append(CrLf);

      for (int i = 0; i < paths.Count; i++)
      {
        sb.Append('[').Append(FileSectionPrefix).Append(i.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(']').Append(CrLf);
        sb.Append("Attachments=").Append(AttachmentsValue).Append(CrLf);
        sb.Append("LastPrintTime=").Append(LastPrintTimeValue).Append(CrLf);
        sb.Append("Path=\"").Append(paths[i]).Append('"').Append(CrLf);
        sb.Append("Printed=").Append(PrintedValue).Append(CrLf);
        sb.Append("Rc=").Append(RcValue).Append(CrLf);
        sb.Append("Root=").Append(RootValue).Append(CrLf);
        sb.Append("Type=").Append(TypeValue).Append(CrLf);
        if (i < paths.Count - 1)
          sb.Append(CrLf);
      }

      return sb.ToString();
    }

    /// <summary>
    /// Разбирает содержимое <c>.flist</c> и возвращает пути из секций <c>F_N</c> в порядке следования.
    /// Значения <c>Path</c> снимаются от внешних кавычек; прочие поля игнорируются.
    /// </summary>
    /// <param name="content">Текст файла.</param>
    /// <returns>Список путей (без кавычек).</returns>
    internal static IReadOnlyList<string> ParsePaths(string content)
    {
      var paths = new List<string>();
      if (string.IsNullOrEmpty(content))
        return paths;

      bool inFileSection = false;
      foreach (string rawLine in SplitLines(content))
      {
        string line = rawLine.Trim();
        if (line.Length == 0)
          continue;

        if (line[0] == '[' && line[line.Length - 1] == ']')
        {
          string section = line.Substring(1, line.Length - 2).Trim();
          inFileSection = section.StartsWith(FileSectionPrefix, StringComparison.OrdinalIgnoreCase);
          continue;
        }

        if (!inFileSection)
          continue;

        int eq = line.IndexOf('=');
        if (eq <= 0)
          continue;

        string key = line.Substring(0, eq).Trim();
        if (!string.Equals(key, "Path", StringComparison.OrdinalIgnoreCase))
          continue;

        string value = Unquote(line.Substring(eq + 1).Trim());
        if (!string.IsNullOrWhiteSpace(value))
          paths.Add(value);
      }

      return paths;
    }

    /// <summary>
    /// Сравнивает составы (пути из файла и текущие пути сборки) по нормализованному виду.
    /// </summary>
    /// <param name="filePaths">Пути, уже записанные в <c>.flist</c>.</param>
    /// <param name="assemblyPaths">Текущие пути, полученные сканированием сборки.</param>
    /// <returns>Расхождение: только в файле / только в сборке; флаг идентичности.</returns>
    internal static PrintListDiff Compare(
        IReadOnlyList<string> filePaths,
        IReadOnlyList<string> assemblyPaths)
    {
      var fileKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (string p in filePaths ?? Array.Empty<string>())
      {
        string key = Normalize(p);
        if (key.Length > 0 && !fileKeys.ContainsKey(key))
          fileKeys[key] = p;
      }

      var assemblyKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (string p in assemblyPaths ?? Array.Empty<string>())
      {
        string key = Normalize(p);
        if (key.Length > 0 && !assemblyKeys.ContainsKey(key))
          assemblyKeys[key] = p;
      }

      var onlyInFile = new List<string>();
      var onlyInAssembly = new List<string>();

      foreach (KeyValuePair<string, string> kv in fileKeys)
      {
        if (!assemblyKeys.ContainsKey(kv.Key))
          onlyInFile.Add(kv.Value);
      }

      foreach (KeyValuePair<string, string> kv in assemblyKeys)
      {
        if (!fileKeys.ContainsKey(kv.Key))
          onlyInAssembly.Add(kv.Value);
      }

      return new PrintListDiff(onlyInFile, onlyInAssembly);
    }

    /// <summary>
    /// Нормализует путь для сравнения: слэши, удаление артефактов (<c>GetFullPath</c>),
    /// регистронезависимый ключ. Непарсинг — возвращает очищенную исходную строку.
    /// </summary>
    /// <param name="path">Исходный путь.</param>
    /// <returns>Ключ сравнения (может быть пустым).</returns>
    internal static string Normalize(string path)
    {
      if (string.IsNullOrWhiteSpace(path))
        return string.Empty;

      string value = path.Trim().Replace('/', '\\');
      try
      {
        value = Path.GetFullPath(value);
      }
      catch
      {
        // Недопустимый/относительный путь — сравниваем как есть (в верхнем регистре не приводим,
        // сравнение и так OrdinalIgnoreCase).
      }

      return value.TrimEnd('\\');
    }

    private static List<string> Sanitize(IReadOnlyList<string> pdfPaths)
    {
      var result = new List<string>();
      if (pdfPaths == null)
        return result;

      foreach (string p in pdfPaths)
      {
        if (!string.IsNullOrWhiteSpace(p))
          result.Add(p.Trim());
      }

      return result;
    }

    private static IEnumerable<string> SplitLines(string content)
    {
      return content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
    }

    private static string Unquote(string value)
    {
      if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
        return value.Substring(1, value.Length - 2);
      return value;
    }
  }

  /// <summary>Результат сравнения состава <c>.flist</c> с текущим составом сборки.</summary>
  internal sealed class PrintListDiff
  {
    /// <summary>Создаёт результат сравнения.</summary>
    /// <param name="onlyInFile">Пути, присутствующие только в файле (в сборке пропали).</param>
    /// <param name="onlyInAssembly">Пути, присутствующие только в сборке (ещё не в файле).</param>
    internal PrintListDiff(IReadOnlyList<string> onlyInFile, IReadOnlyList<string> onlyInAssembly)
    {
      OnlyInFile = onlyInFile ?? new List<string>();
      OnlyInAssembly = onlyInAssembly ?? new List<string>();
    }

    /// <summary>Есть ли расхождения между файлом и сборкой.</summary>
    internal bool IsEmpty => OnlyInFile.Count == 0 && OnlyInAssembly.Count == 0;

    /// <summary>Пути только в файле (устаревшие в сборке).</summary>
    internal IReadOnlyList<string> OnlyInFile { get; }

    /// <summary>Пути только в сборке (новые, отсутствуют в файле).</summary>
    internal IReadOnlyList<string> OnlyInAssembly { get; }
  }
}
