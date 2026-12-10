using System;
using System.Collections.Generic;

namespace Velum.UI.ProductRegistry
{
  /// <summary>
  /// Чистые (без COM и файловой системы) правила зеркала FLIST: по снимкам
  /// <see cref="VelumProductItem.FlistFileExists"/> и <see cref="VelumProductItem.FlistOutdated"/>
  /// решают, есть ли проблема и какая. Зеркала пишет синхронизатор при сохранении сборки
  /// (момент, когда состав сборки уже просканирован в COM), а фоновый скан читает
  /// только их — файлы не поднимаются и не сканируются.
  /// </summary>
  internal static class VelumProductRegistryFlistRules
  {
    /// <summary>
    /// Вид проблемы по зеркалам FLIST с учётом флагов «Нужен чертеж» и «Пакетная печать» сборки.
    /// Если сборке чертёж не нужен (<paramref name="needDrawing"/> = false) или она исключена
    /// из пакетной печати (<paramref name="batchPrint"/> = false), пакет чертежей для неё
    /// не требуется — проблему не ставим.
    /// </summary>
    /// <param name="needDrawing">Зеркало «Нужен чертеж» сборки (true — пакет требуется).</param>
    /// <param name="batchPrint">Зеркало «Пакетная печать» сборки (true — участвует в пакете).</param>
    /// <param name="fileExists">Зеркало «файл пакетной печати существует» (null — не проверялось).</param>
    /// <param name="outdated">Зеркало «состав расходится со сборкой» (null — не проверялось).</param>
    /// <returns>Вид проблемы либо null.</returns>
    internal static VelumProductRegistryProblemKind? Classify(
        bool needDrawing, bool batchPrint, bool? fileExists, bool? outdated)
    {
      // «Нужен чертеж = Нет» или «Пакетная печать = Нет» — FLIST для этой сборки
      // не собирается, метрику не учитываем.
      if (!needDrawing || !batchPrint)
        return null;
      return Classify(fileExists, outdated);
    }

    /// <summary>
    /// Вид проблемы по зеркалам FLIST или <c>null</c>, если проблемы нет.
    /// Приоритет: отсутствие файла важнее устаревания состава.
    /// </summary>
    /// <param name="fileExists">Зеркало «файл пакетной печати существует» (null — не проверялось).</param>
    /// <param name="outdated">Зеркало «состав расходится со сборкой» (null — не проверялось).</param>
    /// <returns>Вид проблемы либо null.</returns>
    internal static VelumProductRegistryProblemKind? Classify(bool? fileExists, bool? outdated)
    {
      // null — снимок не снят (старая запись до миграции или сборка не сохранялась):
      // по недостоверному зеркалу проблему не ставим.
      if (!fileExists.HasValue)
        return null;

      if (!fileExists.Value)
        return VelumProductRegistryProblemKind.FlistFileMissing;

      // Файл есть: проверяем только зафиксированное расхождение состава.
      if (outdated == true)
        return VelumProductRegistryProblemKind.FlistOutdated;

      return null;
    }

    /// <summary>Пояснение для формы проблем по зеркалам FLIST.</summary>
    /// <param name="kind">Вид проблемы (из <c>Classify</c>).</param>
    /// <returns>Текст для столбца «Проблема».</returns>
    internal static string BuildDetail(VelumProductRegistryProblemKind kind)
    {
      switch (kind)
      {
        case VelumProductRegistryProblemKind.FlistFileMissing:
          return "Файл пакетной печати отсутствует";
        case VelumProductRegistryProblemKind.FlistOutdated:
          return "Состав файла пакетной печати расходится со сборкой";
        default:
          return string.Empty;
      }
    }

    /// <summary>
    /// Снимок зеркал по результату синхронизации: файл есть/нет и (если есть)
    /// расходится ли состав. Для отсутствующего файла расхождение не имеет смысла — null.
    /// </summary>
    /// <param name="fileExists">Существует ли файл на момент sync.</param>
    /// <param name="diffIsEmpty">Совпадает ли состав (true — расхождения нет).</param>
    /// <returns>Пара зеркал (fileExists, outdated).</returns>
    internal static (bool fileExists, bool? outdated) BuildSnapshot(bool fileExists, bool diffIsEmpty)
    {
      if (!fileExists)
        return (false, null);
      return (true, !diffIsEmpty);
    }
  }
}
