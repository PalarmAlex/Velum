using System;
using System.Collections.Generic;
using System.IO;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты этапа «Образ сессии» (§3.7 ТЗ <c>velum_tz_cadops_replay.md</c>):
  /// якорные <c>Params</c> образа рецепта (без <c>;</c>), дедупликация по
  /// <c>imageId</c> в заголовке лога (в том числе после «рестарта» — новым экземпляром
  /// реестра), fallback <c>episode_skipped: "no_trigger"</c>, стадия эволюции &lt; 4
  /// и ре-индексация provenance по логу.
  /// </summary>
  public class CadSessionImageRulesTests : IDisposable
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

    private string NewTempFolder()
    {
      string folder = Path.Combine(Path.GetTempPath(), "velum_cadimage_" + Guid.NewGuid().ToString("N"));
      _tempFolders.Add(folder);
      return folder;
    }

    private static CadSessionLogWriter StartSession(string folder, string sessionId)
    {
      return CadSessionLogWriter.Start(
          folder,
          sessionId,
          "Деталь.prtdot",
          "2026 SP1",
          "pulse-on",
          "2026-12-16T10:00:00Z");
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

    #region Params образа рецепта

    [Fact]
    public void SanitizeParamValue_ReplacesSemicolon_KeepsEquals()
    {
      Assert.Equal("mass=1,vol=2,bbox=3,4,5", CadSessionImageRules.SanitizeParamValue("mass=1;vol=2;bbox=3,4,5"));
      Assert.Equal("a=b", CadSessionImageRules.SanitizeParamValue("a=b"));
      Assert.Equal(string.Empty, CadSessionImageRules.SanitizeParamValue(null));
    }

    [Fact]
    public void BuildRecipeParams_ContainsOnlyAnchorKeys()
    {
      Dictionary<string, string> parameters = CadSessionImageRules.BuildRecipeParams(
          "s_20261216_1000",
          "cad.sketch.create cad.feature.extrude",
          "mass=1;vol=2;bbox=3,4,5");

      Assert.Equal(3, parameters.Count);
      Assert.Equal("s_20261216_1000", parameters["sessionId"]);
      Assert.Equal("cad.sketch.create cad.feature.extrude", parameters["token_sequence"]);
      // ';' в fingerprint заменён: значение не может содержать разделитель Params.
      Assert.Equal("mass=1,vol=2,bbox=3,4,5", parameters["fingerprint"]);
      foreach (var kvp in parameters)
        Assert.DoesNotContain(";", kvp.Value);
    }

    [Fact]
    public void BuildRecipeParams_EmptyOptionalValues_AreOmitted()
    {
      Dictionary<string, string> parameters = CadSessionImageRules.BuildRecipeParams("s_1", null, string.Empty);

      Assert.Single(parameters);
      Assert.Equal("s_1", parameters["sessionId"]);
    }

    #endregion

    #region Дедупликация по заголовку лога

    [Fact]
    public void ResolveHeaderImageId_NoImageId_ReturnsZero()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder, "s_20261216_1001");
      writer.AppendOperation(SketchRecord());

      Assert.Equal(0, CadSessionImageRules.ResolveHeaderImageId(writer.FilePath));
      Assert.True(CadSessionImageRules.ShouldCreateImage(0, writer.OperationCount));
    }

    [Fact]
    public void ResolveHeaderImageId_AfterComplete_ReturnsWrittenId()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder, "s_20261216_1002");
      writer.AppendOperation(SketchRecord());
      Assert.True(writer.Complete("42"));

      Assert.Equal(42, CadSessionImageRules.ResolveHeaderImageId(writer.FilePath));
      Assert.False(CadSessionImageRules.ShouldCreateImage(42, writer.OperationCount));
    }

    [Fact]
    public void ShouldCreateImage_UnfinishedSession_IsFalse()
    {
      Assert.False(CadSessionImageRules.ShouldCreateImage(0, 0));
    }

    [Fact]
    public void DuplicateSession_AfterRestart_SeesImageIdInHeader()
    {
      string folder = NewTempFolder();
      string sessionId = "s_20261216_1003";
      CadSessionLogWriter writer = StartSession(folder, sessionId);
      writer.AppendOperation(SketchRecord());
      Assert.True(writer.Complete("77"));

      // «Рестарт»: новый экземпляр реестра читает тот же каталог, а решение о создании
      // образа принимается по imageId в заголовке лога (persist-ключ sessionId → imageId).
      var registry = new CadProvenanceRegistry(folder);
      int headerImageId = CadSessionImageRules.ResolveHeaderImageId(writer.FilePath);

      Assert.Equal(77, headerImageId);
      Assert.False(CadSessionImageRules.ShouldCreateImage(headerImageId, writer.OperationCount));
      Assert.Null(registry.FindBySessionId(sessionId));
    }

    #endregion

    #region episode_skipped и стадия эволюции

    [Fact]
    public void ResolveEpisodeSkipReason_NoTrigger_IsNoTrigger()
    {
      Assert.Equal(
          CadSessionImageRules.SkipNoTrigger,
          CadSessionImageRules.ResolveEpisodeSkipReason(0, 10, 4));
    }

    [Fact]
    public void ResolveEpisodeSkipReason_NoAction_IsNoAction()
    {
      Assert.Equal(
          CadSessionImageRules.SkipNoAction,
          CadSessionImageRules.ResolveEpisodeSkipReason(5, 0, 4));
    }

    [Fact]
    public void ResolveEpisodeSkipReason_StageBelow4_IsStageBelow4()
    {
      Assert.Equal(
          CadSessionImageRules.SkipStageBelow4,
          CadSessionImageRules.ResolveEpisodeSkipReason(5, 10, 3));
      Assert.Equal(
          CadSessionImageRules.SkipStageBelow4,
          CadSessionImageRules.ResolveEpisodeSkipReason(5, 10, 0));
    }

    [Fact]
    public void ResolveEpisodeSkipReason_Stage4WithTrigger_IsNull()
    {
      Assert.Null(CadSessionImageRules.ResolveEpisodeSkipReason(5, 10, 4));
    }

    [Fact]
    public void ResolveEpisodeEffect_MapsVerdict()
    {
      Assert.Equal(1, CadSessionImageRules.ResolveEpisodeEffect(true));
      Assert.Equal(-1, CadSessionImageRules.ResolveEpisodeEffect(false));
      Assert.Equal(0, CadSessionImageRules.ResolveEpisodeEffect(null));
    }

    #endregion

    #region Вердикт реплея

    [Fact]
    public void ResolveReplayVerdict_TakesLastVerdictOfSession()
    {
      var lines = new List<string>
      {
        "{\"type\":\"replay_result\",\"session\":\"s_a\",\"verdict\":\"ok\"}",
        "{\"type\":\"replay_result\",\"session\":\"s_b\",\"verdict\":\"ok\"}",
        "{\"type\":\"replay_result\",\"session\":\"s_a\",\"verdict\":\"fingerprint_mismatch\"}"
      };

      Assert.False(CadSessionImageRules.ResolveReplayVerdict(lines, "s_a"));
      Assert.True(CadSessionImageRules.ResolveReplayVerdict(lines, "s_b"));
      Assert.Null(CadSessionImageRules.ResolveReplayVerdict(lines, "s_c"));
      Assert.Null(CadSessionImageRules.ResolveReplayVerdict(null, "s_a"));
    }

    #endregion

    #region Provenance-реестр

    [Fact]
    public void Provenance_UpsertWithEpisodeSkipped_IsPersistedAndReloaded()
    {
      string folder = NewTempFolder();
      var parameters = CadSessionImageRules.BuildRecipeParams("s_p1", "cad.sketch.create", "mass=1;vol=2");

      var registry = new CadProvenanceRegistry(folder);
      registry.Upsert("s_p1", "cad.sketch.create", 1, 1, "mass=1;vol=2", parameters, CadSessionImageRules.SkipNoTrigger);

      // «Рестарт»: новый экземпляр читает файл реестра.
      var reloaded = new CadProvenanceRegistry(folder);
      CadProvenanceEntry entry = reloaded.FindBySessionId("s_p1");

      Assert.NotNull(entry);
      Assert.Equal("cad.sketch.create", entry.TokenSequence);
      Assert.Equal(1, entry.SeqMin);
      Assert.Equal(1, entry.SeqMax);
      Assert.Equal(CadSessionImageRules.SkipNoTrigger, entry.EpisodeSkipped);
      Assert.Equal("s_p1", entry.Parameters["sessionId"]);
    }

    [Fact]
    public void Provenance_UpsertTwice_KeepsSingleEntry()
    {
      string folder = NewTempFolder();
      var registry = new CadProvenanceRegistry(folder);

      registry.Upsert("s_p2", "cad.sketch.create", 1, 1, "f1", null, null);
      registry.Upsert("s_p2", "cad.sketch.create", 1, 2, "f2", null, CadSessionImageRules.SkipStageBelow4);

      string file = Path.Combine(folder, CadReplayResultsLog.FolderName, "cad_provenance.jsonl");
      string[] lines = File.ReadAllLines(file);

      Assert.Single(lines);
      CadProvenanceEntry entry = registry.FindByTokenSequence("cad.sketch.create");
      Assert.NotNull(entry);
      Assert.Equal(2, entry.SeqMax);
      Assert.Equal("f2", entry.Fingerprint);
      Assert.Equal(CadSessionImageRules.SkipStageBelow4, entry.EpisodeSkipped);
    }

    [Fact]
    public void Provenance_ReindexFromFile_RestoresEntryByLog()
    {
      string folder = NewTempFolder();
      CadSessionLogWriter writer = StartSession(folder, "s_reindex_1");
      writer.AppendOperation(SketchRecord());

      var registry = new CadProvenanceRegistry(folder);
      CadProvenanceEntry entry = registry.ReindexFromFile(writer.FilePath);

      Assert.NotNull(entry);
      Assert.Equal("s_reindex_1", entry.SessionId);
      Assert.False(string.IsNullOrEmpty(entry.TokenSequence));
      Assert.Equal(1, entry.SeqMin);
      Assert.Equal(1, entry.SeqMax);
    }

    #endregion
  }
}
