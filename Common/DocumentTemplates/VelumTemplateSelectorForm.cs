using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.Configuration;
using Velum.ReactiveCore.Export;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Диалог выбора шаблона документа: слева дерево каталогов шаблонов,
  /// справа список шаблонов выбранного каталога с фильтрами и предпросмотром параметров.
  /// </summary>
  /// <remarks>
  /// Макет повторяет реестр документов (<c>VelumProductRegistryForm</c>): дерево каталогов
  /// с поиском по имени/описанию, список с фильтрами и контекстным меню, drag&amp;drop
  /// каталогов и перепривязка шаблонов. Каталог хранит только ссылки: файлы шаблонов
  /// на диске не перемещаются и не удаляются.
  /// </remarks>
  internal sealed partial class VelumTemplateSelectorForm : Form
  {
    private const string FolderImageClosedKey = "closed";
    private const string FolderImageOpenKey = "open";

    private readonly VelumDocumentTemplateStore _store;
    private readonly bool _isAdmin = VelumAppConfig.IsProductRegistryAdmin;
    private readonly List<TreeNode> _folderSearchResults = new List<TreeNode>();
    private int _folderSearchIndex = -1;
    private TreeNode _searchHighlightNode;
    private Image _currentPreviewImage;
    /// <summary>Полный путь показанного рисунка предпросмотра (для открытия по ДБ-клику).</summary>
    private string _currentPreviewPath = string.Empty;
    private ContextMenuStrip _treeMenu;
    private ContextMenuStrip _listMenu;
    private bool _suppressTreeEvents;
    private SldWorks _sw;
    private string _activeFilterName = string.Empty;
    private string _activeFilterDescription = string.Empty;
    private int _sortColumn;
    private SortOrder _sortOrder = SortOrder.Ascending;

    // ── Состояние редактора карточки ──────────────────────────────────────
    /// <summary>Запись, загруженная в редактор (<c>null</c> — редактор пуст).</summary>
    private VelumDocumentTemplateEntry _editingEntry;
    /// <summary>true — редактор в режиме новой карточки (ещё не сохранена).</summary>
    private bool _isNewCard;
    /// <summary>Идентификатор каталога, выбранный в редакторе.</summary>
    private int _editorFolderId;

    /// <summary>
    /// Отклонённые оператором предложения миграции описаний: ключ — <c>templateId|имя|описание</c>.
    /// Отказ («Нет») запоминается на время жизни формы, чтобы окно миграции не всплывало
    /// при каждом повторном открытии той же карточки (баг 2).
    /// </summary>
    private readonly HashSet<string> _declinedDescriptionMigrations =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Выбранный шаблон (<c>null</c> при отмене).</summary>
    internal VelumDocumentTemplateEntry SelectedTemplate { get; private set; }

    /// <summary>Заполненные пользователем значения параметров (ключ — имя, значение — ввод).</summary>
    internal Dictionary<string, string> ParameterValues { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Создаёт форму выбора шаблона.</summary>
    internal VelumTemplateSelectorForm()
        : this(new VelumDocumentTemplateStore())
    {
    }

    /// <summary>
    /// Создаёт форму выбора шаблона над готовым хранилищем каталога.
    /// </summary>
    /// <param name="store">Хранилище каталога шаблонов (уже загруженное или загружаемое здесь).</param>
    internal VelumTemplateSelectorForm(VelumDocumentTemplateStore store)
        : this(store, null)
    {
    }

    /// <summary>
    /// Создаёт форму выбора шаблона над хранилищем и экземпляром SolidWorks.
    /// </summary>
    /// <param name="store">Хранилище каталога шаблонов (уже загруженное или загружаемое здесь).</param>
    /// <param name="sw">
    /// Экземпляр SolidWorks для пункта «Открыть шаблон» (чтобы файл открывал сам SolidWorks,
    /// а не оболочка Windows с предложением выбрать приложение). Может быть <c>null</c> —
    /// тогда открытие откатывается на shell.
    /// </param>
    internal VelumTemplateSelectorForm(VelumDocumentTemplateStore store, SldWorks sw)
    {
      _store = store ?? new VelumDocumentTemplateStore();
      _sw = sw;
      InitializeComponent();
      VelumFormIcon.Apply(this);
      VelumFormHelp.Bind(this, VelumHelpTopics.Templates);
      InitializeRuntime();
    }

    private void InitializeRuntime()
    {
      SetupTree();
      SetupList();
      SetupFolderSearch();
      SetupFilters();
      SetupButtons();
      SetupEditor();
      ApplyTreeItemHeight();
      ApplyAccessLevel();
      ApplyEditorAccess();
      RebuildTree(null);
      BindList();
    }

    // ── Дерево каталогов ────────────────────────────────────────────────────

    private void SetupTree()
    {
      SetupFolderTreeImages();
      _folderTreeView.AfterExpand += (s, e) => ApplyFolderNodeImage(e.Node);
      _folderTreeView.AfterCollapse += (s, e) => ApplyFolderNodeImage(e.Node);
      _folderTreeView.AfterSelect += (s, e) =>
      {
        if (!_suppressTreeEvents)
          BindList();
      };
      _folderTreeView.DrawNode += OnFolderTreeDrawNode;
      _folderTreeView.NodeMouseClick += (s, e) =>
      {
        if (e.Button == MouseButtons.Right)
          _folderTreeView.SelectedNode = e.Node;
      };
      _folderTreeView.KeyDown += OnFolderTreeKeyDown;

      if (!_isAdmin)
      {
        _folderTreeView.LabelEdit = false;
        _folderTreeView.AllowDrop = false;
        return;
      }

      _folderTreeView.AfterLabelEdit += OnFolderAfterLabelEdit;
      _folderTreeView.ItemDrag += OnFolderItemDrag;
      _folderTreeView.DragEnter += OnFolderDragEnter;
      _folderTreeView.DragOver += OnFolderDragOver;
      _folderTreeView.DragDrop += OnFolderDragDrop;

      Image addIcon = TryLoadMenuBitmap("Add.png");
      Image deleteIcon = TryLoadMenuBitmap("Delete.png");
      Image modifyIcon = TryLoadMenuBitmap("Modify.png");
      Image textIcon = TryLoadMenuBitmap("Text.png");
      Image moveUpIcon = TryLoadMenuBitmap("Up.png");
      Image moveDownIcon = TryLoadMenuBitmap("Down.png");

      _treeMenu = new ContextMenuStrip();
      var addItem = new ToolStripMenuItem("Добавить", addIcon, (s, e) => AddFolder());
      addItem.ShortcutKeys = Keys.Insert;
      addItem.ShowShortcutKeys = true;
      var deleteItem = new ToolStripMenuItem("Удалить", deleteIcon, (s, e) => DeleteSelectedFolder());
      deleteItem.ShortcutKeys = Keys.Delete;
      deleteItem.ShowShortcutKeys = true;
      var editItem = new ToolStripMenuItem("Редактировать", modifyIcon, (s, e) => BeginEditSelectedFolder());
      editItem.ShortcutKeys = Keys.F2;
      editItem.ShowShortcutKeys = true;
      var descriptionItem = new ToolStripMenuItem("Описание", textIcon, (s, e) => EditSelectedFolderDescription());
      var moveUpItem = new ToolStripMenuItem("Вверх", moveUpIcon, (s, e) => MoveSelectedFolder(-1));
      var moveDownItem = new ToolStripMenuItem("Вниз", moveDownIcon, (s, e) => MoveSelectedFolder(1));

      _treeMenu.Items.Add(addItem);
      _treeMenu.Items.Add(deleteItem);
      _treeMenu.Items.Add(editItem);
      _treeMenu.Items.Add(descriptionItem);
      _treeMenu.Items.Add(new ToolStripSeparator());
      _treeMenu.Items.Add(moveUpItem);
      _treeMenu.Items.Add(moveDownItem);
      _folderTreeView.ContextMenuStrip = _treeMenu;
    }

    private void SetupFolderTreeImages()
    {
      Image closed = TryLoadMenuBitmap("Folder.png");
      Image open = TryLoadMenuBitmap("open_folder.png");
      if (closed == null && open == null)
        return;

      var images = new ImageList
      {
        ColorDepth = ColorDepth.Depth32Bit,
        ImageSize = new Size(16, 16)
      };
      if (closed != null)
        images.Images.Add(FolderImageClosedKey, closed);
      if (open != null)
        images.Images.Add(FolderImageOpenKey, open);
      else if (closed != null)
        images.Images.Add(FolderImageOpenKey, closed);

      if (!images.Images.ContainsKey(FolderImageClosedKey) && open != null)
        images.Images.Add(FolderImageClosedKey, open);

      _folderTreeView.ImageList = images;
    }

    private void ApplyFolderNodeImage(TreeNode node)
    {
      if (node == null || _folderTreeView.ImageList == null)
        return;

      string key = node.IsExpanded ? FolderImageOpenKey : FolderImageClosedKey;
      if (!_folderTreeView.ImageList.Images.ContainsKey(key))
        return;

      node.ImageKey = key;
      node.SelectedImageKey = key;
    }

    private void ApplyAccessLevel()
    {
      if (_isAdmin)
        return;

      _folderTreeView.LabelEdit = false;
      _folderTreeView.AllowDrop = false;
      _folderTreeView.ContextMenuStrip = null;

      // Правка записей каталога недоступна, «Открыть шаблон» остаётся.
      if (_listMenu == null)
        return;
      foreach (ToolStripItem item in _listMenu.Items)
      {
        string text = item.Text;
        if (string.Equals(text, "Добавить", StringComparison.Ordinal)
            || string.Equals(text, "Удалить", StringComparison.Ordinal)
            || string.Equals(text, "Редактировать", StringComparison.Ordinal)
            || string.Equals(text, "Связать с узлом", StringComparison.Ordinal))
          item.Visible = false;
      }

      // Скрыть кнопки редактора карточки.
      _btnAdd.Visible = false;
      _btnRefresh.Visible = false;
      _btnSave.Visible = false;
      _btnDelete.Visible = false;
      _btnBrowseCardFile.Visible = false;
      _btnBrowseCardFolder.Visible = false;
      _btnBrowseCardImage.Visible = false;
    }

    /// <summary>Применяет права доступа к редактору карточки: для админа — всё редактируемо, для обычного пользователя — только просмотр.</summary>
    private void ApplyEditorAccess()
    {
      _cardNameBox.ReadOnly = !_isAdmin;
      _cardDescriptionBox.ReadOnly = !_isAdmin;
      _cardTypeBox.Enabled = _isAdmin;
      _cardFileBox.ReadOnly = !_isAdmin;
      _btnBrowseCardFile.Enabled = _isAdmin;
      _btnBrowseCardFolder.Enabled = _isAdmin;
      _btnBrowseCardImage.Enabled = _isAdmin;
      // Таблица параметров: редактируются только «Описание» и «Значение».
      // «Имя параметра» — только чтение (значения читаются из файла шаблона).
      // Столбца «Тип» нет: в шаблоне хранятся только геометрические параметры, они числовые.
      _paramsGrid.ReadOnly = !_isAdmin;
      if (_paramsGrid.Columns.Contains("colParamValue"))
        _paramsGrid.Columns["colParamValue"].ReadOnly = !_isAdmin;
      if (_paramsGrid.Columns.Contains("colParamDescription"))
        _paramsGrid.Columns["colParamDescription"].ReadOnly = !_isAdmin;
      if (_paramsGrid.Columns.Contains("colParamName"))
        _paramsGrid.Columns["colParamName"].ReadOnly = true;
    }

    private void ApplyTreeItemHeight()
    {
      int line = Math.Max(13, _folderTreeView.Font.Height);
      _folderTreeView.ItemHeight = _chkShowDescriptions.Checked
          ? (line * 2) + 6
          : line + 4;
    }

    private void RebuildTree(int? selectFolderId)
    {
      HashSet<int> expandedIds = CaptureExpandedFolderIds();

      _suppressTreeEvents = true;
      _folderTreeView.BeginUpdate();
      try
      {
        _folderTreeView.Nodes.Clear();
        foreach (VelumTemplateFolder folder in _store.GetChildFolders(0))
          _folderTreeView.Nodes.Add(BuildFolderNode(folder));

        RestoreExpandedFolderIds(expandedIds);
      }
      finally
      {
        _folderTreeView.EndUpdate();
        _suppressTreeEvents = false;
      }

      TreeNode selected = selectFolderId.HasValue && selectFolderId.Value > 0
          ? FindNodeByFolderId(_folderTreeView.Nodes, selectFolderId.Value)
          : null;

      if (selected == null && _folderTreeView.Nodes.Count > 0)
        selected = _folderTreeView.Nodes[0];

      if (selected != null)
      {
        ExpandParents(selected);
        selected.EnsureVisible();
        _folderTreeView.SelectedNode = selected;
      }
    }

    private TreeNode BuildFolderNode(VelumTemplateFolder folder)
    {
      var node = new TreeNode(folder.Name) { Tag = folder.Id };
      ApplyFolderNodeToolTip(node, folder);
      ApplyFolderNodeImage(node);
      foreach (VelumTemplateFolder child in _store.GetChildFolders(folder.Id))
        node.Nodes.Add(BuildFolderNode(child));
      return node;
    }

    private static void ApplyFolderNodeToolTip(TreeNode node, VelumTemplateFolder folder)
    {
      node.ToolTipText = folder == null ? string.Empty : folder.DescriptionTrimmed;
    }

    private HashSet<int> CaptureExpandedFolderIds()
    {
      var ids = new HashSet<int>();
      CollectExpandedFolderIds(_folderTreeView.Nodes, ids);
      return ids;
    }

    private static void CollectExpandedFolderIds(TreeNodeCollection nodes, HashSet<int> ids)
    {
      if (nodes == null || ids == null)
        return;
      foreach (TreeNode node in nodes)
      {
        if (node.IsExpanded && node.Tag is int)
          ids.Add((int)node.Tag);
        CollectExpandedFolderIds(node.Nodes, ids);
      }
    }

    private void RestoreExpandedFolderIds(HashSet<int> ids)
    {
      if (ids == null || ids.Count == 0)
        return;
      ExpandFoldersByIds(_folderTreeView.Nodes, ids);
    }

    private static void ExpandFoldersByIds(TreeNodeCollection nodes, HashSet<int> ids)
    {
      if (nodes == null || ids == null)
        return;
      foreach (TreeNode node in nodes)
      {
        if (node.Tag is int && ids.Contains((int)node.Tag))
          node.Expand();
        ExpandFoldersByIds(node.Nodes, ids);
      }
    }

    private static void ExpandParents(TreeNode node)
    {
      TreeNode parent = node.Parent;
      while (parent != null)
      {
        parent.Expand();
        parent = parent.Parent;
      }
    }

    private static TreeNode FindNodeByFolderId(TreeNodeCollection nodes, int folderId)
    {
      foreach (TreeNode node in nodes)
      {
        if (node.Tag is int && (int)node.Tag == folderId)
          return node;
        TreeNode found = FindNodeByFolderId(node.Nodes, folderId);
        if (found != null)
          return found;
      }
      return null;
    }

    private int? GetSelectedFolderId()
    {
      TreeNode node = _folderTreeView.SelectedNode;
      if (node == null || !(node.Tag is int))
        return null;
      return (int)node.Tag;
    }

    private void OnFolderTreeDrawNode(object sender, DrawTreeNodeEventArgs e)
    {
      if (e.Node == null || e.Bounds.Width <= 0 || e.Bounds.Height <= 0)
        return;

      if (e.Node.IsEditing)
      {
        e.DrawDefault = true;
        return;
      }

      bool highlighted = e.Node == _searchHighlightNode;
      bool selected = (e.State & TreeNodeStates.Selected) != 0;
      bool showDescriptions = _chkShowDescriptions.Checked;

      Color backColor;
      if (highlighted)
        backColor = Color.Yellow;
      else if (selected)
        backColor = SystemColors.Highlight;
      else
        backColor = _folderTreeView.BackColor;

      using (var backBrush = new SolidBrush(backColor))
        e.Graphics.FillRectangle(backBrush, e.Bounds);

      VelumTemplateFolder folder = e.Node.Tag is int
          ? _store.GetFolder((int)e.Node.Tag)
          : null;

      string name = folder != null ? folder.NameTrimmed : (e.Node.Text ?? string.Empty);
      string description = folder != null ? folder.DescriptionTrimmed : string.Empty;

      Color nameColor = selected && !highlighted
          ? SystemColors.HighlightText
          : _folderTreeView.ForeColor;

      var nameBounds = new Rectangle(
          e.Bounds.X + 2,
          e.Bounds.Y + 1,
          Math.Max(1, e.Bounds.Width - 4),
          showDescriptions ? Math.Max(1, e.Bounds.Height / 2) : Math.Max(1, e.Bounds.Height - 2));

      TextRenderer.DrawText(
          e.Graphics,
          name,
          _folderTreeView.Font,
          nameBounds,
          nameColor,
          TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);

      if (showDescriptions)
      {
        Color descColor = selected && !highlighted
            ? Color.FromArgb(200, 200, 200)
            : SystemColors.GrayText;

        var descBounds = new Rectangle(
            e.Bounds.X + 2,
            e.Bounds.Y + (e.Bounds.Height / 2),
            Math.Max(1, e.Bounds.Width - 4),
            Math.Max(1, e.Bounds.Height / 2));

        TextRenderer.DrawText(
            e.Graphics,
            description,
            _folderTreeView.Font,
            descBounds,
            descColor,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
      }

      if ((e.State & TreeNodeStates.Focused) != 0 && selected)
        ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds);

      e.DrawDefault = false;
    }

    // ── Каталоги: добавление/удаление/переименование/описание/порядок ───────

    private void AddFolder()
    {
      if (!_isAdmin)
        return;

      int parentId = GetSelectedFolderId() ?? 0;
      VelumTemplateFolder folder = _store.AddFolder(parentId, "Новый каталог");
      RebuildTree(folder.Id);
      TreeNode node = FindNodeByFolderId(_folderTreeView.Nodes, folder.Id);
      if (node != null)
      {
        _folderTreeView.SelectedNode = node;
        node.BeginEdit();
      }
    }

    private void DeleteSelectedFolder()
    {
      if (!_isAdmin)
        return;

      int? folderId = GetSelectedFolderId();
      if (folderId == null)
        return;

      VelumTemplateFolder folder = _store.GetFolder(folderId.Value);
      if (folder == null)
        return;

      DialogResult confirm = MessageBox.Show(
          this,
          "Удалить каталог «" + folder.NameTrimmed + "» и все вложенные каталоги?" + System.Environment.NewLine +
          System.Environment.NewLine +
          "Шаблоны из этих каталогов не удаляются — они перепривязываются к родительскому каталогу. " +
          "Файлы шаблонов на диске не изменяются.",
          "Шаблоны документов",
          MessageBoxButtons.YesNo,
          MessageBoxIcon.Warning,
          MessageBoxDefaultButton.Button2);
      if (confirm != DialogResult.Yes)
        return;

      int parentId = folder.ParentId;
      _store.DeleteFolderCascade(folderId.Value);
      ClearFolderSearch(keepText: true);
      RebuildTree(parentId > 0 ? parentId : (int?)null);
      BindList();
    }

    private void BeginEditSelectedFolder()
    {
      if (!_isAdmin)
        return;

      TreeNode node = _folderTreeView.SelectedNode;
      if (node == null || node.IsEditing)
        return;
      node.BeginEdit();
    }

    private void EditSelectedFolderDescription()
    {
      if (!_isAdmin)
        return;

      int? folderId = GetSelectedFolderId();
      if (folderId == null)
        return;

      VelumTemplateFolder folder = _store.GetFolder(folderId.Value);
      if (folder == null)
        return;

      using (var form = new VelumTemplateFolderDescriptionForm(folder.NameTrimmed, folder.DescriptionTrimmed))
      {
        if (form.ShowDialog(this) != DialogResult.OK)
          return;

        _store.SetFolderDescription(folderId.Value, form.DescriptionText);
        TreeNode node = FindNodeByFolderId(_folderTreeView.Nodes, folderId.Value);
        if (node != null)
          ApplyFolderNodeToolTip(node, _store.GetFolder(folderId.Value));
        _folderTreeView.Invalidate();
      }
    }

    private void MoveSelectedFolder(int offset)
    {
      if (!_isAdmin)
        return;

      int? folderId = GetSelectedFolderId();
      if (folderId == null)
        return;

      if (!_store.MoveFolderRelative(folderId.Value, offset))
        return;

      RebuildTree(folderId);
    }

    private void OnFolderAfterLabelEdit(object sender, NodeLabelEditEventArgs e)
    {
      if (e.Node == null || !(e.Node.Tag is int))
      {
        e.CancelEdit = true;
        return;
      }

      if (e.Label == null)
        return;

      string name = e.Label.Trim();
      if (name.Length == 0)
      {
        e.CancelEdit = true;
        return;
      }

      int folderId = (int)e.Node.Tag;
      _store.RenameFolder(folderId, name);
      e.Node.Text = name;
    }

    private void OnFolderTreeKeyDown(object sender, KeyEventArgs e)
    {
      if (!_isAdmin)
        return;

      if (e.KeyCode == Keys.Insert)
      {
        AddFolder();
        e.Handled = true;
        e.SuppressKeyPress = true;
      }
      else if (e.KeyCode == Keys.Delete)
      {
        DeleteSelectedFolder();
        e.Handled = true;
        e.SuppressKeyPress = true;
      }
      else if (e.KeyCode == Keys.F2)
      {
        BeginEditSelectedFolder();
        e.Handled = true;
        e.SuppressKeyPress = true;
      }
    }

    // ── Drag&drop каталогов и шаблонов ──────────────────────────────────────

    private void OnFolderItemDrag(object sender, ItemDragEventArgs e)
    {
      if (e.Item is TreeNode)
        DoDragDrop(e.Item, DragDropEffects.Move);
    }

    private void OnFolderDragEnter(object sender, DragEventArgs e)
    {
      e.Effect = GetFolderDropEffect(e);
    }

    private void OnFolderDragOver(object sender, DragEventArgs e)
    {
      e.Effect = GetFolderDropEffect(e);

      Point point = _folderTreeView.PointToClient(new Point(e.X, e.Y));
      TreeNode target = _folderTreeView.GetNodeAt(point);
      if (e.Effect == DragDropEffects.Move && target != null)
        _folderTreeView.SelectedNode = target;
    }

    private DragDropEffects GetFolderDropEffect(DragEventArgs e)
    {
      if (!_isAdmin)
        return DragDropEffects.None;

      TreeNode target = _folderTreeView.GetNodeAt(_folderTreeView.PointToClient(new Point(e.X, e.Y)));
      if (target == null || !(target.Tag is int))
        return DragDropEffects.None;

      if (e.Data.GetDataPresent(typeof(TreeNode)))
      {
        var source = e.Data.GetData(typeof(TreeNode)) as TreeNode;
        if (source == null || source == target || !(source.Tag is int))
          return DragDropEffects.None;
        return IsNodeAncestor(source, target) ? DragDropEffects.None : DragDropEffects.Move;
      }

      if (e.Data.GetDataPresent(typeof(TemplateDragItem)))
        return DragDropEffects.Move;

      return DragDropEffects.None;
    }

    private void OnFolderDragDrop(object sender, DragEventArgs e)
    {
      if (!_isAdmin)
        return;

      Point point = _folderTreeView.PointToClient(new Point(e.X, e.Y));
      TreeNode target = _folderTreeView.GetNodeAt(point);
      if (target == null || !(target.Tag is int))
        return;

      int targetFolderId = (int)target.Tag;

      if (e.Data.GetDataPresent(typeof(TreeNode)))
      {
        var source = e.Data.GetData(typeof(TreeNode)) as TreeNode;
        if (source == null || source == target || !(source.Tag is int))
          return;
        if (IsNodeAncestor(source, target))
          return;

        DialogResult confirm = MessageBox.Show(
            this,
            "Переместить каталог «" + (source.Text ?? string.Empty) + "» в «" + (target.Text ?? string.Empty) + "»?" +
            System.Environment.NewLine + System.Environment.NewLine +
            "Шаблоны переместятся вместе с каталогом; файлы на диске не изменяются.",
            "Шаблоны документов",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes)
          return;

        int folderId = (int)source.Tag;
        if (!_store.MoveFolder(folderId, targetFolderId))
          return;

        ClearFolderSearch(keepText: true);
        RebuildTree(folderId);
        BindList();
        return;
      }

      if (e.Data.GetDataPresent(typeof(TemplateDragItem)))
      {
        var dragged = e.Data.GetData(typeof(TemplateDragItem)) as TemplateDragItem;
        if (dragged == null || dragged.Entry == null)
          return;

        string targetPath = _store.GetFolderPath(targetFolderId);
        DialogResult confirm = MessageBox.Show(
            this,
            "Перепривязать шаблон «" + dragged.Entry.DisplayNameTrimmed + "» к каталогу «" +
            (targetPath.Length == 0 ? target.Text : targetPath) + "»?" + System.Environment.NewLine +
            System.Environment.NewLine +
            "Файл шаблона не перемещается — меняется только ссылка в каталоге шаблонов.",
            "Шаблоны документов",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes)
          return;

        if (!_store.MoveTemplate(dragged.Entry.TemplateIdTrimmed, targetFolderId))
          return;

        BindList();
      }
    }

    private static bool IsNodeAncestor(TreeNode ancestor, TreeNode node)
    {
      TreeNode current = node;
      while (current != null)
      {
        if (current == ancestor)
          return true;
        current = current.Parent;
      }
      return false;
    }

    // ── Поиск по каталогам ─────────────────────────────────────────────────

    private void SetupFolderSearch()
    {
      KeyEventHandler enterSearch = (s, e) =>
      {
        if (e.KeyCode != Keys.Enter)
          return;
        SearchFolders();
        e.Handled = true;
        e.SuppressKeyPress = true;
      };
      _folderSearchNameBox.KeyDown += enterSearch;
      _folderSearchDescriptionBox.KeyDown += enterSearch;

      EventHandler clearIfEmpty = (s, e) =>
      {
        if (string.IsNullOrEmpty(_folderSearchNameBox.Text)
            && string.IsNullOrEmpty(_folderSearchDescriptionBox.Text))
          ClearFolderSearch(keepText: true);
      };
      _folderSearchNameBox.TextChanged += clearIfEmpty;
      _folderSearchDescriptionBox.TextChanged += clearIfEmpty;

      _btnFolderSearchPrev.Click += (s, e) => ShowPreviousFolderResult();
      _btnFolderSearchNext.Click += (s, e) =>
      {
        if (_folderSearchResults.Count == 0)
          SearchFolders();
        else
          ShowNextFolderResult();
      };
      _btnFolderSearchClear.Click += (s, e) => ClearFolderSearch(keepText: false);
      _chkShowDescriptions.CheckedChanged += (s, e) =>
      {
        ApplyTreeItemHeight();
        _folderTreeView.Invalidate();
      };

      ApplySearchButtonIcons();
    }

    private void ApplySearchButtonIcons()
    {
      Image up = TryLoadMenuBitmap("Up.png");
      Image down = TryLoadMenuBitmap("Down.png");
      Image erase = TryLoadMenuBitmap("Erase.png");

      if (up != null)
      {
        _btnFolderSearchPrev.Image = up;
        _btnFolderSearchPrev.ImageAlign = ContentAlignment.MiddleCenter;
        _btnFolderSearchPrev.Text = string.Empty;
      }
      else
        _btnFolderSearchPrev.Text = "▲";

      if (down != null)
      {
        _btnFolderSearchNext.Image = down;
        _btnFolderSearchNext.ImageAlign = ContentAlignment.MiddleCenter;
        _btnFolderSearchNext.Text = string.Empty;
      }
      else
        _btnFolderSearchNext.Text = "▼";

      if (erase != null)
      {
        _btnFolderSearchClear.Image = erase;
        _btnFolderSearchClear.ImageAlign = ContentAlignment.MiddleCenter;
        _btnFolderSearchClear.Text = string.Empty;
      }
      else
        _btnFolderSearchClear.Text = "×";

      var tip = new ToolTip();
      tip.SetToolTip(_btnFolderSearchPrev, "Предыдущее совпадение в дереве");
      tip.SetToolTip(_btnFolderSearchNext, "Следующее совпадение в дереве");
      tip.SetToolTip(_btnFolderSearchClear, "Сбросить поиск по дереву");
      tip.SetToolTip(_chkShowDescriptions, "Показать описание каталогов в дереве");
    }

    private void SearchFolders()
    {
      string nameFilter = (_folderSearchNameBox.Text ?? string.Empty).Trim();
      string descriptionFilter = (_folderSearchDescriptionBox.Text ?? string.Empty).Trim();
      ClearFolderHighlights();
      _folderSearchResults.Clear();
      _folderSearchIndex = -1;

      if (nameFilter.Length == 0 && descriptionFilter.Length == 0)
      {
        _folderSearchStatusLabel.Text = string.Empty;
        return;
      }

      CollectFolderMatches(_folderTreeView.Nodes, nameFilter, descriptionFilter, _folderSearchResults);
      if (_folderSearchResults.Count == 0)
      {
        _folderSearchStatusLabel.Text = "Совпадений не найдено";
        return;
      }

      ShowNextFolderResult();
    }

    private void CollectFolderMatches(
        TreeNodeCollection nodes,
        string nameFilter,
        string descriptionFilter,
        List<TreeNode> matches)
    {
      foreach (TreeNode node in nodes)
      {
        VelumTemplateFolder folder = node.Tag is int ? _store.GetFolder((int)node.Tag) : null;
        if (VelumTemplateCatalogRules.MatchesFolderFilter(folder, nameFilter, descriptionFilter))
          matches.Add(node);
        CollectFolderMatches(node.Nodes, nameFilter, descriptionFilter, matches);
      }
    }

    private void ShowNextFolderResult()
    {
      if (_folderSearchResults.Count == 0)
        return;
      _folderSearchIndex++;
      if (_folderSearchIndex >= _folderSearchResults.Count)
        _folderSearchIndex = 0;
      ShowCurrentFolderResult();
    }

    private void ShowPreviousFolderResult()
    {
      if (_folderSearchResults.Count == 0)
      {
        SearchFolders();
        if (_folderSearchResults.Count == 0)
          return;
        _folderSearchIndex = 0;
        ShowCurrentFolderResult();
        return;
      }

      _folderSearchIndex--;
      if (_folderSearchIndex < 0)
        _folderSearchIndex = _folderSearchResults.Count - 1;
      ShowCurrentFolderResult();
    }

    private void ShowCurrentFolderResult()
    {
      if (_folderSearchIndex < 0 || _folderSearchIndex >= _folderSearchResults.Count)
        return;

      ClearFolderHighlights();
      TreeNode current = _folderSearchResults[_folderSearchIndex];
      _searchHighlightNode = current;
      ExpandParents(current);
      _folderTreeView.SelectedNode = current;
      current.EnsureVisible();
      _folderTreeView.Invalidate();
      _folderSearchStatusLabel.Text =
          "Найдено: " + (_folderSearchIndex + 1) + " из " + _folderSearchResults.Count;
      BindList();
    }

    private void ClearFolderSearch(bool keepText)
    {
      ClearFolderHighlights();
      _folderSearchResults.Clear();
      _folderSearchIndex = -1;
      _folderSearchStatusLabel.Text = string.Empty;
      if (keepText)
        return;
      _folderSearchNameBox.Text = string.Empty;
      _folderSearchDescriptionBox.Text = string.Empty;
    }

    private void ClearFolderHighlights()
    {
      _searchHighlightNode = null;
      _folderTreeView.Invalidate();
    }

    // ── Список шаблонов ────────────────────────────────────────────────────

    private void SetupList()
    {
      _listView.ColumnClick += OnListColumnClick;
      _listView.SelectedIndexChanged += (s, e) => UpdateEditorFromSelection();
      _listView.DoubleClick += (s, e) =>
      {
        // Двойной клик в списке — то же, что кнопка «Создать».
        if (GetSelectedTemplate() != null)
          OnOkClick(s, e);
      };
      _listView.ItemDrag += OnListItemDrag;
      _listView.MouseDown += OnListMouseDown;

      Image addIcon = TryLoadMenuBitmap("Add.png");
      Image deleteIcon = TryLoadMenuBitmap("Delete.png");
      Image folderIcon = TryLoadMenuBitmap("Folder.png");
      Image openIcon = TryLoadMenuBitmap("Parts.png");
      Image copyIcon = TryLoadMenuBitmap("Copy.png");

      _listMenu = new ContextMenuStrip();
      if (_isAdmin)
      {
        _listMenu.Items.Add(new ToolStripMenuItem("Добавить", addIcon, (s, e) => OnAddClick(s, e)));
        _listMenu.Items.Add(new ToolStripMenuItem("Удалить", deleteIcon, (s, e) => OnDeleteClick(s, e)));
        _listMenu.Items.Add(new ToolStripMenuItem("Копировать", copyIcon, (s, e) => CopySelectedTemplate()));
        _listMenu.Items.Add(new ToolStripMenuItem("Связать с узлом", folderIcon, (s, e) => LinkSelectedTemplateToFolder()));
        _listMenu.Items.Add(new ToolStripSeparator());
      }
      _listMenu.Items.Add(new ToolStripMenuItem("Открыть шаблон", openIcon, (s, e) => OpenSelectedTemplate()));
      _listView.ContextMenuStrip = _listMenu;
    }

    // ── Записи каталога: добавить/удалить/редактировать/связать/открыть ──────

    /// <summary>
    /// Активирует редактор для создания новой карточки (контекстное меню / кнопка «Добавить»).
    /// Файл на диске не создаётся и не копируется.
    /// </summary>
    private void AddTemplateItem()
    {
      if (!_isAdmin)
        return;

      int? folderId = GetSelectedFolderId();
      if (folderId == null)
      {
        MessageBox.Show(this, "Выберите каталог шаблонов.", "Шаблоны документов",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      _editingEntry = null;
      _isNewCard = true;
      _editorFolderId = folderId.Value;
      ClearEditor();
      // Превью следующего числового id (шаг 1) — итоговое значение проставит хранилище при сохранении.
      _cardIdBox.Text = VelumTemplateCatalogRules.ComputeNextTemplateId(_store.TemplateIds());
      _cardFolderBox.Text = _store.GetFolderPath(_editorFolderId);
      if (_cardFolderBox.Text.Length == 0)
        _cardFolderBox.Text = "(верхний уровень)";
      // Новая карточка: «Сохранить» доступен сразу (валидация полей — при сохранении).
      _btnSave.Enabled = _isAdmin;
      // «Обновить» недоступно: ещё нет сохранённой карточки и файла-источника для сверки.
      _btnRefresh.Enabled = false;
      _cardNameBox.Focus();
    }

    /// <summary>Удаляет запись из каталога шаблонов; файл шаблона на диске остаётся.</summary>
    private void DeleteSelectedTemplate()
    {
      if (!_isAdmin)
        return;

      VelumDocumentTemplateEntry entry = GetSelectedTemplate();
      if (entry == null)
        return;

      DialogResult confirm = MessageBox.Show(
          this,
          "Удалить запись шаблона «" + entry.DisplayNameTrimmed + "» (" + entry.TemplateIdTrimmed + ") из каталога?"
          + System.Environment.NewLine + System.Environment.NewLine +
          "Файл шаблона на диске не удаляется и не изменяется — убирается только ссылка из каталога.",
          "Шаблоны документов",
          MessageBoxButtons.YesNo,
          MessageBoxIcon.Warning,
          MessageBoxDefaultButton.Button2);
      if (confirm != DialogResult.Yes)
        return;

      _store.DeleteTemplate(entry.TemplateIdTrimmed);
      _editingEntry = null;
      _isNewCard = false;
      BindList();
    }

    /// <summary>
    /// Копирует выбранную запись: создаёт в каталоге новую карточку-ссылку с тем же файлом
    /// и параметрами, новым числовым <c>template_id</c> (следующий по порядку) и суффиксом
    /// <c>_copy</c> в имени. Файл шаблона на диске не копируется — реестр хранит только ссылку.
    /// </summary>
    private void CopySelectedTemplate()
    {
      if (!_isAdmin)
        return;

      VelumDocumentTemplateEntry entry = GetSelectedTemplate();
      if (entry == null)
      {
        MessageBox.Show(this, "Выберите шаблон в списке.", "Шаблоны документов",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      string copyName = entry.DisplayNameTrimmed + "_copy";
      DialogResult confirm = MessageBox.Show(
          this,
          "Скопировать запись шаблона «" + entry.DisplayNameTrimmed + "» (" + entry.TemplateIdTrimmed
          + ") с новым идентификатором и именем «" + copyName + "»?"
          + System.Environment.NewLine + System.Environment.NewLine +
          "Файл шаблона на диске не копируется — новая запись указывает на тот же файл.",
          "Шаблоны документов",
          MessageBoxButtons.YesNo,
          MessageBoxIcon.Question,
          MessageBoxDefaultButton.Button2);
      if (confirm != DialogResult.Yes)
        return;

      VelumDocumentTemplateEntry copy = CloneEntry(entry);
      // Идентификатор оставляем пустым — хранилище проставит следующий числовой id (шаг 1).
      copy.TemplateId = string.Empty;
      copy.DisplayName = copyName;

      try
      {
        VelumDocumentTemplateEntry created = _store.AddTemplate(copy);
        BindList();
        SelectTemplateInList(created.TemplateIdTrimmed);
      }
      catch (InvalidOperationException ex)
      {
        MessageBox.Show(this, ex.Message, "Шаблоны документов",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
      }
    }

    /// <summary>
    /// Создаёт независимую копию карточки (с отдельным списком параметров) для операции «Копировать».
    /// </summary>
    private static VelumDocumentTemplateEntry CloneEntry(VelumDocumentTemplateEntry source)
    {
      var copy = new VelumDocumentTemplateEntry
      {
        TemplateId = source.TemplateIdTrimmed,
        FolderId = source.FolderId,
        DisplayName = source.DisplayNameTrimmed,
        Description = source.DescriptionTrimmed,
        DocumentType = source.DocumentType,
        TemplateFile = source.TemplateFile ?? string.Empty,
        ImageFile = source.ImageFile ?? string.Empty
      };

      if (source.Parameters != null)
      {
        foreach (VelumTemplateParameter param in source.Parameters)
        {
          if (param == null || param.NameTrimmed.Length == 0)
            continue;
          var copied = new VelumTemplateParameter(
              param.NameTrimmed, param.DescriptionTrimmed, param.Type, param.DefaultValue ?? string.Empty);
          copied.NotParsed = param.NotParsed;
          copy.Parameters.Add(copied);
        }
      }

      return copy;
    }

    /// <summary>Перепривязывает выбранную запись к другому узлу дерева шаблонов.</summary>
    private void LinkSelectedTemplateToFolder()
    {
      if (!_isAdmin)
        return;

      VelumDocumentTemplateEntry entry = GetSelectedTemplate();
      if (entry == null)
      {
        MessageBox.Show(this, "Выберите шаблон в списке.", "Шаблоны документов",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      using (var form = new VelumTemplateFolderPickerForm(_store, entry.FolderId))
      {
        if (form.ShowDialog(this) != DialogResult.OK || form.SelectedFolderId == null)
          return;

        int targetFolderId = form.SelectedFolderId.Value;
        if (targetFolderId == entry.FolderId)
        {
          MessageBox.Show(this, "Запись уже привязана к выбранному каталогу.", "Шаблоны документов",
              MessageBoxButtons.OK, MessageBoxIcon.Information);
          return;
        }

        string path = _store.GetFolderPath(targetFolderId);
        DialogResult confirm = MessageBox.Show(
            this,
            "Переназначить привязку записи «" + entry.DisplayNameTrimmed + "» к каталогу «" +
            (path.Length == 0 ? "(верхний уровень)" : path) + "»?" + System.Environment.NewLine +
            System.Environment.NewLine +
            "Файл шаблона не перемещается — меняется только ссылка в каталоге шаблонов.",
            "Шаблоны документов",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes)
          return;

        _store.MoveTemplate(entry.TemplateIdTrimmed, targetFolderId);
        RebuildTree(targetFolderId);
        BindList();
        SelectTemplateInList(entry.TemplateIdTrimmed);
      }
    }

    /// <summary>
    /// Открывает файл шаблона. Если доступен экземпляр SolidWorks — открывает сам файл
    /// через <c>OpenDoc6</c> (в том числе <c>*.prtdot/.asmdot/.drwdot</c> — они открываются
    /// на редактирование как шаблоны), иначе откатывается на оболочку Windows.
    /// Запись каталога при этом не меняется.
    /// </summary>
    /// <remarks>
    /// Раньше файл открывался через <c>Process.Start</c> с <c>UseShellExecute</c>:
    /// для <c>*.prtdot</c> и т. п. ассоциация в реестре Windows часто отсутствует,
    /// и система показывала «Выберите приложение». SolidWorks открывает такие файлы сам.
    /// templates-ветка через <c>NewDocument</c> убрана: она создавала НОВУЮ деталь из
    /// шаблона вместо открытия самого шаблона на правку (случай 71).
    /// </remarks>
    private void OpenSelectedTemplate()
    {
      VelumDocumentTemplateEntry entry = GetSelectedTemplate();
      if (entry == null)
        return;

      string path;
      string error;
      if (!VelumDocumentTemplateCatalogLoader.TryResolveTemplateFilePath(entry, out path, out error))
      {
        MessageBox.Show(this, error, "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      if (_sw == null)
      {
        OpenTemplateViaShell(path);
        return;
      }

      try
      {
        // Открываем сам файл (в том числе *.prtdot/*.asmdot/*.drwdot): OpenDoc6 открывает
        // шаблон на редактирование. NewDocument для шаблонов не используем — он создаёт
        // НОВЫЙ документ из шаблона, а не открывает сам шаблон (случай 71).
        int openErrors = 0;
        int openWarnings = 0;
        ModelDoc2 model = _sw.OpenDoc6(
            path,
            (int)ResolveTemplateDocType(path),
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
            string.Empty,
            ref openErrors,
            ref openWarnings) as ModelDoc2;
        if (model == null && openErrors != 0)
        {
          MessageBox.Show(this,
              "Не удалось открыть файл шаблона в SolidWorks (ошибки: " + openErrors +
              ", предупреждения: " + openWarnings + "):" + System.Environment.NewLine + path,
              "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
      }
      catch (Exception ex)
      {
        MessageBox.Show(this, "Не удалось открыть файл шаблона в SolidWorks:" + System.Environment.NewLine +
            path + System.Environment.NewLine + System.Environment.NewLine + ex.Message,
            "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
      }
    }

    /// <summary>Откатный путь открытия файла — оболочкой Windows (если SolidWorks недоступен).</summary>
    private void OpenTemplateViaShell(string path)
    {
      try
      {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
          FileName = path,
          UseShellExecute = true
        });
      }
      catch (Exception ex)
      {
        MessageBox.Show(this, "Не удалось открыть файл шаблона:" + System.Environment.NewLine +
            path + System.Environment.NewLine + System.Environment.NewLine + ex.Message,
            "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
      }
    }

    /// <summary>Тип документа SolidWorks для API по файлу шаблона (по его расширению).</summary>
    private static swDocumentTypes_e ResolveTemplateDocType(string path)
    {
      switch (VelumTemplateCatalogRules.DetectDocumentTypeByExtension(path))
      {
        case VelumTemplateDocumentType.Part:
          return swDocumentTypes_e.swDocPART;
        case VelumTemplateDocumentType.Assembly:
          return swDocumentTypes_e.swDocASSEMBLY;
        case VelumTemplateDocumentType.Drawing:
          return swDocumentTypes_e.swDocDRAWING;
        default:
          return swDocumentTypes_e.swDocNONE;
      }
    }

    /// <summary>Выделяет в списке запись с указанным идентификатором (после правки/добавления).</summary>
    private void SelectTemplateInList(string templateId)
    {
      string id = (templateId ?? string.Empty).Trim();
      if (id.Length == 0)
        return;

      foreach (ListViewItem row in _listView.Items)
      {
        var drag = row.Tag as TemplateDragItem;
        if (drag == null || drag.Entry == null)
          continue;
        if (!string.Equals(drag.Entry.TemplateIdTrimmed, id, StringComparison.OrdinalIgnoreCase))
          continue;

        row.Selected = true;
        row.Focused = true;
        row.EnsureVisible();
        // Переводим фокус на список — сразу можно создать документ по выделенному шаблону.
        _listView.Focus();
        return;
      }
    }

    private void OnListMouseDown(object sender, MouseEventArgs e)
    {
      if (e.Button == MouseButtons.Right)
      {
        ListViewItem item = _listView.GetItemAt(e.X, e.Y);
        if (item != null)
          item.Selected = true;
      }
    }

    private void OnListItemDrag(object sender, ItemDragEventArgs e)
    {
      if (!_isAdmin || !(e.Item is ListViewItem))
        return;

      var row = (ListViewItem)e.Item;
      var dragItem = row.Tag as TemplateDragItem;
      if (dragItem == null)
        return;

      DoDragDrop(dragItem, DragDropEffects.Move);
    }

    private void SetupFilters()
    {
      // Фильтрация живая: условия складываются (И), поэтому достаточно перечитать поля.
      EventHandler liveFilter = (s, e) => ApplyItemFiltersFromUi();
      _filterNameBox.TextChanged += liveFilter;
      _filterDescriptionBox.TextChanged += liveFilter;

      // Enter в полях фильтра — не команда «Создать», а просто подтверждение ввода.
      KeyEventHandler swallowEnter = (s, e) =>
      {
        if (e.KeyCode != Keys.Enter)
          return;
        ApplyItemFiltersFromUi();
        e.Handled = true;
        e.SuppressKeyPress = true;
      };
      _filterNameBox.KeyDown += swallowEnter;
      _filterDescriptionBox.KeyDown += swallowEnter;

      _btnFilterReset.Click += (s, e) => ResetItemFilters();
      _btnFilterHelp.Click += (s, e) => VelumListFilterHelper.ShowHelp(this);

      ApplyFilterButtonIcons();
    }

    /// <summary>Возвращает «Сброс» фильтра списка к виду квадратной кнопки с красным крестиком.</summary>
    private void ApplyFilterButtonIcons()
    {
      Image erase = TryLoadMenuBitmap("Erase.png");
      if (erase != null)
      {
        _btnFilterReset.Image = erase;
        _btnFilterReset.ImageAlign = ContentAlignment.MiddleCenter;
        _btnFilterReset.Text = string.Empty;
      }
      else
        _btnFilterReset.Text = "×";

      var tip = new ToolTip();
      tip.SetToolTip(_btnFilterReset, "Очистить фильтры списка");
      tip.SetToolTip(_btnFilterHelp, "Справка по маскам фильтра");
      tip.SetToolTip(_filterNameBox, "Фильтр по имени шаблона (применяется при вводе)");
      tip.SetToolTip(_filterDescriptionBox, "Фильтр по описанию шаблона (применяется при вводе)");
    }

    /// <summary>Очищает поля фильтра списка и показывает все записи каталога.</summary>
    private void ResetItemFilters()
    {
      _filterNameBox.Text = string.Empty;
      _filterDescriptionBox.Text = string.Empty;
      _activeFilterName = string.Empty;
      _activeFilterDescription = string.Empty;
      BindList();
    }

    private void ApplyItemFiltersFromUi()
    {
      _activeFilterName = (_filterNameBox.Text ?? string.Empty).Trim();
      _activeFilterDescription = (_filterDescriptionBox.Text ?? string.Empty).Trim();
      BindList();
    }

    private void BindList()
    {
      int? folderId = GetSelectedFolderId();
      _listView.BeginUpdate();
      try
      {
        _listView.Items.Clear();
        if (folderId == null)
        {
          _listStatusLabel.Text = string.Empty;
          return;
        }

        List<VelumDocumentTemplateEntry> items =
            new List<VelumDocumentTemplateEntry>(_store.GetTemplatesInFolderTree(folderId.Value));
        items = ApplyItemFilters(items);
        SortItems(items);

        foreach (VelumDocumentTemplateEntry entry in items)
        {
          var row = new ListViewItem(entry.DisplayNameTrimmed)
          {
            Tag = new TemplateDragItem(entry)
          };
          row.SubItems.Add(entry.DescriptionTrimmed);
          row.SubItems.Add(entry.TemplateFile ?? string.Empty);
          _listView.Items.Add(row);
        }

        _listStatusLabel.Text = "Записей: " + _listView.Items.Count;
      }
      finally
      {
        _listView.EndUpdate();
      }

      UpdateEditorFromSelection();
    }

    private List<VelumDocumentTemplateEntry> ApplyItemFilters(List<VelumDocumentTemplateEntry> items)
    {
      if (string.IsNullOrEmpty(_activeFilterName) && string.IsNullOrEmpty(_activeFilterDescription))
        return items;

      var filtered = new List<VelumDocumentTemplateEntry>(items.Count);
      foreach (VelumDocumentTemplateEntry entry in items)
      {
        if (!string.IsNullOrEmpty(_activeFilterName)
            && !VelumListFilterHelper.Matches(entry.DisplayNameTrimmed, _activeFilterName))
          continue;
        if (!string.IsNullOrEmpty(_activeFilterDescription)
            && !VelumListFilterHelper.Matches(entry.DescriptionTrimmed, _activeFilterDescription))
          continue;
        filtered.Add(entry);
      }

      return filtered;
    }

    private void SortItems(List<VelumDocumentTemplateEntry> items)
    {
      int direction = _sortOrder == SortOrder.Descending ? -1 : 1;
      items.Sort((a, b) =>
      {
        int cmp;
        switch (_sortColumn)
        {
          case 1:
            cmp = string.Compare(a.DescriptionTrimmed, b.DescriptionTrimmed, StringComparison.CurrentCultureIgnoreCase);
            break;
          case 2:
            cmp = string.Compare(a.TemplateFile ?? string.Empty, b.TemplateFile ?? string.Empty, StringComparison.CurrentCultureIgnoreCase);
            break;
          default:
            cmp = string.Compare(a.DisplayNameTrimmed, b.DisplayNameTrimmed, StringComparison.CurrentCultureIgnoreCase);
            break;
        }

        if (cmp == 0)
          cmp = string.Compare(a.TemplateIdTrimmed, b.TemplateIdTrimmed, StringComparison.OrdinalIgnoreCase);
        return cmp * direction;
      });
    }

    private void OnListColumnClick(object sender, ColumnClickEventArgs e)
    {
      if (e.Column == _sortColumn)
        _sortOrder = _sortOrder == SortOrder.Ascending ? SortOrder.Descending : SortOrder.Ascending;
      else
      {
        _sortColumn = e.Column;
        _sortOrder = SortOrder.Ascending;
      }

      BindList();
    }

    private VelumDocumentTemplateEntry GetSelectedTemplate()
    {
      if (_listView.SelectedItems.Count == 0)
        return null;
      var item = _listView.SelectedItems[0].Tag as TemplateDragItem;
      return item?.Entry;
    }

    // ── Предпросмотр параметров ────────────────────────────────────────────

    /// <summary>
    /// Обновляет редактор при изменении выделения в списке.
    /// Блок «Параметры шаблона» всегда доступен на изменение (для админа), поэтому
    /// при выборе записи просто привязываем редактор к ней и загружаем её данные.
    /// </summary>
    private void UpdateEditorFromSelection()
    {
      VelumDocumentTemplateEntry entry = GetSelectedTemplate();

      // Выбор реальной записи выходит из режима «новая несохранённая карточка».
      if (_isNewCard && entry != null)
        _isNewCard = false;

      // Не новая карточка — всегда перезагружаем редактор данными выбранной записи.
      if (!_isNewCard)
      {
        _editingEntry = entry;
        LoadCardToEditor(entry);
      }

      ShowPreviewImage(entry);
      // Кнопки «Удалить»/«Сохранить» активны, когда есть выбранная карточка (админу).
      _btnDelete.Enabled = _isAdmin && entry != null;
      _btnSave.Enabled = _isAdmin && entry != null;
      // «Обновить» — сверка параметров карточки с файлом-источником; нужна выбранная карточка.
      _btnRefresh.Enabled = _isAdmin && entry != null;
    }

    /// <summary>
    /// Показывает рисунок выбранного шаблона в правой части блока предпросмотра.
    /// Файл читается через <see cref="VelumPathExists.ReadAllBytesWithTimeout"/> —
    /// на недоступной сетевой шаре прямой <c>new Bitmap(path)</c> подвесил бы UI
    /// SolidWorks. Путь в реестре хранится относительно корня каталога шаблонов.
    /// </summary>
    private void ShowPreviewImage(VelumDocumentTemplateEntry entry)
    {
      DisposePreviewImage();
      _currentPreviewPath = string.Empty;

      if (entry == null)
      {
        _previewPicture.Image = null;
        _previewPicture.SizeMode = PictureBoxSizeMode.CenterImage;
        return;
      }

      string relative = entry.ImageFileTrimmed;
      if (relative.Length == 0 || !VelumTemplateCatalogRules.IsSupportedImageFile(relative))
        return;

      string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
      string full;
      try
      {
        full = Path.IsPathRooted(relative) ? relative : Path.Combine(root, relative);
      }
      catch
      {
        return;
      }

      byte[] bytes = VelumPathExists.ReadAllBytesWithTimeout(full);
      if (bytes == null || bytes.Length == 0)
        return;

      try
      {
        using (var ms = new MemoryStream(bytes))
        {
          _currentPreviewImage = Image.FromStream(ms);
        }
      }
      catch
      {
        // Битый или нечитаемый растр — показываем пустую область, не мешая работе.
        _currentPreviewImage = null;
      }

      _previewPicture.Image = _currentPreviewImage;
      _previewPicture.SizeMode = _currentPreviewImage == null
          ? PictureBoxSizeMode.CenterImage
          : PictureBoxSizeMode.Zoom;

      // Запоминаем путь показанного рисунка: по ДБ-клику он откроется в системном просмотрщике.
      if (_currentPreviewImage != null)
        _currentPreviewPath = full;
    }

    /// <summary>
    /// ДБ-клик по предпросмотру рисунка — открывает файл в системном просмотрщике по умолчанию.
    /// </summary>
    private void OnPreviewPictureDoubleClick(object sender, EventArgs e)
    {
      if (_currentPreviewPath.Length == 0)
        return;

      try
      {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
          FileName = _currentPreviewPath,
          UseShellExecute = true
        });
      }
      catch (Exception ex)
      {
        MessageBox.Show(this, "Не удалось открыть файл рисунка:" + System.Environment.NewLine +
            _currentPreviewPath + System.Environment.NewLine + System.Environment.NewLine + ex.Message,
            "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
      }
    }

    /// <summary>Освобождает предыдущий рисунок предпросмотра (GDI+-ресурс).</summary>
    private void DisposePreviewImage()
    {
      if (_currentPreviewImage != null)
      {
        _previewPicture.Image = null;
        _currentPreviewImage.Dispose();
        _currentPreviewImage = null;
      }
    }

    /// <summary>При закрытии освобождает GDI+-ресурс предпросмотра рисунка.</summary>
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
      DisposePreviewImage();
      base.OnFormClosed(e);
    }

    /// <summary>Загружает данные карточки в поля редактора и таблицу параметров.</summary>
    private void LoadCardToEditor(VelumDocumentTemplateEntry entry)
    {
      if (entry == null)
      {
        ClearEditor();
        _previewPicture.Image = null;
        return;
      }

      _cardIdBox.Text = entry.TemplateIdTrimmed;
      _cardNameBox.Text = entry.DisplayNameTrimmed;
      _cardDescriptionBox.Text = entry.DescriptionTrimmed;

      // Тип: сопоставление enum → индекс комбобокса.
      int typeIndex = TypeToIndex(entry.DocumentType);
      _cardTypeBox.SelectedIndex = typeIndex >= 0 ? typeIndex : 0;

      _cardFileBox.Text = entry.TemplateFile ?? string.Empty;
      // Привязываем редактор к каталогу выбранной карточки, иначе сохранение
      // использует stale _editorFolderId (часто 0 — корень), и запись «пропадает»
      // из дерева (дерево показывает только каталоги с id > 0).
      _editorFolderId = entry.FolderId;
      _cardFolderBox.Text = _store.GetFolderPath(entry.FolderId);
      if (_cardFolderBox.Text.Length == 0)
        _cardFolderBox.Text = "(верхний уровень)";
      _cardImageBox.Text = entry.ImageFile ?? string.Empty;

      PopulateGridFromEntry(entry);

      // Миграция описаний по предложению: для параметров со смыслом из справочника
      // описания вида «П1: полка 1» предлагается замена на «П1: смысл». Решение —
      // за конструктором (batch-режим не делаем, одна попытка на открытие шаблона).
      if (_isAdmin)
        OfferDescriptionMigration(entry);
    }

    /// <summary>
    /// Предлагает конструктору миграцию описаний параметров: для каждого параметра,
    /// чьё имя разбирается по справочнику токенов и описание отличается от описания,
    /// собранного из смыслов ВСЕХ токенов имени, показывается предложение замены.
    /// Принятые описания применяются к таблице; в каталог запись выполняется при «Сохранить».
    /// Отказ («Нет») запоминается в <see cref="_declinedDescriptionMigrations"/>: при
    /// повторном открытии той же карточки с тем же набором параметров окно не всплывает.
    /// </summary>
    /// <param name="entry">Открываемая карточка шаблона.</param>
    private void OfferDescriptionMigration(VelumDocumentTemplateEntry entry)
    {
      if (entry == null || entry.Parameters == null || entry.Parameters.Count == 0)
        return;

      var suggestions = BuildDescriptionMigrationSuggestions(entry);
      if (suggestions.Count == 0)
        return;

      var lines = new List<string>();
      foreach (KeyValuePair<VelumTemplateParameter, string> pair in suggestions)
        lines.Add("«" + pair.Key.NameTrimmed + "»: «" + pair.Key.DescriptionTrimmed
            + "» → «" + pair.Value + "»");

      DialogResult choice = MessageBox.Show(this,
          "Для параметров этого шаблона описания не соответствуют кодам справочника.\n\n"
          + string.Join(System.Environment.NewLine, lines)
          + System.Environment.NewLine + System.Environment.NewLine
          + "Заменить описания на «код: смысл» из справочника?",
          "Параметры шаблона", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
      if (choice != DialogResult.Yes)
      {
        // Отказ запоминается: ключ включает идентификатор шаблона, имя и текущее описание
        // параметра — повторное открытие той же карточки окном больше не накрывается.
        foreach (KeyValuePair<VelumTemplateParameter, string> pair in suggestions)
          _declinedDescriptionMigrations.Add(DescriptionMigrationKey(entry, pair.Key));
        return;
      }

      // Применяем принятые описания к строкам таблицы (в каталог — при «Сохранить»).
      foreach (KeyValuePair<VelumTemplateParameter, string> pair in suggestions)
      {
        foreach (DataGridViewRow row in _paramsGrid.Rows)
        {
          if (row.IsNewRow)
            continue;
          string name = Convert.ToString(row.Cells["colParamName"].Value ?? string.Empty).Trim();
          if (!string.Equals(name, pair.Key.NameTrimmed, StringComparison.OrdinalIgnoreCase))
            continue;

          row.Cells["colParamDescription"].Value = pair.Value;
          break;
        }
      }

      _paramsGrid.Invalidate();
    }

    /// <summary>
    /// Ключ отклонённого предложения миграции: идентификатор шаблона + имя и описание параметра.
    /// Описание в ключе нужно, чтобы после принятой миграции (описание изменилось) новое
    /// предложение при следующем открытии всё же могло появиться.
    /// </summary>
    /// <param name="entry">Карточка шаблона.</param>
    /// <param name="parameter">Параметр, чьё предложение отклонено.</param>
    /// <returns>Ключ для <see cref="_declinedDescriptionMigrations"/>.</returns>
    private static string DescriptionMigrationKey(
        VelumDocumentTemplateEntry entry, VelumTemplateParameter parameter)
    {
      string id = entry != null ? entry.TemplateIdTrimmed : string.Empty;
      string name = parameter != null ? parameter.NameTrimmed : string.Empty;
      string description = parameter != null ? parameter.DescriptionTrimmed : string.Empty;
      return id + "|" + name + "|" + description;
    }

    /// <summary>Очищает все поля редактора.</summary>
    private void ClearEditor()
    {
      _cardIdBox.Text = string.Empty;
      _cardNameBox.Text = string.Empty;
      _cardDescriptionBox.Text = string.Empty;
      _cardTypeBox.SelectedIndex = -1;
      _cardFileBox.Text = string.Empty;
      _cardFolderBox.Text = string.Empty;
      _cardImageBox.Text = string.Empty;
      _paramsGrid.Rows.Clear();
    }

    /// <summary>Заполняет таблицу параметров из карточки.</summary>
    /// <remarks>
    /// Столбец «Тип» из таблицы убран: в шаблоне хранятся только геометрические параметры,
    /// а они всегда числовые, поэтому отдельная колонка для типа избыточна.
    /// Имена, не разбираемые по справочнику токенов, помечаются статусом «не парсится»
    /// (подсказка в ячейке имени) — это статус реестра, а не ошибка.
    /// </remarks>
    private void PopulateGridFromEntry(VelumDocumentTemplateEntry entry)
    {
      _paramsGrid.Rows.Clear();
      if (entry.Parameters == null)
        return;
      foreach (VelumTemplateParameter param in entry.Parameters)
      {
        if (param == null || param.NameTrimmed.Length == 0)
          continue;
        _paramsGrid.Rows.Add(param.NameTrimmed, param.DescriptionTrimmed, param.DefaultValue ?? string.Empty);
        ApplyNotParsedStatus(_paramsGrid.Rows[_paramsGrid.Rows.Count - 1], param.NameTrimmed);
      }
    }

    /// <summary>Метка строки таблицы параметров со статусом «имя не парсится» (в <c>row.Tag</c>).</summary>
    private const string NotParsedTag = "notParsed";

    /// <summary>
    /// Помечает строку таблицы статусом «имя не разбирается по справочнику токенов»:
    /// подсказка в ячейке имени и метка в <c>row.Tag</c> (легаси-имя работает как есть,
    /// нормализация — при перерегистрации через редактор имени).
    /// </summary>
    /// <param name="row">Строка таблицы параметров.</param>
    /// <param name="name">Имя параметра (полное, с суффиксом <c>@фича</c>).</param>
    private void ApplyNotParsedStatus(DataGridViewRow row, string name)
    {
      if (row == null)
        return;

      List<string> codes;
      bool parsed = VelumTemplateCatalogRules.TryParseParameterName(
          name, VelumTemplateTokenCatalog.GetRepository(), out codes);
      row.Tag = parsed ? null : NotParsedTag;
      row.Cells["colParamName"].ToolTipText = parsed
          ? "Имя разбирается по справочнику токенов."
          : "Имя не разбирается по справочнику токенов — перерегистрируйте через «Редактировать параметр».";
    }

    /// <summary>
    /// Собирает значения параметров из таблицы <c>_paramsGrid</c> в <see cref="ParameterValues"/>
    /// с валидацией по типу (числовые поля не должны содержать текст).
    /// </summary>
    private bool TryCollectParameterValues(out string error)
    {
      error = null;
      // Фиксируем незавершённое редактирование ячейки, иначе «Создать» прочитает старое значение.
      _paramsGrid.EndEdit();
      ParameterValues.Clear();
      foreach (DataGridViewRow row in _paramsGrid.Rows)
      {
        if (row.IsNewRow)
          continue;
        string name = Convert.ToString(row.Cells["colParamName"].Value ?? string.Empty).Trim();
        if (name.Length == 0)
          continue;
        // Тип всегда числовой: в шаблоне хранятся только геометрические параметры (столбец «Тип» убран).
        string type = VelumTemplateCatalogRules.NumberType;
        string value = Convert.ToString(row.Cells["colParamValue"].Value ?? string.Empty).Trim();

        string validationError;
        if (!VelumTemplateCatalogRules.TryValidateParameterValue(type, value, out validationError))
        {
          error = "Параметр «" + name + "»: " + validationError;
          _paramsGrid.CurrentCell = row.Cells["colParamValue"];
          return false;
        }

        ParameterValues[name] = value;
      }
      return true;
    }

    // ── Редактор карточки ──────────────────────────────────────────────────

    /// <summary>Инициализирует блок редактора: таблица параметров доступна только на чтение значений и описания.</summary>
    private void SetupEditor()
    {
      _paramsGrid.DataError += (s, e) => { e.ThrowException = false; };
      SetupParamsGridMenu();

      // Кнопки редактора по умолчанию неактивны (нет выбранной карточки).
      _btnSave.Enabled = false;
      _btnDelete.Enabled = false;
      _btnRefresh.Enabled = false;
    }

    /// <summary>
    /// Контекстное меню таблицы параметров: «Редактировать параметр» открывает
    /// модальный сборщик имени по кодам справочника <c>parameter-codes.json</c>;
    /// «Вверх»/«Вниз» перемещают выбранную строку на одну позицию (порядок строк
    /// сохраняется в карточке при «Сохранить»).
    /// </summary>
    private void SetupParamsGridMenu()
    {
      _paramsGrid.ContextMenuStrip = new ContextMenuStrip();
      _paramsGrid.ContextMenuStrip.Items.Add(
          new ToolStripMenuItem("Редактировать параметр",
              TryLoadMenuBitmap("Modify.png"),
              (s, e) => EditSelectedParameterName()));
      _paramsGrid.ContextMenuStrip.Items.Add(
          new ToolStripMenuItem("Вверх",
              TryLoadMenuBitmap("Up.png"),
              (s, e) => MoveSelectedParamRow(-1)));
      _paramsGrid.ContextMenuStrip.Items.Add(
          new ToolStripMenuItem("Вниз",
              TryLoadMenuBitmap("Down.png"),
              (s, e) => MoveSelectedParamRow(+1)));
      _paramsGrid.ContextMenuStrip.Opening += OnParamsGridMenuOpening;
    }

    /// <summary>
    /// Пункты контекстного меню таблицы параметров доступны только администратору
    /// и только при выбранной строке; «Вверх» отключается на первой строке,
    /// «Вниз» — на последней.
    /// </summary>
    /// <param name="sender">Источник события.</param>
    /// <param name="e">Аргументы события.</param>
    private void OnParamsGridMenuOpening(object sender, CancelEventArgs e)
    {
      var menu = _paramsGrid.ContextMenuStrip;
      if (menu == null || menu.Items.Count == 0)
        return;

      bool rowSelected = _isAdmin && _paramsGrid.CurrentRow != null && !_paramsGrid.CurrentRow.IsNewRow;
      menu.Items[0].Enabled = rowSelected;

      if (menu.Items.Count > 2)
      {
        int index = rowSelected ? _paramsGrid.CurrentRow.Index : -1;
        menu.Items[1].Enabled = rowSelected && index > 0;
        menu.Items[2].Enabled = rowSelected && index >= 0 && index < _paramsGrid.Rows.Count - 1;
      }
    }

    /// <summary>
    /// Перемещает выбранную строку таблицы параметров на одну позицию вверх или вниз:
    /// меняются местами значения ячеек всех колонок, метка статуса «не парсится»
    /// (<c>row.Tag</c>) и подсказка ячейки имени. Порядок строк сохраняется в карточке
    /// при «Сохранить» (сборка параметров обходит строки по порядку).
    /// </summary>
    /// <param name="delta">-1 — вверх, +1 — вниз.</param>
    private void MoveSelectedParamRow(int delta)
    {
      if (!_isAdmin)
        return;

      _paramsGrid.EndEdit();
      DataGridViewRow row = _paramsGrid.CurrentRow;
      if (row == null || row.IsNewRow)
        return;

      int target = row.Index + delta;
      if (target < 0 || target >= _paramsGrid.Rows.Count)
        return;

      DataGridViewRow other = _paramsGrid.Rows[target];

      // Значения ячеек всех колонок меняются местами.
      foreach (DataGridViewColumn column in _paramsGrid.Columns)
      {
        object value = row.Cells[column.Index].Value;
        row.Cells[column.Index].Value = other.Cells[column.Index].Value;
        other.Cells[column.Index].Value = value;
      }

      // Метка статуса «не парсится» и подсказка ячейки имени следуют за строкой.
      object tag = row.Tag;
      row.Tag = other.Tag;
      other.Tag = tag;

      string tip = row.Cells["colParamName"].ToolTipText;
      row.Cells["colParamName"].ToolTipText = other.Cells["colParamName"].ToolTipText;
      other.Cells["colParamName"].ToolTipText = tip;

      // Выделение остаётся на перемещённой строке.
      _paramsGrid.CurrentCell = _paramsGrid.Rows[target].Cells["colParamName"];
    }

    /// <summary>
    /// Открывает модальный редактор имени выбранного параметра и подставляет собранное
    /// имя и описание в таблицу параметров. Имя применяется к строке сразу; запись в
    /// файл шаблона выполняется при нажатии «Сохранить» на форме шаблонов.
    /// </summary>
    private void EditSelectedParameterName()
    {
      if (!_isAdmin)
        return;

      _paramsGrid.EndEdit();
      DataGridViewRow row = _paramsGrid.CurrentRow;
      if (row == null || row.IsNewRow)
      {
        MessageBox.Show(this, "Выберите параметр в таблице.", "Параметры шаблона",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      string currentName = Convert.ToString(row.Cells["colParamName"].Value ?? string.Empty).Trim();
      if (currentName.Length == 0)
      {
        MessageBox.Show(this, "В выбранной строке не задано имя параметра.", "Параметры шаблона",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      string currentDescription =
          Convert.ToString(row.Cells["colParamDescription"].Value ?? string.Empty).Trim();

      // Имена остальных параметров — для проверки уникальности полного имени.
      var others = new List<string>();
      foreach (DataGridViewRow other in _paramsGrid.Rows)
      {
        if (other == null || other.IsNewRow || other.Index == row.Index)
          continue;
        string name = Convert.ToString(other.Cells["colParamName"].Value ?? string.Empty).Trim();
        if (name.Length > 0)
          others.Add(name);
      }

      using (var form = new VelumTemplateParameterNameForm(
          currentName, currentDescription, others))
      {
        if (form.ShowDialog(this) != DialogResult.OK)
          return;

        row.Cells["colParamName"].Value = form.ParameterName + NameSuffix(currentName);
        row.Cells["colParamDescription"].Value = form.ParameterDescription;

        // Перерегистрация имени: статус «не парсится» снимается (имя собрано из кодов
        // справочника, значит разбирается по грамматике).
        ApplyNotParsedStatus(row, form.ParameterName + NameSuffix(currentName));

        _paramsGrid.CurrentCell = row.Cells["colParamName"];
        _paramsGrid.Invalidate();
      }
    }

    /// <summary>
    /// Суффикс полного имени параметра после <c>@</c> (имя фичи, например <c>@Эскиз1</c>):
    /// при переименовании по кодам он сохраняется, чтобы параметр остался привязан к своей фиче.
    /// </summary>
    /// <param name="fullName">Текущее полное имя параметра.</param>
    private static string NameSuffix(string fullName)
    {
      string value = (fullName ?? string.Empty).Trim();
      int at = value.IndexOf('@');
      return at < 0 ? string.Empty : value.Substring(at);
    }

    /// <summary>Кнопка / контекстное меню «Добавить»: создаёт новую карточку в редакторе.</summary>
    private void OnAddClick(object sender, EventArgs e)
    {
      AddTemplateItem();
    }

    /// <summary>Кнопка «Сохранить»: сохраняет карточку с подтверждением и валидацией.</summary>
    private void OnSaveClick(object sender, EventArgs e)
    {
      if (!_isAdmin)
        return;

      // Фиксируем незавершённое редактирование ячейки таблицы параметров до чтения значений.
      _paramsGrid.EndEdit();

      // Валидация обязательных полей.
      string name = (_cardNameBox.Text ?? string.Empty).Trim();
      if (name.Length == 0)
      {
        MessageBox.Show(this, "Укажите имя шаблона — оно показывается в списке.",
            "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _cardNameBox.Focus();
        return;
      }

      // Тип обязателен: шаблон бывает только деталь / сборка / чертёж.
      if (_cardTypeBox.SelectedIndex < 0)
      {
        MessageBox.Show(this, "Выберите тип документа шаблона (Деталь, Сборка или Чертёж).",
            "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _cardTypeBox.Focus();
        return;
      }

      // Каталог обязателен: запись без каталога (id 0) не отображается в дереве.
      if (_editorFolderId <= 0)
      {
        MessageBox.Show(this, "Выберите каталог шаблонов (кнопка «Обзор…» рядом с полем «Каталог»).",
            "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _btnBrowseCardFolder.Focus();
        return;
      }

      string file = (_cardFileBox.Text ?? string.Empty).Trim();
      if (file.Length == 0)
      {
        MessageBox.Show(this,
            "Укажите файл шаблона (или нажмите «Обзор…»)." + System.Environment.NewLine + System.Environment.NewLine
            + "Файл в каталоге хранится путём относительно корня шаблонов; сам файл не копируется.",
            "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _cardFileBox.Focus();
        return;
      }

      // Проверка существования файла (предупреждение, не блокировка).
      string full = ResolveFull(file);
      if (full.Length > 0 && !VelumPathExists.FileExists(full))
      {
        MessageBox.Show(this,
            "Файл шаблона не найден:" + System.Environment.NewLine + full
            + System.Environment.NewLine + System.Environment.NewLine
            + "Запись будет сохранена, но «Открыть шаблон» и создание документа не сработают, "
            + "пока путь не станет верным.",
            "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
      }

      // Валидация параметров по типу.
      string paramError;
      if (!TryValidateGridParameters(out paramError))
      {
        MessageBox.Show(this, paramError, "Шаблоны документов",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      // Подтверждение сохранения.
      string action = _isNewCard ? "Добавить" : "Сохранить изменения";
      DialogResult confirm = MessageBox.Show(
          this,
          action + " карточку «" + name + "» в каталог шаблонов?",
          "Шаблоны документов",
          MessageBoxButtons.YesNo,
          MessageBoxIcon.Question,
          MessageBoxDefaultButton.Button2);
      if (confirm != DialogResult.Yes)
        return;

      VelumDocumentTemplateEntry entry = BuildEntryFromEditor();

      try
      {
        if (_isNewCard)
        {
          VelumDocumentTemplateEntry created = _store.AddTemplate(entry);
          _editingEntry = created;
          _isNewCard = false;
          _cardIdBox.Text = created.TemplateIdTrimmed;
          BindList();
          SelectTemplateInList(created.TemplateIdTrimmed);
        }
        else
        {
          int oldFolderId = _editingEntry != null ? _editingEntry.FolderId : entry.FolderId;
          _store.UpdateTemplate(entry.TemplateIdTrimmed, entry);
          if (oldFolderId != entry.FolderId)
            RebuildTree(entry.FolderId);
          BindList();
          SelectTemplateInList(entry.TemplateIdTrimmed);
        }
      }
      catch (InvalidOperationException ex)
      {
        MessageBox.Show(this, ex.Message, "Шаблоны документов",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      SyncParametersToTemplateFile(entry);

      // Блок параметров остаётся редактируемым: редактор привязан к сохранённой карточке.
      _editingEntry = entry;
      _isNewCard = false;
      _btnSave.Enabled = _isAdmin;
      _btnDelete.Enabled = _isAdmin;
      _btnRefresh.Enabled = _isAdmin;
    }

    /// <summary>
    /// Записывает значения параметров карточки в файл шаблона SolidWorks
    /// (только размеры эскизов по полным именам типа <c>D1@Эскиз1</c>).
    /// </summary>
    /// <remarks>
    /// Ограждено <c>try/catch</c>: сбой COM-записи не должен отменять уже выполненное
    /// сохранение карточки в каталог (см. случай 65 — AV на несохранённом документе).
    /// </remarks>
    private void SyncParametersToTemplateFile(VelumDocumentTemplateEntry entry)
    {
      if (entry == null || entry.Parameters == null || entry.Parameters.Count == 0)
        return;
      if (_sw == null)
        return;

      string full = ResolveFull(entry.TemplateFile);
      if (full.Length == 0 || !VelumPathExists.FileExists(full))
        return;

      IList<string> errors;
      try
      {
        VelumTemplateParameterSyncHelper.TryWriteTemplateParameters(_sw, full, entry.Parameters, out errors);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template selector: write params sync failed — " + ex.Message);
        MessageBox.Show(this,
            "Карточка сохранена в каталог, но параметры не записаны в файл шаблона:"
            + System.Environment.NewLine + ex.Message,
            "Параметры шаблона", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      ShowParameterSyncMessages(errors, MessageBoxIcon.Warning);
    }

    /// <summary>Кнопка / контекстное меню «Удалить»: удаляет карточку с подтверждением.</summary>
    private void OnDeleteClick(object sender, EventArgs e)
    {
      DeleteSelectedTemplate();
    }

    /// <summary>
    /// Кнопка «Обновить»: сверяет параметры сохранённой карточки с параметрами файла-источника.
    /// </summary>
    /// <remarks>
    /// Набор параметров приводится к набору файла-источника: отсутствующие в файле имена
    /// удаляются из карточки, недостающие — добавляются с типом/значением из SolidWorks.
    /// Описания и значения уже существующих параметров сохраняются. Результат сразу
    /// записывается в каталог (persist), чтобы карточка не осталась рассинхронизированной.
    /// </remarks>
    private void OnRefreshClick(object sender, EventArgs e)
    {
      if (!_isAdmin)
        return;

      _paramsGrid.EndEdit();

      VelumDocumentTemplateEntry entry = GetSelectedTemplate();
      if (entry == null)
      {
        MessageBox.Show(this, "Выберите карточку шаблона в списке.", "Шаблоны документов",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      string full = ResolveFull(entry.TemplateFile);
      if (full.Length == 0)
      {
        MessageBox.Show(this, "В карточке не задан файл-источник шаблона — сверять не с чем.",
            "Параметры шаблона", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      if (_sw == null)
      {
        MessageBox.Show(this, "SolidWorks недоступен — параметры из файла-источника не прочитать.",
            "Параметры шаблона", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      IList<VelumTemplateParameter> fileParams;
      string readError;
      try
      {
        if (!VelumTemplateParameterSyncHelper.TryReadTemplateParameters(_sw, full, out fileParams, out readError))
        {
          MessageBox.Show(this,
              "Не удалось прочитать параметры из файла-источника:" + System.Environment.NewLine + readError,
              "Параметры шаблона", MessageBoxButtons.OK, MessageBoxIcon.Warning);
          return;
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template selector: refresh params failed — " + ex.Message);
        MessageBox.Show(this,
            "Ошибка сверки параметров с файлом-источником:" + System.Environment.NewLine + ex.Message,
            "Параметры шаблона", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      // Текущий набор параметров карточки (из таблицы) — источник значений/описаний.
      List<VelumTemplateParameter> cardParams = CollectGridParameters();
      int removed, added;
      List<VelumTemplateParameter> merged =
          MergeParametersWithFile(cardParams, fileParams, out removed, out added);

      // Показываем результат в таблице и сохраняем в каталог. Описания не перезаписываются
      // автоматически: смысл из справочника — только отображение (миграция — по предложению).
      PopulateGridMerged(merged);

      VelumDocumentTemplateEntry updated = BuildEntryFromEditor();
      updated.Parameters = merged;
      try
      {
        _store.UpdateTemplate(updated.TemplateIdTrimmed, updated);
      }
      catch (InvalidOperationException ex)
      {
        MessageBox.Show(this, ex.Message, "Шаблоны документов",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      _editingEntry = _store.FindById(updated.TemplateIdTrimmed) ?? updated;

      string summary = "Сверка с файлом-источником завершена." + System.Environment.NewLine +
          System.Environment.NewLine +
          "Удалено параметров (нет в файле): " + removed + System.Environment.NewLine +
          "Добавлено параметров (не было в карточке): " + added;
      MessageBox.Show(this, summary, "Параметры шаблона",
          MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>
    /// Приводит набор параметров карточки к набору файла-источника: оставляет только те
    /// имена, что есть в файле (сохраняя введённые значения/описания), и дописывает
    /// отсутствующие в карточке параметры файла.
    /// </summary>
    private static List<VelumTemplateParameter> MergeParametersWithFile(
        List<VelumTemplateParameter> cardParams,
        IList<VelumTemplateParameter> fileParams,
        out int removed,
        out int added)
    {
      removed = 0;
      added = 0;

      // Полные имена из файла (нормализованные) — «эталон» набора.
      var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (VelumTemplateParameter fp in fileParams)
      {
        if (fp == null || fp.NameTrimmed.Length == 0)
          continue;
        fileNames.Add(VelumTemplateCatalogRules.NormalizeDimensionName(fp.NameTrimmed));
      }

      var merged = new List<VelumTemplateParameter>();
      var keptNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

      // Параметры карточки, сохранившиеся в файле, — с прежним значением и описанием.
      foreach (VelumTemplateParameter cp in cardParams)
      {
        if (cp == null || cp.NameTrimmed.Length == 0)
          continue;
        string key = VelumTemplateCatalogRules.NormalizeDimensionName(cp.NameTrimmed);
        if (!fileNames.Contains(key))
        {
          removed++;
          continue;
        }
        if (keptNames.Contains(key))
          continue;
        merged.Add(cp);
        keptNames.Add(key);
      }

      // Недостающие в карточке параметры файла — добавляем как есть (значение из SolidWorks).
      foreach (VelumTemplateParameter fp in fileParams)
      {
        if (fp == null || fp.NameTrimmed.Length == 0)
          continue;
        string key = VelumTemplateCatalogRules.NormalizeDimensionName(fp.NameTrimmed);
        if (keptNames.Contains(key))
          continue;
        var addedParam = new VelumTemplateParameter(
            key, fp.DescriptionTrimmed, VelumTemplateCatalogRules.NumberType, fp.DefaultValue ?? string.Empty);
        addedParam.NotParsed = fp.NotParsed;
        merged.Add(addedParam);
        keptNames.Add(key);
        added++;
      }

      return merged;
    }

    /// <summary>Заполняет таблицу параметров готовым списком (после сверки с файлом).</summary>
    private void PopulateGridMerged(List<VelumTemplateParameter> parameters)
    {
      _paramsGrid.Rows.Clear();
      if (parameters == null)
        return;
      foreach (VelumTemplateParameter param in parameters)
      {
        if (param == null || param.NameTrimmed.Length == 0)
          continue;
        _paramsGrid.Rows.Add(param.NameTrimmed, param.DescriptionTrimmed, param.DefaultValue ?? string.Empty);
        ApplyNotParsedStatus(_paramsGrid.Rows[_paramsGrid.Rows.Count - 1], param.NameTrimmed);
      }
    }

    /// <summary>Кнопка «Обзор…» файла шаблона.</summary>
    private void OnBrowseCardFile(object sender, EventArgs e)
    {
      if (!_isAdmin)
        return;

      using (var dialog = new OpenFileDialog())
      {
        dialog.Title = "Файл шаблона";
        dialog.Filter = "Шаблоны SolidWorks (*.prtdot;*.asmdot;*.drwdot)|*.prtdot;*.asmdot;*.drwdot|"
                        + "Документы SolidWorks (*.sldprt;*.sldasm;*.slddrw)|*.sldprt;*.sldasm;*.slddrw|"
                        + "Все файлы (*.*)|*.*";
        dialog.CheckFileExists = true;
        dialog.Multiselect = false;

        string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
        string current = ResolveFull(_cardFileBox.Text);
        try
        {
          if (root.Length > 0 && VelumPathExists.DirectoryExists(root))
            dialog.InitialDirectory = root;
          if (current.Length > 0 && VelumPathExists.FileExists(current))
            dialog.FileName = current;
        }
        catch
        {
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;

        _cardFileBox.Text = VelumTemplateCatalogRules.MakeTemplateFileRelative(root, dialog.FileName);

        // Подсказка: если тип и имя ещё не заполнены — подсказываем по выбранному файлу.
        if (_cardTypeBox.SelectedIndex < 0)
          _cardTypeBox.SelectedIndex = TypeToIndex(VelumTemplateCatalogRules.DetectDocumentTypeByExtension(dialog.FileName));
        if ((_cardNameBox.Text ?? string.Empty).Trim().Length == 0)
          _cardNameBox.Text = VelumTemplateCatalogRules.SuggestDisplayName(dialog.FileName);

        SyncTemplateFileParameters(dialog.FileName);
      }
    }

    /// <summary>
    /// Привязывает выбранный файл шаблона и синхронизирует его параметры с таблицей карточки.
    /// Параметры файла, отсутствующие в карточке, добавляются с типом и значением из SolidWorks.
    /// </summary>
    /// <remarks>
    /// Вызов COM-синхронизации обёрнут в <c>try/catch</c>: падение синхронизации не должно
    /// прерывать выбор файла (см. случай 65 — AV на несохранённом документе из шаблона).
    /// </remarks>
    private void SyncTemplateFileParameters(string fullPath)
    {
      // Проверяем привязку через временную запись: helper сам ставит относительный путь,
      // читает параметры файла и дописывает в список те, которых в карточке нет.
      var probe = new VelumDocumentTemplateEntry();
      probe.Parameters = CollectGridParameters();

      IList<string> warnings;
      try
      {
        VelumTemplateParameterSyncHelper.TryBindTemplateFile(_sw, probe, fullPath, out warnings);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template selector: bind file sync failed — " + ex.Message);
        MessageBox.Show(this,
            "Не удалось прочитать параметры из файла шаблона:" + System.Environment.NewLine + ex.Message
            + System.Environment.NewLine + System.Environment.NewLine
            + "Путь в карточке не изменён; параметры можно заполнить вручную.",
            "Параметры шаблона", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      _cardFileBox.Text = probe.TemplateFile ?? string.Empty;
      PopulateGridFromEntry(probe);
      ShowParameterSyncMessages(warnings, MessageBoxIcon.Information);
    }

    /// <summary>Собирает параметры из таблицы карточки в список (без валидации значений).</summary>
    private List<VelumTemplateParameter> CollectGridParameters()
    {
      var list = new List<VelumTemplateParameter>();
      foreach (DataGridViewRow row in _paramsGrid.Rows)
      {
        if (row.IsNewRow)
          continue;
        string pname = Convert.ToString(row.Cells["colParamName"].Value ?? string.Empty).Trim();
        if (pname.Length == 0)
          continue;
        string pdesc = Convert.ToString(row.Cells["colParamDescription"].Value ?? string.Empty).Trim();
        // Тип всегда числовой (геометрические параметры); столбец «Тип» из таблицы убран.
        string ptype = VelumTemplateCatalogRules.NumberType;
        string pval = Convert.ToString(row.Cells["colParamValue"].Value ?? string.Empty);
        var parameter = new VelumTemplateParameter(pname, pdesc, ptype, pval);
        parameter.NotParsed = row.Tag is string && (string)row.Tag == NotParsedTag;
        list.Add(parameter);
      }
      return list;
    }

    /// <summary>Показывает сообщения синхронизации параметров (если они есть).</summary>
    private void ShowParameterSyncMessages(IList<string> messages, MessageBoxIcon icon)
    {
      if (messages == null || messages.Count == 0)
        return;
      MessageBox.Show(this,
          string.Join(System.Environment.NewLine, messages),
          "Параметры шаблона",
          MessageBoxButtons.OK, icon);
    }

    /// <summary>Кнопка «Обзор…» выбора каталога шаблонов.</summary>
    private void OnBrowseCardFolder(object sender, EventArgs e)
    {
      if (!_isAdmin)
        return;

      using (var form = new VelumTemplateFolderPickerForm(_store, _editorFolderId))
      {
        if (form.ShowDialog(this) != DialogResult.OK || form.SelectedFolderId == null)
          return;

        _editorFolderId = form.SelectedFolderId.Value;
        string path = _store.GetFolderPath(_editorFolderId);
        _cardFolderBox.Text = path.Length == 0 ? "(верхний уровень)" : path;
      }
    }

    /// <summary>Кнопка «Обзор…» выбора рисунка шаблона.</summary>
    private void OnBrowseCardImage(object sender, EventArgs e)
    {
      if (!_isAdmin)
        return;

      using (var dialog = new OpenFileDialog())
      {
        dialog.Title = "Рисунок шаблона";
        dialog.Filter = VelumTemplateCatalogRules.ImageFileFilter;
        dialog.CheckFileExists = true;
        dialog.Multiselect = false;

        string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
        string current = ResolveFull(_cardImageBox.Text);
        try
        {
          if (root.Length > 0 && VelumPathExists.DirectoryExists(root))
            dialog.InitialDirectory = root;
          if (current.Length > 0 && VelumPathExists.FileExists(current))
            dialog.FileName = current;
        }
        catch
        {
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;

        if (!VelumTemplateCatalogRules.IsSupportedImageFile(dialog.FileName))
        {
          MessageBox.Show(this,
              "Рисунок должен быть в формате PNG, JPG, GIF, BMP или TIFF.",
              "Шаблоны документов", MessageBoxButtons.OK, MessageBoxIcon.Warning);
          return;
        }

        _cardImageBox.Text = VelumTemplateCatalogRules.MakeTemplateFileRelative(root, dialog.FileName);
      }
    }

    /// <summary>Полный путь файла по значению поля (относительному корню каталога шаблонов).</summary>
    private static string ResolveFull(string value)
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

    /// <summary>Сопоставление <see cref="VelumTemplateDocumentType"/> → индекс комбобокса.</summary>
    private static int TypeToIndex(VelumTemplateDocumentType type)
    {
      switch (type)
      {
        case VelumTemplateDocumentType.Assembly:
          return 1;
        case VelumTemplateDocumentType.Drawing:
          return 2;
        default:
          return 0;
      }
    }

    /// <summary>Индекс комбобокса → <see cref="VelumTemplateDocumentType"/>.</summary>
    private static VelumTemplateDocumentType IndexToType(int index)
    {
      switch (index)
      {
        case 1:
          return VelumTemplateDocumentType.Assembly;
        case 2:
          return VelumTemplateDocumentType.Drawing;
        default:
          return VelumTemplateDocumentType.Part;
      }
    }

    /// <summary>Строит запись каталога из полей редактора.</summary>
    private VelumDocumentTemplateEntry BuildEntryFromEditor()
    {
      var entry = new VelumDocumentTemplateEntry
      {
        TemplateId = _isNewCard ? string.Empty : (_editingEntry != null ? _editingEntry.TemplateIdTrimmed : string.Empty),
        FolderId = _editorFolderId,
        DisplayName = (_cardNameBox.Text ?? string.Empty).Trim(),
        Description = (_cardDescriptionBox.Text ?? string.Empty).Trim(),
        DocumentType = IndexToType(_cardTypeBox.SelectedIndex),
        TemplateFile = (_cardFileBox.Text ?? string.Empty).Trim(),
        ImageFile = (_cardImageBox.Text ?? string.Empty).Trim()
      };

      foreach (DataGridViewRow row in _paramsGrid.Rows)
      {
        if (row.IsNewRow)
          continue;
        string pname = Convert.ToString(row.Cells["colParamName"].Value ?? string.Empty).Trim();
        if (pname.Length == 0)
          continue;
        string pdesc = Convert.ToString(row.Cells["colParamDescription"].Value ?? string.Empty).Trim();
        // Тип всегда числовой (геометрические параметры); столбец «Тип» из таблицы убран.
        string ptype = VelumTemplateCatalogRules.NumberType;
        string pval = Convert.ToString(row.Cells["colParamValue"].Value ?? string.Empty);
        var parameter = new VelumTemplateParameter(pname, pdesc, ptype, pval);
        parameter.NotParsed = row.Tag is string && (string)row.Tag == NotParsedTag;
        entry.Parameters.Add(parameter);
      }

      return entry;
    }

    /// <summary>Валидирует параметры в таблице по типу (числовые не должны содержать текст).</summary>
    private bool TryValidateGridParameters(out string error)
    {
      error = null;
      foreach (DataGridViewRow row in _paramsGrid.Rows)
      {
        if (row.IsNewRow)
          continue;
        string name = Convert.ToString(row.Cells["colParamName"].Value ?? string.Empty).Trim();
        if (name.Length == 0)
          continue;
        // Тип всегда числовой (геометрические параметры); столбец «Тип» из таблицы убран.
        string type = VelumTemplateCatalogRules.NumberType;
        string value = Convert.ToString(row.Cells["colParamValue"].Value ?? string.Empty).Trim();

        string validationError;
        if (!VelumTemplateCatalogRules.TryValidateParameterValue(type, value, out validationError))
        {
          error = "Параметр «" + name + "»: " + validationError;
          _paramsGrid.CurrentCell = row.Cells["colParamValue"];
          return false;
        }
      }
      return true;
    }

    // ── Кнопки ─────────────────────────────────────────────────────────────

    private void SetupButtons()
    {
      _btnOk.Click += OnOkClick;
      _btnCancel.Click += OnCancelClick;
      AcceptButton = _btnOk;
      CancelButton = _btnCancel;

      // Кнопки редактора карточки.
      _btnAdd.Click += OnAddClick;
      _btnRefresh.Click += OnRefreshClick;
      _btnSave.Click += OnSaveClick;
      _btnDelete.Click += OnDeleteClick;

      // Кнопки обзора файлов/каталога/рисунка.
      _btnBrowseCardFile.Click += OnBrowseCardFile;
      _btnBrowseCardFolder.Click += OnBrowseCardFolder;
      _btnBrowseCardImage.Click += OnBrowseCardImage;

      // ДБ-клик по предпросмотру рисунка — открыть файл в системном просмотрщике.
      _previewPicture.DoubleClick += OnPreviewPictureDoubleClick;

      var tip = new ToolTip();
      tip.SetToolTip(_btnOk, "Создать документ из выбранного шаблона");
      tip.SetToolTip(_btnCancel, "Закрыть без создания документа");
      tip.SetToolTip(_btnAdd, "Добавить новую карточку шаблона (файл на диске не создаётся)");
      tip.SetToolTip(_btnRefresh, "Сверить параметры карточки с файлом-источником: лишние удаляются, недостающие добавляются");
      tip.SetToolTip(_btnSave, "Сохранить изменения карточки в каталог шаблонов с подтверждением");
      tip.SetToolTip(_btnDelete, "Удалить карточку из каталога шаблонов с подтверждением (файл на диске не удаляется)");
      tip.SetToolTip(_previewPicture, "ДБ-клик открывает окно просмотра");
      tip.SetToolTip(_btnBrowseCardFile, "Выбрать файл шаблона на диске");
      tip.SetToolTip(_btnBrowseCardFolder, "Выбрать каталог шаблонов для привязки записи");
      tip.SetToolTip(_btnBrowseCardImage, "Выбрать рисунок (png, jpg, bmp и т. п.), показываемый при выборе шаблона");
      tip.SetToolTip(_cardIdBox, "Уникальный идентификатор шаблона (template_id)");
      tip.SetToolTip(_cardNameBox, "Отображаемое имя шаблона в списке");
      tip.SetToolTip(_cardDescriptionBox, "Краткое описание шаблона");
      tip.SetToolTip(_cardTypeBox, "Тип документа SolidWorks");
      tip.SetToolTip(_cardFileBox, "Путь к файлу шаблона относительно корня каталога");
      tip.SetToolTip(_cardFolderBox, "Каталог дерева шаблонов, к которому привязана запись");
      tip.SetToolTip(_cardImageBox, "Путь к файлу рисунка относительно корня каталога");
    }

    private void OnOkClick(object sender, EventArgs e)
    {
      VelumDocumentTemplateEntry entry = GetSelectedTemplate();
      if (entry == null)
      {
        MessageBox.Show(
            this,
            "Выберите шаблон в списке.",
            "Шаблоны документов",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
        return;
      }

      string error;
      if (!TryCollectParameterValues(out error))
      {
        MessageBox.Show(
            this,
            error,
            "Шаблоны документов",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
        return;
      }

      SelectedTemplate = entry;
      DialogResult = DialogResult.OK;
      Close();
    }

    private void OnCancelClick(object sender, EventArgs e)
    {
      SelectedTemplate = null;
      ParameterValues.Clear();
      DialogResult = DialogResult.Cancel;
      Close();
    }

    // ── Вспомогательное ────────────────────────────────────────────────────

    private static Image TryLoadMenuBitmap(string fileName)
    {
      return VelumTemplateIcons.TryLoad(fileName);
    }

    /// <summary>Элемент перетаскивания записи шаблона (drag&amp;drop в дерево каталогов).</summary>
    private sealed class TemplateDragItem
    {
      /// <summary>Создаёт элемент перетаскивания.</summary>
      /// <param name="entry">Перетаскиваемая запись каталога.</param>
      internal TemplateDragItem(VelumDocumentTemplateEntry entry)
      {
        Entry = entry;
      }

      /// <summary>Перетаскиваемая запись каталога.</summary>
      internal VelumDocumentTemplateEntry Entry { get; }
    }

    private void _rootLayout_Paint(object sender, PaintEventArgs e)
    {

    }

    /// <summary>
    /// Формирует предложения миграции описаний: для каждого параметра, чьё имя разбирается
    /// по справочнику токенов и описание отличается от описания, собранного из смыслов ВСЕХ
    /// токенов имени (для <c>dia_in</c> — «диаметр внутренний», а не «диаметр» по одному коду).
    /// Отклонённые оператором предложения (<see cref="_declinedDescriptionMigrations"/>)
    /// пропускаются. Решение принимает конструктор.
    /// </summary>
    /// <param name="entry">Карточка шаблона (источник — таблица параметров).</param>
    /// <returns>Список пар «параметр → предлагаемое описание» (пусто — миграция не нужна).</returns>
    private List<KeyValuePair<VelumTemplateParameter, string>> BuildDescriptionMigrationSuggestions(
        VelumDocumentTemplateEntry entry)
    {
      var suggestions = new List<KeyValuePair<VelumTemplateParameter, string>>();
      if (entry == null || entry.Parameters == null || entry.Parameters.Count == 0)
        return suggestions;

      VelumTemplateTokenRepository repository = VelumTemplateTokenCatalog.GetRepository();
      if (!repository.IsLoaded)
        return suggestions;

      foreach (VelumTemplateParameter p in entry.Parameters)
      {
        if (p == null || string.IsNullOrEmpty(p.NameTrimmed))
          continue;

        if (_declinedDescriptionMigrations.Contains(DescriptionMigrationKey(entry, p)))
          continue;

        string proposed;
        if (!VelumTemplateCatalogRules.TryBuildDescriptionMigrationSuggestion(
                p.NameTrimmed, p.DescriptionTrimmed, repository, out proposed))
          continue;

        suggestions.Add(new KeyValuePair<VelumTemplateParameter, string>(p, proposed));
      }

      return suggestions;
    }

  }
}
