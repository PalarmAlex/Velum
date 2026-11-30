using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Velum.Configuration;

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
    private const string FilterTypeAll = "(все)";

    private readonly VelumDocumentTemplateStore _store;
    private readonly bool _isAdmin = VelumAppConfig.IsProductRegistryAdmin;
    private readonly List<TreeNode> _folderSearchResults = new List<TreeNode>();
    private int _folderSearchIndex = -1;
    private TreeNode _searchHighlightNode;
    private ContextMenuStrip _treeMenu;
    private ContextMenuStrip _listMenu;
    private bool _suppressTreeEvents;
    private string _activeFilterName = string.Empty;
    private string _activeFilterDescription = string.Empty;
    private VelumTemplateDocumentType? _activeFilterType;
    private int _sortColumn;
    private SortOrder _sortOrder = SortOrder.Ascending;
    private bool _suppressParamValidation;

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
    {
      _store = store ?? new VelumDocumentTemplateStore();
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
      ApplyTreeItemHeight();
      ApplyAccessLevel();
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
      if (_listMenu != null)
        _listMenu.Enabled = false;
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
      _listView.SelectedIndexChanged += (s, e) => UpdatePreviewFromSelection();
      _listView.DoubleClick += (s, e) => OnOkClick(s, e);
      _listView.ItemDrag += OnListItemDrag;
      _listView.MouseDown += OnListMouseDown;

      _listMenu = new ContextMenuStrip();
      _listMenu.Items.Add(new ToolStripMenuItem("Выбрать", null, (s, e) => OnOkClick(s, e)));
      _listView.ContextMenuStrip = _listMenu;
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
      _filterTypeBox.Items.Clear();
      _filterTypeBox.Items.Add(FilterTypeAll);
      _filterTypeBox.Items.Add("Детали");
      _filterTypeBox.Items.Add("Сборки");
      _filterTypeBox.Items.Add("Чертежи");
      _filterTypeBox.SelectedIndex = 0;

      _btnFilterApply.Click += (s, e) => ApplyItemFiltersFromUi();
      _btnFilterReset.Click += (s, e) =>
      {
        _filterTypeBox.SelectedIndex = 0;
        _filterNameBox.Text = string.Empty;
        _filterDescriptionBox.Text = string.Empty;
        _activeFilterType = null;
        _activeFilterName = string.Empty;
        _activeFilterDescription = string.Empty;
        BindList();
      };
      _btnFilterHelp.Click += (s, e) => VelumListFilterHelper.ShowHelp(this);

      KeyEventHandler enterApply = (s, e) =>
      {
        if (e.KeyCode != Keys.Enter)
          return;
        ApplyItemFiltersFromUi();
        e.Handled = true;
        e.SuppressKeyPress = true;
      };
      _filterNameBox.KeyDown += enterApply;
      _filterDescriptionBox.KeyDown += enterApply;

      var tip = new ToolTip();
      tip.SetToolTip(_btnFilterApply, "Применить фильтры списка");
      tip.SetToolTip(_btnFilterReset, "Очистить фильтры списка");
      tip.SetToolTip(_btnFilterHelp, "Справка по маскам фильтра");
      tip.SetToolTip(_filterTypeBox, "Фильтр по типу документа шаблона");
    }

    private void ApplyItemFiltersFromUi()
    {
      _activeFilterType = null;
      int index = _filterTypeBox.SelectedIndex;
      if (index == 1)
        _activeFilterType = VelumTemplateDocumentType.Part;
      else if (index == 2)
        _activeFilterType = VelumTemplateDocumentType.Assembly;
      else if (index == 3)
        _activeFilterType = VelumTemplateDocumentType.Drawing;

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

      UpdatePreviewFromSelection();
    }

    private List<VelumDocumentTemplateEntry> ApplyItemFilters(List<VelumDocumentTemplateEntry> items)
    {
      if (_activeFilterType == null
          && string.IsNullOrEmpty(_activeFilterName)
          && string.IsNullOrEmpty(_activeFilterDescription))
        return items;

      var filtered = new List<VelumDocumentTemplateEntry>(items.Count);
      foreach (VelumDocumentTemplateEntry entry in items)
      {
        if (_activeFilterType != null && entry.DocumentType != _activeFilterType.Value)
          continue;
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

    private void UpdatePreviewFromSelection()
    {
      ShowPreview(GetSelectedTemplate());
    }

    private void ShowPreview(VelumDocumentTemplateEntry entry)
    {
      _suppressParamValidation = true;
      _paramPanel.SuspendLayout();
      try
      {
        _paramPanel.Controls.Clear();
        if (entry == null)
          return;

        var lblName = new Label
        {
          Text = entry.DisplayNameTrimmed + " (" + entry.TemplateIdTrimmed + ")",
          Font = new Font("Segoe UI", 9.75f, FontStyle.Bold),
          AutoSize = true,
          Margin = new Padding(0, 0, 0, 6)
        };
        _paramPanel.Controls.Add(lblName);

        if (entry.DescriptionTrimmed.Length > 0)
        {
          var lblDesc = new Label
          {
            Text = entry.DescriptionTrimmed,
            AutoSize = false,
            Width = 760,
            Height = 32,
            Margin = new Padding(0, 0, 0, 8)
          };
          _paramPanel.Controls.Add(lblDesc);
        }

        if (entry.Parameters == null || entry.Parameters.Count == 0)
        {
          var lblEmpty = new Label
          {
            Text = "Параметры не заданы",
            ForeColor = Color.Gray,
            AutoSize = true
          };
          _paramPanel.Controls.Add(lblEmpty);
          return;
        }

        foreach (VelumTemplateParameter param in entry.Parameters)
        {
          if (param == null || param.NameTrimmed.Length == 0)
            continue;

          var lbl = new Label
          {
            Text = param.NameTrimmed +
                    (VelumTemplateCatalogRules.IsNumberParameter(param.Type) ? " (число)" : string.Empty),
            AutoSize = true,
            Margin = new Padding(0, 6, 4, 0)
          };
          _paramPanel.Controls.Add(lbl);

          var tb = new TextBox
          {
            Width = 140,
            Margin = new Padding(0, 4, 16, 4),
            Tag = param
          };
          tb.Text = param.DefaultValue ?? string.Empty;
          tb.Enter += (s, e) => tb.SelectAll();
          tb.TextChanged += OnParameterTextChanged;
          _paramPanel.Controls.Add(tb);
        }
      }
      finally
      {
        _paramPanel.ResumeLayout();
        _suppressParamValidation = false;
      }
    }

    private void OnParameterTextChanged(object sender, EventArgs e)
    {
      if (_suppressParamValidation)
        return;

      var tb = sender as TextBox;
      var param = tb?.Tag as VelumTemplateParameter;
      if (param == null)
        return;

      string error;
      bool valid = VelumTemplateCatalogRules.TryValidateParameterValue(param.Type, tb.Text, out error);
      tb.BackColor = valid ? SystemColors.Window : Color.MistyRose;
      var tip = new ToolTip();
      tip.SetToolTip(tb, valid ? string.Empty : error);
    }

    private bool TryCollectParameterValues(out string error)
    {
      error = null;
      ParameterValues.Clear();
      foreach (Control c in _paramPanel.Controls)
      {
        var tb = c as TextBox;
        var param = tb?.Tag as VelumTemplateParameter;
        if (tb == null || param == null)
          continue;

        string validationError;
        if (!VelumTemplateCatalogRules.TryValidateParameterValue(param.Type, tb.Text, out validationError))
        {
          error = "Параметр «" + param.NameTrimmed + "»: " + validationError;
          tb.Focus();
          tb.SelectAll();
          return false;
        }

        ParameterValues[param.NameTrimmed] = (tb.Text ?? string.Empty).Trim();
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

      var tip = new ToolTip();
      tip.SetToolTip(_btnOk, "Создать документ из выбранного шаблона");
      tip.SetToolTip(_btnCancel, "Закрыть без создания документа");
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
  }
}
