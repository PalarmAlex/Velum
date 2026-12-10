using System;
using System.Collections.Generic;

namespace Velum.UI.ProductRegistry
{
  /// <summary>
  /// Лёгкий (in-memory, без FS и COM) флот-скан FLIST по зеркалу реестра.
  /// Только при полном проходе (нет активного документа).
  /// <para>
  /// Зеркала FlistFileExists и FlistOutdated заполняются при сохранении сборки
  /// (VelumProductRegistryFlistMirrorSync). Сканер читает только их — файлы не поднимаются.
  /// Полный проход выполняется целиком в одном кванте (как DuplicateDesignationScanner).
  /// </para>
  /// <para>
  /// Метрика «Реестр: проблемы FLIST» горит, если хотя бы одна запись имеет
  /// проблемное зеркало (null — не проверялось, пропускаем). Записи со свойством
  /// «Нужен чертеж = Нет» не учитываются: пакет чертежей для них не требуется.
  /// </para>
  /// </summary>
  internal static class VelumProductRegistryFlistFleetScanner
  {
    internal static readonly VelumProductRegistryProblemKind[] FlistKinds =
    {
      VelumProductRegistryProblemKind.FlistFileMissing,
      VelumProductRegistryProblemKind.FlistOutdated
    };

    /// <summary>
    /// Выполняет проход реестра по зеркалам FLIST. Весь проход в одном кванте.
    /// Возвращает true при завершённом проходе.
    /// </summary>
    internal static bool Tick(
        VelumProductRegistryStore store,
        ref bool passActive)
    {
      if (store == null)
        return false;

      IReadOnlyList<VelumProductItem> items = store.GetAllItems();
      if (items.Count == 0)
      {
        if (passActive)
        {
          CommitAllPending();
          passActive = false;
        }
        return true;
      }

      if (!passActive)
      {
        passActive = true;
        BeginAllPending();
      }

      foreach (VelumProductItem item in items)
      {
        if (item == null || item.Id <= 0)
          continue;

        VelumProductRegistryProblemEntry problem;
        if (TryEvaluate(item, out problem))
          VelumProductRegistryProblemCache.UpsertPending(problem);
      }

      CommitAllPending();
      passActive = false;
      return true;
    }

    /// <summary>
    /// Точечная перепроверка одной записи (после правки зеркал).
    /// </summary>
    internal static void RevalidateItem(VelumProductItem item, bool writePending)
    {
      if (item == null || item.Id <= 0)
        return;

      foreach (VelumProductRegistryProblemKind kind in FlistKinds)
        VelumProductRegistryProblemCache.Remove(item.Id, kind);

      VelumProductRegistryProblemEntry problem;
      if (TryEvaluate(item, out problem))
      {
        if (writePending)
          VelumProductRegistryProblemCache.UpsertPending(problem);
        else
          VelumProductRegistryProblemCache.Upsert(problem);
      }
    }

    private static bool TryEvaluate(
        VelumProductItem item,
        out VelumProductRegistryProblemEntry problem)
    {
      problem = null;
      if (item == null)
        return false;

      VelumProductRegistryProblemKind? kind = VelumProductRegistryFlistRules.Classify(
          item.NeedDrawing, item.BatchPrint, item.FlistFileExists, item.FlistOutdated);
      if (!kind.HasValue)
        return false;

      problem = new VelumProductRegistryProblemEntry
      {
        ItemId = item.Id,
        Kind = kind.Value,
        Designation = item.Designation,
        Name = item.Name,
        FilePath = item.FilePath,
        Detail = VelumProductRegistryFlistRules.BuildDetail(kind.Value)
      };
      return true;
    }

    private static void BeginAllPending()
    {
      foreach (VelumProductRegistryProblemKind kind in FlistKinds)
        VelumProductRegistryProblemCache.BeginPendingPass(kind);
    }

    private static void CommitAllPending()
    {
      foreach (VelumProductRegistryProblemKind kind in FlistKinds)
        VelumProductRegistryProblemCache.CommitPendingPass(kind);
    }

    internal static void ClearAllKinds()
    {
      foreach (VelumProductRegistryProblemKind kind in FlistKinds)
        VelumProductRegistryProblemCache.RemoveAllOfKind(kind);
    }

    internal static void DiscardPending()
    {
      foreach (VelumProductRegistryProblemKind kind in FlistKinds)
        VelumProductRegistryProblemCache.DiscardPendingPass(kind);
    }

    /// <summary>
    /// Считает число проблем FLIST в кэше (для метрики).
    /// </summary>
    internal static int CountProblems()
    {
      int count = 0;
      foreach (VelumProductRegistryProblemKind kind in FlistKinds)
      {
        count += VelumProductRegistryProblemCache.CountKindIncludingPending(kind);
      }
      return count;
    }
  }
}