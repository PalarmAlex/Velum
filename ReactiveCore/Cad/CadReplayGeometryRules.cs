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
    /// Имя точки начала координат эскиза для <c>SelectByID2</c> (приём макросов SolidWorks:
    /// <c>"Point1@Origin"</c> с типом <see cref="OriginPointSelectionType"/>).
    /// </summary>
    internal const string OriginPointName = "Point1@Origin";

    /// <summary>Тип выбираемого объекта в <c>SelectByID2</c> (точка начала координат эскиза).</summary>
    internal const string OriginPointSelectionType = "EXTSKETCHPOINT";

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

    /// <summary>
    /// Переключатель пользовательских настроек «Ввод значения размера при создании»
    /// (<c>swUserPreferenceToggle_e.swInputDimValOnCreate</c>). Пока он включён, SolidWorks
    /// открывает модальный диалог ввода значения на каждом созданном размере — реплей теряет
    /// автономность и последующие вызовы API не проходят. На время простановки размеров
    /// переключатель выключается, затем возвращается в исходное состояние.
    /// </summary>
    internal const int InputDimensionValueOnCreateToggle = 10;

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
    /// (<see cref="HorizontalConstraintType"/> / <see cref="VerticalConstraintType"/>).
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
  }
}