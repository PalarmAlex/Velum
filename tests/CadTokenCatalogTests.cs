using System.Collections.Generic;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты контракта токенов CadOps и токенизатора операций (§2.2, §3.4, §3.5 ТЗ
  /// <c>velum_tz_cadops_replay.md</c>). Ключевая защита: токен-поток не содержит чисел
  /// и ссылок (иначе дерево паттернов взорвётся на микропримитивах), а формат токена
  /// совместим с файлами <c>.dat</c> деревьев и первичников.
  /// </summary>
  public class CadTokenCatalogTests
  {
    [Fact]
    public void IsValidTokenFormat_AcceptsLowercaseAndDot()
    {
      Assert.True(CadTokenCatalog.IsValidTokenFormat("cad.sketch.create"));
      Assert.True(CadTokenCatalog.IsValidTokenFormat("cad.plane.front"));
    }

    [Fact]
    public void IsValidTokenFormat_RejectsPipeAndUppercase()
    {
      // Контракт §3.4: токен не может содержать '|' и "#|-" — разделители формата .dat.
      Assert.False(CadTokenCatalog.IsValidTokenFormat("cad.sketch|create"));
      Assert.False(CadTokenCatalog.IsValidTokenFormat("cad.sketch|#|create"));
      Assert.False(CadTokenCatalog.IsValidTokenFormat("cad.Sketch"));
      Assert.False(CadTokenCatalog.IsValidTokenFormat(""));
      Assert.False(CadTokenCatalog.IsValidTokenFormat(null));
    }

    [Fact]
    public void AllTokens_AreValidByContract()
    {
      Assert.All(CadTokenCatalog.All, token => Assert.True(CadTokenCatalog.IsValidTokenFormat(token)));

      // Случай 153: словарь вырос до 10 токенов — добавились скругление и фаска рёбер тела.
      Assert.Equal(10, CadTokenCatalog.All.Length);
    }

    [Fact]
    public void Tokenize_FilletAndChamfer_ProduceOperationTokenWithoutDirection()
    {
      // Скругление и фаска строятся по рёбрам готового тела: у них нет ни плоскости,
      // ни направления, ни глубины — в токены входит только имя операции (случай 153).
      var fillet = new CadLogRecord { Kind = CadLogRecordKind.Operation, Op = "feature.fillet", RadiusMm = 0.01 };
      var chamfer = new CadLogRecord { Kind = CadLogRecordKind.Operation, Op = "feature.chamfer", WidthMm = 0.01, AngleRad = 0.785 };

      Assert.Equal(new[] { "cad.feature.fillet" }, CadLogTokenizer.Tokenize(fillet));
      Assert.Equal(new[] { "cad.feature.chamfer" }, CadLogTokenizer.Tokenize(chamfer));
    }

    [Fact]
    public void Tokenize_SketchCreate_ProducesOperationAndPlaneTokens()
    {
      var record = new CadLogRecord
      {
        Kind = CadLogRecordKind.Operation,
        Op = "sketch.create",
        Plane = "front"
      };

      List<string> tokens = CadLogTokenizer.Tokenize(record);

      Assert.Equal(new[] { "cad.sketch.create", "cad.plane.front" }, tokens);
    }

    [Fact]
    public void Tokenize_ExtrudeAndCut_IncludeDirectionButNotNumbers()
    {
      var extrude = new CadLogRecord
      {
        Kind = CadLogRecordKind.Operation,
        Op = "feature.extrude",
        Dir = "normal",
        DepthExpr = "10"
      };
      var cut = new CadLogRecord
      {
        Kind = CadLogRecordKind.Operation,
        Op = "feature.cut",
        Dir = "opposite",
        DepthExpr = "4"
      };

      Assert.Equal(new[] { "cad.feature.extrude", "cad.dir.normal" }, CadLogTokenizer.Tokenize(extrude));
      Assert.Equal(new[] { "cad.feature.cut", "cad.dir.opposite" }, CadLogTokenizer.Tokenize(cut));
    }

    [Fact]
    public void Tokenize_UnknownOp_ProducesNoTokens()
    {
      var record = new CadLogRecord { Kind = CadLogRecordKind.Operation, Op = "feature.hole" };

      Assert.Empty(CadLogTokenizer.Tokenize(record));
    }

    [Fact]
    public void TokenizeSession_StaticFixture_MatchesAcceptancePattern()
    {
      // Критерий приёмки §7.3: в CadOpPhrases появляется паттерн из трёх операций
      // (два эскиза + выдавливание + вырез = четыре операции лога).
      CadParseResult parsed = CadLogParser.ParseFile(
          System.IO.Path.Combine(System.AppContext.BaseDirectory, "CadFixtures", "cad_session_static.jsonl"));

      List<string> tokens = CadLogTokenizer.TokenizeSession(parsed);
      string pattern = CadLogTokenizer.BuildPattern(tokens);

      Assert.Equal(
          "cad.sketch.create cad.plane.front cad.feature.extrude cad.dir.normal " +
          "cad.sketch.create cad.plane.front cad.feature.cut cad.dir.normal",
          pattern);

      Assert.All(tokens, token => Assert.True(CadTokenCatalog.IsKnown(token)));
    }

    [Fact]
    public void BuildPattern_IsStableForSameSession()
    {
      // Ключ provenance-реестра (§3.6) и pattern в replay_results.jsonl (§5.1) обязаны
      // быть детерминированными: одна и та же сессия даёт один и тот же ключ.
      CadParseResult parsed = CadLogParser.ParseFile(
          System.IO.Path.Combine(System.AppContext.BaseDirectory, "CadFixtures", "cad_session_static.jsonl"));

      string first = CadLogTokenizer.BuildPattern(CadLogTokenizer.TokenizeSession(parsed));
      string second = CadLogTokenizer.BuildPattern(CadLogTokenizer.TokenizeSession(parsed));

      Assert.Equal(first, second);
    }

    [Fact]
    public void BuildPattern_EmptyForNoTokens()
    {
      Assert.Equal(string.Empty, CadLogTokenizer.BuildPattern(new List<string>()));
      Assert.Equal(string.Empty, CadLogTokenizer.BuildPattern(null));
    }
  }
}