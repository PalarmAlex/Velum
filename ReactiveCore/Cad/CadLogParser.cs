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
  /// Результат разбора JSONL-лога Cad-сессии: типизированные записи, заголовок и
  /// ошибки контракта. Пустой разбор не означает «логов нет» — ошибки собраны отдельно,
  /// чтобы реплей мог отчитаться номером строки, а не молча пропустить сессию.
  /// </summary>
  internal sealed class CadParseResult
  {
    /// <summary>Все разобранные записи в порядке строк файла.</summary>
    public List<CadLogRecord> Records { get; } = new List<CadLogRecord>();

    /// <summary>Заголовок сессии (null, если заголовок отсутствует или не разобран).</summary>
    public CadSessionHeader Header { get; set; }

    /// <summary>Ошибки контракта на уровне файла (нет заголовка, неверный формат и т.п.).</summary>
    public List<string> Errors { get; } = new List<string>();

    /// <summary>Операции сессии в порядке <c>seq</c> (только корректно разобранные).</summary>
    public List<CadLogRecord> Operations
    {
      get
      {
        var ops = new List<CadLogRecord>();
        foreach (CadLogRecord record in Records)
        {
          if (record.Kind == CadLogRecordKind.Operation && record.IsValid)
            ops.Add(record);
        }

        return ops;
      }
    }

    /// <summary>
    /// Есть ли в сессии ручные правки мимо DSL. Такая сессия реплеем не воспроизводится
    /// автоматически — она помечается <c>dirty</c> до ресинка (§3.2).
    /// </summary>
    public bool HasManualPatch
    {
      get
      {
        foreach (CadLogRecord record in Records)
        {
          if (record.Kind == CadLogRecordKind.ManualPatch)
            return true;
        }

        return false;
      }
    }

    /// <summary>Есть ли ошибки разбора (файловые или по строкам).</summary>
    public bool HasErrors
    {
      get
      {
        if (Errors.Count > 0)
          return true;

        foreach (CadLogRecord record in Records)
        {
          if (!record.IsValid)
            return true;
        }

        return false;
      }
    }
  }

  /// <summary>
  /// Парсер JSONL-лога Cad-сессии (формат <c>velum.cadlog/1.0</c>).
  /// Без COM и без файлового кэша — линкуется в тестовый проект
  /// <c>tests\Velum.ReactiveCore.Tests.csproj</c>.
  /// </summary>
  /// <remarks>
  /// Записи различаются по явному полю <c>type</c> (§3.2), а не по наличию поля <c>op</c>:
  /// раньше «есть op — значит операция» ломалось на записях <c>manual_patch</c> с описанием.
  /// Разбор не бросает исключений на битой строке: строка попадает в результат с ошибками,
  /// остальные строки обрабатываются дальше.
  /// </remarks>
  internal static class CadLogParser
  {
    /// <summary>Ожидаемое значение поля <c>format</c> в заголовке сессии.</summary>
    internal const string ExpectedFormat = "velum.cadlog/1.0";

    /// <summary>Значения поля <c>type</c> лога.</summary>
    internal const string TypeSessionHeader = "session_header";

    /// <summary>Значение поля <c>type</c> для операции построения.</summary>
    internal const string TypeOperation = "op";

    /// <summary>Значение поля <c>type</c> для ручной правки мимо DSL.</summary>
    internal const string TypeManualPatch = "manual_patch";

    /// <summary>Имена операций MVP-рамки (§1).</summary>
    internal static readonly string[] KnownOps =
    {
      "sketch.create",
      "feature.extrude",
      "feature.cut",
      "feature.fillet",
      "feature.chamfer"
    };

    /// <summary>Допустимые опорные плоскости DSL (§3.3).</summary>
    internal static readonly string[] KnownPlanes = { "front", "top", "right" };

    /// <summary>Допустимые направления выдавливания/выреза (§3.2).</summary>
    internal static readonly string[] KnownDirs = { "normal", "opposite" };

    /// <summary>
    /// Разбирает текст лога (JSON Lines). Пустые строки пропускаются; первая непустая
    /// строка обязана быть заголовком сессии.
    /// </summary>
    /// <param name="text">Содержимое файла лога.</param>
    /// <returns>Результат разбора: записи, заголовок и ошибки контракта.</returns>
    internal static CadParseResult Parse(string text)
    {
      var result = new CadParseResult();
      if (string.IsNullOrEmpty(text))
      {
        result.Errors.Add("лог пуст");
        return result;
      }

      string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
      bool headerSeen = false;

      for (int i = 0; i < lines.Length; i++)
      {
        string line = lines[i].Trim();
        if (line.Length == 0)
          continue;

        int lineNumber = i + 1;
        CadLogRecord record = ParseLine(line, lineNumber);

        if (record.Kind == CadLogRecordKind.SessionHeader)
        {
          if (headerSeen)
            record.Errors.Add("заголовок сессии встречается более одного раза");
          else
          {
            headerSeen = true;
            result.Header = record.Header;
            ValidateHeader(record, result);
          }
        }
        else if (!headerSeen)
        {
          record.Errors.Add("операция до заголовка сессии");
        }

        result.Records.Add(record);
      }

      if (!headerSeen)
        result.Errors.Add("в логе нет заголовка сессии");

      ValidateCrossReferences(result);
      return result;
    }

    /// <summary>
    /// Читает и разбирает файл лога. Открытие — с общим доступом на чтение, чтобы
    /// не мешать писателю лога (лог append-only, пишется в реальном времени).
    /// </summary>
    /// <param name="path">Путь к файлу <c>*.jsonl</c>.</param>
    /// <returns>Результат разбора; при ошибке чтения — результат с одной ошибкой.</returns>
    internal static CadParseResult ParseFile(string path)
    {
      try
      {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
          return Parse(reader.ReadToEnd());
      }
      catch (Exception ex)
      {
        var failed = new CadParseResult();
        failed.Errors.Add("не удалось прочитать лог: " + ex.Message);
        return failed;
      }
    }

    /// <summary>
    /// Разбирает одну строку JSON в <see cref="JObject"/> с <c>DateParseHandling.None</c>.
    /// По умолчанию Newtonsoft превращает строки, похожие на дату (<c>created_utc</c>,
    /// значения <c>expr</c> вида <c>2026-12</c>), в <c>DateTime</c>, и обратное
    /// <c>ToString()</c> даёт culture-зависимый формат вместо исходного текста лога.
    /// </summary>
    /// <param name="line">Одна строка JSON Lines.</param>
    /// <returns>Корневой объект записи.</returns>
    internal static JObject ParseJson(string line)
    {
      using (var stringReader = new StringReader(line))
      using (var jsonReader = new JsonTextReader(stringReader) { DateParseHandling = DateParseHandling.None })
        return JObject.Load(jsonReader);
    }

    /// <summary>
    /// Разбирает одну строку лога в типизированную запись. На битом JSON или неизвестном
    /// <c>type</c> исключение не бросается — строка помечается ошибкой.
    /// </summary>
    /// <param name="line">Одна строка JSON Lines.</param>
    /// <param name="lineNumber">Номер строки в файле (1-based), для отчёта.</param>
    /// <returns>Запись лога (возможно, с ошибками разбора).</returns>
    private static CadLogRecord ParseLine(string line, int lineNumber)
    {
      var record = new CadLogRecord { LineNumber = lineNumber, RawLine = line };

      JObject json;
      try
      {
        json = ParseJson(line);
      }
      catch (Exception ex)
      {
        record.Errors.Add("некорректный JSON: " + ex.Message);
        return record;
      }

      string type = ReadString(json, "type");
      if (string.Equals(type, TypeSessionHeader, StringComparison.Ordinal))
      {
        record.Kind = CadLogRecordKind.SessionHeader;
        record.Header = ParseHeader(json);
        return record;
      }

      if (string.Equals(type, TypeManualPatch, StringComparison.Ordinal))
      {
        record.Kind = CadLogRecordKind.ManualPatch;
        record.Seq = ReadInt(json, "seq");
        record.Id = ReadString(json, "id");
        record.Source = ReadString(json, "src");
        return record;
      }

      if (string.Equals(type, TypeOperation, StringComparison.Ordinal))
      {
        record.Kind = CadLogRecordKind.Operation;
        ParseOperation(record, json);
        return record;
      }

      record.Errors.Add("неизвестный тип записи: '" + (type ?? "<пусто>") + "'");
      return record;
    }

    /// <summary>Разбирает поля операции (<c>seq</c>, <c>id</c>, <c>op</c>, плоскость, DSL, отпечаток).</summary>
    /// <param name="record">Запись, куда складываются разобранные поля и ошибки.</param>
    /// <param name="json">Корневой объект строки.</param>
    private static void ParseOperation(CadLogRecord record, JObject json)
    {
      record.Seq = ReadInt(json, "seq");
      record.Id = ReadString(json, "id");
      record.Op = ReadString(json, "op");
      record.Plane = ReadString(json, "plane");
      record.From = ReadString(json, "from");
      record.Dir = ReadString(json, "dir");
      record.Source = ReadString(json, "src");

      JObject depth = json["depth"] as JObject;
      if (depth != null)
        record.DepthExpr = ReadString(depth, "expr");

      record.RadiusMm = ReadDouble(json["radius"]);
      record.WidthMm = ReadDouble(json["width"]);
      record.AngleRad = ReadDouble(json["angle"]);

      JArray edges = json["edges"] as JArray;
      if (edges != null)
      {
        foreach (JToken edge in edges)
          record.EdgeTokens.Add(edge == null || edge.Type == JTokenType.Null ? string.Empty : edge.ToString());
      }

      record.FingerprintAfter = ParseFingerprint(ReadString(json, "fingerprint_after"));

      JObject sketchJson = json["sketch"] as JObject;
      if (sketchJson != null)
        record.Sketch = ParseSketch(sketchJson);

      if (string.IsNullOrEmpty(record.Op))
        record.Errors.Add("у операции нет поля 'op'");
      else if (Array.IndexOf(KnownOps, record.Op) < 0)
        record.Errors.Add("неизвестная операция '" + record.Op + "' (MVP: " + string.Join(", ", KnownOps) + ")");

      if (record.Seq <= 0)
        record.Errors.Add("у операции не задан 'seq'");

      if (string.IsNullOrEmpty(record.Id))
        record.Errors.Add("у операции нет собственного 'id'");

      if (!string.IsNullOrEmpty(record.Plane)
          && Array.IndexOf(KnownPlanes, record.Plane) < 0
          && !CadReplayGeometryRules.TryParseFacePlaneToken(record.Plane, out _, out _))
        record.Errors.Add("неизвестная плоскость '" + record.Plane + "' (допустимо: " + string.Join(", ", KnownPlanes) + " или face-токен)");

      if (!string.IsNullOrEmpty(record.Dir) && Array.IndexOf(KnownDirs, record.Dir) < 0)
        record.Errors.Add("неизвестное направление '" + record.Dir + "' (допустимо: " + string.Join(", ", KnownDirs) + ")");

      if (string.Equals(record.Op, "feature.fillet", StringComparison.Ordinal))
      {
        if (record.RadiusMm <= 0d || double.IsNaN(record.RadiusMm) || double.IsInfinity(record.RadiusMm))
          record.Errors.Add("у скругления 'radius' должен быть больше нуля");

        ValidateEdgeTokens(record);
      }
      else if (string.Equals(record.Op, "feature.chamfer", StringComparison.Ordinal))
      {
        if (record.WidthMm <= 0d || double.IsNaN(record.WidthMm) || double.IsInfinity(record.WidthMm))
          record.Errors.Add("у фаски 'width' должна быть больше нуля");

        if (record.AngleRad <= 0d || double.IsNaN(record.AngleRad) || double.IsInfinity(record.AngleRad))
          record.Errors.Add("у фаски 'angle' должен быть больше нуля");

        ValidateEdgeTokens(record);
      }
    }

    /// <summary>
    /// Проверяет список токенов кромок фичи скругления/фаски: список не пуст, каждый
    /// элемент — корректный токен <c>edge:x1,y1,z1;x2,y2,z2</c> (случай 153).
    /// </summary>
    /// <param name="record">Запись операции с полем <c>edges</c>.</param>
    private static void ValidateEdgeTokens(CadLogRecord record)
    {
      if (record.EdgeTokens.Count == 0)
      {
        record.Errors.Add("у операции '" + record.Op + "' нет кромок ('edges')");
        return;
      }

      foreach (string token in record.EdgeTokens)
      {
        double[] coords;
        if (!CadReplayGeometryRules.TryParseEdgeToken(token, out coords))
          record.Errors.Add("некорректный токен кромки '" + token + "' (ожидается edge:x1,y1,z1;x2,y2,z2)");
      }
    }

    /// <summary>Разбирает заголовок сессии (включая дописанный при завершении <c>imageId</c>).</summary>
    /// <param name="json">Корневой объект строки заголовка.</param>
    /// <returns>Заголовок сессии.</returns>
    private static CadSessionHeader ParseHeader(JObject json)
    {
      JObject session = json["session"] as JObject;
      return new CadSessionHeader
      {
        SessionId = session != null ? ReadString(session, "id") : string.Empty,
        Template = session != null ? ReadString(session, "template") : string.Empty,
        SwVersion = session != null ? ReadString(session, "sw_version") : string.Empty,
        AgentMode = session != null ? ReadString(session, "agent_mode") : string.Empty,
        Format = ReadString(json, "format"),
        CreatedUtc = ReadString(json, "created_utc"),
        ImageId = ReadString(json, "imageId")
      };
    }

    /// <summary>Проверяет заголовок на соответствие формату лога (§3.1).</summary>
    /// <param name="record">Запись заголовка.</param>
    /// <param name="result">Результат разбора — сюда добавляются файловые ошибки.</param>
    private static void ValidateHeader(CadLogRecord record, CadParseResult result)
    {
      if (record.Header == null)
      {
        result.Errors.Add("заголовок сессии не разобран");
        return;
      }

      if (!string.Equals(record.Header.Format, ExpectedFormat, StringComparison.Ordinal))
        result.Errors.Add("неподдерживаемый формат лога '" + record.Header.Format + "' (ожидался '" + ExpectedFormat + "')");

      if (string.IsNullOrEmpty(record.Header.SessionId))
        result.Errors.Add("в заголовке нет 'session.id'");
    }

    /// <summary>
    /// Разбирает строковое имя вида сегмента в enum <see cref="CadSegmentKind"/>.
    /// </summary>
    /// <param name="kind">Значение поля <c>kind</c> в JSON.</param>
    /// <returns>Вид примитива; неизвестное имя — <see cref="CadSegmentKind.Unknown"/>.</returns>
    private static CadSegmentKind ResolveSegmentKind(string kind)
    {
      if (string.Equals(kind, "line", StringComparison.Ordinal))
        return CadSegmentKind.Line;

      if (string.Equals(kind, "arc", StringComparison.Ordinal))
        return CadSegmentKind.Arc;

      if (string.Equals(kind, "circle", StringComparison.Ordinal))
        return CadSegmentKind.Circle;

      return CadSegmentKind.Unknown;
    }

    /// <summary>
    /// Разбирает DSL эскиза: точки → сегменты → ограничения → размеры (§3.3).
    /// Порядок полей в JSON не важен, но состав проверяется по контракту.
    /// </summary>
    /// <param name="json">Объект эскиза из записи операции.</param>
    /// <returns>DSL эскиза.</returns>
    private static CadSketchDsl ParseSketch(JObject json)
    {
      var sketch = new CadSketchDsl
      {
        Id = ReadString(json, "id"),
        Plane = ReadString(json, "plane")
      };

      JArray points = json["points"] as JArray;
      if (points != null)
      {
        foreach (JToken token in points)
        {
          JObject pointJson = token as JObject;
          if (pointJson == null)
            continue;

          JArray xy = pointJson["xy"] as JArray;
          var point = new CadSketchPoint
          {
            Ref = ReadString(pointJson, "ref"),
            X = xy != null && xy.Count > 0 ? ReadDouble(xy[0]) : 0d,
            Y = xy != null && xy.Count > 1 ? ReadDouble(xy[1]) : 0d
          };
          sketch.Points.Add(point);
        }
      }

      JArray segments = json["segments"] as JArray;
      if (segments != null)
      {
        foreach (JToken token in segments)
        {
          JObject segmentJson = token as JObject;
          if (segmentJson == null)
            continue;

          string kind = ReadString(segmentJson, "kind");
          var segment = new CadSketchSegment
          {
            Ref = ReadString(segmentJson, "ref"),
            Kind = ResolveSegmentKind(kind),
            Start = ReadString(segmentJson, "start"),
            End = ReadString(segmentJson, "end"),
            Center = ReadString(segmentJson, "center"),
            Radius = ReadDouble(segmentJson["radius"]),
            Direction = ReadInt(segmentJson, "dir")
          };
          sketch.Segments.Add(segment);
        }
      }

      JArray constraints = json["constraints"] as JArray;
      if (constraints != null)
      {
        foreach (JToken token in constraints)
        {
          JObject constraintJson = token as JObject;
          if (constraintJson == null)
            continue;

          var constraint = new CadSketchConstraint { Kind = ReadString(constraintJson, "kind") };
          JArray entities = constraintJson["entities"] as JArray;
          if (entities != null)
          {
            foreach (JToken entity in entities)
              constraint.Entities.Add(entity.ToString());
          }

          sketch.Constraints.Add(constraint);
        }
      }

      JArray dimensions = json["dimensions"] as JArray;
      if (dimensions != null)
      {
        foreach (JToken token in dimensions)
        {
          JObject dimensionJson = token as JObject;
          if (dimensionJson == null)
            continue;

          var dimension = new CadSketchDimension
          {
            Ref = ReadString(dimensionJson, "ref"),
            Kind = ReadString(dimensionJson, "kind"),
            Target = ReadString(dimensionJson, "target"),
            Expr = ReadString(dimensionJson, "expr")
          };

          JArray targets = dimensionJson["targets"] as JArray;
          if (targets != null)
          {
            foreach (JToken target in targets)
              dimension.Targets.Add(target.ToString());
          }

          sketch.Dimensions.Add(dimension);
        }
      }

      return sketch;
    }

    /// <summary>
    /// Проверяет ссылки внутри лога: <c>from</c> операции указывает на существующий ID,
    /// ссылки сегментов/ограничений/размеров — на существующие точки и сегменты эскиза.
    /// Ссылки внутри лога — только по своим ID (§3.2), поэтому расхождение = дефект лога.
    /// </summary>
    /// <param name="result">Результат разбора; ошибки дописываются в соответствующие записи.</param>
    private static void ValidateCrossReferences(CadParseResult result)
    {
      var knownIds = new HashSet<string>(StringComparer.Ordinal);

      foreach (CadLogRecord record in result.Records)
      {
        if (record.Kind != CadLogRecordKind.Operation || !string.IsNullOrEmpty(record.Id))
        {
          if (!string.IsNullOrEmpty(record.Id))
          {
            if (!knownIds.Add(record.Id))
              record.Errors.Add("ID '" + record.Id + "' уже используется другой операцией");
          }
        }
      }

      foreach (CadLogRecord record in result.Records)
      {
        if (record.Kind != CadLogRecordKind.Operation || !record.IsValid)
          continue;

        if (!string.IsNullOrEmpty(record.From) && !knownIds.Contains(record.From))
          record.Errors.Add("ссылка 'from' на несуществующий ID '" + record.From + "'");

        if (record.Sketch != null)
          ValidateSketchReferences(record);
      }
    }

    /// <summary>Проверяет целостность графа эскиза: уникальность ссылок и существование точек/сегментов.</summary>
    /// <param name="record">Запись операции с DSL эскиза.</param>
    private static void ValidateSketchReferences(CadLogRecord record)
    {
      CadSketchDsl sketch = record.Sketch;
      var pointRefs = new HashSet<string>(StringComparer.Ordinal);
      var segmentRefs = new HashSet<string>(StringComparer.Ordinal);

      foreach (CadSketchPoint point in sketch.Points)
      {
        if (string.IsNullOrEmpty(point.Ref))
          record.Errors.Add("у точки эскиза нет 'ref'");
        else if (!pointRefs.Add(point.Ref))
          record.Errors.Add("имя точки '" + point.Ref + "' дублируется");
      }

      foreach (CadSketchSegment segment in sketch.Segments)
      {
        if (string.IsNullOrEmpty(segment.Ref))
          record.Errors.Add("у сегмента эскиза нет 'ref'");
        else if (!segmentRefs.Add(segment.Ref))
          record.Errors.Add("имя сегмента '" + segment.Ref + "' дублируется");

        if (segment.Kind == CadSegmentKind.Unknown)
        {
          record.Errors.Add("сегмент '" + segment.Ref + "': неизвестный вид примитива (допустимо: line, arc, circle)");
          continue;
        }

        if (!string.IsNullOrEmpty(segment.Start) && !pointRefs.Contains(segment.Start))
          record.Errors.Add("сегмент '" + segment.Ref + "' ссылается на несуществующую точку '" + segment.Start + "'");

        if (!string.IsNullOrEmpty(segment.End) && !pointRefs.Contains(segment.End))
          record.Errors.Add("сегмент '" + segment.Ref + "' ссылается на несуществующую точку '" + segment.End + "'");

        if (segment.Kind == CadSegmentKind.Line)
        {
          if (string.IsNullOrEmpty(segment.Start) || string.IsNullOrEmpty(segment.End))
            record.Errors.Add("сегмент '" + segment.Ref + "': у отрезка обязательны 'start' и 'end'");
        }
        else if (segment.Kind == CadSegmentKind.Arc)
        {
          if (string.IsNullOrEmpty(segment.Start) || string.IsNullOrEmpty(segment.End) || string.IsNullOrEmpty(segment.Center))
            record.Errors.Add("сегмент '" + segment.Ref + "': у дуги обязательны 'start', 'end' и 'center'");

          if (!string.IsNullOrEmpty(segment.Center) && !pointRefs.Contains(segment.Center))
            record.Errors.Add("сегмент '" + segment.Ref + "' ссылается на несуществующий центр '" + segment.Center + "'");

          if (segment.Direction == 0)
            record.Errors.Add("сегмент '" + segment.Ref + "': у дуги обязателен 'dir' (1 — против часовой, -1 — по часовой)");
        }
        else
        {
          if (string.IsNullOrEmpty(segment.Center))
            record.Errors.Add("сегмент '" + segment.Ref + "': у окружности обязателен 'center'");

          if (!string.IsNullOrEmpty(segment.Center) && !pointRefs.Contains(segment.Center))
            record.Errors.Add("сегмент '" + segment.Ref + "' ссылается на несуществующий центр '" + segment.Center + "'");

          if (segment.Radius <= 0d)
            record.Errors.Add("сегмент '" + segment.Ref + "': у окружности 'radius' должен быть больше нуля");
        }
      }

      foreach (CadSketchConstraint constraint in sketch.Constraints)
      {
        if (string.Equals(constraint.Kind, "equal", StringComparison.Ordinal)
            || string.Equals(constraint.Kind, "tangent", StringComparison.Ordinal)
            || string.Equals(constraint.Kind, "midpoint", StringComparison.Ordinal)
            || string.Equals(constraint.Kind, "coincident", StringComparison.Ordinal))
        {
          if (constraint.Entities.Count != 2)
            record.Errors.Add("ограничение '" + constraint.Kind + "': ожидается ровно две сущности");
        }

        foreach (string entity in constraint.Entities)
        {
          // «origin» — токен начала координат (случай 141): линия, привязанная к нулевой
          // точке по центру линии; origin не является сегментом эскиза.
          if (string.Equals(entity, CadReplayGeometryRules.OriginEntityToken, StringComparison.Ordinal))
            continue;

          // coincident точки с origin (случай 145): entities = [origin, ref точки].
          if (string.Equals(constraint.Kind, "coincident", StringComparison.Ordinal)
              && pointRefs.Contains(entity))
            continue;

          if (!segmentRefs.Contains(entity))
            record.Errors.Add("ограничение '" + constraint.Kind + "' ссылается на несуществующий сегмент '" + entity + "'");
        }
      }

      foreach (CadSketchDimension dimension in sketch.Dimensions)
      {
        if (string.IsNullOrEmpty(dimension.Ref))
          record.Errors.Add("у размера эскиза нет 'ref'");

        if (string.Equals(dimension.Kind, "length", StringComparison.Ordinal))
        {
          if (!segmentRefs.Contains(dimension.Target))
            record.Errors.Add("размер '" + dimension.Ref + "' ссылается на несуществующий отрезок '" + dimension.Target + "'");
        }
        else if (string.Equals(dimension.Kind, "distance", StringComparison.Ordinal))
        {
          if (dimension.Targets.Count != 2)
            record.Errors.Add("размер '" + dimension.Ref + "': ожидается ровно две точки для 'distance'");

          foreach (string target in dimension.Targets)
          {
            if (!pointRefs.Contains(target))
              record.Errors.Add("размер '" + dimension.Ref + "' ссылается на несуществующую точку '" + target + "'");
          }
        }
        else if (string.Equals(dimension.Kind, "radius", StringComparison.Ordinal))
        {
          if (!segmentRefs.Contains(dimension.Target))
            record.Errors.Add("размер '" + dimension.Ref + "' ссылается на несуществующий сегмент '" + dimension.Target + "'");
        }
        else if (string.Equals(dimension.Kind, "line_distance", StringComparison.Ordinal))
        {
          if (dimension.Targets.Count != 2)
            record.Errors.Add("размер '" + dimension.Ref + "': ожидается ровно два отрезка для 'line_distance'");

          foreach (string target in dimension.Targets)
          {
            if (!segmentRefs.Contains(target))
              record.Errors.Add("размер '" + dimension.Ref + "' ссылается на несуществующий отрезок '" + target + "'");
          }
        }
        else if (string.Equals(dimension.Kind, "angle", StringComparison.Ordinal))
        {
          // Угловой размер (случай 145): цель — два отрезка; значение в градусах.
          if (dimension.Targets.Count != 2)
            record.Errors.Add("размер '" + dimension.Ref + "': ожидается ровно два отрезка для 'angle'");

          foreach (string target in dimension.Targets)
          {
            if (!segmentRefs.Contains(target))
              record.Errors.Add("размер '" + dimension.Ref + "' ссылается на несуществующий отрезок '" + target + "'");
          }
        }
        else if (string.Equals(dimension.Kind, "point_line_distance", StringComparison.Ordinal))
        {
          // Расстояние от точки до отрезка (случай 145): цель — ref точки и ref отрезка.
          if (dimension.Targets.Count != 2)
            record.Errors.Add("размер '" + dimension.Ref + "': ожидается точка и отрезок для 'point_line_distance'");
          else
          {
            bool hasPoint = pointRefs.Contains(dimension.Targets[0]) || pointRefs.Contains(dimension.Targets[1]);
            bool hasLine = segmentRefs.Contains(dimension.Targets[0]) || segmentRefs.Contains(dimension.Targets[1]);
            if (!hasPoint)
              record.Errors.Add("размер '" + dimension.Ref + "': 'point_line_distance' не ссылается на точку");
            if (!hasLine)
              record.Errors.Add("размер '" + dimension.Ref + "': 'point_line_distance' не ссылается на отрезок");
          }
        }
        else if (string.Equals(dimension.Kind, "diameter", StringComparison.Ordinal))
        {
          // Диаметральный размер окружности (случай 148): цель — ref сегмента-окружности,
          // значение (expr) — диаметр, а не радиус.
          if (!segmentRefs.Contains(dimension.Target))
            record.Errors.Add("размер '" + dimension.Ref + "' ссылается на несуществующий сегмент '" + dimension.Target + "'");
        }
        else if (string.Equals(dimension.Kind, "point_edge_distance", StringComparison.Ordinal))
        {
          // Расстояние от точки эскиза до кромки тела (случай 148): цель — ref точки и
          // токен кромки edge:x1,y1,z1;x2,y2,z2 (кромка вне эскиза, в сегментах её нет).
          if (dimension.Targets.Count != 2)
            record.Errors.Add("размер '" + dimension.Ref + "': ожидается точка и кромка для 'point_edge_distance'");
          else
          {
            if (!pointRefs.Contains(dimension.Targets[0]))
              record.Errors.Add("размер '" + dimension.Ref + "': 'point_edge_distance' не ссылается на точку");

            double[] edgeCoords;
            if (!CadReplayGeometryRules.TryParseEdgeToken(dimension.Targets[1], out edgeCoords))
              record.Errors.Add("размер '" + dimension.Ref + "': 'point_edge_distance' — некорректный токен кромки '" + dimension.Targets[1] + "'");
          }
        }
        else
        {
          record.Errors.Add("размер '" + dimension.Ref + "': неизвестный вид '" + dimension.Kind + "' (допустимо: length, distance, radius, line_distance, angle, point_line_distance, diameter, point_edge_distance)");
        }
      }
    }

    /// <summary>
    /// Разбирает строку отпечатка вида <c>mass=…;vol=…;bbox=x,y,z</c>.
    /// Пустая строка — пустой отпечаток (поле в логе может отсутствовать).
    /// </summary>
    /// <param name="raw">Значение поля <c>fingerprint_after</c>.</param>
    /// <returns>Отпечаток геометрии.</returns>
    internal static CadFingerprint ParseFingerprint(string raw)
    {
      if (string.IsNullOrEmpty(raw))
        return CadFingerprint.Empty;

      var fingerprint = new CadFingerprint { Raw = raw };
      foreach (string pair in raw.Split(';'))
      {
        string item = pair.Trim();
        if (item.Length == 0)
          continue;

        int separator = item.IndexOf('=');
        if (separator <= 0)
          continue;

        string key = item.Substring(0, separator).Trim();
        string value = item.Substring(separator + 1).Trim();

        if (string.Equals(key, "mass", StringComparison.OrdinalIgnoreCase))
          fingerprint.Mass = ReadDoubleInvariant(value);
        else if (string.Equals(key, "vol", StringComparison.OrdinalIgnoreCase))
          fingerprint.Volume = ReadDoubleInvariant(value);
        else if (string.Equals(key, "bbox", StringComparison.OrdinalIgnoreCase))
        {
          string[] parts = value.Split(',');
          if (parts.Length > 0)
            fingerprint.BboxX = ReadDoubleInvariant(parts[0]);
          if (parts.Length > 1)
            fingerprint.BboxY = ReadDoubleInvariant(parts[1]);
          if (parts.Length > 2)
            fingerprint.BboxZ = ReadDoubleInvariant(parts[2]);
        }
      }

      return fingerprint;
    }

    /// <summary>Читает строковое поле объекта (null → пустая строка).</summary>
    /// <param name="json">Объект JSON.</param>
    /// <param name="name">Имя поля.</param>
    /// <returns>Значение поля или пустая строка.</returns>
    private static string ReadString(JObject json, string name)
    {
      JToken token = json[name];
      return token == null || token.Type == JTokenType.Null ? string.Empty : token.ToString();
    }

    /// <summary>Читает целочисленное поле (отсутствующее или нечисловое → 0).</summary>
    /// <param name="json">Объект JSON.</param>
    /// <param name="name">Имя поля.</param>
    /// <returns>Значение поля.</returns>
    private static int ReadInt(JObject json, string name)
    {
      JToken token = json[name];
      int value;
      return token != null && int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : 0;
    }

    /// <summary>
    /// Читает вещественное значение токена (инвариантная культура).
    /// </summary>
    /// <param name="token">Токен JSON.</param>
    /// <returns>Число или 0 для нечислового значения.</returns>
    /// <remarks>
    /// Числовые токены разбираются по значению, а не через <c>ToString()</c>: у
    /// <c>JValue</c> он culture-зависим, и при русской локали <c>7.5</c> превращается
    /// в <c>"7,5"</c>, которое инвариантный парсер читает как <c>0</c> (случай 102).
    /// </remarks>
    private static double ReadDouble(JToken token)
    {
      if (token == null || token.Type == JTokenType.Null)
        return 0d;

      if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer)
        return token.Value<double>();

      return ReadDoubleInvariant(token.ToString());
    }

    /// <summary>Читает число из строки в инвариантной культуре (запятая как разделитель — не разделитель разряда).</summary>
    /// <param name="value">Текст числа.</param>
    /// <returns>Число или 0.</returns>
    private static double ReadDoubleInvariant(string value)
    {
      double parsed;
      return double.TryParse((value ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : 0d;
    }
  }
}