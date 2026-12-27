using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты парсера JSONL-лога Cad-сессии (Слой 4 ТЗ <c>velum_tz_cadops_replay.md</c>).
  /// Защищают контракт §3.1–§3.3: различение записей по явному полю <c>type</c>,
  /// проверку ссылок внутри лога и разбор отпечатка геометрии.
  /// </summary>
  public class CadLogParserTests
  {
    private static string FixturePath
    {
      get { return Path.Combine(AppContext.BaseDirectory, "CadFixtures", "cad_session_static.jsonl"); }
    }

    private static CadParseResult ParseFixture()
    {
      Assert.True(File.Exists(FixturePath), "статический лог не скопирован в выход тестов: " + FixturePath);
      return CadLogParser.ParseFile(FixturePath);
    }

    [Fact]
    public void Parse_StaticFixture_HeaderAndFourOperations_NoErrors()
    {
      CadParseResult result = ParseFixture();

      Assert.False(result.HasErrors);
      Assert.NotNull(result.Header);
      Assert.Equal("s_static_stage0", result.Header.SessionId);
      // Имя шаблона — данные сессии (у пользователя это «Деталь.prtdot»), а не часть
      // контракта: проверяем форму, а не конкретное значение.
      Assert.EndsWith(".prtdot", result.Header.Template);
      Assert.Equal("pulse-on", result.Header.AgentMode);
      Assert.Equal(CadLogParser.ExpectedFormat, result.Header.Format);
      Assert.Equal(4, result.Operations.Count);
      Assert.False(result.HasManualPatch);
    }

    [Fact]
    public void Parse_StaticFixture_SketchDsl_PointsSegmentsConstraintsDimensions()
    {
      CadParseResult result = ParseFixture();
      CadLogRecord first = result.Operations.First();

      Assert.NotNull(first.Sketch);
      Assert.Equal("sk_001", first.Sketch.Id);
      Assert.Equal("front", first.Sketch.Plane);
      Assert.Equal(4, first.Sketch.Points.Count);
      Assert.Equal(4, first.Sketch.Segments.Count);
      Assert.All(first.Sketch.Segments, segment => Assert.Equal(CadSegmentKind.Line, segment.Kind));
      Assert.Equal(2, first.Sketch.Constraints.Count);
      Assert.Equal(2, first.Sketch.Dimensions.Count);
      Assert.Equal("40", first.Sketch.Dimensions[0].Expr);
      Assert.Equal(new[] { "p1", "p4" }, first.Sketch.Dimensions[1].Targets);
    }

    [Fact]
    public void Parse_StaticFixture_FeatureOperations_KeepFromDirAndDepth()
    {
      CadParseResult result = ParseFixture();
      CadLogRecord extrude = result.Operations.First(op => op.Seq == 2);
      CadLogRecord cut = result.Operations.First(op => op.Seq == 4);

      Assert.Equal("feature.extrude", extrude.Op);
      Assert.Equal("sk_001", extrude.From);
      Assert.Equal("normal", extrude.Dir);
      Assert.Equal("10", extrude.DepthExpr);

      Assert.Equal("feature.cut", cut.Op);
      Assert.Equal("sk_002", cut.From);
      Assert.Equal("4", cut.DepthExpr);
    }

    [Fact]
    public void Parse_ManualPatch_IsNotTreatedAsOperation()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"manual_patch\",\"seq\":1,\"id\":\"mp_1\",\"src\":\"human\",\"desc\":\"ручная фаска\"}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.False(result.HasErrors);
      Assert.Empty(result.Operations);
      Assert.True(result.HasManualPatch);

      CadLogRecord patch = result.Records.Single(record => record.Kind == CadLogRecordKind.ManualPatch);
      Assert.Equal("mp_1", patch.Id);
      Assert.Equal("human", patch.Source);
    }

    [Fact]
    public void Parse_MissingHeader_ReportsError()
    {
      const string log = "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\"}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.True(result.HasErrors);
      Assert.Contains(result.Errors, error => error.Contains("нет заголовка"));
      Assert.Null(result.Header);
    }

    [Fact]
    public void Parse_UnknownFormat_ReportsError()
    {
      const string log = "{\"type\":\"session_header\",\"format\":\"velum.cadlog/2.0\",\"session\":{\"id\":\"s_1\"}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.True(result.HasErrors);
      Assert.Contains(result.Errors, error => error.Contains("формат лога"));
    }

    [Fact]
    public void Parse_UnknownRecordType_ReportsErrorWithLineNumber()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"whatever\",\"seq\":1}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.True(result.HasErrors);
      CadLogRecord broken = result.Records.Single(record => record.Kind == CadLogRecordKind.Unknown);
      Assert.Equal(2, broken.LineNumber);
      Assert.False(broken.IsValid);
    }

    [Fact]
    public void Parse_OperationBeforeHeader_ReportsError()
    {
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\"}\n" +
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.True(result.HasErrors);
      Assert.Contains(result.Records[0].Errors, error => error.Contains("до заголовка"));
    }

    [Fact]
    public void Parse_UnknownFromReference_ReportsError()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"ft_1\",\"op\":\"feature.extrude\",\"from\":\"sk_missing\",\"dir\":\"normal\"}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.True(result.HasErrors);
      CadLogRecord broken = result.Records.Single(record => record.Kind == CadLogRecordKind.Operation);
      Assert.Contains(broken.Errors, error => error.Contains("from"));
    }

    [Fact]
    public void Parse_DuplicateOperationId_ReportsError()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\"}\n" +
          "{\"type\":\"op\",\"seq\":2,\"id\":\"sk_1\",\"op\":\"sketch.create\"}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.True(result.HasErrors);
      Assert.Contains(result.Records[2].Errors, error => error.Contains("уже используется"));
    }

    [Fact]
    public void Parse_SketchSegmentReferencesMissingPoint_ReportsError()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"id\":\"sk_1\",\"plane\":\"front\",\"points\":[{\"ref\":\"p1\",\"xy\":[0,0]}]," +
          "\"segments\":[{\"ref\":\"l1\",\"kind\":\"line\",\"start\":\"p1\",\"end\":\"p_ghost\"}]}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.True(result.HasErrors);
      CadLogRecord broken = result.Records.Single(record => record.Kind == CadLogRecordKind.Operation);
      Assert.Contains(broken.Errors, error => error.Contains("p_ghost"));
    }

    [Fact]
    public void Parse_UnknownPlane_ReportsError()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"back\"}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.True(result.HasErrors);
      CadLogRecord broken = result.Records.Single(record => record.Kind == CadLogRecordKind.Operation);
      Assert.Contains(broken.Errors, error => error.Contains("плоскость"));
    }

    [Fact]
    public void Parse_FacePlaneToken_IsAccepted()
    {
      // Случай 150: plane="face:nx,ny,nz,px,py,pz" (эскиз на грани тела) — валидный
      // токен плоскости, разбор не должен отклонять его как неизвестную плоскость.
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"face:0,0,1,0,0,10\"," +
          "\"sketch\":{\"id\":\"sk_1\",\"plane\":\"face:0,0,1,0,0,10\",\"points\":[{\"ref\":\"p1\",\"xy\":[60,30]}]," +
          "\"segments\":[{\"ref\":\"c1\",\"kind\":\"circle\",\"start\":\"\",\"end\":\"\",\"center\":\"p1\",\"radius\":15}]," +
          "\"constraints\":[],\"dimensions\":[]}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.False(result.HasErrors);
      CadLogRecord record = result.Operations.Single();
      Assert.Equal("face:0,0,1,0,0,10", record.Plane);
      Assert.Equal("face:0,0,1,0,0,10", record.Sketch.Plane);
    }

    [Fact]
    public void Parse_DateLikeStrings_AreKeptAsText()
    {
      // Регресс: Newtonsoft по умолчанию превращает строки, похожие на дату, в DateTime,
      // и исходный текст лога теряется (culture-зависимый формат вместо ISO-8601).
      // Для лога это порча данных: created_utc и expr обязаны доходить до реплея как есть.
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"},\"created_utc\":\"2026-12-14T15:47:00Z\"}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\",\"depth\":{\"expr\":\"2026-12\"}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.Equal("2026-12-14T15:47:00Z", result.Header.CreatedUtc);
      Assert.Equal("2026-12", result.Operations.Single().DepthExpr);
    }

    [Fact]
    public void ParseFingerprint_ParsesMassVolumeAndBbox()
    {
      CadFingerprint fingerprint = CadLogParser.ParseFingerprint("mass=0.785;vol=0.00001;bbox=0.04,0.025,0.01");

      Assert.Equal(0.785, fingerprint.Mass, 10);
      Assert.Equal(0.00001, fingerprint.Volume, 12);
      Assert.Equal(0.04, fingerprint.BboxX, 10);
      Assert.Equal(0.025, fingerprint.BboxY, 10);
      Assert.Equal(0.01, fingerprint.BboxZ, 10);
      Assert.False(fingerprint.IsEmpty);
    }

    [Fact]
    public void ParseFingerprint_EmptyString_IsEmpty()
    {
      Assert.True(CadLogParser.ParseFingerprint(string.Empty).IsEmpty);
      Assert.True(CadLogParser.ParseFingerprint(null).IsEmpty);
    }

    [Fact]
    public void Parse_FractionalPointCoords_AreReadUnderRussianCulture()
    {
      // Случай 102: JValue.ToString() culture-зависим — при ru-RU координата 7.5
      // приходила как "7,5" и инвариантный парсер читал её как 0, из-за чего отрезок
      // второго эскиза становился вырожденным.
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"id\":\"sk_1\",\"plane\":\"front\"," +
          "\"points\":[{\"ref\":\"p1\",\"xy\":[10,7.5]},{\"ref\":\"p2\",\"xy\":[30,17.5]}]," +
          "\"segments\":[{\"ref\":\"l1\",\"kind\":\"line\",\"start\":\"p1\",\"end\":\"p2\"}]}}\n";

      System.Globalization.CultureInfo previous = System.Threading.Thread.CurrentThread.CurrentCulture;
      try
      {
        System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("ru-RU");

        CadParseResult result = CadLogParser.Parse(log);

        CadSketchDsl sketch = result.Operations.Single().Sketch;
        Assert.Equal(7.5d, sketch.Points[0].Y, 12);
        Assert.Equal(30d, sketch.Points[1].X, 12);
        Assert.Equal(17.5d, sketch.Points[1].Y, 12);
      }
      finally
      {
        System.Threading.Thread.CurrentThread.CurrentCulture = previous;
      }
    }

    [Fact]
    public void Parse_ArcAndCircleSegments_ReadCenterRadiusAndDirection()
    {
      // Контракт реплея: дуга — center + start + end + dir; окружность — center + radius.
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"id\":\"sk_1\",\"plane\":\"front\"," +
          "\"points\":[{\"ref\":\"p1\",\"xy\":[0,0]},{\"ref\":\"p2\",\"xy\":[10,0]},{\"ref\":\"p3\",\"xy\":[5,8.66]}]," +
          "\"segments\":[" +
          "{\"ref\":\"a1\",\"kind\":\"arc\",\"start\":\"p1\",\"end\":\"p2\",\"center\":\"p3\",\"dir\":-1}," +
          "{\"ref\":\"c1\",\"kind\":\"circle\",\"center\":\"p1\",\"radius\":12.5}]}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.False(result.HasErrors);
      CadSketchDsl sketch = result.Operations.Single().Sketch;

      CadSketchSegment arc = sketch.Segments[0];
      Assert.Equal(CadSegmentKind.Arc, arc.Kind);
      Assert.Equal("p3", arc.Center);
      Assert.Equal(-1, arc.Direction);

      CadSketchSegment circle = sketch.Segments[1];
      Assert.Equal(CadSegmentKind.Circle, circle.Kind);
      Assert.Equal("p1", circle.Center);
      Assert.Equal(12.5d, circle.Radius, 12);
    }

    [Fact]
    public void Parse_ArcWithoutDirection_ReportsValidationError()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"id\":\"sk_1\",\"plane\":\"front\"," +
          "\"points\":[{\"ref\":\"p1\",\"xy\":[0,0]},{\"ref\":\"p2\",\"xy\":[10,0]}]," +
          "\"segments\":[{\"ref\":\"a1\",\"kind\":\"arc\",\"start\":\"p1\",\"end\":\"p2\",\"center\":\"p1\"}]}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      CadLogRecord record = result.Records.Single(r => r.Kind == CadLogRecordKind.Operation);
      Assert.False(record.IsValid);
      Assert.Contains(record.Errors, error => error.Contains("'dir'"));
    }

    [Fact]
    public void Parse_CircleWithoutRadius_ReportsValidationError()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"id\":\"sk_1\",\"plane\":\"front\"," +
          "\"points\":[{\"ref\":\"p1\",\"xy\":[0,0]}]," +
          "\"segments\":[{\"ref\":\"c1\",\"kind\":\"circle\",\"center\":\"p1\"}]}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      CadLogRecord record = result.Records.Single(r => r.Kind == CadLogRecordKind.Operation);
      Assert.False(record.IsValid);
      Assert.Contains(record.Errors, error => error.Contains("'radius'"));
    }

    [Fact]
    public void Parse_DiameterAndPointEdgeDistanceDimensions_Valid()
    {
      // Случай 148: диаметральный размер окружности (вид diameter, цель — окружность) и
      // расстояние от точки эскиза до кромки тела (вид point_edge_distance, цели — точка и
      // токен кромки edge:x1,y1,z1;x2,y2,z2).
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"id\":\"sk_1\",\"plane\":\"front\"," +
          "\"points\":[{\"ref\":\"p1\",\"xy\":[60,30]}]," +
          "\"segments\":[{\"ref\":\"c1\",\"kind\":\"circle\",\"center\":\"p1\",\"radius\":15}]," +
          "\"dimensions\":[" +
          "{\"ref\":\"dim1\",\"kind\":\"diameter\",\"target\":\"c1\",\"expr\":\"30\"}," +
          "{\"ref\":\"dim2\",\"kind\":\"point_edge_distance\",\"targets\":[\"p1\",\"edge:0,0,0;0,0,60\"],\"expr\":\"60\"}]}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      Assert.False(result.HasErrors);
      CadSketchDsl sketch = result.Operations.Single().Sketch;
      Assert.Equal(2, sketch.Dimensions.Count);
      Assert.Equal(CadReplayGeometryRules.DiameterDimensionKind, sketch.Dimensions[0].Kind);
      Assert.Equal("c1", sketch.Dimensions[0].Target);
      Assert.Equal(CadReplayGeometryRules.PointEdgeDistanceDimensionKind, sketch.Dimensions[1].Kind);
      Assert.Equal("p1", sketch.Dimensions[1].Targets[0]);
      Assert.Equal("edge:0,0,0;0,0,60", sketch.Dimensions[1].Targets[1]);
    }

    [Fact]
    public void Parse_PointEdgeDistanceWithBadEdgeToken_ReportsValidationError()
    {
      // Случай 148: токен кромки обязан разбираться как edge:x1,y1,z1;x2,y2,z2.
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"id\":\"sk_1\",\"plane\":\"front\"," +
          "\"points\":[{\"ref\":\"p1\",\"xy\":[60,30]}]," +
          "\"segments\":[{\"ref\":\"c1\",\"kind\":\"circle\",\"center\":\"p1\",\"radius\":15}]," +
          "\"dimensions\":[" +
          "{\"ref\":\"dim2\",\"kind\":\"point_edge_distance\",\"targets\":[\"p1\",\"edge:0,0\"],\"expr\":\"60\"}]}}\n";

      CadParseResult result = CadLogParser.Parse(log);

      CadLogRecord record = result.Records.Single(r => r.Kind == CadLogRecordKind.Operation);
      Assert.False(record.IsValid);
      Assert.Contains(record.Errors, error => error.Contains("point_edge_distance"));
    }

    [Fact]
    public void Parse_MissingFile_ReportsReadError()
    {
      CadParseResult result = CadLogParser.ParseFile(Path.Combine(Path.GetTempPath(), "no_such_cad_log_" + Guid.NewGuid().ToString("N") + ".jsonl"));

      Assert.True(result.HasErrors);
      Assert.Empty(result.Records);
    }

    [Fact]
    public void Parse_TokenCatalogMatchesEnginePrimaries()
    {
      // Контракт §3.4: имена токенов Velum обязаны совпадать буквально с первичниками
      // DefaultCadPrimaries.tmp в движке. Расхождение — дефект контракта, а не стиля.
      List<string> enginePrimaries = new List<string>
      {
        "cad.sketch.create",
        "cad.feature.extrude",
        "cad.feature.cut",
        "cad.feature.fillet",
        "cad.feature.chamfer",
        "cad.plane.front",
        "cad.plane.top",
        "cad.plane.right",
        "cad.dir.normal",
        "cad.dir.opposite"
      };

      Assert.Equal(enginePrimaries.OrderBy(x => x, StringComparer.Ordinal), CadTokenCatalog.All.OrderBy(x => x, StringComparer.Ordinal));
    }
  }
}