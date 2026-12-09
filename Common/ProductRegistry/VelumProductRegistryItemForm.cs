using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;
using Velum.SolidHomeostasis;
using Velum.UI.ProductRegistry;
using Xarial.XCad.SolidWorks;

namespace Velum.UI
{
  /// <summary>Редактор записи реестра изделий.</summary>
  internal sealed partial class VelumProductRegistryItemForm : Form
  {
    private readonly VelumProductItem _item;
    private readonly VelumProductRegistryStore _store;
    private readonly ToolTip _pathToolTip;
    private int _folderId;

    /// <summary>
    /// Файлы, выбранные «Обзором…» пакетно (больше одного). Когда их >1,
    /// сохранение создаёт по записи на каждый файл; поле пути показывает сводку
    /// <see cref="_multiSummaryText"/> и не является реальным путём.
    /// </summary>
    private readonly List<string> _pendingFiles = new List<string>();

    /// <summary>Текст-сводка в поле пути при пакетном выборе (маркер пакетного режима).</summary>
    private string _multiSummaryText = string.Empty;

    /// <summary>Одиночная запись (обратная совместимость); при пакетном выборе — первая из <see cref="ResultItems"/>.</summary>
    public VelumProductItem ResultItem { get; private set; }

    /// <summary>Записи к созданию: одна (одиночный ввод) или несколько (пакетный выбор файлов).</summary>
    public List<VelumProductItem> ResultItems { get; private set; }

    public VelumProductRegistryItemForm()
    {
      InitializeComponent();
      VelumFormHelp.Bind(this, VelumHelpTopics.ProductItem);
      _pathToolTip = new ToolTip();
      VelumBatchFormFolderBootstrap.BindFolderPathTooltip(_folderPathBox, _pathToolTip);
      VelumBatchFormFolderBootstrap.BindFolderPathTooltip(_filePathBox, _pathToolTip);
      _pathToolTip.SetToolTip(_btnBrowseFolder, "Выбрать каталог реестра для записи");
      _pathToolTip.SetToolTip(_btnBrowseFile, "Выбрать один или несколько файлов изделий на диске");
      _pathToolTip.SetToolTip(_btnClose, "Закрыть без сохранения");
      _pathToolTip.SetToolTip(_btnApply, "Сохранить изменения записи");
    }

    public VelumProductRegistryItemForm(VelumProductItem item, bool isNew, VelumProductRegistryStore store)
        : this()
    {
      _item = item ?? throw new ArgumentNullException(nameof(item));
      _store = store ?? throw new ArgumentNullException(nameof(store));
      _folderId = item.FolderId;

      Icon icon = TryLoadFormIcon();
      if (icon != null && Icon == null)
        Icon = icon;

      Text = isNew ? "Новое изделие" : "Редактирование изделия";
      _idBox.Text = item.Id > 0 ? item.Id.ToString() : "(авто)";
      _designationBox.Text = item.Designation ?? string.Empty;
      _nameBox.Text = item.Name ?? string.Empty;
      _filePathBox.Text = item.FilePath ?? string.Empty;
      RefreshFolderPath();
    }

    private void RefreshFolderPath()
    {
      _folderPathBox.Text = _store.GetFolderPath(_folderId);
    }

    private void OnBrowseFolder(object sender, EventArgs e)
    {
      using (var form = new VelumProductRegistryFolderPickerForm(_store, _folderId))
      {
        if (form.ShowDialog(this) != DialogResult.OK || form.SelectedFolderId == null)
          return;

        int selectedId = form.SelectedFolderId.Value;
        if (selectedId == _folderId)
        {
          MessageBox.Show(
              this,
              "Запись уже привязана к выбранному каталогу.",
              "Реестр документов",
              MessageBoxButtons.OK,
              MessageBoxIcon.Information);
          return;
        }

        string path = _store.GetFolderPath(selectedId);
        DialogResult confirm = MessageBox.Show(
            this,
            "Переназначить привязку записи к каталогу «" + path + "»?",
            "Реестр документов",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes)
          return;

        _folderId = selectedId;
        RefreshFolderPath();
      }
    }

    private void OnBrowseFile(object sender, EventArgs e)
    {
      using (var dialog = new OpenFileDialog())
      {
        dialog.Title = "Выбор файла изделий";
        dialog.Filter = "Все файлы (*.*)|*.*|SolidWorks (*.sldprt;*.sldasm;*.slddrw)|*.sldprt;*.sldasm;*.slddrw";
        dialog.CheckFileExists = true;
        dialog.Multiselect = true;

        // Приоритет: каталог активного документа/сборки SOLIDWORKS. Если он есть и
        // доступен — открываем диалог там (без подстановки имени из поля «Файл»,
        // иначе диалог вернётся к прошлому каталогу). Иначе — прежнее поведение
        // (каталог из поля пути / последнего выбора).
        string activeDir = ResolveActiveDocumentDirectory();
        if (!string.IsNullOrEmpty(activeDir)
            && Velum.ReactiveCore.Export.VelumPathExists.DirectoryExists(activeDir))
        {
          dialog.InitialDirectory = activeDir;
          if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
          ApplyPickedFiles(dialog.FileNames ?? Array.Empty<string>());
          return;
        }

        // Ключ FilePath хранится относительным корню документов — достраиваем до полного.
        string current = Velum.ReactiveCore.Export.VelumRelativeDocumentPathResolver.ToFull(
            (_filePathBox.Text ?? string.Empty).Trim());
        if (!string.IsNullOrEmpty(current) && !IsMultiSummary(_filePathBox.Text))
        {
          try
          {
            string dir = Path.GetDirectoryName(current);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
              dialog.InitialDirectory = dir;
            if (File.Exists(current))
              dialog.FileName = current;
          }
          catch
          {
          }
        }
        else if (_pendingFiles.Count > 0)
        {
          try
          {
            string dir = Path.GetDirectoryName(_pendingFiles[0]);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
              dialog.InitialDirectory = dir;
          }
          catch
          {
          }
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;

        ApplyPickedFiles(dialog.FileNames ?? Array.Empty<string>());
      }
    }

    /// <summary>
    /// Применяет результат выбора файлов: один файл — прежняя логика (путь + обозначение
    /// по имени файла), несколько — пакетный режим (сводка в поле пути, поля очищаются).
    /// </summary>
    /// <param name="files">Выбранные полные пути (может быть пустым).</param>
    private void ApplyPickedFiles(string[] files)
    {
      if (files == null || files.Length == 0)
        return;

      if (files.Length == 1)
      {
        // Одиночный выбор — прежнее поведение: путь + обозначение по имени файла.
        _pendingFiles.Clear();
        _multiSummaryText = string.Empty;
        _filePathBox.Text = files[0];
        if (string.IsNullOrWhiteSpace(_designationBox.Text))
          _designationBox.Text = Path.GetFileNameWithoutExtension(files[0]);
        return;
      }

      // Пакетный выбор: поле пути — сводка, обозначение/наименование очищаются
      // (для каждой записи обозначение возьмётся из имени файла).
      _pendingFiles.Clear();
      _pendingFiles.AddRange(files);
      _multiSummaryText = "Выбрано файлов: " + files.Length;
      _filePathBox.Text = _multiSummaryText;
      _designationBox.Text = string.Empty;
      _nameBox.Text = string.Empty;
    }

    /// <summary>
    /// Каталог, в котором лежит активный документ/сборка SOLIDWORKS.
    /// <c>null</c>, если активный документ отсутствует, не сохранён или сессия недоступна.
    /// </summary>
    private static string ResolveActiveDocumentDirectory()
    {
      try
      {
        ISwApplication swApp = VelumSolidEnvironmentBridge.TryGetSolidWorksApplication();
        if (swApp == null || swApp.Sw == null)
          return null;

        var activeDoc = swApp.Sw.IActiveDoc2 as ModelDoc2;
        if (activeDoc == null)
          return null;

        string path = activeDoc.GetPathName();
        if (string.IsNullOrWhiteSpace(path))
          return null;

        return Path.GetDirectoryName(path);
      }
      catch
      {
        return null;
      }
    }

    /// <summary>Признак того, что в поле пути лежит сводка пакетного выбора, а не реальный путь.</summary>
    private bool IsMultiSummary(string text)
    {
      return !string.IsNullOrEmpty(_multiSummaryText)
          && string.Equals((text ?? string.Empty).Trim(), _multiSummaryText, StringComparison.Ordinal);
    }

    private void OnApply(object sender, EventArgs e)
    {
      // Пакетный режим (через «Обзор…» выбрано больше одного файла): по одной
      // записи на каждый файл, обозначение = имя файла без расширения,
      // наименование пустое (заполнит «Обновить свойства»).
      if (_pendingFiles.Count > 1)
      {
        ApplyBatch();
        return;
      }

      // Одиночный режим — прежняя логика.
      _pendingFiles.Clear();
      string designation = (_designationBox.Text ?? string.Empty).Trim();
      string filePath = (_filePathBox.Text ?? string.Empty).Trim();

      string pathKey = VelumProductRegistryStore.NormalizeFilePathKey(filePath);
      if (!string.IsNullOrEmpty(pathKey))
      {
        VelumProductItem pathConflict = _store.FindItemByFilePath(pathKey);
        if (pathConflict != null && pathConflict.Id != _item.Id)
        {
          MessageBox.Show(
              this,
              "Файл уже есть в реестре документов (Id=" + pathConflict.Id + "):\n" + pathKey
              + "\n\nКлюч учёта — полный путь к файлу; одна запись на файл.",
              "Реестр документов",
              MessageBoxButtons.OK,
              MessageBoxIcon.Warning);
          _filePathBox.Focus();
          return;
        }
      }

      // Конфликт ключа уникальности «обозначение + расширение» — предпроверка до
      // сохранения; исключаем собственную редактируемую запись (_item.Id).
      if (!string.IsNullOrEmpty(designation))
      {
        VelumProductItem desConflict = _store.FindItemByDesignationKey(
            designation, filePath, excludeItemId: _item.Id);
        if (desConflict != null)
        {
          MessageBox.Show(
              this,
              VelumProductRegistryStore.BuildDesignationKeyConflictMessage(desConflict),
              "Реестр документов",
              MessageBoxButtons.OK,
              MessageBoxIcon.Warning);
          _designationBox.Focus();
          return;
        }
      }

      var single = new VelumProductItem
      {
        Id = _item.Id,
        FolderId = _folderId,
        Designation = designation,
        Name = (_nameBox.Text ?? string.Empty).Trim(),
        FilePath = filePath,
        NeedDrawing = _item.NeedDrawing
      };
      VelumProductRegistryExportMetaCopy.CopyMirrorFields(_item, single);

      ResultItems = new List<VelumProductItem> { single };
      ResultItem = single;
      DialogResult = DialogResult.OK;
      Close();
    }

    /// <summary>
    /// Пакетное сохранение: формирует по записи на каждый выбранный файл.
    /// Файлы, уже присутствующие в реестре (тот же путь) или повторяющиеся в
    /// самом выборе, пропускаются; про пропущенные — итоговое сообщение.
    /// Если валидных записей нет — окно не закрывается.
    /// </summary>
    private void ApplyBatch()
    {
      var items = new List<VelumProductItem>();
      var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      int skippedExisting = 0;
      int skippedDuplicate = 0;

      for (int i = 0; i < _pendingFiles.Count; i++)
      {
        string filePath = (_pendingFiles[i] ?? string.Empty).Trim();
        string pathKey = VelumProductRegistryStore.NormalizeFilePathKey(filePath);
        if (string.IsNullOrEmpty(pathKey))
          continue;

        if (!seen.Add(pathKey))
        {
          skippedDuplicate++;
          continue;
        }

        VelumProductItem pathConflict = _store.FindItemByFilePath(pathKey);
        if (pathConflict != null && pathConflict.Id != _item.Id)
        {
          skippedExisting++;
          continue;
        }

        items.Add(new VelumProductItem
        {
          Id = 0,
          FolderId = _folderId,
          Designation = VelumProductRegistryMatchKey.FromFilePath(filePath),
          Name = string.Empty,
          FilePath = filePath,
          NeedDrawing = _item.NeedDrawing
        });
      }

      if (items.Count == 0)
      {
        MessageBox.Show(
            this,
            "Не удалось создать ни одной записи: выбранные файлы уже есть в реестре.",
            "Реестр документов",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
        return;
      }

      if (skippedExisting > 0 || skippedDuplicate > 0)
      {
        var note = new System.Text.StringBuilder();
        note.AppendLine("Будет добавлено записей: " + items.Count);
        if (skippedExisting > 0)
          note.AppendLine("Пропущено (уже в реестре): " + skippedExisting);
        if (skippedDuplicate > 0)
          note.AppendLine("Пропущено (повторы в выборе): " + skippedDuplicate);
        DialogResult goOn = MessageBox.Show(
            this,
            note.ToString().TrimEnd(),
            "Реестр документов",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (goOn != DialogResult.Yes)
          return;
      }

      ResultItems = items;
      ResultItem = items[0];
      DialogResult = DialogResult.OK;
      Close();
    }

    private void OnCloseClick(object sender, EventArgs e)
    {
      DialogResult = DialogResult.Cancel;
      Close();
    }

    private static Icon TryLoadFormIcon()
    {
      return VelumFormIcon.TryLoad();
    }
  }
}
