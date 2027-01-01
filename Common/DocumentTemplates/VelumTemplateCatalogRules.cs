using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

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

    /// <summary>Текст типа документа в файле каталога (<c>part</c>/<c>assembly</c>/<c>drawing</c>).</summary>
    internal static string ToDocumentTypeText(VelumTemplateDocumentType type)
    {
      switch (type)
      {
        case VelumTemplateDocumentType.Part:
          return "part";
        case VelumTemplateDocumentType.Assembly:
          return "assembly";
        case VelumTemplateDocumentType.Drawing:
          return "drawing";
        default:
          return "unknown";
      }
    }

    /// <summary>Разбирает текст типа документа из файла каталога в <see cref="VelumTemplateDocumentType"/>.</summary>
    internal static VelumTemplateDocumentType ParseDocumentType(string value)
    {
      string v = (value ?? string.Empty).Trim().ToLowerInvariant();
      if (v == "part") return VelumTemplateDocumentType.Part;
      if (v == "assembly") return VelumTemplateDocumentType.Assembly;
      if (v == "drawing") return VelumTemplateDocumentType.Drawing;
      return VelumTemplateDocumentType.Unknown;
    }

    /// <summary>
    /// Приводит идентификатор шаблона к ключу реестра: строчные буквы, вместо пробелов
    /// и иных недопустимых символов — подчёркивание. Пустой результат — <c>string.Empty</c>.
    /// </summary>
    internal static string NormalizeTemplateId(string templateId)
    {
      string source = (templateId ?? string.Empty).Trim().ToLowerInvariant();
      if (source.Length == 0)
        return string.Empty;

      var builder = new StringBuilder(source.Length);
      foreach (char c in source)
      {
        if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.')
          builder.Append(c);
        else
          builder.Append('_');
      }

      string result = builder.ToString().Trim('_');
      while (result.Contains("__"))
        result = result.Replace("__", "_");
      return result;
    }

    /// <summary>
    /// Вычисляет следующий числовой идентификатор шаблона: максимум из занятых id,
    /// которые читаются как целое число, плюс единица. Нечисловые (легаси) id — вида
    /// <c>вал_1</c> — в счётчике не участвуют, но и не конфликтуют (числовой ключ никогда
    /// не совпадёт со строковым). Пустой набор занятых id → <c>"1"</c>.
    /// </summary>
    /// <param name="takenIds">Уже занятые идентификаторы шаблонов.</param>
    /// <returns>Строковое представление следующего числа (шаг 1).</returns>
    internal static string ComputeNextTemplateId(IEnumerable<string> takenIds)
    {
      long max = 0;
      if (takenIds != null)
      {
        foreach (string id in takenIds)
        {
          string trimmed = (id ?? string.Empty).Trim();
          if (trimmed.Length == 0)
            continue;
          long value;
          if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
              && value > max)
            max = value;
        }
      }

      return (max + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Строит свободный идентификатор шаблона: к базовому имени добавляет счётчик
    /// (<c>base_2</c>, <c>base_3</c>, …), пока ключ не станет уникальным.
    /// </summary>
    /// <param name="baseId">Желаемый идентификатор (нормализуется).</param>
    /// <param name="takenIds">Уже занятые идентификаторы (сравнение без учёта регистра).</param>
    internal static string BuildUniqueTemplateId(string baseId, IEnumerable<string> takenIds)
    {
      string normalized = NormalizeTemplateId(baseId);
      if (normalized.Length == 0)
        normalized = "template";

      var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      if (takenIds != null)
      {
        foreach (string id in takenIds)
        {
          if (!string.IsNullOrWhiteSpace(id))
            taken.Add(id.Trim());
        }
      }

      if (!taken.Contains(normalized))
        return normalized;

      for (int suffix = 2; suffix < 1000; suffix++)
      {
        string candidate = normalized + "_" + suffix.ToString(CultureInfo.InvariantCulture);
        if (!taken.Contains(candidate))
          return candidate;
      }

      return normalized + "_" + Guid.NewGuid().ToString("N").Substring(0, 8);
    }

    /// <summary>
    /// Строит базовый идентификатор шаблона по имени файла шаблона (без папок, без расширения:
    /// <c>Вал.prtdot</c> → <c>Вал</c>, нормализуется). Пустой результат — <c>string.Empty</c>
    /// (идентификатор желателен из файла, а не из имени записи).
    /// </summary>
    internal static string SuggestTemplateId(string templateFile)
    {
      string value = (templateFile ?? string.Empty).Trim();
      if (value.Length == 0)
        return string.Empty;

      string fileName;
      try
      {
        fileName = Path.GetFileNameWithoutExtension(value);
        // У шаблонов два расширения (Вал.prtdot → после первого среза остаётся «Вал.prt»).
        string lower = fileName.ToLowerInvariant();
        if (lower.EndsWith(".prt", StringComparison.Ordinal)
            || lower.EndsWith(".asm", StringComparison.Ordinal)
            || lower.EndsWith(".drw", StringComparison.Ordinal))
          fileName = Path.GetFileNameWithoutExtension(fileName);
      }
      catch
      {
        return string.Empty;
      }

      return NormalizeTemplateId(fileName);
    }

    /// <summary>
    /// Делает путь к файлу шаблона относительным корня каталога шаблонов (в реестре хранятся
    /// только относительные пути). Путь вне каталога или некорректный возвращается без изменений.
    /// </summary>
    /// <param name="templatesRoot">Корень каталога шаблонов (<c>TemplatesFolderPath</c>).</param>
    /// <param name="path">Полный или относительный путь к файлу шаблона.</param>
    internal static string MakeTemplateFileRelative(string templatesRoot, string path)
    {
      string value = (path ?? string.Empty).Trim();
      if (value.Length == 0)
        return string.Empty;

      string root = (templatesRoot ?? string.Empty).Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
      if (root.Length == 0)
        return NormalizePathSeparators(value);

      string full;
      try
      {
        full = Path.IsPathRooted(value) ? value : Path.Combine(root, value);
      }
      catch
      {
        return NormalizePathSeparators(value);
      }

      string sep = Path.DirectorySeparatorChar.ToString();
      string fullTrimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
      if (string.Equals(fullTrimmed, root, StringComparison.OrdinalIgnoreCase))
        return string.Empty;

      if (fullTrimmed.Length <= root.Length + 1
          || !fullTrimmed.StartsWith(root + sep, StringComparison.OrdinalIgnoreCase))
        return NormalizePathSeparators(value);

      return NormalizePathSeparators(fullTrimmed.Substring(root.Length + 1));
    }

    /// <summary>Определяет тип документа по расширению файла шаблона (для подстановки в карточке).</summary>
    internal static VelumTemplateDocumentType DetectDocumentTypeByExtension(string templateFile)
    {
      string ext = Path.GetExtension((templateFile ?? string.Empty).Trim()).ToLowerInvariant();
      switch (ext)
      {
        case ".prtdot":
        case ".sldprt":
          return VelumTemplateDocumentType.Part;
        case ".asmdot":
        case ".sldasm":
          return VelumTemplateDocumentType.Assembly;
        case ".drwdot":
        case ".slddrw":
          return VelumTemplateDocumentType.Drawing;
        default:
          return VelumTemplateDocumentType.Unknown;
      }
    }

    /// <summary>Отображаемое имя по файлу шаблона (имя без расширения).</summary>
    internal static string SuggestDisplayName(string templateFile)
    {
      string value = (templateFile ?? string.Empty).Trim();
      if (value.Length == 0)
        return string.Empty;

      try
      {
        return Path.GetFileNameWithoutExtension(value);
      }
      catch
      {        return string.Empty;
      }
    }

    /// <summary>
    /// Расширения растровых рисунков, которые показываются в предпросмотре шаблона.
    /// PNG предпочтителен (без потерь, прозрачность), JPG/BMP/GIF/TIFF поддерживаются
    /// «как есть» средствами GDI+ без внешних кодеков.
    /// </summary>
    internal static readonly string[] SupportedImageExtensions =
    {
      ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff"
    };

    /// <summary>Фильтр <see cref="System.Windows.Forms.OpenFileDialog"/> для выбора рисунка шаблона.</summary>
    internal static string ImageFileFilter
    {
      get
      {
        return "Изображения (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff)|"
            + "*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff|"
            + "PNG (*.png)|*.png|Все файлы (*.*)|*.*";
      }
    }

    /// <summary>
    /// true — у пути расширение из <see cref="SupportedImageExtensions"/>
    /// (регистронезависимо). Пустой путь или неизвестное расширение — false.
    /// </summary>
    internal static bool IsSupportedImageFile(string path)
    {
      string value = (path ?? string.Empty).Trim();
      if (value.Length == 0)
        return false;

      string ext;
      try
      {
        ext = Path.GetExtension(value).ToLowerInvariant();
      }
      catch
      {
        return false;
      }

      for (int i = 0; i < SupportedImageExtensions.Length; i++)
      {
        if (string.Equals(ext, SupportedImageExtensions[i], StringComparison.Ordinal))
          return true;
      }
      return false;
    }

    private static string NormalizePathSeparators(string path)
    {
      return (path ?? string.Empty).Trim().Replace('/', Path.DirectorySeparatorChar);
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

    /// <summary>
    /// Нормализует полное имя геометрического размера для <c>Get/SetParameterValue</c>.
    /// SolidWorks ожидает имя строго вида <c>D&lt;номер&gt;@&lt;фича&gt;</c> (например
    /// <c>D1@Эскиз1</c>). Прежний сервис шаблонов (и чтение из сборок) могло сохранить имя
    /// с приписанным телом/документом: <c>D1@Эскиз1@Деталь1.Part</c> или
    /// <c>D1@Эскиз1.Деталь1</c>. Такое имя через <c>SetParameterValue</c> не резолвится,
    /// и деталь создавалась с дефолтными размерами. Отсекаем всё после имени фичи:
    /// оставляем первые два сегмента по <c>@</c>, из второго убираем хвост после первой
    /// <c>.</c> (имя тела/расширение). Имена без <c>@</c> (например свойства) — как есть.
    /// Точка внутри ИМЕНИ размера («Коэф. смещения@Листовой металл») не затрагивается —
    /// она в первом сегменте; имена фич листового металла («Листовой металл») точек не содержат.
    /// </summary>
    internal static string NormalizeDimensionName(string name)
    {
      string value = (name ?? string.Empty).Trim();
      if (value.Length == 0 || value.IndexOf('@') < 0)
        return value;

      string[] parts = value.Split('@');
      string dimension = parts[0].Trim();
      string feature = parts.Length > 1 ? parts[1].Trim() : string.Empty;

      int dot = feature.IndexOf('.');
      if (dot >= 0)
        feature = feature.Substring(0, dot).Trim();

      if (dimension.Length == 0)
        return value;
      if (feature.Length == 0)
        return dimension;
      return dimension + "@" + feature;
    }

    /// <summary>
    /// Разбирает левую часть строки уравнения менеджера уравнений SolidWorks
    /// (<c>IEquationMgr.Equation[i]</c>) в имя параметра:
    /// <c>"Толщина@Листовой металл"=2</c> → <c>Толщина@Листовой металл</c> (имя в кавычках);
    /// без кавычек — текст до <c>=</c>. Результат нормализуется
    /// (<see cref="NormalizeDimensionName"/>). Пустая строка/только «=» → пустая строка.
    /// </summary>
    /// <param name="equation">Полная строка уравнения.</param>
    /// <returns>Имя параметра левой части или пустая строка.</returns>
    internal static string ParseEquationParameterName(string equation)
    {
      string text = (equation ?? string.Empty).Trim();
      if (text.Length == 0)
        return string.Empty;

      int eq = text.IndexOf('=');
      string left = eq >= 0 ? text.Substring(0, eq) : text;
      left = left.Trim();

      if (left.Length >= 2 && left[0] == '"')
      {
        int close = left.IndexOf('"', 1);
        if (close > 1)
          left = left.Substring(1, close - 1);
      }

      return NormalizeDimensionName(left.Trim());
    }

    /// <summary>
    /// Имена свойств листового металла → имена свойств определения фичи
    /// (<c>ISheetMetalFeatureData</c>). Ключ — имя параметра до <c>@</c> (русское из UI
    /// SolidWorks или английское), регистр не учитывается.
    /// </summary>
    private static readonly Dictionary<string, string> SheetMetalPropertyByLocalizedName =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
          { "Толщина", "Thickness" },
          { "Радиус гиба", "BendRadius" },
          { "K-фактор", "KFactor" },
          { "Гибка", "BendAllowance" },
          { "Коэф. смещения", "OffsetRatio" },
          { "Thickness", "Thickness" },
          { "Bend Radius", "BendRadius" },
          { "K-Factor", "KFactor" },
          { "Bend Allowance", "BendAllowance" },
          { "Offset Ratio", "OffsetRatio" }
        };

    /// <summary>
    /// Разбирает имя именованного параметра листового металла вида
    /// <c>Толщина@Листовой металл1</c> на имя свойства определения фичи и имя фичи.
    /// Такие параметры не являются размерами (у них нет <c>Dimension</c>), поэтому их
    /// нельзя читать/писать общими путями — нужен доступ через <c>GetDefinition</c>
    /// (см. случай 73).
    /// </summary>
    /// <param name="name">Имя параметра из карточки шаблона.</param>
    /// <param name="propertyName">Свойство <c>ISheetMetalFeatureData</c> или пустая строка.</param>
    /// <param name="featureName">Имя фичи листового металла или пустая строка.</param>
    /// <returns>true — имя относится к параметру листового металла.</returns>
    internal static bool TryParseSheetMetalParameter(
        string name, out string propertyName, out string featureName)
    {
      propertyName = string.Empty;
      featureName = string.Empty;

      string value = (name ?? string.Empty).Trim();
      int at = value.IndexOf('@');
      if (at <= 0 || at >= value.Length - 1)
        return false;

      string prefix = value.Substring(0, at).Trim();
      string mapped;
      if (!SheetMetalPropertyByLocalizedName.TryGetValue(prefix, out mapped))
        return false;

      propertyName = mapped;
      featureName = value.Substring(at + 1).Trim();
      return featureName.Length > 0;
    }

    /// <summary>Максимальная длина читаемого имени виртуального компонента в дереве сборки.</summary>
    internal const int MaxVirtualComponentNameLength = 64;

    /// <summary>
    /// Приводит имя шаблона к допустимому имени компонента в дереве сборки
    /// (<c>IComponent2.Name2</c>): обрезает пробелы, заменяет недопустимые символы
    /// на <c>_</c> и ограничивает длину (<see cref="MaxVirtualComponentNameLength"/>).
    /// Пустой вход → пустая строка (вызывающий подставляет запасное имя).
    /// </summary>
    /// <param name="raw">Исходное имя (отображаемое имя или идентификатор шаблона).</param>
    /// <returns>Санфицированное имя или пустая строка.</returns>
    internal static string SanitizeVirtualComponentName(string raw)
    {
      string value = (raw ?? string.Empty).Trim();
      if (value.Length == 0)
        return string.Empty;

      foreach (char invalid in Path.GetInvalidFileNameChars())
        value = value.Replace(invalid, '_');

      if (value.Length > MaxVirtualComponentNameLength)
        value = value.Substring(0, MaxVirtualComponentNameLength).TrimEnd('_').TrimEnd();

      return value;
    }

    /// <summary>
    /// Выбирает базовое имя нового компонента сборки: автоназначенное имя КБ важнее
    /// отображаемого имени шаблона (документ по шаблону не должен оставаться с именем
    /// шаблона, если автоназначение определилось). Пустые варианты пропускаются.
    /// </summary>
    /// <param name="autoBaseName">Автоназначенное имя новой детали (может быть null).</param>
    /// <param name="displayName">Отображаемое имя записи каталога шаблонов.</param>
    /// <param name="templateId">Идентификатор записи каталога (запасной вариант).</param>
    /// <returns>Санитизированное имя; «Компонент», если все варианты пусты.</returns>
    internal static string ResolveVirtualComponentBaseName(
        string autoBaseName, string displayName, string templateId)
    {
      string name = SanitizeVirtualComponentName(autoBaseName);
      if (name.Length > 0)
        return name;

      name = SanitizeVirtualComponentName(displayName);
      if (name.Length > 0)
        return name;

      name = SanitizeVirtualComponentName(templateId);
      return name.Length > 0 ? name : "Компонент";
    }

    /// <summary>
    /// Строит уникальное имя компонента для дерева сборки: базовое имя, а если оно
    /// занято — суффиксы <c>-2</c>, <c>-3</c> … (сравнение без учёта регистра).
    /// SolidWorks при коллизии <c>Name2</c> может переименовать компонент сам
    /// непредсказуемо, поэтому уникальность обеспечиваем до записи.
    /// </summary>
    /// <param name="baseName">Желаемое базовое имя (уже санфицированное).</param>
    /// <param name="takenNames">Имена компонентов, уже присутствующих в сборке.</param>
    /// <returns>Свободное имя.</returns>
    internal static string BuildUniqueVirtualComponentName(string baseName, IEnumerable<string> takenNames)
    {
      string baseValue = (baseName ?? string.Empty).Trim();
      if (baseValue.Length == 0)
        baseValue = "Компонент";

      var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      if (takenNames != null)
      {
        foreach (string name in takenNames)
        {
          if (!string.IsNullOrWhiteSpace(name))
            taken.Add(name.Trim());
        }
      }

      if (!taken.Contains(baseValue))
        return baseValue;

      for (int i = 2; i < 1000; i++)
      {
        string candidate = baseValue + "-" + i.ToString(CultureInfo.InvariantCulture);
        if (!taken.Contains(candidate))
          return candidate;
      }

      return baseValue + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
    }

    /// <summary>
    /// Отделяет буквенный код в начале описания параметра от текста:
    /// <c>Ш: ширина</c> → код <c>Ш</c>, текст <c>ширина</c>.
    /// Кодом считается последовательность из 1–6 букв (любого алфавита) перед двоеточием;
    /// пробелы вокруг двоеточия в код не входят.
    /// </summary>
    /// <param name="description">Текущее описание параметра.</param>
    /// <param name="code">Найденный код или пустая строка.</param>
    /// <param name="text">Текст после двоеточия (или всё описание, если кода нет).</param>
    /// <returns>true — описание начинается с кода перед <c>:</c>.</returns>
    internal static bool TrySplitDescriptionCode(
        string description, out string code, out string text)
    {
      code = string.Empty;
      text = (description ?? string.Empty).Trim();

      int colon = text.IndexOf(':');
      if (colon <= 0)
        return false;

      string prefix = text.Substring(0, colon).Trim();
      if (prefix.Length == 0 || prefix.Length > MaxDescriptionCodeLength)
        return false;

      // Код = буквы, цифры и дефис («П1», «Д-12»); чистые цифры («12») кодом не считаются.
      bool hasLetter = false;
      foreach (char c in prefix)
      {
        if (char.IsLetter(c))
          hasLetter = true;
        else if (!char.IsDigit(c) && c != '-')
          return false;
      }

      if (!hasLetter)
        return false;

      code = prefix;
      text = text.Substring(colon + 1).Trim();
      return true;
    }

    /// <summary>Максимальная длина буквенного кода в описании параметра.</summary>
    private const int MaxDescriptionCodeLength = 6;

    /// <summary>
    /// Обновляет текст описания параметра смыслом из справочника, сохраняя буквенный код:
    /// <c>Ш: ширина</c> + смысл <c>длина</c> → <c>Ш: длина</c>. Если кода в описании нет,
    /// описание заменяется смыслом целиком.
    /// </summary>
    /// <param name="description">Текущее описание параметра (может быть пустым).</param>
    /// <param name="meaning">Новый смысл из справочника кодов.</param>
    /// <returns>Описание с сохранённым кодом либо просто <paramref name="meaning"/>.</returns>
    internal static string ApplyMeaningToDescription(string description, string meaning)
    {
      string value = (meaning ?? string.Empty).Trim();

      string code;
      string text;
      if (TrySplitDescriptionCode(description, out code, out text))
        return code + ": " + value;

      return value;
    }

    /// <summary>
    /// Формирует предложение миграции описания параметра по ВСЕМ токенам его имени:
    /// имя разбирается по грамматике справочника (<see cref="TryParseParameterName"/>),
    /// ожидаемое описание собирается из смыслов всех разобранных кодов
    /// (<see cref="BuildParameterDescriptionFromCodes"/>) и сравнивается с текущим.
    /// Для составного имени <c>dia_in</c> ожидаемое описание — «диаметр внутренний»
    /// (смыслы <c>dia</c> + <c>in</c> через пробел), а не «диаметр» по одному первому коду.
    /// </summary>
    /// <param name="fullName">Полное имя параметра (например <c>dia_in@Эскиз1</c>).</param>
    /// <param name="currentDescription">Текущее описание параметра.</param>
    /// <param name="repository">Репозиторий справочника токенов.</param>
    /// <param name="proposed">Предлагаемое описание (смыслы всех токенов; буквенный код сохраняется).</param>
    /// <returns>true — имя разбирается, описание непустое и отличается от ожидаемого.</returns>
    /// <remarks>
    /// Сравнение регистронезависимое и с нормализацией пробелов: «Диаметр внутренний»
    /// и «диаметр  внутренний» ожидаемому описанию соответствуют — миграция не нужна.
    /// Имена, не разбираемые по грамматике (легаси <c>D1@Эскиз1</c>), предложения не дают:
    /// статус «не парсится» — не ошибка (E224).
    /// </remarks>
    internal static bool TryBuildDescriptionMigrationSuggestion(
        string fullName,
        string currentDescription,
        VelumTemplateTokenRepository repository,
        out string proposed)
    {
      proposed = string.Empty;

      string current = (currentDescription ?? string.Empty).Trim();
      if (current.Length == 0)
        return false;

      List<string> codes;
      if (!TryParseParameterName(fullName, repository, out codes) || codes.Count == 0)
        return false;

      var meanings = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
      foreach (string code in codes)
      {
        VelumTemplateToken token = repository.GetByCode(code);
        if (token == null)
          continue;

        string meaning = (token.Meaning ?? string.Empty).Trim();
        if (meaning.Length == 0)
          continue;

        meanings[token.Code] = meaning;
      }

      string expected = BuildParameterDescriptionFromCodes(codes, meanings);
      if (expected.Length == 0)
        return false;

      // Буквенный код в описании («П1: полка 1») сохраняется — меняется только текст после «:».
      string suggestion = ApplyMeaningToDescription(current, expected);

      if (DescriptionsEquivalent(current, expected))
        return false;

      proposed = suggestion;
      return true;
    }

    /// <summary>
    /// Сравнивает описание с ожидаемым смыслом без учёта регистра и кратности пробелов:
    /// буквенный код («П1: …») не учитывается — сравнивается только текстовая часть.
    /// </summary>
    /// <param name="current">Текущее описание параметра.</param>
    /// <param name="expected">Ожидаемое описание (смыслы всех токенов имени).</param>
    /// <returns>true — описания эквивалентны, миграция не требуется.</returns>
    private static bool DescriptionsEquivalent(string current, string expected)
    {
      string curText;
      string curCode;
      TrySplitDescriptionCode(current, out curCode, out curText);

      string expText;
      string expCode;
      TrySplitDescriptionCode(expected, out expCode, out expText);

      return string.Equals(
          NormalizeSpacing(curText),
          NormalizeSpacing(expText),
          System.StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Нормализует пробелы в тексте описания: сжимает повторы в один, обрезает края.</summary>
    /// <param name="value">Исходный текст.</param>
    /// <returns>Текст с одинарными пробелами.</returns>
    private static string NormalizeSpacing(string value)
    {
      string text = (value ?? string.Empty).Trim();
      if (text.Length == 0)
        return string.Empty;

      var sb = new StringBuilder(text.Length);
      bool pendingSpace = false;
      foreach (char c in text)
      {
        if (char.IsWhiteSpace(c))
        {
          pendingSpace = sb.Length > 0;
          continue;
        }

        if (pendingSpace)
          sb.Append(' ');
        pendingSpace = false;
        sb.Append(c);
      }

      return sb.ToString();
    }

    /// <summary>
    /// Собирает имя параметра из выбранных кодов: непустые коды склеиваются
    /// через разделитель из конвенций (<c>conventions.delimiter</c>) в порядке следования
    /// (см. соглашение об именах параметров).
    /// </summary>
    /// <param name="codes">Коды из списков формы (пустые/пробельные элементы пропускаются).</param>
    /// <param name="delimiter">Разделитель частей имени (пустая строка → <c>_</c>).</param>
    /// <returns>Имя вида <c>len</c>, <c>len_lnk</c> или <c>dia_hol_a</c> (последний сегмент — индексный суффикс; пустая строка — кодов нет).</returns>
    internal static string BuildParameterNameFromCodes(
        IEnumerable<string> codes,
        string delimiter = "_")
    {
      string sep = string.IsNullOrEmpty(delimiter) ? "_" : delimiter;
      var parts = new List<string>();
      if (codes != null)
      {
        foreach (string code in codes)
        {
          string value = (code ?? string.Empty).Trim();
          if (value.Length == 0)
            continue;
          parts.Add(value);
        }
      }

      return string.Join(sep, parts);
    }

    /// <summary>
    /// Собирает описание параметра из смыслов, соответствующих выбранным кодам:
    /// непустые смыслы склеиваются через пробел в том же порядке.
    /// </summary>
    /// <param name="codes">Выбранные коды (в том же порядке, что и при сборке имени).</param>
    /// <param name="meaningsByCode">Справочник «код → смысл» (<see cref="VelumTemplateParameterCodes"/>).</param>
    /// <returns>Описание вида <c>длина слева</c> (пустая строка — смыслов нет).</returns>
    internal static string BuildParameterDescriptionFromCodes(
        IEnumerable<string> codes, IDictionary<string, string> meaningsByCode)
    {
      var parts = new List<string>();
      if (codes != null && meaningsByCode != null)
      {
        foreach (string code in codes)
        {
          string key = (code ?? string.Empty).Trim();
          if (key.Length == 0)
            continue;

          string meaning;
          if (!meaningsByCode.TryGetValue(key, out meaning))
            continue;

          string value = (meaning ?? string.Empty).Trim();
          if (value.Length == 0)
            continue;
          parts.Add(value);
        }
      }

      return string.Join(" ", parts);
    }

    /// <summary>
    /// Валидирует собранное имя параметра по грамматике справочника токенов: первый сегмент
    /// обязан быть токеном <c>kind=type</c>; последующие сегменты — токены справочника без
    /// повторов; последний сегмент, совпадающий с <c>conventions.indexSuffixes</c>, — индекс и
    /// допускается только после сегмента-сущности (имя собирается как
    /// <c>type → entity → qualifier → индекс</c>). Сегмент, не найденный в словаре и не входящий
    /// в whitelist индексных суффиксов, отклоняется (защита от программной сборки имени).
    /// </summary>
    /// <param name="name">Собранное имя параметра (часть до <c>@</c>, например <c>dia_hol_a</c>).</param>
    /// <param name="repository">Репозиторий справочника токенов.</param>
    /// <param name="error">Сообщение о нарушении грамматики или <c>null</c>.</param>
    /// <returns>true — имя соответствует грамматике.</returns>
    /// <remarks>
    /// Валидация дублирует правила формы («Индекс» недоступен без сущности, список индексов
    /// ограничен whitelist) на случай программной сборки имени вне формы. Разбор уже сохранённых
    /// имён — отдельная операция (<see cref="TryParseParameterName"/>): там неизвестный сегмент —
    /// статус «не парсится», а не ошибка.
    /// </remarks>
    internal static bool TryValidateParameterName(
        string name,
        VelumTemplateTokenRepository repository,
        out string error)
    {
      error = null;

      if (repository == null || !repository.IsLoaded)
      {
        error = "Справочник токенов не загружен: имя не может быть проверено.";
        return false;
      }

      string value = (name ?? string.Empty).Trim();
      if (value.Length == 0)
      {
        error = "Имя параметра не может быть пустым.";
        return false;
      }

      string delimiter = repository.GetDelimiter();
      string[] parts = value.Split(new[] { delimiter }, StringSplitOptions.None);
      List<string> indexSuffixes = repository.GetIndexSuffixes();

      bool entitySeen = false;
      var usedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

      for (int i = 0; i < parts.Length; i++)
      {
        string part = (parts[i] ?? string.Empty).Trim();
        if (part.Length == 0)
        {
          error = "Имя параметра содержит пустой сегмент.";
          return false;
        }

        bool isLast = i == parts.Length - 1;

        // Последний сегмент, совпадающий с индексным суффиксом (conventions.parseRule), — индекс:
        // допустим только после сущности (правило «индекс только после сущности»).
        if (isLast && parts.Length >= 2 && IsIndexSuffix(indexSuffixes, part))
        {
          if (!entitySeen)
          {
            error = "Индекс допускается только после сущности.";
            return false;
          }

          continue;
        }

        VelumTemplateToken token = repository.GetByCode(part);
        if (token == null)
        {
          error = "Сегмент «" + part + "» не найден в справочнике токенов и не входит "
              + "в список индексных суффиксов (conventions.indexSuffixes).";
          return false;
        }

        if (i == 0 && token.Kind != VelumTemplateTokenKind.Type)
        {
          error = "Имя параметра должно начинаться с типа: сегмент «" + part
              + "» — не токен kind=type.";
          return false;
        }

        if (!usedCodes.Add(token.Code))
        {
          error = "Код «" + token.Code + "» повторяется в имени параметра.";
          return false;
        }

        if (token.Kind == VelumTemplateTokenKind.Entity)
          entitySeen = true;
      }

      return true;
    }

    /// <summary>Проверяет, что сегмент имени совпадает с одним из whitelisted индексных суффиксов.</summary>
    /// <param name="indexSuffixes">Список суффиксов из <c>conventions.indexSuffixes</c>.</param>
    /// <param name="segment">Сегмент имени (сравнение без учёта регистра).</param>
    /// <returns>true — сегмент входит в whitelist индексных суффиксов.</returns>
    private static bool IsIndexSuffix(List<string> indexSuffixes, string segment)
    {
      if (indexSuffixes == null)
        return false;

      string value = (segment ?? string.Empty).Trim();
      if (value.Length == 0)
        return false;

      foreach (string suffix in indexSuffixes)
      {
        if (string.Equals(suffix, value, StringComparison.OrdinalIgnoreCase))
          return true;
      }

      return false;
    }

    /// <summary>
    /// Разбирает имя параметра по грамматике справочника токенов: <c>type → entity → qualifier → индекс</c>
    /// (разделитель из конвенций). Последний сегмент, совпадающий с элементом
    /// <c>conventions.indexSuffixes</c>, трактуется как индекс (<c>conventions.parseRule</c>):
    /// он не является токеном словаря, в подборе ролей не участвует и в <paramref name="codes"/>
    /// не попадает (у суффиксов нет смысла). Имя парсится, если первый сегмент — токен
    /// <c>kind=type</c>, остальные сегменты — токены <c>kind=entity</c>/<c>qualifier</c> без повторов,
    /// в фиксированном порядке ролей. Имена вне словаря (легаси) — «не парсятся».
    /// </summary>
    /// <param name="fullName">Полное имя параметра (например <c>dia_hol_a@Эскиз1</c>).</param>
    /// <param name="repository">Репозиторий справочника токенов.</param>
    /// <param name="codes">Разобранные коды в порядке тип → сущность → уточнитель, без индекса (пусто — имя не парсится).</param>
    /// <returns>true — имя разбирается по справочнику.</returns>
    internal static bool TryParseParameterName(
        string fullName,
        VelumTemplateTokenRepository repository,
        out List<string> codes)
    {
      codes = new List<string>();
      if (repository == null || !repository.IsLoaded)
        return false;

      string namePart = (fullName ?? string.Empty).Trim();
      int at = namePart.IndexOf('@');
      if (at >= 0)
        namePart = namePart.Substring(0, at);
      if (namePart.Length == 0)
        return false;

      string delimiter = repository.GetDelimiter();
      string[] parts = namePart.Split(new[] { delimiter }, StringSplitOptions.None);
      List<string> indexSuffixes = repository.GetIndexSuffixes();

      // Индексный суффикс (conventions.parseRule): последний сегмент, совпадающий с элементом
      // indexSuffixes, — индекс, а не токен словаря. Отсекается до подбора ролей; без него
      // имя «dia_hol_a» не разбиралось и переименование в файле шаблона пропускалось (случай 160).
      // Синхронно с TryValidateParameterName: индекс допустим после любого осмысленного
      // префикса (type, type_entity или type_entity_qualifier); одиночный «a» именем не является.
      // Отсечён только последний сегмент: «dia_hol_a_b» не парсится — «b» останется неизвестным.
      int tokenPartCount = parts.Length;
      if (tokenPartCount >= 2 && IsIndexSuffix(indexSuffixes, parts[tokenPartCount - 1]))
        tokenPartCount--;

      if (tokenPartCount == 0)
        return false;

      // Роли в фиксированном порядке: type → entity → qualifier. Промежуточная роль
      // опциональна: сегменты сопоставляются с ролями по порядку, пропуская роли, которых
      // в имени нет («dia_in» = type + qualifier без entity); повтор роли недопустим.
      var roleOrder = new[]
      {
        VelumTemplateTokenKind.Type,
        VelumTemplateTokenKind.Entity,
        VelumTemplateTokenKind.Qualifier
      };

      var usedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      int roleIndex = 0;
      for (int i = 0; i < tokenPartCount; i++)
      {
        string code = (parts[i] ?? string.Empty).Trim();
        if (code.Length == 0)
          return false;

        // Подбор ближайшей подходящей роли для сегмента (роли не повторяются).
        int matchedRole = -1;
        for (int r = roleIndex; r < roleOrder.Length; r++)
        {
          VelumTemplateToken candidate = repository.GetByCode(code);
          if (candidate != null && candidate.Kind == roleOrder[r])
          {
            matchedRole = r;
            break;
          }
        }

        if (matchedRole < 0)
          return false;

        VelumTemplateToken token = repository.GetByCode(code);
        if (!usedCodes.Add(token.Code))
          return false;

        codes.Add(token.Code);
        roleIndex = matchedRole + 1;
      }

      // Первый сегмент обязан быть типом: имя не может начинаться с сущности/уточнителя.
      return codes.Count > 0 && codes[0] != null;
    }

    /// <summary>
    /// Делит полное имя параметра на часть до <c>@</c> (код имени, например <c>dia_in</c>)
    /// и суффикс после <c>@</c> (имя фичи, например <c>@Эскиз1</c>). Суффикс нужен для
    /// переименования размера в файле шаблона: новое имя = новое код-имя + прежний суффикс.
    /// </summary>
    /// <param name="fullName">Полное имя параметра (например <c>D1@Эскиз1</c>).</param>
    /// <param name="namePart">Часть до <c>@</c> (пустая строка, если <c>@</c> нет и имя пустое).</param>
    /// <param name="featureSuffix">Суффикс после <c>@</c> вместе с <c>@</c> (пустая строка, если <c>@</c> нет).</param>
    internal static void TrySplitDimensionName(string fullName, out string namePart, out string featureSuffix)
    {
      string value = (fullName ?? string.Empty).Trim();
      int at = value.IndexOf('@');
      if (at < 0)
      {
        namePart = value;
        featureSuffix = string.Empty;
        return;
      }

      namePart = value.Substring(0, at).Trim();
      featureSuffix = value.Substring(at);
    }

    /// <summary>
    /// Проверяет уникальность нового полного имени параметра среди имён других параметров.
    /// Сравнение — по нормализованному имени (<see cref="NormalizeDimensionName"/>)
    /// без учёта регистра; пустое имя недопустимо.
    /// </summary>
    /// <param name="newName">Новое полное имя параметра (например <c>len_lnk@Эскиз1</c>).</param>
    /// <param name="otherNames">Полные имена других параметров шаблона (редактируемый исключён).</param>
    /// <param name="error">Сообщение о коллизии или <c>null</c>.</param>
    /// <returns>true — имя свободно.</returns>
    internal static bool TryValidateParameterNameUnique(
        string newName, IEnumerable<string> otherNames, out string error)
    {
      error = null;

      string value = (newName ?? string.Empty).Trim();
      if (value.Length == 0)
      {
        error = "Имя параметра не может быть пустым.";
        return false;
      }

      string key = NormalizeDimensionName(value);

      if (otherNames != null)
      {
        foreach (string other in otherNames)
        {
          string candidate = (other ?? string.Empty).Trim();
          if (candidate.Length == 0)
            continue;

          if (!string.Equals(NormalizeDimensionName(candidate), key, StringComparison.OrdinalIgnoreCase))
            continue;

          error = "Параметр с именем «" + candidate + "» уже есть в шаблоне. "
              + "Полное имя параметра должно быть уникальным.";
          return false;
        }
      }

      return true;
    }

    /// <summary>
    /// Имя временного каталога, в который <c>VelumTemplateDocumentFactory</c> сохраняет
    /// деталь-шаблон перед вставкой в сборку как виртуальной.
    /// </summary>
    internal const string TemporaryTemplateFolderName = "VelumTemplates";

    /// <summary>
    /// true — путь указывает на временный файл детали-шаблона
    /// (<c>&lt;tempRoot&gt;\VelumTemplates\&lt;id&gt;_&lt;guid&gt;.sldprt</c>), который создаётся
    /// только для вставки в сборку и удаляется сразу после <c>MakeVirtual2</c>.
    /// Для таких файлов служебные свойства (ExternalId) не записываются: имя временного
    /// файла — случайный GUID, и оно не должно «залипать» в виртуальном компоненте
    /// (настоящий ExternalId запишется при сохранении под нормальным именем).
    /// </summary>
    /// <param name="path">Путь сохранения документа (из события сохранения).</param>
    /// <param name="tempRoot">Корень временного каталога (<c>Path.GetTempPath()</c>).</param>
    /// <returns>true — это временный файл детали-шаблона.</returns>
    internal static bool IsTemporaryTemplatePartPath(string path, string tempRoot)
    {
      string file = (path ?? string.Empty).Trim();
      if (file.Length == 0)
        return false;

      if (!string.Equals(Path.GetExtension(file), ".sldprt", StringComparison.OrdinalIgnoreCase))
        return false;

      string dir;
      try
      {
        dir = Path.GetDirectoryName(file);
      }
      catch
      {
        return false;
      }

      if (string.IsNullOrWhiteSpace(dir))
        return false;

      string root = (tempRoot ?? string.Empty).Trim();
      if (root.Length == 0)
        return false;

      string expectedDir = Path.Combine(root, TemporaryTemplateFolderName);
      return string.Equals(
          NormalizeDir(dir),
          NormalizeDir(expectedDir),
          StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Убирает завершающий разделитель каталога для корректного сравнения путей.</summary>
    private static string NormalizeDir(string dir)
    {
      string value = (dir ?? string.Empty).Trim();
      while (value.Length > 0 &&
             (value[value.Length - 1] == Path.DirectorySeparatorChar ||
              value[value.Length - 1] == Path.AltDirectorySeparatorChar))
      {
        value = value.Substring(0, value.Length - 1);
      }

      return value;
    }
  }
}
