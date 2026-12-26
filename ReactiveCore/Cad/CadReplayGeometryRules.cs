using System;
using System.Collections.Generic;
using System.Globalization;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Чистые правила перевода DSL эскиза в координаты SolidWorks (§3.3 ТЗ
  /// <c>velum_tz_cadops_replay.md</c>): опорные плоскости, единицы длины и разбор
  /// выражений <c>expr</c>. Без COM — линкуется в тестовый проект
  /// <c>tests\Velum.ReactiveCore.Tests.csproj</c>.
  /// </summary>
  /// <remarks>
  /// Единицы: лог хранит миллиметры, SolidWorks API (<c>CreateLine</c>, <c>SystemValue</c>,
  /// глубина признака) принимает системные метры — перевод обязан быть один и тот же
  /// во всём реплее, иначе отпечаток разойдётся на три порядка.
  /// </remarks>
  internal static class CadReplayGeometryRules
  {
    /// <summary>Коэффициент миллиметр → метр (системные единицы SolidWorks).</summary>
    internal const double MetersPerMillimeter = 0.001;

    /// <summary>
    /// <c>GetTypeName2()</c> базовой (опорной) плоскости в дереве фич.
    /// <para>
    /// Имя плоскости в <c>SelectByID2</c> берётся из <c>Feature.Name</c> этой фичи, а не
    /// из «канонического» <c>"*Front Plane"</c>: <c>Name</c> локализован («Фронтальная
    /// плоскость» в русской SolidWorks), а звёздочные имена — внутренний идентификатор,
    /// который <c>SelectByID2</c> не принимает. См. случай 97 <c>DEBUG_CASEBOOK_3.md</c>.
    /// </para>
    /// </summary>
    internal const string RefPlaneTypeName = "RefPlane";

    /// <summary>
    /// <c>GetTypeName2()</c> эскиза в дереве фич (<c>ProfileFeature</c>). Свободный эскиз
    /// на верхнем уровне дерева имеет этот тип; поглощённый признаком эскиз в обход
    /// <c>FirstFeature</c>/<c>GetNextFeature</c> не попадает (он <c>SubFeature</c> признака).
    /// </summary>
    internal const string SketchTypeName = "ProfileFeature";

    /// <summary>Тип выбираемого объекта в <c>SelectByID2</c> (имя опорной плоскости).</summary>
    internal const string PlaneSelectionType = "PLANE";

    /// <summary>
    /// <c>GetTypeName()</c> выдавливания материала в дереве фич (<c>Boss-Extrude</c>).
    /// В отличие от <see cref="SketchTypeName"/> (<c>GetTypeName2()</c>) это имя несёт
    /// различие «бобышка/вырез», поэтому логгер живой сессии берёт признак выреза из него.
    /// </summary>
    internal const string BossExtrudeTypeName = "Boss-Extrude";

    /// <summary>
    /// <c>GetTypeName()</c> выреза выдавливанием в дереве фич (<c>Cut-Extrude</c>).
    /// См. <see cref="BossExtrudeTypeName"/>.
    /// </summary>
    internal const string CutExtrudeTypeName = "Cut-Extrude";

    /// <summary>Тип выбираемого объекта в <c>SelectByID2</c> (сегмент эскиза).</summary>
    internal const string SketchSegmentSelectionType = "SKETCHSEGMENT";

    /// <summary>Тип выбираемого объекта в <c>SelectByID2</c> (точка эскиза).</summary>
    internal const string SketchPointSelectionType = "SKETCHPOINT";

    /// <summary>Ограничение «горизонтально» (<c>swConstraintType_e.swConstraintType_HORIZONTAL</c>).</summary>
    internal const int HorizontalConstraintType = 4;

    /// <summary>Ограничение «вертикально» (<c>swConstraintType_e.swConstraintType_VERTICAL</c>).</summary>
    internal const int VerticalConstraintType = 5;

    /// <summary>
    /// Ограничение «равенство» (<c>swSketchFullyDefineRelationType_e.Equal</c> —
    /// «Симметричные/равные радиусы» дуг, как в макросе SolidWorks).
    /// </summary>
    internal const int EqualConstraintType = 1;

    /// <summary>
    /// Ограничение «касательность» (<c>swSketchFullyDefineRelationType_e.Tangent = 8</c>):
    /// дуга/окружность касается отрезка (сопряжённые скругления углов пластины, случай 141).
    /// </summary>
    internal const int TangentConstraintType = 8;

    /// <summary>
    /// Ограничение «средняя точка» (<c>swSketchFullyDefineRelationType_e.Midpoint = 256</c>):
    /// точка лежит в середине отрезка (линия, привязанная к нулевой точке по центру линии,
    /// случай 141).
    /// </summary>
    internal const int MidpointConstraintType = 256;

    /// <summary>Тип relation'а «касательность» (<c>swSketchFullyDefineRelationType_e.Tangent = 8</c>).</summary>
    internal const int TangentRelationType = 8;

    /// <summary>Тип relation'а «средняя точка» (<c>swSketchFullyDefineRelationType_e.Midpoint = 256</c>).</summary>
    internal const int MidpointRelationType = 256;

    /// <summary>Тип relation'а «равенство» (<c>swSketchFullyDefineRelationType_e.Equal = 1</c>).</summary>
    internal const int EqualRelationType = 1;

    /// <summary>
    /// Тип relation'а «касательность» в координатах <c>GetRelationType</c>
    /// (<c>swConstraintType_e.swConstraintType_TANGENT = 6</c>): <c>GetRelationType</c>
    /// возвращает значение <c>swConstraintType_e</c>, а НЕ <c>swSketchFullyDefineRelationType_e</c>
    /// (случай 143 — раньше сравнивали с 8 и relation'ы Tangent не снимались).
    /// </summary>
    internal const int TangentRelationTypeCode = 6;

    /// <summary>
    /// Тип relation'а «средняя точка» в координатах <c>GetRelationType</c>
    /// (<c>swConstraintType_e.swConstraintType_ATMIDDLE = 12</c>): <c>GetRelationType</c>
    /// возвращает значение <c>swConstraintType_e</c>, а НЕ <c>swSketchFullyDefineRelationType_e</c>
    /// (случай 143 — раньше сравнивали с 256 и relation'ы Midpoint не снимались).
    /// </summary>
    internal const int MidpointRelationTypeCode = 12;

    /// <summary>
    /// Тип relation'а «равенство» в координатах <c>GetRelationType</c>
    /// (<c>swConstraintType_e.swConstraintType_SAMELENGTH = 14</c>): совпадает с
    /// <see cref="EqualRelationType"/> только по значению 1 в другой enum'е; при съёме
    /// сравниваем с 14 (случай 143 — до этого сравнение с 1 давало ложные срабатывания).
    /// </summary>
    internal const int EqualRelationTypeCode = 14;

    /// <summary>
    /// Тип relation'а «совпадение» в координатах <c>GetRelationType</c>
    /// (<c>swConstraintType_e.swConstraintType_COINCIDENT = 9</c>): точка, совмещённая
    /// с началом координат (случай 145 — точка у нуля пластины-многогранника не
    /// привязывалась к origin, потому что <c>CaptureSketchRelations</c> снимал только
    /// Tangent/Midpoint и coincident терялся).
    /// </summary>
    internal const int CoincidentRelationTypeCode = 9;

    /// <summary>
    /// Внутренний тип ограничения «совпадение» для <see cref="ResolveConstraintCommand"/>
    /// (команда <see cref="CoincidentConstraintCommand"/>; в <c>swSketchFullyDefineRelationType_e</c>
    /// совпадению соответствует <c>Coincident = 512</c>, но для <c>SketchAddConstraints</c>
    /// тип не нужен — нужна строка команды).
    /// </summary>
    internal const int CoincidentConstraintType = 16;

    /// <summary>
    /// Количество целей, которые SolidWorks требует для ограничения «средняя точка»
    /// (отрезок + точка; при съёме точка может быть началом координат — токен
    /// <see cref="OriginEntityToken"/>).
    /// </summary>
    internal const int MidpointTargetCount = 2;

    /// <summary>
    /// Команда <c>IModelDoc2.SketchAddConstraints</c> для горизонтального ограничения
    /// (как в макросах, записанных SolidWorks).
    /// </summary>
    internal const string HorizontalConstraintCommand = "sgHORIZONTAL2D";

    /// <summary>
    /// Команда <c>IModelDoc2.SketchAddConstraints</c> для вертикального ограничения
    /// (как в макросах, записанных SolidWorks).
    /// </summary>
    internal const string VerticalConstraintCommand = "sgVERTICAL2D";

    /// <summary>
    /// Команда <c>IModelDoc2.SketchAddConstraints</c> для совпадения двух выделенных точек
    /// (как в макросах, записанных SolidWorks).
    /// </summary>
    internal const string CoincidentConstraintCommand = "sgCOINCIDENT";

    /// <summary>
    /// Команда <c>IModelDoc2.SketchAddConstraints</c> для ограничения «равенство»
    /// (равные радиусы дуг — «Симметричные» в UI SolidWorks, как в макросах записи).
    /// </summary>
    /// <remarks>
    /// Проверено на SolidWorks 2026 (probe SW-Macro-Database): <c>sgEQUAL</c> на двух
    /// окружностях/дугах НЕ срабатывает (радиусы остаются разными), <c>sgSAMELENGTH</c>
    /// — делает радиусы равными; для равных отрезков — <c>sgSAMELENGTH</c> (Equal Length).
    /// </remarks>
    internal const string EqualConstraintCommand = "sgSAMELENGTH";

    /// <summary>
    /// Команда <c>IModelDoc2.SketchAddConstraints</c> для ограничения «касательность»
    /// (две сущности: отрезок + дуга/окружность; как в макросах SolidWorks).
    /// </summary>
    internal const string TangentConstraintCommand = "sgTANGENT";

    /// <summary>
    /// Команда <c>IModelDoc2.SketchAddConstraints</c> для ограничения «средняя точка»
    /// (две сущности: точка + отрезок; точка ставится в середину отрезка).
    /// </summary>
    /// <remarks>
    /// Строка команды — <c>sgATMIDDLE</c> (не <c>sgMIDPOINT</c>): проверено по внешним
    /// макросам SolidWorks (thecadcoder.com, «Add Midpoint Sketch Relation»):
    /// <c>SelectByID2("Line1")</c> + <c>SelectByID2("Point1@Origin")</c> +
    /// <c>SketchAddConstraints("sgATMIDDLE")</c>.
    /// </remarks>
    internal const string MidpointConstraintCommand = "sgATMIDDLE";

    /// <summary>
    /// Имя точки начала координат эскиза для <c>SelectByID2</c> в английской локализации
    /// SolidWorks (приём макросов: <c>"Point1@Origin"</c> с типом
    /// <see cref="OriginPointSelectionType"/>). Имя признака Origin **локализовано**, поэтому
    /// это лишь первый кандидат — см. <see cref="GetOriginPointCandidateNames"/> (случай 135).
    /// </summary>
    internal const string OriginPointName = "Point1@Origin";

    /// <summary>
    /// Имя точки начала координат эскиза для <c>SelectByID2</c> в русской локализации SolidWorks:
    /// признак называется «Исходная точка», поэтому записанный макрос русской SolidWorks выделяет
    /// его как <c>SelectByID2("Point1@Исходная точка", "EXTSKETCHPOINT", …)</c>, а
    /// <see cref="OriginPointName"/> на ней не работает (случай 135, E197).
    /// </summary>
    internal const string OriginPointNameRu = "Point1@Исходная точка";

    /// <summary>Тип выбираемого объекта в <c>SelectByID2</c> (точка начала координат эскиза).</summary>
    internal const string OriginPointSelectionType = "EXTSKETCHPOINT";

    /// <summary>
    /// Токен «начало координат» в цели ограничения <c>midpoint</c> (случай 141):
    /// линия, привязанная к нулевой точке по центру линии, при съёме записывается как
    /// <c>midpoint</c> с целями [отрезок, <c>origin</c>] — origin не является сегментом
    /// эскиза, поэтому в <c>Entities</c> хранится именно этот токен.
    /// </summary>
    internal const string OriginEntityToken = "origin";

    /// <summary>
    /// Допуск (мм) «ближайшей к нулю точки» эскиза: точка в пределах этого допуска от
    /// (0, 0) считается привязанной к началу координат и сцепляется с ним ограничением
    /// <see cref="CoincidentConstraintCommand"/>. При <c>AddToDB=true</c> SolidWorks не
    /// ставит авто-привязку к origin, поэтому без этого шага эскиз реплея остаётся
    /// недоопределённым (синим), хотя в обучении был полностью определён.
    /// </summary>
    internal const double OriginAnchorToleranceMm = 0.01;

    /// <summary>Условие окончания признака «на заданную глубину» (<c>swEndCondBlind</c>).</summary>
    internal const int BlindEndCondition = 0;

    /// <summary>Условие окончания признака «Насквозь» (<c>swEndCondThroughAll</c>).</summary>
    internal const int ThroughAllEndCondition = 1;

    /// <summary>
    /// Токен глубины «Насквозь» в поле <c>depth.expr</c> лога. Используется, когда в
    /// исходной детали признак имеет условие окончания «Насквозь» (у такого признака
    /// глубина в модели не задана): при реплее признак строится с условием
    /// <see cref="ThroughAllEndCondition"/>, а не с запасной числовой глубиной.
    /// </summary>
    internal const string ThroughAllDepthToken = "through";

    /// <summary>
    /// Определяет, что <c>depth.expr</c> лога — токен «Насквозь»
    /// (<see cref="ThroughAllDepthToken"/>, регистронезависимо).
    /// </summary>
    /// <param name="expr">Выражение из лога (<c>depth.expr</c>).</param>
    /// <returns><c>true</c>, если глубина — «Насквозь».</returns>
    internal static bool IsThroughDepth(string expr)
    {
      return string.Equals(
          (expr ?? string.Empty).Trim(),
          ThroughAllDepthToken,
          StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Статус эскиза «полностью определён» (<c>swConstrainedStatus_e.swFullyConstrained</c>).
    /// </summary>
    internal const int FullyConstrainedStatus = 3;

    /// <summary>Направление размера «горизонтально» для <c>AddDimension</c>.</summary>
    internal const int HorizontalDimensionDirection = 0;

    /// <summary>Направление размера «вертикально» для <c>AddDimension</c>.</summary>
    internal const int VerticalDimensionDirection = 1;

    /// <summary>
    /// Смещение точки постановки размера от размерируемой линии, метры (5 мм).
    /// Точка постановки, лежащая точно на размерируемой геометрии, у
    /// <c>AddDimension</c>/<c>AddDimension2</c> часто даёт <c>null</c> без ошибки.
    /// </summary>
    internal const double DimensionPlacementOffsetMeters = 0.005;

    /// <summary>
    /// Допуск совпадения концов отрезка, метры: при меньшем расстоянии отрезок считается
    /// вырожденным (<c>CreateLine</c> вернёт <c>null</c>).
    /// </summary>
    internal const double DegenerateSegmentToleranceMeters = 1e-9;

    /// <summary>Вид размера «длина отрезка» в DSL эскиза.</summary>
    internal const string LengthDimensionKind = "length";

    /// <summary>Вид размера «расстояние между точками» в DSL эскиза.</summary>
    internal const string DistanceDimensionKind = "distance";

    /// <summary>Вид размера «радиус дуги» в DSL эскиза (скругление угла).</summary>
    internal const string RadiusDimensionKind = "radius";

    /// <summary>
    /// Вид размера «расстояние между двумя параллельными отрезками» в DSL эскиза
    /// (случай 140: линейный размер сторон скруглённой пластины привязан SolidWorks
    /// к ДВУМ параллельным отрезкам, а не к одному; цель — <c>ref</c> двух отрезков).
    /// </summary>
    internal const string LineDistanceDimensionKind = "line_distance";

    /// <summary>
    /// Вид размера «угловой размер» в DSL эскиза (случай 145: оператор проставил угловые
    /// размеры на непараллельных отрезках пластины-многогранника; SolidWorks отдаёт их
    /// как <c>swDimensionParamTypeDoubleAngular = 1</c>, <c>SystemValue</c> — в радианах,
    /// в DSL значение хранится в градусах).
    /// </summary>
    internal const string AngleDimensionKind = "angle";

    /// <summary>
    /// Вид размера «расстояние от точки до отрезка» в DSL эскиза (случай 145: линейный
    /// размер привязан SolidWorks к паре «точка + отрезок» — attached =
    /// <c>SketchPoint</c> + <c>SketchLine</c>; цель — <c>ref</c> точки и <c>ref</c> отрезка).
    /// </summary>
    internal const string PointLineDistanceDimensionKind = "point_line_distance";

    /// <summary>
    /// Вид размера «диаметр окружности» в DSL эскиза (случай 148: оператор проставил
    /// диаметральный размер на окружности отверстия; SolidWorks отдаёт attached =
    /// <c>SketchArc</c> и <c>SystemValue</c> = диаметр, а не радиус).
    /// </summary>
    internal const string DiameterDimensionKind = "diameter";

    /// <summary>
    /// Вид размера «расстояние от точки эскиза до кромки тела» в DSL эскиза (случай 148:
    /// размеры до центра отверстия от кромок пластины привязаны SolidWorks к паре
    /// «точка эскиза + кромка тела (<c>IEdge</c>)» — кромка в DSL не хранится, её координаты
    /// концов пишутся в цель как токен <see cref="EdgeTokenPrefix"/>).
    /// </summary>
    internal const string PointEdgeDistanceDimensionKind = "point_edge_distance";

    /// <summary>Тип связанной сущности SolidWorks: точка эскиза (<c>ISketchPoint</c>).</summary>
    internal const int AttachedPointKind = 0;

    /// <summary>Тип связанной сущности SolidWorks: дуга (<c>ISketchArc</c>).</summary>
    internal const int AttachedArcKind = 1;

    /// <summary>Тип связанной сущности SolidWorks: отрезок (<c>ISketchSegment</c>, линейный).</summary>
    internal const int AttachedLineKind = 2;

    /// <summary>
    /// Тип связанной сущности SolidWorks: кромка тела (<c>IEdge</c>) — случай 148: линейный
    /// размер, снятый с кромки пластины (кромка вне эскиза, в DSL-сегментах её нет).
    /// </summary>
    internal const int AttachedEdgeKind = 3;

    /// <summary>Тип связанной сущности SolidWorks: неизвестно/нет.</summary>
    internal const int AttachedUnknownKind = -1;

    /// <summary>
    /// Префикс цели-кромки в DSL (<c>edge:x1,y1,z1;x2,y2,z2</c>, мм) — случай 148: кромка
    /// тела не хранится в сегментах эскиза, поэтому её концы пишутся в цель размера.
    /// </summary>
    internal const string EdgeTokenPrefix = "edge:";

    /// <summary>
    /// Число координат концов кромки в цели-токене (<c>x1,y1,z1,x2,y2,z2</c>) — случай 148.
    /// </summary>
    internal const int EdgeTokenCoordCount = 6;

    /// <summary>
    /// Допуск (мм) совпадения концов кромки SolidWorks с записанной целью при поиске
    /// кромки на реплее — случай 148.
    /// </summary>
    internal const double ModelEdgeMatchToleranceMm = 0.01;

    /// <summary>
    /// Префикс плоскости-грани в DSL (<c>face:nx,ny,nz,px,py,pz</c>, мм) — случай 150:
    /// эскиз построен не на опорной плоскости, а на грани тела (например, верхней грани
    /// пластины), и при реплее его нужно строить на той же грани, иначе точка эскиза и
    /// кромки тела оказываются не в одной плоскости и размер <c>point_edge_distance</c>
    /// не ставится. Значения: единичная нормаль плоскости и точка на ней, мм.
    /// </summary>
    internal const string FacePlanePrefix = "face:";

    /// <summary>
    /// Число координат плоскости-грани в токене (<c>nx,ny,nz,px,py,pz</c>) — случай 150.
    /// </summary>
    internal const int FacePlaneTokenCoordCount = 6;

    /// <summary>
    /// Допуск (мм) совпадения точки на плоскости при поиске грани на реплее — случай 150.
    /// </summary>
    internal const double FacePlaneMatchToleranceMm = 0.01;

    /// <summary>
    /// Допуск (мм) совпадения связанной с размером сущности SolidWorks с точкой DSL
    /// при распознавании вида размера (<c>length</c>/<c>distance</c>).
    /// </summary>
    internal const double DimensionAttachToleranceMm = 1e-3;

    /// <summary>
    /// Переключатель пользовательских настроек «Ввод значения размера при создании»
    /// (<c>swUserPreferenceToggle_e.swInputDimValOnCreate</c>). Пока он включён, SolidWorks
    /// открывает модальный диалог ввода значения на каждом созданном размере — реплей теряет
    /// автономность и последующие вызовы API не проходят. На время простановки размеров
    /// переключатель выключается, затем возвращается в исходное состояние.
    /// </summary>
    internal const int InputDimensionValueOnCreateToggle = 10;

    /// <summary>
    /// Набор relations для <c>ISketchManager.FullyDefineSketch</c> (параметр
    /// <c>RelationsToApply</c>): все типы ограничений, которые SolidWorks применяет
    /// командой «Полностью определить эскиз» (<c>swSketchFullyDefineRelationType_e</c>:
    /// Equal=1, Horizontal=2, Vertical=4, Tangent=8, Perpendicular=16, Colinear=32,
    /// Concentric=64, Parallel=128, Midpoint=256, Coincident=512). Сумма = <c>1023</c> —
    /// «все объекты + взаимосвязи», как в диалоге SolidWorks (случай 142).
    /// </summary>
    internal const int FullyDefineAllRelations = 1023;

    /// <summary>
    /// Схема постановки горизонтальных размеров для <c>FullyDefineSketch</c>
    /// (<c>HorizontalDimScheme</c>): <c>0</c> — «Касательно» (Horizontal Dimension Scheme
    /// = Tangent), значение по умолчанию диалога «Полностью определить эскиз».
    /// </summary>
    internal const int FullyDefineHorizontalDimScheme = 0;

    /// <summary>
    /// Схема постановки вертикальных размеров для <c>FullyDefineSketch</c>
    /// (<c>VerticalDimScheme</c>): <c>0</c> — «Касательно» (Tangent).
    /// </summary>
    internal const int FullyDefineVerticalDimScheme = 0;

    /// <summary>
    /// Расположение горизонтальных размеров для <c>FullyDefineSketch</c>
    /// (<c>HorizontalDimPlacement</c>): <c>0</c> — «Базовое» (Base), значение по умолчанию.
    /// </summary>
    internal const int FullyDefineHorizontalDimPlacement = 0;

    /// <summary>
    /// Расположение вертикальных размеров для <c>FullyDefineSketch</c>
    /// (<c>VerticalDimPlacement</c>): <c>0</c> — «Базовое» (Base).
    /// </summary>
    internal const int FullyDefineVerticalDimPlacement = 0;

    /// <summary>
    /// Направление размера по двум точкам: преобладающая ось разницы координат.
    /// </summary>
    /// <param name="x1">X первой точки, мм.</param>
    /// <param name="y1">Y первой точки, мм.</param>
    /// <param name="x2">X второй точки, мм.</param>
    /// <param name="y2">Y второй точки, мм.</param>
    /// <returns>Горизонтальное направление, если разница по X не меньше разницы по Y; иначе вертикальное.</returns>
    internal static int ResolveDimensionDirection(double x1, double y1, double x2, double y2)
    {
      return Math.Abs(x2 - x1) >= Math.Abs(y2 - y1)
          ? HorizontalDimensionDirection
          : VerticalDimensionDirection;
    }

    /// <summary>
    /// Точка постановки размера: середина между точками, смещённая перпендикулярно
    /// размерируемой линии на <see cref="DimensionPlacementOffsetMeters"/>.
    /// </summary>
    /// <param name="x1">X первой точки, метры.</param>
    /// <param name="y1">Y первой точки, метры.</param>
    /// <param name="x2">X второй точки, метры.</param>
    /// <param name="y2">Y второй точки, метры.</param>
    /// <param name="x">X точки постановки, метры.</param>
    /// <param name="y">Y точки постановки, метры.</param>
    internal static void ResolveDimensionPlacementPoint(
        double x1,
        double y1,
        double x2,
        double y2,
        out double x,
        out double y)
    {
      double midX = (x1 + x2) * 0.5d;
      double midY = (y1 + y2) * 0.5d;

      if (ResolveDimensionDirection(x1, y1, x2, y2) == HorizontalDimensionDirection)
      {
        x = midX;
        y = midY + DimensionPlacementOffsetMeters;
      }
      else
      {
        x = midX + DimensionPlacementOffsetMeters;
        y = midY;
      }
    }

    /// <summary>
    /// Точка постановки и направление размера «расстояние между двумя параллельными
    /// отрезками» (<see cref="LineDistanceDimensionKind"/>). Отрезки параллельны; размер
    /// измеряет перпендикулярное расстояние между ними, поэтому размерная линия
    /// перпендикулярна отрезкам, а точку постановки смещаем ВДОЛЬ отрезков за их конец
    /// (иначе текст размера ложится на геометрию). Направление — по преобладающей оси
    /// разницы середин отрезков (то же правило, что у <see cref="ResolveDimensionDirection"/>).
    /// </summary>
    /// <param name="ax1">X начала отрезка A, метры.</param>
    /// <param name="ay1">Y начала отрезка A, метры.</param>
    /// <param name="ax2">X конца отрезка A, метры.</param>
    /// <param name="ay2">Y конца отрезка A, метры.</param>
    /// <param name="bx1">X начала отрезка B, метры.</param>
    /// <param name="by1">Y начала отрезка B, метры.</param>
    /// <param name="bx2">X конца отрезка B, метры.</param>
    /// <param name="by2">Y конца отрезка B, метры.</param>
    /// <param name="x">X точки постановки, метры.</param>
    /// <param name="y">Y точки постановки, метры.</param>
    /// <param name="direction">Направление размера (0 — горизонтально, 1 — вертикально).</param>
    internal static void ResolveLineDistancePlacement(
        double ax1,
        double ay1,
        double ax2,
        double ay2,
        double bx1,
        double by1,
        double bx2,
        double by2,
        out double x,
        out double y,
        out int direction)
    {
      double midAx = (ax1 + ax2) * 0.5d;
      double midAy = (ay1 + ay2) * 0.5d;
      double midBx = (bx1 + bx2) * 0.5d;
      double midBy = (by1 + by2) * 0.5d;

      direction = ResolveDimensionDirection(midAx, midAy, midBx, midBy);

      double centerX = (midAx + midBx) * 0.5d;
      double centerY = (midAy + midBy) * 0.5d;

      // Направление вдоль отрезков (они параллельны); точку постановки смещаем за конец
      // отрезка A, чтобы текст размера не перекрывал геометрию.
      double dx = ax2 - ax1;
      double dy = ay2 - ay1;
      double length = Math.Sqrt(dx * dx + dy * dy);
      if (length <= DegenerateSegmentToleranceMeters)
      {
        x = centerX;
        y = centerY;
        return;
      }

      double halfLength = length * 0.5d;
      double offset = halfLength + DimensionPlacementOffsetMeters * 3d;
      x = centerX + (dx / length) * offset;
      y = centerY + (dy / length) * offset;
    }

    /// <summary>
    /// Вырожденный ли отрезок (начало и конец совпадают): <c>CreateLine</c> для такого
    /// отрезка возвращает <c>null</c>, поэтому реплей обязан сообщить понятную ошибку
    /// контракта, а не «не удалось создать отрезок».
    /// </summary>
    /// <param name="x1">X начала, метры.</param>
    /// <param name="y1">Y начала, метры.</param>
    /// <param name="z1">Z начала, метры.</param>
    /// <param name="x2">X конца, метры.</param>
    /// <param name="y2">Y конца, метры.</param>
    /// <param name="z2">Z конца, метры.</param>
    /// <param name="tolerance">Допуск совпадения, метры.</param>
    /// <returns><c>true</c>, если отрезок вырожден.</returns>
    internal static bool IsDegenerateSegment(
        double x1,
        double y1,
        double z1,
        double x2,
        double y2,
        double z2,
        double tolerance)
    {
      double distance = Math.Abs(x2 - x1) + Math.Abs(y2 - y1) + Math.Abs(z2 - z1);
      return distance <= tolerance;
    }

    /// <summary>
    /// Ищет сегмент эскиза, соединяющий две точки (в любом порядке). Для размера
    /// <c>distance</c> между концами существующего отрезка предпочтительнее размерировать
    /// сам отрезок (<c>length</c>): размер по выделенному сегменту ставится надёжнее, чем
    /// размер между парой точек.
    /// </summary>
    /// <param name="segments">Сегменты DSL эскиза.</param>
    /// <param name="firstPoint">Имя первой точки.</param>
    /// <param name="secondPoint">Имя второй точки.</param>
    /// <param name="segment">Найденный сегмент либо <c>null</c>.</param>
    /// <returns><c>true</c>, если точки — концы одного отрезка.</returns>
    internal static bool TryFindSegmentForPoints(
        IList<CadSketchSegment> segments,
        string firstPoint,
        string secondPoint,
        out CadSketchSegment segment)
    {
      segment = null;
      if (segments == null || string.IsNullOrEmpty(firstPoint) || string.IsNullOrEmpty(secondPoint))
        return false;

      foreach (CadSketchSegment candidate in segments)
      {
        if (candidate == null)
          continue;

        bool direct = string.Equals(candidate.Start, firstPoint, StringComparison.Ordinal)
            && string.Equals(candidate.End, secondPoint, StringComparison.Ordinal);
        bool reverse = string.Equals(candidate.Start, secondPoint, StringComparison.Ordinal)
            && string.Equals(candidate.End, firstPoint, StringComparison.Ordinal);

        if (direct || reverse)
        {
          segment = candidate;
          return true;
        }
      }

      return false;
    }

    /// <summary>
    /// Переводит миллиметры лога в метры SolidWorks.
    /// </summary>
    /// <param name="millimeters">Значение в миллиметрах.</param>
    /// <returns>Значение в метрах.</returns>
    internal static double ToMeters(double millimeters)
    {
      return millimeters * MetersPerMillimeter;
    }

    /// <summary>
    /// Порядковый номер опорной плоскости по имени из лога (<c>front</c>/<c>top</c>/<c>right</c>).
    /// Порядок — как в дереве фич SolidWorks: <c>front</c>=0, <c>top</c>=1, <c>right</c>=2.
    /// </summary>
    /// <param name="plane">Имя плоскости из лога.</param>
    /// <param name="ordinal">Порядковый номер опорной плоскости (при успехе).</param>
    /// <returns><c>true</c>, если имя плоскости известно.</returns>
    internal static bool TryResolvePlaneOrdinal(string plane, out int ordinal)
    {
      ordinal = -1;
      if (string.IsNullOrEmpty(plane))
        return false;

      if (string.Equals(plane, "front", StringComparison.OrdinalIgnoreCase))
      {
        ordinal = 0;
        return true;
      }

      if (string.Equals(plane, "top", StringComparison.OrdinalIgnoreCase))
      {
        ordinal = 1;
        return true;
      }

      if (string.Equals(plane, "right", StringComparison.OrdinalIgnoreCase))
      {
        ordinal = 2;
        return true;
      }

      return false;
    }

    /// <summary>
    /// Имя N-й опорной плоскости по перечню имён фич и их типов (результат обхода
    /// <c>FirstFeature</c>/<c>GetNextFeature</c>). Ищется <c>ordinal</c>-я фича с
    /// <see cref="RefPlaneTypeName"/>, её <c>Name</c> и есть имя для <c>SelectByID2</c>.
    /// </summary>
    /// <param name="featureNames">Имена фич (тот же индекс, что у типов).</param>
    /// <param name="featureTypeNames">Типы фич (<c>GetTypeName2</c>).</param>
    /// <param name="ordinal">Порядковый номер нужной опорной плоскости.</param>
    /// <param name="planeName">Имя плоскости для <c>SelectByID2</c> (при успехе).</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если плоскость найдена.</returns>
    internal static bool TryResolveRefPlaneName(
        IList<string> featureNames,
        IList<string> featureTypeNames,
        int ordinal,
        out string planeName,
        out string error)
    {
      planeName = null;
      error = null;

      if (featureNames == null || featureTypeNames == null)
      {
        error = "не удалось перечислить фичи документа";
        return false;
      }

      if (featureNames.Count != featureTypeNames.Count)
      {
        error = "несоответствие перечня фич и их типов";
        return false;
      }

      int refPlaneOrdinal = 0;
      for (int i = 0; i < featureTypeNames.Count; i++)
      {
        if (!string.Equals(
                featureTypeNames[i],
                RefPlaneTypeName,
                StringComparison.OrdinalIgnoreCase))
          continue;

        if (refPlaneOrdinal != ordinal)
        {
          refPlaneOrdinal++;
          continue;
        }

        string name = featureNames[i];
        if (string.IsNullOrWhiteSpace(name))
        {
          error = "имя опорной плоскости пусто";
          return false;
        }

        planeName = name;
        return true;
      }

      error = "опорная плоскость не найдена (ordinal=" + ordinal
          + ", найдено=" + refPlaneOrdinal + ")";
      return false;
    }

    /// <summary>
    /// Разворачивает ограничение DSL (<c>horizontal</c>/<c>vertical</c>) в список отдельных
    /// применений «одна сущность — одно отношение».
    /// </summary>
    /// <remarks>
    /// <c>ISketchRelationManager.AddRelation</c> для <c>HORIZONTAL</c>/<c>VERTICAL</c>
    /// принимает одну линию (или две точки); массив из двух отрезков в одном вызове
    /// роняет SolidWorks с <c>AccessViolationException</c> (случай 98
    /// <c>DEBUG_CASEBOOK_3.md</c>). Поэтому каждая сущность из <c>entities</c> — отдельный
    /// вызов.
    /// </remarks>
    /// <param name="kind">Вид ограничения из лога (<c>horizontal</c>/<c>vertical</c>).</param>
    /// <param name="entityRefs">Ссылки на отрезки из ограничения.</param>
    /// <param name="relationType">Тип ограничения для <c>AddRelation</c> (при успехе).</param>
    /// <param name="targets">Ссылки, к каждой из которых ограничение применяется отдельно.</param>
    /// <param name="error">Текст ошибки при неизвестном виде ограничения.</param>
    /// <returns><c>true</c>, если вид ограничения известен.</returns>
    internal static bool TryResolveConstraintTargets(
        string kind,
        IList<string> entityRefs,
        out int relationType,
        out IList<string> targets,
        out string error)
    {
      relationType = 0;
      targets = new List<string>();
      error = null;

      if (string.Equals(kind, "horizontal", StringComparison.OrdinalIgnoreCase))
        relationType = HorizontalConstraintType;
      else if (string.Equals(kind, "vertical", StringComparison.OrdinalIgnoreCase))
        relationType = VerticalConstraintType;
      else if (string.Equals(kind, "equal", StringComparison.OrdinalIgnoreCase))
        relationType = EqualConstraintType;
      else if (string.Equals(kind, "tangent", StringComparison.OrdinalIgnoreCase))
        relationType = TangentConstraintType;
      else if (string.Equals(kind, "midpoint", StringComparison.OrdinalIgnoreCase))
        relationType = MidpointConstraintType;
      else if (string.Equals(kind, "coincident", StringComparison.OrdinalIgnoreCase))
        relationType = CoincidentConstraintType;
      else
      {
        error = "неизвестное ограничение: " + kind;
        return false;
      }

      if (entityRefs != null)
      {
        foreach (string entityRef in entityRefs)
          targets.Add(entityRef);
      }

      return true;
    }

    /// <summary>
    /// Команда <c>IModelDoc2.SketchAddConstraints</c> по типу ограничения
    /// (<see cref="HorizontalConstraintType"/> / <see cref="VerticalConstraintType"/> /
    /// <see cref="EqualConstraintType"/> / <see cref="TangentConstraintType"/> /
    /// <see cref="MidpointConstraintType"/>).
    /// </summary>
    /// <param name="relationType">Тип ограничения из <see cref="TryResolveConstraintTargets"/>.</param>
    /// <returns>Строка команды либо <c>null</c> для неизвестного типа.</returns>
    /// <remarks>
    /// <c>ISketchRelationManager.AddRelation</c> на API-созданном эскизе в этой связке
    /// (PIA 32.x / SW 2019) даёт <c>AccessViolationException</c> даже для одного сегмента
    /// (случай 98 <c>DEBUG_CASEBOOK_3.md</c>), поэтому ограничение ставится штатной
    /// командой по выделению, как это делает записанный макрос.
    /// </remarks>
    internal static string ResolveConstraintCommand(int relationType)
    {
      if (relationType == HorizontalConstraintType)
        return HorizontalConstraintCommand;

      if (relationType == VerticalConstraintType)
        return VerticalConstraintCommand;

      if (relationType == EqualConstraintType)
        return EqualConstraintCommand;

      if (relationType == TangentConstraintType)
        return TangentConstraintCommand;

      if (relationType == MidpointConstraintType)
        return MidpointConstraintCommand;

      if (relationType == CoincidentConstraintType)
        return CoincidentConstraintCommand;

      return null;
    }

    /// <summary>
    /// Является ли направление <c>opposite</c> (признак строится в обратную сторону).
    /// </summary>
    /// <param name="dir">Значение поля <c>dir</c> лога.</param>
    /// <returns><c>true</c> для <c>opposite</c>.</returns>
    internal static bool IsOppositeDirection(string dir)
    {
      return string.Equals(dir, "opposite", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Значение параметра <c>Dir</c> для <c>FeatureExtrusion2</c> (бобышка): реверс
    /// дефолтного направления, если в логе <c>opposite</c>.
    /// </summary>
    /// <remarks>
    /// Дефолт <c>FeatureExtrusion2</c> — вдоль нормали эскиза, поэтому <c>dir:normal</c>
    /// даёт <c>Dir=false</c>.
    /// </remarks>
    /// <param name="dir">Значение поля <c>dir</c> лога.</param>
    internal static bool ResolveBossDirection(string dir)
    {
      return IsOppositeDirection(dir);
    }

    /// <summary>
    /// Значение параметра <c>Dir</c> для <c>FeatureCut3</c> (вырез): реверс дефолтного
    /// направления, если в логе <c>normal</c>.
    /// </summary>
    /// <remarks>
    /// Дефолт направления у выреза и бобышки **противоположен** (SolidWorks API, Remarks
    /// <c>FeatureCut3</c>: «The default direction for cut operations is opposite the sketch
    /// normal»). Поэтому <c>dir:normal</c> для выреза требует <c>Dir=true</c>. Без этого
    /// вырез уходил в пустое пространство и <c>FeatureCut3</c> возвращала <c>null</c>
    /// (случай 104, <c>DEBUG_CASEBOOK_3.md</c>).
    /// </remarks>
    /// <param name="dir">Значение поля <c>dir</c> лога.</param>
    internal static bool ResolveCutDirection(string dir)
    {
      return !IsOppositeDirection(dir);
    }

    /// <summary>
    /// Значение параметра <c>Flip</c> (<c>FeatureExtrusion2</c>/<c>FeatureCut3</c>).
    /// </summary>
    /// <remarks>
    /// Для бобышки <c>Flip</c> — «обратное направление» (в записи SolidWorks 2019 для
    /// <c>FeatureExtrusion2</c> он описан как «Not used», направление задаёт <c>Dir</c>).
    /// Для выреза <c>Flip</c> означает «снимать материал <b>снаружи</b> профиля»
    /// (<c>FeatureCut3</c>) и направлением НЕ является. В обоих случаях реплей задаёт
    /// <c>false</c>: направление определяется только <c>Dir</c>.
    /// </remarks>
    /// <param name="dir">Значение поля <c>dir</c> лога.</param>
    internal static bool ResolveFeatureFlip(string dir)
    {
      return false;
    }

    /// <summary>
    /// Разбирает выражение <c>expr</c> как число длины в миллиметрах.
    /// Ссылки на переменные/уравнения (<c>a = b + 1</c>, <c>"global_var"</c>) в MVP
    /// не поддерживаются: такое выражение — ошибка контракта, а не «ноль».
    /// </summary>
    /// <param name="expr">Выражение из лога (<c>depth.expr</c>, значение размера).</param>
    /// <param name="valueMm">Число в миллиметрах (при успешном разборе).</param>
    /// <returns><c>true</c>, если выражение — число.</returns>
    internal static bool TryResolveLengthMm(string expr, out double valueMm)
    {
      valueMm = 0d;
      string text = (expr ?? string.Empty).Trim();
      if (text.Length == 0)
        return false;

      return double.TryParse(
          text,
          NumberStyles.Float,
          CultureInfo.InvariantCulture,
          out valueMm)
          || double.TryParse(
              text,
              NumberStyles.Float,
              CultureInfo.CurrentCulture,
              out valueMm);
    }

    /// <summary>
    /// Имя операции DSL для фичи, созданной из эскиза: эскизный профиль —
    /// <c>feature.extrude</c>, вырез — <c>feature.cut</c>.
    /// </summary>
    /// <remarks>
    /// Отличить «бобышку» от «выреза» по <c>GetTypeName2()</c> нельзя: оба дают
    /// <see cref="SketchTypeName"/>. Различие несёт только вызывающий код (логгер
    /// берёт его из события, реплей — из поля <c>op</c> лога), поэтому правило сведено
    /// к выбору по признаку, а не по типу фичи.
    /// </remarks>
    /// <param name="isCut">Признак выреза.</param>
    /// <returns>Имя операции DSL.</returns>
    internal static string ResolveFeatureOp(bool isCut)
    {
      return isCut ? "feature.cut" : "feature.extrude";
    }

    /// <summary>
    /// Базовое имя эскиза, создаваемого реплеем (как в русской SolidWorks — «Эскиз»).
    /// </summary>
    internal const string SketchNameBase = "Эскиз";

    /// <summary>
    /// Формирует уникальное имя эскиза «ЭскизN», где N — первый номер, свободный среди
    /// имён дерева фич. SolidWorks при <c>AddToDB=true</c>/<c>DisplayWhenAdded=false</c>
    /// может оставить дефолтное «Эскиз1» даже когда имя уже занято, поэтому повторный
    /// реплей обязан присвоить эскизу свободное имя сам (иначе в дереве появляются
    /// дубликаты «Эскиз1»).
    /// </summary>
    /// <param name="takenNames">Имена, уже занятые в дереве фич (сравнение точное).</param>
    /// <returns>Свободное имя вида «Эскиз2».</returns>
    internal static string BuildUniqueSketchName(ICollection<string> takenNames)
    {
      int n = 1;
      string candidate = SketchNameBase + n.ToString(CultureInfo.InvariantCulture);
      while (takenNames != null && takenNames.Contains(candidate))
      {
        n++;
        candidate = SketchNameBase + n.ToString(CultureInfo.InvariantCulture);
      }

      return candidate;
    }

    /// <summary>
    /// Кандидаты имени точки начала координат для <c>SelectByID2</c>, в порядке перебора.
    /// Имя признака Origin **локализовано**: в английской SolidWorks это «Origin», в русской —
    /// «Исходная точка» (случай 135, E197). Реплей перебирает кандидатов, пока один не выделится,
    /// поэтому привязка к началу координат работает на любой локализации SolidWorks.
    /// </summary>
    /// <returns>Имена для <c>SelectByID2</c>; первым идёт <see cref="OriginPointName"/>.</returns>
    internal static IList<string> GetOriginPointCandidateNames()
    {
      return new List<string> { OriginPointName, OriginPointNameRu };
    }

    /// <summary>
    /// Режим исполнения шагов создания эскиза при реплее в активном документе оператора:
    /// <c>true</c> — эскиз строится, <c>false</c> — шаги создания эскиза пропускаются
    /// (профилем операции служит последний свободный эскиз дерева, E191(в)).
    /// </summary>
    /// <remarks>
    /// Режим определяется **состоянием дерева построения**, а не флажком пульта: свободный
    /// эскиз в дереве есть — оператор уже нарисовал профиль, агент лишь достраивает шаг
    /// (живой сдвиг стадии 3, E191(в)); свободного эскиза нет — агент строит эскиз сам,
    /// иначе на пустом дереве профиль не выделился бы и шаг упал с <c>sw_error</c>
    /// (случай 131). Флажок «Cad-обучение» к реплею отношения не имеет: он управляет
    /// только записью обучения (случай 136, E198).
    /// </remarks>
    /// <param name="freeSketchCount">
    /// Число свободных эскизов в дереве фич документа (<c>ProfileFeature</c> на верхнем
    /// уровне дерева; поглощённые признаком эскизы в обход не попадают).
    /// </param>
    /// <returns><c>true</c> — эскиз нужно построить.</returns>
    internal static bool ShouldBuildSketches(int freeSketchCount)
    {
      return freeSketchCount <= 0;
    }

    /// <summary>
    /// Точки эскиза, которые в обучении были привязаны к началу координат (в пределах
    /// <see cref="OriginAnchorToleranceMm"/> от (0, 0)). При реплее каждая из них сцепляется
    /// с origin ограничением <see cref="CoincidentConstraintCommand"/>: при <c>AddToDB=true</c>
    /// SolidWorks не ставит авто-привязку, и без этого эскиз остаётся недоопределённым.
    /// </summary>
    /// <remarks>
    /// Порядок — по возрастанию расстояния до (0, 0): точка, реально привязанная к origin
    /// в обучении, попадает в начало списка, и даже при частичном сбое привязки приоритет
    /// остаётся верным.
    /// </remarks>
    /// <param name="points">Точки DSL эскиза.</param>
    /// <param name="toleranceMm">Допуск «у нуля», мм.</param>
    /// <returns>Имена точек-кандидатов (<c>p1</c>, …); пустой список — привязывать нечего.</returns>
    internal static IList<string> FindOriginAnchorPoints(IList<CadSketchPoint> points, double toleranceMm)
    {
      var result = new List<string>();
      if (points == null)
        return result;

      var candidates = new List<CadSketchPoint>();
      foreach (CadSketchPoint point in points)
      {
        if (point == null || string.IsNullOrEmpty(point.Ref))
          continue;

        if (Math.Abs(point.X) <= toleranceMm && Math.Abs(point.Y) <= toleranceMm)
          candidates.Add(point);
      }

      candidates.Sort(delegate(CadSketchPoint left, CadSketchPoint right)
      {
        return (left.X * left.X + left.Y * left.Y).CompareTo(right.X * right.X + right.Y * right.Y);
      });

      foreach (CadSketchPoint candidate in candidates)
        result.Add(candidate.Ref);

      return result;
    }

    /// <summary>
    /// Вид размера, распознанный при съёме по связанным с ним сущностям
    /// (<c>IAnnotation.GetAttachedEntities3</c>): <c>length</c> — длина отрезка,
    /// <c>distance</c> — расстояние между двумя точками, <c>radius</c> — радиус дуги
    /// (скругление угла), пустая строка — вид не распознан.
    /// </summary>
    /// <remarks>
    /// Чистое ядро распознавания: съём (<c>CadSessionCapture.CaptureDimensions</c>) и
    /// регресс-тест работают с одними и теми же правилами, поэтому потеря размера
    /// при съёме видна в тесте, а не только в живом логе (случай 137).
    /// </remarks>
    /// <param name="points">Точки DSL по <c>ref</c> (для <c>distance</c>).</param>
    /// <param name="segments">Сегменты DSL (для <c>length</c> и <c>radius</c>).</param>
    /// <param name="attachedKinds">
    /// Типы связанных сущностей SolidWorks: <c>0</c> — точка эскиза, <c>1</c> — дуга,
    /// <c>2</c> — отрезок, <c>3</c> — окружность, <c>-1</c> — неизвестно/нет.
    /// </param>
    /// <param name="attachedPoints">
    /// Координаты точек-сущностей в мм по тому же индексу, что и <c>attachedKinds</c>
    /// (для не-точек — <c>null</c>).
    /// </param>
    /// <param name="kind">Распознанный вид размера (<see cref="LengthDimensionKind"/> /
    /// <see cref="DistanceDimensionKind"/> / <see cref="RadiusDimensionKind"/>).</param>
    /// <param name="target">Для <c>length</c> — <c>ref</c> отрезка-цели; для <c>radius</c> — <c>ref</c> дуги-цели.</param>
    /// <param name="targets">Для <c>distance</c> — <c>ref</c> двух точек.</param>
    /// <returns><c>true</c>, если вид распознан.</returns>
    internal static bool TryResolveDimensionKind(
        IDictionary<string, CadSketchPoint> points,
        IList<CadSketchSegment> segments,
        IList<int> attachedKinds,
        IList<double[]> attachedPoints,
        out string kind,
        out string target,
        out IList<string> targets)
    {
      kind = string.Empty;
      target = string.Empty;
      targets = new List<string>();

      if (attachedKinds == null || attachedKinds.Count == 0)
        return false;

      // Радиус скругления: одна связанная дуга (случай 137, уточнение: операторский
      // радиусный размер привязан к дуге, а не к паре точек; дуга в DSL уже есть —
      // её ref ищем по типу 1 и координатам центра, которые съём читает через
      // GetCenterPoint2). Проверяется до distance/length: у радиуса одна сущность.
      if (attachedKinds.Count == 1 && attachedKinds[0] == AttachedArcKind)
      {
        double[] arcCenter = attachedPoints != null && attachedPoints.Count > 0 ? attachedPoints[0] : null;
        string arcRef = FindArcRefByCenter(arcCenter, segments, points);
        if (!string.IsNullOrEmpty(arcRef))
        {
          kind = RadiusDimensionKind;
          target = arcRef;
          return true;
        }
      }

      // Длина отрезка: одна связанная линейная сущность (случай 140: линейный размер
      // отрезка привязан SolidWorks к самому отрезку). Цель — ref отрезка DSL, концы
      // которого совпадают с концами связанного отрезка.
      if (attachedKinds.Count == 1 && attachedKinds[0] == AttachedLineKind)
      {
        double[] lineCoords = attachedPoints != null && attachedPoints.Count > 0 ? attachedPoints[0] : null;
        string lineRef = FindLineRefByEnds(lineCoords, segments, points);
        if (!string.IsNullOrEmpty(lineRef))
        {
          kind = LengthDimensionKind;
          target = lineRef;
          return true;
        }
      }

      if (attachedKinds.Count != 2)
        return false;

      // Оба конца — точки эскиза → distance (проверка до length: расстояние между
      // точками того же отрезка эквивалентно длине, но хранится как пара точек).
      if (attachedKinds[0] == AttachedPointKind && attachedKinds[1] == AttachedPointKind)
      {
        string ref1 = FindPointRefByCoords(attachedPoints[0], points);
        string ref2 = FindPointRefByCoords(attachedPoints[1], points);
        if (!string.IsNullOrEmpty(ref1) && !string.IsNullOrEmpty(ref2))
        {
          kind = DistanceDimensionKind;
          targets.Add(ref1);
          targets.Add(ref2);
          return true;
        }
      }

      // Точка + отрезок (случай 145): линейный размер «расстояние от точки до отрезка»
      // привязан SolidWorks к паре точка+отрезок (живой лог s_20261225_0920:
      // attached=SketchPoint(67.647, 15), SketchLine(0, 0) -> 50, 0), value=15 мм).
      // Раньше такая пара не распознавалась и размер терялся. Цель — ref точки и
      // ref отрезка (порядок attached-сущностей не важен).
      bool pointFirst = attachedKinds[0] == AttachedPointKind && attachedKinds[1] == AttachedLineKind;
      bool lineFirst = attachedKinds[0] == AttachedLineKind && attachedKinds[1] == AttachedPointKind;
      if ((pointFirst || lineFirst) && attachedPoints != null && attachedPoints.Count >= 2)
      {
        double[] pointCoords = pointFirst ? attachedPoints[0] : attachedPoints[1];
        double[] lineCoords = pointFirst ? attachedPoints[1] : attachedPoints[0];
        string pointRef = FindPointRefByCoords(pointCoords, points);
        string lineRef = FindLineRefByEnds(lineCoords, segments, points);
        if (!string.IsNullOrEmpty(pointRef) && !string.IsNullOrEmpty(lineRef))
        {
          kind = PointLineDistanceDimensionKind;
          targets.Add(pointRef);
          targets.Add(lineRef);
          return true;
        }
      }

      // Точка + кромка тела (случай 148): линейный размер «от точки эскиза до кромки
      // пластины» привязан SolidWorks к паре «точка эскиза + кромка тела (IEdge)» —
      // кромка вне эскиза, в сегментах DSL её нет (живой лог s_20261226_1140:
      // attached=__ComObject, SketchPoint(60, 30), value=30/60 мм). Цель — ref точки и
      // токен кромки edge:x1,y1,z1;x2,y2,z2 (порядок attached-сущностей не важен).
      bool pointFirstEdge = attachedKinds[0] == AttachedPointKind && attachedKinds[1] == AttachedEdgeKind;
      bool edgeFirst = attachedKinds[0] == AttachedEdgeKind && attachedKinds[1] == AttachedPointKind;
      if ((pointFirstEdge || edgeFirst) && attachedPoints != null && attachedPoints.Count >= 2)
      {
        double[] pointCoords = pointFirstEdge ? attachedPoints[0] : attachedPoints[1];
        double[] edgeCoords = pointFirstEdge ? attachedPoints[1] : attachedPoints[0];
        string pointRef = FindPointRefByCoords(pointCoords, points);
        string edgeToken = FormatEdgeToken(edgeCoords);
        if (!string.IsNullOrEmpty(pointRef) && !string.IsNullOrEmpty(edgeToken))
        {
          kind = PointEdgeDistanceDimensionKind;
          targets.Add(pointRef);
          targets.Add(edgeToken);
          return true;
        }
      }

      // Иначе — ищем отрезок, концы которого совпадают со связанными точками
      // (в любом порядке). Дуги/окружности как цель не распознаются: у них нет
      // линейного размера в DSL-контракте MVP.
      if (segments == null)
        return false;

      foreach (CadSketchSegment segment in segments)
      {
        if (segment == null || segment.Start == segment.End)
          continue;

        bool matchesDirect = SegmentEndsMatch(attachedKinds, attachedPoints, 0, segment.Start, points)
            && SegmentEndsMatch(attachedKinds, attachedPoints, 1, segment.End, points);
        bool matchesReverse = SegmentEndsMatch(attachedKinds, attachedPoints, 0, segment.End, points)
            && SegmentEndsMatch(attachedKinds, attachedPoints, 1, segment.Start, points);

        if (matchesDirect || matchesReverse)
        {
          kind = LengthDimensionKind;
          target = segment.Ref;
          return true;
        }
      }

      // Attached-отрезки (случай 140): линейный размер сторон пластины привязан
      // SolidWorks к ДВУМ параллельным отрезкам (не к одному и не к точкам — живой лог
      // s_20261225_0521: attached=SketchLine(-30,0)->30,0), SketchLine(-30,50)->30,50)).
      // У каждого отрезка в attachedPoints — координаты его концов [startX, startY,
      // endX, endY]; вид — line_distance, цели — ref двух отрезков DSL (каждый по своим
      // концам). Раньше (случай 139) ошибочно искали ОДИН сегмент по концам двух
      // attached-отрезков — это не срабатывало, т.к. отрезки разные и параллельны.
      if (attachedKinds[0] == AttachedLineKind && attachedKinds[1] == AttachedLineKind)
      {
        if (attachedPoints != null && attachedPoints.Count >= 2)
        {
          string ref0 = FindLineRefByEnds(attachedPoints[0], segments, points);
          string ref1 = FindLineRefByEnds(attachedPoints[1], segments, points);
          if (!string.IsNullOrEmpty(ref0) && !string.IsNullOrEmpty(ref1) && ref0 != ref1)
          {
            kind = LineDistanceDimensionKind;
            targets.Add(ref0);
            targets.Add(ref1);
            return true;
          }
        }
      }

      return false;
    }

    /// <summary>
    /// Распознаёт угловой размер (<see cref="AngleDimensionKind"/>): две связанные
    /// линейные сущности, не являющиеся одной и той же (случай 145: оператор проставил
    /// угловые размеры на непараллельных отрезках пластины-многогранника; SolidWorks
    /// отдаёт их как <c>swDimensionParamTypeDoubleAngular = 1</c>). В отличие от
    /// <c>line_distance</c> (две параллельные стороны), здесь отрезки могут быть
    /// произвольно ориентированы — вид определяется типом размера, а не геометрией.
    /// </summary>
    /// <param name="segments">Сегменты DSL (рассматриваются только отрезки).</param>
    /// <param name="attachedKinds">Типы связанных сущностей (ожидается две линии).</param>
    /// <param name="attachedPoints">Координаты концов отрезков <c>[startX, startY, endX, endY]</c>.</param>
    /// <param name="points">Точки DSL по <c>ref</c>.</param>
    /// <param name="targets">Цели — <c>ref</c> двух отрезков DSL.</param>
    /// <returns><c>true</c>, если вид распознан.</returns>
    internal static bool TryResolveAngleDimensionKind(
        IList<CadSketchSegment> segments,
        IList<int> attachedKinds,
        IList<double[]> attachedPoints,
        IDictionary<string, CadSketchPoint> points,
        out IList<string> targets)
    {
      targets = new List<string>();

      if (attachedKinds == null || attachedKinds.Count != 2
          || attachedKinds[0] != AttachedLineKind || attachedKinds[1] != AttachedLineKind)
        return false;

      if (attachedPoints == null || attachedPoints.Count < 2)
        return false;

      string ref0 = FindLineRefByEnds(attachedPoints[0], segments, points);
      string ref1 = FindLineRefByEnds(attachedPoints[1], segments, points);
      if (string.IsNullOrEmpty(ref0) || string.IsNullOrEmpty(ref1) || ref0 == ref1)
        return false;

      targets.Add(ref0);
      targets.Add(ref1);
      return true;
    }

    /// <summary>
    /// Переводит значение углового размера из радиан (системные единицы SolidWorks,
    /// <c>IDimension.SystemValue</c> для <c>swDimensionParamTypeDoubleAngular</c>) в градусы
    /// — в DSL угловые размеры хранятся в градусах (случай 145).
    /// </summary>
    /// <param name="radians">Значение в радианах.</param>
    /// <returns>Значение в градусах.</returns>
    internal static double RadiansToDegrees(double radians)
    {
      return radians * 180d / Math.PI;
    }

    /// <summary>
    /// Переводит значение углового размера из градусов (DSL) в радианы (системные
    /// единицы SolidWorks) при простановке размера на реплее (случай 145).
    /// </summary>
    /// <param name="degrees">Значение в градусах.</param>
    /// <returns>Значение в радианах.</returns>
    internal static double DegreesToRadians(double degrees)
    {
      return degrees * Math.PI / 180d;
    }

    /// <summary>
    /// Ищет <c>ref</c> отрезка DSL по координатам концов связанной линейной сущности
    /// SolidWorks (мм, допуск <see cref="DimensionAttachToleranceMm"/>). Концы связанного
    /// отрезка — <c>[startX, startY, endX, endY]</c>; совпадение с концами DSL-отрезка
    /// (в любом порядке) — надёжный признак того же отрезка (случай 140: линейный размер
    /// привязан к отрезку, а не к точкам).
    /// </summary>
    /// <param name="coords">Координаты концов связанного отрезка (4 значения) либо null.</param>
    /// <param name="segments">Сегменты DSL (рассматриваются только отрезки).</param>
    /// <param name="points">Точки DSL по <c>ref</c> (концы отрезка хранятся как <c>ref</c>).</param>
    /// <returns><c>ref</c> отрезка либо пустая строка.</returns>
    internal static string FindLineRefByEnds(
        double[] coords,
        IList<CadSketchSegment> segments,
        IDictionary<string, CadSketchPoint> points)
    {
      if (coords == null || coords.Length < 4 || segments == null || points == null)
        return string.Empty;

      foreach (CadSketchSegment segment in segments)
      {
        if (segment == null || segment.Kind != CadSegmentKind.Line)
          continue;

        CadSketchPoint start;
        CadSketchPoint end;
        if (!points.TryGetValue(segment.Start ?? string.Empty, out start)
            || !points.TryGetValue(segment.End ?? string.Empty, out end))
          continue;

        bool matchesDirect = PointMatches(start, coords[0], coords[1])
            && PointMatches(end, coords[2], coords[3]);
        bool matchesReverse = PointMatches(start, coords[2], coords[3])
            && PointMatches(end, coords[0], coords[1]);

        if (matchesDirect || matchesReverse)
          return segment.Ref;
      }

      return string.Empty;
    }

    /// <summary>
    /// Совпадает ли точка DSL с координатой (мм) в допуске
    /// <see cref="DimensionAttachToleranceMm"/>.
    /// </summary>
    /// <param name="point">Точка DSL (может быть null).</param>
    /// <param name="x">Координата X, мм.</param>
    /// <param name="y">Координата Y, мм.</param>
    /// <returns><c>true</c>, если точка совпадает с координатой.</returns>
    private static bool PointMatches(CadSketchPoint point, double x, double y)
    {
      return point != null
          && Math.Abs(point.X - x) <= DimensionAttachToleranceMm
          && Math.Abs(point.Y - y) <= DimensionAttachToleranceMm;
    }

    /// <summary>
    /// Ищет <c>ref</c> дуги или окружности DSL по координатам центра связанной сущности
    /// (мм, допуск <see cref="DimensionAttachToleranceMm"/>). Центр дуги/окружности в логе —
    /// служебная точка (<see cref="CadSketchSegment.Center"/>), поэтому совпадение центра —
    /// надёжный признак того же сегмента (случай 137: радиусный размер привязан к дуге;
    /// случай 148: диаметральный размер окружности — SolidWorks отдаёт её как <c>SketchArc</c>).
    /// </summary>
    /// <param name="centerCoords">Координаты центра дуги/окружности SolidWorks, мм.</param>
    /// <param name="segments">Сегменты DSL (рассматриваются дуги и окружности).</param>
    /// <param name="points">Точки DSL по <c>ref</c> (центр сегмента хранится как <c>ref</c>).</param>
    /// <returns><c>ref</c> дуги/окружности либо пустая строка.</returns>
    internal static string FindArcRefByCenter(
        double[] centerCoords,
        IList<CadSketchSegment> segments,
        IDictionary<string, CadSketchPoint> points)
    {
      if (centerCoords == null || centerCoords.Length < 2 || segments == null)
        return string.Empty;

      foreach (CadSketchSegment segment in segments)
      {
        if (segment == null || (segment.Kind != CadSegmentKind.Arc && segment.Kind != CadSegmentKind.Circle))
          continue;

        CadSketchPoint center;
        if (points == null || string.IsNullOrEmpty(segment.Center)
            || !points.TryGetValue(segment.Center, out center))
          continue;

        if (Math.Abs(center.X - centerCoords[0]) <= DimensionAttachToleranceMm
            && Math.Abs(center.Y - centerCoords[1]) <= DimensionAttachToleranceMm)
          return segment.Ref;
      }

      return string.Empty;
    }

    /// <summary>
    /// Определяет, что радиальный размер — <strong>диаметр</strong> (случай 148): для
    /// окружности SolidWorks отдаёт <c>SystemValue</c> = диаметр (значение ≈ 2 × радиус),
    /// для дуги — радиус (значение ≈ радиус). У окружности это единственный способ
    /// различить вид по значению, поскольку attached-сущность у обеих — <c>SketchArc</c>.
    /// </summary>
    /// <param name="valueMm">Значение размера, мм (<c>IDimension.SystemValue</c> × 1000).</param>
    /// <param name="segment">Сегмент-цель (дуга или окружность) из DSL.</param>
    /// <returns><c>true</c>, если значение соответствует диаметру окружности.</returns>
    internal static bool IsDiameterDimensionValue(double valueMm, CadSketchSegment segment)
    {
      if (segment == null || segment.Kind != CadSegmentKind.Circle || segment.Radius <= 0d)
        return false;

      return Math.Abs(valueMm - 2d * segment.Radius) <= DimensionAttachToleranceMm;
    }

    /// <summary>
    /// Код типа размера <c>IDisplayDimension.Type2</c> — диаметральный
    /// (<c>swDimensionType_e.swDiameterDimension</c> = 6, проверено рефлексией PIA 32.x).
    /// </summary>
    internal const int SwDiameterDimensionTypeCode = 6;

    /// <summary>
    /// Код типа размера <c>IDisplayDimension.Type2</c> — радиальный
    /// (<c>swDimensionType_e.swRadialDimension</c> = 5, проверено рефлексией PIA 32.x).
    /// </summary>
    internal const int SwRadialDimensionTypeCode = 5;

    /// <summary>
    /// Определяет вид радиального размера (случай 149): приоритет — код типа размера
    /// SolidWorks (<see cref="SwDiameterDimensionTypeCode"/> / <see cref="SwRadialDimensionTypeCode"/>),
    /// потому что SolidWorks знает вид точно, а эвристика по значению ошибалась, когда
    /// размер окружности был задан как радиус и совпадал с радиусом (запись <c>radius</c>
    /// при диаметральном размере или наоборот). Если код типа недоступен (0 / иной),
    /// используется фолбэк по значению — <see cref="IsDiameterDimensionValue"/>.
    /// </summary>
    /// <param name="displayTypeCode">Значение <c>IDisplayDimension.Type2</c> (0 — неизвестно).</param>
    /// <param name="valueMm">Значение размера, мм.</param>
    /// <param name="segment">Сегмент-цель (дуга или окружность) из DSL.</param>
    /// <returns>Вид размера: <see cref="DiameterDimensionKind"/> или <see cref="RadiusDimensionKind"/>.</returns>
    internal static string ResolveRadialDimensionKind(int displayTypeCode, double valueMm, CadSketchSegment segment)
    {
      if (displayTypeCode == SwDiameterDimensionTypeCode)
        return DiameterDimensionKind;

      if (displayTypeCode == SwRadialDimensionTypeCode)
        return RadiusDimensionKind;

      return IsDiameterDimensionValue(valueMm, segment) ? DiameterDimensionKind : RadiusDimensionKind;
    }

    /// <summary>
    /// Формирует цель-токен кромки тела (<c>edge:x1,y1,z1;x2,y2,z2</c>, мм) — случай 148:
    /// кромка вне эскиза, в сегментах DSL её нет, поэтому концы пишутся в цель размера.
    /// </summary>
    /// <param name="coords">Координаты концов кромки: <c>[x1, y1, z1, x2, y2, z2]</c>, мм.</param>
    /// <returns>Токен цели либо пустая строка, если координаты неполные.</returns>
    internal static string FormatEdgeToken(double[] coords)
    {
      if (coords == null || coords.Length < EdgeTokenCoordCount)
        return string.Empty;

      var first = new string[3];
      var second = new string[3];
      for (int i = 0; i < 3; i++)
      {
        first[i] = coords[i].ToString("0.######", CultureInfo.InvariantCulture);
        second[i] = coords[i + 3].ToString("0.######", CultureInfo.InvariantCulture);
      }

      return EdgeTokenPrefix + string.Join(",", first) + ";" + string.Join(",", second);
    }

    /// <summary>
    /// Разбирает цель-токен кромки тела (<see cref="FormatEdgeToken"/>) — случай 148.
    /// </summary>
    /// <param name="token">Значение цели размера.</param>
    /// <param name="coords">Координаты концов кромки, мм (<see cref="EdgeTokenCoordCount"/> значений).</param>
    /// <returns><c>true</c>, если токен разобран.</returns>
    internal static bool TryParseEdgeToken(string token, out double[] coords)
    {
      coords = null;
      if (string.IsNullOrEmpty(token) || !token.StartsWith(EdgeTokenPrefix, StringComparison.Ordinal))
        return false;

      string body = token.Substring(EdgeTokenPrefix.Length);
      string[] ends = body.Split(';');
      if (ends.Length != 2)
        return false;

      string[] first = ends[0].Split(',');
      string[] second = ends[1].Split(',');
      if (first.Length != 3 || second.Length != 3)
        return false;

      var result = new double[EdgeTokenCoordCount];
      for (int i = 0; i < 3; i++)
      {
        if (!double.TryParse(first[i], NumberStyles.Float, CultureInfo.InvariantCulture, out result[i])
            || !double.TryParse(second[i], NumberStyles.Float, CultureInfo.InvariantCulture, out result[i + 3]))
          return false;
      }

      coords = result;
      return true;
    }

    /// <summary>
    /// Формирует токен плоскости-грани для поля <c>plane</c> DSL (<see cref="FacePlanePrefix"/>)
    /// — случай 150. Нормаль нормализуется; координаты пишутся в мм.
    /// </summary>
    /// <param name="normal">Нормаль плоскости (<c>[nx, ny, nz]</c>).</param>
    /// <param name="pointMm">Точка на плоскости, мм (<c>[px, py, pz]</c>).</param>
    /// <returns>Токен <c>face:nx,ny,nz,px,py,pz</c> либо пустая строка.</returns>
    internal static string FormatFacePlaneToken(double[] normal, double[] pointMm)
    {
      if (normal == null || normal.Length < 3 || pointMm == null || pointMm.Length < 3)
        return string.Empty;

      double length = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);
      if (length <= 1e-12)
        return string.Empty;

      var values = new string[FacePlaneTokenCoordCount];
      for (int i = 0; i < 3; i++)
      {
        values[i] = (normal[i] / length).ToString("0.######", CultureInfo.InvariantCulture);
        values[i + 3] = pointMm[i].ToString("0.######", CultureInfo.InvariantCulture);
      }

      return FacePlanePrefix + string.Join(",", values);
    }

    /// <summary>
    /// Разбирает токен плоскости-грани (<see cref="FormatFacePlaneToken"/>) — случай 150.
    /// </summary>
    /// <param name="plane">Значение поля <c>plane</c> DSL.</param>
    /// <param name="normal">Нормаль плоскости (<c>[nx, ny, nz]</c>).</param>
    /// <param name="pointMm">Точка на плоскости, мм (<c>[px, py, pz]</c>).</param>
    /// <returns><c>true</c>, если токен разобран.</returns>
    internal static bool TryParseFacePlaneToken(string plane, out double[] normal, out double[] pointMm)
    {
      normal = null;
      pointMm = null;
      if (string.IsNullOrEmpty(plane) || !plane.StartsWith(FacePlanePrefix, StringComparison.Ordinal))
        return false;

      string[] parts = plane.Substring(FacePlanePrefix.Length).Split(',');
      if (parts.Length != FacePlaneTokenCoordCount)
        return false;

      var values = new double[FacePlaneTokenCoordCount];
      for (int i = 0; i < FacePlaneTokenCoordCount; i++)
      {
        if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
          return false;
      }

      normal = new[] { values[0], values[1], values[2] };
      pointMm = new[] { values[3], values[4], values[5] };
      return true;
    }

    /// <summary>
    /// Совпадает ли плоскость-грань с записанной в токене — случай 150: нормали
    /// параллельны (в любую сторону), расстояние между плоскостями в пределах
    /// <see cref="FacePlaneMatchToleranceMm"/>.
    /// </summary>
    /// <param name="expectedNormal">Нормаль из токена.</param>
    /// <param name="expectedPointMm">Точка на плоскости из токена, мм.</param>
    /// <param name="actualNormal">Нормаль грани SolidWorks.</param>
    /// <param name="actualPointMm">Точка на грани SolidWorks, мм.</param>
    /// <returns><c>true</c>, если плоскости совпадают.</returns>
    internal static bool FacePlaneMatches(
        double[] expectedNormal,
        double[] expectedPointMm,
        double[] actualNormal,
        double[] actualPointMm)
    {
      if (expectedNormal == null || expectedNormal.Length < 3
          || expectedPointMm == null || expectedPointMm.Length < 3
          || actualNormal == null || actualNormal.Length < 3
          || actualPointMm == null || actualPointMm.Length < 3)
        return false;

      double actualLength = Math.Sqrt(
          actualNormal[0] * actualNormal[0] + actualNormal[1] * actualNormal[1] + actualNormal[2] * actualNormal[2]);
      if (actualLength <= 1e-12)
        return false;

      double dot = (expectedNormal[0] * actualNormal[0]
          + expectedNormal[1] * actualNormal[1]
          + expectedNormal[2] * actualNormal[2]) / actualLength;
      if (Math.Abs(dot) < 0.999)
        return false;

      // Расстояние от точки грани до плоскости токена: |dot(n, p - p0)|.
      double dx = actualPointMm[0] - expectedPointMm[0];
      double dy = actualPointMm[1] - expectedPointMm[1];
      double dz = actualPointMm[2] - expectedPointMm[2];
      double distance = Math.Abs(expectedNormal[0] * dx + expectedNormal[1] * dy + expectedNormal[2] * dz);
      return distance <= FacePlaneMatchToleranceMm;
    }

    /// <summary>
    /// Совпадает ли N-я связанная сущность SolidWorks с точкой DSL по координатам
    /// (допуск <see cref="DimensionAttachToleranceMm"/>).
    /// </summary>
    private static bool SegmentEndsMatch(
        IList<int> attachedKinds,
        IList<double[]> attachedPoints,
        int index,
        string pointRef,
        IDictionary<string, CadSketchPoint> points)
    {
      if (attachedKinds == null || index < 0 || index >= attachedKinds.Count)
        return false;

      if (attachedKinds[index] != 0)
        return false;

      if (attachedPoints == null || index >= attachedPoints.Count)
        return false;

      CadSketchPoint target;
      if (string.IsNullOrEmpty(pointRef) || points == null || !points.TryGetValue(pointRef, out target))
        return false;

      double[] coords = attachedPoints[index];
      if (coords == null || coords.Length < 2)
        return false;

      return Math.Abs(target.X - coords[0]) <= DimensionAttachToleranceMm
          && Math.Abs(target.Y - coords[1]) <= DimensionAttachToleranceMm;
    }

    /// <summary>
    /// Ищет <c>ref</c> точки DSL по координатам связанной сущности (мм).
    /// </summary>
    private static string FindPointRefByCoords(
        double[] coords,
        IDictionary<string, CadSketchPoint> points)
    {
      if (coords == null || coords.Length < 2 || points == null)
        return string.Empty;

      foreach (KeyValuePair<string, CadSketchPoint> pair in points)
      {
        CadSketchPoint point = pair.Value;
        if (point == null)
          continue;

        if (Math.Abs(point.X - coords[0]) <= DimensionAttachToleranceMm
            && Math.Abs(point.Y - coords[1]) <= DimensionAttachToleranceMm)
          return pair.Key;
      }

      return string.Empty;
    }
  }
}