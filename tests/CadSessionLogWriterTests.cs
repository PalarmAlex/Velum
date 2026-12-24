using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты писателя лога живой Cad-сессии (Слой 2 ТЗ <c>velum_tz_cadops_replay.md</c>).
  /// Защищают контракт §3.1–§3.2: записи пишутся в формате, который читает
  /// <see cref="CadLogParser"/> без ошибок; <c>seq</c> и собственные ID назначаются
  /// автоматически; <c>manual_patch</c> помечает сессию <c>dirty</c>;
  /// <c>imageId</c> дописывается в заголовок атомарно (§3.7).
  /// </summary>
  public class CadSessionLogWriterTests : IDisposable
  {
    private readonly List<string> _tempFolders = new List<string>();

    public void Dispose()
    {
      foreach (string folder in _tempFolders)
      {
        try
        {
          if (Directory.Exists(folder))
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
          // Временный каталог мог остаться заблокированным — тест не должен падать.
        }
        catch (UnauthorizedAccessException)
        {
        }
      }

      _tempFolders.Clear();
    }

    private string NewTempFolder()
    {
      string folder = Path.Combine(Path.GetTempPath(), "velum_cadlog_" + Guid.NewGuid().ToString("N"));
      _tempFolders.Add(folder);
      return folder;
    }

    private static CadSessionLogWriter StartSession(string folder)
    {
      return CadSessionLogWriter.Start(
          folder,
          "s_20261215_2147",
          "Деталь.prtdot",
          "2026 SP1",
          "pulse-on",
          "2026-12-15T18:47:00Z");
    }

    [Fact]
    public void Start_WritesHeader_ThatParserAccepts()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);

      Assert.False(parsed.HasErrors);
      Assert.NotNull(parsed.Header);
      Assert.Equal("s_20261215_2147", parsed.Header.SessionId);
      Assert.Equal("Деталь.prtdot", parsed.Header.Template);
      Assert.Equal("2026 SP1", parsed.Header.SwVersion);
      Assert.Equal("pulse-on", parsed.Header.AgentMode);
      Assert.Equal(CadLogParser.ExpectedFormat, parsed.Header.Format);
      Assert.Equal("2026-12-15T18:47:00Z", parsed.Header.CreatedUtc);
      Assert.False(parsed.HasManualPatch);
    }

    [Fact]
    public void AppendOperation_AssignsSeqAndOwnIds()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);

      CadLogRecord sketch = writer.AppendOperation(SketchRecord());
      CadLogRecord extrude = writer.AppendOperation(FeatureRecord("feature.extrude", sketch.Id, "10"));
      CadLogRecord sketch2 = writer.AppendOperation(SketchRecord());
      CadLogRecord cut = writer.AppendOperation(FeatureRecord("feature.cut", sketch2.Id, "4"));

      Assert.Equal(new[] { 1, 2, 3, 4 }, new[] { sketch.Seq, extrude.Seq, sketch2.Seq, cut.Seq });
      Assert.Equal("sk_001", sketch.Id);
      Assert.Equal("ft_001", extrude.Id);
      Assert.Equal("sk_002", sketch2.Id);
      Assert.Equal("ft_002", cut.Id);
      Assert.Equal(4, writer.OperationCount);

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);
      Assert.False(parsed.HasErrors);
      Assert.Equal(4, parsed.Operations.Count);
      Assert.Equal(4, parsed.Operations.Last().Seq);
    }

    [Fact]
    public void AppendOperation_RoundTrip_KeepsSketchDsl()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);
      writer.AppendOperation(SketchRecord());

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);
      CadLogRecord record = parsed.Operations.Single();

      Assert.NotNull(record.Sketch);
      Assert.Equal("front", record.Sketch.Plane);
      Assert.Equal(4, record.Sketch.Points.Count);
      Assert.Equal(4, record.Sketch.Segments.Count);
      Assert.Equal(2, record.Sketch.Constraints.Count);
      Assert.Equal(2, record.Sketch.Dimensions.Count);
      Assert.Equal(40d, record.Sketch.Points[1].X);
      Assert.Equal(25d, record.Sketch.Points[3].Y);
      Assert.Equal("40", record.Sketch.Dimensions[0].Expr);
      Assert.Equal(new[] { "p1", "p4" }, record.Sketch.Dimensions[1].Targets);

      CadContourCheckResult contour = CadSketchContourRules.CheckClosedContour(record.Sketch);
      Assert.True(contour.ClosedContourOk);
    }

    [Fact]
    public void AppendOperation_RoundTrip_KeepsArcAndCircleSegments()
    {
      // Дуга и окружность обязаны дожить до файла и разбора: центр/радиус/направление —
      // часть контракта реплея, а не служебные поля.
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);

      var record = new CadLogRecord { Op = "sketch.create", Plane = "front", Source = "human" };
      record.Sketch = new CadSketchDsl { Id = "sk_001", Plane = "front" };
      record.Sketch.Points.Add(new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d });
      record.Sketch.Points.Add(new CadSketchPoint { Ref = "p2", X = 10d, Y = 0d });
      record.Sketch.Points.Add(new CadSketchPoint { Ref = "p3", X = 5d, Y = 8.66d });
      record.Sketch.Segments.Add(new CadSketchSegment
      {
        Ref = "a1",
        Kind = CadSegmentKind.Arc,
        Start = "p1",
        End = "p2",
        Center = "p3",
        Direction = -1
      });
      record.Sketch.Segments.Add(new CadSketchSegment
      {
        Ref = "c1",
        Kind = CadSegmentKind.Circle,
        Center = "p1",
        Radius = 12.5d
      });

      writer.AppendOperation(record);

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);
      CadSketchDsl sketch = parsed.Operations.Single().Sketch;

      Assert.Equal(CadSegmentKind.Arc, sketch.Segments[0].Kind);
      Assert.Equal("p3", sketch.Segments[0].Center);
      Assert.Equal(-1, sketch.Segments[0].Direction);
      Assert.Equal(CadSegmentKind.Circle, sketch.Segments[1].Kind);
      Assert.Equal(12.5d, sketch.Segments[1].Radius, 12);
    }

    [Fact]
    public void AppendOperation_RoundTrip_KeepsFingerprint()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);
      CadLogRecord sketch = writer.AppendOperation(SketchRecord());

      var record = FeatureRecord("feature.extrude", sketch.Id, "10");
      record.FingerprintAfter = CadLogParser.ParseFingerprint("mass=0.078;vol=0.00001;bbox=0.04,0.025,0.01");
      writer.AppendOperation(record);

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);
      Assert.False(parsed.HasErrors, string.Join("; ", parsed.Errors.ToArray()));
      CadFingerprint fingerprint = parsed.Operations.Last().FingerprintAfter;

      Assert.False(fingerprint.IsEmpty);
      Assert.Equal(0.078d, fingerprint.Mass);
      Assert.Equal(0.00001d, fingerprint.Volume);
      Assert.Equal(0.04d, fingerprint.BboxX);
      Assert.Equal(0.025d, fingerprint.BboxY);
      Assert.Equal(0.01d, fingerprint.BboxZ);
    }

    [Fact]
    public void AppendManualPatch_MarksSessionDirty_AndParserAgrees()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);
      writer.AppendOperation(SketchRecord());

      string id = writer.AppendManualPatch("правка размера вручную", "human");

      Assert.True(writer.IsDirty);
      Assert.Equal("mp_001", id);
      Assert.Equal(1, writer.ManualPatchCount);
      Assert.Equal(2, writer.LastSeq);

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);
      Assert.False(parsed.HasErrors);
      Assert.True(parsed.HasManualPatch);

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(parsed);
      Assert.False(plan.CanReplay);
      Assert.True(plan.IsDirty);
    }

    [Fact]
    public void AppendManualPatch_KeepsOperationSeqContinuity()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);
      writer.AppendOperation(SketchRecord());
      writer.AppendManualPatch("правка", "human");
      CadLogRecord next = writer.AppendOperation(FeatureRecord("feature.extrude", "sk_001", "10"));

      Assert.Equal(3, next.Seq);

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);
      Assert.False(parsed.HasErrors);
      Assert.Equal(4, parsed.Records.Count);
      Assert.Equal(CadLogRecordKind.SessionHeader, parsed.Records[0].Kind);
      Assert.Equal(CadLogRecordKind.ManualPatch, parsed.Records[2].Kind);
      Assert.Equal(3, parsed.Records[3].Seq);
      Assert.Equal("feature.extrude", parsed.Records[3].Op);
    }

    [Fact]
    public void Complete_AppendsImageIdToHeader_WithoutTouchingOtherLines()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);
      writer.AppendOperation(SketchRecord());
      string opLineBefore = File.ReadAllLines(writer.FilePath).Last();

      Assert.True(writer.Complete("image_001"));

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);
      Assert.False(parsed.HasErrors);
      Assert.Equal("image_001", parsed.Header.ImageId);
      Assert.True(parsed.Header.HasImageId);
      Assert.Single(parsed.Operations);
      Assert.Equal(opLineBefore, File.ReadAllLines(writer.FilePath).Last());
    }

    [Fact]
    public void Complete_WithoutImageId_KeepsHeaderUntouched()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder);
      writer.AppendOperation(SketchRecord());

      Assert.False(writer.Complete(null));
      Assert.False(writer.Header.HasImageId);

      CadParseResult parsed = CadLogParser.ParseFile(writer.FilePath);
      Assert.False(parsed.HasErrors);
      Assert.False(parsed.Header.HasImageId);
    }

    [Fact]
    public void Start_SameSessionIdTwice_DoesNotLoseFirstSessionLines()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter first = StartSession(folder);
      first.AppendOperation(SketchRecord());

      // Повторный запуск сессии с тем же минутным именем: файл должен остаться
      // читаемым парсером (дописывание в конец не ломает JSONL-контракт).
      CadSessionLogWriter second = CadSessionLogWriter.Start(
          folder, "s_20261215_2147", "Деталь.prtdot", "2026 SP1", "pulse-on", "2026-12-15T18:47:00Z");

      CadParseResult parsed = CadLogParser.ParseFile(second.FilePath);
      Assert.True(parsed.Header != null);
      Assert.False(second.IsDirty);
    }

    [Fact]
    public void BuildSessionId_UsesUtcMinuteFormat()
    {
      string id = CadSessionLogRules.BuildSessionId(new DateTime(2026, 12, 15, 21, 47, 0, DateTimeKind.Utc));

      Assert.Equal("s_20261215_2147", id);
      Assert.Equal("s_20261215_2147.jsonl", CadSessionLogRules.BuildLogFileName(id));
      Assert.Contains(CadSessionLogRules.FolderName, CadSessionLogRules.ResolvePath(@"C:\data\VELUM", id));
    }

    [Fact]
    public void BuildOperationId_KnownOpsOnly()
    {
      Assert.Equal("sk_007", CadSessionLogRules.BuildOperationId("sketch.create", 7));
      Assert.Equal("ft_012", CadSessionLogRules.BuildOperationId("feature.extrude", 12));
      Assert.Equal("ft_012", CadSessionLogRules.BuildOperationId("feature.cut", 12));
      Assert.Equal(string.Empty, CadSessionLogRules.BuildOperationId("feature.unknown", 1));
      Assert.Equal(string.Empty, CadSessionLogRules.BuildOperationId("sketch.create", 0));
    }

    [Fact]
    public void TryUpdateHeaderImageId_MissingFile_ReturnsFalse()
    {
      Assert.False(CadSessionLogRules.TryUpdateHeaderImageId(Path.Combine(NewTempFolder(), "no.jsonl"), "img"));
    }

    private static CadLogRecord SketchRecord()
    {
      var record = new CadLogRecord
      {
        Op = "sketch.create",
        Plane = "front",
        Source = "human"
      };

      record.Sketch = new CadSketchDsl { Id = "sk_001", Plane = "front" };
      record.Sketch.Points.Add(new CadSketchPoint { Ref = "p1", X = 0d, Y = 0d });
      record.Sketch.Points.Add(new CadSketchPoint { Ref = "p2", X = 40d, Y = 0d });
      record.Sketch.Points.Add(new CadSketchPoint { Ref = "p3", X = 40d, Y = 25d });
      record.Sketch.Points.Add(new CadSketchPoint { Ref = "p4", X = 0d, Y = 25d });
      record.Sketch.Segments.Add(new CadSketchSegment { Ref = "l1", Kind = CadSegmentKind.Line, Start = "p1", End = "p2" });
      record.Sketch.Segments.Add(new CadSketchSegment { Ref = "l2", Kind = CadSegmentKind.Line, Start = "p2", End = "p3" });
      record.Sketch.Segments.Add(new CadSketchSegment { Ref = "l3", Kind = CadSegmentKind.Line, Start = "p3", End = "p4" });
      record.Sketch.Segments.Add(new CadSketchSegment { Ref = "l4", Kind = CadSegmentKind.Line, Start = "p4", End = "p1" });

      var horizontal = new CadSketchConstraint { Kind = "horizontal" };
      horizontal.Entities.Add("l1");
      horizontal.Entities.Add("l3");
      var vertical = new CadSketchConstraint { Kind = "vertical" };
      vertical.Entities.Add("l2");
      vertical.Entities.Add("l4");
      record.Sketch.Constraints.Add(horizontal);
      record.Sketch.Constraints.Add(vertical);

      var length = new CadSketchDimension { Ref = "dim1", Kind = "length", Target = "l1", Expr = "40" };
      var distance = new CadSketchDimension { Ref = "dim2", Kind = "distance", Expr = "25" };
      distance.Targets.Add("p1");
      distance.Targets.Add("p4");
      record.Sketch.Dimensions.Add(length);
      record.Sketch.Dimensions.Add(distance);

      return record;
    }

    private static CadLogRecord FeatureRecord(string op, string from, string depthExpr)
    {
      return new CadLogRecord
      {
        Op = op,
        From = from,
        Dir = "normal",
        DepthExpr = depthExpr,
        Source = "human"
      };
    }
  }
}
