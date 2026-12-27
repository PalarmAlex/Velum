using System;
using System.Collections.Generic;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Геометрические правила восстановления исходной кромки скругления/фаски без отката
  /// модели (случай 157): исходная кромка — линия пересечения двух плоских граней,
  /// затронутых фичей, а её концы — крайние проекции вершин рёбер граней фичи на эту линию.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Зачем: <c>AccessSelections</c> у <c>ISimpleFilletFeatureData2</c>/<c>IChamferFeatureData2</c>
  /// откатывает модель к состоянию «до фичи» (на экране «распрямляются» скругления и фаски),
  /// и на SW 2019 чтение <c>IGetEdges</c> после этого отката валит SolidWorks кодом
  /// <c>0xC0000374</c> (повреждение кучи). Без отката <c>IGetEdges(i)</c> возвращает
  /// <c>null</c>, поэтому кромку восстанавливаем по геометрии.
  /// </para>
  /// <para>
  /// Класс без зависимостей от COM/SolidWorks — линкуется в тестовый проект.
  /// </para>
  /// </remarks>
  internal static class CadFeatureEdgeGeometryRules
  {
    /// <summary>
    /// Минимальная длина восстановленной кромки, мм: короче — считаем шумом геометрии.
    /// </summary>
    internal const double MinEdgeLengthMm = 0.05;

    /// <summary>Допуск параллельности нормалей плоскостей (модуль векторного произведения).</summary>
    private const double ParallelTolerance = 1e-6;

    /// <summary>
    /// Восстанавливает концы исходной кромки, мм (<c>[x1, y1, z1, x2, y2, z2]</c>),
    /// по плоскостям затронутых граней и вершинам рёбер граней фичи.
    /// </summary>
    /// <param name="planeParamsMm">
    /// Параметры плоскостей (<c>[nx, ny, nz, px, py, pz]</c>, точка — мм).
    /// </param>
    /// <param name="verticesMm">Вершины рёбер граней фичи (<c>[x, y, z]</c>, мм).</param>
    /// <param name="coords">Концы кромки, мм.</param>
    /// <returns><c>true</c>, если кромка восстановлена.</returns>
    internal static bool TryResolveEdgeEndsMm(
        IList<double[]> planeParamsMm,
        IList<double[]> verticesMm,
        out double[] coords)
    {
      coords = null;
      if (planeParamsMm == null || verticesMm == null || verticesMm.Count == 0)
        return false;

      double[] point;
      double[] direction;
      if (!TryFindIntersectionLine(planeParamsMm, out point, out direction))
        return false;

      double min = double.MaxValue;
      double max = double.MinValue;
      foreach (double[] vertex in verticesMm)
      {
        if (vertex == null || vertex.Length < 3)
          continue;

        double t = (vertex[0] - point[0]) * direction[0]
            + (vertex[1] - point[1]) * direction[1]
            + (vertex[2] - point[2]) * direction[2];

        if (t < min) min = t;
        if (t > max) max = t;
      }

      if (min == double.MaxValue || max == double.MinValue)
        return false;

      if (max - min < MinEdgeLengthMm)
        return false;

      coords = new double[6];
      for (int i = 0; i < 3; i++)
      {
        coords[i] = point[i] + direction[i] * min;
        coords[i + 3] = point[i] + direction[i] * max;
      }

      return true;
    }

    /// <summary>
    /// Находит прямую пересечения первых двух непараллельных плоскостей:
    /// точка (ближайшая к началу координат) и единичное направление.
    /// </summary>
    /// <param name="planeParamsMm">Параметры плоскостей (<c>[nx, ny, nz, px, py, pz]</c>, мм).</param>
    /// <param name="point">Точка на прямой, мм.</param>
    /// <param name="direction">Единичное направление прямой.</param>
    /// <returns><c>true</c>, если прямая найдена.</returns>
    private static bool TryFindIntersectionLine(
        IList<double[]> planeParamsMm,
        out double[] point,
        out double[] direction)
    {
      point = null;
      direction = null;

      for (int i = 0; i < planeParamsMm.Count; i++)
      {
        double[] first = planeParamsMm[i];
        if (first == null || first.Length < 6)
          continue;

        double[] n1 = Normalize(first[0], first[1], first[2]);
        if (n1 == null)
          continue;

        for (int j = i + 1; j < planeParamsMm.Count; j++)
        {
          double[] second = planeParamsMm[j];
          if (second == null || second.Length < 6)
            continue;

          double[] n2 = Normalize(second[0], second[1], second[2]);
          if (n2 == null)
            continue;

          double[] cross = Cross(n1, n2);
          double length = Length(cross);
          if (length < ParallelTolerance)
            continue;

          double[] dir = new[] { cross[0] / length, cross[1] / length, cross[2] / length };

          // Точка на прямой: система n1·x = c1, n2·x = c2, dir·x = 0
          // (последнее уравнение — выбор ближайшей к началу координат точки прямой).
          double c1 = Dot(n1, first[3], first[4], first[5]);
          double c2 = Dot(n2, second[3], second[4], second[5]);

          double det = Determinant3(n1, n2, dir);
          if (Math.Abs(det) < 1e-12)
            continue;

          double[] p = SolveCramer(n1, n2, dir, c1, c2, 0d, det);
          if (p == null)
            continue;

          point = p;
          direction = dir;
          return true;
        }
      }

      return false;
    }

    /// <summary>Векторное произведение двух 3D-векторов.</summary>
    private static double[] Cross(double[] a, double[] b)
    {
      return new[]
      {
        a[1] * b[2] - a[2] * b[1],
        a[2] * b[0] - a[0] * b[2],
        a[0] * b[1] - a[1] * b[0]
      };
    }

    /// <summary>Скалярное произведение 3D-вектора на тройку координат.</summary>
    private static double Dot(double[] a, double x, double y, double z)
    {
      return a[0] * x + a[1] * y + a[2] * z;
    }

    /// <summary>Длина 3D-вектора.</summary>
    private static double Length(double[] a)
    {
      return Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
    }

    /// <summary>Нормализует 3D-вектор; <c>null</c> — если вектор нулевой.</summary>
    private static double[] Normalize(double x, double y, double z)
    {
      double length = Math.Sqrt(x * x + y * y + z * z);
      if (length < 1e-12)
        return null;

      return new[] { x / length, y / length, z / length };
    }

    /// <summary>Определитель матрицы 3×3 по трём строкам.</summary>
    private static double Determinant3(double[] r1, double[] r2, double[] r3)
    {
      return r1[0] * (r2[1] * r3[2] - r2[2] * r3[1])
          - r1[1] * (r2[0] * r3[2] - r2[2] * r3[0])
          + r1[2] * (r2[0] * r3[1] - r2[1] * r3[0]);
    }

    /// <summary>Решает систему из трёх линейных уравнений правилом Крамера.</summary>
    private static double[] SolveCramer(
        double[] r1,
        double[] r2,
        double[] r3,
        double b1,
        double b2,
        double b3,
        double det)
    {
      // Столбец 1 заменён на b.
      double dx = Determinant3(
          new[] { b1, r1[1], r1[2] },
          new[] { b2, r2[1], r2[2] },
          new[] { b3, r3[1], r3[2] });

      // Столбец 2 заменён на b.
      double dy = Determinant3(
          new[] { r1[0], b1, r1[2] },
          new[] { r2[0], b2, r2[2] },
          new[] { r3[0], b3, r3[2] });

      // Столбец 3 заменён на b.
      double dz = Determinant3(
          new[] { r1[0], r1[1], b1 },
          new[] { r2[0], r2[1], b2 },
          new[] { r3[0], r3[1], b3 });

      return new[] { dx / det, dy / det, dz / det };
    }
  }
}
