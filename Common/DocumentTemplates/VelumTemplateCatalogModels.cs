using System;
using System.Collections.Generic;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Каталог (папка) дерева шаблонов. Аналог <c>VelumProductFolder</c> реестра документов:
  /// хранит только раскладку ссылок на файлы шаблонов, сами файлы на диске не перемещаются.
  /// </summary>
  public sealed class VelumTemplateFolder
  {
    /// <summary>Уникальный идентификатор каталога.</summary>
    public int Id { get; set; }

    /// <summary>Родительский каталог; 0 — верхний уровень дерева.</summary>
    public int ParentId { get; set; }

    /// <summary>Имя каталога.</summary>
    public string Name { get; set; }

    /// <summary>Произвольное описание каталога (может быть пустым).</summary>
    public string Description { get; set; }

    /// <summary>Порядок в группе siblings (меньше — выше).</summary>
    public int SortOrder { get; set; }

    /// <summary>Имя без обрамлящих пробелов.</summary>
    public string NameTrimmed => (Name ?? string.Empty).Trim();

    /// <summary>Описание без обрамлящих пробелов.</summary>
    public string DescriptionTrimmed => (Description ?? string.Empty).Trim();
  }

  /// <summary>Контейнер файла каталога шаблонов: каталоги дерева + записи шаблонов.</summary>
  public sealed class VelumTemplateCatalogFile
  {
    /// <summary>Версия схемы файла.</summary>
    public string SchemaVersion { get; set; } = "templates-catalog/2";

    /// <summary>Следующий свободный идентификатор каталога.</summary>
    public int NextFolderId { get; set; } = 1;

    /// <summary>Каталоги дерева шаблонов.</summary>
    public IList<VelumTemplateFolder> Folders { get; set; } = new List<VelumTemplateFolder>();

    /// <summary>Записи шаблонов.</summary>
    public IList<VelumDocumentTemplateEntry> Templates { get; set; } =
        new List<VelumDocumentTemplateEntry>();
  }
}
