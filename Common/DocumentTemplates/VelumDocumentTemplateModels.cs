using System.Collections.Generic;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Тип документа шаблона: деталь, сборка или чертёж.
  /// Соответствует вкладкам формы выбора шаблонов.
  /// </summary>
  public enum VelumTemplateDocumentType
  {
    /// <summary>Неизвестный / не задан.</summary>
    Unknown = 0,

    /// <summary>Деталь (<c>*.sldprt</c>, шаблон <c>.prtdot</c>).</summary>
    Part = 1,

    /// <summary>Сборка (<c>*.sldasm</c>, шаблон <c>.asmdot</c>).</summary>
    Assembly = 2,

    /// <summary>Чертёж (<c>*.slddrw</c>, шаблон <c>.drwdot</c>).</summary>
    Drawing = 3
  }

  /// <summary>
  /// Параметр шаблона по умолчанию: имя резервируется в handler'е, значение — дефолт,
  /// который оператор может изменить в диалоге параметров перед созданием документа.
  /// </summary>
  public sealed class VelumTemplateParameter
  {
    /// <summary>
    /// Создаёт параметр.
    /// </summary>
    /// <param name="name">Имя параметра (резервируется в handler'е, выводится как подпись).</param>
    /// <param name="type">Тип значения (<c>number</c>, <c>text</c>).</param>
    /// <param name="defaultValue">Значение по умолчанию (не пусто — пустых полей в редакторе быть не должно).</param>
    public VelumTemplateParameter(string name, string type, string defaultValue)
    {
      Name = name ?? string.Empty;
      Type = type ?? "text";
      DefaultValue = defaultValue ?? string.Empty;
    }

    /// <summary>
    /// Создаёт параметр.
    /// </summary>
    /// <param name="name">Имя параметра (резервируется в handler'е, выводится как подпись).</param>
    /// <param name="description">Краткое описание параметра для отображения в таблице.</param>
    /// <param name="type">Тип значения (<c>number</c>, <c>text</c>).</param>
    /// <param name="defaultValue">Значение по умолчанию.</param>
    public VelumTemplateParameter(string name, string description, string type, string defaultValue)
    {
      Name = name ?? string.Empty;
      Description = description ?? string.Empty;
      Type = type ?? "text";
      DefaultValue = defaultValue ?? string.Empty;
    }

    /// <summary>Имя параметра (подпись в редакторе рецептов и в диалоге).</summary>
    public string Name { get; set; }

    /// <summary>Краткое описание параметра для отображения в таблице.</summary>
    public string Description { get; set; }

    /// <summary>Тип значения: <c>number</c> или <c>text</c>.</summary>
    public string Type { get; set; }

    /// <summary>Значение по умолчанию.</summary>
    public string DefaultValue { get; set; }

    /// <summary>
    /// Имя параметра не разбирается по справочнику токенов (легаси-имя: не укладывается
    /// в грамматику <c>type → entity → qualifier</c>). Статус, а не ошибка: параметр
    /// работает как есть; нормализация — при перерегистрации через редактор имени.
    /// </summary>
    public bool NotParsed { get; set; }

    /// <summary>Имя без обрамлящих пробелов.</summary>
    public string NameTrimmed => (Name ?? string.Empty).Trim();

    /// <summary>Описание без обрамлящих пробелов.</summary>
    public string DescriptionTrimmed => (Description ?? string.Empty).Trim();

    /// <summary>Значение без обрамлящих пробелов.</summary>
    public string DefaultValueTrimmed => (DefaultValue ?? string.Empty).Trim();
  }

  /// <summary>
  /// Запись каталога шаблонов: метаданные одного шаблона документа SolidWorks.
  /// </summary>
  public sealed class VelumDocumentTemplateEntry
  {
    /// <summary>Уникальный идентификатор шаблона (используется в рецепте как <c>template_id</c>).</summary>
    public string TemplateId { get; set; }

    /// <summary>
    /// Идентификатор каталога дерева (<see cref="VelumTemplateFolder"/>); 0 — верхний уровень.
    /// Перемещение записи между каталогами меняет только это поле — файл шаблона не трогается.
    /// </summary>
    public int FolderId { get; set; }

    /// <summary>Отображаемое имя (подпись в списке).</summary>
    public string DisplayName { get; set; }

    /// <summary>Описание шаблона.</summary>
    public string Description { get; set; }

    /// <summary>Тип документа (деталь/сборка/чертёж) — определяет вкладку формы.</summary>
    public VelumTemplateDocumentType DocumentType { get; set; }

    /// <summary>
    /// Путь к файлу шаблона относительно корня каталога шаблонов
    /// (например <c>Parts/base_plate.prtdot</c>).
    /// </summary>
    public string TemplateFile { get; set; }

    /// <summary>
    /// Путь к файлу изображения (рисунка) шаблона относительно корня каталога шаблонов
    /// (например <c>Parts/base_plate.png</c>). Поддерживаемые форматы:
    /// PNG, JPG, JPEG, GIF, BMP, TIFF.
    /// </summary>
    public string ImageFile { get; set; }

    /// <summary>Параметры по умолчанию (имена резервируются в handler'е).</summary>
    public IList<VelumTemplateParameter> Parameters { get; set; } =
        new List<VelumTemplateParameter>();

    /// <summary>Идентификатор без пробелов.</summary>
    public string TemplateIdTrimmed => (TemplateId ?? string.Empty).Trim();

    /// <summary>Отображаемое имя без пробелов.</summary>
    public string DisplayNameTrimmed => (DisplayName ?? string.Empty).Trim();

    /// <summary>Описание без пробелов.</summary>
    public string DescriptionTrimmed => (Description ?? string.Empty).Trim();

    /// <summary>Путь к файлу изображения без обрамляющих пробелов.</summary>
    public string ImageFileTrimmed => (ImageFile ?? string.Empty).Trim();
  }
}
