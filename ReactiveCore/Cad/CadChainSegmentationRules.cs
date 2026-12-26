using System;
using System.Collections.Generic;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Самодостаточный сегмент учебной CAD-сессии (ТЗ CadOps D12/R9): подпоследовательность
  /// операций, которую можно исполнить автономно как одно звено цепочки.
  /// </summary>
  internal sealed class CadChainSegment
  {
    /// <summary>Первый <c>seq</c> сегмента (0 — сегмент пуст).</summary>
    public int SeqFrom { get; internal set; }

    /// <summary>Последний <c>seq</c> сегмента (0 — сегмент пуст).</summary>
    public int SeqTo { get; internal set; }

    /// <summary>Операции сегмента в порядке лога.</summary>
    public List<CadLogRecord> Records { get; } = new List<CadLogRecord>();

    /// <summary>ID эскиза, к которому относится сегмент (первый <c>sketch.create</c>).</summary>
    public string SketchId { get; internal set; }
  }

  /// <summary>
  /// Снимок CAD-сессии целиком (стадия 2, эхо-автоматизм): префикс операций от первой операции
  /// сессии до последнего самодостаточного сегмента включительно. Это тот объём построения,
  /// который оператор прошёл в учебной сессии и который агент воспроизводит как один шаг.
  /// </summary>
  /// <remarks>
  /// Отличается от звена цепочки (<see cref="CadChainSegment"/>): звено — одна дельта
  /// (эскиз + его фича), снимок — вся деталь. Хвост, продолжающий эскиз без результата,
  /// в снимок не входит: он ничего не меняет в геометрии и делает слайс невоспроизводимым.
  /// </remarks>
  internal sealed class CadChainSnapshot
  {
    /// <summary>Первый <c>seq</c> снимка (первая операция сессии).</summary>
    public int SeqFrom { get; internal set; }

    /// <summary>Последний <c>seq</c> снимка (последняя операция последнего самодостаточного сегмента).</summary>
    public int SeqTo { get; internal set; }

    /// <summary>
    /// Последний самодостаточный сегмент снимка. Нужен как носитель эталона
    /// <c>fingerprint_after</c> (<see cref="CadChainSegmentationRules.ResolveLastFingerprint"/>).
    /// </summary>
    public CadChainSegment LastSegment { get; internal set; }
  }

  /// <summary>
  /// Чистые правила сегментации учебной сессии на звенья цепочки (ТЗ CadOps D12/R9):
  /// граница сегмента — создание эскиза (<c>cad.sketch.create</c>) либо фича, ссылающаяся
  /// на эскиз вне текущего сегмента. Слой не зависит от движка и COM — линкуется в тесты.
  /// </summary>
  /// <remarks>
  /// Самодостаточность (D12): сегмент начинается с создания эскиза и содержит хотя бы одну
  /// фичу, ссылающуюся на эскиз внутри сегмента. Хвост, продолжающий тот же эскиз без
  /// результата (нет фичи), автономно не исполняется — дельта ничего не меняет в геометрии.
  /// </remarks>
  internal static class CadChainSegmentationRules
  {
    /// <summary>Операция создания эскиза.</summary>
    internal const string OpSketchCreate = "sketch.create";

    /// <summary>Операция вытягивания.</summary>
    internal const string OpExtrude = "feature.extrude";

    /// <summary>Операция выреза.</summary>
    internal const string OpCut = "feature.cut";

    /// <summary>
    /// Разбивает операции сессии на сегменты по самодостаточным границам (D12).
    /// </summary>
    /// <param name="operations">Корректно разобранные операции в порядке <c>seq</c>.</param>
    /// <returns>Сегменты в порядке лога; пустой список — если операций нет.</returns>
    internal static List<CadChainSegment> Split(IReadOnlyList<CadLogRecord> operations)
    {
      var segments = new List<CadChainSegment>();
      if (operations == null)
        return segments;

      CadChainSegment current = null;
      foreach (CadLogRecord record in operations)
      {
        if (record == null)
          continue;

        bool startsNew = current == null
            || string.Equals(record.Op, OpSketchCreate, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(record.From)
                && !string.Equals(record.From, current.SketchId, StringComparison.Ordinal));

        if (startsNew)
        {
          current = new CadChainSegment();
          segments.Add(current);
        }

        current.Records.Add(record);

        if (current.SeqFrom == 0 || record.Seq < current.SeqFrom)
          current.SeqFrom = record.Seq;
        if (record.Seq > current.SeqTo)
          current.SeqTo = record.Seq;

        if (string.IsNullOrEmpty(current.SketchId)
            && string.Equals(record.Op, OpSketchCreate, StringComparison.Ordinal))
          current.SketchId = record.Id;
      }

      return segments;
    }

    /// <summary>
    /// Проверяет самодостаточность сегмента: его можно исполнить как отдельное звено.
    /// </summary>
    /// <param name="segment">Сегмент из <see cref="Split"/>.</param>
    /// <param name="reason">Причина непригодности (<c>null</c>, если сегмент самодостаточен).</param>
    /// <returns><c>true</c>, если сегмент самодостаточен.</returns>
    internal static bool IsSelfContained(CadChainSegment segment, out string reason)
    {
      reason = null;

      if (segment == null || segment.Records.Count == 0)
      {
        reason = "пустой сегмент";
        return false;
      }

      CadLogRecord first = segment.Records[0];
      if (!string.Equals(first.Op, OpSketchCreate, StringComparison.Ordinal))
      {
        reason = "сегмент не начинается с создания эскиза";
        return false;
      }

      var sketchIds = new HashSet<string>(StringComparer.Ordinal);
      bool hasFeature = false;

      foreach (CadLogRecord record in segment.Records)
      {
        if (string.Equals(record.Op, OpSketchCreate, StringComparison.Ordinal))
        {
          if (!string.IsNullOrEmpty(record.Id))
            sketchIds.Add(record.Id);
          continue;
        }

        if (string.Equals(record.Op, OpExtrude, StringComparison.Ordinal)
            || string.Equals(record.Op, OpCut, StringComparison.Ordinal))
        {
          if (string.IsNullOrEmpty(record.From) || !sketchIds.Contains(record.From))
          {
            reason = "фича '" + record.Id + "' ссылается на эскиз вне сегмента";
            return false;
          }

          hasFeature = true;
        }
      }

      if (!hasFeature)
      {
        reason = "сегмент не содержит фичи (продолжение эскиза без результата)";
        return false;
      }

      return true;
    }

    /// <summary>
    /// Вырезает сегмент из разбора сессии: заголовок сохраняется, записи — только сегмента.
    /// Нужен, чтобы провалидировать план реплея звена штатным <see cref="CadReplayPlanner"/> (R10).
    /// </summary>
    /// <param name="source">Полный разбор сессии.</param>
    /// <param name="segment">Сегмент для вырезания.</param>
    /// <returns>Разбор, содержащий только записи сегмента, либо <c>null</c>.</returns>
    internal static CadParseResult Slice(CadParseResult source, CadChainSegment segment)
    {
      if (source == null || segment == null || segment.Records.Count == 0)
        return null;

      var slice = new CadParseResult { Header = source.Header };
      foreach (CadLogRecord record in segment.Records)
        slice.Records.Add(record);

      return slice;
    }

    /// <summary>
    /// Эталонный отпечаток сегмента: <c>fingerprint_after</c> последней записи слайса (R10).
    /// Используется и ретроспективной сборкой цепочки, и живым сдвигом стадии 3 (PLAN-4 D22)
    /// как значение <c>fingerprint_after</c> рецепта текущего шага.
    /// </summary>
    /// <param name="segment">Сегмент-дельта.</param>
    /// <returns>Строковое представление отпечатка; пусто — записей с отпечатком нет.</returns>
    internal static string ResolveLastFingerprint(CadChainSegment segment)
    {
      string last = string.Empty;
      if (segment == null)
        return last;

      foreach (CadLogRecord record in segment.Records)
      {
        if (!string.IsNullOrEmpty(record.FingerprintAfter?.Raw))
          last = record.FingerprintAfter.Raw;
      }

      return last;
    }

    /// <summary>
    /// Разрешает снимок сессии — весь объём построения от первой операции до последнего
    /// самодостаточного сегмента включительно (стадия 2: рецепт и реплей эхо-автоматизма
    /// описывают всю деталь, а не её последнюю дельту).
    /// </summary>
    /// <param name="segments">Сегменты из <see cref="Split"/> в порядке лога.</param>
    /// <param name="snapshot">Границы снимка и последний самодостаточный сегмент.</param>
    /// <param name="reason">Причина, почему снимок не построен (<c>null</c> — построен).</param>
    /// <returns><c>true</c>, если снимок построен.</returns>
    /// <remarks>
    /// Хвост после последнего самодостаточного сегмента (эскиз без фичи) отбрасывается:
    /// воспроизводить его нечего, а эскиз-осироту он добавил бы в дерево построения.
    /// Начальные невалидные сегменты сохраняются — фича последующего сегмента может
    /// ссылаться на их эскиз, и планировщик реплея иначе отклонил бы слайс.
    /// </remarks>
    internal static bool TryResolveSnapshot(
        IReadOnlyList<CadChainSegment> segments,
        out CadChainSnapshot snapshot,
        out string reason)
    {
      snapshot = null;
      reason = null;

      if (segments == null || segments.Count == 0)
      {
        reason = "сегментов нет";
        return false;
      }

      CadChainSegment last = null;
      for (int i = segments.Count - 1; i >= 0; i--)
      {
        string segmentReason;
        if (IsSelfContained(segments[i], out segmentReason))
        {
          last = segments[i];
          break;
        }
      }

      if (last == null)
      {
        reason = "нет самодостаточного сегмента (сегментов=" + segments.Count + ")";
        return false;
      }

      snapshot = new CadChainSnapshot
      {
        SeqFrom = segments[0].SeqFrom,
        SeqTo = last.SeqTo,
        LastSegment = last
      };

      if (snapshot.SeqFrom <= 0 || snapshot.SeqTo < snapshot.SeqFrom)
      {
        snapshot = null;
        reason = "границы снимка некорректны";
        return false;
      }

      return true;
    }

    /// <summary>
    /// Вырезает из разбора сессии слайс по диапазону <c>seq</c> (контракт звена CadOps, R10:
    /// ключи <c>seq_from</c>/<c>seq_to</c> в <c>Params</c> образа звена). Заголовок сохраняется —
    /// планировщик требует его для <c>session_id</c> и токенов слайса.
    /// </summary>
    /// <param name="source">Полный разбор сессии.</param>
    /// <param name="seqFrom">Первая операция слайса (включительно).</param>
    /// <param name="seqTo">Последняя операция слайса (включительно).</param>
    /// <returns>Разбор с записями диапазона либо <c>null</c>, если диапазон пуст.</returns>
    internal static CadParseResult SliceByRange(CadParseResult source, int seqFrom, int seqTo)
    {
      if (source == null || seqFrom <= 0 || seqTo < seqFrom)
        return null;

      var slice = new CadParseResult { Header = source.Header };
      foreach (CadLogRecord record in source.Operations)
      {
        if (record == null)
          continue;

        if (record.Seq >= seqFrom && record.Seq <= seqTo)
          slice.Records.Add(record);
      }

      if (slice.Records.Count == 0)
        return null;

      return slice;
    }
  }
}