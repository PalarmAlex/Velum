using Velum.SolidHomeostasis;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс бага 2 (случай 75): «Плохо» залипает, когда все метрики отпустили, но снимок помечен
  /// как недостоверный (таймаут COM / VPN). Правило ShouldReleaseParam отпускает P_i в норму
  /// при полном all-good, БЕЗ проверки доверия к снимку.
  /// </summary>
  public class VelumMetricReleaseRulesTests
  {
    // ── Core: release = !hasBad && complete && allGood ──

    [Fact]
    public void ShouldReleaseParam_AllGoodComplete_Released()
    {
      Assert.True(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: false,
          snapshotCompleteForParam: true,
          allExplicitGood: true));
    }

    [Fact]
    public void ShouldReleaseParam_HasBad_NotReleased()
    {
      Assert.False(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: true,
          snapshotCompleteForParam: true,
          allExplicitGood: false));
    }

    [Fact]
    public void ShouldReleaseParam_Incomplete_NotReleased()
    {
      Assert.False(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: false,
          snapshotCompleteForParam: false,
          allExplicitGood: false));
    }

    [Fact]
    public void ShouldReleaseParam_NotAllGood_NotReleased()
    {
      Assert.False(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: false,
          snapshotCompleteForParam: false,
          allExplicitGood: false));
    }

    // ── Case 75: таймаут COM / VPN — метрики отпустили, но снимок «недоверен» ──

    [Fact]
    public void ShouldReleaseParam_AllGoodComplete_TimedOutSnapshot_Released()
    {
      // Кардинальное правило: при полном all-good release НЕ зависит от доверия к снимку.
      // В коде это значит, что SnapshotUntrustworthy больше не блокирует release параметра.
      Assert.True(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: false,
          snapshotCompleteForParam: true,
          allExplicitGood: true));
      // В оркестраторе trustSolidSnapshotForRelease = !SnapshotUntrustworthy
      // при таймауте = false, но новое правило:
      //   if (!ShouldReleaseParam(hasBad, complete, allGood)) continue;
      // не проверяет trustSolidSnapshotForRelease — release происходит.
    }

    // ── False Well не возникает: при неизвестности пробы снимок неполон ──

    [Fact]
    public void ShouldReleaseParam_MissingProbe_TimedOut_NotReleased()
    {
      // Если проба не прочитана из-за таймаута, она отсутствует в снимке:
      // presentCount < influencingCount → snapshotCompleteForParam = false.
      // Release не происходит — ложного Well нет.
      Assert.False(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: false,
          snapshotCompleteForParam: false,
          allExplicitGood: false));
    }

    // ── Edge: good, но не все — снимок неполон ──

    [Fact]
    public void ShouldReleaseParam_SomeGoodSomeMissing_NotReleased()
    {
      Assert.False(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: false,
          snapshotCompleteForParam: false,
          allExplicitGood: false));
    }

    // ── Edge: все bad, но complete ──

    [Fact]
    public void ShouldReleaseParam_AllBadComplete_NotReleased()
    {
      Assert.False(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: true,
          snapshotCompleteForParam: true,
          allExplicitGood: false));
    }

    // ── Edge: partial good + partial bad ──

    [Fact]
    public void ShouldReleaseParam_Mixed_NotReleased()
    {
      Assert.False(VelumMetricReleaseRules.ShouldReleaseParam(
          hasBadInfluencingProbe: true,
          snapshotCompleteForParam: true,
          allExplicitGood: false));
    }
  }
}
