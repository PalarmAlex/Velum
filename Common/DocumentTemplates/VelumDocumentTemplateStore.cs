using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Velum.Configuration;
using Velum.ReactiveCore.Export;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Хранилище каталога шаблонов документов: дерево каталогов и записи шаблонов в
  /// <c>%ProgramData%\VELUM\Templates\document-templates.json</c>.
  /// </summary>
  /// <remarks>
  /// По аналогии с реестром документов (<c>VelumProductRegistryStore</c>) каталог хранит
  /// только раскладку: у записи шаблона есть <see cref="VelumDocumentTemplateEntry.FolderId"/>,
  /// а файл шаблона (<c>templateFile</c>) не перемещается и не переименовывается ни при
  /// создании, ни при перемещении, ни при удалении каталогов — меняются только ссылки.
  /// </remarks>
  internal sealed class VelumDocumentTemplateStore
  {
    private const string CatalogFileName = "document-templates.json";

    private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
    {
      Formatting = Formatting.Indented,
      NullValueHandling = NullValueHandling.Ignore
    };

    private readonly Dictionary<int, VelumTemplateFolder> _folders = new Dictionary<int, VelumTemplateFolder>();
    private readonly List<VelumDocumentTemplateEntry> _templates = new List<VelumDocumentTemplateEntry>();
    private int _nextFolderId = 1;
    private bool _dirty;

    /// <summary>Полный путь к файлу каталога шаблонов.</summary>
    internal static string CatalogFilePath
    {
      get
      {
        string root = VelumAppConfig.TemplatesFolderPath ?? string.Empty;
        return root.Length == 0 ? string.Empty : Path.Combine(root, CatalogFileName);
      }
    }

    /// <summary>Каталоги дерева (неупорядоченный набор).</summary>
    internal IEnumerable<VelumTemplateFolder> Folders => _folders.Values;

    /// <summary>Все записи шаблонов.</summary>
    internal IReadOnlyList<VelumDocumentTemplateEntry> Templates => _templates;

    /// <summary>
    /// Загружает каталог. Сбой чтения существующего файла — исключение
    /// <see cref="IOException"/> (данные в памяти и на диске не меняются).
    /// </summary>
    internal void Load()
    {
      string path = CatalogFilePath;
      _folders.Clear();
      _templates.Clear();
      _nextFolderId = 1;
      _dirty = false;

      if (string.IsNullOrEmpty(path))
        return;

      VelumPathExists.TryCreateDirectory(Path.GetDirectoryName(path) ?? string.Empty);

      ReadTextResult read = VelumPathExists.ReadAllTextWithStatus(path);
      if (read.Outcome == ReadTextOutcome.Failed)
      {
        throw new IOException(
            "Не удалось прочитать каталог шаблонов (" + path + "): " +
            "каталог недоступен или чтение не уложилось в таймаут. " +
            "Каталог в памяти не обновлён, файл на диске не изменён.");
      }

      if (read.Outcome == ReadTextOutcome.FileMissing)
      {
        BootstrapDefaultFolders();
        return;
      }

      CatalogDto dto;
      try
      {
        dto = JsonConvert.DeserializeObject<CatalogDto>(read.Content ?? string.Empty);
      }
      catch (JsonException ex)
      {
        throw new IOException(
            "Каталог шаблонов содержит некорректный JSON (" + path + "): " + ex.Message +
            ". Файл на диске не изменён.");
      }

      if (dto == null)
      {
        BootstrapDefaultFolders();
        return;
      }

      _nextFolderId = Math.Max(1, dto.nextFolderId);
      if (dto.folders != null)
      {
        foreach (FolderDto f in dto.folders)
        {
          if (f == null || f.id <= 0)
            continue;
          var folder = new VelumTemplateFolder
          {
            Id = f.id,
            ParentId = f.parentId,
            Name = string.IsNullOrWhiteSpace(f.name) ? "Каталог" : f.name.Trim(),
            Description = (f.description ?? string.Empty).Trim(),
            SortOrder = f.sortOrder
          };
          _folders[folder.Id] = folder;
          if (folder.Id >= _nextFolderId)
            _nextFolderId = folder.Id + 1;
        }
      }

      if (dto.templates != null)
      {
        foreach (TemplateDto t in dto.templates)
        {
          if (t == null || string.IsNullOrWhiteSpace(t.templateId))
            continue;
          _templates.Add(MapToEntry(t));
        }
      }

      bool repaired = VelumTemplateCatalogRules.RepairFolderTree(_folders.Values.ToList()) > 0;

      if (_folders.Count == 0)
      {
        BootstrapDefaultFolders();
        return;
      }

      // Ссылка на несуществующий каталог — поднимаем запись на верхний уровень.
      foreach (VelumDocumentTemplateEntry entry in _templates)
      {
        if (entry.FolderId > 0 && !_folders.ContainsKey(entry.FolderId))
        {
          entry.FolderId = 0;
          repaired = true;
        }
      }

      _dirty = repaired;
    }

    /// <summary>
    /// Загружает только записи шаблонов (без дерева каталогов) — для handler'ов рецептов,
    /// которым нужны исключительно <c>template_id</c>, путь и параметры.
    /// </summary>
    internal static IList<VelumDocumentTemplateEntry> LoadTemplatesOnly()
    {
      var store = new VelumDocumentTemplateStore();
      try
      {
        store.Load();
      }
      catch (IOException)
      {
        return new List<VelumDocumentTemplateEntry>();
      }
      return store._templates.ToList();
    }

    /// <summary>Сохраняет каталог на диск (атомарная запись через .tmp).</summary>
    internal void Save()
    {
      string path = CatalogFilePath;
      if (string.IsNullOrEmpty(path))
        return;

      VelumPathExists.TryCreateDirectory(Path.GetDirectoryName(path) ?? string.Empty);

      var dto = new CatalogDto
      {
        schemaVersion = "templates-catalog/2",
        nextFolderId = _nextFolderId,
        folders = _folders.Values
            .OrderBy(f => f.ParentId)
            .ThenBy(f => f.SortOrder)
            .ThenBy(f => f.Id)
            .Select(f => new FolderDto
            {
              id = f.Id,
              parentId = f.ParentId,
              name = f.Name,
              description = f.Description,
              sortOrder = f.SortOrder
            })
            .ToList(),
        templates = _templates
            .OrderBy(t => t.FolderId)
            .ThenBy(t => t.DisplayNameTrimmed, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(t => t.TemplateIdTrimmed, StringComparer.OrdinalIgnoreCase)
            .Select(MapToDto)
            .ToList()
      };

      WriteJsonAtomic(path, dto);
      _dirty = false;
    }

    /// <summary>Сбрасывает флаг изменений после сохранения вручную.</summary>
    internal bool IsDirty => _dirty;

    /// <summary>Каталог по идентификатору; <c>null</c>, если не найден.</summary>
    internal VelumTemplateFolder GetFolder(int folderId)
    {
      VelumTemplateFolder folder;
      return _folders.TryGetValue(folderId, out folder) ? folder : null;
    }

    /// <summary>Дочерние каталоги в порядке отображения.</summary>
    internal IReadOnlyList<VelumTemplateFolder> GetChildFolders(int parentId)
    {
      return VelumTemplateCatalogRules.GetChildFolders(_folders.Values, parentId);
    }

    /// <summary>Полный путь каталога в дереве.</summary>
    internal string GetFolderPath(int folderId)
    {
      return VelumTemplateCatalogRules.BuildFolderPath(_folders.Values, folderId);
    }

    /// <summary>Записи выбранного каталога (без вложенных).</summary>
    internal IReadOnlyList<VelumDocumentTemplateEntry> GetTemplatesInFolder(int folderId)
    {
      return _templates.Where(t => t.FolderId == folderId).ToList();
    }

    /// <summary>Записи каталога и всех вложенных каталогов.</summary>
    internal IReadOnlyList<VelumDocumentTemplateEntry> GetTemplatesInFolderTree(int folderId)
    {
      if (folderId <= 0)
        return _templates.ToList();

      List<int> ids = VelumTemplateCatalogRules.CollectDescendantFolderIds(_folders.Values, folderId);
      if (ids.Count == 0)
        return new List<VelumDocumentTemplateEntry>();
      return _templates.Where(t => ids.Contains(t.FolderId)).ToList();
    }

    /// <summary>Добавляет каталог; сохраняет файл, если <paramref name="persist"/>.</summary>
    internal VelumTemplateFolder AddFolder(int parentId, string name, bool persist = true)
    {
      if (parentId != 0 && !_folders.ContainsKey(parentId))
        throw new InvalidOperationException("Родительский каталог не найден.");

      var folder = new VelumTemplateFolder
      {
        Id = _nextFolderId++,
        ParentId = parentId,
        Name = string.IsNullOrWhiteSpace(name) ? "Новый каталог" : name.Trim(),
        Description = string.Empty,
        SortOrder = GetChildFolders(parentId).Count
      };
      _folders[folder.Id] = folder;
      _dirty = true;
      if (persist)
        Save();
      return folder;
    }

    /// <summary>Переименовывает каталог (файлы шаблонов не трогаются).</summary>
    internal void RenameFolder(int folderId, string name)
    {
      VelumTemplateFolder folder = GetFolder(folderId);
      if (folder == null)
        return;

      string trimmed = (name ?? string.Empty).Trim();
      if (trimmed.Length == 0)
        return;
      if (string.Equals(folder.Name, trimmed, StringComparison.Ordinal))
        return;

      folder.Name = trimmed;
      _dirty = true;
      Save();
    }

    /// <summary>Задаёт описание каталога.</summary>
    internal void SetFolderDescription(int folderId, string description)
    {
      VelumTemplateFolder folder = GetFolder(folderId);
      if (folder == null)
        return;

      string trimmed = (description ?? string.Empty).Trim();
      if (string.Equals(folder.Description ?? string.Empty, trimmed, StringComparison.Ordinal))
        return;

      folder.Description = trimmed;
      _dirty = true;
      Save();
    }

    /// <summary>
    /// Перемещает каталог в новый родитель. Записи шаблонов остаются в своих каталогах —
    /// перепривязка не требуется (ссылка хранится в <c>FolderId</c> каталога).
    /// </summary>
    internal bool MoveFolder(int folderId, int newParentId)
    {
      VelumTemplateFolder folder = GetFolder(folderId);
      if (folder == null)
        return false;
      if (!VelumTemplateCatalogRules.CanMoveFolder(_folders.Values, folderId, newParentId))
        return false;
      if (folder.ParentId == newParentId)
        return true;

      folder.ParentId = newParentId;
      folder.SortOrder = GetChildFolders(newParentId).Count(f => f.Id != folderId);
      _dirty = true;
      Save();
      return true;
    }

    /// <summary>Сдвигает каталог внутри группы siblings на <paramref name="offset"/> позиций.</summary>
    internal bool MoveFolderRelative(int folderId, int offset)
    {
      VelumTemplateFolder folder = GetFolder(folderId);
      if (folder == null)
        return false;

      List<VelumTemplateFolder> siblings = GetChildFolders(folder.ParentId).ToList();
      if (!VelumTemplateCatalogRules.TryMoveWithinSiblings(siblings, folderId, offset))
        return false;

      _dirty = true;
      Save();
      return true;
    }

    /// <summary>
    /// Удаляет каталог вместе с вложенными. Записи шаблонов не удаляются: они
    /// перепривязываются к родительскому каталогу удаляемого (ссылки сохраняются).
    /// </summary>
    internal int DeleteFolderCascade(int folderId)
    {
      VelumTemplateFolder folder = GetFolder(folderId);
      if (folder == null)
        return 0;

      int targetParentId = folder.ParentId;
      if (targetParentId > 0 && !_folders.ContainsKey(targetParentId))
        targetParentId = 0;

      List<int> toDelete = VelumTemplateCatalogRules.CollectDescendantFolderIds(_folders.Values, folderId);
      if (toDelete.Count == 0)
        return 0;

      int moved = 0;
      foreach (VelumDocumentTemplateEntry entry in _templates)
      {
        if (!toDelete.Contains(entry.FolderId))
          continue;
        entry.FolderId = targetParentId;
        moved++;
      }

      foreach (int id in toDelete)
        _folders.Remove(id);

      if (_folders.Count == 0)
        BootstrapDefaultFolders();

      _dirty = true;
      Save();
      return moved;
    }

    /// <summary>
    /// Перепривязывает запись шаблона к другому каталогу (drag&amp;drop в списке).
    /// Файл шаблона и параметры не меняются.
    /// </summary>
    internal bool MoveTemplate(string templateId, int folderId)
    {
      if (folderId != 0 && !_folders.ContainsKey(folderId))
        return false;

      VelumDocumentTemplateEntry entry = FindById(templateId);
      if (entry == null)
        return false;
      if (entry.FolderId == folderId)
        return true;

      entry.FolderId = folderId;
      _dirty = true;
      Save();
      return true;
    }

    /// <summary>
    /// Добавляет запись шаблона в каталог (файл на диске не создаётся и не копируется —
    /// реестр хранит только ссылку). <paramref name="entry.TemplateId"/> должен быть пуст
    /// или свободен; при пустом идентификаторе он проставляется автоматически как
    /// следующий по порядку числовой id (шаг 1 — см. <see cref="VelumTemplateCatalogRules.ComputeNextTemplateId"/>).
    /// </summary>
    /// <param name="entry">Заполненная карточка шаблона.</param>
    /// <param name="persist">Сохранить файл каталога сразу.</param>
    /// <returns>Сохранённая запись (с итоговым <c>TemplateId</c>).</returns>
    /// <exception cref="InvalidOperationException">Идентификатор занят или карточка некорректна.</exception>
    internal VelumDocumentTemplateEntry AddTemplate(VelumDocumentTemplateEntry entry, bool persist = true)
    {
      if (entry == null)
        throw new ArgumentNullException(nameof(entry));

      string name = entry.DisplayNameTrimmed;
      if (name.Length == 0)
        throw new InvalidOperationException("Не задано имя шаблона.");
      if (entry.FolderId != 0 && !_folders.ContainsKey(entry.FolderId))
        throw new InvalidOperationException("Каталог шаблонов не найден.");

      string requested = VelumTemplateCatalogRules.NormalizeTemplateId(entry.TemplateId);
      string id = requested.Length == 0
          ? VelumTemplateCatalogRules.ComputeNextTemplateId(TemplateIds())
          : requested;

      if (FindById(id) != null)
        throw new InvalidOperationException(
            "Шаблон с идентификатором «" + id + "» уже есть в каталоге. Идентификатор должен быть уникальным.");

      entry.TemplateId = id;
      entry.DisplayName = name;
      entry.Description = entry.DescriptionTrimmed;
      entry.TemplateFile = entry.TemplateFile == null
          ? string.Empty
          : entry.TemplateFile.Trim().Replace('/', Path.DirectorySeparatorChar);
      entry.ImageFile = entry.ImageFile == null
          ? string.Empty
          : entry.ImageFile.Trim().Replace('/', Path.DirectorySeparatorChar);
      _templates.Add(entry);
      _dirty = true;
      if (persist)
        Save();
      return entry;
    }

    /// <summary>
    /// Обновляет существующую запись шаблона (по <paramref name="templateId"/>).
    /// Файл шаблона на диске не трогается — меняются только поля ссылки в каталоге.
    /// </summary>
    /// <param name="templateId">Идентификатор обновляемой записи.</param>
    /// <param name="values">Новые значения полей (имя, описание, тип, файл, каталог, параметры).</param>
    /// <param name="persist">Сохранить файл каталога сразу.</param>
    /// <returns>true — запись обновлена.</returns>
    internal bool UpdateTemplate(string templateId, VelumDocumentTemplateEntry values, bool persist = true)
    {
      VelumDocumentTemplateEntry entry = FindById(templateId);
      if (entry == null || values == null)
        return false;

      string name = values.DisplayNameTrimmed;
      if (name.Length == 0)
        throw new InvalidOperationException("Не задано имя шаблона.");
      if (values.FolderId != 0 && !_folders.ContainsKey(values.FolderId))
        throw new InvalidOperationException("Каталог шаблонов не найден.");

      string newId = VelumTemplateCatalogRules.NormalizeTemplateId(values.TemplateId);
      if (newId.Length > 0
          && !string.Equals(newId, entry.TemplateIdTrimmed, StringComparison.OrdinalIgnoreCase))
      {
        if (FindById(newId) != null)
          throw new InvalidOperationException(
              "Шаблон с идентификатором «" + newId + "» уже есть в каталоге. Идентификатор должен быть уникальным.");
        entry.TemplateId = newId;
      }

      entry.DisplayName = name;
      entry.Description = values.DescriptionTrimmed;
      entry.DocumentType = values.DocumentType;
      entry.TemplateFile = values.TemplateFile == null
          ? string.Empty
          : values.TemplateFile.Trim().Replace('/', Path.DirectorySeparatorChar);
      entry.ImageFile = values.ImageFile == null
          ? string.Empty
          : values.ImageFile.Trim().Replace('/', Path.DirectorySeparatorChar);
      entry.FolderId = values.FolderId;
      entry.Parameters = values.Parameters ?? new List<VelumTemplateParameter>();

      _dirty = true;
      if (persist)
        Save();
      return true;
    }

    /// <summary>
    /// Удаляет запись из каталога шаблонов. Файл шаблона на диске не удаляется и не изменяется.
    /// </summary>
    /// <param name="templateId">Идентификатор записи.</param>
    /// <param name="persist">Сохранить файл каталога сразу.</param>
    /// <returns>true — запись удалена.</returns>
    internal bool DeleteTemplate(string templateId, bool persist = true)
    {
      VelumDocumentTemplateEntry entry = FindById(templateId);
      if (entry == null)
        return false;

      _templates.Remove(entry);
      _dirty = true;
      if (persist)
        Save();
      return true;
    }

    /// <summary>Занятые идентификаторы шаблонов (для проверки уникальности в карточке).</summary>
    internal IEnumerable<string> TemplateIds()
    {
      return _templates.Select(t => t.TemplateIdTrimmed);
    }

    /// <summary>Ищет запись шаблона по идентификатору.</summary>
    internal VelumDocumentTemplateEntry FindById(string templateId)
    {
      string trimmed = (templateId ?? string.Empty).Trim();
      if (trimmed.Length == 0)
        return null;
      return _templates.FirstOrDefault(
          t => string.Equals(t.TemplateIdTrimmed, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Создаёт каталоги по умолчанию (Детали / Сборки / Чертёж) и раскладывает по ним
    /// существующие записи — только когда дерево отсутствует (первый запуск или старый формат).
    /// </summary>
    private void BootstrapDefaultFolders()
    {
      var part = AddFolderInternal("Детали");
      var assembly = AddFolderInternal("Сборки");
      var drawing = AddFolderInternal("Чертежи");

      foreach (VelumDocumentTemplateEntry entry in _templates)
      {
        switch (entry.DocumentType)
        {
          case VelumTemplateDocumentType.Part:
            entry.FolderId = part.Id;
            break;
          case VelumTemplateDocumentType.Assembly:
            entry.FolderId = assembly.Id;
            break;
          case VelumTemplateDocumentType.Drawing:
            entry.FolderId = drawing.Id;
            break;
        }
      }

      _dirty = true;
    }

    private VelumTemplateFolder AddFolderInternal(string name)
    {
      var folder = new VelumTemplateFolder
      {
        Id = _nextFolderId++,
        ParentId = 0,
        Name = name,
        Description = string.Empty,
        SortOrder = GetChildFolders(0).Count
      };
      _folders[folder.Id] = folder;
      return folder;
    }

    private static VelumDocumentTemplateEntry MapToEntry(TemplateDto dto)
    {
      var entry = new VelumDocumentTemplateEntry
      {
        TemplateId = (dto.templateId ?? string.Empty).Trim(),
        FolderId = dto.folderId,
        DisplayName = (dto.displayName ?? string.Empty).Trim(),
        Description = (dto.description ?? string.Empty).Trim(),
        DocumentType = VelumTemplateCatalogRules.ParseDocumentType(dto.documentType),
        TemplateFile = (dto.templateFile ?? string.Empty).Trim(),
        ImageFile = (dto.imageFile ?? string.Empty).Trim()
      };

      if (dto.parameters != null)
      {
        foreach (ParamDto p in dto.parameters)
        {
          if (p == null || string.IsNullOrWhiteSpace(p.name))
            continue;
          // Ранние версии сервиса сохраняли имя размера с хвостом тела/документа
          // («D1@Эскиз1@Деталь1.Part»); при загрузке нормализуем, чтобы карточка
          // показывала «D1@Эскиз1» (см. случай 68). Имена без «@» не меняются.
          var parameter = new VelumTemplateParameter(
              VelumTemplateCatalogRules.NormalizeDimensionName(p.name.Trim()),
              (p.description ?? string.Empty).Trim(),
              VelumTemplateCatalogRules.NormalizeParameterType(p.type),
              p.defaultValue ?? string.Empty);
          parameter.NotParsed = p.notParsed;
          entry.Parameters.Add(parameter);
        }
      }

      return entry;
    }

    private static TemplateDto MapToDto(VelumDocumentTemplateEntry entry)
    {
      return new TemplateDto
      {
        templateId = entry.TemplateIdTrimmed,
        folderId = entry.FolderId,
        displayName = entry.DisplayNameTrimmed,
        description = entry.DescriptionTrimmed,
        documentType = VelumTemplateCatalogRules.ToDocumentTypeText(entry.DocumentType),
        templateFile = (entry.TemplateFile ?? string.Empty).Trim(),
        imageFile = (entry.ImageFile ?? string.Empty).Trim(),
        parameters = (entry.Parameters ?? new List<VelumTemplateParameter>())
            .Where(p => p != null && p.NameTrimmed.Length > 0)
            .Select(p => new ParamDto
            {
              name = p.NameTrimmed,
              description = p.DescriptionTrimmed,
              type = VelumTemplateCatalogRules.NormalizeParameterType(p.Type),
              defaultValue = p.DefaultValue ?? string.Empty,
              notParsed = p.NotParsed
            })
            .ToList()
      };
    }

    private static string ToDocTypeText(VelumTemplateDocumentType type)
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

    private static VelumTemplateDocumentType ParseDocType(string value)
    {
      string v = (value ?? string.Empty).Trim().ToLowerInvariant();
      if (v == "part") return VelumTemplateDocumentType.Part;
      if (v == "assembly") return VelumTemplateDocumentType.Assembly;
      if (v == "drawing") return VelumTemplateDocumentType.Drawing;
      return VelumTemplateDocumentType.Unknown;
    }

    private static void WriteJsonAtomic(string path, object value)
    {
      string json = JsonConvert.SerializeObject(value, JsonSettings);
      string tempPath = path + ".tmp";
      if (!VelumPathExists.WriteAllTextWithTimeout(tempPath, json))
        throw new IOException(
            "Не удалось записать временный файл каталога шаблонов (каталог недоступен по таймауту): " + tempPath);

      // Живой файл подменяем только после проверки .tmp: обрыв сети на шаре может
      // вернуть «успех» записи, оставив усечённое содержимое.
      ReadTextResult verify = VelumPathExists.ReadAllTextWithStatus(tempPath);
      if (verify.Outcome != ReadTextOutcome.Success
          || string.IsNullOrWhiteSpace(verify.Content)
          || !string.Equals(verify.Content, json, StringComparison.Ordinal))
      {
        throw new IOException(
            "Временный файл каталога шаблонов записан неполностью или повреждён: " +
            tempPath + ". Живой файл не изменён.");
      }

      if (VelumPathExists.FileExists(path))
        File.Replace(tempPath, path, null);
      else
        File.Move(tempPath, path);
    }

    // ── DTO ────────────────────────────────────────────────────────────────

    private sealed class CatalogDto
    {
      [JsonProperty("schemaVersion")]
      public string schemaVersion = "templates-catalog/2";

      [JsonProperty("nextFolderId")]
      public int nextFolderId = 1;

      [JsonProperty("folders")]
      public List<FolderDto> folders = new List<FolderDto>();

      [JsonProperty("templates")]
      public List<TemplateDto> templates = new List<TemplateDto>();
    }

    private sealed class FolderDto
    {
      [JsonProperty("id")]
      public int id;

      [JsonProperty("parentId")]
      public int parentId;

      [JsonProperty("name")]
      public string name = string.Empty;

      [JsonProperty("description")]
      public string description = string.Empty;

      [JsonProperty("sortOrder")]
      public int sortOrder;
    }

    private sealed class TemplateDto
    {
      [JsonProperty("templateId")]
      public string templateId = string.Empty;

      [JsonProperty("folderId")]
      public int folderId;

      [JsonProperty("displayName")]
      public string displayName = string.Empty;

      [JsonProperty("description")]
      public string description = string.Empty;

      [JsonProperty("documentType")]
      public string documentType = string.Empty;

      [JsonProperty("templateFile")]
      public string templateFile = string.Empty;

      [JsonProperty("imageFile")]
      public string imageFile = string.Empty;

      [JsonProperty("parameters")]
      public List<ParamDto> parameters = new List<ParamDto>();
    }

    private sealed class ParamDto
    {
      [JsonProperty("name")]
      public string name = string.Empty;

      [JsonProperty("description")]
      public string description = string.Empty;

      [JsonProperty("type")]
      public string type = string.Empty;

      [JsonProperty("defaultValue")]
      public string defaultValue = string.Empty;

      /// <summary>Имя не разбирается по справочнику токенов (легаси-имя; статус, не ошибка).</summary>
      [JsonProperty("notParsed")]
      public bool notParsed;
    }
  }
}
