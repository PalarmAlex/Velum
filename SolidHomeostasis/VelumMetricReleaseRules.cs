namespace Velum.SolidHomeostasis
{
  /// <summary>
  /// Чистое (без ISIDA/COM) правило отпускания параметра P_i по метрикам среды: можно ли вернуть
  /// P_i в норму на такте, где суммарное давление равно нулю.
  /// <para>
  /// Кардинальное правило (случай 75): состояние «Плохо» не должно залипать, когда все метрики
  /// параметра отпустили. Release разрешён, когда в <b>полном</b> снимке каждая влияющая проба
  /// параметра явно good. Доверие к снимку (таймаут/stale COM через VPN) здесь НЕ требуется:
  /// «метрику явно отпустили» — факт из снимка. Ложного Well при неизвестности это не даёт, т.к.
  /// непрочитанная при таймауте проба отсутствует в снимке → снимок неполон → release не делается.
  /// </para>
  /// </summary>
  public static class VelumMetricReleaseRules
  {
    /// <summary>
    /// Признак полного отпускания P_i: нет плохих влияющих проб, снимок для параметра полон и все
    /// влияющие пробы явно good.
    /// </summary>
    /// <param name="hasBadInfluencingProbe">Есть хотя бы одна влияющая проба в состоянии «плохо».</param>
    /// <param name="snapshotCompleteForParam">Все применимые влияющие пробы параметра присутствуют в снимке.</param>
    /// <param name="allExplicitGood">Все влияющие пробы параметра явно имеют значение «хорошо».</param>
    /// <returns><c>true</c> — параметр можно отпустить в норму.</returns>
    public static bool ShouldReleaseParam(
        bool hasBadInfluencingProbe,
        bool snapshotCompleteForParam,
        bool allExplicitGood)
    {
      return !hasBadInfluencingProbe && snapshotCompleteForParam && allExplicitGood;
    }
  }
}
