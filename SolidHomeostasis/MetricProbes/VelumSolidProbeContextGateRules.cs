namespace Velum.SolidHomeostasis
{
  /// <summary>
  /// Чистое ядро гейта контекста проб (без COM, Xarial и WinForms). Линкуется в тестовый проект
  /// <c>tests\Velum.ReactiveCore.Tests.csproj</c> вместе с <see cref="VelumSolidProbeCategory"/>.
  /// Определяет, считается ли проба категории влияющей на параметр в текущем типе документа SW.
  /// Ключевая инвариантность (эвристика E132, случай 78/85 CB3): множество проб, признанных
  /// влияющими этим гейтом, обязано совпадать с множеством реально опрашиваемых
  /// (<c>TrySampleSingleProbe</c>). Если проба проходит гейт, но не опрашивается, она засчитывается
  /// в <c>influencingCount</c> и отсутствует в снимке → <c>snapshotCompleteForParam=false</c> →
  /// release параметра блокируется навсегда и состояние «Плохо» залипает.
  /// </summary>
  internal static class VelumSolidProbeContextGateRules
  {
    /// <summary>
    /// Учитывать ли пробу при давлении/release в текущем контексте SW.
    /// Флаги документного контекста и принадлежности ключа export-пробам вычисляет вызывающий код.
    /// </summary>
    /// <param name="category">Категория пробы (<see cref="VelumSolidProbeCategory"/>).</param>
    /// <param name="hasActiveDocument">В SW открыт активный документ.</param>
    /// <param name="isDrawingDocument">Активный документ — чертёж.</param>
    /// <param name="isPartDocument">Активный документ — деталь.</param>
    /// <param name="isAssemblyDocument">Активный документ — сборка.</param>
    /// <param name="hasPartLevelProbeTarget">Есть деталь-цель опроса (деталь или edit-in-context сборки).</param>
    /// <param name="isPdfProbeKey">Ключ — PDF-проба экспортной документации.</param>
    /// <param name="isDxfProbeKey">Ключ — DXF-проба экспортной документации.</param>
    /// <param name="isDrawingPathProbeKey">Ключ — проба «Путь pdf» (<c>PdfDrawingPathAvailable</c>).</param>
    /// <returns>true, если проба влияющая в этом контексте (и, значит, обязана опрашиваться).</returns>
    internal static bool IsProbeAllowedOnDocument(
        VelumSolidProbeCategory category,
        bool hasActiveDocument,
        bool isDrawingDocument,
        bool isPartDocument,
        bool isAssemblyDocument,
        bool hasPartLevelProbeTarget,
        bool isPdfProbeKey,
        bool isDxfProbeKey,
        bool isDrawingPathProbeKey)
    {
      if (category == VelumSolidProbeCategory.HostGlobal)
        return true;

      // Без активного документа SW допустимы только host-global пробы (реестр и т.п.).
      if (!hasActiveDocument)
        return false;

      // Пробы *.flist — только для активной сборки; на чертеже/детали не опрашиваются,
      // и оркестратор отпускает P10 (FLIST — единственный влияющий на P10 в этом контексте).
      if (category == VelumSolidProbeCategory.AssemblyPrintList)
        return isAssemblyDocument;

      if (isDrawingDocument)
      {
        if (category == VelumSolidProbeCategory.PartMaterial)
          return false;

        // Габарита заготовки на чертеже нет: VelumSolidProbeCategoryPolicy не включает BlankSize
        // для чертежа, и TrySampleSingleProbe для IXDrawing не возвращает по ней значения.
        // Без отсечки проба проходила бы гейт, засчитывалась влияющей, но отсутствовала в снимке
        // → snapshotCompleteForParam=false → release блокировался и «Плохо» залипало после
        // экспорта PDF (случай 85, CB3; E132).
        if (category == VelumSolidProbeCategory.BlankSize)
          return false;

        if (category == VelumSolidProbeCategory.ExportDocumentation)
          return isPdfProbeKey;

        return true;
      }

      if (category == VelumSolidProbeCategory.PartMaterial)
        return hasPartLevelProbeTarget;

      // Габарит заготовки — на детали (свой конфигурации) и на сборке (свой document CPM);
      // при edit-in-context сборки опрашивается редактируемая деталь. На чертеже габарита нет.
      if (category == VelumSolidProbeCategory.BlankSize)
        return isPartDocument || isAssemblyDocument;

      if (category == VelumSolidProbeCategory.ExportDocumentation)
      {
        // Путь чертежа — и на детали/сборке (свойство источника), и при edit-target.
        if (isDrawingPathProbeKey)
        {
          // На сборке без edit-target проба не может быть опросена (нет модели-источника) —
          // не считаем влияющей, иначе release P10 блокируется из-за snapshotCompleteForParam=false.
          if (isAssemblyDocument && !hasPartLevelProbeTarget)
            return false;

          return isPartDocument || isAssemblyDocument || hasPartLevelProbeTarget;
        }

        if (!hasPartLevelProbeTarget)
          return false;

        return isDxfProbeKey;
      }

      return true;
    }
  }
}
