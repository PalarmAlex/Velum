using System;

namespace Velum.ReactiveCore.Export
{
  /// <summary>
  /// Чистые (без COM и файловой системы) правила отбора компонентов сборки в файл
  /// пакетной печати <c>*.flist</c>: нужно ли рассматривать компонент и чем объясняется
  /// пропуск. Линкуется в тестовый проект Velum.ReactiveCore.Tests.
  /// <para>
  /// Ключевое правило: отсутствие (или нечитаемость) свойства «Нужен чертеж» — это НЕ «Нет».
  /// Дефолт во всех контурах экспортной документации — «чертёж нужен» (E142/E145):
  /// проба FLIST и зеркало реестра при отсутствии свойства считают «Нужен чертеж = Да».
  /// Сканер состава обязан трактовать так же, иначе компонент с существующим чертежом и PDF
  /// молча выпадает из пакета до первого сохранения, на котором Velum создаст свойство.
  /// </para>
  /// </summary>
  internal static class VelumPrintListSelectionRules
  {
    /// <summary>
    /// Решает судьбу компонента по прочитанному флагу «Нужен чертеж».
    /// </summary>
    /// <param name="propertyRead">Свойство прочитано (существует и распознано как логическое).</param>
    /// <param name="needDrawing">
    /// Значение свойства; имеет смысл только при <paramref name="propertyRead"/> = true.
    /// </param>
    /// <returns>Решение по компоненту.</returns>
    internal static PrintListSelection Evaluate(bool propertyRead, bool needDrawing)
    {
      // Отсутствие/нечитаемость свойства ≠ «Нет»: дефолт «чертёж нужен».
      if (!propertyRead || needDrawing)
        return PrintListSelection.Include;

      return PrintListSelection.SkipNeedDrawingNo;
    }

    /// <summary>
    /// Пояснение для лога о пропуске компонента по явному «Нужен чертеж = Нет».
    /// </summary>
    /// <param name="title">Заголовок (имя) компонента; пустой заменяется нейтральным.</param>
    /// <returns>Строка пояснения.</returns>
    internal static string BuildNeedDrawingNoReason(string title)
    {
      string name = string.IsNullOrWhiteSpace(title) ? "Компонент" : title.Trim();
      return name + " — «Нужен чертеж = Нет», в пакет не включается";
    }

    /// <summary>
    /// Пояснение для лога о пропуске компонента, у которого «Нужен чертеж» не задано явно,
    /// но путь чертежа пуст. Отсутствие свойства трактуется как «Да», поэтому путь чертежа
    /// ищется по конвенции «одноимённый .slddrw рядом с моделью»; если и его нет — компонент
    /// честно не попадает в пакет, и причина должна быть видна оператору.
    /// </summary>
    /// <param name="title">Заголовок (имя) компонента.</param>
    /// <param name="propertyExplicit">Свойство «Нужен чертеж» задано явно.</param>
    /// <returns>Строка пояснения.</returns>
    internal static string BuildDrawingPathMissingReason(string title, bool propertyExplicit)
    {
      string name = string.IsNullOrWhiteSpace(title) ? "Компонент" : title.Trim();
      return propertyExplicit
          ? name + " — «Нужен чертеж = Yes», но путь чертежа не указан"
          : name + " — «Нужен чертеж» не задано (по умолчанию Yes), путь чертежа не указан";
    }
  }

  /// <summary>Решение по одному компоненту: рассматривать его чертёж или пропустить.</summary>
  internal enum PrintListSelection
  {
    /// <summary>Компонент участвует в пакете (свойство «Да» или свойство отсутствует).</summary>
    Include,

    /// <summary>Явное «Нужен чертеж = Нет» — компонент в пакет не входит.</summary>
    SkipNeedDrawingNo
  }
}
