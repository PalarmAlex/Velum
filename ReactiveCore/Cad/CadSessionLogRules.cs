using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Чистые правила лога живой Cad-сессии (Слой 2 ТЗ <c>velum_tz_cadops_replay.md</c>):
  /// имена сессии/файла, генерация собственных ID, сериализация записей
  /// <c>session_header</c> / <c>op</c> / <c>manual_patch</c> и атомарная перепись
  /// заголовка с полем <c>imageId</c> (§3.1, §3.2).
  /// </summary>
  /// <remarks>
  /// Без COM и без WinForms — линкуется в тестовый проект
  /// <c>tests\Velum.ReactiveCore.Tests.csproj</c>. Формат записей обязан читаться
  /// <see cref="CadLogParser"/> без ошибок контракта: writer и parser — одна пара,
  /// их круг «запись → разбор» защищён регрессионными тестами.
  /// </remarks>
  internal static class CadSessionLogRules
  {
    /// <summary>Каталог логов сессий (<c>%ProgramData%\VELUM\CadSessions</c>).</summary>
    internal const string FolderName = CadReplayResultsLog.FolderName;

    /// <summary>Расширение файла лога сессии.</summary>
    internal const string FileExtension = ".jsonl";

    /// <summary>Имя файла лога сессии по идентификатору сессии.</summary>
    /// <param name="sessionId">Идентификатор сессии (<c>s_YYYYMMDD_HHMM</c>).</param>
    /// <returns>Имя файла вида <c>s_YYYYMMDD_HHMM.jsonl</c>.</returns>
    internal static string BuildLogFileName(string sessionId)
    {
      return (sessionId ?? string.Empty) + FileExtension;
    }

    /// <summary>
    /// Идентификатор сессии по времени её создания (<c>s_YYYYMMDD_HHMM</c>, UTC).
    /// </summary>
    /// <param name="utc">Время создания сессии.</param>
    /// <returns>Идентификатор сессии.</returns>
    internal static string BuildSessionId(DateTime utc)
    {
      return "s_" + utc.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture);
    }

    /// <summary>Полный путь к файлу лога сессии в каталоге данных Velum.</summary>
    /// <param name="dataFolder">Каталог данных (обычно <c>%ProgramData%\VELUM</c>).</param>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <returns>Полный путь к <c>CadSessions\&lt;sessionId&gt;.jsonl</c>.</returns>
    internal static string ResolvePath(string dataFolder, string sessionId)
    {
      string root = string.IsNullOrEmpty(dataFolder) ? string.Empty : dataFolder;
      return Path.Combine(Path.Combine(root, FolderName), BuildLogFileName(sessionId));
    }

    /// <summary>
    /// Префикс собственного ID операции по её виду: <c>sk_</c> для эскиза,
    /// <c>ft_</c> для выдавливания/выреза (пустая строка — вид вне контракта).
    /// </summary>
    /// <param name="op">Имя операции DSL.</param>
    /// <returns>Префикс ID или пустая строка.</returns>
    internal static string OperationIdPrefix(string op)
    {
      if (string.Equals(op, "sketch.create", StringComparison.Ordinal))
        return "sk_";

      if (string.Equals(op, "feature.extrude", StringComparison.Ordinal)
          || string.Equals(op, "feature.cut", StringComparison.Ordinal)
          || string.Equals(op, "feature.fillet", StringComparison.Ordinal)
          || string.Equals(op, "feature.chamfer", StringComparison.Ordinal))
        return "ft_";

      return string.Empty;
    }

    /// <summary>
    /// Собирает ID операции из префикса <see cref="OperationIdPrefix"/> и номера
    /// (<c>sk_</c> + <c>001</c> → <c>sk_001</c>).
    /// </summary>
    /// <param name="op">Имя операции DSL.</param>
    /// <param name="ordinal">Порядковый номер операции данного вида (1-based).</param>
    /// <returns>ID операции или пустая строка для неизвестного вида.</returns>
    internal static string BuildOperationId(string op, int ordinal)
    {
      string prefix = OperationIdPrefix(op);
      if (string.IsNullOrEmpty(prefix) || ordinal <= 0)
        return string.Empty;

      return prefix + ordinal.ToString("D3", CultureInfo.InvariantCulture);
    }

    /// <summary>ID записи <c>manual_patch</c> по порядковому номеру (<c>mp_001</c>).</summary>
    /// <param name="ordinal">Порядковый номер ручной правки (1-based).</param>
    /// <returns>ID ручной правки.</returns>
    internal static string BuildManualPatchId(int ordinal)
    {
      return "mp_" + ordinal.ToString("D3", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Сериализует заголовок сессии (<c>type:"session_header"</c>) в строку JSON Lines.
    /// Поле <c>imageId</c> пишется только если уже известно (§3.1).
    /// </summary>
    /// <param name="header">Заголовок сессии.</param>
    /// <returns>Одна строка JSON (без перевода строки).</returns>
    internal static string SerializeHeader(CadSessionHeader header)
    {
      var session = new Dictionary<string, object>
      {
        { "id", header.SessionId ?? string.Empty },
        { "template", header.Template ?? string.Empty },
        { "sw_version", header.SwVersion ?? string.Empty },
        { "agent_mode", header.AgentMode ?? string.Empty }
      };

      var payload = new Dictionary<string, object>
      {
        { "type", CadLogParser.TypeSessionHeader },
        { "format", string.IsNullOrEmpty(header.Format) ? CadLogParser.ExpectedFormat : header.Format },
        { "session", session },
        { "created_utc", header.CreatedUtc ?? string.Empty }
      };

      if (header.HasImageId)
        payload["imageId"] = header.ImageId;

      return JsonConvert.SerializeObject(payload);
    }

    /// <summary>
    /// Сериализует запись операции (<c>type:"op"</c>) в строку JSON Lines.
    /// Состав полей — по контракту §3.2: <c>seq</c>, <c>id</c>, <c>op</c>, <c>src</c>,
    /// затем видоспецифичные (<c>plane</c>+<c>sketch</c> либо <c>from</c>/<c>dir</c>/<c>depth</c>)
    /// и <c>fingerprint_after</c>.
    /// </summary>
    /// <param name="record">Запись операции (заполнены seq, id, op и DSL/параметры).</param>
    /// <returns>Одна строка JSON (без перевода строки).</returns>
    internal static string SerializeOperation(CadLogRecord record)
    {
      var payload = new Dictionary<string, object>
      {
        { "type", CadLogParser.TypeOperation },
        { "seq", record.Seq },
        { "id", record.Id ?? string.Empty },
        { "op", record.Op ?? string.Empty },
        { "src", string.IsNullOrEmpty(record.Source) ? "human" : record.Source }
      };

      if (!string.IsNullOrEmpty(record.Plane))
        payload["plane"] = record.Plane;

      if (record.Sketch != null)
        payload["sketch"] = SerializeSketch(record.Sketch, record.Plane);

      if (!string.IsNullOrEmpty(record.From))
        payload["from"] = record.From;

      if (!string.IsNullOrEmpty(record.Dir))
        payload["dir"] = record.Dir;

      if (!string.IsNullOrEmpty(record.DepthExpr))
        payload["depth"] = new Dictionary<string, object> { { "expr", record.DepthExpr } };

      // Скругление и фаска на уровне модели (случай 153): размеры пишутся только у своей
      // операции — старые записи лога не меняются.
      if (string.Equals(record.Op, "feature.fillet", StringComparison.Ordinal))
        payload["radius"] = record.RadiusMm;
      else if (string.Equals(record.Op, "feature.chamfer", StringComparison.Ordinal))
      {
        payload["width"] = record.WidthMm;
        payload["angle"] = record.AngleRad;
      }

      if (record.EdgeTokens.Count > 0)
        payload["edges"] = record.EdgeTokens.ToArray();

      payload["fingerprint_after"] = record.FingerprintAfter == null || record.FingerprintAfter.IsEmpty
          ? string.Empty
          : record.FingerprintAfter.Raw;

      return JsonConvert.SerializeObject(payload);
    }

    /// <summary>
    /// Сериализует запись ручной правки мимо DSL (<c>type:"manual_patch"</c>).
    /// Сессия с такой записью считается <c>dirty</c> (§3.2).
    /// </summary>
    /// <param name="seq">Порядковый номер записи в сессии.</param>
    /// <param name="id">ID записи (<c>mp_001</c>).</param>
    /// <param name="description">Краткое описание правки.</param>
    /// <param name="source">Источник (<c>human</c>).</param>
    /// <returns>Одна строка JSON (без перевода строки).</returns>
    internal static string SerializeManualPatch(int seq, string id, string description, string source)
    {
      var payload = new Dictionary<string, object>
      {
        { "type", CadLogParser.TypeManualPatch },
        { "seq", seq },
        { "id", id ?? string.Empty },
        { "src", string.IsNullOrEmpty(source) ? "human" : source },
        { "description", description ?? string.Empty }
      };

      return JsonConvert.SerializeObject(payload);
    }

    /// <summary>Имя вида сегмента в контракте лога (<c>line</c>/<c>arc</c>/<c>circle</c>).</summary>
    /// <param name="kind">Вид примитива.</param>
    /// <returns>Строковое имя вида.</returns>
    private static string SegmentKindName(CadSegmentKind kind)
    {
      switch (kind)
      {
        case CadSegmentKind.Line:
          return "line";
        case CadSegmentKind.Arc:
          return "arc";
        case CadSegmentKind.Circle:
          return "circle";
        default:
          return kind.ToString().ToLowerInvariant();
      }
    }

    /// <summary>Сериализует DSL эскиза в словарь контракта §3.3.</summary>
    /// <param name="sketch">DSL эскиза.</param>
    /// <param name="planeFallback">Плоскость из записи операции, если в DSL не задана.</param>
    /// <returns>Объект эскиза для JSON.</returns>
    private static Dictionary<string, object> SerializeSketch(CadSketchDsl sketch, string planeFallback)
    {
      var points = new List<Dictionary<string, object>>();
      foreach (CadSketchPoint point in sketch.Points)
      {
        points.Add(new Dictionary<string, object>
        {
          { "ref", point.Ref ?? string.Empty },
          { "xy", new[] { point.X, point.Y } }
        });
      }

      var segments = new List<Dictionary<string, object>>();
      foreach (CadSketchSegment segment in sketch.Segments)
      {
        var item = new Dictionary<string, object>
        {
          { "ref", segment.Ref ?? string.Empty },
          { "kind", SegmentKindName(segment.Kind) },
          { "start", segment.Start ?? string.Empty },
          { "end", segment.End ?? string.Empty }
        };

        // Центр и радиус пишутся только у дуги/окружности: у отрезка этих полей нет,
        // и старые записи лога не должны меняться.
        if (segment.Kind == CadSegmentKind.Arc || segment.Kind == CadSegmentKind.Circle)
          item["center"] = segment.Center ?? string.Empty;

        if (segment.Kind == CadSegmentKind.Circle)
          item["radius"] = segment.Radius;

        if (segment.Kind == CadSegmentKind.Arc)
          item["dir"] = segment.Direction;

        segments.Add(item);
      }

      var constraints = new List<Dictionary<string, object>>();
      foreach (CadSketchConstraint constraint in sketch.Constraints)
      {
        constraints.Add(new Dictionary<string, object>
        {
          { "kind", constraint.Kind ?? string.Empty },
          { "entities", constraint.Entities.ToArray() }
        });
      }

      var dimensions = new List<Dictionary<string, object>>();
      foreach (CadSketchDimension dimension in sketch.Dimensions)
      {
        var item = new Dictionary<string, object>
        {
          { "ref", dimension.Ref ?? string.Empty },
          { "kind", dimension.Kind ?? string.Empty }
        };

        if (string.Equals(dimension.Kind, "distance", StringComparison.Ordinal)
            || string.Equals(dimension.Kind, "line_distance", StringComparison.Ordinal)
            || string.Equals(dimension.Kind, "angle", StringComparison.Ordinal)
            || string.Equals(dimension.Kind, "point_line_distance", StringComparison.Ordinal)
            || string.Equals(dimension.Kind, "point_edge_distance", StringComparison.Ordinal))
          item["targets"] = dimension.Targets.ToArray();
        else
          item["target"] = dimension.Target ?? string.Empty;

        item["expr"] = dimension.Expr ?? string.Empty;
        dimensions.Add(item);
      }

      return new Dictionary<string, object>
      {
        { "id", sketch.Id ?? string.Empty },
        { "plane", string.IsNullOrEmpty(sketch.Plane) ? (planeFallback ?? string.Empty) : sketch.Plane },
        { "points", points },
        { "segments", segments },
        { "constraints", constraints },
        { "dimensions", dimensions }
      };
    }

    /// <summary>
    /// Атомарно дописывает поле <c>imageId</c> в первую строку (<c>session_header</c>)
    /// файла лога (§3.1): остальные строки не меняются. Механика — запись во временный
    /// файл рядом с логом и <see cref="File.Replace(string,string,string)"/>.
    /// </summary>
    /// <param name="filePath">Полный путь к файлу лога.</param>
    /// <param name="imageId">ID образа рецепта (§3.7).</param>
    /// <returns><c>true</c>, если заголовок обновлён.</returns>
    internal static bool TryUpdateHeaderImageId(string filePath, string imageId)
    {
      if (string.IsNullOrEmpty(filePath) || string.IsNullOrEmpty(imageId) || !File.Exists(filePath))
        return false;

      try
      {
        string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);
        int headerIndex = -1;
        for (int i = 0; i < lines.Length; i++)
        {
          if (lines[i].Trim().Length > 0)
          {
            headerIndex = i;
            break;
          }
        }

        if (headerIndex < 0)
          return false;

        JObject header = CadLogParser.ParseJson(lines[headerIndex].Trim());
        string type = header["type"] == null ? string.Empty : header["type"].ToString();
        if (!string.Equals(type, CadLogParser.TypeSessionHeader, StringComparison.Ordinal))
          return false;

        header["imageId"] = imageId;
        lines[headerIndex] = header.ToString(Formatting.None);

        string tempPath = filePath + ".tmp";
        File.WriteAllLines(tempPath, lines, new UTF8Encoding(false));
        File.Replace(tempPath, filePath, null);
        return true;
      }
      catch (Exception)
      {
        // Перепись заголовка — служебная операция завершения сессии: сбой не должен
        // ронять вызывающий код, вызывающая сторона увидит false.
        return false;
      }
    }
  }
}
