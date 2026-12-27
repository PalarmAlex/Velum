using System;
using System.Collections.Generic;

namespace Velum.ReactiveCore
{
  /// <summary>Вид шага реплея: один шаг на операцию лога (§4).</summary>
  internal enum CadReplayStepKind
  {
    /// <summary>Создание эскиза на опорной плоскости.</summary>
    CreateSketch = 0,

    /// <summary>Выдавливание эскиза.</summary>
    Extrude = 1,

    /// <summary>Вырез эскизом.</summary>
    Cut = 2,

    /// <summary>Скругление рёбер готового тела (<c>feature.fillet</c>, случай 153).</summary>
    Fillet = 3,

    /// <summary>Фаска рёбер готового тела (<c>feature.chamfer</c>, случай 153).</summary>
    Chamfer = 4
  }

  /// <summary>
  /// Один шаг реплея: операция лога, приведённая к порядку выполнения.
  /// Движок реплея (<c>CadReplayEngine</c>) выполняет шаги строго в этом порядке.
  /// </summary>
  internal sealed class CadReplayStep
  {
    /// <summary>Порядковый номер операции в сессии.</summary>
    public int Seq { get; set; }

    /// <summary>Свой стабильный ID операции из лога.</summary>
    public string Id { get; set; }

    /// <summary>Вид шага.</summary>
    public CadReplayStepKind Kind { get; set; }

    /// <summary>Исходная запись лога (DSL эскиза, глубина, направление).</summary>
    public CadLogRecord Record { get; set; }
  }

  /// <summary>
  /// План реплея: последовательность шагов и токен-последовательность сессии
  /// (ключ provenance-реестра §3.6 и поля <c>pattern</c> лога исходов §5.1).
  /// </summary>
  internal sealed class CadReplayPlan
  {
    /// <summary>Имя сессии (пусто, если заголовок не разобран).</summary>
    public string SessionId { get; set; }

    /// <summary>Токен-последовательность сессии (ключ привязки вместо эфемерного ID фразы).</summary>
    public string Pattern { get; set; }

    /// <summary>Шаги реплея в порядке выполнения.</summary>
    public List<CadReplayStep> Steps { get; } = new List<CadReplayStep>();

    /// <summary>Почему план не построен (пусто — план построен).</summary>
    public List<string> Errors { get; } = new List<string>();

    /// <summary>
    /// Сессия помечена <c>dirty</c>: в логе есть ручные правки мимо DSL, реплей
    /// не воспроизводит такую сессию автоматически (§3.2).
    /// </summary>
    public bool IsDirty { get; set; }

    /// <summary>Построен ли план (есть шаги и нет ошибок контракта).</summary>
    public bool CanReplay
    {
      get { return Errors.Count == 0 && Steps.Count > 0; }
    }
  }

  /// <summary>
  /// Чистый планировщик реплея (§4 ТЗ <c>velum_tz_cadops_replay.md</c>): приводит
  /// разобранный лог к порядку выполнения шагов и отсеивает сессии, которые
  /// воспроизводить нельзя. Без COM — линкуется в тестовый проект.
  /// </summary>
  /// <remarks>
  /// Порядок шагов обязан соответствовать порядку <c>seq</c> лога: выдавливание/вырез
  /// ссылается на эскиз через <c>from</c>, поэтому эскиз всегда раньше своей операции.
  /// Проверка замкнутости контура выполняется движком реплея перед выдавливанием/вырезом
  /// (§3.3) — планировщик её не дублирует, но помнит шаги, где она нужна.
  /// </remarks>
  internal static class CadReplayPlanner
  {
    /// <summary>
    /// Строит план реплея по разобранному логу.
    /// </summary>
    /// <param name="result">Результат разбора лога (<see cref="CadLogParser"/>).</param>
    /// <returns>План реплея; при нарушениях контракта — план с ошибками и без шагов.</returns>
    internal static CadReplayPlan BuildPlan(CadParseResult result)
    {
      var plan = new CadReplayPlan();
      if (result == null)
      {
        plan.Errors.Add("лог не разобран");
        return plan;
      }

      if (result.HasErrors)
      {
        plan.Errors.Add("лог содержит ошибки контракта — реплей невозможен");
        return plan;
      }

      if (result.Header == null)
      {
        plan.Errors.Add("в логе нет заголовка сессии");
        return plan;
      }

      plan.SessionId = result.Header.SessionId;
      plan.Pattern = CadLogTokenizer.BuildPattern(CadLogTokenizer.TokenizeSession(result));
      plan.IsDirty = result.HasManualPatch;

      if (plan.IsDirty)
      {
        plan.Errors.Add("в сессии есть ручные правки мимо DSL (manual_patch) — требуется ресинк");
        return plan;
      }

      var sketchIds = new HashSet<string>(StringComparer.Ordinal);

      foreach (CadLogRecord record in result.Operations)
      {
        CadReplayStepKind kind;
        if (string.Equals(record.Op, "sketch.create", StringComparison.Ordinal))
          kind = CadReplayStepKind.CreateSketch;
        else if (string.Equals(record.Op, "feature.extrude", StringComparison.Ordinal))
          kind = CadReplayStepKind.Extrude;
        else if (string.Equals(record.Op, "feature.cut", StringComparison.Ordinal))
          kind = CadReplayStepKind.Cut;
        else if (string.Equals(record.Op, "feature.fillet", StringComparison.Ordinal))
          kind = CadReplayStepKind.Fillet;
        else if (string.Equals(record.Op, "feature.chamfer", StringComparison.Ordinal))
          kind = CadReplayStepKind.Chamfer;
        else
        {
          plan.Errors.Add("операция '" + record.Op + "' не поддерживается реплеем");
          return plan;
        }

        // Скругление и фаска строятся по рёбрам уже построенного тела и к эскизу не
        // привязаны (случай 153): проверка ссылки 'from' к ним не применяется.
        if (kind == CadReplayStepKind.Fillet || kind == CadReplayStepKind.Chamfer)
        {
          plan.Steps.Add(new CadReplayStep
          {
            Seq = record.Seq,
            Id = record.Id,
            Kind = kind,
            Record = record
          });

          continue;
        }

        if (kind != CadReplayStepKind.CreateSketch)
        {
          if (string.IsNullOrEmpty(record.From) || !sketchIds.Contains(record.From))
          {
            plan.Errors.Add("операция '" + record.Id + "' ссылается на эскиз, которого нет в логе");
            return plan;
          }
        }
        else
        {
          if (!string.IsNullOrEmpty(record.Id))
            sketchIds.Add(record.Id);

          if (record.Sketch == null)
          {
            plan.Errors.Add("у операции '" + record.Id + "' нет описания эскиза (sketch)");
            return plan;
          }
        }

        plan.Steps.Add(new CadReplayStep
        {
          Seq = record.Seq,
          Id = record.Id,
          Kind = kind,
          Record = record
        });
      }

      if (plan.Steps.Count == 0)
        plan.Errors.Add("в сессии нет ни одной операции");

      return plan;
    }

    /// <summary>
    /// Индекс первого шага плана, который исполняется при пропуске создания эскизов (живой сдвиг
    /// стадии 3, <see cref="CadReplayGeometryRules.ShouldBuildSketches"/>): в дереве оператора уже
    /// есть свободный эскиз, поэтому достраивается только последний сегмент снимка — шаги до него
    /// (и его шаг создания эскиза) уже отражены в дереве построения оператора.
    /// </summary>
    /// <remarks>
    /// Нужен потому, что рецепт живого шага описывает снимок сессии целиком (несколько сегментов),
    /// а профиль операции берётся из последнего свободного эскиза: если исполнить все шаги плана,
    /// вторая фича снимка достанется эскизу, уже поглощённому первой фичей, и вернёт <c>null</c>.
    /// </remarks>
    /// <param name="plan">План реплея.</param>
    /// <returns>Индекс шага-начала; <c>Steps.Count</c> — если шагов нет.</returns>
    internal static int ResolveSketchSkipStartIndex(CadReplayPlan plan)
    {
      if (plan == null)
        return 0;

      for (int i = plan.Steps.Count - 1; i >= 0; i--)
      {
        if (plan.Steps[i].Kind == CadReplayStepKind.CreateSketch)
          return i + 1;
      }

      return plan.Steps.Count;
    }
  }
}