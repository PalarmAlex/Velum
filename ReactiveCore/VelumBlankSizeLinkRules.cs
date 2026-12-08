using System;
using System.Globalization;
using System.Text;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Чистые правила валидности значения свойства габарита заготовки
  /// (Толщина/Ширина/Длина у детали, Высота/Ширина/Длина у сборки).
  /// Без COM — линкуется в тестовый проект <c>tests\Velum.ReactiveCore.Tests.csproj</c>.
  /// <para>
  /// Эталон валидности — «Вычисленное значение» свойства (второй <c>out</c> из
  /// <c>CustomPropertyManager.Get2</c>): SolidWorks сам подставляет туда результат
  /// живой ссылки или ручной ввод. Если там положительное число — значение валидно;
  /// пусто или текст — ссылка битая (несуществующий параметр, неверный синтаксис)
  /// либо поле пустое. Поэтому ручной ввод числа в поле допустим наравне со ссылкой.
  /// </para>
  /// <para>
  /// Случай 81 (CB3): прежняя проверка требовала, чтобы сырое значение было
  /// «похоже на ссылку», поэтому ручные числа считались невалидными и метрика
  /// габарита не отпускала, пока не создана «Граничная рамка».
  /// </para>
  /// </summary>
  public static class VelumBlankSizeLinkRules
  {
    /// <summary>
    /// Валидно ли значение свойства габарита заготовки.
    /// </summary>
    /// <param name="raw">Сырое значение свойства (живая ссылка или ручной ввод).</param>
    /// <param name="resolved">Вычисленное значение свойства (результат SolidWorks).</param>
    /// <returns><c>true</c>, если поле содержит положительное число.</returns>
    public static bool IsValidLinkValue(string raw, string resolved)
    {
      // Главный критерий — вычисленное значение: битая ссылка даёт пусто/текст,
      // живая ссылка и ручной ввод — число.
      if (!TryParsePositiveNumber(resolved, out _))
        return false;

      // Значение задано только вычислением (сырое пусто) — валидно.
      if (IsEffectivelyEmpty(raw))
        return true;

      // Живая ссылка, которую SolidWorks вычислил (проверено выше) — валидно.
      if (LooksLikeLink(raw))
        return true;

      // Не ссылка: допускается ручной ввод числа («10», «10 мм»).
      // Произвольный текст («нет», «?») отсекается.
      return TryParsePositiveNumber(raw, out _);
    }

    /// <summary>Пустое ли значение (пробелы, «-», «—»).</summary>
    /// <param name="value">Проверяемое значение свойства.</param>
    /// <returns><c>true</c>, если значение не задано.</returns>
    public static bool IsEffectivelyEmpty(string value)
    {
      if (string.IsNullOrWhiteSpace(value))
        return true;

      string t = value.Trim();
      return string.Equals(t, "-", StringComparison.Ordinal)
          || string.Equals(t, "—", StringComparison.Ordinal);
    }

    /// <summary>Похоже ли сырое значение на живую ссылку SolidWorks.</summary>
    /// <param name="raw">Сырое значение свойства.</param>
    /// <returns><c>true</c> для ссылки вида <c>…@@@…</c> или <c>"SW-…"</c>.</returns>
    public static bool LooksLikeLink(string raw)
    {
      string t = (raw ?? string.Empty).Trim();
      if (t.Length == 0)
        return false;

      if (t.IndexOf('@') >= 0)
        return true;

      if (t.StartsWith("\"", StringComparison.Ordinal) &&
          t.IndexOf("SW-", StringComparison.OrdinalIgnoreCase) >= 0)
        return true;

      return false;
    }

    /// <summary>
    /// Читает положительное число из начала строки (точка/запятая, хвост единиц).
    /// </summary>
    /// <param name="text">Строка значения свойства.</param>
    /// <param name="value">Распознанное положительное число.</param>
    /// <returns><c>true</c>, если строка начинается с положительного числа.</returns>
    public static bool TryParsePositiveNumber(string text, out double value)
    {
      value = 0;
      if (string.IsNullOrWhiteSpace(text))
        return false;

      string t = text.Trim();
      var sb = new StringBuilder(t.Length);
      bool seenDigit = false;
      bool seenDot = false;
      for (int i = 0; i < t.Length; i++)
      {
        char c = t[i];
        if (c >= '0' && c <= '9')
        {
          sb.Append(c);
          seenDigit = true;
          continue;
        }

        if ((c == '.' || c == ',') && !seenDot)
        {
          sb.Append('.');
          seenDot = true;
          continue;
        }

        if ((c == '-' || c == '+') && sb.Length == 0)
        {
          sb.Append(c);
          continue;
        }

        // хвост единиц: mm, мм, in …
        if (seenDigit)
          break;
      }

      if (!seenDigit)
        return false;

      if (!double.TryParse(sb.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        return false;

      return value > 0;
    }
  }
}
