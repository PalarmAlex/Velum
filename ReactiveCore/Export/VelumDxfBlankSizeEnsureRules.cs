namespace Velum.ReactiveCore.Export
{
  /// <summary>
  /// Чистые (без COM / SolidWorks) правила подготовки ссылок габарита заготовки
  /// перед экспортом DXF. Линкуется в тестовый проект
  /// <c>tests\Velum.ReactiveCore.Tests.csproj</c>.
  /// <para>
  /// Случай 80: <c>VelumDxfExportService.TryExport</c> безусловно вызывал
  /// <c>VelumBlankSizePropertyLinksService.TryEnsure(modelDoc, "repair", …)</c>.
  /// После того как TryEnsure научился считать габарит нелистовых деталей через
  /// штатную фичу «Граничная рамка», любой экспорт DXF оставлял в детали эту
  /// рамку. Ремонт ссылок при экспорте нужен только листовой детали
  /// (список раскроя); у нелистовой габарит считается отдельной командой.
  /// </para>
  /// </summary>
  internal static class VelumDxfBlankSizeEnsureRules
  {
    /// <summary>
    /// Нужно ли перед экспортом DXF чинить живые ссылки габарита заготовки.
    /// <para>
    /// Только листовая деталь с развёрткой: у нелистовой детали
    /// <c>TryEnsure</c> создаёт штатную фичу «Граничная рамка», и она
    /// остаётся в модели после экспорта (баг «рамка при экспорте DXF»).
    /// </para>
    /// </summary>
    /// <param name="isSheetMetalPart">Деталь является листовым металлом.</param>
    /// <param name="hasFlatPattern">В детали найдена фича развёртки.</param>
    /// <returns><c>true</c>, если ссылки нужно чинить перед экспортом.</returns>
    internal static bool ShouldEnsureLinks(bool isSheetMetalPart, bool hasFlatPattern)
    {
      return isSheetMetalPart && hasFlatPattern;
    }
  }
}
