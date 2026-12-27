using System.Collections.Generic;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Тип записи JSONL-лога Cad-сессии. Различается по явному полю <c>type</c> в записи,
  /// а не по наличию поля <c>op</c> (контракт ТЗ, §3.2).
  /// </summary>
  internal enum CadLogRecordKind
  {
    /// <summary>Неизвестный или не разобран тип записи — в отчёт реплея как ошибка контракта.</summary>
    Unknown = 0,

    /// <summary>Заголовок сессии (<c>type:"session_header"</c>): формат, шаблон, версия SW, режим агента.</summary>
    SessionHeader = 1,

    /// <summary>Операция построения (<c>type:"op"</c>): эскиз, выдавливание или вырез.</summary>
    Operation = 2,

    /// <summary>Ручная правка мимо DSL (<c>type:"manual_patch"</c>) — сессия помечается <c>dirty</c>.</summary>
    ManualPatch = 3
  }

  /// <summary>
  /// Заголовок сессии Cad-лога: метаданные запуска построения.
  /// Единственная строка лога, которую логгер имеет право перезаписать — дописывает
  /// в неё <c>ImageId</c> при завершении сессии (персистентный ключ <c>sessionId → imageId</c>,
  /// защита от дубля образа рецепта после рестарта Velum).
  /// </summary>
  internal sealed class CadSessionHeader
  {
    /// <summary>Имя файла сессии без расширения (<c>s_YYYYMMDD_HHMM</c>) — ключ сессии в логах и реестре.</summary>
    public string SessionId { get; set; }

    /// <summary>Шаблон, из которого создавалась деталь (<c>part.prtdot</c> и т.п.).</summary>
    public string Template { get; set; }

    /// <summary>Версия SolidWorks, в которой записана сессия (справочно).</summary>
    public string SwVersion { get; set; }

    /// <summary>Режим агента во время сессии (<c>pulse-on</c> и т.п.).</summary>
    public string AgentMode { get; set; }

    /// <summary>Формат лога (<c>velum.cadlog/1.0</c>); несовпадение — ошибка контракта.</summary>
    public string Format { get; set; }

    /// <summary>Время создания сессии (UTC, строка ISO-8601 из лога).</summary>
    public string CreatedUtc { get; set; }

    /// <summary>
    /// ID образа рецепта (<c>ActionsImage</c>), дописанный при завершении сессии.
    /// До завершения поля нет — значение равно <see cref="string.Empty"/>.
    /// </summary>
    public string ImageId { get; set; }

    /// <summary>Есть ли в заголовке уже записанный образ рецепта (защита от дублей).</summary>
    public bool HasImageId
    {
      get { return !string.IsNullOrEmpty(ImageId); }
    }
  }

  /// <summary>
  /// Точка эскиза: первоклассная сущность графа с собственным <c>ref</c>.
  /// Совпадение конца и начала сегментов выражается ссылкой на один и тот же <c>ref</c> —
  /// отдельное ограничение coincident не нужно (контракт DSL, §3.3).
  /// </summary>
  internal sealed class CadSketchPoint
  {
    /// <summary>Имя точки в логе (<c>p1</c>, <c>p2</c>, …); используется как ключ ссылок сегментов.</summary>
    public string Ref { get; set; }

    /// <summary>Координата X в системе координат эскиза, мм.</summary>
    public double X { get; set; }

    /// <summary>Координата Y в системе координат эскиза, мм.</summary>
    public double Y { get; set; }
  }

  /// <summary>
  /// Сегмент эскиза: отрезок (<see cref="CadSegmentKind.Line"/>), дуга
  /// (<see cref="CadSegmentKind.Arc"/>), окружность (<see cref="CadSegmentKind.Circle"/>)
  /// или многоугольник, разложенный на отрезки.
  /// </summary>
  /// <remarks>
  /// Многоугольник в SolidWorks — это набор отрезков (плюс вспомогательная окружность),
  /// поэтому отдельного вида у него нет: он приходит в логе как несколько
  /// <see cref="CadSegmentKind.Line"/>. Дуга и окружность в SolidWorks — один сегмент
  /// <c>swSketchARC</c>; окружность отличается тем, что замкнута (центр + радиус).
  /// </remarks>
  internal sealed class CadSketchSegment
  {
    /// <summary>Имя сегмента в логе (<c>l1</c>, <c>l2</c>, …).</summary>
    public string Ref { get; set; }

    /// <summary>Вид примитива.</summary>
    public CadSegmentKind Kind { get; set; }

    /// <summary><c>ref</c> начальной точки (для <c>line</c> и <c>arc</c>).</summary>
    public string Start { get; set; }

    /// <summary><c>ref</c> конечной точки (для <c>line</c> и <c>arc</c>).</summary>
    public string End { get; set; }

    /// <summary>
    /// <c>ref</c> центра дуги/окружности; у отрезка пустая строка. Центр — служебная точка:
    /// в проверке замкнутости контура (<see cref="CadSketchContourRules"/>) он не участвует.
    /// </summary>
    public string Center { get; set; }

    /// <summary>Радиус в мм (для <c>circle</c>); у остальных видов — 0.</summary>
    public double Radius { get; set; }

    /// <summary>
    /// Направление обхода дуги (<c>1</c> — против часовой, <c>-1</c> — по часовой), значение
    /// из <c>ISketchArc.GetRotationDir</c>; передаётся в <c>ISketchManager.CreateArc</c> без
    /// изменений. У остальных видов — 0.
    /// </summary>
    public int Direction { get; set; }
  }

  /// <summary>Вид примитива эскиза.</summary>
  internal enum CadSegmentKind
  {
    /// <summary>Неизвестный вид (нарушение контракта DSL).</summary>
    Unknown = 0,

    /// <summary>Отрезок.</summary>
    Line = 1,

    /// <summary>Дуга (центр + начало + конец + направление).</summary>
    Arc = 2,

    /// <summary>Окружность (центр + радиус).</summary>
    Circle = 3
  }

  /// <summary>
  /// Явное ограничение эскиза: горизонталь/вертикаль по списку сегментов, «равенство»
  /// (равные радиусы дуг), «касательность» (дуга + отрезок), «средняя точка»
  /// (точка в середине отрезка). Совпадения в MVP не задаются — они неявные (общие точки).
  /// </summary>
  internal sealed class CadSketchConstraint
  {
    /// <summary>Вид ограничения (<c>horizontal</c>, <c>vertical</c>, <c>equal</c>, <c>tangent</c>, <c>midpoint</c>).</summary>
    public string Kind { get; set; }

    /// <summary>Имена сегментов, к которым Applied ограничение.</summary>
    public List<string> Entities { get; } = new List<string>();
  }

  /// <summary>
  /// Линейный размер эскиза: длина отрезка (<c>length</c>) или расстояние точка–точка (<c>distance</c>).
  /// Значение берётся из <see cref="Expr"/> (строка/ссылка на переменную), а не из сырого числа.
  /// </summary>
  internal sealed class CadSketchDimension
  {
    /// <summary>Имя размера в логе (<c>dim1</c>, <c>dim2</c>, …).</summary>
    public string Ref { get; set; }

    /// <summary>Вид размера (<c>length</c>, <c>distance</c>).</summary>
    public string Kind { get; set; }

    /// <summary>Для <c>length</c> — имя измеряемого отрезка.</summary>
    public string Target { get; set; }

    /// <summary>Для <c>distance</c> — имена точек (<c>p1</c>, <c>p4</c>); для
    /// <c>line_distance</c> — имена отрезков (<c>l1</c>, <c>l2</c>).</summary>
    public List<string> Targets { get; } = new List<string>();

    /// <summary>Выражение значения (число или ссылка на переменную/уравнение).</summary>
    public string Expr { get; set; }
  }

  /// <summary>
  /// DSL эскиза из записи лога: точки → сегменты → ограничения → размеры.
  /// Порядок воспроизведения реплем строго этот (решатель SolidWorks досолит геометрию
  /// после размеров, §3.3).
  /// </summary>
  internal sealed class CadSketchDsl
  {
    /// <summary>Имя эскиза в логе (<c>sk_001</c>, <c>sk_002</c>, …).</summary>
    public string Id { get; set; }

    /// <summary>Опорная плоскость (<c>front</c>, <c>top</c>, <c>right</c>).</summary>
    public string Plane { get; set; }

    /// <summary>Точки эскиза в порядке записи лога.</summary>
    public List<CadSketchPoint> Points { get; } = new List<CadSketchPoint>();

    /// <summary>Сегменты эскиза в порядке записи лога.</summary>
    public List<CadSketchSegment> Segments { get; } = new List<CadSketchSegment>();

    /// <summary>Явные ограничения эскиза.</summary>
    public List<CadSketchConstraint> Constraints { get; } = new List<CadSketchConstraint>();

    /// <summary>Линейные размеры эскиза.</summary>
    public List<CadSketchDimension> Dimensions { get; } = new List<CadSketchDimension>();
  }

  /// <summary>
  /// Отпечаток геометрии после операции: масса, объём и габариты bounding box активной
  /// конфигурации. Формат — детерминированная сериализуемая строка вида
  /// <c>mass=...;vol=...;bbox=...</c>; сравнение — с относительным допуском (§8.3),
  /// потому что точное сравнение двойной точности даёт шум.
  /// </summary>
  internal sealed class CadFingerprint
  {
    /// <summary>Пустой отпечаток (поле <c>fingerprint_after</c> отсутствует или пусто).</summary>
    public static readonly CadFingerprint Empty = new CadFingerprint();

    /// <summary>Масса тела, кг (в единицах расчёта SolidWorks).</summary>
    public double Mass { get; set; }

    /// <summary>Объём тела, м³ (в единицах расчёта SolidWorks).</summary>
    public double Volume { get; set; }

    /// <summary>Габарит X bounding box.</summary>
    public double BboxX { get; set; }

    /// <summary>Габарит Y bounding box.</summary>
    public double BboxY { get; set; }

    /// <summary>Габарит Z bounding box.</summary>
    public double BboxZ { get; set; }

    /// <summary>Исходная строка отпечатка из лога (для отчёта и записи результата).</summary>
    public string Raw { get; set; }

    /// <summary>Пустой ли отпечаток (нет данных для сравнения).</summary>
    public bool IsEmpty
    {
      get { return string.IsNullOrEmpty(Raw); }
    }
  }

  /// <summary>
  /// Одна запись JSONL-лога, приведённая к типизированному виду.
  /// Хранит и исходный текст строки: при ошибке контракта реплей обязан сообщить номер
  /// строки и операцию, а не падать на разборе.
  /// </summary>
  internal sealed class CadLogRecord
  {
    /// <summary>Номер строки в файле (1-based) — для отчёта об ошибках контракта.</summary>
    public int LineNumber { get; set; }

    /// <summary>Разобранный тип записи.</summary>
    public CadLogRecordKind Kind { get; set; }

    /// <summary>Заголовок сессии (заполнен только при <see cref="CadLogRecordKind.SessionHeader"/>).</summary>
    public CadSessionHeader Header { get; set; }

    /// <summary>Порядковый номер операции в сессии (поле <c>seq</c>).</summary>
    public int Seq { get; set; }

    /// <summary>Свой стабильный ID операции (<c>sk_001</c>, <c>ft_001</c>).</summary>
    public string Id { get; set; }

    /// <summary>Имя операции в терминах DSL (<c>sketch.create</c>, <c>feature.extrude</c>, <c>feature.cut</c>).</summary>
    public string Op { get; set; }

    /// <summary>Опорная плоскость (<c>front</c>/<c>top</c>/<c>right</c>) — у эскиза.</summary>
    public string Plane { get; set; }

    /// <summary>Ссылка на ID предыдущей операции (<c>from</c>) — у выдавливания/выреза.</summary>
    public string From { get; set; }

    /// <summary>Направление (<c>normal</c>/<c>opposite</c>) — у выдавливания/выреза.</summary>
    public string Dir { get; set; }

    /// <summary>Глубина (<c>expr</c>) — у выдавливания/выреза.</summary>
    public string DepthExpr { get; set; }

    /// <summary>Радиус скругления, мм — у <c>feature.fillet</c>.</summary>
    public double RadiusMm { get; set; }

    /// <summary>Ширина фаски, мм — у <c>feature.chamfer</c>.</summary>
    public double WidthMm { get; set; }

    /// <summary>Угол фаски, радианы — у <c>feature.chamfer</c> (тип «угол-расстояние»).</summary>
    public double AngleRad { get; set; }

    /// <summary>
    /// Токены кромок тела (<c>edge:x1,y1,z1;x2,y2,z2</c>, мм) — у <c>feature.fillet</c>
    /// и <c>feature.chamfer</c>: эти фичи строятся по рёбрам готового тела, а не по эскизу.
    /// </summary>
    public List<string> EdgeTokens { get; } = new List<string>();

    /// <summary>Источник операции: <c>agent</c> или <c>human</c>.</summary>
    public string Source { get; set; }

    /// <summary>Отпечаток геометрии после операции.</summary>
    public CadFingerprint FingerprintAfter { get; set; }

    /// <summary>Разобранный DSL эскиза (заполнен только у <c>sketch.create</c>).</summary>
    public CadSketchDsl Sketch { get; set; }

    /// <summary>Исходный текст строки лога (для отчёта и отладки).</summary>
    public string RawLine { get; set; }

    /// <summary>Ошибки разбора этой строки (пусто — строка разобрана без замечаний).</summary>
    public List<string> Errors { get; } = new List<string>();

    /// <summary>Разобрана ли строка без ошибок.</summary>
    public bool IsValid
    {
      get { return Errors.Count == 0; }
    }
  }
}