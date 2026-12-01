using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Velum.Configuration;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Карточка-редактор записи каталога шаблонов: имя, описание, тип документа и ссылка
  /// на файл шаблона. Файл на диске не создаётся, не копируется и не переименовывается —
  /// реестр хранит только относительный путь.
  /// </summary>
  /// <remarks>
  /// Построена по образцу <c>VelumProductRegistryItemForm</c>: неизменяемый <c>ID</c>
  /// (при создании — «(авто)»), строка каталога с кнопкой выбора узла, кнопка выбора файла.
  /// </remarks>
  internal sealed partial class VelumTemplateItemForm : Form
  {
    private readonly VelumDocumentTemplateEntry _entry;
    private readonly VelumDocumentTemplateStore _store;
    private readonly bool _isNew;
    private int _folderId;

    /// <summary>Результат применения (<c>null</c>, если закрыто без сохранения).</summary>
    internal VelumDocumentTemplateEntry ResultEntry { get; private set; }

    /// <summary>Создаёт карточку шаблона.</summary>
    /// <param name="entry">Заполняемая запись (черновик для нового шаблона).</param>
    /// <param name="isNew">true — запись ещё не добавлена в каталог.</param>
    /// <param name="store">Хранилище каталога (для проверки уникальности и пути каталога).</param>
    internal VelumTemplateItemForm(VelumDocumentTemplateEntry entry, bool isNew, VelumDocumentTemplateStore store)
    {
      _entry = entry ?? throw new ArgumentNullException(nameof(entry));
      _store = store ?? throw new ArgumentNullException(nameof(store));
      _isNew = isNew;
      _folderId = entry.FolderId;

      InitializeComponent();
      VelumFormIcon.Apply(this);
      LoadValues();
    }

    private void LoadValues()
    {
      Text = _isNew ? "Новый шаблон" : "Редактирование шаблона";
      _idBox.Text = _isNew ? "(авто)" : _entry.TemplateIdTrimmed;
      _nameBox.Text = _entry.DisplayName ?? string.Empty;
      _descriptionBox.Text = _entry.Description ?? string.Empty;
      _typeBox.SelectedIndex = TypeToIndex(_entry.DocumentType);
      _filePathBox.Text = _entry.TemplateFile ?? string.Empty;
      _imagePathBox.Text = _entry.ImageFile ?? string.Empty;
      _paramsBox.Text = DescribeParameters();
      RefreshFolderPath();

      var tip = new ToolTip();
      tip.SetToolTip(_btnBrowseFolder, "Выбрать каталог шаблонов для привязки записи");
      tip.SetToolTip(_btnBrowseFile, "Выбрать файл шаблона на диске");
      tip.SetToolTip(_btnBrowseImage, "Выбрать рисунок (png, jpg, bmp и т. п.), показываемый при выборе шаблона");
      tip.SetToolTip(_btnClose, "Закрыть без сохранения");
      tip.SetToolTip(_btnApply, "Сохранить изменения записи");
    }

    /// <summary>
    /// Параметры в карточке не редактируются (их задают в описании каталога и handler'е),
    /// поэтому показывается только их состав — чтобы правка записи их не теряла.
    /// </summary>
    private string DescribeParameters()
    {
      if (_entry.Parameters == null || _entry.Parameters.Count == 0)
        return "нет";

      var builder = new StringBuilder();
      foreach (VelumTemplateParameter param in _entry.Parameters)
      {
        if (param == null || param.NameTrimmed.Length == 0)
          continue;
        if (builder.Length > 0)
          builder.Append(", ");
        builder.Append(param.NameTrimmed);
      }
      return builder.Length == 0 ? "нет" : builder.ToString();
    }

    private void RefreshFolderPath()
    {
      string path = _store.GetFolderPath(_folderId);
      _folderPathBox.Text = path.Length == 0 ? "(верхний уровень)" : path;
    }

    private static int TypeToIndex(VelumTemplateDocumentType type)
    {
      switch (type)
      {
        case VelumTemplateDocumentType.Part:
          return 1;
        case VelumTemplateDocumentType.Assembly:
          return 2;
        case VelumTemplateDocumentType.Drawing:
          return 3;
        default:
          return 0;
      }
    }

    private static VelumTemplateDocumentType IndexToType(int index)
    {
      switch (index)
      {
        case 1:
          return VelumTemplateDocumentType.Part;
        case 2:
          return VelumTemplateDocumentType.Assembly;
        case 3:
          return VelumTemplateDocumentType.Drawing;
        default:
          return VelumTemplateDocumentType.Unknown;
      }
    }

    private void OnBrowseFolder(object sender, EventArgs e)
    {
      using (var form = new VelumTemplateFolderPickerForm(_store, _folderId))
      {
        if (form.ShowDialog(this) != DialogResult.OK || form.SelectedFolderId == null)
          return;

        _folderId = form.SelectedFolderId.Value;
        RefreshFolderPath();
      }
    }

    private void OnBrowseFile(object sender, EventArgs e)
    {
      using (var dialog = new OpenFileDialog())
      {
        dialog.Title = "Файл шаблона";
        dialog.Filter = "Шаблоны SolidWorks (*.prtdot;*.asmdot;*.drwdot)|*.prtdot;*.asmdot;*.drwdot|"
                        + "Документы SolidWorks (*.sldprt;*.sldasm;*.slddrw)|*.sldprt;*.sldasm;*.slddrw|"
                        + "Все файлы (*.*)|*.*";
        dialog.CheckFileExists = true;
        dialog.Multiselect = false;

        string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
        string current = ResolveFull(_filePathBox.Text);
        try
        {
          if (root.Length > 0 && Directory.Exists(root))
            dialog.InitialDirectory = root;
          if (current.Length > 0 && File.Exists(current))
            dialog.FileName = current;
        }
        catch
        {
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;

        _filePathBox.Text = VelumTemplateCatalogRules.MakeTemplateFileRelative(root, dialog.FileName);

        // Тип и имя ещё не заполнены — подсказываем по выбранному файлу.
        if (_typeBox.SelectedIndex == 0)
          _typeBox.SelectedIndex = TypeToIndex(VelumTemplateCatalogRules.DetectDocumentTypeByExtension(dialog.FileName));
        if ((_nameBox.Text ?? string.Empty).Trim().Length == 0)
          _nameBox.Text = VelumTemplateCatalogRules.SuggestDisplayName(dialog.FileName);
      }
    }

    /// <summary>
    /// Выбирает рисунок шаблона (png/jpg/bmp и т. п.). Файл не копируется — в реестре
    /// остаётся путь относительно корня каталога шаблонов (как у файла шаблона).
    /// </summary>
    private void OnBrowseImage(object sender, EventArgs e)
    {
      using (var dialog = new OpenFileDialog())
      {
        dialog.Title = "Рисунок шаблона";
        dialog.Filter = VelumTemplateCatalogRules.ImageFileFilter;
        dialog.CheckFileExists = true;
        dialog.Multiselect = false;

        string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
        string current = ResolveFull(_imagePathBox.Text);
        try
        {
          if (root.Length > 0 && Directory.Exists(root))
            dialog.InitialDirectory = root;
          if (current.Length > 0 && File.Exists(current))
            dialog.FileName = current;
        }
        catch
        {
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;

        if (!VelumTemplateCatalogRules.IsSupportedImageFile(dialog.FileName))
        {
          MessageBox.Show(
              this,
              "Рисунок должен быть в формате PNG, JPG, GIF, BMP или TIFF.",
              "Шаблоны документов",
              MessageBoxButtons.OK,
              MessageBoxIcon.Warning);
          return;
        }

        _imagePathBox.Text = VelumTemplateCatalogRules.MakeTemplateFileRelative(root, dialog.FileName);
      }
    }

    /// <summary>Полный путь файла шаблона по значению поля (относительному корню каталога шаблонов).</summary>
    private string ResolveFull(string value)
    {
      string text = (value ?? string.Empty).Trim();
      if (text.Length == 0)
        return string.Empty;

      string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
      try
      {
        return Path.IsPathRooted(text) ? text : Path.Combine(root, text);
      }
      catch
      {
        return string.Empty;
      }
    }

    private void OnApply(object sender, EventArgs e)
    {
      string name = (_nameBox.Text ?? string.Empty).Trim();
      if (name.Length == 0)
      {
        MessageBox.Show(
            this,
            "Укажите имя шаблона — оно показывается в списке.",
            "Шаблоны документов",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
        _nameBox.Focus();
        return;
      }

      string file = (_filePathBox.Text ?? string.Empty).Trim();
      if (file.Length == 0)
      {
        MessageBox.Show(
            this,
            "Укажите файл шаблона (или нажмите «Обзор…»)." + System.Environment.NewLine + System.Environment.NewLine
            + "Файл в каталоге хранится путём относительно корня шаблонов; сам файл не копируется.",
            "Шаблоны документов",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
        _filePathBox.Focus();
        return;
      }

      string full = ResolveFull(file);
      if (full.Length > 0 && !File.Exists(full))
      {
        MessageBox.Show(
            this,
            "Файл шаблона не найден:" + System.Environment.NewLine + full
            + System.Environment.NewLine + System.Environment.NewLine
            + "Запись будет сохранена, но «Открыть шаблон» и создание документа не сработают, "
            + "пока путь не станет верным.",
            "Шаблоны документов",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
      }

      // ID при создании остаётся пустым — свободный ключ строит хранилище (имя + счётчик),
      // при правке идентификатор сохраняется, чтобы не рвать ссылки рецептов.
      var result = new VelumDocumentTemplateEntry
      {
        TemplateId = _isNew ? string.Empty : _entry.TemplateIdTrimmed,
        FolderId = _folderId,
        DisplayName = name,
        Description = (_descriptionBox.Text ?? string.Empty).Trim(),
        DocumentType = IndexToType(_typeBox.SelectedIndex),
        TemplateFile = file,
        ImageFile = (_imagePathBox.Text ?? string.Empty).Trim()
      };

      // Параметры переносим как есть: карточка их не редактирует.
      if (_entry.Parameters != null)
      {
        foreach (VelumTemplateParameter param in _entry.Parameters)
        {
          if (param == null || param.NameTrimmed.Length == 0)
            continue;
          result.Parameters.Add(new VelumTemplateParameter(param.Name, param.Type, param.DefaultValue));
        }
      }

      ResultEntry = result;
      DialogResult = DialogResult.OK;
      Close();
    }

    private void OnCloseClick(object sender, EventArgs e)
    {
      DialogResult = DialogResult.Cancel;
      Close();
    }
  }
}