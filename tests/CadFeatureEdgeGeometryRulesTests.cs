using System.Collections.Generic;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регрессионные тесты восстановления кромки скругления/фаски по геометрии фичи
  /// без отката модели (случай 157): <c>AccessSelections</c> валил SolidWorks кодом
  /// <c>0xC0000374</c>, поэтому кромка восстанавливается по пересечению плоскостей
  /// затронутых граней и вершинам рёбер граней фичи.
  /// </summary>
  public class CadFeatureEdgeGeometryRulesTests
  {
    /// <summary>
    /// Случай 157: пластина вдоль X (0…50 мм), кромка между верхней гранью z=10 и боковой
    /// y=0. Восстановленная кромка должна совпасть с исходной кромкой пластины.
    /// </summary>
    [Fact]
    public void TryResolveEdgeEndsMm_ReconstructsEdgeBetweenTwoPlanes()
    {
      var planes = new List<double[]>
      {
        new[] { 0d, 0d, 1d, 0d, 0d, 10d },   // верхняя грань z=10
        new[] { 0d, 1d, 0d, 0d, 0d, 0d }     // боковая грань y=0
      };

      var vertices = new List<double[]>
      {
        new[] { 0d, 0d, 10d },
        new[] { 50d, 0d, 10d }
      };

      double[] coords;
      Assert.True(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, vertices, out coords));
      Assert.NotNull(coords);
      Assert.Equal(6, coords.Length);

      var ends = new[]
      {
        new[] { coords[0], coords[1], coords[2] },
        new[] { coords[3], coords[4], coords[5] }
      };

      Assert.Contains(ends, e => e[0] == 0d && e[1] == 0d && e[2] == 10d);
      Assert.Contains(ends, e => e[0] == 50d && e[1] == 0d && e[2] == 10d);
    }

    /// <summary>
    /// Случай 157: порядок вершин не важен — концы кромки находятся как крайние проекции
    /// всех вершин на линию пересечения плоскостей.
    /// </summary>
    [Fact]
    public void TryResolveEdgeEndsMm_VertexOrderDoesNotMatter()
    {
      var planes = new List<double[]>
      {
        new[] { 0d, 0d, 1d, 0d, 0d, 10d },
        new[] { 0d, 1d, 0d, 0d, 0d, 0d }
      };

      var ordered = new List<double[]>
      {
        new[] { 0d, 0d, 10d },
        new[] { 25d, 0d, 10d },
        new[] { 50d, 0d, 10d }
      };

      var reversed = new List<double[]>
      {
        new[] { 50d, 0d, 10d },
        new[] { 25d, 0d, 10d },
        new[] { 0d, 0d, 10d }
      };

      double[] a;
      double[] b;
      Assert.True(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, ordered, out a));
      Assert.True(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, reversed, out b));

      for (int i = 0; i < a.Length; i++)
        Assert.Equal(a[i], b[i]);
    }

    /// <summary>Параллельные плоскости не образуют прямую — кромка не восстанавливается.</summary>
    [Fact]
    public void TryResolveEdgeEndsMm_ParallelPlanes_ReturnsFalse()
    {
      var planes = new List<double[]>
      {
        new[] { 0d, 0d, 1d, 0d, 0d, 10d },
        new[] { 0d, 0d, 1d, 0d, 0d, 20d }
      };

      var vertices = new List<double[]> { new[] { 0d, 0d, 10d }, new[] { 50d, 0d, 10d } };

      double[] coords;
      Assert.False(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, vertices, out coords));
      Assert.Null(coords);
    }

    /// <summary>Нет вершин рёбер граней фичи — кромку не на чем ограничить.</summary>
    [Fact]
    public void TryResolveEdgeEndsMm_NoVertices_ReturnsFalse()
    {
      var planes = new List<double[]>
      {
        new[] { 0d, 0d, 1d, 0d, 0d, 10d },
        new[] { 0d, 1d, 0d, 0d, 0d, 0d }
      };

      double[] coords;
      Assert.False(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, new List<double[]>(), out coords));
      Assert.False(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, null, out coords));
      Assert.False(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(null, new List<double[]>(), out coords));
    }

    /// <summary>Кромка короче минимальной длины — считаем шумом геометрии.</summary>
    [Fact]
    public void TryResolveEdgeEndsMm_TooShortEdge_ReturnsFalse()
    {
      var planes = new List<double[]>
      {
        new[] { 0d, 0d, 1d, 0d, 0d, 10d },
        new[] { 0d, 1d, 0d, 0d, 0d, 0d }
      };

      var vertices = new List<double[]>
      {
        new[] { 0d, 0d, 10d },
        new[] { 0.01d, 0d, 10d }
      };

      double[] coords;
      Assert.False(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, vertices, out coords));
    }

    /// <summary>
    /// Случай 157: плоскости не через начало координат — точка прямой выбирается
    /// ближайшей к началу координат, но концы кромки от этого не зависят.
    /// </summary>
    [Fact]
    public void TryResolveEdgeEndsMm_PlanesAwayFromOrigin_ReturnsSameEdge()
    {
      var planes = new List<double[]>
      {
        new[] { 0d, 0d, 1d, 100d, 0d, 10d },
        new[] { 0d, 1d, 0d, -100d, 0d, 0d }
      };

      var vertices = new List<double[]>
      {
        new[] { 100d, 0d, 10d },
        new[] { 150d, 0d, 10d }
      };

      double[] coords;
      Assert.True(CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, vertices, out coords));

      var ends = new[]
      {
        new[] { coords[0], coords[1], coords[2] },
        new[] { coords[3], coords[4], coords[5] }
      };

      Assert.Contains(ends, e => e[0] == 100d && e[1] == 0d && e[2] == 10d);
      Assert.Contains(ends, e => e[0] == 150d && e[1] == 0d && e[2] == 10d);
    }
  }
}
