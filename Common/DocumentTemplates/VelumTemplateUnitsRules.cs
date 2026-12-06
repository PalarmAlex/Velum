using System;
using System.Globalization;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Чистые функции перевода единиц длины между системными метрами
  /// и единицами отображения SolidWorks (<c>swLengthUnit_e</c>),
  /// а также угловых размеров между радианами и градусами.
  /// </summary>
  /// <remarks>
  /// <c>swLengthUnit_e</c>: swMM=0, swCM=1, swMETER=2, swINCHES=3, swFEET=4,
  /// swFEETINCHES=5, swMIL=9. <c>swDimensionParamType_e</c>: DoubleLinear=0,
  /// DoubleAngular=1, Integer=2, Unknown=-1. Значения подтверждены рефлексией PIA
  /// (Xarial.XCad.SolidWorks 0.8.1, net461, 32.x).
  /// </remarks>
  public static class VelumTemplateUnitsRules
  {
    /// <summary>Единица длины: миллиметры (swMM).</summary>
    public const int SwMM = 0;
    /// <summary>Единица длины: сантиметры (swCM).</summary>
    public const int SwCM = 1;
    /// <summary>Единица длины: метры (swMETER).</summary>
    public const int SwMeter = 2;
    /// <summary>Единица длины: дюймы (swINCHES).</summary>
    public const int SwInches = 3;
    /// <summary>Единица длины: футы (swFEET).</summary>
    public const int SwFeet = 4;
    /// <summary>Единица длины: фут-дюймы (swFEETINCHES).</summary>
    public const int SwFeetInches = 5;
    /// <summary>Единица длины: милы (swMIL).</summary>
    public const int SwMil = 9;

    /// <summary>Тип размера: линейный (swDimensionParamTypeDoubleLinear).</summary>
    public const int SwDimensionParamTypeDoubleLinear = 0;

    /// <summary>Тип размера: угловой (swDimensionParamTypeDoubleAngular).</summary>
    public const int SwDimensionParamTypeDoubleAngular = 1;

    /// <summary>Тип размера: целочисленный (swDimensionParamTypeInteger).</summary>
    public const int SwDimensionParamTypeInteger = 2;

    /// <summary>Тип размера: неизвестен (swDimensionParamTypeUnknown).</summary>
    public const int SwDimensionParamTypeUnknown = -1;

    /// <summary>
    /// True — тип размера из <c>Dimension.GetType()</c> относится к угловым
    /// (<c>swDimensionParamTypeDoubleAngular</c>).
    /// </summary>
    /// <param name="dimensionParamType">Значение <c>swDimensionParamType_e</c>.</param>
    /// <returns>true — размер угловой (значение хранится в радианах).</returns>
    public static bool IsAngularDimensionType(int dimensionParamType)
      => dimensionParamType == SwDimensionParamTypeDoubleAngular;

    /// <summary>
    /// True — тип размера из <c>Dimension.GetType()</c> целочисленный
    /// (<c>swDimensionParamTypeInteger</c>): счётный размер (кол-во позиций кругового/
    /// линейного массива и т. п.). Такое значение безразмерно — единицы длины/угла к нему
    /// неприменимы, <c>SystemValue</c> хранит само число (случай 77).
    /// </summary>
    /// <param name="dimensionParamType">Значение <c>swDimensionParamType_e</c>.</param>
    /// <returns>true — размер целочисленный (счётный).</returns>
    public static bool IsIntegerDimensionType(int dimensionParamType)
      => dimensionParamType == SwDimensionParamTypeInteger;

    /// <summary>
    /// Округляет значение для карточки до 2 знаков, убирая COM-артефакты двойной точности
    /// (например, <c>30.0000000000001</c> → <c>30</c>). Арифметическое округление
    /// (<see cref="MidpointRounding.AwayFromZero"/>), а не банковское.
    /// </summary>
    /// <param name="value">Исходное значение.</param>
    /// <returns>Значение, округлённое до 2 десятичных знаков.</returns>
    public static double RoundToDisplayPrecision(double value)
      => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Переводит радианы в градусы.</summary>
    /// <param name="radians">Угол в радианах.</param>
    /// <returns>Угол в градусах.</returns>
    public static double RadiansToDegrees(double radians) => radians * 180.0 / Math.PI;

    /// <summary>Переводит градусы в радианы.</summary>
    /// <param name="degrees">Угол в градусах.</param>
    /// <returns>Угол в радианах.</returns>
    public static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;

    /// <summary>
    /// Переводит системное значение размера (<c>Dimension.SystemValue</c>) в единицы карточки:
    /// для угловых — радианы → градусы, для линейных — метры → единицы длины документа.
    /// </summary>
    /// <param name="systemValue">Значение <c>Dimension.SystemValue</c> (метры либо радианы).</param>
    /// <param name="isAngular">true — размер угловой.</param>
    /// <param name="lengthUnit">Единица длины документа (<c>swLengthUnit_e</c>), только для линейных.</param>
    /// <returns>Значение в единицах карточки (градусы или единицы длины).</returns>
    public static double ConvertSystemValueToDisplay(double systemValue, bool isAngular, int lengthUnit)
      => isAngular
          ? RadiansToDegrees(systemValue)
          : ConvertMetersToDisplayUnit(systemValue, lengthUnit);

    /// <summary>
    /// Переводит значение из карточки в системное значение размера
    /// (<c>Dimension.SystemValue</c>): для угловых — градусы → радианы,
    /// для линейных — единицы длины документа → метры.
    /// </summary>
    /// <param name="displayValue">Значение в единицах карточки (градусы или единицы длины).</param>
    /// <param name="isAngular">true — размер угловой.</param>
    /// <param name="lengthUnit">Единица длины документа (<c>swLengthUnit_e</c>), только для линейных.</param>
    /// <returns>Значение в метрах (линейный) или радианах (угловой).</returns>
    public static double ConvertDisplayToSystemValue(double displayValue, bool isAngular, int lengthUnit)
    {
      if (isAngular)
        return DegreesToRadians(displayValue);

      double factor = MeterToUnitFactor(lengthUnit);
      if (factor <= 0d)
        factor = 1000.0;
      return displayValue / factor;
    }

    /// <summary>
    /// Коэффициент перевода системных метров в единицы длины <paramref name="lengthUnit"/>.
    /// </summary>
    /// <param name="lengthUnit">Значение <c>swLengthUnit_e</c> (0=мм, 1=см, 2=м, 3=дюймы, 4=футы, 5=фут-дюймы, 9=милы).</param>
    /// <returns>Множитель: 1000 для мм, 100 для см, 1 для метров и т.д.</returns>
    /// <remarks>
    /// Основной сценарий: размер эскиза 100 мм в SW хранится как 0,1 м в <c>SystemValue</c>;
    /// коэффициент 1000 → 0,1 × 1000 = 100 (правильное значение в карточке).
    /// </remarks>
    public static double MeterToUnitFactor(int lengthUnit)
    {
      switch (lengthUnit)
      {
        case SwMM:           return 1000.0;
        case SwCM:           return 100.0;
        case SwMeter:        return 1.0;
        case SwInches:       return 1.0 / 0.0254;
        case SwFeet:         return 1.0 / 0.3048;
        case SwFeetInches:   return 1.0 / 0.3048;
        case SwMil:          return 1.0 / 0.0000254;
        default:             return 1000.0; // fallback: мм
      }
    }

    /// <summary>
    /// Преобразует значение из системных метров в единицы отображения.
    /// </summary>
    /// <param name="meters">Значение в метрах (<c>Dimension.SystemValue</c>).</param>
    /// <param name="lengthUnit">Единицы длины <c>swLengthUnit_e</c>.</param>
    /// <returns>Значение в единицах отображения.</returns>
    public static double ConvertMetersToDisplayUnit(double meters, int lengthUnit)
      => meters * MeterToUnitFactor(lengthUnit);

    /// <summary>
    /// Извлекает единицу длины из массива <c>GetUnits()</c>, возвращая <paramref name="fallback"/>
    /// при недоступности (пустой массив, null, сбой приведения).
    /// </summary>
    /// <param name="units">Результат <c>ModelDoc2.GetUnits()</c> (приведённый к object[]).</param>
    /// <param name="fallback">Значение по умолчанию, если извлечь не удалось.</param>
    /// <returns>Значение <c>swLengthUnit_e</c> или <paramref name="fallback"/>.</returns>
    public static int ResolveLengthUnit(object[] units, int fallback)
    {
      if (units != null && units.Length > 0 && units[0] != null)
      {
        try
        {
          return Convert.ToInt32(units[0], CultureInfo.InvariantCulture);
        }
        catch
        {
          return fallback;
        }
      }
      return fallback;
    }
  }
}
