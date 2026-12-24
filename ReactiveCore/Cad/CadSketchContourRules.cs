using System;
using System.Collections.Generic;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Коды нарушений контракта замкнутости контура эскиза (§3.3). Попадают в отчёт
  /// реплея и в <c>replay_results.jsonl</c> (§5.1) — нарушенная замкнутость обязана
  /// быть ошибкой этапа, а не «тихим» отказом решателя SolidWorks.
  /// </summary>
  internal static class CadContourErrorCodes
  {
    /// <summary>Граф точек/сегментов не образует замкнутый контур (есть точки степени ≠ 2).</summary>
    internal const string NotClosed = "contour_not_closed";

    /// <summary>Контуров несколько или есть ветвление — выдавливание/вырез невозможно.</summary>
    internal const string MultipleCycles = "contour_multiple_cycles";

    /// <summary>Сегмент ссылается на точку, которой нет в эскизе.</summary>
    internal const string MissingPoint = "contour_missing_point";

    /// <summary>Примитив не воспроизводится реплеем (неизвестный вид или неполные данные дуги/окружности).</summary>
    internal const string UnsupportedPrimitive = "contour_unsupported_primitive";

    /// <summary>Сегмент вырожденный: обе конечные точки совпадают.</summary>
    internal const string DegenerateSegment = "contour_degenerate_segment";
  }

  /// <summary>
  /// Результат проверки контура: вердикт замкнутости и список нарушений.
  /// </summary>
  internal sealed class CadContourCheckResult
  {
    /// <summary>Замкнут ли контур (пригоден ли эскиз к выдавливанию/вырезу).</summary>
    public bool ClosedContourOk { get; set; }

    /// <summary>Коды нарушений (пусты при успешной проверке).</summary>
    public List<string> Errors { get; } = new List<string>();

    /// <summary>Замкнут ли контур без нарушений.</summary>
    public bool IsValid
    {
      get { return ClosedContourOk && Errors.Count == 0; }
    }
  }

  /// <summary>
  /// Чистая проверка контракта замкнутости эскиза (§3.3): граф точек и сегментов обязан
  /// образовывать единственный связный цикл, в котором каждая точка имеет степень 2.
  /// Без COM — линкуется в тестовый проект <c>tests\Velum.ReactiveCore.Tests.csproj</c>.
  /// </summary>
  /// <remarks>
  /// Проверяется ДО выдавливания/выреза: разомкнутый контур — ошибка этапа с кодом,
  /// а не молчаливый пропуск. Совпадения в MVP неявные (общие <c>ref</c> точек),
  /// поэтому отдельный обход ограничений не нужен — достаточно графа сегментов.
  /// <para>
  /// Дуга участвует в графе как ребро (её концы — точки степени 2), а центр — служебная
  /// точка и в степенном анализе не участвует. Окружность замкнута сама по себе и
  /// рёбер не даёт: эскиз «только окружность» — валидный контур, а окружность вместе
  /// с линейным контуром — несколько контуров (<see cref="CadContourErrorCodes.MultipleCycles"/>).
  /// </para>
  /// </remarks>
  internal static class CadSketchContourRules
  {
    /// <summary>
    /// Проверяет замкнутость контура эскиза.
    /// </summary>
    /// <param name="sketch">DSL эскиза из записи лога.</param>
    /// <returns>Результат проверки: вердикт и коды нарушений.</returns>
    internal static CadContourCheckResult CheckClosedContour(CadSketchDsl sketch)
    {
      var result = new CadContourCheckResult();
      if (sketch == null)
      {
        result.ClosedContourOk = false;
        result.Errors.Add("эскиз отсутствует");
        return result;
      }

      var points = new HashSet<string>(StringComparer.Ordinal);
      foreach (CadSketchPoint point in sketch.Points)
      {
        if (!string.IsNullOrEmpty(point.Ref))
          points.Add(point.Ref);
      }

      // Степень каждой точки: сколько сегментов в ней сходятся.
      var degree = new Dictionary<string, int>(StringComparer.Ordinal);
      var adjacency = new Dictionary<string, List<string>>(StringComparer.Ordinal);

      // Центры дуг и окружностей — служебные точки: в графе контура они не участвуют
      // (у дуги центр задаёт кривизну, у окружности — отдельный замкнутый контур).
      var centerPoints = new HashSet<string>(StringComparer.Ordinal);
      int edgeCount = 0;
      int circleCount = 0;

      foreach (CadSketchSegment segment in sketch.Segments)
      {
        if (segment.Kind == CadSegmentKind.Unknown)
        {
          result.Errors.Add(CadContourErrorCodes.UnsupportedPrimitive);
          continue;
        }

        if (!string.IsNullOrEmpty(segment.Center))
          centerPoints.Add(segment.Center);

        if (segment.Kind == CadSegmentKind.Circle)
        {
          // Окружность замкнута сама по себе: отдельный контур, рёбер в графе не даёт.
          if (string.IsNullOrEmpty(segment.Center) || segment.Radius <= 0d)
          {
            result.Errors.Add(CadContourErrorCodes.UnsupportedPrimitive);
            continue;
          }

          circleCount++;
          continue;
        }

        if (!points.Contains(segment.Start) || !points.Contains(segment.End))
        {
          result.Errors.Add(CadContourErrorCodes.MissingPoint);
          continue;
        }

        if (string.Equals(segment.Start, segment.End, StringComparison.Ordinal))
        {
          result.Errors.Add(CadContourErrorCodes.DegenerateSegment);
          continue;
        }

        AddEdge(adjacency, segment.Start, segment.End);
        AddEdge(adjacency, segment.End, segment.Start);
        IncrementDegree(degree, segment.Start);
        IncrementDegree(degree, segment.End);
        edgeCount++;
      }

      foreach (string pointRef in points)
      {
        if (centerPoints.Contains(pointRef))
          continue;

        int value;
        degree.TryGetValue(pointRef, out value);
        if (value != 2)
        {
          result.Errors.Add(CadContourErrorCodes.NotClosed);
          break;
        }
      }

      if (result.Errors.Count > 0)
      {
        result.ClosedContourOk = false;
        return result;
      }

      // Окружность — самостоятельный замкнутый контур. Смешение с рёберным контуром
      // (например, пластина с отверстием) — это несколько контуров.
      if (circleCount > 0)
      {
        if (circleCount == 1 && edgeCount == 0)
        {
          result.ClosedContourOk = true;
          return result;
        }

        result.Errors.Add(CadContourErrorCodes.MultipleCycles);
        result.ClosedContourOk = false;
        return result;
      }

      // Единственный цикл: обход от произвольной точки обязан вернуться в неё и
      // исчерпать все сегменты. Любое отклонение = ветвление или несколько контуров.
      if (edgeCount == 0 || points.Count == 0)
      {
        result.Errors.Add(CadContourErrorCodes.NotClosed);
        result.ClosedContourOk = false;
        return result;
      }

      string start = null;
      foreach (CadSketchPoint point in sketch.Points)
      {
        if (!string.IsNullOrEmpty(point.Ref) && !centerPoints.Contains(point.Ref))
        {
          start = point.Ref;
          break;
        }
      }

      var used = new HashSet<string>(StringComparer.Ordinal);
      string current = start;
      string previous = null;
      int guard = 0;

      while (guard++ <= edgeCount + 1)
      {
        List<string> neighbours;
        if (!adjacency.TryGetValue(current, out neighbours))
          break;

        string next = null;
        foreach (string candidate in neighbours)
        {
          if (string.Equals(candidate, previous, StringComparison.Ordinal) && used.Contains(EdgeKey(previous, current)))
            continue;

          if (!used.Contains(EdgeKey(current, candidate)))
          {
            next = candidate;
            break;
          }
        }

        if (next == null)
          break;

        used.Add(EdgeKey(current, next));
        previous = current;
        current = next;

        if (string.Equals(current, start, StringComparison.Ordinal))
          break;
      }

      if (!string.Equals(current, start, StringComparison.Ordinal) || used.Count != edgeCount)
      {
        result.Errors.Add(CadContourErrorCodes.MultipleCycles);
        result.ClosedContourOk = false;
        return result;
      }

      result.ClosedContourOk = true;
      return result;
    }

    /// <summary>Добавляет ребро графа (неориентированное) к списку смежных точек.</summary>
    /// <param name="adjacency">Смежность по именам точек.</param>
    /// <param name="from">Точка-источник ребра.</param>
    /// <param name="to">Точка-приёмник ребра.</param>
    private static void AddEdge(Dictionary<string, List<string>> adjacency, string from, string to)
    {
      List<string> list;
      if (!adjacency.TryGetValue(from, out list))
      {
        list = new List<string>();
        adjacency[from] = list;
      }

      list.Add(to);
    }

    /// <summary>Увеличивает степень точки на единицу (точка вне словаря считается нулевой).</summary>
    /// <param name="degree">Степени точек.</param>
    /// <param name="pointRef">Имя точки.</param>
    private static void IncrementDegree(Dictionary<string, int> degree, string pointRef)
    {
      int value;
      degree.TryGetValue(pointRef, out value);
      degree[pointRef] = value + 1;
    }

    /// <summary>Ключ неориентированного ребра (для учёта использованных рёбер при обходе).</summary>
    /// <param name="a">Имя первой точки ребра.</param>
    /// <param name="b">Имя второй точки ребра.</param>
    /// <returns>Строка-ключ ребра.</returns>
    private static string EdgeKey(string a, string b)
    {
      return string.CompareOrdinal(a, b) <= 0 ? a + "\u0001" + b : b + "\u0001" + a;
    }
  }
}