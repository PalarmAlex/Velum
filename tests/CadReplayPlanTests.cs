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
  /// Тесты планировщика реплея (§4) и append-only лога исходов (§5.1) ТЗ
  /// <c>velum_tz_cadops_replay.md</c>. Планировщик отвечает за порядок шагов и за то,
  /// что сессия с ручными правками (<c>manual_patch</c>) не воспроизводится автоматически.
  /// </summary>
  public class CadReplayPlanTests : IDisposable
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
      string folder = Path.Combine(Path.GetTempPath(), "velum_cad_" + Guid.NewGuid().ToString("N"));
      _tempFolders.Add(folder);
      return folder;
    }

    private static CadParseResult ParseFixture()
    {
      return CadLogParser.ParseFile(Path.Combine(AppContext.BaseDirectory, "CadFixtures", "cad_session_static.jsonl"));
    }

    [Fact]
    public void BuildPlan_StaticFixture_FourStepsInSeqOrder()
    {
      CadReplayPlan plan = CadReplayPlanner.BuildPlan(ParseFixture());

      Assert.True(plan.CanReplay);
      Assert.Equal("s_static_stage0", plan.SessionId);
      Assert.False(plan.IsDirty);
      Assert.Equal(new[] { 1, 2, 3, 4 }, plan.Steps.Select(step => step.Seq));
      Assert.Equal(
          new[] { CadReplayStepKind.CreateSketch, CadReplayStepKind.Extrude, CadReplayStepKind.CreateSketch, CadReplayStepKind.Cut },
          plan.Steps.Select(step => step.Kind));
    }

    [Fact]
    public void BuildPlan_StaticFixture_PatternIsTokenSequence()
    {
      CadReplayPlan plan = CadReplayPlanner.BuildPlan(ParseFixture());

      Assert.Equal(
          "cad.sketch.create cad.plane.front cad.feature.extrude cad.dir.normal " +
          "cad.sketch.create cad.plane.front cad.feature.cut cad.dir.normal",
          plan.Pattern);
    }

    [Fact]
    public void BuildPlan_ManualPatch_MarksSessionDirtyAndBlocksReplay()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"}\n" +
          "{\"type\":\"manual_patch\",\"seq\":2,\"id\":\"mp_1\",\"src\":\"human\",\"desc\":\"фаска\"}\n";

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(CadLogParser.Parse(log));

      Assert.True(plan.IsDirty);
      Assert.False(plan.CanReplay);
      Assert.Contains(plan.Errors, error => error.Contains("manual_patch"));
    }

    [Fact]
    public void BuildPlan_FeatureWithUnknownSketch_BlocksReplay()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"ft_1\",\"op\":\"feature.extrude\",\"from\":\"sk_missing\",\"dir\":\"normal\"}\n";

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(CadLogParser.Parse(log));

      // Ссылка на несуществующий эскиз ловится уже парсером (ошибка контракта),
      // поэтому до шагов план не доходит — реплей заблокирован.
      Assert.False(plan.CanReplay);
      Assert.NotEmpty(plan.Errors);
    }

    [Fact]
    public void BuildPlan_SketchWithoutDsl_Fails()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"front\"}\n";

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(CadLogParser.Parse(log));

      Assert.False(plan.CanReplay);
      Assert.Contains(plan.Errors, error => error.Contains("sketch"));
    }

    [Fact]
    public void BuildPlan_LogWithContractErrors_BlocksReplay()
    {
      const string log =
          "{\"type\":\"session_header\",\"format\":\"velum.cadlog/1.0\",\"session\":{\"id\":\"s_1\"}}\n" +
          "{\"type\":\"op\",\"seq\":1,\"id\":\"sk_1\",\"op\":\"sketch.create\",\"plane\":\"back\"}\n";

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(CadLogParser.Parse(log));

      Assert.False(plan.CanReplay);
      Assert.Contains(plan.Errors, error => error.Contains("ошибк"));
    }

    [Fact]
    public void BuildPlan_EmptyLog_Fails()
    {
      CadReplayPlan plan = CadReplayPlanner.BuildPlan(null);

      Assert.False(plan.CanReplay);
      Assert.NotEmpty(plan.Errors);
    }

    [Fact]
    public void ResultsLog_Append_WritesOneJsonLinePerReplay()
    {
      string path = Path.Combine(NewTempFolder(), CadReplayResultsLog.FolderName, CadReplayResultsLog.FileName);

      Assert.True(CadReplayResultsLog.Append(path, Outcome("s_1", "cad.sketch.create", CadReplayVerdict.Ok)));
      Assert.True(CadReplayResultsLog.Append(path, Outcome("s_2", "cad.feature.cut", CadReplayVerdict.InvalidContour)));

      List<string> lines = CadReplayResultsLog.ReadLines(path);
      Assert.Equal(2, lines.Count);

      JObject first = JObject.Parse(lines[0]);
      Assert.Equal("replay_result", (string)first["type"]);
      Assert.Equal("s_1", (string)first["session"]);
      Assert.Equal("ok", (string)first["verdict"]);

      JObject second = JObject.Parse(lines[1]);
      Assert.Equal("s_2", (string)second["session"]);
      Assert.Equal("invalid_contour", (string)second["verdict"]);
    }

    [Fact]
    public void ResultsLog_Append_IsAppendOnly()
    {
      string path = Path.Combine(NewTempFolder(), CadReplayResultsLog.FileName);

      CadReplayResultsLog.Append(path, Outcome("s_1", "p1", CadReplayVerdict.Ok));
      CadReplayResultsLog.Append(path, Outcome("s_2", "p2", CadReplayVerdict.FingerprintMismatch));

      List<string> lines = CadReplayResultsLog.ReadLines(path);

      // Первая запись обязана остаться нетронутой: лог исходов — источник эффекта,
      // перезапись истории лишает будущие правила данных.
      Assert.Equal("s_1", (string)JObject.Parse(lines[0])["session"]);
      Assert.Equal("s_2", (string)JObject.Parse(lines[1])["session"]);
    }

    [Fact]
    public void ResultsLog_MissingFile_ReturnsEmptyList()
    {
      string path = Path.Combine(NewTempFolder(), "no_such", CadReplayResultsLog.FileName);

      Assert.Empty(CadReplayResultsLog.ReadLines(path));
    }

    [Fact]
    public void ResultsLog_ResolvePath_UsesCadSessionsFolder()
    {
      string path = CadReplayResultsLog.ResolvePath(@"C:\data\VELUM");

      Assert.Contains(CadReplayResultsLog.FolderName, path);
      Assert.EndsWith(CadReplayResultsLog.FileName, path);
    }

    [Fact]
    public void CurrentTimestampUtc_IsIso8601()
    {
      string ts = CadReplayResultsLog.CurrentTimestampUtc();

      Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", ts);
    }

    /// <summary>
    /// Случай 147: живой сдвиг стадии 3 исполняет только последний сегмент снимка — все шаги
    /// до последнего создания эскиза включительно пропускаются, иначе вторая фича снимка
    /// достанется эскизу, уже поглощённому первой фичей.
    /// </summary>
    [Fact]
    public void ResolveSketchSkipStartIndex_KeepsLastSegmentOnly()
    {
      CadReplayPlan plan = CadReplayPlanner.BuildPlan(ParseFixture());
      Assert.True(plan.CanReplay);
      Assert.Equal(4, plan.Steps.Count);

      Assert.Equal(3, CadReplayPlanner.ResolveSketchSkipStartIndex(plan));
    }

    /// <summary>
    /// План без шагов (и <c>null</c>) не даёт индекса для исполнения: пропускать нечего.
    /// </summary>
    [Fact]
    public void ResolveSketchSkipStartIndex_EmptyPlan_ReturnsCount()
    {
      Assert.Equal(0, CadReplayPlanner.ResolveSketchSkipStartIndex(new CadReplayPlan()));
      Assert.Equal(0, CadReplayPlanner.ResolveSketchSkipStartIndex(null));
    }

    private static CadReplayOutcome Outcome(string sessionId, string pattern, CadReplayVerdict verdict)
    {
      return new CadReplayOutcome
      {
        SessionId = sessionId,
        Pattern = pattern,
        Verdict = verdict,
        FingerprintOk = verdict == CadReplayVerdict.Ok,
        ClosedContourOk = verdict != CadReplayVerdict.InvalidContour,
        DofOk = true,
        TimestampUtc = CadReplayResultsLog.CurrentTimestampUtc()
      };
    }
  }
}