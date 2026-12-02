using System;
using System.Globalization;
using Xunit;
using Velum.UI.DocumentTemplates;

/// <summary>
/// Регрессионные тесты для <c>VelumTemplateUnitsRules</c> (перевод единиц длины
/// между системными метрами и единицами отображения SolidWorks).
/// </summary>
/// <remarks>
/// Эти тесты покрывают чистую часть, извлечённую из
/// <c>VelumTemplateParameterSyncHelper</c> (случай 66):
/// размеры эскизов в SW хранятся в метрах (<c>SystemValue</c>),
/// а в карточке шаблона — в единицах отображения (мм, дюймы и т.д.).
/// Без корректного коэффициента значение 100 мм записывалось как 0,1
/// (метры) → деталь создавалась в миллиметровом документе с размером 0,1 мм вместо 100 мм.
/// </remarks>
public class VelumTemplateUnitsRulesTests
{
  // ─── MeterToUnitFactor ────────────────────────────────────────────────────────

  [Theory]
  [InlineData(0, 1000.0)]          // swMM
  [InlineData(1, 100.0)]           // swCM
  [InlineData(2, 1.0)]             // swMETER
  [InlineData(3, 1.0 / 0.0254)]   // swINCHES
  [InlineData(4, 1.0 / 0.3048)]   // swFEET
  [InlineData(5, 1.0 / 0.3048)]   // swFEETINCHES
  [InlineData(9, 1.0 / 0.0000254)] // swMIL
  [InlineData(99, 1000.0)]         // fallback
  public void MeterToUnitFactor_ReturnsCorrectMultiplier(int lengthUnit, double expected)
  {
    double actual = VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
    Assert.Equal(expected, actual, precision: 15);
  }

  [Fact]
  public void MeterToUnitFactor_FallbackForNegativeValue()
  {
    Assert.Equal(1000.0, VelumTemplateUnitsRules.MeterToUnitFactor(-1));
  }

  // ─── ConvertMetersToDisplayUnit ───────────────────────────────────────────────

  [Theory]
  [InlineData(0.1, 0, 100.0)]          // 0,1 м → 100 мм
  [InlineData(0.1, 1, 10.0)]           // 0,1 м → 10 см
  [InlineData(0.1, 2, 0.1)]            // 0,1 м → 0,1 м
  [InlineData(1.0, 0, 1000.0)]         // 1 м → 1000 мм
  [InlineData(0.0, 0, 0.0)]            // 0 м → 0
  [InlineData(0.0254, 3, 1.0)]        // 0,0254 м → 1 дюйм
  public void ConvertMetersToDisplayUnit_ConvertsCorrectly(
      double meters, int lengthUnit, double expected)
  {
    double actual = VelumTemplateUnitsRules.ConvertMetersToDisplayUnit(meters, lengthUnit);
    Assert.Equal(expected, actual, precision: 12);
  }

  // ─── ResolveLengthUnit ────────────────────────────────────────────────────────

  [Fact]
  public void ResolveLengthUnit_FromValidArray_ReturnsFirstElement()
  {
    object[] units = new object[] { 3, 1.0 }; // swINCHES
    int result = VelumTemplateUnitsRules.ResolveLengthUnit(units, 0);
    Assert.Equal(3, result);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  [InlineData(2)]
  [InlineData(3)]
  [InlineData(4)]
  [InlineData(5)]
  [InlineData(9)]
  public void ResolveLengthUnit_AllValidValues_PassedThrough(int expectedValue)
  {
    object[] units = new object[] { expectedValue, 1.0 };
    int result = VelumTemplateUnitsRules.ResolveLengthUnit(units, -1);
    Assert.Equal(expectedValue, result);
  }

  [Fact]
  public void ResolveLengthUnit_NullArray_ReturnsFallback()
  {
    Assert.Equal(7, VelumTemplateUnitsRules.ResolveLengthUnit(null, 7));
  }

  [Fact]
  public void ResolveLengthUnit_EmptyArray_ReturnsFallback()
  {
    Assert.Equal(7, VelumTemplateUnitsRules.ResolveLengthUnit(Array.Empty<object>(), 7));
  }

  [Fact]
  public void ResolveLengthUnit_NullElement_ReturnsFallback()
  {
    object[] units = new object[] { null };
    Assert.Equal(7, VelumTemplateUnitsRules.ResolveLengthUnit(units, 7));
  }

  [Fact]
  public void ResolveLengthUnit_InvalidElement_ReturnsFallback()
  {
    object[] units = new object[] { "not_a_number" };
    Assert.Equal(7, VelumTemplateUnitsRules.ResolveLengthUnit(units, 7));
  }

  [Fact]
  public void ResolveLengthUnit_FloatElement_ReturnsRoundedValue()
  {
    object[] units = new object[] { 2.9 };
    int result = VelumTemplateUnitsRules.ResolveLengthUnit(units, -1);
    // Convert.ToInt32(2.9) → 3 (Math.Round default ToEven, не truncation)
    Assert.Equal(3, result);
  }
}
