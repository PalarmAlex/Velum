using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты сегментации учебной CAD-сессии на звенья цепочки (ТЗ CadOps D12/R9): граница
  /// сегмента — создание эскиза либо фича, ссылающаяся на эскиз вне сегмента; самодостаточный
  /// сегмент содержит эскиз и хотя бы одну фичу на этом эскизе.
  /// </summary>
  public class CadChainSegmentationRulesTests : IDisposable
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
        }
        catch (UnauthorizedAccessException)
        {
        }
      }

      _tempFolders.Clear();
    }

    private static CadParseResult ParseFixture()
    {
      return CadLogParser.ParseFile(Path.Combine(AppContext.BaseDirectory, "CadFixtures", "cad_session_static.jsonl"));
    }

    [Fact]
    public void Split_StaticFixture_TwoSelfContainedSegments()
    {
      List<CadChainSegment> segments = CadChainSegmentationRules.Split(ParseFixture().Operations);

      Assert.Equal(2, segments.Count);
      Assert.Equal(new[] { 1, 2 }, new[] { segments[0].SeqFrom, segments[0].SeqTo });
      Assert.Equal(new[] { 3, 4 }, new[] { segments[1].SeqFrom, segments[1].SeqTo });
      Assert.Equal("sk_001", segments[0].SketchId);
      Assert.Equal("sk_002", segments[1].SketchId);

      string reason;
      Assert.True(CadChainSegmentationRules.IsSelfContained(segments[0], out reason));
      Assert.True(CadChainSegmentationRules.IsSelfContained(segments[1], out reason));
    }

    [Fact]
    public void Split_FeatureWithoutSketch_IsRejected()
    {
      // Хвост, продолжающий эскиз без результата (нет фичи), автономно не исполняется (D12).
      var records = new List<CadLogRecord>
      {
        new CadLogRecord
        {
          Seq = 1,
          Id = "sk_009",
          Op = "sketch.create",
          Kind = CadLogRecordKind.Operation,
          Sketch = new CadSketchDsl { Id = "sk_009" }
        }
      };

      List<CadChainSegment> segments = CadChainSegmentationRules.Split(records);
      string reason;

      Assert.Single(segments);
      Assert.False(CadChainSegmentationRules.IsSelfContained(segments[0], out reason));
      Assert.Contains("не содержит фичи", reason);
    }

    [Fact]
    public void Split_FeatureOnForeignSketch_StartsNewSegment()
    {
      // Фича, ссылающаяся на чужой эскиз, — граница нового сегмента; в сегменте нет
      // своего эскиза, поэтому звеном оно не станет.
      var records = new List<CadLogRecord>
      {
        new CadLogRecord
        {
          Seq = 1, Id = "sk_001", Op = "sketch.create", Kind = CadLogRecordKind.Operation,
          Sketch = new CadSketchDsl { Id = "sk_001" }
        },
        new CadLogRecord
        {
          Seq = 2, Id = "ft_001", Op = "feature.extrude", Kind = CadLogRecordKind.Operation,
          From = "sk_001"
        },
        new CadLogRecord
        {
          Seq = 3, Id = "ft_002", Op = "feature.cut", Kind = CadLogRecordKind.Operation,
          From = "sk_404"
        }
      };

      List<CadChainSegment> segments = CadChainSegmentationRules.Split(records);

      Assert.Equal(2, segments.Count);
      Assert.Equal(2, segments[0].Records.Count);
      Assert.Single(segments[1].Records);
      Assert.Equal(3, segments[1].SeqFrom);
    }

    [Fact]
    public void Slice_ProducesReplayablePlanForFirstSegment()
    {
      // R10: звено = валидированный план реплея слайса; слайс сегмента должен строиться.
      CadParseResult parsed = ParseFixture();
      CadChainSegment segment = CadChainSegmentationRules.Split(parsed.Operations).First();

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(CadChainSegmentationRules.Slice(parsed, segment));

      Assert.True(plan.CanReplay);
      Assert.Equal(new[] { 1, 2 }, plan.Steps.Select(step => step.Seq));
      Assert.Equal("s_static_stage0", plan.SessionId);
    }

    [Fact]
    public void Slice_EmptySegment_ReturnsNull()
    {
      CadParseResult parsed = ParseFixture();

      Assert.Null(CadChainSegmentationRules.Slice(parsed, new CadChainSegment()));
      Assert.Null(CadChainSegmentationRules.Slice(null, CadChainSegmentationRules.Split(parsed.Operations).First()));
    }

    [Fact]
    public void Split_NoOperations_ReturnsEmpty()
    {
      Assert.Empty(CadChainSegmentationRules.Split(null));
      Assert.Empty(CadChainSegmentationRules.Split(new List<CadLogRecord>()));
    }

    /// <summary>
    /// R10: слайс-звено по диапазону <c>seq_from</c>/<c>seq_to</c> вырезает только записи
    /// диапазона, сохраняет заголовок (планировщик требует <c>session_id</c>) и строит план.
    /// </summary>
    [Fact]
    public void SliceByRange_KeepsHeaderAndRangeRecords()
    {
      CadParseResult parsed = ParseFixture();

      CadParseResult slice = CadChainSegmentationRules.SliceByRange(parsed, 2, 3);

      Assert.NotNull(slice);
      Assert.Same(parsed.Header, slice.Header);
      Assert.Equal(new[] { 2, 3 }, slice.Records.Select(record => record.Seq));

      // Слайс [2..3] рвёт самодостаточный сегмент (эскиз 1 вне диапазона), поэтому
      // планировщик обязан отказать, а не строить «реплей» без исходного эскиза.
      CadReplayPlan brokenPlan = CadReplayPlanner.BuildPlan(slice);
      Assert.False(brokenPlan.CanReplay);

      // Целый сегмент по диапазону — реплейный план.
      CadReplayPlan plan = CadReplayPlanner.BuildPlan(
          CadChainSegmentationRules.SliceByRange(parsed, 1, 2));
      Assert.True(plan.CanReplay);
      Assert.Equal(new[] { 1, 2 }, plan.Steps.Select(step => step.Seq));
      Assert.Equal("s_static_stage0", plan.SessionId);
    }

    /// <summary>
    /// R10: некорректные границы и пустой диапазон дают <c>null</c> — звено не должно
    /// реплеить «пустой» слайс с вердиктом ok.
    /// </summary>
    [Fact]
    public void SliceByRange_InvalidRange_ReturnsNull()
    {
      CadParseResult parsed = ParseFixture();

      Assert.Null(CadChainSegmentationRules.SliceByRange(null, 1, 2));
      Assert.Null(CadChainSegmentationRules.SliceByRange(parsed, 0, 2));
      Assert.Null(CadChainSegmentationRules.SliceByRange(parsed, 3, 2));
      Assert.Null(CadChainSegmentationRules.SliceByRange(parsed, 99, 100));
    }

    /// <summary>
    /// Случай 147: рецепт живого шага (стадия 2, эхо-автоматизм) описывает снимок сессии целиком —
    /// от первой операции до последнего самодостаточного сегмента. Слайс снимка обязан строить
    /// реплейный план: обе фичи (вытягивание пластины и вырез) в одном плане.
    /// </summary>
    [Fact]
    public void TryResolveSnapshot_StaticFixture_CoversWholeSession()
    {
      CadParseResult parsed = ParseFixture();
      List<CadChainSegment> segments = CadChainSegmentationRules.Split(parsed.Operations);

      CadChainSnapshot snapshot;
      string reason;
      Assert.True(CadChainSegmentationRules.TryResolveSnapshot(segments, out snapshot, out reason));
      Assert.Null(reason);

      Assert.Equal(1, snapshot.SeqFrom);
      Assert.Equal(4, snapshot.SeqTo);
      Assert.NotNull(snapshot.LastSegment);
      Assert.Equal(3, snapshot.LastSegment.SeqFrom);
      Assert.Equal(4, snapshot.LastSegment.SeqTo);

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(
          CadChainSegmentationRules.SliceByRange(parsed, snapshot.SeqFrom, snapshot.SeqTo));
      Assert.True(plan.CanReplay);
      Assert.Equal(new[] { 1, 2, 3, 4 }, plan.Steps.Select(step => step.Seq));
      Assert.Equal(
          new[] { CadReplayStepKind.CreateSketch, CadReplayStepKind.Extrude, CadReplayStepKind.CreateSketch, CadReplayStepKind.Cut },
          plan.Steps.Select(step => step.Kind));
    }

    /// <summary>
    /// Хвост «голого» эскиза (без фичи) в снимок не входит: воспроизводить его нечего, а в дерево
    /// построения он добавил бы осиротевший эскиз (D12/R9).
    /// </summary>
    [Fact]
    public void TryResolveSnapshot_TrailingSketchWithoutFeature_IsDropped()
    {
      var records = new List<CadLogRecord>
      {
        new CadLogRecord
        {
          Seq = 1, Id = "sk_001", Op = "sketch.create", Kind = CadLogRecordKind.Operation,
          Sketch = new CadSketchDsl { Id = "sk_001" }
        },
        new CadLogRecord
        {
          Seq = 2, Id = "ft_001", Op = "feature.extrude", Kind = CadLogRecordKind.Operation,
          From = "sk_001"
        },
        new CadLogRecord
        {
          Seq = 3, Id = "sk_002", Op = "sketch.create", Kind = CadLogRecordKind.Operation,
          Sketch = new CadSketchDsl { Id = "sk_002" }
        }
      };

      List<CadChainSegment> segments = CadChainSegmentationRules.Split(records);
      Assert.Equal(2, segments.Count);

      CadChainSnapshot snapshot;
      string reason;
      Assert.True(CadChainSegmentationRules.TryResolveSnapshot(segments, out snapshot, out reason));
      Assert.Equal(1, snapshot.SeqFrom);
      Assert.Equal(2, snapshot.SeqTo);
      Assert.Equal(1, snapshot.LastSegment.SeqFrom);
      Assert.Equal(2, snapshot.LastSegment.SeqTo);
    }

    /// <summary>
    /// Снимок без самодостаточного сегмента не строится: рецепт-эхо не на что создавать.
    /// </summary>
    [Fact]
    public void TryResolveSnapshot_NoSelfContainedSegment_Fails()
    {
      var records = new List<CadLogRecord>
      {
        new CadLogRecord
        {
          Seq = 1, Id = "sk_001", Op = "sketch.create", Kind = CadLogRecordKind.Operation,
          Sketch = new CadSketchDsl { Id = "sk_001" }
        }
      };

      List<CadChainSegment> segments = CadChainSegmentationRules.Split(records);

      CadChainSnapshot snapshot;
      string reason;
      Assert.False(CadChainSegmentationRules.TryResolveSnapshot(segments, out snapshot, out reason));
      Assert.Null(snapshot);
      Assert.Contains("самодостаточного сегмента", reason);

      Assert.False(CadChainSegmentationRules.TryResolveSnapshot(null, out snapshot, out reason));
      Assert.Contains("сегментов нет", reason);
    }
  }
}