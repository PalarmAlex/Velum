namespace Velum.SolidHomeostasis
{
  /// <summary>
  /// Чистые правила планировщика пересбора снимка метрик (без COM и внешних зависимостей).
  /// Линкуется в тестовый проект <c>tests\Velum.ReactiveCore.Tests.csproj</c> вместе с
  /// <see cref="VelumSolidProbeCategory"/>.
  /// </summary>
  internal static class VelumSolidProbeRefreshRules
  {
    /// <summary>
    /// Категории проб для пересбора при переходе флага «требуется сохранение»
    /// (clean → dirty после правки и dirty → clean после Save). Правка пользовательских
    /// свойств (Толщина/Ширина/Длина) не меняет UpdateStamp, поэтому без
    /// <see cref="VelumSolidProbeCategory.BlankSize"/> в этом наборе метрика
    /// <c>Velum.Solid.BlankSize.LinksOk</c> залипала до смены документа (случай 82, CB3).
    /// </summary>
    /// <param name="isDrawingDocument">Активный документ — чертёж.</param>
    /// <param name="hasPartLevelProbeTarget">Есть деталь-цель опроса (деталь или edit-in-context сборки).</param>
    /// <returns>Категории, которые нужно опросить на этом такте.</returns>
    internal static VelumSolidProbeCategory ResolveCategoriesForSaveFlagTransition(
        bool isDrawingDocument,
        bool hasPartLevelProbeTarget)
    {
      VelumSolidProbeCategory categories =
          VelumSolidProbeCategory.Document |
          VelumSolidProbeCategory.BlankSize;

      if (isDrawingDocument)
        categories |= VelumSolidProbeCategory.ExportDocumentation;
      else if (hasPartLevelProbeTarget)
        categories |= VelumSolidProbeCategory.PartMaterial |
                      VelumSolidProbeCategory.ExportDocumentation;

      return categories;
    }
  }
}
