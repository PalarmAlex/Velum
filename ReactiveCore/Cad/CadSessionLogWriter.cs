using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Писатель JSONL-лога живой Cad-сессии (Слой 2 ТЗ <c>velum_tz_cadops_replay.md</c>).
  /// Держит состояние сессии: порядковый <c>seq</c>, счётчики собственных ID,
  /// признак <c>dirty</c> после ручной правки мимо DSL. Файл append-only:
  /// одна строка — одна запись; единственная перезапись — допись <c>imageId</c>
  /// в <c>session_header</c> при завершении сессии.
  /// </summary>
  /// <remarks>
  /// Без COM и WinForms — линкуется в тестовый проект. Снимаемые из SolidWorks данные
  /// (DSL эскиза, отпечаток геометрии) писателю передаёт вызывающий код как готовые модели;
  /// писатель отвечает только за контракт лога.
  /// </remarks>
  internal sealed class CadSessionLogWriter
  {
    private readonly List<string> _lines = new List<string>();
    private int _seq;
    private int _sketchOrdinal;
    private int _featureOrdinal;
    private int _manualPatchOrdinal;

    /// <summary>Идентификатор сессии (<c>s_YYYYMMDD_HHMM</c>).</summary>
    public string SessionId { get; private set; }

    /// <summary>Полный путь к файлу лога.</summary>
    public string FilePath { get; private set; }

    /// <summary>Заголовок сессии (пишется первой строкой файла).</summary>
    public CadSessionHeader Header { get; private set; }

    /// <summary>Помечена ли сессия как <c>dirty</c> (были ручные правки мимо DSL).</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Число записанных операций (без заголовка и ручных правок).</summary>
    public int OperationCount { get; private set; }

    /// <summary>Число записей <c>manual_patch</c>.</summary>
    public int ManualPatchCount { get; private set; }

    /// <summary>Последний выданный порядковый номер записи.</summary>
    public int LastSeq
    {
      get { return _seq; }
    }

    /// <summary>
    /// Начинает новую сессию: формирует заголовок и пишет его в новый файл лога.
    /// Существующий файл с тем же именем переименовывается в <c>*.bak</c> — история
    /// предыдущей сессии не затирается (имя сессии минутное).
    /// </summary>
    /// <param name="dataFolder">Каталог данных Velum (<c>%ProgramData%\VELUM</c>).</param>
    /// <param name="sessionId">Идентификатор сессии; пустой — генерируется по текущему времени.</param>
    /// <param name="template">Шаблон, из которого создана деталь.</param>
    /// <param name="swVersion">Версия SolidWorks.</param>
    /// <param name="agentMode">Режим агента во время сессии.</param>
    /// <param name="createdUtc">Время создания сессии (UTC, ISO-8601).</param>
    /// <returns>Писатель, готовый принимать записи.</returns>
    internal static CadSessionLogWriter Start(
        string dataFolder,
        string sessionId,
        string template,
        string swVersion,
        string agentMode,
        string createdUtc)
    {
      DateTime now = DateTime.UtcNow;
      string id = string.IsNullOrEmpty(sessionId) ? CadSessionLogRules.BuildSessionId(now) : sessionId;

      var header = new CadSessionHeader
      {
        SessionId = id,
        Template = template ?? string.Empty,
        SwVersion = swVersion ?? string.Empty,
        AgentMode = agentMode ?? string.Empty,
        Format = CadLogParser.ExpectedFormat,
        CreatedUtc = string.IsNullOrEmpty(createdUtc)
            ? now.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)
            : createdUtc
      };

      var writer = new CadSessionLogWriter
      {
        SessionId = id,
        Header = header,
        FilePath = CadSessionLogRules.ResolvePath(dataFolder, id)
      };

      writer._lines.Add(CadSessionLogRules.SerializeHeader(header));
      writer.Flush();
      return writer;
    }

    /// <summary>
    /// Добавляет запись операции (<c>type:"op"</c>). <c>seq</c> и собственный ID
    /// назначаются автоматически по виду операции (<c>sk_001</c>/<c>ft_001</c>),
    /// если вызывающий код их не задал.
    /// </summary>
    /// <param name="record">Запись операции с DSL/параметрами.</param>
    /// <returns>Запись с назначенными <c>Seq</c> и <c>Id</c>.</returns>
    internal CadLogRecord AppendOperation(CadLogRecord record)
    {
      if (record == null)
        throw new ArgumentNullException("record");

      if (record.Seq <= 0)
        record.Seq = ++_seq;
      else if (record.Seq > _seq)
        _seq = record.Seq;

      if (string.IsNullOrEmpty(record.Id))
      {
        string prefix = CadSessionLogRules.OperationIdPrefix(record.Op);
        if (string.Equals(prefix, "sk_", StringComparison.Ordinal))
          record.Id = CadSessionLogRules.BuildOperationId(record.Op, ++_sketchOrdinal);
        else if (string.Equals(prefix, "ft_", StringComparison.Ordinal))
          record.Id = CadSessionLogRules.BuildOperationId(record.Op, ++_featureOrdinal);
      }

      if (record.Sketch != null)
      {
        if (string.IsNullOrEmpty(record.Sketch.Id))
          record.Sketch.Id = record.Id;
        if (string.IsNullOrEmpty(record.Sketch.Plane))
          record.Sketch.Plane = record.Plane;
      }

      _lines.Add(CadSessionLogRules.SerializeOperation(record));
      OperationCount++;
      Flush();
      return record;
    }

    /// <summary>
    /// Добавляет запись ручной правки мимо DSL (<c>type:"manual_patch"</c>)
    /// и помечает сессию как <c>dirty</c> (§3.2): реплей такую сессию автоматически
    /// не воспроизводит до ресинка.
    /// </summary>
    /// <param name="description">Краткое описание правки.</param>
    /// <param name="source">Источник (<c>human</c>).</param>
    /// <returns>ID записи (<c>mp_001</c>).</returns>
    internal string AppendManualPatch(string description, string source)
    {
      int seq = ++_seq;
      string id = CadSessionLogRules.BuildManualPatchId(++_manualPatchOrdinal);
      _lines.Add(CadSessionLogRules.SerializeManualPatch(seq, id, description, source));
      ManualPatchCount++;
      IsDirty = true;
      Flush();
      return id;
    }

    /// <summary>
    /// Завершает сессию: при необходимости дописывает <c>imageId</c> в заголовок
    /// (персистентный ключ <c>sessionId → imageId</c>, §3.1/§3.7).
    /// </summary>
    /// <param name="imageId">ID образа рецепта; пустой — заголовок не меняется.</param>
    /// <returns><c>true</c>, если <c>imageId</c> записан в заголовок.</returns>
    internal bool Complete(string imageId)
    {
      if (string.IsNullOrEmpty(imageId) || Header.HasImageId)
        return false;

      Header.ImageId = imageId;
      if (!CadSessionLogRules.TryUpdateHeaderImageId(FilePath, imageId))
        return false;

      if (_lines.Count > 0)
        _lines[0] = CadSessionLogRules.SerializeHeader(Header);

      return true;
    }

    /// <summary>
    /// Сбрасывает накопленные строки в файл: уже записанные строки не переписываются
    /// (append-only), дозаписывается только хвост. Заголовок с <c>imageId</c>
    /// переписывается отдельно, в <see cref="Complete"/>.
    /// </summary>
    private void Flush()
    {
      try
      {
        string folder = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(folder))
          Directory.CreateDirectory(folder);

        var builder = new StringBuilder();
        for (int i = _pendingFrom; i < _lines.Count; i++)
          builder.Append(_lines[i]).Append(Environment.NewLine);

        if (builder.Length > 0)
          File.AppendAllText(FilePath, builder.ToString(), new UTF8Encoding(false));

        _pendingFrom = _lines.Count;
      }
      catch (Exception)
      {
        // Сбой записи лога не должен прерывать построение в SolidWorks.
      }
    }

    /// <summary>Индекс первой ещё не записанной в файл строки.</summary>
    private int _pendingFrom;
  }
}
