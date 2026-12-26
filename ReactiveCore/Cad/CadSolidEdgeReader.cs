using SolidWorks.Interop.sldworks;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Чтение геометрии SolidWorks для CadOps-канала (случай 148): концы кромки тела
  /// (<c>IEdge</c>) и координаты вершины (<c>IVertex</c>) в мм.
  /// </summary>
  /// <remarks>
  /// COM-объекты SolidWorks потокобезопасны только в UI-потоке SolidWorks — методы
  /// вызываются из тех же потоков, что и остальной CadOps-код (<see cref="CadSessionCapture"/>,
  /// <see cref="CadReplayEngine"/>).
  /// </remarks>
  internal static class CadSolidEdgeReader
  {
    /// <summary>
    /// Читает концы кромки SolidWorks в мм: <c>GetStartVertex()</c>/<c>GetEndVertex()</c>
    /// → <c>Vertex.GetPoint()</c> (метрические координаты модели).
    /// </summary>
    /// <param name="edge">Кромка тела (<c>IEdge</c>).</param>
    /// <param name="coords">Концы кромки, мм: <c>[x1, y1, z1, x2, y2, z2]</c>.</param>
    /// <returns><c>true</c>, если концы прочитаны.</returns>
    internal static bool TryGetEdgeEndsMm(Edge edge, out double[] coords)
    {
      coords = null;
      if (edge == null)
        return false;

      double[] start;
      double[] end;
      if (!TryGetVertexMm(edge.GetStartVertex() as Vertex, out start)
          || !TryGetVertexMm(edge.GetEndVertex() as Vertex, out end))
        return false;

      // TryGetVertexMm уже возвращает миллиметры — повторное умножение на 1000
      // давало координаты кромки в 1000 раз больше (случай 149: токен
      // edge:0,0,10000;120000,0,10000 вместо edge:0,0,10;120,0,10, кромка не
      // находилась при реплее, и размер point_edge_distance не ставился).
      coords = new double[6];
      for (int i = 0; i < 3; i++)
      {
        coords[i] = start[i];
        coords[i + 3] = end[i];
      }

      return true;
    }

    /// <summary>
    /// Читает координаты вершины SolidWorks в мм (<c>Vertex.GetPoint()</c> — метры, 3 значения).
    /// </summary>
    /// <param name="vertex">Вершина тела (<c>IVertex</c>).</param>
    /// <param name="coords">Координаты, мм (<c>[x, y, z]</c>).</param>
    /// <returns><c>true</c>, если координаты прочитаны.</returns>
    internal static bool TryGetVertexMm(Vertex vertex, out double[] coords)
    {
      coords = null;
      if (vertex == null)
        return false;

      object raw = vertex.GetPoint();
      double[] values = raw as double[];
      if (values == null || values.Length < 3)
        return false;

      coords = new double[3];
      for (int i = 0; i < 3; i++)
        coords[i] = values[i] * 1000d;

      return true;
    }
  }
}