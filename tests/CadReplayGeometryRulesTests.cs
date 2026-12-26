using System.Collections.Generic;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты чистых правил реплея (§3.3 ТЗ <c>velum_tz_cadops_replay.md</c>):
  /// таблица опорных плоскостей, перевод миллиметров в метры и разбор выражений
  /// <c>expr</c>. COM-часть (<c>CadReplayEngine</c>) требует живого SolidWorks
  /// и здесь не проверяется — проверяются решения, которые она принимает до вызова API.
  /// </summary>
  public class CadReplayGeometryRulesTests
  {
    [Theory]
    [InlineData("front", 0)]
    [InlineData("top", 1)]
    [InlineData("right", 2)]
    [InlineData("FRONT", 0)]
    public void TryResolvePlaneOrdinal_MapsKnownPlanes(string plane, int expected)
    {
      int ordinal;
      Assert.True(CadReplayGeometryRules.TryResolvePlaneOrdinal(plane, out ordinal));
      Assert.Equal(expected, ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("back")]
    [InlineData("bottom")]
    public void TryResolvePlaneOrdinal_UnknownPlane_ReturnsFalse(string plane)
    {
      int ordinal;
      Assert.False(CadReplayGeometryRules.TryResolvePlaneOrdinal(plane, out ordinal));
      Assert.Equal(-1, ordinal);
    }

    [Fact]
    public void TryResolveRefPlaneName_TakesFeatureNameOfNthRefPlane()
    {
      // Дерево: Origin, RefPlane «Спереди», RefPlane «Сверху», RefPlane «Справа».
      var names = new[] { "Origin", "Спереди", "Сверху", "Справа", "Эскиз1" };
      var types = new[] { "OriginProfileFeature", "RefPlane", "RefPlane", "RefPlane", "ProfileFeature" };

      string planeName;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveRefPlaneName(names, types, 1, out planeName, out error));
      Assert.Equal("Сверху", planeName);
      Assert.Null(error);
    }

    [Fact]
    public void TryResolveRefPlaneName_SkipsNonRefPlaneFeatures()
    {
      // Эскиз перед плоскостями не сдвигает счёт опорных плоскостей.
      var names = new[] { "Эскиз1", "Front Plane", "Top Plane", "Right Plane" };
      var types = new[] { "ProfileFeature", "RefPlane", "RefPlane", "RefPlane" };

      string planeName;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveRefPlaneName(names, types, 0, out planeName, out error));
      Assert.Equal("Front Plane", planeName);
    }

    [Fact]
    public void TryResolveRefPlaneName_TooFewRefPlanes_FailsWithOrdinal()
    {
      var names = new[] { "Origin", "Спереди" };
      var types = new[] { "OriginProfileFeature", "RefPlane" };

      string planeName;
      string error;
      Assert.False(CadReplayGeometryRules.TryResolveRefPlaneName(names, types, 2, out planeName, out error));
      Assert.Null(planeName);
      Assert.Contains("ordinal=2", error);
    }

    [Fact]
    public void TryResolveRefPlaneName_EmptyName_Fails()
    {
      var names = new[] { "  " };
      var types = new[] { "RefPlane" };

      string planeName;
      string error;
      Assert.False(CadReplayGeometryRules.TryResolveRefPlaneName(names, types, 0, out planeName, out error));
      Assert.Null(planeName);
      Assert.Contains("пусто", error);
    }

    [Theory]
    [InlineData(0d, 0d)]
    [InlineData(10d, 0.01d)]
    [InlineData(40d, 0.04d)]
    [InlineData(0.5d, 0.0005d)]
    public void ToMeters_ConvertsMillimeters(double millimeters, double expectedMeters)
    {
      Assert.Equal(expectedMeters, CadReplayGeometryRules.ToMeters(millimeters), 12);
    }

    [Theory]
    [InlineData("normal", false)]
    [InlineData("opposite", true)]
    [InlineData("OPPOSITE", true)]
    [InlineData("", false)]
    public void IsOppositeDirection_MapsDir(string dir, bool expected)
    {
      Assert.Equal(expected, CadReplayGeometryRules.IsOppositeDirection(dir));
    }

    [Theory]
    [InlineData("10", 10d)]
    [InlineData(" 40 ", 40d)]
    [InlineData("7.5", 7.5d)]
    [InlineData("0", 0d)]
    public void TryResolveLengthMm_ParsesNumbers(string expr, double expected)
    {
      double value;
      Assert.True(CadReplayGeometryRules.TryResolveLengthMm(expr, out value));
      Assert.Equal(expected, value, 12);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("a = 10")]
    [InlineData("global_var")]
    [InlineData("D1@Sketch1")]
    public void TryResolveLengthMm_RejectsReferences(string expr)
    {
      double value;
      Assert.False(CadReplayGeometryRules.TryResolveLengthMm(expr, out value));
    }

    [Theory]
    [InlineData(0d, 0d, 40d, 0d, 0)]
    [InlineData(0d, 0d, 0d, 25d, 1)]
    [InlineData(0d, 0d, 40d, 25d, 0)]
    [InlineData(0d, 0d, 10d, 25d, 1)]
    [InlineData(10d, 7.5d, 30d, 17.5d, 0)]
    public void ResolveDimensionDirection_PicksDominantAxis(double x1, double y1, double x2, double y2, int expected)
    {
      Assert.Equal(expected, CadReplayGeometryRules.ResolveDimensionDirection(x1, y1, x2, y2));
    }

    [Fact]
    public void TryResolveConstraintTargets_Horizontal_SplitsEntities()
    {
      // Случай 98: AddRelation с двумя отрезками в одном вызове роняет SolidWorks,
      // поэтому ограничение разворачивается в отдельные применения на каждый сегмент.
      int relationType;
      IList<string> targets;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveConstraintTargets(
          "horizontal",
          new[] { "l1", "l3" },
          out relationType,
          out targets,
          out error));
      Assert.Equal(CadReplayGeometryRules.HorizontalConstraintType, relationType);
      Assert.Equal(new[] { "l1", "l3" }, targets);
      Assert.Null(error);
    }

    [Fact]
    public void TryResolveConstraintTargets_Vertical_MapsType()
    {
      int relationType;
      IList<string> targets;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveConstraintTargets(
          "vertical",
          new[] { "l2", "l4" },
          out relationType,
          out targets,
          out error));
      Assert.Equal(CadReplayGeometryRules.VerticalConstraintType, relationType);
      Assert.Equal(new[] { "l2", "l4" }, targets);
      Assert.Null(error);
    }

    [Fact]
    public void TryResolveConstraintTargets_EmptyEntities_ReturnsEmptyTargets()
    {
      int relationType;
      IList<string> targets;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveConstraintTargets(
          "horizontal",
          new string[0],
          out relationType,
          out targets,
          out error));
      Assert.Equal(CadReplayGeometryRules.HorizontalConstraintType, relationType);
      Assert.Empty(targets);
      Assert.Null(error);
    }

    [Fact]
    public void TryResolveConstraintTargets_UnknownKind_Fails()
    {
      int relationType;
      IList<string> targets;
      string error;
      Assert.False(CadReplayGeometryRules.TryResolveConstraintTargets(
          "parallel",
          new[] { "l1", "l2" },
          out relationType,
          out targets,
          out error));
      Assert.Contains("неизвестное ограничение", error);
    }

    [Fact]
    public void ResolveConstraintCommand_MapsRelationTypes()
    {
      // Случай 98: AddRelation даёт AV, ограничение ставится SketchAddConstraints.
      Assert.Equal("sgHORIZONTAL2D", CadReplayGeometryRules.ResolveConstraintCommand(4));
      Assert.Equal("sgVERTICAL2D", CadReplayGeometryRules.ResolveConstraintCommand(5));
      Assert.Null(CadReplayGeometryRules.ResolveConstraintCommand(27));
    }

    [Fact]
    public void Constants_MatchConfirmedPiaValues()
    {
      // Значения сняты рефлексией по PIA Xarial.XCad.SolidWorks 0.8.1 (см. §8.5 ТЗ).
      Assert.Equal(4, CadReplayGeometryRules.HorizontalConstraintType);
      Assert.Equal(5, CadReplayGeometryRules.VerticalConstraintType);
      Assert.Equal(0, CadReplayGeometryRules.BlindEndCondition);
      Assert.Equal(3, CadReplayGeometryRules.FullyConstrainedStatus);
      Assert.Equal("PLANE", CadReplayGeometryRules.PlaneSelectionType);
      Assert.Equal("RefPlane", CadReplayGeometryRules.RefPlaneTypeName);
      Assert.Equal("ProfileFeature", CadReplayGeometryRules.SketchTypeName);
      Assert.Equal("sgHORIZONTAL2D", CadReplayGeometryRules.HorizontalConstraintCommand);
      Assert.Equal("sgVERTICAL2D", CadReplayGeometryRules.VerticalConstraintCommand);
      Assert.Equal(10, CadReplayGeometryRules.InputDimensionValueOnCreateToggle);
      Assert.Equal(1023, CadReplayGeometryRules.FullyDefineAllRelations);
      Assert.Equal(0, CadReplayGeometryRules.FullyDefineHorizontalDimScheme);
      Assert.Equal(0, CadReplayGeometryRules.FullyDefineVerticalDimScheme);
      Assert.Equal(0, CadReplayGeometryRules.FullyDefineHorizontalDimPlacement);
      Assert.Equal(0, CadReplayGeometryRules.FullyDefineVerticalDimPlacement);
      Assert.Equal(0.005, CadReplayGeometryRules.DimensionPlacementOffsetMeters);
      Assert.Equal(1e-9, CadReplayGeometryRules.DegenerateSegmentToleranceMeters);
      Assert.Equal("Boss-Extrude", CadReplayGeometryRules.BossExtrudeTypeName);
      Assert.Equal("Cut-Extrude", CadReplayGeometryRules.CutExtrudeTypeName);
    }

    [Fact]
    public void ResolveFeatureOp_MapsCutAndExtrude()
    {
      // Слой 2: логгер живой сессии пишет op признака по признаку выреза.
      Assert.Equal("feature.cut", CadReplayGeometryRules.ResolveFeatureOp(true));
      Assert.Equal("feature.extrude", CadReplayGeometryRules.ResolveFeatureOp(false));
    }

    [Theory]
    [InlineData("normal", false, true)]
    [InlineData("opposite", true, false)]
    public void ResolveDirection_CutIsMirrorOfBoss(string dir, bool expectedBossDir, bool expectedCutDir)
    {
      // Случай 104: дефолт направления у выреза противоположен нормали эскиза,
      // у бобышки — совпадает, поэтому бит Dir для feature.cut инверсен.
      Assert.Equal(expectedBossDir, CadReplayGeometryRules.ResolveBossDirection(dir));
      Assert.Equal(expectedCutDir, CadReplayGeometryRules.ResolveCutDirection(dir));
      Assert.False(CadReplayGeometryRules.ResolveFeatureFlip(dir));
    }

    [Fact]
    public void IsDegenerateSegment_DetectsCoincidentEnds()
    {
      // Случай 101: CreateLine для отрезка с совпадающими концами возвращает null.
      Assert.True(CadReplayGeometryRules.IsDegenerateSegment(
          0.010, 0.0075, 0d, 0.010, 0.0075, 0d, CadReplayGeometryRules.DegenerateSegmentToleranceMeters));
      Assert.False(CadReplayGeometryRules.IsDegenerateSegment(
          0.030, 0.0075, 0d, 0.030, 0.0175, 0d, CadReplayGeometryRules.DegenerateSegmentToleranceMeters));
    }

    [Fact]
    public void ResolveDimensionPlacementPoint_Horizontal_OffsetsY()
    {
      // Горизонтальный отрезок l1: середина (0.02; 0), точка постановки смещается по Y.
      double x;
      double y;
      CadReplayGeometryRules.ResolveDimensionPlacementPoint(0d, 0d, 0.04d, 0d, out x, out y);
      Assert.Equal(0.02d, x, 9);
      Assert.Equal(CadReplayGeometryRules.DimensionPlacementOffsetMeters, y, 9);
    }

    [Fact]
    public void ResolveDimensionPlacementPoint_Vertical_OffsetsX()
    {
      // Вертикальный отрезок l4 (p4–p1): середина (0; 0.0125), смещение по X от линии x=0.
      double x;
      double y;
      CadReplayGeometryRules.ResolveDimensionPlacementPoint(0d, 0d, 0d, 0.025d, out x, out y);
      Assert.Equal(CadReplayGeometryRules.DimensionPlacementOffsetMeters, x, 9);
      Assert.Equal(0.0125d, y, 9);
    }

    [Fact]
    public void TryFindSegmentForPoints_FindsDirectAndReverse()
    {
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Start = "p1", End = "p2" },
        new CadSketchSegment { Ref = "l4", Start = "p4", End = "p1" }
      };

      CadSketchSegment segment;
      Assert.True(CadReplayGeometryRules.TryFindSegmentForPoints(segments, "p1", "p4", out segment));
      Assert.Equal("l4", segment.Ref);

      Assert.True(CadReplayGeometryRules.TryFindSegmentForPoints(segments, "p2", "p1", out segment));
      Assert.Equal("l1", segment.Ref);

      Assert.False(CadReplayGeometryRules.TryFindSegmentForPoints(segments, "p1", "p3", out segment));
      Assert.Null(segment);
    }

    [Fact]
    public void BuildUniqueSketchName_FirstFreeNumber()
    {
      // Случай повторного реплея: SolidWorks при AddToDB=true оставляет дефолтное «Эскиз1»
      // даже когда имя занято — реплей обязан присвоить эскизу первый свободный номер.
      Assert.Equal("Эскиз1", CadReplayGeometryRules.BuildUniqueSketchName(new HashSet<string>()));
      Assert.Equal("Эскиз2", CadReplayGeometryRules.BuildUniqueSketchName(new HashSet<string> { "Эскиз1" }));
      Assert.Equal("Эскиз3", CadReplayGeometryRules.BuildUniqueSketchName(new HashSet<string> { "Эскиз1", "Эскиз2" }));
    }

    [Fact]
    public void BuildUniqueSketchName_IgnoresOtherFeatureNames()
    {
      // Имена других фич (бобышка, плоскость) номер эскиза не занимают.
      var taken = new HashSet<string> { "Бобышка-вытянуть1", "Фронтальная плоскость", "Эскиз1" };
      Assert.Equal("Эскиз2", CadReplayGeometryRules.BuildUniqueSketchName(taken));
    }

    [Fact]
    public void FindOriginAnchorPoints_ReturnsPointAtOrigin()
    {
      // Пластина 120×35 с углом в (0, 0): привязывать к origin нужно только p1.
      var points = new List<CadSketchPoint>
      {
        new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d },
        new CadSketchPoint { Ref = "p2", X = 120d, Y = 0d },
        new CadSketchPoint { Ref = "p3", X = 0d, Y = 35d },
        new CadSketchPoint { Ref = "p4", X = 120d, Y = 35d }
      };

      IList<string> anchors = CadReplayGeometryRules.FindOriginAnchorPoints(
          points,
          CadReplayGeometryRules.OriginAnchorToleranceMm);

      Assert.Equal(new[] { "p1" }, anchors);
    }

    [Fact]
    public void FindOriginAnchorPoints_IncludesPointNearOriginWithinTolerance()
    {
      // Координата в пределах допуска (0.01 мм) — та же привязка к origin.
      var points = new List<CadSketchPoint>
      {
        new CadSketchPoint { Ref = "p1", X = 0.005d, Y = -0.005d },
        new CadSketchPoint { Ref = "p2", X = 100d, Y = 50d }
      };

      IList<string> anchors = CadReplayGeometryRules.FindOriginAnchorPoints(
          points,
          CadReplayGeometryRules.OriginAnchorToleranceMm);

      Assert.Equal(new[] { "p1" }, anchors);
    }

    [Fact]
    public void FindOriginAnchorPoints_ExcludesPointBeyondTolerance()
    {
      // Точка за допуском (0.5 мм) к origin не привязывается.
      var points = new List<CadSketchPoint>
      {
        new CadSketchPoint { Ref = "p1", X = 0.5d, Y = 0d },
        new CadSketchPoint { Ref = "p2", X = 0d, Y = 0.5d }
      };

      IList<string> anchors = CadReplayGeometryRules.FindOriginAnchorPoints(
          points,
          CadReplayGeometryRules.OriginAnchorToleranceMm);

      Assert.Empty(anchors);
    }

    [Fact]
    public void FindOriginAnchorPoints_SortsByDistanceToOrigin()
    {
      // Ближайшая к origin точка идёт первой: даже при частичном сбое приоритет верный.
      var points = new List<CadSketchPoint>
      {
        new CadSketchPoint { Ref = "p1", X = 0.009d, Y = 0.009d },
        new CadSketchPoint { Ref = "p2", X = 0d, Y = 0d }
      };

      IList<string> anchors = CadReplayGeometryRules.FindOriginAnchorPoints(
          points,
          CadReplayGeometryRules.OriginAnchorToleranceMm);

      Assert.Equal(new[] { "p2", "p1" }, anchors);
    }

    [Fact]
    public void GetOriginPointCandidateNames_ContainsEnglishAndMacroRussianName()
    {
      // Имя признака Origin локализовано: английское «Origin» и русское «Исходная точка»
      // (имя из макроса, записанного русской SolidWorks). Кандидаты перебираются по порядку,
      // пока один не выделится через SelectByID2 (случай 135, E197).
      IList<string> candidates = CadReplayGeometryRules.GetOriginPointCandidateNames();

      Assert.Equal("Point1@Origin", candidates[0]);
      Assert.Equal("Point1@Исходная точка", candidates[1]);
      Assert.Equal(2, candidates.Count);
    }

    [Fact]
    public void ShouldBuildSketches_EmptyTree_BuildsSketch()
    {
      // Свободных эскизов в дереве нет — агент строит эскиз сам, иначе на пустом дереве
      // профиль не выделился бы и шаг упал с sw_error (случай 131, E198).
      Assert.True(CadReplayGeometryRules.ShouldBuildSketches(0));
    }

    [Fact]
    public void ShouldBuildSketches_FreeSketchPresent_SkipsSketchCreation()
    {
      // Свободный эскиз в дереве есть — оператор уже нарисовал профиль, агент лишь
      // достраивает шаг поверх него (живой сдвиг стадии 3, E191(в)).
      Assert.False(CadReplayGeometryRules.ShouldBuildSketches(1));
      Assert.False(CadReplayGeometryRules.ShouldBuildSketches(3));
    }

    [Fact]
    public void TryResolveDimensionKind_TwoSketchPoints_ResolvesDistance()
    {
      // Случай 137: размер между двумя точками эскиза (attached = 2 точки) —
      // вид distance, цели — ref точек DSL по координатам.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d } },
        { "p2", new CadSketchPoint { Ref = "p2", X = 80d, Y = 0d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p1", End = "p2" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 0, 0 },
          new List<double[]> { new[] { 0d, 0d }, new[] { 80d, 0d } },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.DistanceDimensionKind, kind);
      Assert.Equal(new[] { "p1", "p2" }, targets);
    }

    [Fact]
    public void TryResolveDimensionKind_LineEndpoints_ResolvesDistance()
    {
      // Случай 137: AttachedEntities линейного размера — концы отрезка как SketchPoint,
      // и они совпадают с точками DSL. Чистое правило (как и прежний код съёма)
      // распознаёт такой размер как distance: distance-ветка проверяется первой,
      // а реплей для distance находит linked-сегмент и размерит сам отрезок (§3.3).
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d } },
        { "p2", new CadSketchPoint { Ref = "p2", X = 80d, Y = 0d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p1", End = "p2" }
      };

      string kind;
      string target;
      IList<string> targets;

      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 0, 0 },
          new List<double[]> { new[] { 0d, 0d }, new[] { 80d, 0d } },
          out kind, out target, out targets));
      Assert.Equal(CadReplayGeometryRules.DistanceDimensionKind, kind);
      Assert.Equal(new[] { "p1", "p2" }, targets);
    }

    [Fact]
    public void TryResolveDimensionKind_LineEndpointsOutsideDsl_NotResolved()
    {
      // Случай 137: концы линейного размера не совпадают ни с точками DSL, ни с
      // start/end отрезка — вид не распознаётся, и съём обязан это логировать
      // (E196(а)), а не молча терять размер.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d } },
        { "p2", new CadSketchPoint { Ref = "p2", X = 80d, Y = 0d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p1", End = "p2" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.False(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 0, 0 },
          new List<double[]> { new[] { 5d, 0d }, new[] { 85d, 0d } },
          out kind, out target, out targets));
      Assert.Equal(string.Empty, kind);
    }

    [Fact]
    public void TryResolveDimensionKind_ArcAttached_NotResolved()
    {
      // Случай 137: размер, привязанный к дуге (скругление), в DSL-контракт MVP не
      // входит — вид не распознаётся, и съём обязан это логировать, а не молчать.
      // Уточнение случая 137 (живой лог s_20261225_0413): радиусный размер по дуге
      // распознаётся (ветка radius ниже) — эта проверка покрывает дугу с центром,
      // которого нет в DSL (цель не находится).
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d } },
        { "p2", new CadSketchPoint { Ref = "p2", X = 10d, Y = 0d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "a1", Kind = CadSegmentKind.Arc, Start = "p1", End = "p2", Center = "p1" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.False(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 1, -1 },
          new List<double[]> { null, null },
          out kind, out target, out targets));
      Assert.Equal(string.Empty, kind);
    }

    [Fact]
    public void TryResolveDimensionKind_ArcAttachedWithCenter_ResolvesRadius()
    {
      // Случай 137 (уточнение по живому логу s_20261225_0413): радиусный размер
      // скругления привязан к ОДНОЙ дуге; центр дуги совпадает с центром DSL-дуги —
      // вид radius, цель — ref дуги.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d } },
        { "p2", new CadSketchPoint { Ref = "p2", X = 10d, Y = 0d } },
        { "c1", new CadSketchPoint { Ref = "c1", X = 10d, Y = 10d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "a1", Kind = CadSegmentKind.Arc, Start = "p1", End = "p2", Center = "c1" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 1 },
          new List<double[]> { new[] { 10d, 10d } },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.RadiusDimensionKind, kind);
      Assert.Equal("a1", target);
    }

    [Fact]
    public void FindArcRefByCenter_MatchesArcCenter_ReturnsRef()
    {
      // Случай 137 (уточнение): центр связанной дуги совпадает с центром DSL-дуги
      // (допуск DimensionAttachToleranceMm) — возвращается ref дуги.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "c1", new CadSketchPoint { Ref = "c1", X = 10d, Y = 10d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "a1", Kind = CadSegmentKind.Arc, Center = "c1" }
      };

      Assert.Equal("a1", CadReplayGeometryRules.FindArcRefByCenter(new[] { 10d, 10d }, segments, points));
      Assert.Equal(string.Empty, CadReplayGeometryRules.FindArcRefByCenter(new[] { 10.5d, 10d }, segments, points));
      Assert.Equal(string.Empty, CadReplayGeometryRules.FindArcRefByCenter(null, segments, points));
    }

    [Fact]
    public void TryResolveDimensionKind_WrongEntityCount_NotResolved()
    {
      // Случай 137:attached-сущностей меньше двух (или больше) — вид не определяется.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d } }
      };
      var segments = new List<CadSketchSegment>();

      string kind;
      string target;
      IList<string> targets;
      Assert.False(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 0 },
          new List<double[]> { new[] { 0d, 0d } },
          out kind, out target, out targets));
      Assert.Equal(string.Empty, kind);
    }

    [Fact]
    public void TryResolveDimensionKind_TwoParallelAttachedLines_ResolvesLineDistance()
    {
      // Случай 140 (живой лог s_20261225_0521): линейный размер сторон скруглённой
      // пластины привязан SolidWorks к ДВУМ РАЗНЫМ параллельным отрезкам (не к одному
      // и не к точкам). attached=SketchLine(-30,0)->30,0), SketchLine(-30,50)->30,50):
      // две горизонтальные линии, расстояние между ними = 50 мм. Вид — line_distance,
      // цели — ref двух отрезков DSL (каждый по своим концам).
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = -30d, Y = 0d } },
        { "p2", new CadSketchPoint { Ref = "p2", X = 30d, Y = 0d } },
        { "p3", new CadSketchPoint { Ref = "p3", X = -30d, Y = 50d } },
        { "p4", new CadSketchPoint { Ref = "p4", X = 30d, Y = 50d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p1", End = "p2" },
        new CadSketchSegment { Ref = "l2", Kind = CadSegmentKind.Line, Start = "p3", End = "p4" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 2, 2 },
          new List<double[]>
          {
            new[] { -30d, 0d, 30d, 0d },
            new[] { -30d, 50d, 30d, 50d }
          },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.LineDistanceDimensionKind, kind);
      Assert.Equal(new[] { "l1", "l2" }, targets);
    }

    [Fact]
    public void TryResolveDimensionKind_SingleAttachedLine_ResolvesLength()
    {
      // Случай 140: линейный размер одного отрезка привязан к самому отрезку (одна
      // связанная линейная сущность). Цель — ref этого отрезка DSL по концам.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d } },
        { "p2", new CadSketchPoint { Ref = "p2", X = 80d, Y = 0d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p1", End = "p2" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 2 },
          new List<double[]> { new[] { 0d, 0d, 80d, 0d } },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.LengthDimensionKind, kind);
      Assert.Equal("l1", target);
    }

    [Fact]
    public void TryResolveDimensionKind_TwoAttachedLinesOutsideDsl_NotResolved()
    {
      // Случай 140: концы attached-отрезков не совпадают ни с одним отрезком DSL —
      // вид не распознаётся, и съём обязан это логировать (E196(а)).
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d } },
        { "p2", new CadSketchPoint { Ref = "p2", X = 80d, Y = 0d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p1", End = "p2" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.False(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 2, 2 },
          new List<double[]>
          {
            new[] { 5d, 0d, 85d, 0d },
            new[] { 85d, 0d, 5d, 0d }
          },
          out kind, out target, out targets));
      Assert.Equal(string.Empty, kind);
    }

    [Fact]
    public void ResolveLineDistancePlacement_HorizontalLines_PlacesToSideVerticalDirection()
    {
      // Случай 140: две горизонтальные линии (y=0 и y=50 мм). Размер измеряет
      // вертикальное расстояние, поэтому направление вертикальное, а точку постановки
      // смещаем вдоль линий за их конец (чтобы текст не ложился на геометрию).
      double x;
      double y;
      int direction;
      CadReplayGeometryRules.ResolveLineDistancePlacement(
          -0.030d, 0d, 0.030d, 0d,      // отрезок A: (-30,0)->(30,0) мм
          -0.030d, 0.050d, 0.030d, 0.050d, // отрезок B: (-30,50)->(30,50) мм
          out x, out y, out direction);

      Assert.Equal(CadReplayGeometryRules.VerticalDimensionDirection, direction);
      // Середина между линиями — (0; 25 мм); смещение вдоль A (ось X) за конец + 15 мм.
      Assert.Equal(0.045d, x, 9);
      Assert.Equal(0.025d, y, 9);
    }

    [Fact]
    public void ResolveLineDistancePlacement_VerticalLines_PlacesAboveHorizontalDirection()
    {
      // Случай 140: две вертикальные линии (x=-40 и x=40 мм). Размер измеряет
      // горизонтальное расстояние, направление горизонтальное, точка постановки —
      // за конец отрезка A (вверх вдоль B-направления… вдоль отрезка A).
      double x;
      double y;
      int direction;
      CadReplayGeometryRules.ResolveLineDistancePlacement(
          -0.040d, 0.010d, -0.040d, 0.040d, // отрезок A: (-40,10)->(-40,40) мм
          0.040d, 0.010d, 0.040d, 0.040d,   // отрезок B: (40,10)->(40,40) мм
          out x, out y, out direction);

      Assert.Equal(CadReplayGeometryRules.HorizontalDimensionDirection, direction);
      // Середина между линиями — (0; 25 мм); смещение вдоль A (ось Y) за конец + 15 мм.
      Assert.Equal(0d, x, 9);
      Assert.Equal(0.055d, y, 9);
    }

    [Fact]
    public void TryResolveConstraintTargets_Equal_MapsTypeAndCommand()
    {
      // Случай 139: ограничение «равенство» (равные радиусы дуг — «Симметричные» в UI)
      // снимается при съёме через RelationManager и ставится при реплее командой
      // SketchAddConstraints по групповому выделению (sgSAMELENGTH, см. примечание:
      // sgEQUAL на дугах/окружностях в SolidWorks не срабатывает).
      int relationType;
      IList<string> targets;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveConstraintTargets(
          "equal",
          new[] { "a1", "a2", "a3", "a4" },
          out relationType,
          out targets,
          out error));
      Assert.Equal(CadReplayGeometryRules.EqualConstraintType, relationType);
      Assert.Equal(new[] { "a1", "a2", "a3", "a4" }, targets);
      Assert.Null(error);
      Assert.Equal("sgSAMELENGTH", CadReplayGeometryRules.ResolveConstraintCommand(relationType));
    }

    [Fact]
    public void RelationTypeCodes_MatchSwConstraintTypeValues()
    {
      // Случай 143: GetRelationType возвращает swConstraintType_e, а НЕ
      // swSketchFullyDefineRelationType_e — коды съёма Tangent=6, Midpoint=12,
      // Equal=14 (SAMELENGTH). Раньше сравнивали с 8/256/1 и relation'ы не снимались.
      Assert.Equal(6, CadReplayGeometryRules.TangentRelationTypeCode);
      Assert.Equal(12, CadReplayGeometryRules.MidpointRelationTypeCode);
      Assert.Equal(14, CadReplayGeometryRules.EqualRelationTypeCode);
    }

    [Fact]
    public void TryResolveConstraintTargets_Tangent_MapsTypeAndCommand()
    {
      // Случай 141: ограничение «касательность» (сопряжённые скругления углов —
      // дуга + отрезок) снимается при съёме через RelationManager (Tangent = 8) и
      // ставится при реплее командой SketchAddConstraints("sgTANGENT") по групповому
      // выделению двух сущностей.
      int relationType;
      IList<string> targets;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveConstraintTargets(
          "tangent",
          new[] { "a1", "l1" },
          out relationType,
          out targets,
          out error));
      Assert.Equal(CadReplayGeometryRules.TangentConstraintType, relationType);
      Assert.Equal(new[] { "a1", "l1" }, targets);
      Assert.Null(error);
      Assert.Equal("sgTANGENT", CadReplayGeometryRules.ResolveConstraintCommand(relationType));
    }

    [Fact]
    public void TryResolveConstraintTargets_Midpoint_MapsTypeAndCommand()
    {
      // Случай 141: ограничение «средняя точка» (линия, привязанная к нулевой точке
      // по центру линии) снимается при съёме через RelationManager (Midpoint = 256) и
      // ставится при реплее командой SketchAddConstraints("sgATMIDDLE") по групповому
      // выделению отрезка и точки (origin — токен, не сегмент).
      int relationType;
      IList<string> targets;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveConstraintTargets(
          "midpoint",
          new[] { "l1", "origin" },
          out relationType,
          out targets,
          out error));
      Assert.Equal(CadReplayGeometryRules.MidpointConstraintType, relationType);
      Assert.Equal(new[] { "l1", "origin" }, targets);
      Assert.Null(error);
      Assert.Equal("sgATMIDDLE", CadReplayGeometryRules.ResolveConstraintCommand(relationType));
      Assert.Equal(2, CadReplayGeometryRules.MidpointTargetCount);
    }

    [Fact]
    public void TryResolveDimensionKind_PointAndLine_ResolvesPointLineDistance()
    {
      // Случай 145: линейный размер «от точки до отрезка» привязан SolidWorks к паре
      // точка+отрезок (живой лог s_20261225_0920: attached=SketchPoint(67.647, 15),
      // SketchLine(0, 0) -> 50, 0), value=15 мм). Раньше пара не распознавалась и
      // размер терялся с предупреждением.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p4", new CadSketchPoint { Ref = "p4", X = 0d, Y = 0d } },
        { "p5", new CadSketchPoint { Ref = "p5", X = 50d, Y = 0d } },
        { "p6", new CadSketchPoint { Ref = "p6", X = 67.647d, Y = 15d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p4", End = "p5" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 0, 2 },
          new List<double[]> { new[] { 67.647d, 15d }, new[] { 0d, 0d, 50d, 0d } },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.PointLineDistanceDimensionKind, kind);
      Assert.Equal(new[] { "p6", "l1" }, targets);
    }

    [Fact]
    public void TryResolveDimensionKind_LineAndPoint_ResolvesPointLineDistance()
    {
      // Случай 145: порядок attached-сущностей не важен — точка может идти второй.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p4", new CadSketchPoint { Ref = "p4", X = 0d, Y = 0d } },
        { "p5", new CadSketchPoint { Ref = "p5", X = 50d, Y = 0d } },
        { "p6", new CadSketchPoint { Ref = "p6", X = 67.647d, Y = 15d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p4", End = "p5" }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 2, 0 },
          new List<double[]> { new[] { 0d, 0d, 50d, 0d }, new[] { 67.647d, 15d } },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.PointLineDistanceDimensionKind, kind);
      Assert.Equal(new[] { "p6", "l1" }, targets);
    }

    [Fact]
    public void TryResolveAngleDimensionKind_TwoLines_ResolvesAngle()
    {
      // Случай 145: угловой размер (оператор проставил углы на непараллельных
      // отрезках пластины-многогранника) привязан к двум отрезкам; вид определяется
      // типом размера (swDimensionParamTypeDoubleAngular), а не геометрией — поэтому
      // отдельное правило, а не ветка TryResolveDimensionKind (там пара линий — это
      // line_distance).
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p4", new CadSketchPoint { Ref = "p4", X = 0d, Y = 0d } },
        { "p5", new CadSketchPoint { Ref = "p5", X = 50d, Y = 0d } },
        { "p6", new CadSketchPoint { Ref = "p6", X = 67.647d, Y = 15d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p4", End = "p5" },
        new CadSketchSegment { Ref = "l2", Kind = CadSegmentKind.Line, Start = "p5", End = "p6" }
      };

      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveAngleDimensionKind(
          segments,
          new List<int> { 2, 2 },
          new List<double[]> { new[] { 0d, 0d, 50d, 0d }, new[] { 50d, 0d, 67.647d, 15d } },
          points,
          out targets));

      Assert.Equal(new[] { "l1", "l2" }, targets);
    }

    [Fact]
    public void TryResolveAngleDimensionKind_SameLine_Fails()
    {
      // Случай 145: угловой размер не может быть привязан к одному и тому же отрезку
      // дважды — вид не распознаётся.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p4", new CadSketchPoint { Ref = "p4", X = 0d, Y = 0d } },
        { "p5", new CadSketchPoint { Ref = "p5", X = 50d, Y = 0d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p4", End = "p5" }
      };

      IList<string> targets;
      Assert.False(CadReplayGeometryRules.TryResolveAngleDimensionKind(
          segments,
          new List<int> { 2, 2 },
          new List<double[]> { new[] { 0d, 0d, 50d, 0d }, new[] { 0d, 0d, 50d, 0d } },
          points,
          out targets));
      Assert.Empty(targets);
    }

    [Fact]
    public void RadiansToDegrees_DegreesToRadians_RoundTrip()
    {
      // Случай 145: SystemValue углового размера — в радианах (системные единицы
      // SolidWorks), в DSL значение хранится в градусах.
      Assert.Equal(90d, CadReplayGeometryRules.RadiansToDegrees(System.Math.PI / 2d), 9);
      Assert.Equal(System.Math.PI / 2d, CadReplayGeometryRules.DegreesToRadians(90d), 9);
      Assert.Equal(45d, CadReplayGeometryRules.RadiansToDegrees(CadReplayGeometryRules.DegreesToRadians(45d)), 9);
    }

    [Fact]
    public void CoincidentRelationTypeCode_MatchesSwConstraintType()
    {
      // Случай 145: в GetRelationType совпадение — swConstraintType_COINCIDENT = 9.
      Assert.Equal(9, CadReplayGeometryRules.CoincidentRelationTypeCode);
    }

    [Fact]
    public void TryResolveConstraintTargets_Coincident_MapsTypeAndCommand()
    {
      // Случай 145: совпадение точки эскиза с началом координат снимается при съёме
      // (relation type=9) и ставится при реплее командой sgCOINCIDENT по выделению
      // точки и origin (origin — токен, не сегмент).
      int relationType;
      IList<string> targets;
      string error;
      Assert.True(CadReplayGeometryRules.TryResolveConstraintTargets(
          "coincident",
          new[] { "origin", "p4" },
          out relationType,
          out targets,
          out error));
      Assert.Equal(CadReplayGeometryRules.CoincidentConstraintType, relationType);
      Assert.Equal(new[] { "origin", "p4" }, targets);
      Assert.Null(error);
      Assert.Equal("sgCOINCIDENT", CadReplayGeometryRules.ResolveConstraintCommand(relationType));
    }

    [Fact]
    public void FindArcRefByCenter_MatchesCircleCenter_ReturnsRef()
    {
      // Случай 148: диаметральный размер окружности отверстия — SolidWorks отдаёт
      // attached = SketchArc, а в DSL цель — окружность (circle). FindArcRefByCenter
      // должен находить и окружность (раньше искались только дуги, и диаметр терялся).
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 60d, Y = 30d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "c1", Kind = CadSegmentKind.Circle, Center = "p1", Radius = 15d }
      };

      Assert.Equal("c1", CadReplayGeometryRules.FindArcRefByCenter(new[] { 60d, 30d }, segments, points));
      Assert.Equal(string.Empty, CadReplayGeometryRules.FindArcRefByCenter(new[] { 61d, 30d }, segments, points));
    }

    [Fact]
    public void IsDiameterDimensionValue_CircleValueEqualsDiameter_ReturnsTrue()
    {
      // Случай 148: для окружности SolidWorks отдаёт SystemValue = диаметр (30 мм при
      // радиусе 15) — вид diameter; для дуги-скругления значение = радиус — вид radius.
      var circle = new CadSketchSegment { Ref = "c1", Kind = CadSegmentKind.Circle, Radius = 15d };
      var arc = new CadSketchSegment { Ref = "a1", Kind = CadSegmentKind.Arc, Radius = 15d };

      Assert.True(CadReplayGeometryRules.IsDiameterDimensionValue(30d, circle));
      Assert.False(CadReplayGeometryRules.IsDiameterDimensionValue(15d, circle));
      Assert.False(CadReplayGeometryRules.IsDiameterDimensionValue(30d, arc));
      Assert.False(CadReplayGeometryRules.IsDiameterDimensionValue(30d, null));
    }

    [Fact]
    public void ResolveRadialDimensionKind_TypeCode_TakesPriorityOverValue()
    {
      // Случай 149: вид радиального размера определяется кодом типа SolidWorks
      // (IDisplayDimension.Type2: 6 — диаметральный, 5 — радиальный), а не значением.
      // Живой случай s_20261226_1311: окружность R30 и размер-радиус 30 — код 5 → radius;
      // прежняя эвристика по значению здесь давала верный radius, но для диаметрального
      // размера с value, совпавшим с радиусом, ошиблась бы.
      var circle = new CadSketchSegment { Ref = "c1", Kind = CadSegmentKind.Circle, Radius = 30d };

      Assert.Equal(CadReplayGeometryRules.DiameterDimensionKind,
          CadReplayGeometryRules.ResolveRadialDimensionKind(
              CadReplayGeometryRules.SwDiameterDimensionTypeCode, 30d, circle));
      Assert.Equal(CadReplayGeometryRules.RadiusDimensionKind,
          CadReplayGeometryRules.ResolveRadialDimensionKind(
              CadReplayGeometryRules.SwRadialDimensionTypeCode, 30d, circle));
      // Даже если значение равно радиусу, код диаметрального размера сильнее значения.
      Assert.Equal(CadReplayGeometryRules.DiameterDimensionKind,
          CadReplayGeometryRules.ResolveRadialDimensionKind(
              CadReplayGeometryRules.SwDiameterDimensionTypeCode, 15d, circle));
    }

    [Fact]
    public void ResolveRadialDimensionKind_UnknownTypeCode_FallsBackToValue()
    {
      // Случай 149: тип недоступен (0/иное) — фолбэк по значению (value ≈ 2 × radius).
      var circle = new CadSketchSegment { Ref = "c1", Kind = CadSegmentKind.Circle, Radius = 15d };
      var arc = new CadSketchSegment { Ref = "a1", Kind = CadSegmentKind.Arc, Radius = 15d };

      Assert.Equal(CadReplayGeometryRules.DiameterDimensionKind,
          CadReplayGeometryRules.ResolveRadialDimensionKind(0, 30d, circle));
      Assert.Equal(CadReplayGeometryRules.RadiusDimensionKind,
          CadReplayGeometryRules.ResolveRadialDimensionKind(0, 15d, circle));
      Assert.Equal(CadReplayGeometryRules.RadiusDimensionKind,
          CadReplayGeometryRules.ResolveRadialDimensionKind(0, 30d, arc));
    }

    [Fact]
    public void TryResolveDimensionKind_CircleAttached_ResolvesRadius()
    {
      // Случай 148: окружность в DSL (circle) при attached = SketchArc распознаётся как
      // радиальный вид с целью-окружностью; уточнение diameter делает CaptureDimensions.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 60d, Y = 30d } }
      };
      var segments = new List<CadSketchSegment>
      {
        new CadSketchSegment { Ref = "c1", Kind = CadSegmentKind.Circle, Center = "p1", Radius = 15d }
      };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 1 },
          new List<double[]> { new[] { 60d, 30d } },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.RadiusDimensionKind, kind);
      Assert.Equal("c1", target);
    }

    [Fact]
    public void TryResolveDimensionKind_PointAndEdge_ResolvesPointEdgeDistance()
    {
      // Случай 148: размеры до центра отверстия от кромок пластины привязаны SolidWorks
      // к паре «точка эскиза + кромка тела» (живой лог s_20261226_1140:
      // attached=__ComObject, SketchPoint(60, 30), value=30/60 мм). Кромка вне эскиза,
      // поэтому её концы пишутся в цель как токен edge:x1,y1,z1;x2,y2,z2.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 60d, Y = 30d } }
      };
      var segments = new List<CadSketchSegment>();
      double[] edgeCoords = new[] { 0d, 0d, 0d, 0d, 0d, 60d };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 0, 3 },
          new List<double[]> { new[] { 60d, 30d }, edgeCoords },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.PointEdgeDistanceDimensionKind, kind);
      Assert.Equal("p1", targets[0]);
      Assert.Equal(CadReplayGeometryRules.FormatEdgeToken(edgeCoords), targets[1]);
    }

    [Fact]
    public void TryResolveDimensionKind_EdgeAndPoint_ResolvesPointEdgeDistance()
    {
      // Случай 148: порядок attached-сущностей не важен — кромка может идти первой.
      var points = new Dictionary<string, CadSketchPoint>
      {
        { "p1", new CadSketchPoint { Ref = "p1", X = 60d, Y = 30d } }
      };
      var segments = new List<CadSketchSegment>();
      double[] edgeCoords = new[] { 0d, 0d, 0d, 120d, 0d, 0d };

      string kind;
      string target;
      IList<string> targets;
      Assert.True(CadReplayGeometryRules.TryResolveDimensionKind(
          points, segments,
          new List<int> { 3, 0 },
          new List<double[]> { edgeCoords, new[] { 60d, 30d } },
          out kind, out target, out targets));

      Assert.Equal(CadReplayGeometryRules.PointEdgeDistanceDimensionKind, kind);
      Assert.Equal("p1", targets[0]);
      Assert.Equal(CadReplayGeometryRules.FormatEdgeToken(edgeCoords), targets[1]);
    }

    [Fact]
    public void FormatEdgeToken_TryParseEdgeToken_RoundTrip()
    {
      // Случай 148: цель-токен кромки edge:x1,y1,z1;x2,y2,z2 (мм) — разбор и сборка
      // обратимы; неполные/битые координаты отклоняются.
      double[] coords = new[] { 0d, 0d, 0d, 0d, 0d, 60d };
      string token = CadReplayGeometryRules.FormatEdgeToken(coords);
      Assert.Equal("edge:0,0,0;0,0,60", token);

      double[] parsed;
      Assert.True(CadReplayGeometryRules.TryParseEdgeToken(token, out parsed));
      Assert.Equal(coords, parsed);

      Assert.False(CadReplayGeometryRules.TryParseEdgeToken("edge:0,0,0;0,0", out parsed));
      Assert.False(CadReplayGeometryRules.TryParseEdgeToken("p1", out parsed));
      Assert.False(CadReplayGeometryRules.TryParseEdgeToken(null, out parsed));
      Assert.Equal(string.Empty, CadReplayGeometryRules.FormatEdgeToken(new[] { 0d, 0d }));
    }

    [Fact]
    public void FormatFacePlaneToken_TryParseFacePlaneToken_RoundTrip()
    {
      // Случай 150: плоскость-грань face:nx,ny,nz,px,py,pz (мм) — разбор и сборка
      // обратимы; нормаль нормализуется; неполные/битые координаты отклоняются.
      double[] normal = new[] { 0d, 0d, 2d };
      double[] pointMm = new[] { 0d, 0d, 10d };
      string token = CadReplayGeometryRules.FormatFacePlaneToken(normal, pointMm);
      Assert.Equal("face:0,0,1,0,0,10", token);

      double[] parsedNormal;
      double[] parsedPoint;
      Assert.True(CadReplayGeometryRules.TryParseFacePlaneToken(token, out parsedNormal, out parsedPoint));
      Assert.Equal(new[] { 0d, 0d, 1d }, parsedNormal);
      Assert.Equal(new[] { 0d, 0d, 10d }, parsedPoint);

      Assert.False(CadReplayGeometryRules.TryParseFacePlaneToken("face:0,0,1,0,0", out parsedNormal, out parsedPoint));
      Assert.False(CadReplayGeometryRules.TryParseFacePlaneToken("front", out parsedNormal, out parsedPoint));
      Assert.False(CadReplayGeometryRules.TryParseFacePlaneToken(null, out parsedNormal, out parsedPoint));
      Assert.Equal(string.Empty, CadReplayGeometryRules.FormatFacePlaneToken(new[] { 0d, 0d }, pointMm));
    }

    [Fact]
    public void FacePlaneMatches_SamePlane_ReturnsTrue()
    {
      // Случай 150: грань пластины (нормаль +Z, z=10 мм) совпадает с записанной плоскостью.
      double[] expectedNormal = new[] { 0d, 0d, 1d };
      double[] expectedPoint = new[] { 0d, 0d, 10d };
      double[] actualNormal = new[] { 0d, 0d, 1d };
      double[] actualPoint = new[] { 10d, 20d, 10d };

      Assert.True(CadReplayGeometryRules.FacePlaneMatches(
          expectedNormal, expectedPoint, actualNormal, actualPoint));

      // Нормаль в обратную сторону тоже совпадение (плоскость та же).
      Assert.True(CadReplayGeometryRules.FacePlaneMatches(
          expectedNormal, expectedPoint, new[] { 0d, 0d, -1d }, new[] { 0d, 0d, 10d }));
    }

    [Fact]
    public void FacePlaneMatches_DifferentPlane_ReturnsFalse()
    {
      // Случай 150: передняя плоскость (z=0) не совпадает с верхней гранью (z=10).
      double[] expectedNormal = new[] { 0d, 0d, 1d };
      double[] expectedPoint = new[] { 0d, 0d, 10d };

      Assert.False(CadReplayGeometryRules.FacePlaneMatches(
          expectedNormal, expectedPoint, new[] { 0d, 0d, 1d }, new[] { 0d, 0d, 0d }));

      // Перпендикулярная нормаль не совпадает.
      Assert.False(CadReplayGeometryRules.FacePlaneMatches(
          expectedNormal, expectedPoint, new[] { 0d, 1d, 0d }, new[] { 0d, 0d, 10d }));
    }

    [Theory]
    [InlineData("through", true)]
    [InlineData("THROUGH", true)]
    [InlineData(" through ", true)]
    [InlineData("120", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsThroughDepth_RecognizesToken(string expr, bool expected)
    {
      // Случай 152: depth.expr="through" — признак «Насквозь»; число — обычная глубина.
      Assert.Equal(expected, CadReplayGeometryRules.IsThroughDepth(expr));
    }
  }
}