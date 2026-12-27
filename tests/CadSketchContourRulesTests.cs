using System.Collections.Generic;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты проверки замкнутости контура эскиза (§3.3 ТЗ <c>velum_tz_cadops_replay.md</c>).
  /// Контракт: граф точек/сегментов образует единственный связный цикл, степень каждой
  /// точки равна 2. Нарушение — ошибка этапа с кодом, а не «тихий» отказ решателя.
  /// </summary>
  public class CadSketchContourRulesTests
  {
    /// <summary>Прямоугольник 40×25 из статического лога (эталон замкнутого контура).</summary>
    private static CadSketchDsl Rectangle()
    {
      var sketch = new CadSketchDsl { Id = "sk_001", Plane = "front" };
      sketch.Points.Add(Point("p1", 0, 0));
      sketch.Points.Add(Point("p2", 40, 0));
      sketch.Points.Add(Point("p3", 40, 25));
      sketch.Points.Add(Point("p4", 0, 25));
      sketch.Segments.Add(Line("l1", "p1", "p2"));
      sketch.Segments.Add(Line("l2", "p2", "p3"));
      sketch.Segments.Add(Line("l3", "p3", "p4"));
      sketch.Segments.Add(Line("l4", "p4", "p1"));
      return sketch;
    }

    private static CadSketchPoint Point(string reference, double x, double y)
    {
      return new CadSketchPoint { Ref = reference, X = x, Y = y };
    }

    private static CadSketchSegment Line(string reference, string start, string end)
    {
      return new CadSketchSegment { Ref = reference, Kind = CadSegmentKind.Line, Start = start, End = end };
    }

    [Fact]
    public void CheckClosedContour_Rectangle_IsClosed()
    {
      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(Rectangle());

      Assert.True(result.ClosedContourOk);
      Assert.True(result.IsValid);
      Assert.Empty(result.Errors);
    }

    [Fact]
    public void CheckClosedContour_OpenChain_IsNotClosed()
    {
      // Прямоугольник без последнего сегмента: у p4 и p1 степень 1 — контур не замкнут.
      CadSketchDsl sketch = Rectangle();
      sketch.Segments.RemoveAt(3);

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.False(result.ClosedContourOk);
      Assert.Contains(result.Errors, error => error == CadContourErrorCodes.NotClosed);
    }

    [Fact]
    public void CheckClosedContour_TwoClosedRectangles_BothCyclesAreValid()
    {
      // Случай 155: несколько ЗАМКНУТЫХ контуров — не ошибка. По графу неотличимо,
      // «отверстие» это или две разнесённые детали; вложенность определит SolidWorks.
      CadSketchDsl sketch = Rectangle();
      sketch.Points.Add(Point("q1", 50, 0));
      sketch.Points.Add(Point("q2", 60, 0));
      sketch.Points.Add(Point("q3", 60, 10));
      sketch.Points.Add(Point("q4", 50, 10));
      sketch.Segments.Add(Line("l5", "q1", "q2"));
      sketch.Segments.Add(Line("l6", "q2", "q3"));
      sketch.Segments.Add(Line("l7", "q3", "q4"));
      sketch.Segments.Add(Line("l8", "q4", "q1"));

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.True(result.ClosedContourOk);
      Assert.True(result.IsValid);
    }

    [Fact]
    public void CheckClosedContour_SecondOpenRectangle_ReportsNotClosed()
    {
      // Случай 155: второй линейный контур разомкнут — это именно разрыв геометрии,
      // а не «несколько контуров».
      CadSketchDsl sketch = Rectangle();
      sketch.Points.Add(Point("q1", 50, 0));
      sketch.Points.Add(Point("q2", 60, 0));
      sketch.Points.Add(Point("q3", 60, 10));
      sketch.Segments.Add(Line("l5", "q1", "q2"));
      sketch.Segments.Add(Line("l6", "q2", "q3"));

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.False(result.ClosedContourOk);
      Assert.Contains(result.Errors, error => error == CadContourErrorCodes.NotClosed);
    }

    [Fact]
    public void CheckClosedContour_BranchingPoint_IsNotClosed()
    {
      // Т-образная развилка: у общей точки степень 3 — выдавливание невозможно.
      CadSketchDsl sketch = Rectangle();
      sketch.Points.Add(Point("p5", 20, -10));
      sketch.Segments.Add(Line("l5", "p1", "p5"));

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.False(result.ClosedContourOk);
      Assert.Contains(result.Errors, error => error == CadContourErrorCodes.NotClosed);
    }

    [Fact]
    public void CheckClosedContour_SegmentToMissingPoint_ReportsMissingPoint()
    {
      CadSketchDsl sketch = Rectangle();
      sketch.Segments[3] = Line("l4", "p4", "p_ghost");

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.False(result.ClosedContourOk);
      Assert.Contains(result.Errors, error => error == CadContourErrorCodes.MissingPoint);
    }

    [Fact]
    public void CheckClosedContour_NonLinePrimitive_ReportsUnsupportedPrimitive()
    {
      CadSketchDsl sketch = Rectangle();
      sketch.Segments[0].Kind = CadSegmentKind.Unknown;

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.False(result.ClosedContourOk);
      Assert.Contains(result.Errors, error => error == CadContourErrorCodes.UnsupportedPrimitive);
    }

    [Fact]
    public void CheckClosedContour_DegenerateSegment_ReportsDegenerate()
    {
      CadSketchDsl sketch = Rectangle();
      sketch.Segments[0] = Line("l1", "p1", "p1");

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.False(result.ClosedContourOk);
      Assert.Contains(result.Errors, error => error == CadContourErrorCodes.DegenerateSegment);
    }

    [Fact]
    public void CheckClosedContour_EmptySketch_IsNotClosed()
    {
      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(new CadSketchDsl());

      Assert.False(result.ClosedContourOk);
      Assert.Contains(result.Errors, error => error == CadContourErrorCodes.NotClosed);
    }

    [Fact]
    public void CheckClosedContour_NullSketch_ReportsError()
    {
      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(null);

      Assert.False(result.ClosedContourOk);
      Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void CheckClosedContour_ArcInContour_IsClosed()
    {
      // Дуга — тоже ребро контура: её концы участвуют в степенном анализе, а центр
      // (служебная точка) — нет.
      CadSketchDsl sketch = Rectangle();
      sketch.Points.Add(Point("c1", 40, 12.5));
      sketch.Segments[1] = new CadSketchSegment
      {
        Ref = "l2",
        Kind = CadSegmentKind.Arc,
        Start = "p2",
        End = "p3",
        Center = "c1",
        Direction = 1
      };

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.True(result.ClosedContourOk);
      Assert.True(result.IsValid);
    }

    [Fact]
    public void CheckClosedContour_CircleOnly_IsClosed()
    {
      // Окружность замкнута сама по себе: рёбер в графе нет, контур валиден.
      CadSketchDsl sketch = new CadSketchDsl { Id = "sk_001", Plane = "front" };
      sketch.Points.Add(Point("c1", 20, 12.5));
      sketch.Segments.Add(new CadSketchSegment
      {
        Ref = "c1",
        Kind = CadSegmentKind.Circle,
        Center = "c1",
        Radius = 10d
      });

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.True(result.ClosedContourOk);
      Assert.True(result.IsValid);
    }

    [Fact]
    public void CheckClosedContour_CircleWithLines_IsClosed()
    {
      // Случай 155 (регресс): пластина с круглым отверстием — эскиз выреза
      // «внешний контур + окружность». Раньше гейт выдавал contour_multiple_cycles
      // и реплей обрывался с invalid_contour, не построив ни отверстия.
      CadSketchDsl sketch = Rectangle();
      sketch.Points.Add(Point("c1", 20, 12.5));
      sketch.Segments.Add(new CadSketchSegment
      {
        Ref = "c1",
        Kind = CadSegmentKind.Circle,
        Center = "c1",
        Radius = 5d
      });

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.True(result.ClosedContourOk);
      Assert.True(result.IsValid);
    }

    [Fact]
    public void CheckClosedContour_CircleAndSquare_IsClosed()
    {
      // Случай 155: два отверстия разной формы (окружность + квадрат) в пластине.
      CadSketchDsl sketch = Rectangle();
      sketch.Points.Add(Point("c1", 20, 12.5));
      sketch.Segments.Add(new CadSketchSegment
      {
        Ref = "c1",
        Kind = CadSegmentKind.Circle,
        Center = "c1",
        Radius = 5d
      });
      sketch.Points.Add(Point("q1", 60, 0));
      sketch.Points.Add(Point("q2", 70, 0));
      sketch.Points.Add(Point("q3", 70, 10));
      sketch.Points.Add(Point("q4", 60, 10));
      sketch.Segments.Add(Line("l5", "q1", "q2"));
      sketch.Segments.Add(Line("l6", "q2", "q3"));
      sketch.Segments.Add(Line("l7", "q3", "q4"));
      sketch.Segments.Add(Line("l8", "q4", "q1"));

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.True(result.ClosedContourOk);
      Assert.True(result.IsValid);
    }

    [Fact]
    public void CheckClosedContour_RealSessionHoleSketch_IsClosed()
    {
      // Случай 155: точная копия sk_002 из живого лога s_20261227_0602 —
      // окружность Ø25 + квадрат 22×24 на грани пластины.
      CadSketchDsl sketch = new CadSketchDsl { Id = "sk_002", Plane = "face:0,0,-1,0,0,5" };
      sketch.Points.Add(Point("p1", 30.0, 25.0));
      sketch.Points.Add(Point("p2", 60.5, 35.75));
      sketch.Points.Add(Point("p3", 82.5, 35.75));
      sketch.Points.Add(Point("p4", 60.5, 11.75));
      sketch.Points.Add(Point("p5", 82.5, 11.75));
      sketch.Segments.Add(new CadSketchSegment
      {
        Ref = "c1",
        Kind = CadSegmentKind.Circle,
        Center = "p1",
        Radius = 12.5
      });
      sketch.Segments.Add(Line("l1", "p2", "p3"));
      sketch.Segments.Add(Line("l2", "p2", "p4"));
      sketch.Segments.Add(Line("l3", "p4", "p5"));
      sketch.Segments.Add(Line("l4", "p3", "p5"));

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.True(result.ClosedContourOk);
      Assert.True(result.IsValid);
    }

    [Fact]
    public void CheckClosedContour_CircleWithoutCenter_ReportsUnsupportedPrimitive()
    {
      CadSketchDsl sketch = new CadSketchDsl { Id = "sk_001", Plane = "front" };
      sketch.Segments.Add(new CadSketchSegment { Ref = "c1", Kind = CadSegmentKind.Circle, Radius = 10d });

      CadContourCheckResult result = CadSketchContourRules.CheckClosedContour(sketch);

      Assert.False(result.ClosedContourOk);
      Assert.Contains(result.Errors, error => error == CadContourErrorCodes.UnsupportedPrimitive);
    }

    [Fact]
    public void CheckClosedContour_StaticFixtureSketches_AreClosed()
    {
      // Критерий приёмки §7.5: оба эскиза статического лога (прямоугольник 40×25 и
      // вырез 20×10) обязаны проходить проверку замкнутости до выдавливания/выреза.
      CadParseResult parsed = CadLogParser.ParseFile(
          System.IO.Path.Combine(System.AppContext.BaseDirectory, "CadFixtures", "cad_session_static.jsonl"));

      Assert.False(parsed.HasErrors);

      List<CadContourCheckResult> checks = new List<CadContourCheckResult>();
      foreach (CadLogRecord record in parsed.Operations)
      {
        if (record.Sketch != null)
          checks.Add(CadSketchContourRules.CheckClosedContour(record.Sketch));
      }

      Assert.Equal(2, checks.Count);
      Assert.All(checks, check => Assert.True(check.ClosedContourOk));
    }
  }
}