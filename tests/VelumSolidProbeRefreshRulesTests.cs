using Velum.SolidHomeostasis;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс-тесты случая 82 (CB3): метрика <c>Velum.Solid.BlankSize.LinksOk</c>
  /// залипала при правке свойств Толщина/Ширина/Длина, потому что категория
  /// <see cref="VelumSolidProbeCategory.BlankSize"/> не попадала в пересбор при
  /// переходе saveFlag (правка свойств не меняет UpdateStamp).
  /// </summary>
  public class VelumSolidProbeRefreshRulesTests
  {
    [Fact]
    public void SaveFlagTransition_PartTarget_IncludesBlankSize()
    {
      VelumSolidProbeCategory c =
          VelumSolidProbeRefreshRules.ResolveCategoriesForSaveFlagTransition(
              isDrawingDocument: false,
              hasPartLevelProbeTarget: true);

      Assert.True((c & VelumSolidProbeCategory.BlankSize) != 0);
      Assert.True((c & VelumSolidProbeCategory.Document) != 0);
      Assert.True((c & VelumSolidProbeCategory.PartMaterial) != 0);
      Assert.True((c & VelumSolidProbeCategory.ExportDocumentation) != 0);
    }

    [Fact]
    public void SaveFlagTransition_Drawing_IncludesBlankSizeWithoutPartMaterial()
    {
      VelumSolidProbeCategory c =
          VelumSolidProbeRefreshRules.ResolveCategoriesForSaveFlagTransition(
              isDrawingDocument: true,
              hasPartLevelProbeTarget: false);

      Assert.True((c & VelumSolidProbeCategory.BlankSize) != 0);
      Assert.True((c & VelumSolidProbeCategory.Document) != 0);
      Assert.True((c & VelumSolidProbeCategory.ExportDocumentation) != 0);
      Assert.False((c & VelumSolidProbeCategory.PartMaterial) != 0);
    }

    [Fact]
    public void SaveFlagTransition_AssemblyWithoutPartTarget_IncludesBlankSize()
    {
      // Сборка без edit-target: габарит (Высота/Ширина/Длина) опрашивается на самом
      // документе сборки — категория обязана пересобираться и здесь.
      VelumSolidProbeCategory c =
          VelumSolidProbeRefreshRules.ResolveCategoriesForSaveFlagTransition(
              isDrawingDocument: false,
              hasPartLevelProbeTarget: false);

      Assert.True((c & VelumSolidProbeCategory.BlankSize) != 0);
      Assert.True((c & VelumSolidProbeCategory.Document) != 0);
      Assert.False((c & VelumSolidProbeCategory.PartMaterial) != 0);
      Assert.False((c & VelumSolidProbeCategory.ExportDocumentation) != 0);
    }
  }
}
