using Velum.Isida;
using Xunit;
using Family = Velum.Isida.VelumOperatorHintRules.OperatorHintFamily;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс бага: при горящей FLIST-метрике форма выбора влияний подсвечивала «Экспорт DXF»
  /// вместо оператора «Файл пакетной печати». Покрывает чистое ядро выбора семьи подсказки —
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
    [InlineData("", Family.None)]
    [InlineData(null, Family.None)]
    public void ClassifyActionName_MapsToExpectedFamily(string name, Family expected)
    {
      Assert.Equal(expected, VelumOperatorHintRules.ClassifyActionName(name));
    }

    // Корень бага: токен «печат» должен побеждать PDF/DXF, иначе «Файл пакетной печати»
    // сваливался бы в DXF (исторически среди кандидатов Min() давал DXF).
    [Fact]
    public void ClassifyActionName_FlistOperatorWinsOverExport()
    {
      Assert.Equal(Family.PrintList, VelumOperatorHintRules.ClassifyActionName("Файл пакетной печати"));
    }

    [Fact]
    public void ResolvePreferredFamily_OnlyFlistBurning_ReturnsPrintList()
    {
      // До фикса семья для FLIST-пробы была None → fallback на Min() кандидатов = DXF.
      Assert.Equal(
        Family.PrintList,
        VelumOperatorHintRules.ResolvePreferredFamily(pdf: false, dxf: false, printList: true, registry: false));
    }

    [Fact]
    public void ResolvePreferredFamily_PdfOutranksPrintList()
    {
      Assert.Equal(
        Family.PdfExport,
        VelumOperatorHintRules.ResolvePreferredFamily(pdf: true, dxf: false, printList: true, registry: false));
    }

    [Fact]
    public void ResolvePreferredFamily_DxfOutranksPrintList()
    {
      Assert.Equal(
        Family.DxfExport,
        VelumOperatorHintRules.ResolvePreferredFamily(pdf: false, dxf: true, printList: true, registry: false));
    }

    [Fact]
    public void ResolvePreferredFamily_DocumentProbesOutrankRegistry()
    {
      Assert.Equal(
        Family.PrintList,
        VelumOperatorHintRules.ResolvePreferredFamily(pdf: false, dxf: false, printList: true, registry: true));
    }

    [Fact]
    public void ResolvePreferredFamily_RegistryWhenOnlyRegistry()
    {
      Assert.Equal(
        Family.Registry,
        VelumOperatorHintRules.ResolvePreferredFamily(pdf: false, dxf: false, printList: false, registry: true));
    }

    [Fact]
    public void ResolvePreferredFamily_NoneWhenNothingBurning()
    {
      Assert.Equal(
        Family.None,
        VelumOperatorHintRules.ResolvePreferredFamily(pdf: false, dxf: false, printList: false, registry: false));
    }
  }
}
