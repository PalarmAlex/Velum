using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Append-only лог исходов реплеев <c>replay_results.jsonl</c> (§5.1 ТЗ
  /// <c>velum_tz_cadops_replay.md</c>). Сырьё для будущего <c>Effect</c>/<c>Count</c>
  /// в правилах с эффективностью (L2, §5.3): в MVP файл никто не читает, кроме ручного
  /// анализа, но пропускать запись нельзя — без знака эффекта CadOps остаётся
  /// копировальной машиной.
  /// </summary>
  /// <remarks>
  /// Файл пишется только дописыванием (одна строка — один результат); существующее
  /// содержимое не переписывается и не перечитывается целиком. Ошибка записи не должна
  /// ронять реплей: результат возвращается через <see cref="Append"/>.
  /// </remarks>
  internal static class CadReplayResultsLog
  {
    /// <summary>Имя файла лога исходов реплеев.</summary>
    internal const string FileName = "replay_results.jsonl";

    /// <summary>Имя каталога сессий и логов реплея в данных Velum.</summary>
    internal const string FolderName = "CadSessions";

    /// <summary>
    /// Путь к файлу лога исходов по каталогу данных Velum.
    /// </summary>
    /// <param name="dataFolder">Каталог данных (обычно <c>%ProgramData%\VELUM</c>).</param>
    /// <returns>Полный путь к <c>replay_results.jsonl</c>.</returns>
    internal static string ResolvePath(string dataFolder)
    {
      string root = string.IsNullOrEmpty(dataFolder) ? string.Empty : dataFolder;
      return Path.Combine(Path.Combine(root, FolderName), FileName);
    }

    /// <summary>
    /// Дописывает результат реплея в лог исходов. Каталог создаётся при необходимости.
    /// </summary>
    /// <param name="path">Полный путь к файлу лога.</param>
    /// <param name="outcome">Результат реплея.</param>
    /// <returns><c>true</c>, если строка записана.</returns>
    internal static bool Append(string path, CadReplayOutcome outcome)
    {
      if (string.IsNullOrEmpty(path) || outcome == null)
        return false;

      try
      {
        string folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
          Directory.CreateDirectory(folder);

        File.AppendAllText(path, outcome.ToJsonLine() + Environment.NewLine, Encoding.UTF8);
        return true;
      }
      catch (Exception)
      {
        // Лог исходов — вспомогательный: сбой записи не должен прерывать реплей.
        return false;
      }
    }

    /// <summary>
    /// Читает строки лога исходов (для ручного анализа и отладки). Отсутствующий файл —
    /// пустой список, а не ошибка: до первого реплея файла ещё нет.
    /// </summary>
    /// <param name="path">Полный путь к файлу лога.</param>
    /// <returns>Строки файла; пустой список, если файла нет.</returns>
    internal static List<string> ReadLines(string path)
    {
      var lines = new List<string>();
      if (string.IsNullOrEmpty(path) || !File.Exists(path))
        return lines;

      try
      {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
        {
          string line;
          while ((line = reader.ReadLine()) != null)
          {
            if (line.Trim().Length > 0)
              lines.Add(line);
          }
        }
      }
      catch (Exception)
      {
        // Недочитанный хвост не должен ронять вызывающий код.
      }

      return lines;
    }

    /// <summary>
    /// Текущее время в формате поля <c>ts</c> лога исходов (UTC, ISO-8601 без дробей).
    /// </summary>
    /// <returns>Строка времени.</returns>
    internal static string CurrentTimestampUtc()
    {
      return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }
  }
}