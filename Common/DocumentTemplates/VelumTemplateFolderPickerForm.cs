using System;
using System.Drawing;
using System.Windows.Forms;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Выбор каталога дерева шаблонов при привязке записи («Связать с узлом»).
  /// </summary>
  /// <remarks>
  /// Аналог <c>VelumProductRegistryFolderPickerForm</c>: то же дерево каталогов,
  /// двойной клик применяет выбор, файлы шаблонов на диске не изменяются.
  /// </remarks>
  internal sealed partial class VelumTemplateFolderPickerForm : Form
  {
    private readonly VelumDocumentTemplateStore _store;
    private readonly int? _initialFolderId;
    private int? _selectedFolderId;

    /// <summary>Выбранный каталог (<c>null</c> при отказе).</summary>
    internal int? SelectedFolderId { get; private set; }

    /// <summary>Создаёт диалог выбора каталога.</summary>
    /// <param name="store">Хранилище каталога шаблонов.</param>
    /// <param name="selectedFolderId">Каталог, выделенный при открытии.</param>
    internal VelumTemplateFolderPickerForm(VelumDocumentTemplateStore store, int? selectedFolderId)
    {
      _store = store ?? throw new ArgumentNullException(nameof(store));
      _initialFolderId = selectedFolderId;

      InitializeComponent();
      VelumFormIcon.Apply(this);
      InitializeRuntime();
    }

    private void InitializeRuntime()
    {
      SetupTreeImages();

      var tip = new ToolTip();
      tip.SetToolTip(_btnApply, "Привязать запись к выбранному каталогу");
      tip.SetToolTip(_btnClose, "Закрыть без изменений");

      _folderTreeView.BeginUpdate();
      try
      {
        _folderTreeView.Nodes.Clear();
        foreach (VelumTemplateFolder folder in _store.GetChildFolders(0))
          _folderTreeView.Nodes.Add(BuildFolderNode(folder));
        _folderTreeView.ExpandAll();
      }
      finally
      {
        _folderTreeView.EndUpdate();
      }

      if (_initialFolderId != null && _initialFolderId.Value > 0)
      {
        TreeNode node = FindNodeByFolderId(_folderTreeView.Nodes, _initialFolderId.Value);
        if (node != null)
        {
          ExpandParents(node);
          _folderTreeView.SelectedNode = node;
          node.EnsureVisible();
          _selectedFolderId = _initialFolderId;
        }
      }

      _folderTreeView.AfterSelect += (s, e) =>
      {
        if (e.Node != null && e.Node.Tag is int)
          _selectedFolderId = (int)e.Node.Tag;
      };
      _folderTreeView.NodeMouseClick += (s, e) =>
      {
        if (e.Node == null || !(e.Node.Tag is int))
          return;
        _folderTreeView.SelectedNode = e.Node;
        _selectedFolderId = (int)e.Node.Tag;
      };
      _folderTreeView.NodeMouseDoubleClick += (s, e) =>
      {
        if (e.Node != null && e.Node.Tag is int)
        {
          _selectedFolderId = (int)e.Node.Tag;
          ApplySelection();
        }
      };
    }

    private void SetupTreeImages()
    {
      Image closed = VelumTemplateIcons.TryLoad("Folder.png");
      Image open = VelumTemplateIcons.TryLoad("open_folder.png");
      if (closed == null && open == null)
        return;

      var images = new ImageList
      {
        ColorDepth = ColorDepth.Depth32Bit,
        ImageSize = new Size(16, 16)
      };
      if (closed != null)
        images.Images.Add("closed", closed);
      if (open != null)
        images.Images.Add("open", open);
      else if (closed != null)
        images.Images.Add("open", closed);

      _folderTreeView.ImageList = images;
      _folderTreeView.ImageIndex = images.Images.ContainsKey("closed") ? images.Images.IndexOfKey("closed") : -1;
      _folderTreeView.SelectedImageIndex = _folderTreeView.ImageIndex;
      _folderTreeView.AfterExpand += (s, e) => AssignNodeImage(e.Node, true);
      _folderTreeView.AfterCollapse += (s, e) => AssignNodeImage(e.Node, false);
    }

    private void AssignNodeImage(TreeNode node, bool expanded)
    {
      if (node == null || _folderTreeView.ImageList == null)
        return;
      string key = expanded ? "open" : "closed";
      if (!_folderTreeView.ImageList.Images.ContainsKey(key))
        return;
      node.ImageKey = key;
      node.SelectedImageKey = key;
    }

    private TreeNode BuildFolderNode(VelumTemplateFolder folder)
    {
      var node = new TreeNode(folder.NameTrimmed) { Tag = folder.Id };
      node.ToolTipText = folder.DescriptionTrimmed;
      AssignNodeImage(node, false);
      foreach (VelumTemplateFolder child in _store.GetChildFolders(folder.Id))
        node.Nodes.Add(BuildFolderNode(child));
      return node;
    }

    private void OnApply(object sender, EventArgs e)
    {
      ApplySelection();
    }

    private void ApplySelection()
    {
      int? folderId = _selectedFolderId;
      if (folderId == null && _folderTreeView.SelectedNode != null && _folderTreeView.SelectedNode.Tag is int)
        folderId = (int)_folderTreeView.SelectedNode.Tag;

      if (folderId == null)
      {
        MessageBox.Show(
            this,
            "Выберите каталог в дереве.",
            "Связать с узлом",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
        return;
      }

      if (_store.GetFolder(folderId.Value) == null)
      {
        MessageBox.Show(
            this,
            "Выбранный каталог не найден.",
            "Связать с узлом",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
        return;
      }

      SelectedFolderId = folderId;
      DialogResult = DialogResult.OK;
      Close();
    }

    private void OnCloseClick(object sender, EventArgs e)
    {
      DialogResult = DialogResult.Cancel;
      Close();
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
  }
}
