using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты правил сравнения отпечатков геометрии (§8.3) и записи результата реплея
  /// в <c>replay_results.jsonl</c> (§5.1 ТЗ <c>velum_tz_cadops_replay.md</c>).
  /// Лог исходов — единственный бесплатный источник эффекта для будущих правил (L2).
  /// </summary>
  public class CadReplayOutcomeTests
  {
    private static CadFingerprint Fingerprint(double mass, double volume, double x, double y, double z)
    {
      return new CadFingerprint
      {
        Mass = mass,
        Volume = volume,
        BboxX = x,
        BboxY = y,
        BboxZ = z,
        Raw = CadFingerprintRules.Format(mass, volume, x, y, z)
      };
    }

    /// <summary>
    /// Разбор JSON результата без превращения строк в <c>DateTime</c>
    /// (<c>DateParseHandling.None</c>): иначе поле <c>ts</c> вернётся culture-зависимым
    /// форматом вместо ISO-8601 из лога.
    /// </summary>
    private static JObject ParseJson(string line)
    {
      using (var stringReader = new System.IO.StringReader(line))
      using (var jsonReader = new JsonTextReader(stringReader) { DateParseHandling = DateParseHandling.None })
        return JObject.Load(jsonReader);
    }

    [Fact]
    public void RelativeError_IsScaleInvariantAndZeroForEqual()
    {
      Assert.Equal(0d, CadFingerprintRules.RelativeError(100d, 100d));
      Assert.Equal(0.01d, CadFingerprintRules.RelativeError(100d, 99d), 10);
      // Нулевая база не даёт деления на ноль.
      Assert.Equal(1d, CadFingerprintRules.RelativeError(0d, 1d));
    }

    [Fact]
    public void Matches_WithinTolerance_IsTrue()
    {
      CadFingerprint expected = Fingerprint(0.785, 0.00001, 0.04, 0.025, 0.01);
      CadFingerprint actual = Fingerprint(0.785 * (1 + 1e-9), 0.00001, 0.04, 0.025, 0.01);

      double massErr;
      double volumeErr;
      double bboxErr;
      bool ok = CadFingerprintRules.Matches(
          expected, actual,
          CadFingerprintRules.DefaultRelTolerance,
          CadFingerprintRules.DefaultBboxAbsToleranceMeters,
          out massErr, out volumeErr, out bboxErr);

      Assert.True(ok);
      Assert.True(massErr <= CadFingerprintRules.DefaultRelTolerance);
      Assert.Equal(0d, bboxErr, 12);
    }

    /// <summary>
    /// R7: габариты сравниваются по абсолютному допуску (1 мм). Расхождение на 0.5 мм
    /// проходит, на 2 мм — нет, независимо от относительной погрешности.
    /// </summary>
    [Fact]
    public void Matches_Bbox_AbsoluteToleranceInMeters()
    {
      CadFingerprint expected = Fingerprint(0.785, 0.00001, 0.04, 0.025, 0.01);
      CadFingerprint within = Fingerprint(0.785, 0.00001, 0.04 + 5e-4, 0.025, 0.01);
      CadFingerprint beyond = Fingerprint(0.785, 0.00001, 0.04 + 2e-3, 0.025, 0.01);

      Assert.True(CadFingerprintRules.Matches(expected, within));
      Assert.False(CadFingerprintRules.Matches(expected, beyond));
    }

    /// <summary>
    /// R7: гибрид массы/объёма — абсолютный пол прощает шум решателя даже при превышении
    /// относительного потолка; дрейф выше пола при превышении потолка — расхождение.
    /// </summary>
    [Fact]
    public void WithinHybridTolerance_AbsFloorForgivesSolverNoise()
    {
      // Относительная погрешность выше потолка (1e-6), но абсолютное отклонение ниже пола.
      double relErr;
      bool noise = CadFingerprintRules.WithinHybridTolerance(
          0.785, 0.785 + 5e-6, CadFingerprintRules.DefaultMassAbsFloorKg, 1e-6, out relErr);
      Assert.True(noise);

      // Дрейф выше пола и выше потолка — расхождение.
      bool drift = CadFingerprintRules.WithinHybridTolerance(
          0.785, 0.785 + 5e-4, CadFingerprintRules.DefaultMassAbsFloorKg, 1e-6, out relErr);
      Assert.False(drift);

      // Точное совпадение всегда проходит.
      bool equal = CadFingerprintRules.WithinHybridTolerance(1.0, 1.0, 1e-5, 1e-6, out relErr);
      Assert.True(equal);
    }

    [Fact]
    public void Matches_OutOfTolerance_IsFalse()
    {
      CadFingerprint expected = Fingerprint(0.785, 0.00001, 0.04, 0.025, 0.01);
      CadFingerprint actual = Fingerprint(0.800, 0.00001, 0.04, 0.025, 0.01);

      Assert.False(CadFingerprintRules.Matches(expected, actual));
    }

    [Fact]
    public void Matches_EmptyFingerprint_IsFalse()
    {
      CadFingerprint expected = Fingerprint(0.785, 0.00001, 0.04, 0.025, 0.01);

      Assert.False(CadFingerprintRules.Matches(expected, CadFingerprint.Empty));
      Assert.False(CadFingerprintRules.Matches(CadFingerprint.Empty, expected));
    }

    [Fact]
    public void Format_RoundTripsThroughParser()
    {
      string raw = CadFingerprintRules.Format(0.785, 0.00001, 0.04, 0.025, 0.01);
      CadFingerprint parsed = CadLogParser.ParseFingerprint(raw);

      Assert.Equal(0.785, parsed.Mass, 10);
      Assert.Equal(0.00001, parsed.Volume, 12);
      Assert.Equal(0.04, parsed.BboxX, 10);
      Assert.Equal(0.025, parsed.BboxY, 10);
      Assert.Equal(0.01, parsed.BboxZ, 10);
    }

    [Fact]
    public void ToJsonLine_MatchesContractFields()
    {
      var outcome = new CadReplayOutcome
      {
        SessionId = "s_20261214_2147",
        Pattern = "cad.sketch.create cad.plane.front cad.feature.extrude cad.dir.normal",
        SeqFailed = 0,
        FingerprintOk = true,
        ClosedContourOk = true,
        DofOk = true,
        MassRelErr = 1e-6,
        VolumeRelErr = 2e-6,
        BboxRelErr = 0d,
        Verdict = CadReplayVerdict.Ok,
        TimestampUtc = "2026-12-14T15:47:00Z"
      };

      JObject json = ParseJson(outcome.ToJsonLine());

      Assert.Equal("replay_result", (string)json["type"]);
      Assert.Equal("s_20261214_2147", (string)json["session"]);
      Assert.Equal(0, (int)json["seq_failed"]);
      Assert.True((bool)json["fingerprint_ok"]);
      Assert.True((bool)json["dof_ok"]);
      Assert.True((bool)json["closed_contour_ok"]);
      Assert.Equal("ok", (string)json["verdict"]);
      Assert.Equal("2026-12-14T15:47:00Z", (string)json["ts"]);

      JObject errors = json["max_rel_err"] as JObject;
      Assert.NotNull(errors);
      Assert.Equal(1e-6, (double)errors["mass"], 12);
      Assert.Equal(2e-6, (double)errors["vol"], 12);
      Assert.Equal(0d, (double)errors["bbox"], 12);
    }

    [Fact]
    public void VerdictToString_CoversAllContractValues()
    {
      Assert.Equal("ok", CadReplayOutcome.VerdictToString(CadReplayVerdict.Ok));
      Assert.Equal("fingerprint_mismatch", CadReplayOutcome.VerdictToString(CadReplayVerdict.FingerprintMismatch));
      Assert.Equal("invalid_contour", CadReplayOutcome.VerdictToString(CadReplayVerdict.InvalidContour));
      Assert.Equal("sw_error", CadReplayOutcome.VerdictToString(CadReplayVerdict.SwError));
      Assert.Equal("replay_exception", CadReplayOutcome.VerdictToString(CadReplayVerdict.ReplayException));
    }

    [Fact]
    public void ToJsonLine_FailedContour_ReportsSeqFailedAndErrors()
    {
      // Критерий приёмки §7.5: разомкнутый контур — ошибка этапа с номером операции.
      var outcome = new CadReplayOutcome
      {
        SessionId = "s_broken",
        Pattern = "cad.sketch.create cad.plane.front",
        SeqFailed = 1,
        FingerprintOk = false,
        ClosedContourOk = false,
        DofOk = false,
        Verdict = CadReplayVerdict.InvalidContour,
        TimestampUtc = "2026-12-15T00:00:00Z"
      };
      outcome.Errors.Add(CadContourErrorCodes.NotClosed);

      JObject json = ParseJson(outcome.ToJsonLine());

      Assert.Equal("invalid_contour", (string)json["verdict"]);
      Assert.Equal(1, (int)json["seq_failed"]);
      Assert.False((bool)json["closed_contour_ok"]);

      JArray errors = json["errors"] as JArray;
      Assert.NotNull(errors);
      Assert.Contains(CadContourErrorCodes.NotClosed, errors.Select(token => token.ToString()));
    }

    /// <summary>
    /// Мост «вердикт → оценка звена» (ТЗ CadOps R10/R12): совпадение отпечатка даёт +1,
    /// расхождение −1, сбои исполнения (контур/API/исключение) — нейтральный 0.
    /// </summary>
    [Fact]
    public void ToAssessment_MapsVerdictToChainAssessment()
    {
      Assert.Equal(1, CadReplayOutcome.ToAssessment(CadReplayVerdict.Ok));
      Assert.Equal(-1, CadReplayOutcome.ToAssessment(CadReplayVerdict.FingerprintMismatch));
      Assert.Equal(0, CadReplayOutcome.ToAssessment(CadReplayVerdict.InvalidContour));
      Assert.Equal(0, CadReplayOutcome.ToAssessment(CadReplayVerdict.SwError));
      Assert.Equal(0, CadReplayOutcome.ToAssessment(CadReplayVerdict.ReplayException));
    }
  }
}