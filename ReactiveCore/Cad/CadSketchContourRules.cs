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

    /// <summary>
    /// Контуров несколько или есть ветвление — выдавливание/вырез невозможно.
    /// ⚠ Случай 155: код оставлен для совместимости старых отчётов <c>replay_results.jsonl</c>,
    /// но проверкой контура больше не выдаётся — несколько замкнутых контуров (отверстие
    /// внутри внешнего контура) валидны.
    /// </summary>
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
    /// Чистая проверка контракта замкнутости эскиза (§3.3): каждый связный компонент
    /// графа точек и сегментов обязан быть замкнутым циклом (все точки компоненты чётной
    /// степени, обход рёбер возвращается в точку старта). Без COM — линкуется в тестовый
    /// проект <c>tests\Velum.ReactiveCore.Tests.csproj</c>.
    /// </summary>
    /// <remarks>
    /// Проверяется ДО выдавливания/выреза: разомкнутый контур — ошибка этапа с кодом,
    /// а не молчаливый пропуск. Совпадения в MVP неявные (общие <c>ref</c> точек),
    /// поэтому отдельный обход ограничений не нужен — достаточно графа сегментов.
    /// <para>
    /// Дуга участвует в графе как ребро (её концы — точки), а центр — служебная точка и
    /// в графе не участвует. Окружность замкнута сама по себе и рёбер не даёт — считается
    /// отдельным контуром.
    /// </para>
    /// <para>
    /// ⚠ Случай 155: несколько контуров <b>не</b> ошибка. Эскиз выреза — это «внешний
    /// контур + отверстия», и прежний контракт «единственный связный цикл» отвергал
    /// любой эскиз с отверстием (<see cref="CadContourErrorCodes.MultipleCycles"/> →
    /// реплей обрывался с <c>invalid_contour</c>, отверстия не строились). Проверка
    /// ведётся по компонентам связности: ошибкой является разомкнутый компонент, а не
    /// их количество. Вложенность (отверстие внутри контура против разнесённых тел)
    /// по графу неразличима — её определяет решатель SolidWorks при выдавливании.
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

      // Эскиз выреза (отверстие) состоит из ЗАМКНУТЫХ контуров: внешняя граница +
      // одно или несколько отверстий. Поэтому несколько связных компонентов графа
      // — норма, а не ошибка; ошибкой является разомкнутый (не замкнутый циклом)
      // компонент. Разбор по компонентам связности заменяет прежний степенный анализ:
      // «точка степени ≠ 2» в замкнутом компоненте невозможна.
      if (edgeCount == 0 && circleCount == 0)
      {
        result.Errors.Add(CadContourErrorCodes.NotClosed);
        result.ClosedContourOk = false;
        return result;
      }

      int lineCycles = 0;
      var visited = new HashSet<string>(StringComparer.Ordinal);
      var usedEdges = new HashSet<string>(StringComparer.Ordinal);

      foreach (string seed in points)
      {
        if (centerPoints.Contains(seed) || visited.Contains(seed))
          continue;

        // Компонент связности: обход от точки; замкнутость — возврат в точку старта
        // при исчерпании рёбер компонента.
        var componentEdges = new HashSet<string>(StringComparer.Ordinal);
        var pending = new List<string>();
        pending.Add(seed);
        visited.Add(seed);

        while (pending.Count > 0)
        {
          string node = pending[pending.Count - 1];
          pending.RemoveAt(pending.Count - 1);

          List<string> neighbours;
          if (!adjacency.TryGetValue(node, out neighbours))
            continue;

          foreach (string neighbour in neighbours)
          {
            if (usedEdges.Contains(EdgeKey(node, neighbour)))
              continue;

            usedEdges.Add(EdgeKey(node, neighbour));
            componentEdges.Add(EdgeKey(node, neighbour));

            if (!visited.Contains(neighbour))
            {
              visited.Add(neighbour);
              pending.Add(neighbour);
            }
          }
        }

        bool closed = IsComponentClosed(adjacency, componentEdges, seed);
        if (!closed)
          result.Errors.Add(CadContourErrorCodes.NotClosed);
        else
          lineCycles++;
      }

      // Окружности — самостоятельные замкнутые контуры (рёбер в графе не дают).
      lineCycles += circleCount;

      if (result.Errors.Count > 0)
      {
        result.ClosedContourOk = false;
        return result;
      }

      if (lineCycles == 0)
      {
        result.Errors.Add(CadContourErrorCodes.NotClosed);
        result.ClosedContourOk = false;
        return result;
      }

      // Внешний контур + отверстия (окружности и/или второй линейный контур внутри) —
      // валидный эскиз выреза. При нескольких линейных контурах без окружностей
      // различить «отверстие» и «две разнесённые детали» по графу невозможно —
      // считаем допустимым (SolidWorks сам определит вложенность при выдавливании).
      result.ClosedContourOk = true;
      return result;
    }

    /// <summary>
    /// Замкнут ли компонент связности: каждая точка компонента имеет чётную степень
    /// и обход рёбер возвращается в точку старта, исчерпав все рёбра компонента.
    /// </summary>
    /// <param name="adjacency">Смежность графа всего эскиза.</param>
    /// <param name="componentEdges">Рёбра компонента (ключи <see cref="EdgeKey"/>).</param>
    /// <param name="start">Точка-начало обхода.</param>
    /// <returns><c>true</c>, если компонент образует замкнутый цикл.</returns>
    private static bool IsComponentClosed(
        Dictionary<string, List<string>> adjacency,
        HashSet<string> componentEdges,
        string start)
    {
      if (componentEdges.Count == 0)
        return false;

      var degree = new Dictionary<string, int>(StringComparer.Ordinal);
      foreach (string edge in componentEdges)
      {
        string[] parts = edge.Split('\u0001');
        if (parts.Length != 2)
          return false;

        IncrementDegree(degree, parts[0]);
        IncrementDegree(degree, parts[1]);
      }

      foreach (KeyValuePair<string, int> pair in degree)
      {
        if (pair.Value % 2 != 0)
          return false;
      }

      var used = new HashSet<string>(StringComparer.Ordinal);
      string current = start;
      string previous = null;
      int guard = 0;

      while (guard++ <= componentEdges.Count + 1)
      {
        List<string> neighbours;
        if (!adjacency.TryGetValue(current, out neighbours))
          break;

        string next = null;
        foreach (string candidate in neighbours)
        {
          if (!componentEdges.Contains(EdgeKey(current, candidate)))
            continue;

          if (string.Equals(candidate, previous, StringComparison.Ordinal)
              && used.Contains(EdgeKey(previous, current)))
            continue;

          next = candidate;
          break;
        }

        if (next == null)
          break;

        used.Add(EdgeKey(current, next));
        previous = current;
        current = next;

        if (string.Equals(current, start, StringComparison.Ordinal))
          break;
      }

      return string.Equals(current, start, StringComparison.Ordinal)
          && used.Count == componentEdges.Count;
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