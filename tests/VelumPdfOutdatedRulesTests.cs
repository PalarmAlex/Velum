using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регрессия ложного устаревания PDF.
  /// <list type="bullet">
  /// <item>Баг 1: активация другого листа многостраничного чертежа не должна зажигать PDF
  /// (дискриминатор «смена листа vs правка текущего листа»).</item>
  /// <item>Баг 2: regen-всплеск <c>ModelGeometryStamp</c> (пакетный DXF/работа со сборкой)
  /// при актуальном DXF-штампе и без висящего DXF-pending не устаревает PDF; genuine-правка
  /// листовой детали без переэкспорта DXF (pending &gt; export) — устаревает.</item>
  /// <item>Баг (каскад): regen-каскад сборки не устаревает чертежи деталей без DXF-экспорта
  /// (нет DXF-штампов и нет геометрийного pending); genuine-правка такой детали (pending &gt; 0)
  /// — устаревает.</item>
  /// </list>
  /// </summary>
  public class VelumPdfOutdatedRulesTests
  {
    private static VelumPdfOutdatedRules.DxfConfigStamps[] Cfg(
        int? update, int? pending)
    {
      return new[] { new VelumPdfOutdatedRules.DxfConfigStamps(update, pending) };
    }

    // --- Баг 1: дискриминатор смены листа ---

    [Fact]
    public void Pulse_SheetUnchanged_TokenChanged_WritesPending()
    {
      // Правка содержимого текущего листа: baseline есть, лист тот же, токен сдвинулся.
      Assert.True(VelumPdfOutdatedRules.ShouldWriteDrawingPendingOnPulse(
          hadSheetBaseline: true, sheetChanged: false, tokenChanged: true, sketchOpened: false));
    }

    [Fact]
    public void Pulse_SheetChanged_DoesNotWritePending()
    {
      // Активация другого листа двигает токен (виды активного листа) — это не правка.
      Assert.False(VelumPdfOutdatedRules.ShouldWriteDrawingPendingOnPulse(
          hadSheetBaseline: true, sheetChanged: true, tokenChanged: true, sketchOpened: false));
    }

    [Fact]
    public void Pulse_FirstContactWithSheet_DoesNotWritePending()
    {
      // Первый контакт с листом (baseline не зафиксирован) — только фиксируем baseline.
      Assert.False(VelumPdfOutdatedRules.ShouldWriteDrawingPendingOnPulse(
          hadSheetBaseline: false, sheetChanged: false, tokenChanged: true, sketchOpened: false));
    }

    [Fact]
    public void Pulse_SheetUnchanged_SketchOpened_WritesPending()
    {
      Assert.True(VelumPdfOutdatedRules.ShouldWriteDrawingPendingOnPulse(
          hadSheetBaseline: true, sheetChanged: false, tokenChanged: false, sketchOpened: true));
    }

    // --- Баг 2: regen vs genuine по состоянию DXF ---

    [Fact]
    public void RegenBump_ActualDxfNoPending_NotOutdated()
    {
      // Пакетный DXF/работа со сборкой: regen поднял ModelGeometryStamp (50), но DXF-штамп
      // актуален (max=10) и pending нет — база = maxDxfStamp, чертёж НЕ устарел.
      int? effective = VelumPdfOutdatedRules.ComputeEffectiveModelStamp(
          modelGeometryStamp: 50, configs: Cfg(update: 10, pending: null));
      Assert.Equal(10, effective);

      Assert.False(VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry(
          modelGeometryStamp: 50,
          configs: Cfg(update: 10, pending: null),
          partIsSldprt: true,
          pdfModelStampAtExport: 10,
          pdfGeometryUpdateStamp: null));
    }

    [Fact]
    public void GenuinePartEdit_NoDxfReexport_IsOutdated()
    {
      // Genuine-правка геометрии листовой детали без переэкспорта DXF: DXF-pending висит
      // (pending 50 > export 10) — база = ModelGeometryStamp, чертёж устарел.
      int? effective = VelumPdfOutdatedRules.ComputeEffectiveModelStamp(
          modelGeometryStamp: 50, configs: Cfg(update: 10, pending: 50));
      Assert.Equal(50, effective);

      Assert.True(VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry(
          modelGeometryStamp: 50,
          configs: Cfg(update: 10, pending: 50),
          partIsSldprt: true,
          pdfModelStampAtExport: 10,
          pdfGeometryUpdateStamp: null));
    }

    [Fact]
    public void WriteStampAtExport_ActualDfxUsesMaxDxf()
    {
      // Запись PdfModelStampAtExport при актуальном DXF = maxDxfStamp (не regen-завышенный ModelGeometryStamp).
      int? stamp = VelumPdfOutdatedRules.ComputePdfModelStampAtExport(
          modelGeometryStamp: 50, configs: Cfg(update: 10, pending: null));
      Assert.Equal(10, stamp);
    }

    [Fact]
    public void WriteStampAtExport_PendingDxfUsesModelGeometryStamp()
    {
      // При висящем DXF-pending (genuine-правка) записываем ModelGeometryStamp — иначе PDF
      // «залип» бы на отставшем DXF-штампе и не показал бы реальное устаревание.
      int? stamp = VelumPdfOutdatedRules.ComputePdfModelStampAtExport(
          modelGeometryStamp: 50, configs: Cfg(update: 10, pending: 50));
      Assert.Equal(50, stamp);
    }

    [Fact]
    public void WriteAndRead_AreSymmetric_AfterExportNotOutdated()
    {
      // E9: записали штамп при актуальном DXF (10), regen поднял ModelGeometryStamp —
      // чтение по тем же правилам даёт «не устарел».
      int? written = VelumPdfOutdatedRules.ComputePdfModelStampAtExport(
          modelGeometryStamp: 10, configs: Cfg(update: 10, pending: null));

      Assert.False(VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry(
          modelGeometryStamp: 50,
          configs: Cfg(update: 10, pending: null),
          partIsSldprt: true,
          pdfModelStampAtExport: written,
          pdfGeometryUpdateStamp: null));
    }

    // --- Сборка (без DXF-штампов): база = ModelGeometryStamp ---

    [Fact]
    public void Assembly_NoDxfStamps_UsesModelGeometryStamp()
    {
        int? effective = VelumPdfOutdatedRules.ComputeEffectiveModelStamp(
            modelGeometryStamp: 30, configs: System.Array.Empty<VelumPdfOutdatedRules.DxfConfigStamps>());
        Assert.Equal(30, effective);

        Assert.True(VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry(
            modelGeometryStamp: 30,
            configs: System.Array.Empty<VelumPdfOutdatedRules.DxfConfigStamps>(),
            partIsSldprt: false,
            pdfModelStampAtExport: 20,
            pdfGeometryUpdateStamp: null));
    }

    [Fact]
    public void Assembly_NoPdfModelStampAtExport_NotOutdated()
    {
      // Для сборки без записанного PdfModelStampAtExport fallback по PdfGeometryUpdateStamp
      // не применяется (штамп сборки и чертежа не связаны) — не устарел.
      Assert.False(VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry(
          modelGeometryStamp: 30,
          configs: System.Array.Empty<VelumPdfOutdatedRules.DxfConfigStamps>(),
          partIsSldprt: false,
          pdfModelStampAtExport: null,
          pdfGeometryUpdateStamp: 20));
    }

    // --- Старая запись детали: fallback по PdfGeometryUpdateStamp ---

    [Fact]
    public void LegacyPartRecord_NoPdfModelStampAtExport_UsesDrawingExportStamp()
    {
      Assert.True(VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry(
          modelGeometryStamp: 30,
          configs: Cfg(update: 30, pending: null),
          partIsSldprt: true,
          pdfModelStampAtExport: null,
          pdfGeometryUpdateStamp: 20));
    }

    // --- Деталь без DXF-экспорта: regen-каскад сборки vs genuine-правка ---

    [Fact]
    public void PartNoDxf_RegenBump_NoPending_NotOutdated()
    {
      // Regen-каскад сборки поднял GetUpdateStamp детали без DXF-экспорта (нет DXF-штампов,
      // нет pending) — чертёж детали НЕ должен устаревать (баг: каскад устаревания чертежей
      // деталей при работе/габарите сборки).
      Assert.False(VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry(
          modelGeometryStamp: 50,
          configs: System.Array.Empty<VelumPdfOutdatedRules.DxfConfigStamps>(),
          partIsSldprt: true,
          pdfModelStampAtExport: 20,
          pdfGeometryUpdateStamp: null));
    }

    [Fact]
    public void PartNoDxf_GenuinePending_IsOutdated()
    {
      // Genuine-правка детали без DXF-экспорта пишет геометрийный pending (export-штамп пуст):
      // pending 50 > 0 → genuine-сигнал → чертёж устаревает по ModelGeometryStamp.
      Assert.True(VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry(
          modelGeometryStamp: 50,
          configs: Cfg(update: null, pending: 50),
          partIsSldprt: true,
          pdfModelStampAtExport: 20,
          pdfGeometryUpdateStamp: null));
    }

    // --- Случай 86: fallback по GetUpdateStamp чертежа при открытии ---

    [Fact]
    public void Fallback_Skip_WhenDrawingInRegistryWithExportStamp()
    {
      // Чертёж в реестре и экспорт зафиксирован → надёжная база есть, GetUpdateStamp-фолбэк
      // не применяем (иначе regen чертежа после граничной рамки сборки ложно устаревает).
      Assert.False(VelumPdfOutdatedRules.ShouldFallbackToDrawingUpdateStamp(
          drawingInRegistry: true, hasPdfModelStampAtExport: true));
    }

    [Fact]
    public void Fallback_Use_WhenDrawingNotInRegistry()
    {
      // Чертежа нет в реестре — полагаемся на GetUpdateStamp чертежа (legacy/вне реестра).
      Assert.True(VelumPdfOutdatedRules.ShouldFallbackToDrawingUpdateStamp(
          drawingInRegistry: false, hasPdfModelStampAtExport: true));
    }

    [Fact]
    public void Fallback_Use_WhenExportStampMissing()
    {
      // Чертёж в реестре, но экспорт не зафиксирован (нет PdfModelStampAtExport) — fallback нужен.
      Assert.True(VelumPdfOutdatedRules.ShouldFallbackToDrawingUpdateStamp(
          drawingInRegistry: true, hasPdfModelStampAtExport: false));
    }
  }
}
