using Velum.ReactiveCore.Export;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регрессия «при экспорте DXF у детали создаётся граничная рамка» (Случай 80).
  /// Ремонт ссылок габарита перед экспортом разрешён только листовой детали
  /// с развёрткой; нелистовой детали он создавал бы фичу «Граничная рамка».
  /// </summary>
  public class VelumDxfBlankSizeEnsureRulesTests
  {
    [Fact]
    public void SheetMetalWithFlatPattern_EnsuresLinks()
    {
      Assert.True(VelumDxfBlankSizeEnsureRules.ShouldEnsureLinks(
          isSheetMetalPart: true, hasFlatPattern: true));
    }

    [Fact]
    public void SheetMetalWithoutFlatPattern_Skips()
    {
      Assert.False(VelumDxfBlankSizeEnsureRules.ShouldEnsureLinks(
          isSheetMetalPart: true, hasFlatPattern: false));
    }

    [Fact]
    public void SolidPartWithSketch_Skips()
    {
      // Нелистовая деталь: TryEnsure создал бы «Граничную рамку» — не вызываем.
      Assert.False(VelumDxfBlankSizeEnsureRules.ShouldEnsureLinks(
          isSheetMetalPart: false, hasFlatPattern: false));
    }

    [Fact]
    public void SolidPartWithFlatPatternFeature_Skips()
    {
      // Признак развёртки без листового металла не делает деталь листовой.
      Assert.False(VelumDxfBlankSizeEnsureRules.ShouldEnsureLinks(
          isSheetMetalPart: false, hasFlatPattern: true));
    }
  }
}
