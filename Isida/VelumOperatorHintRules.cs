using System;

namespace Velum.Isida
{
  /// <summary>
  /// Чистое (без COM/ISIDA/файловых зависимостей) ядро выбора «семьи» подсказки оператору:
  /// классификация воздействия по его имени и приоритет семей по «горящим» пробам документа.
  /// Вынесено из <c>VelumProblemContextHint</c> ради регрессионного теста: раньше FLIST-пробы
  /// не распознавались → семья = None → среди кандидатов брался Min() = «Экспорт DXF» вместо
  /// «Файл пакетной печати».
  /// </summary>
  public static class VelumOperatorHintRules
  {
    /// <summary>Семья воздействия с пульта (группа операторов, релевантная проблеме).</summary>
    public enum OperatorHintFamily
    {
      /// <summary>Семья не определена.</summary>
      None = 0,

      /// <summary>Экспорт PDF (чертёж).</summary>
      PdfExport,

      /// <summary>Экспорт DXF (деталь/сборка).</summary>
      DxfExport,

      /// <summary>Целостность реестра изделий (host-global).</summary>
      Registry,

      /// <summary>Файл пакетной печати (*.flist) сборки.</summary>
      PrintList,

      /// <summary>Габарит заготовки (ссылки Толщина/Длина/Ширина листовой детали/сборки).</summary>
      BlankSize
    }

    /// <summary>
    /// Классификация имени оператора по токенам. Токен «печат» проверяется раньше PDF/DXF,
    /// чтобы «Файл пакетной печати» не сваливался в семью экспорта чертежей. Токен «габарит»
    /// также идёт раньше PDF/DXF: «Вычислить габарит заготовки» / «Габарит заготовки: ссылки»
    /// не должны попадать в семью DXF (только по ней откат подсказки давал «Экспорт DXF»).
    /// </summary>
    /// <param name="name">Имя воздействия оператора (может быть пустым).</param>
    /// <returns>Определённая семья либо <see cref="OperatorHintFamily.None"/>.</returns>
    internal static OperatorHintFamily ClassifyActionName(string name)
    {
      if (string.IsNullOrWhiteSpace(name))
        return OperatorHintFamily.None;

      if (ContainsToken(name, "печат"))
        return OperatorHintFamily.PrintList;
      if (ContainsToken(name, "габарит"))
        return OperatorHintFamily.BlankSize;
      if (ContainsToken(name, "PDF"))
        return OperatorHintFamily.PdfExport;
      if (ContainsToken(name, "DXF"))
        return OperatorHintFamily.DxfExport;
      if (ContainsToken(name, "реестр") || ContainsToken(name, "реестра"))
        return OperatorHintFamily.Registry;
      return OperatorHintFamily.None;
    }

    /// <summary>
    /// Приоритет семей по набору «горящих» проб документа: документные важнее host-global (реестра).
    /// Порядок возврата: габарит заготовки → PDF → DXF → файл пакетной печати → реестр.
    /// Габарит — предпосылка корректного DXF-экспорта: при пустых/невалидных ссылках
    /// Толщина/Длина/Ширина экспорт DXF или печать дали бы некорректный результат, поэтому
    /// при горящей BlankSize-пробе подсвечиваем сначала вычисление габарита.
    /// </summary>
    /// <param name="blankSize">Горит проба габарита заготовки (ссылки Толщина/Длина/Ширина).</param>
    /// <param name="pdf">Горит PDF-проба.</param>
    /// <param name="dxf">Горит DXF-проба.</param>
    /// <param name="printList">Горит FLIST-проба сборки.</param>
    /// <param name="registry">Горит проба целостности реестра.</param>
    /// <returns>Предпочтительная семья либо <see cref="OperatorHintFamily.None"/>.</returns>
    internal static OperatorHintFamily ResolvePreferredFamily(
        bool blankSize, bool pdf, bool dxf, bool printList, bool registry)
    {
      // Габарит заготовки — предпосылка DXF-экспорта, важнее документного экспорта и реестра.
      if (blankSize)
        return OperatorHintFamily.BlankSize;
      // Документные пробы важнее host-global (реестра), если горят одновременно.
      if (pdf)
        return OperatorHintFamily.PdfExport;
      if (dxf)
        return OperatorHintFamily.DxfExport;
      if (printList)
        return OperatorHintFamily.PrintList;
      if (registry)
        return OperatorHintFamily.Registry;
      return OperatorHintFamily.None;
    }

    /// <summary>Поиск подстроки-токена без учёта регистра.</summary>
    /// <param name="text">Исходный текст.</param>
    /// <param name="token">Искомый токен.</param>
    /// <returns><c>true</c>, если токен встречается в тексте.</returns>
    private static bool ContainsToken(string text, string token)
    {
      return text.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
    }
  }
}
