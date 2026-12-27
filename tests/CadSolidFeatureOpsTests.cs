using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты операций над рёбрами готового тела — скругление (<c>feature.fillet</c>) и фаска
  /// (<c>feature.chamfer</c>), случай 153. В отличие от выдавливания/выреза эти операции не
  /// привязаны к эскизу: у них нет <c>from</c>/<c>plane</c>/<c>dir</c>/<c>depth</c>, зато есть
  /// размеры (<c>radius</c>, <c>width</c>/<c>angle</c>) и список токенов кромок <c>edges</c>.
  /// </summary>
  public class CadSolidFeatureOpsTests
  {
    private const string Header =
        "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n";

    private static CadParseResult Parse(string operations)
    {
      return CadLogParser.Parse(Header + operations);
    }

    /// <summary>
    /// Единственная запись-операция разбора — включая записи с ошибками контракта
    /// (в <see cref="CadParseResult.Operations"/> они не попадают).
    /// </summary>
    private static CadLogRecord OperationRecord(CadParseResult result)
    {
      return result.Records.Single(record => record.Kind == CadLogRecordKind.Operation);
    }

    [Fact]
    public void Parse_Fillet_ReadsRadiusAndEdgeTokens()
    {
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"ft_001\",\"op\":\"feature.fillet\",\"radius\":0.01," +
          "\"edges\":[\"edge:0,0,0;10,0,0\"],\"src\":\"human\"}\n";

      CadParseResult result = Parse(log);

      Assert.False(result.HasErrors);
      CadLogRecord record = result.Operations.Single();
      Assert.Equal("feature.fillet", record.Op);
      Assert.Equal(0.01, record.RadiusMm, 6);
      Assert.Equal(new[] { "edge:0,0,0;10,0,0" }, record.EdgeTokens.ToArray());
      Assert.True(record.IsValid);
    }

    [Fact]
    public void Parse_Chamfer_ReadsWidthAngleAndEdgeTokens()
    {
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"ft_002\",\"op\":\"feature.chamfer\",\"width\":0.01," +
          "\"angle\":0.78539816339745,\"edges\":[\"edge:0,0,0;0,10,0\",\"edge:0,0,0;10,0,0\"],\"src\":\"human\"}\n";

      CadParseResult result = Parse(log);

      Assert.False(result.HasErrors);
      CadLogRecord record = result.Operations.Single();
      Assert.Equal("feature.chamfer", record.Op);
      Assert.Equal(0.01, record.WidthMm, 6);
      Assert.Equal(0.78539816339745, record.AngleRad, 9);
      Assert.Equal(2, record.EdgeTokens.Count);
    }

    [Fact]
    public void Parse_FilletWithoutEdges_ReportsError()
    {
      // Скругление без кромок невоспроизводимо: реплею нечего выделять (случай 153).
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"ft_001\",\"op\":\"feature.fillet\",\"radius\":0.01,\"src\":\"human\"}\n";

      CadParseResult result = Parse(log);

      Assert.True(result.HasErrors);
      CadLogRecord record = OperationRecord(result);
      Assert.Contains(record.Errors, error => error.Contains("edges"));
      Assert.False(record.IsValid);
    }

    [Fact]
    public void Parse_FilletWithMalformedEdgeToken_ReportsError()
    {
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"ft_001\",\"op\":\"feature.fillet\",\"radius\":0.01," +
          "\"edges\":[\"edge:0,0,0\"],\"src\":\"human\"}\n";

      CadParseResult result = Parse(log);

      Assert.True(result.HasErrors);
      CadLogRecord record = OperationRecord(result);
      Assert.Contains(record.Errors, error => error.Contains("токен кромки"));
    }

    [Fact]
    public void Parse_FilletWithNonPositiveRadius_ReportsError()
    {
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"ft_001\",\"op\":\"feature.fillet\",\"radius\":0," +
          "\"edges\":[\"edge:0,0,0;10,0,0\"],\"src\":\"human\"}\n";

      CadParseResult result = Parse(log);

      Assert.True(result.HasErrors);
      Assert.Contains(
          OperationRecord(result).Errors,
          error => error.Contains("radius"));
    }

    [Fact]
    public void SerializeOperation_FilletAndChamfer_WriteSizesAndEdges()
    {
      var fillet = new CadLogRecord { Seq = 1, Id = "ft_001", Op = "feature.fillet", RadiusMm = 0.01, Source = "human" };
      fillet.EdgeTokens.Add("edge:0,0,0;10,0,0");

      var chamfer = new CadLogRecord
      {
        Seq = 2,
        Id = "ft_002",
        Op = "feature.chamfer",
        WidthMm = 0.01,
        AngleRad = 0.78539816339745,
        Source = "human"
      };
      chamfer.EdgeTokens.Add("edge:0,0,0;0,10,0");

      JObject filletJson = JObject.Parse(CadSessionLogRules.SerializeOperation(fillet));
      Assert.Equal(0.01, filletJson["radius"].Value<double>(), 6);
      Assert.Equal(new[] { "edge:0,0,0;10,0,0" }, filletJson["edges"].Select(token => token.ToString()).ToArray());
      Assert.Null(filletJson["width"]);

      JObject chamferJson = JObject.Parse(CadSessionLogRules.SerializeOperation(chamfer));
      Assert.Equal(0.01, chamferJson["width"].Value<double>(), 6);
      Assert.Equal(0.78539816339745, chamferJson["angle"].Value<double>(), 9);
      Assert.Null(chamferJson["radius"]);
    }

    [Fact]
    public void OperationIdPrefix_FilletAndChamfer_UseFeaturePrefix()
    {
      // Id фичи скругления/фаски — того же пространства 'ft_', что у выдавливания/выреза.
      Assert.Equal("ft_", CadSessionLogRules.OperationIdPrefix("feature.fillet"));
      Assert.Equal("ft_", CadSessionLogRules.OperationIdPrefix("feature.chamfer"));
      Assert.Equal("sk_", CadSessionLogRules.OperationIdPrefix("sketch.create"));
    }

    [Fact]
    public void BuildPlan_FilletAndChamfer_DoNotRequireSketchReference()
    {
      // Кромки фичи берутся из готового тела, поэтому 'from' у них нет и требовать его
      // планировщик не должен (случай 153).
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"ft_001\",\"op\":\"feature.fillet\",\"radius\":0.01," +
          "\"edges\":[\"edge:0,0,0;10,0,0\"],\"src\":\"human\"}\n" +
          "{\"type\":\"op\",\"seq\":2,\"id\":\"ft_002\",\"op\":\"feature.chamfer\",\"width\":0.01," +
          "\"angle\":0.78539816339745,\"edges\":[\"edge:0,0,0;0,10,0\"],\"src\":\"human\"}\n";

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(Parse(log));

      Assert.True(plan.CanReplay);
      Assert.Equal(
          new[] { CadReplayStepKind.Fillet, CadReplayStepKind.Chamfer },
          plan.Steps.Select(step => step.Kind).ToArray());
      Assert.Equal(new[] { 1, 2 }, plan.Steps.Select(step => step.Seq).ToArray());
    }

    [Fact]
    public void BuildPlan_FilletAfterExtrude_KeepsOrder()
    {
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_001\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"points\":[],\"segments\":[]},\"src\":\"human\"}\n" +
          "{\"type\":\"op\",\"seq\":2,\"id\":\"ft_001\",\"op\":\"feature.extrude\",\"from\":\"sk_001\"," +
          "\"dir\":\"normal\",\"depth\":{\"expr\":\"10\"},\"src\":\"human\"}\n" +
          "{\"type\":\"op\",\"seq\":3,\"id\":\"ft_002\",\"op\":\"feature.fillet\",\"radius\":0.01," +
          "\"edges\":[\"edge:0,0,0;10,0,0\"],\"src\":\"human\"}\n";

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(Parse(log));

      Assert.True(plan.CanReplay);
      Assert.Equal(
          new[]
          {
            CadReplayStepKind.CreateSketch,
            CadReplayStepKind.Extrude,
            CadReplayStepKind.Fillet
          },
          plan.Steps.Select(step => step.Kind).ToArray());
    }

    [Fact]
    public void Segment_WithFillet_StaysSelfContained()
    {
      // Скругление не начинает новый сегмент и не мешает самодостаточности звена:
      // эскиз + вытяжка образуют звено, скругление идёт в том же сегменте (случай 153).
      const string log =
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_001\",\"op\":\"sketch.create\",\"plane\":\"front\"," +
          "\"sketch\":{\"points\":[],\"segments\":[]},\"src\":\"human\"}\n" +
          "{\"type\":\"op\",\"seq\":2,\"id\":\"ft_001\",\"op\":\"feature.extrude\",\"from\":\"sk_001\"," +
          "\"dir\":\"normal\",\"depth\":{\"expr\":\"10\"},\"src\":\"human\"}\n" +
          "{\"type\":\"op\",\"seq\":3,\"id\":\"ft_002\",\"op\":\"feature.fillet\",\"radius\":0.01," +
          "\"edges\":[\"edge:0,0,0;10,0,0\"],\"src\":\"human\"}\n";

      CadParseResult parsed = Parse(log);
      List<CadChainSegment> segments = CadChainSegmentationRules.Split(parsed.Operations);

      Assert.Single(segments);
      Assert.Equal(3, segments[0].Records.Count);

      string reason;
      Assert.True(CadChainSegmentationRules.IsSelfContained(segments[0], out reason));
      Assert.Null(reason);
    }
  }
}