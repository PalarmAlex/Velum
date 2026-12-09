using Velum.Isida;
using Xunit;
using Family = Velum.Isida.VelumOperatorHintRules.OperatorHintFamily;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс бага: при горящей метрике форма выбора влияний подсвечивала «Экспорт DXF» вместо
  /// релевантного оператора (случай 74 — FLIST → «Файл пакетной печати»; случай 83 — габарит
  /// заготовки → «Вычислить габарит заготовки»). Покрывает чистое ядро выбора семьи подсказки —
  /// классификацию имени оператора и приоритет семей по «горящим» пробам.
  /// </summary>
  public class VelumOperatorHintRulesTests
  {
    [Theory]
    [InlineData("Файл пакетной печати", Family.PrintList)]
    [InlineData("Создать файл пакетной печати", Family.PrintList)]
    [InlineData("Запуск экспорта DXF", Family.DxfExport)]
    [InlineData("Экспорт DXF", Family.DxfExport)]
    [InlineData("Экспорт PDF", Family.PdfExport)]
    [InlineData("Проверка целостности реестра", Family.Registry)]
    [InlineData("Вычислить габарит заготовки", Family.BlankSize)]
    [InlineData("Габарит заготовки: ссылки", Family.BlankSize)]
    [InlineData("", Family.None)]
    [InlineData(null, Family.None)]
    public void ClassifyActionName_MapsToExpectedFamily(string name, Family expected)
    {
      Assert.Equal(expected, VelumOperatorHintRules.ClassifyActionName(name));
    }

    // Корень бага (случай 74): токен «печат» должен побеждать PDF/DXF, иначе «Файл пакетной печати»
    // сваливался бы в DXF (исторически среди кандидатов Min() давал DXF).
    [Fact]
    public void ClassifyActionName_FlistOperatorWinsOverExport()
    {
      Assert.Equal(Family.PrintList, VelumOperatorHintRules.ClassifyActionName("Файл пакетной печати"));
    }

    // Корень бага (случай 83): токен «габарит» должен побеждать PDF/DXF, иначе
    // «Вычислить габарит заготовки» не распознавался (None) и среди кандидатов {64,65,73,81}
    // сужение по DXF брало Min()=64 — ложная подсветка «Экспорт DXF».
    [Fact]
    public void ClassifyActionName_BlankSizeOperatorWinsOverExport()
    {
      Assert.Equal(Family.BlankSize, VelumOperatorHintRules.ClassifyActionName("Вычислить габарит заготовки"));
    }

    [Fact]
    public void ResolvePreferredFamily_OnlyFlistBurning_ReturnsPrintList()
    {
      // До фикса семья для FLIST-пробы была None → fallback на Min() кандидатов = DXF.
      Assert.Equal(
        Family.PrintList,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: false, pdf: false, dxf: false, printList: true, registry: false));
    }

    [Fact]
    public void ResolvePreferredFamily_PdfOutranksPrintList()
    {
      Assert.Equal(
        Family.PdfExport,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: false, pdf: true, dxf: false, printList: true, registry: false));
    }

    [Fact]
    public void ResolvePreferredFamily_DxfOutranksPrintList()
    {
      Assert.Equal(
        Family.DxfExport,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: false, pdf: false, dxf: true, printList: true, registry: false));
    }

    [Fact]
    public void ResolvePreferredFamily_DocumentProbesOutrankRegistry()
    {
      Assert.Equal(
        Family.PrintList,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: false, pdf: false, dxf: false, printList: true, registry: true));
    }

    [Fact]
    public void ResolvePreferredFamily_RegistryWhenOnlyRegistry()
    {
      Assert.Equal(
        Family.Registry,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: false, pdf: false, dxf: false, printList: false, registry: true));
    }

    [Fact]
    public void ResolvePreferredFamily_NoneWhenNothingBurning()
    {
      Assert.Equal(
        Family.None,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: false, pdf: false, dxf: false, printList: false, registry: false));
    }

    // Случай 83: габарит заготовки — своя семья. До фикса BlankSize-проба не распознавалась,
    // семья была None → откат по типу документа давал DxfExport → подсветка «Экспорт DXF».
    [Fact]
    public void ResolvePreferredFamily_OnlyBlankSizeBurning_ReturnsBlankSize()
    {
      Assert.Equal(
        Family.BlankSize,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: true, pdf: false, dxf: false, printList: false, registry: false));
    }

    // Габарит — предпосылка DXF-экспорта: при одновременном горении подсвечиваем габарит,
    // а не экспорт DXF (иначе при пустых Толщина/Длина/Ширина снова вылез бы DXF).
    [Fact]
    public void ResolvePreferredFamily_BlankSizeOutranksDxf()
    {
      Assert.Equal(
        Family.BlankSize,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: true, pdf: false, dxf: true, printList: false, registry: false));
    }

    [Fact]
    public void ResolvePreferredFamily_BlankSizeOutranksPrintList()
    {
      Assert.Equal(
        Family.BlankSize,
        VelumOperatorHintRules.ResolvePreferredFamily(blankSize: true, pdf: false, dxf: false, printList: true, registry: false));
    }
  }
}
