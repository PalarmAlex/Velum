using Velum.SolidHomeostasis;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс-тесты случая 85 (CB3): после перевода габарита в отдельную категорию
  /// <see cref="VelumSolidProbeCategory.BlankSize"/> (коммит <c>b601909</c>) и добавления
  /// пересбора <c>BlankSize</c> на чертеже (случай 82, коммит <c>95e550b</c>) проба габарита
  /// проходила гейт контекста на чертеже (<c>IsProbeAllowedInContext==true</c>), но не опрашивалась
  /// (<c>TrySampleSingleProbe</c> для чертежа не возвращает значения). В
  /// <c>TryEvaluateParamFromSnapshot</c> рос <c>influencingCount</c> без <c>presentCount</c> →
  /// <c>snapshotCompleteForParam=false</c> → release блокировался и «Плохо» залипало после
  /// экспорта PDF. Эвристика E132: гейт применимости и опрашиваемость обязаны совпадать.
  /// </summary>
  public class VelumSolidProbeContextGateRulesTests
  {
    // Контекст «чертёж»: активный документ есть, это чертёж, без детали-цели.
    private const bool HasDoc = true;
    private const bool Drawing = true;
    private const bool NotPart = false;
    private const bool NotAssembly = false;
    private const bool NoPartTarget = false;

    [Fact]
    public void BlankSize_OnDrawing_NotAllowed()
    {
      // Ключ регресса: на чертеже габарит неприменим → не должен засчитываться влияющим.
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.BlankSize,
          hasActiveDocument: HasDoc,
          isDrawingDocument: Drawing,
          isPartDocument: NotPart,
          isAssemblyDocument: NotAssembly,
          hasPartLevelProbeTarget: NoPartTarget,
          isPdfProbeKey: false,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      Assert.False(allowed);
    }

    [Fact]
    public void BlankSize_OnPart_IsAllowed()
    {
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.BlankSize,
          hasActiveDocument: HasDoc,
          isDrawingDocument: false,
          isPartDocument: true,
          isAssemblyDocument: false,
          hasPartLevelProbeTarget: true,
          isPdfProbeKey: false,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      Assert.True(allowed);
    }

    [Fact]
    public void BlankSize_OnAssemblyWithoutPartTarget_IsAllowed()
    {
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.BlankSize,
          hasActiveDocument: HasDoc,
          isDrawingDocument: false,
          isPartDocument: false,
          isAssemblyDocument: true,
          hasPartLevelProbeTarget: false,
          isPdfProbeKey: false,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      Assert.True(allowed);
    }

    [Fact]
    public void PdfProbe_OnDrawing_IsAllowed()
    {
      // PDF-проба на чертеже легитимна (её опрашивает TrySampleSingleProbe для чертежа).
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.ExportDocumentation,
          hasActiveDocument: HasDoc,
          isDrawingDocument: Drawing,
          isPartDocument: NotPart,
          isAssemblyDocument: NotAssembly,
          hasPartLevelProbeTarget: NoPartTarget,
          isPdfProbeKey: true,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      Assert.True(allowed);
    }

    [Fact]
    public void DxfProbe_OnDrawing_NotAllowed()
    {
      // DXF-проба на чертеже не опрашивается → не должна проходить гейт (симметрия E132).
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.ExportDocumentation,
          hasActiveDocument: HasDoc,
          isDrawingDocument: Drawing,
          isPartDocument: NotPart,
          isAssemblyDocument: NotAssembly,
          hasPartLevelProbeTarget: NoPartTarget,
          isPdfProbeKey: false,
          isDxfProbeKey: true,
          isDrawingPathProbeKey: false);

      Assert.False(allowed);
    }

    [Fact]
    public void DrawingPathProbe_OnAssemblyWithoutPartTarget_NotAllowed()
    {
      // Случай 78: «Путь pdf» на сборке без edit-target не опрашивается → не влияющая.
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.ExportDocumentation,
          hasActiveDocument: HasDoc,
          isDrawingDocument: false,
          isPartDocument: false,
          isAssemblyDocument: true,
          hasPartLevelProbeTarget: false,
          isPdfProbeKey: true,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: true);

      Assert.False(allowed);
    }

    [Fact]
    public void PartMaterial_OnDrawing_NotAllowed()
    {
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.PartMaterial,
          hasActiveDocument: HasDoc,
          isDrawingDocument: Drawing,
          isPartDocument: NotPart,
          isAssemblyDocument: NotAssembly,
          hasPartLevelProbeTarget: NoPartTarget,
          isPdfProbeKey: false,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      Assert.False(allowed);
    }

    [Fact]
    public void PrintList_OnAssembly_IsAllowed_ButNotOnDrawing()
    {
      bool onAssembly = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.AssemblyPrintList,
          hasActiveDocument: HasDoc,
          isDrawingDocument: false,
          isPartDocument: false,
          isAssemblyDocument: true,
          hasPartLevelProbeTarget: false,
          isPdfProbeKey: false,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      bool onDrawing = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.AssemblyPrintList,
          hasActiveDocument: HasDoc,
          isDrawingDocument: Drawing,
          isPartDocument: NotPart,
          isAssemblyDocument: NotAssembly,
          hasPartLevelProbeTarget: NoPartTarget,
          isPdfProbeKey: false,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      Assert.True(onAssembly);
      Assert.False(onDrawing);
    }

    [Fact]
    public void HostGlobal_IsAllowed_WithoutActiveDocument()
    {
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.HostGlobal,
          hasActiveDocument: false,
          isDrawingDocument: false,
          isPartDocument: false,
          isAssemblyDocument: false,
          hasPartLevelProbeTarget: false,
          isPdfProbeKey: false,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      Assert.True(allowed);
    }

    [Fact]
    public void NonHostGlobal_IsNotAllowed_WithoutActiveDocument()
    {
      bool allowed = VelumSolidProbeContextGateRules.IsProbeAllowedOnDocument(
          VelumSolidProbeCategory.BlankSize,
          hasActiveDocument: false,
          isDrawingDocument: false,
          isPartDocument: true,
          isAssemblyDocument: false,
          hasPartLevelProbeTarget: true,
          isPdfProbeKey: false,
          isDxfProbeKey: false,
          isDrawingPathProbeKey: false);

      Assert.False(allowed);
    }
  }
}
