using Velum.ReactiveCore.Export;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс случая 95 (CB3): компонент сборки с существующим чертежом и PDF не должен
  /// выпадать из файла пакетной печати <c>*.flist</c> из-за того, что у него не заполнено
  /// свойство «Нужен чертеж» (создаётся только при первом сохранении детали) или недоступна
  /// его модель. Отсутствие свойства — не «Нет»: дефолт «чертёж нужен» (E142/E145), как в
  /// пробе FLIST и в зеркалах реестра.
  /// </summary>
  public class VelumPrintListSelectionRulesTests
  {
    [Theory]
    // Явное «Нужен чертеж» = Yes/No.
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    // Отсутствие свойства (не прочитано) — НЕ «Нет»: компонент остаётся в пакете.
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public void Evaluate_MissingPropertyIsNotNo(
        bool propertyRead, bool needDrawing, bool expectInclude)
    {
      PrintListSelection selection =
          VelumPrintListSelectionRules.Evaluate(propertyRead, needDrawing);

      Assert.Equal(
          expectInclude ? PrintListSelection.Include : PrintListSelection.SkipNeedDrawingNo,
          selection);
    }

    [Fact]
    public void BuildNeedDrawingNoReason_UsesComponentTitle()
    {
      Assert.Equal(
          "Кронштейн 1 — «Нужен чертеж = Нет», в пакет не включается",
          VelumPrintListSelectionRules.BuildNeedDrawingNoReason("  Кронштейн 1  "));
    }

    [Fact]
    public void BuildNeedDrawingNoReason_EmptyTitleFallsBackToNeutral()
    {
      Assert.Equal(
          "Компонент — «Нужен чертеж = Нет», в пакет не включается",
          VelumPrintListSelectionRules.BuildNeedDrawingNoReason("   "));
    }

    [Fact]
    public void BuildDrawingPathMissingReason_MarksWhetherPropertyWasExplicit()
    {
      Assert.Equal(
          "Втулка — «Нужен чертеж = Yes», но путь чертежа не указан",
          VelumPrintListSelectionRules.BuildDrawingPathMissingReason("Втулка", true));

      Assert.Equal(
          "Втулка — «Нужен чертеж» не задано (по умолчанию Yes), путь чертежа не указан",
          VelumPrintListSelectionRules.BuildDrawingPathMissingReason("Втулка", false));
    }
  }
}
