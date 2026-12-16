using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Реестр provenance CAD-сессий (§3.6 ТЗ <c>velum_tz_cadops_replay.md</c>).
  /// Ключуется по токен-последовательности, хранит sessionId, диапазон seq операций,
  /// fingerprint последней операции и словарь параметров экземпляра.
  /// </summary>
  /// <remarks>
  /// Файл хранится в каталоге данных Velum. Запись — при завершении сессии;
  /// чтение — при ре-индексации после ClearAllTrees (§3.6).
  /// Формат: JSON Lines, одна запись на сессию.
  /// </remarks>
  internal sealed class CadProvenanceRegistry
  {
    /// <summary>Имя файла реестра provenance.</summary>
    private const string FileName = "cad_provenance.jsonl";

    /// <summary>Полный путь к файлу реестра.</summary>
    private readonly string _filePath;

    /// <summary>Кэш записей в памяти: tokenSequence → запись.</summary>
    private readonly Dictionary<string, CadProvenanceEntry> _entries = new Dictionary<string, CadProvenanceEntry>(StringComparer.Ordinal);

    /// <summary>
    /// Создаёт реестр provenance по каталогу данных Velum.
    /// </summary>
    /// <param name="dataFolder">Каталог данных (<c>%ProgramData%\VELUM</c>).</param>
    internal CadProvenanceRegistry(string dataFolder)
    {
      string root = string.IsNullOrEmpty(dataFolder) ? string.Empty : dataFolder;
      _filePath = Path.Combine(Path.Combine(root, CadReplayResultsLog.FolderName), FileName);
      Load();
    }

    /// <summary>
    /// Загружает существующие записи из файла.
    /// </summary>
    private void Load()
    {
      if (string.IsNullOrEmpty(_filePath) || !File.Exists(_filePath))
        return;

      try
      {
        using (var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
        {
          string line;
          while ((line = reader.ReadLine()) != null)
          {
            if (string.IsNullOrWhiteSpace(line))
              continue;

            try
            {
              var entry = DeserializeEntry(line);
              if (entry != null && !string.IsNullOrEmpty(entry.TokenSequence))
                _entries[entry.TokenSequence] = entry;
            }
            catch (Exception)
            {
              // Битая строка — пропускаем, не роняем весь реестр.
            }
          }
        }
      }
      catch (Exception)
      {
        // Ошибка чтения — реестр начнётся с пустого состояния.
      }
    }

    /// <summary>
    /// Добавляет или обновляет запись provenance для сессии.
    /// Если запись с таким же tokenSequence уже существует — обновляет.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="tokenSequence">Токен-последовательность (ключ реестра).</param>
    /// <param name="seqMin">Минимальный seq операции в сессии.</param>
    /// <param name="seqMax">Максимальный seq операции в сессии.</param>
    /// <param name="fingerprint">Fingerprint последней операции.</param>
    /// <param name="parameters">Словарь параметров экземпляра (expr-значения).</param>
    internal void Upsert(
        string sessionId,
        string tokenSequence,
        int seqMin,
        int seqMax,
        string fingerprint,
        Dictionary<string, string> parameters)
    {
      Upsert(sessionId, tokenSequence, seqMin, seqMax, fingerprint, parameters, null);
    }

    /// <summary>
    /// Добавляет или обновляет запись provenance с пометкой пропуска эпизода (§3.7):
    /// <c>episode_skipped</c> хранится в реестре, чтобы пропуск был виден при разборе.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="tokenSequence">Токен-последовательность (ключ реестра).</param>
    /// <param name="seqMin">Минимальный seq операции в сессии.</param>
    /// <param name="seqMax">Максимальный seq операции в сессии.</param>
    /// <param name="fingerprint">Fingerprint последней операции.</param>
    /// <param name="parameters">Словарь параметров экземпляра (expr-значения).</param>
    /// <param name="episodeSkipped">Причина пропуска эпизода (<c>null</c> — эпизод записан).</param>
    internal void Upsert(
        string sessionId,
        string tokenSequence,
        int seqMin,
        int seqMax,
        string fingerprint,
        Dictionary<string, string> parameters,
        string episodeSkipped)
    {
      if (string.IsNullOrEmpty(tokenSequence))
        return;

      var entry = new CadProvenanceEntry
      {
        SessionId = sessionId,
        TokenSequence = tokenSequence,
        SeqMin = seqMin,
        SeqMax = seqMax,
        Fingerprint = fingerprint ?? string.Empty,
        Parameters = parameters,
        EpisodeSkipped = episodeSkipped ?? string.Empty
      };

      _entries[tokenSequence] = entry;
      Save();
    }

    /// <summary>
    /// Находит запись по sessionId.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <returns>Запись или null, если не найдена.</returns>
    internal CadProvenanceEntry FindBySessionId(string sessionId)
    {
      if (string.IsNullOrEmpty(sessionId))
        return null;

      foreach (var kvp in _entries)
      {
        if (string.Equals(kvp.Value.SessionId, sessionId, StringComparison.Ordinal))
          return kvp.Value;
      }

      return null;
    }

    /// <summary>
    /// Находит запись по tokenSequence.
    /// </summary>
    /// <param name="tokenSequence">Токен-последовательность.</param>
    /// <returns>Запись или null, если не найдена.</returns>
    internal CadProvenanceEntry FindByTokenSequence(string tokenSequence)
    {
      if (string.IsNullOrEmpty(tokenSequence))
        return null;

      _entries.TryGetValue(tokenSequence, out var entry);
      return entry;
    }

    /// <summary>
    /// Ре-индексация (§3.6): восстанавливает привязки ID фраз ↔ запись реестра
    /// по повторному проходу логов. Источник истины — логи; дерево — перестраиваемый индекс.
    /// </summary>
    /// <param name="logPath">Путь к JSONL-файлу лога сессии.</param>
    /// <returns>Обновлённая запись provenance или null при ошибке.</returns>
    internal CadProvenanceEntry ReindexFromFile(string logPath)
    {
      if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath))
        return null;

      var parsed = CadLogParser.ParseFile(logPath);
      if (parsed == null || parsed.HasErrors || parsed.Header == null)
        return null;

      string sessionId = parsed.Header.SessionId;
      List<string> tokens = CadLogTokenizer.TokenizeSession(parsed);
      string tokenSequence = CadLogTokenizer.BuildPattern(tokens);

      if (string.IsNullOrEmpty(tokenSequence))
        return null;

      // Находим min/max seq операций.
      int seqMin = int.MaxValue;
      int seqMax = int.MinValue;
      string lastFingerprint = string.Empty;

      foreach (CadLogRecord record in parsed.Operations)
      {
        if (record.Seq < seqMin)
          seqMin = record.Seq;
        if (record.Seq > seqMax)
          seqMax = record.Seq;
        if (!string.IsNullOrEmpty(record.FingerprintAfter?.Raw))
          lastFingerprint = record.FingerprintAfter.Raw;
      }

      if (seqMin == int.MaxValue)
        seqMin = 0;
      if (seqMax == int.MinValue)
        seqMax = 0;

      var entry = new CadProvenanceEntry
      {
        SessionId = sessionId,
        TokenSequence = tokenSequence,
        SeqMin = seqMin,
        SeqMax = seqMax,
        Fingerprint = lastFingerprint,
        Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
      };

      _entries[tokenSequence] = entry;
      Save();
      return entry;
    }

    /// <summary>
    /// Сохраняет кэш в файл (переписывает целиком).
    /// </summary>
    private void Save()
    {
      if (string.IsNullOrEmpty(_filePath))
        return;

      try
      {
        string folder = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(folder))
          Directory.CreateDirectory(folder);

        var builder = new StringBuilder();
        foreach (var kvp in _entries)
        {
          builder.Append(SerializeEntry(kvp.Value)).Append(Environment.NewLine);
        }

        File.WriteAllText(_filePath, builder.ToString(), new UTF8Encoding(false));
      }
      catch (Exception)
      {
        // Сбой записи реестра не должен ронять вызывающий код.
      }
    }

    /// <summary>Сериализует запись в строку JSON Lines.</summary>
    private static string SerializeEntry(CadProvenanceEntry entry)
    {
      var payload = new Dictionary<string, object>
      {
        { "sessionId", entry.SessionId ?? string.Empty },
        { "tokenSequence", entry.TokenSequence ?? string.Empty },
        { "seqMin", entry.SeqMin },
        { "seqMax", entry.SeqMax },
        { "fingerprint", entry.Fingerprint ?? string.Empty }
      };

      if (!string.IsNullOrEmpty(entry.EpisodeSkipped))
        payload["episode_skipped"] = entry.EpisodeSkipped;

      if (entry.Parameters != null && entry.Parameters.Count > 0)
      {
        var paramDict = new Dictionary<string, string>();
        foreach (var kvp in entry.Parameters)
          paramDict[kvp.Key] = kvp.Value;
        payload["parameters"] = paramDict;
      }

      return JsonConvert.SerializeObject(payload);
    }

    /// <summary>Десериализует строку JSON Lines в запись.</summary>
    private static CadProvenanceEntry DeserializeEntry(string line)
    {
      try
      {
        var json = JObject.Parse(line);
        var entry = new CadProvenanceEntry
        {
          SessionId = json["sessionId"]?.ToString() ?? string.Empty,
          TokenSequence = json["tokenSequence"]?.ToString() ?? string.Empty,
          SeqMin = json["seqMin"]?.Value<int>() ?? 0,
          SeqMax = json["seqMax"]?.Value<int>() ?? 0,
          Fingerprint = json["fingerprint"]?.ToString() ?? string.Empty,
          EpisodeSkipped = json["episode_skipped"]?.ToString() ?? string.Empty
        };

        JObject paramsJson = json["parameters"] as JObject;
        if (paramsJson != null)
        {
          entry.Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
          foreach (var prop in paramsJson.Properties())
          {
            entry.Parameters[prop.Name] = prop.Value?.ToString() ?? string.Empty;
          }
        }

        return entry;
      }
      catch (Exception)
      {
        return null;
      }
    }
  }

  /// <summary>
  /// Запись реестра provenance одной CAD-сессии.
  /// </summary>
  internal sealed class CadProvenanceEntry
  {
    /// <summary>Идентификатор сессии.</summary>
    public string SessionId { get; set; }

    /// <summary>Токен-последовательность (ключ реестра).</summary>
    public string TokenSequence { get; set; }

    /// <summary>Минимальный seq операции.</summary>
    public int SeqMin { get; set; }

    /// <summary>Максимальный seq операции.</summary>
    public int SeqMax { get; set; }

    /// <summary>Fingerprint последней операции.</summary>
    public string Fingerprint { get; set; }

    /// <summary>Словарь параметров экземпляра (expr-значения).</summary>
    public Dictionary<string, string> Parameters { get; set; }

    /// <summary>
    /// Причина пропуска записи эпизода (<see cref="CadSessionImageRules.SkipNoTrigger"/>,
    /// <see cref="CadSessionImageRules.SkipStageBelow4"/>, …); пусто — эпизод записан.
    /// </summary>
    public string EpisodeSkipped { get; set; }
  }
}
