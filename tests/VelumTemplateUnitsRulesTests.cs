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

  // ─── IsAngularDimensionType (случай 74) ─────────────────────────────────────

  [Theory]
  [InlineData(1, true)]   // swDimensionParamTypeDoubleAngular
  [InlineData(0, false)]  // swDimensionParamTypeDoubleLinear
  [InlineData(2, false)]  // swDimensionParamTypeInteger
  [InlineData(-1, false)] // swDimensionParamTypeUnknown
  public void IsAngularDimensionType_RecognizesAngularOnly(int paramType, bool expected)
  {
    Assert.Equal(expected, VelumTemplateUnitsRules.IsAngularDimensionType(paramType));
  }

  // ─── RadiansToDegrees / DegreesToRadians (случай 74) ────────────────────────

  [Theory]
  [InlineData(0.0, 0.0)]
  [InlineData(0.52359877559829887, 30.0)] // 30° в радианах
  [InlineData(1.5707963267948966, 90.0)]  // 90°
  [InlineData(3.1415926535897931, 180.0)] // 180°
  public void RadiansToDegrees_ConvertsCorrectly(double radians, double expected)
  {
    Assert.Equal(expected, VelumTemplateUnitsRules.RadiansToDegrees(radians), precision: 10);
  }

  [Theory]
  [InlineData(0.0, 0.0)]
  [InlineData(30.0, 0.52359877559829887)]
  [InlineData(90.0, 1.5707963267948966)]
  [InlineData(180.0, 3.1415926535897931)]
  public void DegreesToRadians_ConvertsCorrectly(double degrees, double expected)
  {
    Assert.Equal(expected, VelumTemplateUnitsRules.DegreesToRadians(degrees), precision: 10);
  }

  [Theory]
  [InlineData(30.0)]
  [InlineData(45.0)]
  [InlineData(0.5)]
  [InlineData(179.99)]
  public void RadiansDegrees_RoundTripPreservesValue(double degrees)
  {
    double back = VelumTemplateUnitsRules.RadiansToDegrees(
        VelumTemplateUnitsRules.DegreesToRadians(degrees));
    Assert.Equal(degrees, back, precision: 10);
  }

  // ─── ConvertSystemValueToDisplay / ConvertDisplayToSystemValue (случай 74) ──

  [Fact]
  public void ConvertSystemValueToDisplay_Angle_RadiansToDegrees_IgnoresLengthUnit()
  {
    // 30° = 0.5236 рад. Старый баг: радианы множились на 1000 (мм) → 523.6.
    double degrees = VelumTemplateUnitsRules.ConvertSystemValueToDisplay(
        0.52359877559829887, isAngular: true, lengthUnit: 0);
    Assert.Equal(30.0, degrees, precision: 10);
  }

  [Fact]
  public void ConvertSystemValueToDisplay_Linear_MetersToUnit()
  {
    Assert.Equal(100.0,
        VelumTemplateUnitsRules.ConvertSystemValueToDisplay(0.1, isAngular: false, lengthUnit: 0),
        precision: 12);
  }

  [Fact]
  public void ConvertDisplayToSystemValue_Angle_DegreesToRadians_IgnoresLengthUnit()
  {
    double radians = VelumTemplateUnitsRules.ConvertDisplayToSystemValue(
        30.0, isAngular: true, lengthUnit: 0);
    Assert.Equal(0.52359877559829887, radians, precision: 10);
  }

  [Fact]
  public void ConvertDisplayToSystemValue_Linear_UnitToMeters()
  {
    Assert.Equal(0.1,
        VelumTemplateUnitsRules.ConvertDisplayToSystemValue(100.0, isAngular: false, lengthUnit: 0),
        precision: 12);
  }

  [Fact]
  public void AngularSize_ReadBackMatchesWrite_DoNotReproduce523Bug()
  {
    // Регрессия бага: угловой размер 30° читался как 523.5987755983.
    // SystemValue углового размера (радианы) → карточка (градусы) → обратно в SystemValue.
    double systemRadians = 0.52359877559829887; // 30° в SW
    double card = VelumTemplateUnitsRules.ConvertSystemValueToDisplay(
        systemRadians, isAngular: true, lengthUnit: 0);
    Assert.Equal(30.0, card, precision: 10);
    Assert.NotEqual(523.5987755983, card, 4);

    double backToSystem = VelumTemplateUnitsRules.ConvertDisplayToSystemValue(
        card, isAngular: true, lengthUnit: 0);
    Assert.Equal(systemRadians, backToSystem, precision: 10);
  }

  // ─── IsIntegerDimensionType (случай 77) ─────────────────────────────────────

  [Theory]
  [InlineData(2, true)]   // swDimensionParamTypeInteger
  [InlineData(0, false)]  // swDimensionParamTypeDoubleLinear
  [InlineData(1, false)]  // swDimensionParamTypeDoubleAngular
  [InlineData(-1, false)] // swDimensionParamTypeUnknown
  public void IsIntegerDimensionType_RecognizesIntegerOnly(int paramType, bool expected)
  {
    Assert.Equal(expected, VelumTemplateUnitsRules.IsIntegerDimensionType(paramType));
  }

  // ─── RoundToDisplayPrecision (случай 77) ────────────────────────────────────

  [Theory]
  [InlineData(30.0000000000001, 30.0)] // артефакт COM при 30° в радианах
  [InlineData(45.00000000000001, 45.0)]
  [InlineData(4.0, 4.0)]                // целочисленный размер массива
  [InlineData(4.0000000000001, 4.0)]
  [InlineData(12.345, 12.35)]           // арифметическое округление (AwayFromZero)
  [InlineData(-30.0000000000001, -30.0)]
  public void RoundToDisplayPrecision_RoundsToTwoDecimals(double value, double expected)
  {
    Assert.Equal(expected, VelumTemplateUnitsRules.RoundToDisplayPrecision(value), precision: 10);
  }

  [Fact]
  public void RoundToDisplayPrecision_Angular30_NotArtifact()
  {
    // Прямая регрессия: 30° в радианах → градусы → округление даёт ровно 30, а не 30.0000000000001.
    double degrees = VelumTemplateUnitsRules.RadiansToDegrees(0.52359877559829887);
    Assert.Equal(30.0, VelumTemplateUnitsRules.RoundToDisplayPrecision(degrees), precision: 10);
  }

  [Fact]
  public void IntegerCount_NotMultipliedByLengthFactor()
  {
    // Регрессия: кол-во позиций массива (4) НЕ должно умножаться на коэффициент длины.
    // Читаем SystemValue как есть; проверяем, что старый путь ×1000 давал бы 4000.
    double systemValue = 4.0; // SystemValue целочисленного размера — само число
    double card = VelumTemplateUnitsRules.RoundToDisplayPrecision(systemValue);
    Assert.Equal(4.0, card, precision: 10);
    Assert.NotEqual(4000.0, card, 4);
  }
}
