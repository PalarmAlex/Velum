using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регрессия «метрика габарита заготовки не отпускает при ручном вводе числа
  /// в Толщина/Ширина/Длина» (случай 81, CB3). Валидность определяется
  /// вычисленным значением свойства; живая ссылка и ручное число равноправны,
  /// пустое поле и битая ссылка — невалидны.
  /// </summary>
  public class VelumBlankSizeLinkRulesTests
  {
    [Fact]
    public void ManualNumber_IsValid()
    {
      Assert.True(VelumBlankSizeLinkRules.IsValidLinkValue("10", "10"));
    }

    [Fact]
    public void ManualNumberWithUnits_IsValid()
    {
      Assert.True(VelumBlankSizeLinkRules.IsValidLinkValue("10 мм", "10 мм"));
      Assert.True(VelumBlankSizeLinkRules.IsValidLinkValue("2,5", "2,5"));
    }

    [Fact]
    public void ResolvedLink_IsValid()
    {
      Assert.True(VelumBlankSizeLinkRules.IsValidLinkValue(
          "D2@Эскиз1@@1@Деталь1.SLDPRT", "10"));
      Assert.True(VelumBlankSizeLinkRules.IsValidLinkValue(
          "SW-Общая длина граничной рамки@@@Граничная рамка1@@Конфигурация@Деталь.SLDPRT",
          "100.5"));
    }

    [Fact]
    public void EmptyValues_AreInvalid()
    {
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue("", ""));
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue("-", "—"));
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue("   ", "   "));
    }

    [Fact]
    public void BrokenLink_IsInvalid()
    {
      // Ссылка на несуществующий параметр/фичу: SolidWorks не вычислил значение.
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue(
          "D2@Эскиз9@@1@Деталь1.SLDPRT", ""));
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue(
          "SW-Общая длина граничной рамки@@@Нет такой рамки@@Конфигурация@Деталь.SLDPRT",
          "SW-Общая длина граничной рамки@@@Нет такой рамки@@Конфигурация@Деталь.SLDPRT"));
    }

    [Fact]
    public void ArbitraryText_IsInvalid()
    {
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue("нет", "нет"));
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue("?", "?"));
    }

    [Fact]
    public void NonPositiveNumbers_AreInvalid()
    {
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue("0", "0"));
      Assert.False(VelumBlankSizeLinkRules.IsValidLinkValue("-5", "-5"));
    }
  }
}
