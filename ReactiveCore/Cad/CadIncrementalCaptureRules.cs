using System;
using System.Collections.Generic;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Чистые правила инкрементального съёма истории построения для CadOps-канала.
  /// </summary>
  /// <remarks>
  /// Съём по требованию (нажатие «Отправить») должен дописывать в лог только те операции,
  /// которых там ещё нет: оператор рисует эскиз, нажимает «Отправить», затем делает
  /// вытяжку и нажимает снова — второй заход обязан добавить <c>feature.extrude</c>.
  /// <para>
  /// Операции дерева SolidWorks идут в порядке построения и достраиваются в конец,
  /// поэтому «что уже записано» — это начальный отрезок последовательности дерева.
  /// Сопоставление идёт по самой последовательности операций (<c>sketch.create</c>,
  /// <c>feature.extrude</c>, <c>feature.cut</c>), а не по идентификаторам фич:
  /// <c>IFeature.Name2</c> оператор может переименовать, <c>IFeature.Id</c> между
  /// сессиями не стабилен.
  /// </para>
  /// Класс не зависит от COM и SolidWorks — покрывается регрессионными тестами
  /// (<c>tests\CadIncrementalCaptureRulesTests.cs</c>).
  /// </remarks>
  internal static class CadIncrementalCaptureRules
  {
    /// <summary>
    /// Возвращает длину общего начального отрезка последовательностей операций.
    /// </summary>
    /// <param name="treeOps">Операции в порядке обхода дерева фич.</param>
    /// <param name="writtenOps">Операции, уже записанные в лог сессии.</param>
    /// <returns>
    /// Число совпавших первых элементов; 0 — если начало разошлось (например,
    /// оператор удалил ранее записанную операцию).
    /// </returns>
    internal static int CommonPrefixLength(IList<string> treeOps, IList<string> writtenOps)
    {
      if (treeOps == null || writtenOps == null)
        return 0;

      int limit = Math.Min(treeOps.Count, writtenOps.Count);
      int i = 0;
      while (i < limit && string.Equals(treeOps[i], writtenOps[i], StringComparison.Ordinal))
        i++;

      return i;
    }

    /// <summary>
    /// Выбирает индексы операций дерева, которых ещё нет в логе сессии.
    /// </summary>
    /// <param name="treeOps">Операции в порядке обхода дерева фич.</param>
    /// <param name="writtenOps">Операции, уже записанные в лог сессии.</param>
    /// <returns>
    /// Индексы <paramref name="treeOps"/>, начиная с хвоста после общего отрезка
    /// (порядок дерева сохраняется). Пустой список — снимать нечего.
    /// </returns>
    /// <remarks>
    /// Хвост, а не «все несовпавшие»: если оператор удалил середину дерева,
    /// повторная запись старых операций нарушила бы порядок, заданный §3.2.
    /// </remarks>
    internal static List<int> SelectNewOperationIndices(IList<string> treeOps, IList<string> writtenOps)
    {
      var result = new List<int>();
      if (treeOps == null)
        return result;

      int start = CommonPrefixLength(treeOps, writtenOps);
      for (int i = start; i < treeOps.Count; i++)
        result.Add(i);

      return result;
    }

    /// <summary>
    /// Возвращает индекс новой операции, которой назначается отпечаток геометрии.
    /// </summary>
    /// <param name="newIndices">Индексы новых операций съёма в порядке записи.</param>
    /// <returns>
    /// Индекс последней новой операции (<c>newIndices</c> — последний элемент) либо
    /// <c>-1</c>, если записывать нечего.
    /// </returns>
    /// <remarks>
    /// Отпечаток обязан быть назначен <b>до</b> записи операции в лог:
    /// <see cref="CadSessionLogWriter.AppendOperation"/> сериализует запись сразу,
    /// поэтому «дописать» отпечаток в уже записанную операцию нельзя — в логе
    /// остался бы пустой <c>fingerprint_after</c> и повторный запуск звена не
    /// блокировался бы (E194). Носитель — последняя операция: реплей сравнивает
    /// последний непустой <c>fingerprint_after</c> (§3.2, §4).
    /// </remarks>
    internal static int ResolveFingerprintCarrierIndex(IList<int> newIndices)
    {
      if (newIndices == null || newIndices.Count == 0)
        return -1;

      return newIndices[newIndices.Count - 1];
    }

    /// <summary>
    /// Возвращает <c>Id</c> уже записанного эскиза по его порядковому номеру в дереве.
    /// </summary>
    /// <param name="writtenSketchIds">
    /// Id эскизов лога в порядке записи (<c>sk_001</c>, <c>sk_002</c>, …).
    /// </param>
    /// <param name="sketchOrdinal">Порядковый номер эскиза в дереве, 1-based.</param>
    /// <returns>
    /// Id эскиза или <see cref="string.Empty"/>, если он ещё не записан либо номер вышел
    /// за пределы списка. Пустая строка для операторов-фич означает «привязывать не к чему».
    /// </returns>
    /// <remarks>
    /// Нужен, потому что фича пишется с <c>from</c>-эскиза, а сам эскиз на этом заходе
    /// уже снят и повторно не снимается: без его <c>Id</c> вытяжка осталась бы без привязки.
    /// </remarks>
    internal static string ResolveWrittenSketchId(IList<string> writtenSketchIds, int sketchOrdinal)
    {
      if (writtenSketchIds == null)
        return string.Empty;

      if (sketchOrdinal < 1 || sketchOrdinal > writtenSketchIds.Count)
        return string.Empty;

      return writtenSketchIds[sketchOrdinal - 1] ?? string.Empty;
    }
  }
}