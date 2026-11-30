using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Чистые правила каталога шаблонов: дерево каталогов (перемещение, порядок, пути,
  /// фильтрация) и валидация значений параметров шаблона по объявленному типу.
  /// Без IO/COM/WinForms — линкуется в тестовый проект.
  /// </summary>
  internal static class VelumTemplateCatalogRules
  {
    /// <summary>Тип параметра «число».</summary>
    internal const string NumberType = "number";

    /// <summary>Тип параметра «текст».</summary>
    internal const string TextType = "text";

    /// <summary>
    /// Нормализует объявленный тип параметра к <see cref="NumberType"/> или <see cref="TextType"/>.
    /// Неизвестный/пустой тип считается текстовым.
    /// </summary>
    internal static string NormalizeParameterType(string type)
    {
      string v = (type ?? string.Empty).Trim().ToLowerInvariant();
      if (v.Length == 0)
        return TextType;
      if (v == NumberType || v == "int" || v == "integer" || v == "double" || v == "float")
        return NumberType;
      return TextType;
    }

    /// <summary>True — параметр числовой (по объявленному типу).</summary>
    internal static bool IsNumberParameter(string type)
    {
      return string.Equals(NormalizeParameterType(type), NumberType, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет значение параметра на соответствие типу.
    /// Пустая строка допустима для любого типа (значение не задано — дефолт шаблона).
    /// </summary>
    /// <param name="type">Объявленный тип параметра.</param>
    /// <param name="value">Введённое значение.</param>
    /// <param name="error">Сообщение об ошибке (null, если значение корректно).</param>
    /// <returns>true — значение соответствует типу.</returns>
    internal static bool TryValidateParameterValue(string type, string value, out string error)
    {
      error = null;
      string text = (value ?? string.Empty).Trim();
      if (text.Length == 0)
        return true;

      if (!IsNumberParameter(type))
        return true;

      double parsed;
      if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
        return true;
      if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
        return true;

      error = "Ожидается число (допустимы цифры, точка или запятая как разделитель).";
      return false;
    }

    /// <summary>
    /// Ищет каталог по идентификатору. <c>null</c>, если не найден.
    /// </summary>
    internal static VelumTemplateFolder FindFolder(IEnumerable<VelumTemplateFolder> folders, int folderId)
    {
      if (folders == null || folderId <= 0)
        return null;
      foreach (VelumTemplateFolder folder in folders)
      {
        if (folder != null && folder.Id == folderId)
          return folder;
      }
      return null;
    }

    /// <summary>
    /// Собирает идентификатор каталога и всех его потомков (обход в глубину).
    /// </summary>
    internal static List<int> CollectDescendantFolderIds(IEnumerable<VelumTemplateFolder> folders, int folderId)
    {
      var result = new List<int>();
      List<VelumTemplateFolder> list = folders == null
          ? new List<VelumTemplateFolder>()
          : folders.Where(f => f != null).ToList();
      if (folderId <= 0 || !list.Any(f => f.Id == folderId))
        return result;

      result.Add(folderId);
      var queue = new Queue<int>();
      queue.Enqueue(folderId);
      while (queue.Count > 0)
      {
        int current = queue.Dequeue();
        foreach (VelumTemplateFolder child in list.Where(f => f.ParentId == current))
        {
          if (result.Contains(child.Id))
            continue;
          result.Add(child.Id);
          queue.Enqueue(child.Id);
        }
      }
      return result;
    }

    /// <summary>
    /// Проверяет допустимость перемещения каталога в новый родитель.
    /// Нельзя переместить каталог в себя или в своего потомка (иначе дерево станет циклом).
    /// </summary>
    internal static bool CanMoveFolder(IEnumerable<VelumTemplateFolder> folders, int folderId, int newParentId)
    {
      if (folderId <= 0 || folderId == newParentId)
        return false;
      List<VelumTemplateFolder> list = folders == null
          ? new List<VelumTemplateFolder>()
          : folders.Where(f => f != null).ToList();
      if (!list.Any(f => f.Id == folderId))
        return false;
      if (newParentId != 0 && !list.Any(f => f.Id == newParentId))
        return false;
      if (newParentId == 0)
        return true;
      return !CollectDescendantFolderIds(list, folderId).Contains(newParentId);
    }

    /// <summary>
    /// Дочерние каталоги указанного родителя в порядке отображения
    /// (SortOrder, затем имя без учёта регистра, затем Id).
    /// </summary>
    internal static List<VelumTemplateFolder> GetChildFolders(IEnumerable<VelumTemplateFolder> folders, int parentId)
    {
      if (folders == null)
        return new List<VelumTemplateFolder>();
      return folders
          .Where(f => f != null && f.ParentId == parentId)
          .OrderBy(f => f.SortOrder)
          .ThenBy(f => f.NameTrimmed, StringComparer.CurrentCultureIgnoreCase)
          .ThenBy(f => f.Id)
          .ToList();
    }

    /// <summary>
    /// Полный путь каталога в дереве («Верхний / Вложенный»); пустая строка для корня.
    /// </summary>
    internal static string BuildFolderPath(IEnumerable<VelumTemplateFolder> folders, int folderId)
    {
      List<VelumTemplateFolder> list = folders == null
          ? new List<VelumTemplateFolder>()
          : folders.Where(f => f != null).ToList();
      var names = new List<string>();
      int guard = 0;
      int current = folderId;
      while (current > 0 && guard++ < 256)
      {
        VelumTemplateFolder folder = list.FirstOrDefault(f => f.Id == current);
        if (folder == null)
          break;
        names.Insert(0, folder.NameTrimmed);
        current = folder.ParentId;
      }
      return string.Join(" / ", names);
    }

    /// <summary>
    /// Переназначает SortOrder по порядку элементов списка (0, 1, 2, …).
    /// </summary>
    internal static void ApplySortOrderByIndex(IList<VelumTemplateFolder> siblings)
    {
      if (siblings == null)
        return;
      for (int i = 0; i < siblings.Count; i++)
      {
        if (siblings[i] != null)
          siblings[i].SortOrder = i;
      }
    }

    /// <summary>
    /// Сдвигает каталог внутри группы siblings на <paramref name="offset"/> позиций.
    /// </summary>
    /// <param name="siblings">Список siblings в текущем порядке отображения.</param>
    /// <param name="folderId">Перемещаемый каталог.</param>
    /// <param name="offset">Сдвиг: &lt; 0 — вверх, &gt; 0 — вниз.</param>
    /// <returns>true — порядок изменён.</returns>
    internal static bool TryMoveWithinSiblings(IList<VelumTemplateFolder> siblings, int folderId, int offset)
    {
      if (siblings == null || siblings.Count == 0 || offset == 0)
        return false;

      int index = -1;
      for (int i = 0; i < siblings.Count; i++)
      {
        if (siblings[i] != null && siblings[i].Id == folderId)
        {
          index = i;
          break;
        }
      }
      if (index < 0)
        return false;

      int target = index + offset;
      if (target < 0 || target >= siblings.Count)
        return false;

      VelumTemplateFolder moved = siblings[index];
      siblings.RemoveAt(index);
      siblings.Insert(target, moved);
      ApplySortOrderByIndex(siblings);
      return true;
    }

    /// <summary>
    /// Фильтр каталогов дерева по имени и описанию (вхождение подстроки без учёта регистра,
    /// непустые условия объединяются по И).
    /// </summary>
    internal static bool MatchesFolderFilter(VelumTemplateFolder folder, string nameFilter, string descriptionFilter)
    {
      if (folder == null)
        return false;

      string name = (nameFilter ?? string.Empty).Trim();
      string description = (descriptionFilter ?? string.Empty).Trim();
      if (name.Length == 0 && description.Length == 0)
        return true;

      if (name.Length > 0
          && folder.NameTrimmed.IndexOf(name, StringComparison.CurrentCultureIgnoreCase) < 0)
        return false;
      if (description.Length > 0
          && folder.DescriptionTrimmed.IndexOf(description, StringComparison.CurrentCultureIgnoreCase) < 0)
        return false;
      return true;
    }

    /// <summary>
    /// Фильтр шаблонов по идентификатору, имени и описанию (вхождение подстроки без учёта регистра).
    /// </summary>
    internal static bool MatchesTemplateFilter(VelumDocumentTemplateEntry entry, string filter)
    {
      if (entry == null)
        return false;

      string f = (filter ?? string.Empty).Trim();
      if (f.Length == 0)
        return true;

      return Contains(entry.TemplateIdTrimmed, f)
          || Contains(entry.DisplayNameTrimmed, f)
          || Contains(entry.DescriptionTrimmed, f);
    }

    /// <summary>
    /// Приводит дерево к корректному состоянию после загрузки: отбрасывает циклы и
    /// ссылки на отсутствующих родителей (поднимает узел на верхний уровень).
    /// Возвращает число исправленных узлов.
    /// </summary>
    internal static int RepairFolderTree(IList<VelumTemplateFolder> folders)
    {
      if (folders == null || folders.Count == 0)
        return 0;

      var byId = new Dictionary<int, VelumTemplateFolder>();
      foreach (VelumTemplateFolder folder in folders)
      {
        if (folder == null || folder.Id <= 0)
          continue;
        byId[folder.Id] = folder;
      }

      int repaired = 0;
      foreach (VelumTemplateFolder folder in byId.Values)
      {
        if (folder.ParentId == 0)
          continue;
        if (!byId.ContainsKey(folder.ParentId))
        {
          folder.ParentId = 0;
          repaired++;
          continue;
        }

        // Обход вверх: если встретили себя — цикл, поднимаем узел на верхний уровень.
        var visited = new HashSet<int> { folder.Id };
        int current = folder.ParentId;
        int guard = 0;
        while (current > 0 && guard++ < 256)
        {
          if (!visited.Add(current))
          {
            folder.ParentId = 0;
            repaired++;
            break;
          }
          VelumTemplateFolder parent;
          if (!byId.TryGetValue(current, out parent))
            break;
          current = parent.ParentId;
        }
      }

      return repaired;
    }

    private static bool Contains(string haystack, string needle)
    {
      return !string.IsNullOrEmpty(haystack)
          && haystack.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) >= 0;
    }
  }
}
