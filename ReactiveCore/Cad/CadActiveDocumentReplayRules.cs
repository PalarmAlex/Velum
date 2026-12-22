namespace Velum.ReactiveCore
{
  /// <summary>
  /// Правила выбора документа для исполнения слайса CadOps (фаза D, живой сдвиг стадии 3):
  /// в активном документе оператора (шаг достраивается в его окне) или в отдельном
  /// документе-реплее агента (фаза E/F, звено цепочки).
  /// </summary>
  /// <remarks>
  /// Чистые правила без COM — линкуются в тестовый проект. Выбор зависит только от трёх
  /// фактов, известных вызывающему: активна ли цепочка автоматизмов, является ли активный
  /// документ деталью и не помечен ли он как документ-реплей агента
  /// (<see cref="CadReplayDocumentMarker"/>).
  /// </remarks>
  internal static class CadActiveDocumentReplayRules
  {
    /// <summary>
    /// Исполнять ли слайс в активном документе оператора.
    /// </summary>
    /// <param name="isChainActive">
    /// Исполняется ли сейчас звено цепочки автоматизмов (фаза E/F). Звено цепочки реплеится
    /// в отдельном документе агента, чтобы состояние цепочки не смешивалось с моделью оператора.
    /// </param>
    /// <param name="isActivePartDocument">Является ли активный документ SolidWorks деталью.</param>
    /// <param name="activeDocumentTitle">
    /// Заголовок активного документа (<c>ModelDoc2.GetTitle()</c>); <c>null</c>/пусто — документа нет.
    /// </param>
    /// <returns><c>true</c> — слайс исполняется в активном документе оператора.</returns>
    internal static bool ShouldReplayInActiveDocument(
        bool isChainActive,
        bool isActivePartDocument,
        string activeDocumentTitle)
    {
      if (isChainActive)
        return false;

      if (!isActivePartDocument)
        return false;

      if (CadReplayDocumentMarker.IsReplayDocumentTitle(activeDocumentTitle))
        return false;

      return true;
    }
  }
}
