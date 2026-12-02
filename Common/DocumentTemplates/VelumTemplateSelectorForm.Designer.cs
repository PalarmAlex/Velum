namespace Velum.UI.DocumentTemplates
{
  internal sealed partial class VelumTemplateSelectorForm
  {
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
      if (disposing && (components != null))
        components.Dispose();
      base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    private void InitializeComponent()
    {
            this._rootLayout = new System.Windows.Forms.TableLayoutPanel();
            this._splitContainer = new System.Windows.Forms.SplitContainer();
            this._treePanel = new System.Windows.Forms.TableLayoutPanel();
            this._lblTree = new System.Windows.Forms.Label();
            this._folderSearchPanel = new System.Windows.Forms.TableLayoutPanel();
            this._lblFolderSearchName = new System.Windows.Forms.Label();
            this._folderSearchNameBox = new System.Windows.Forms.TextBox();
            this._lblFolderSearchDescription = new System.Windows.Forms.Label();
            this._folderSearchDescriptionBox = new System.Windows.Forms.TextBox();
            this._folderSearchButtonsRow = new System.Windows.Forms.TableLayoutPanel();
            this._chkShowDescriptions = new System.Windows.Forms.CheckBox();
            this._btnFolderSearchPrev = new System.Windows.Forms.Button();
            this._btnFolderSearchNext = new System.Windows.Forms.Button();
            this._btnFolderSearchClear = new System.Windows.Forms.Button();
            this._folderSearchStatusLabel = new System.Windows.Forms.Label();
            this._folderTreeView = new System.Windows.Forms.TreeView();
            this._listPanel = new System.Windows.Forms.TableLayoutPanel();
            this._filtersRow = new System.Windows.Forms.TableLayoutPanel();
            this._lblFilterName = new System.Windows.Forms.Label();
            this._filterNameBox = new System.Windows.Forms.TextBox();
            this._lblFilterDescription = new System.Windows.Forms.Label();
            this._filterDescriptionBox = new System.Windows.Forms.TextBox();
            this._btnFilterReset = new System.Windows.Forms.Button();
            this._btnFilterHelp = new System.Windows.Forms.Button();
            this._listStatusLabel = new System.Windows.Forms.Label();
            this._listView = new System.Windows.Forms.ListView();
            this._colName = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this._colDescription = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this._colFile = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this._paramsGroupBox = new System.Windows.Forms.GroupBox();
            this._editorLayout = new System.Windows.Forms.TableLayoutPanel();
            this._fieldsPanel = new System.Windows.Forms.TableLayoutPanel();
            this._lblCardId = new System.Windows.Forms.Label();
            this._cardIdBox = new System.Windows.Forms.TextBox();
            this._lblCardName = new System.Windows.Forms.Label();
            this._cardNameBox = new System.Windows.Forms.TextBox();
            this._lblCardDescription = new System.Windows.Forms.Label();
            this._cardDescriptionBox = new System.Windows.Forms.TextBox();
            this._lblCardType = new System.Windows.Forms.Label();
            this._cardTypeBox = new System.Windows.Forms.ComboBox();
            this._lblCardFile = new System.Windows.Forms.Label();
            this._cardFileBox = new System.Windows.Forms.TextBox();
            this._btnBrowseCardFile = new System.Windows.Forms.Button();
            this._lblCardFolder = new System.Windows.Forms.Label();
            this._cardFolderBox = new System.Windows.Forms.TextBox();
            this._btnBrowseCardFolder = new System.Windows.Forms.Button();
            this._paramsGrid = new System.Windows.Forms.DataGridView();
            this.colParamName = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colParamDescription = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colParamType = new System.Windows.Forms.DataGridViewComboBoxColumn();
            this.colParamValue = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this._imagePanel = new System.Windows.Forms.TableLayoutPanel();
            this._imageRow = new System.Windows.Forms.TableLayoutPanel();
            this._lblCardImage = new System.Windows.Forms.Label();
            this._cardImageBox = new System.Windows.Forms.TextBox();
            this._btnBrowseCardImage = new System.Windows.Forms.Button();
            this._previewPicture = new System.Windows.Forms.PictureBox();
            this._btnRow = new System.Windows.Forms.TableLayoutPanel();
            this._editButtonsPanel = new System.Windows.Forms.FlowLayoutPanel();
            this._btnEdit = new System.Windows.Forms.Button();
            this._btnAdd = new System.Windows.Forms.Button();
            this._btnSave = new System.Windows.Forms.Button();
            this._btnDelete = new System.Windows.Forms.Button();
            this._actionButtonsPanel = new System.Windows.Forms.FlowLayoutPanel();
            this._btnOk = new System.Windows.Forms.Button();
            this._btnCancel = new System.Windows.Forms.Button();
            this._rootLayout.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this._splitContainer)).BeginInit();
            this._splitContainer.Panel1.SuspendLayout();
            this._splitContainer.Panel2.SuspendLayout();
            this._splitContainer.SuspendLayout();
            this._treePanel.SuspendLayout();
            this._folderSearchPanel.SuspendLayout();
            this._folderSearchButtonsRow.SuspendLayout();
            this._listPanel.SuspendLayout();
            this._filtersRow.SuspendLayout();
            this._paramsGroupBox.SuspendLayout();
            this._editorLayout.SuspendLayout();
            this._fieldsPanel.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this._paramsGrid)).BeginInit();
            this._imagePanel.SuspendLayout();
            this._imageRow.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this._previewPicture)).BeginInit();
            this._btnRow.SuspendLayout();
            this._editButtonsPanel.SuspendLayout();
            this._actionButtonsPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // _rootLayout
            // 
            this._rootLayout.ColumnCount = 1;
            this._rootLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._rootLayout.Controls.Add(this._splitContainer, 0, 0);
            this._rootLayout.Controls.Add(this._paramsGroupBox, 0, 1);
            this._rootLayout.Controls.Add(this._btnRow, 0, 2);
            this._rootLayout.Dock = System.Windows.Forms.DockStyle.Fill;
            this._rootLayout.Location = new System.Drawing.Point(0, 0);
            this._rootLayout.Name = "_rootLayout";
            this._rootLayout.Padding = new System.Windows.Forms.Padding(10);
            this._rootLayout.RowCount = 3;
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 250F));
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 42F));
            this._rootLayout.Size = new System.Drawing.Size(1160, 772);
            this._rootLayout.TabIndex = 0;
            this._rootLayout.Paint += new System.Windows.Forms.PaintEventHandler(this._rootLayout_Paint);
            // 
            // _splitContainer
            // 
            this._splitContainer.Dock = System.Windows.Forms.DockStyle.Fill;
            this._splitContainer.Location = new System.Drawing.Point(13, 13);
            this._splitContainer.Name = "_splitContainer";
            // 
            // _splitContainer.Panel1
            // 
            this._splitContainer.Panel1.Controls.Add(this._treePanel);
            // 
            // _splitContainer.Panel2
            // 
            this._splitContainer.Panel2.Controls.Add(this._listPanel);
            this._splitContainer.Size = new System.Drawing.Size(1134, 454);
            this._splitContainer.SplitterDistance = 380;
            this._splitContainer.TabIndex = 0;
            // 
            // _treePanel
            // 
            this._treePanel.ColumnCount = 1;
            this._treePanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._treePanel.Controls.Add(this._lblTree, 0, 0);
            this._treePanel.Controls.Add(this._folderSearchPanel, 0, 1);
            this._treePanel.Controls.Add(this._folderSearchStatusLabel, 0, 2);
            this._treePanel.Controls.Add(this._folderTreeView, 0, 3);
            this._treePanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._treePanel.Location = new System.Drawing.Point(0, 0);
            this._treePanel.Name = "_treePanel";
            this._treePanel.RowCount = 4;
            this._treePanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._treePanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._treePanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._treePanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._treePanel.Size = new System.Drawing.Size(380, 454);
            this._treePanel.TabIndex = 0;
            // 
            // _lblTree
            // 
            this._lblTree.AutoSize = true;
            this._lblTree.Dock = System.Windows.Forms.DockStyle.Fill;
            this._lblTree.Font = new System.Drawing.Font("Microsoft Sans Serif", 8.25F, System.Drawing.FontStyle.Bold);
            this._lblTree.Location = new System.Drawing.Point(3, 0);
            this._lblTree.Margin = new System.Windows.Forms.Padding(3, 0, 3, 4);
            this._lblTree.Name = "_lblTree";
            this._lblTree.Size = new System.Drawing.Size(374, 13);
            this._lblTree.TabIndex = 0;
            this._lblTree.Text = "Каталоги шаблонов";
            // 
            // _folderSearchPanel
            // 
            this._folderSearchPanel.ColumnCount = 4;
            this._folderSearchPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            this._folderSearchPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this._folderSearchPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            this._folderSearchPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this._folderSearchPanel.Controls.Add(this._lblFolderSearchName, 0, 0);
            this._folderSearchPanel.Controls.Add(this._folderSearchNameBox, 1, 0);
            this._folderSearchPanel.Controls.Add(this._lblFolderSearchDescription, 2, 0);
            this._folderSearchPanel.Controls.Add(this._folderSearchDescriptionBox, 3, 0);
            this._folderSearchPanel.Controls.Add(this._folderSearchButtonsRow, 0, 1);
            this._folderSearchPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._folderSearchPanel.Location = new System.Drawing.Point(3, 20);
            this._folderSearchPanel.Name = "_folderSearchPanel";
            this._folderSearchPanel.RowCount = 2;
            this._folderSearchPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._folderSearchPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._folderSearchPanel.Size = new System.Drawing.Size(374, 56);
            this._folderSearchPanel.TabIndex = 1;
            // 
            // _lblFolderSearchName
            // 
            this._lblFolderSearchName.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblFolderSearchName.AutoSize = true;
            this._lblFolderSearchName.Location = new System.Drawing.Point(3, 6);
            this._lblFolderSearchName.Name = "_lblFolderSearchName";
            this._lblFolderSearchName.Size = new System.Drawing.Size(32, 13);
            this._lblFolderSearchName.TabIndex = 0;
            this._lblFolderSearchName.Text = "Имя:";
            // 
            // _folderSearchNameBox
            // 
            this._folderSearchNameBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this._folderSearchNameBox.Location = new System.Drawing.Point(41, 3);
            this._folderSearchNameBox.Name = "_folderSearchNameBox";
            this._folderSearchNameBox.Size = new System.Drawing.Size(129, 20);
            this._folderSearchNameBox.TabIndex = 1;
            // 
            // _lblFolderSearchDescription
            // 
            this._lblFolderSearchDescription.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblFolderSearchDescription.AutoSize = true;
            this._lblFolderSearchDescription.Location = new System.Drawing.Point(176, 6);
            this._lblFolderSearchDescription.Name = "_lblFolderSearchDescription";
            this._lblFolderSearchDescription.Size = new System.Drawing.Size(60, 13);
            this._lblFolderSearchDescription.TabIndex = 2;
            this._lblFolderSearchDescription.Text = "Описание:";
            // 
            // _folderSearchDescriptionBox
            // 
            this._folderSearchDescriptionBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this._folderSearchDescriptionBox.Location = new System.Drawing.Point(242, 3);
            this._folderSearchDescriptionBox.Name = "_folderSearchDescriptionBox";
            this._folderSearchDescriptionBox.Size = new System.Drawing.Size(129, 20);
            this._folderSearchDescriptionBox.TabIndex = 3;
            // 
            // _folderSearchButtonsRow
            // 
            this._folderSearchButtonsRow.ColumnCount = 4;
            this._folderSearchPanel.SetColumnSpan(this._folderSearchButtonsRow, 4);
            this._folderSearchButtonsRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._folderSearchButtonsRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this._folderSearchButtonsRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this._folderSearchButtonsRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this._folderSearchButtonsRow.Controls.Add(this._chkShowDescriptions, 0, 0);
            this._folderSearchButtonsRow.Controls.Add(this._btnFolderSearchPrev, 1, 0);
            this._folderSearchButtonsRow.Controls.Add(this._btnFolderSearchNext, 2, 0);
            this._folderSearchButtonsRow.Controls.Add(this._btnFolderSearchClear, 3, 0);
            this._folderSearchButtonsRow.Dock = System.Windows.Forms.DockStyle.Fill;
            this._folderSearchButtonsRow.Location = new System.Drawing.Point(0, 26);
            this._folderSearchButtonsRow.Margin = new System.Windows.Forms.Padding(0);
            this._folderSearchButtonsRow.Name = "_folderSearchButtonsRow";
            this._folderSearchButtonsRow.RowCount = 1;
            this._folderSearchButtonsRow.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._folderSearchButtonsRow.Size = new System.Drawing.Size(374, 30);
            this._folderSearchButtonsRow.TabIndex = 4;
            // 
            // _chkShowDescriptions
            // 
            this._chkShowDescriptions.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._chkShowDescriptions.AutoSize = true;
            this._chkShowDescriptions.Location = new System.Drawing.Point(3, 6);
            this._chkShowDescriptions.Name = "_chkShowDescriptions";
            this._chkShowDescriptions.Size = new System.Drawing.Size(126, 17);
            this._chkShowDescriptions.TabIndex = 0;
            this._chkShowDescriptions.Text = "Показать описание";
            this._chkShowDescriptions.UseVisualStyleBackColor = true;
            // 
            // _btnFolderSearchPrev
            // 
            this._btnFolderSearchPrev.Dock = System.Windows.Forms.DockStyle.Fill;
            this._btnFolderSearchPrev.Location = new System.Drawing.Point(281, 3);
            this._btnFolderSearchPrev.Name = "_btnFolderSearchPrev";
            this._btnFolderSearchPrev.Size = new System.Drawing.Size(26, 24);
            this._btnFolderSearchPrev.TabIndex = 1;
            this._btnFolderSearchPrev.UseVisualStyleBackColor = true;
            // 
            // _btnFolderSearchNext
            // 
            this._btnFolderSearchNext.Dock = System.Windows.Forms.DockStyle.Fill;
            this._btnFolderSearchNext.Location = new System.Drawing.Point(313, 3);
            this._btnFolderSearchNext.Name = "_btnFolderSearchNext";
            this._btnFolderSearchNext.Size = new System.Drawing.Size(26, 24);
            this._btnFolderSearchNext.TabIndex = 2;
            this._btnFolderSearchNext.UseVisualStyleBackColor = true;
            // 
            // _btnFolderSearchClear
            // 
            this._btnFolderSearchClear.Dock = System.Windows.Forms.DockStyle.Fill;
            this._btnFolderSearchClear.Location = new System.Drawing.Point(345, 3);
            this._btnFolderSearchClear.Name = "_btnFolderSearchClear";
            this._btnFolderSearchClear.Size = new System.Drawing.Size(26, 24);
            this._btnFolderSearchClear.TabIndex = 3;
            this._btnFolderSearchClear.UseVisualStyleBackColor = true;
            // 
            // _folderSearchStatusLabel
            // 
            this._folderSearchStatusLabel.AutoSize = true;
            this._folderSearchStatusLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._folderSearchStatusLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this._folderSearchStatusLabel.Location = new System.Drawing.Point(3, 79);
            this._folderSearchStatusLabel.Margin = new System.Windows.Forms.Padding(3, 0, 3, 4);
            this._folderSearchStatusLabel.Name = "_folderSearchStatusLabel";
            this._folderSearchStatusLabel.Size = new System.Drawing.Size(374, 13);
            this._folderSearchStatusLabel.TabIndex = 2;
            // 
            // _folderTreeView
            // 
            this._folderTreeView.AllowDrop = true;
            this._folderTreeView.Dock = System.Windows.Forms.DockStyle.Fill;
            this._folderTreeView.DrawMode = System.Windows.Forms.TreeViewDrawMode.OwnerDrawText;
            this._folderTreeView.HideSelection = false;
            this._folderTreeView.LabelEdit = true;
            this._folderTreeView.Location = new System.Drawing.Point(3, 99);
            this._folderTreeView.Name = "_folderTreeView";
            this._folderTreeView.ShowNodeToolTips = true;
            this._folderTreeView.Size = new System.Drawing.Size(374, 352);
            this._folderTreeView.TabIndex = 3;
            // 
            // _listPanel
            // 
            this._listPanel.ColumnCount = 1;
            this._listPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._listPanel.Controls.Add(this._filtersRow, 0, 0);
            this._listPanel.Controls.Add(this._listView, 0, 1);
            this._listPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._listPanel.Location = new System.Drawing.Point(0, 0);
            this._listPanel.Name = "_listPanel";
            this._listPanel.RowCount = 2;
            this._listPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 34F));
            this._listPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._listPanel.Size = new System.Drawing.Size(750, 454);
            this._listPanel.TabIndex = 0;
            // 
            // _filtersRow
            // 
            this._filtersRow.ColumnCount = 7;
            this._filtersRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 66F));
            this._filtersRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 45F));
            this._filtersRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 94F));
            this._filtersRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 55F));
            this._filtersRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this._filtersRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this._filtersRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 112F));
            this._filtersRow.Controls.Add(this._lblFilterName, 0, 0);
            this._filtersRow.Controls.Add(this._filterNameBox, 1, 0);
            this._filtersRow.Controls.Add(this._lblFilterDescription, 2, 0);
            this._filtersRow.Controls.Add(this._filterDescriptionBox, 3, 0);
            this._filtersRow.Controls.Add(this._btnFilterReset, 4, 0);
            this._filtersRow.Controls.Add(this._btnFilterHelp, 5, 0);
            this._filtersRow.Controls.Add(this._listStatusLabel, 6, 0);
            this._filtersRow.Dock = System.Windows.Forms.DockStyle.Fill;
            this._filtersRow.Location = new System.Drawing.Point(0, 0);
            this._filtersRow.Margin = new System.Windows.Forms.Padding(0);
            this._filtersRow.Name = "_filtersRow";
            this._filtersRow.RowCount = 1;
            this._filtersRow.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._filtersRow.Size = new System.Drawing.Size(750, 34);
            this._filtersRow.TabIndex = 0;
            // 
            // _lblFilterName
            // 
            this._lblFilterName.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblFilterName.AutoSize = true;
            this._lblFilterName.Location = new System.Drawing.Point(3, 10);
            this._lblFilterName.Name = "_lblFilterName";
            this._lblFilterName.Size = new System.Drawing.Size(32, 13);
            this._lblFilterName.TabIndex = 0;
            this._lblFilterName.Text = "Имя:";
            // 
            // _filterNameBox
            // 
            this._filterNameBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._filterNameBox.Location = new System.Drawing.Point(69, 7);
            this._filterNameBox.Name = "_filterNameBox";
            this._filterNameBox.Size = new System.Drawing.Size(180, 20);
            this._filterNameBox.TabIndex = 1;
            // 
            // _lblFilterDescription
            // 
            this._lblFilterDescription.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblFilterDescription.AutoSize = true;
            this._lblFilterDescription.Location = new System.Drawing.Point(255, 10);
            this._lblFilterDescription.Name = "_lblFilterDescription";
            this._lblFilterDescription.Size = new System.Drawing.Size(60, 13);
            this._lblFilterDescription.TabIndex = 2;
            this._lblFilterDescription.Text = "Описание:";
            // 
            // _filterDescriptionBox
            // 
            this._filterDescriptionBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._filterDescriptionBox.Location = new System.Drawing.Point(349, 7);
            this._filterDescriptionBox.Name = "_filterDescriptionBox";
            this._filterDescriptionBox.Size = new System.Drawing.Size(221, 20);
            this._filterDescriptionBox.TabIndex = 3;
            // 
            // _btnFilterReset
            // 
            this._btnFilterReset.Dock = System.Windows.Forms.DockStyle.Fill;
            this._btnFilterReset.Location = new System.Drawing.Point(576, 3);
            this._btnFilterReset.Name = "_btnFilterReset";
            this._btnFilterReset.Size = new System.Drawing.Size(26, 28);
            this._btnFilterReset.TabIndex = 4;
            this._btnFilterReset.UseVisualStyleBackColor = true;
            // 
            // _btnFilterHelp
            // 
            this._btnFilterHelp.Dock = System.Windows.Forms.DockStyle.Fill;
            this._btnFilterHelp.Location = new System.Drawing.Point(608, 3);
            this._btnFilterHelp.Name = "_btnFilterHelp";
            this._btnFilterHelp.Size = new System.Drawing.Size(26, 28);
            this._btnFilterHelp.TabIndex = 5;
            this._btnFilterHelp.Text = "?";
            this._btnFilterHelp.UseVisualStyleBackColor = true;
            // 
            // _listStatusLabel
            // 
            this._listStatusLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._listStatusLabel.AutoSize = true;
            this._listStatusLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this._listStatusLabel.Location = new System.Drawing.Point(640, 10);
            this._listStatusLabel.Name = "_listStatusLabel";
            this._listStatusLabel.Size = new System.Drawing.Size(62, 13);
            this._listStatusLabel.TabIndex = 6;
            this._listStatusLabel.Text = "Записей: 0";
            // 
            // _listView
            // 
            this._listView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this._colName,
            this._colDescription,
            this._colFile});
            this._listView.Dock = System.Windows.Forms.DockStyle.Fill;
            this._listView.FullRowSelect = true;
            this._listView.HideSelection = false;
            this._listView.Location = new System.Drawing.Point(3, 37);
            this._listView.Name = "_listView";
            this._listView.Size = new System.Drawing.Size(744, 414);
            this._listView.TabIndex = 1;
            this._listView.UseCompatibleStateImageBehavior = false;
            this._listView.View = System.Windows.Forms.View.Details;
            // 
            // _colName
            // 
            this._colName.Text = "Имя шаблона";
            this._colName.Width = 220;
            // 
            // _colDescription
            // 
            this._colDescription.Text = "Описание";
            this._colDescription.Width = 300;
            // 
            // _colFile
            // 
            this._colFile.Text = "Файл шаблона";
            this._colFile.Width = 200;
            // 
            // _paramsGroupBox
            // 
            this._paramsGroupBox.Controls.Add(this._editorLayout);
            this._paramsGroupBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this._paramsGroupBox.Location = new System.Drawing.Point(13, 473);
            this._paramsGroupBox.Name = "_paramsGroupBox";
            this._paramsGroupBox.Padding = new System.Windows.Forms.Padding(6);
            this._paramsGroupBox.Size = new System.Drawing.Size(1134, 244);
            this._paramsGroupBox.TabIndex = 1;
            this._paramsGroupBox.TabStop = false;
            this._paramsGroupBox.Text = "Параметры шаблона";
            // 
            // _editorLayout
            // 
            this._editorLayout.ColumnCount = 3;
            this._editorLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 35F));
            this._editorLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 35F));
            this._editorLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 30F));
            this._editorLayout.Controls.Add(this._fieldsPanel, 0, 0);
            this._editorLayout.Controls.Add(this._paramsGrid, 1, 0);
            this._editorLayout.Controls.Add(this._imagePanel, 2, 0);
            this._editorLayout.Dock = System.Windows.Forms.DockStyle.Fill;
            this._editorLayout.Location = new System.Drawing.Point(6, 19);
            this._editorLayout.Name = "_editorLayout";
            this._editorLayout.RowCount = 1;
            this._editorLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._editorLayout.Size = new System.Drawing.Size(1122, 219);
            this._editorLayout.TabIndex = 0;
            // 
            // _fieldsPanel
            // 
            this._fieldsPanel.ColumnCount = 3;
            this._fieldsPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 80F));
            this._fieldsPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._fieldsPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 70F));
            this._fieldsPanel.Controls.Add(this._lblCardId, 0, 0);
            this._fieldsPanel.Controls.Add(this._cardIdBox, 1, 0);
            this._fieldsPanel.Controls.Add(this._lblCardName, 0, 1);
            this._fieldsPanel.Controls.Add(this._cardNameBox, 1, 1);
            this._fieldsPanel.Controls.Add(this._lblCardDescription, 0, 2);
            this._fieldsPanel.Controls.Add(this._cardDescriptionBox, 1, 2);
            this._fieldsPanel.Controls.Add(this._lblCardType, 0, 3);
            this._fieldsPanel.Controls.Add(this._cardTypeBox, 1, 3);
            this._fieldsPanel.Controls.Add(this._lblCardFile, 0, 4);
            this._fieldsPanel.Controls.Add(this._cardFileBox, 1, 4);
            this._fieldsPanel.Controls.Add(this._btnBrowseCardFile, 2, 4);
            this._fieldsPanel.Controls.Add(this._lblCardFolder, 0, 5);
            this._fieldsPanel.Controls.Add(this._cardFolderBox, 1, 5);
            this._fieldsPanel.Controls.Add(this._btnBrowseCardFolder, 2, 5);
            this._fieldsPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._fieldsPanel.Location = new System.Drawing.Point(3, 3);
            this._fieldsPanel.Name = "_fieldsPanel";
            this._fieldsPanel.RowCount = 6;
            this._fieldsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._fieldsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._fieldsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 70F));
            this._fieldsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._fieldsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._fieldsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._fieldsPanel.Size = new System.Drawing.Size(386, 213);
            this._fieldsPanel.TabIndex = 0;
            // 
            // _lblCardId
            // 
            this._lblCardId.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblCardId.AutoSize = true;
            this._lblCardId.Location = new System.Drawing.Point(3, 6);
            this._lblCardId.Name = "_lblCardId";
            this._lblCardId.Size = new System.Drawing.Size(64, 13);
            this._lblCardId.TabIndex = 0;
            this._lblCardId.Text = "template_id:";
            // 
            // _cardIdBox
            // 
            this._cardIdBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._fieldsPanel.SetColumnSpan(this._cardIdBox, 2);
            this._cardIdBox.Location = new System.Drawing.Point(83, 3);
            this._cardIdBox.Name = "_cardIdBox";
            this._cardIdBox.ReadOnly = true;
            this._cardIdBox.Size = new System.Drawing.Size(300, 20);
            this._cardIdBox.TabIndex = 1;
            // 
            // _lblCardName
            // 
            this._lblCardName.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblCardName.AutoSize = true;
            this._lblCardName.Location = new System.Drawing.Point(3, 32);
            this._lblCardName.Name = "_lblCardName";
            this._lblCardName.Size = new System.Drawing.Size(32, 13);
            this._lblCardName.TabIndex = 2;
            this._lblCardName.Text = "Имя:";
            // 
            // _cardNameBox
            // 
            this._cardNameBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._fieldsPanel.SetColumnSpan(this._cardNameBox, 2);
            this._cardNameBox.Location = new System.Drawing.Point(83, 29);
            this._cardNameBox.Name = "_cardNameBox";
            this._cardNameBox.Size = new System.Drawing.Size(300, 20);
            this._cardNameBox.TabIndex = 3;
            // 
            // _lblCardDescription
            // 
            this._lblCardDescription.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblCardDescription.AutoSize = true;
            this._lblCardDescription.Location = new System.Drawing.Point(3, 80);
            this._lblCardDescription.Name = "_lblCardDescription";
            this._lblCardDescription.Size = new System.Drawing.Size(60, 13);
            this._lblCardDescription.TabIndex = 4;
            this._lblCardDescription.Text = "Описание:";
            // 
            // _cardDescriptionBox
            // 
            this._cardDescriptionBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._fieldsPanel.SetColumnSpan(this._cardDescriptionBox, 2);
            this._cardDescriptionBox.Location = new System.Drawing.Point(83, 55);
            this._cardDescriptionBox.Multiline = true;
            this._cardDescriptionBox.Name = "_cardDescriptionBox";
            this._cardDescriptionBox.Size = new System.Drawing.Size(300, 64);
            this._cardDescriptionBox.TabIndex = 5;
            // 
            // _lblCardType
            // 
            this._lblCardType.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblCardType.AutoSize = true;
            this._lblCardType.Location = new System.Drawing.Point(3, 129);
            this._lblCardType.Name = "_lblCardType";
            this._lblCardType.Size = new System.Drawing.Size(29, 13);
            this._lblCardType.TabIndex = 6;
            this._lblCardType.Text = "Тип:";
            // 
            // _cardTypeBox
            // 
            this._cardTypeBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._fieldsPanel.SetColumnSpan(this._cardTypeBox, 2);
            this._cardTypeBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this._cardTypeBox.FormattingEnabled = true;
            this._cardTypeBox.Items.AddRange(new object[] {
            "(любой тип)",
            "Деталь",
            "Сборка",
            "Чертёж"});
            this._cardTypeBox.Location = new System.Drawing.Point(83, 125);
            this._cardTypeBox.Name = "_cardTypeBox";
            this._cardTypeBox.Size = new System.Drawing.Size(300, 21);
            this._cardTypeBox.TabIndex = 7;
            // 
            // _lblCardFile
            // 
            this._lblCardFile.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblCardFile.AutoSize = true;
            this._lblCardFile.Location = new System.Drawing.Point(3, 157);
            this._lblCardFile.Name = "_lblCardFile";
            this._lblCardFile.Size = new System.Drawing.Size(39, 13);
            this._lblCardFile.TabIndex = 8;
            this._lblCardFile.Text = "Файл:";
            // 
            // _cardFileBox
            // 
            this._cardFileBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._cardFileBox.Location = new System.Drawing.Point(83, 153);
            this._cardFileBox.Name = "_cardFileBox";
            this._cardFileBox.Size = new System.Drawing.Size(230, 20);
            this._cardFileBox.TabIndex = 9;
            // 
            // _btnBrowseCardFile
            // 
            this._btnBrowseCardFile.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._btnBrowseCardFile.Location = new System.Drawing.Point(319, 152);
            this._btnBrowseCardFile.Name = "_btnBrowseCardFile";
            this._btnBrowseCardFile.Size = new System.Drawing.Size(64, 23);
            this._btnBrowseCardFile.TabIndex = 10;
            this._btnBrowseCardFile.Text = "Обзор…";
            this._btnBrowseCardFile.UseVisualStyleBackColor = true;
            // 
            // _lblCardFolder
            // 
            this._lblCardFolder.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblCardFolder.AutoSize = true;
            this._lblCardFolder.Location = new System.Drawing.Point(3, 189);
            this._lblCardFolder.Name = "_lblCardFolder";
            this._lblCardFolder.Size = new System.Drawing.Size(51, 13);
            this._lblCardFolder.TabIndex = 11;
            this._lblCardFolder.Text = "Каталог:";
            // 
            // _cardFolderBox
            // 
            this._cardFolderBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._cardFolderBox.Location = new System.Drawing.Point(83, 185);
            this._cardFolderBox.Name = "_cardFolderBox";
            this._cardFolderBox.ReadOnly = true;
            this._cardFolderBox.Size = new System.Drawing.Size(230, 20);
            this._cardFolderBox.TabIndex = 12;
            // 
            // _btnBrowseCardFolder
            // 
            this._btnBrowseCardFolder.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._btnBrowseCardFolder.Location = new System.Drawing.Point(319, 184);
            this._btnBrowseCardFolder.Name = "_btnBrowseCardFolder";
            this._btnBrowseCardFolder.Size = new System.Drawing.Size(64, 23);
            this._btnBrowseCardFolder.TabIndex = 13;
            this._btnBrowseCardFolder.Text = "Обзор…";
            this._btnBrowseCardFolder.UseVisualStyleBackColor = true;
            // 
            // _paramsGrid
            // 
            this._paramsGrid.AllowUserToAddRows = false;
            this._paramsGrid.AllowUserToDeleteRows = false;
            this._paramsGrid.AllowUserToResizeRows = false;
            this._paramsGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            this._paramsGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.colParamName,
            this.colParamDescription,
            this.colParamType,
            this.colParamValue});
            this._paramsGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this._paramsGrid.Location = new System.Drawing.Point(395, 3);
            this._paramsGrid.MultiSelect = false;
            this._paramsGrid.Name = "_paramsGrid";
            this._paramsGrid.ReadOnly = true;
            this._paramsGrid.RowHeadersVisible = false;
            this._paramsGrid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            this._paramsGrid.Size = new System.Drawing.Size(386, 213);
            this._paramsGrid.TabIndex = 1;
            // 
            // colParamName
            // 
            this.colParamName.HeaderText = "Имя параметра";
            this.colParamName.Name = "colParamName";
            this.colParamName.ReadOnly = true;
            this.colParamName.ToolTipText = "Имя параметра шаблона";
            this.colParamName.Width = 110;
            // 
            // colParamDescription
            // 
            this.colParamDescription.HeaderText = "Описание";
            this.colParamDescription.Name = "colParamDescription";
            this.colParamDescription.ReadOnly = true;
            this.colParamDescription.ToolTipText = "Краткое описание параметра";
            this.colParamDescription.Width = 120;
            // 
            // colParamType
            // 
            this.colParamType.HeaderText = "Тип";
            this.colParamType.Items.AddRange(new object[] {
            "Текст",
            "Число"});
            this.colParamType.Name = "colParamType";
            this.colParamType.ReadOnly = true;
            this.colParamType.Resizable = System.Windows.Forms.DataGridViewTriState.True;
            this.colParamType.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.Automatic;
            this.colParamType.ToolTipText = "Тип значения параметра";
            this.colParamType.Width = 70;
            // 
            // colParamValue
            // 
            this.colParamValue.AutoSizeMode = System.Windows.Forms.DataGridViewAutoSizeColumnMode.Fill;
            this.colParamValue.HeaderText = "Значение";
            this.colParamValue.Name = "colParamValue";
            this.colParamValue.ReadOnly = true;
            this.colParamValue.ToolTipText = "Значение параметра по умолчанию";
            // 
            // _imagePanel
            // 
            this._imagePanel.ColumnCount = 1;
            this._imagePanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._imagePanel.Controls.Add(this._imageRow, 0, 0);
            this._imagePanel.Controls.Add(this._previewPicture, 0, 1);
            this._imagePanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._imagePanel.Location = new System.Drawing.Point(787, 3);
            this._imagePanel.Name = "_imagePanel";
            this._imagePanel.RowCount = 2;
            this._imagePanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._imagePanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._imagePanel.Size = new System.Drawing.Size(332, 213);
            this._imagePanel.TabIndex = 2;
            // 
            // _imageRow
            // 
            this._imageRow.ColumnCount = 3;
            this._imageRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 60F));
            this._imageRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._imageRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 70F));
            this._imageRow.Controls.Add(this._lblCardImage, 0, 0);
            this._imageRow.Controls.Add(this._cardImageBox, 1, 0);
            this._imageRow.Controls.Add(this._btnBrowseCardImage, 2, 0);
            this._imageRow.Dock = System.Windows.Forms.DockStyle.Fill;
            this._imageRow.Location = new System.Drawing.Point(0, 0);
            this._imageRow.Margin = new System.Windows.Forms.Padding(0);
            this._imageRow.Name = "_imageRow";
            this._imageRow.RowCount = 1;
            this._imageRow.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._imageRow.Size = new System.Drawing.Size(332, 29);
            this._imageRow.TabIndex = 0;
            // 
            // _lblCardImage
            // 
            this._lblCardImage.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this._lblCardImage.AutoSize = true;
            this._lblCardImage.Location = new System.Drawing.Point(3, 8);
            this._lblCardImage.Name = "_lblCardImage";
            this._lblCardImage.Size = new System.Drawing.Size(52, 13);
            this._lblCardImage.TabIndex = 0;
            this._lblCardImage.Text = "Рисунок:";
            // 
            // _cardImageBox
            // 
            this._cardImageBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._cardImageBox.Location = new System.Drawing.Point(63, 4);
            this._cardImageBox.Name = "_cardImageBox";
            this._cardImageBox.Size = new System.Drawing.Size(196, 20);
            this._cardImageBox.TabIndex = 1;
            // 
            // _btnBrowseCardImage
            // 
            this._btnBrowseCardImage.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this._btnBrowseCardImage.Location = new System.Drawing.Point(265, 3);
            this._btnBrowseCardImage.Name = "_btnBrowseCardImage";
            this._btnBrowseCardImage.Size = new System.Drawing.Size(64, 23);
            this._btnBrowseCardImage.TabIndex = 2;
            this._btnBrowseCardImage.Text = "Обзор…";
            this._btnBrowseCardImage.UseVisualStyleBackColor = true;
            // 
            // _previewPicture
            // 
            this._previewPicture.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this._previewPicture.Dock = System.Windows.Forms.DockStyle.Fill;
            this._previewPicture.Location = new System.Drawing.Point(3, 32);
            this._previewPicture.Name = "_previewPicture";
            this._previewPicture.Size = new System.Drawing.Size(326, 178);
            this._previewPicture.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;
            this._previewPicture.TabIndex = 3;
            this._previewPicture.TabStop = false;
            // 
            // _btnRow
            // 
            this._btnRow.ColumnCount = 2;
            this._btnRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this._btnRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this._btnRow.Controls.Add(this._editButtonsPanel, 0, 0);
            this._btnRow.Controls.Add(this._actionButtonsPanel, 1, 0);
            this._btnRow.Dock = System.Windows.Forms.DockStyle.Fill;
            this._btnRow.Location = new System.Drawing.Point(13, 723);
            this._btnRow.Name = "_btnRow";
            this._btnRow.Padding = new System.Windows.Forms.Padding(4);
            this._btnRow.RowCount = 1;
            this._btnRow.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._btnRow.Size = new System.Drawing.Size(1134, 36);
            this._btnRow.TabIndex = 2;
            // 
            // _editButtonsPanel
            // 
            this._editButtonsPanel.Controls.Add(this._btnEdit);
            this._editButtonsPanel.Controls.Add(this._btnAdd);
            this._editButtonsPanel.Controls.Add(this._btnSave);
            this._editButtonsPanel.Controls.Add(this._btnDelete);
            this._editButtonsPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._editButtonsPanel.Location = new System.Drawing.Point(7, 5);
            this._editButtonsPanel.Margin = new System.Windows.Forms.Padding(3, 1, 3, 1);
            this._editButtonsPanel.Name = "_editButtonsPanel";
            this._editButtonsPanel.Size = new System.Drawing.Size(557, 26);
            this._editButtonsPanel.TabIndex = 0;
            this._editButtonsPanel.WrapContents = false;
            // 
            // _btnEdit
            // 
            this._btnEdit.Location = new System.Drawing.Point(3, 0);
            this._btnEdit.Margin = new System.Windows.Forms.Padding(3, 0, 4, 0);
            this._btnEdit.Name = "_btnEdit";
            this._btnEdit.Size = new System.Drawing.Size(100, 26);
            this._btnEdit.TabIndex = 0;
            this._btnEdit.Text = "Редактировать";
            this._btnEdit.UseVisualStyleBackColor = true;
            // 
            // _btnAdd
            // 
            this._btnAdd.Location = new System.Drawing.Point(111, 0);
            this._btnAdd.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this._btnAdd.Name = "_btnAdd";
            this._btnAdd.Size = new System.Drawing.Size(90, 26);
            this._btnAdd.TabIndex = 1;
            this._btnAdd.Text = "Добавить";
            this._btnAdd.UseVisualStyleBackColor = true;
            // 
            // _btnSave
            // 
            this._btnSave.Location = new System.Drawing.Point(209, 0);
            this._btnSave.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this._btnSave.Name = "_btnSave";
            this._btnSave.Size = new System.Drawing.Size(90, 26);
            this._btnSave.TabIndex = 2;
            this._btnSave.Text = "Сохранить";
            this._btnSave.UseVisualStyleBackColor = true;
            // 
            // _btnDelete
            // 
            this._btnDelete.Location = new System.Drawing.Point(307, 0);
            this._btnDelete.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this._btnDelete.Name = "_btnDelete";
            this._btnDelete.Size = new System.Drawing.Size(90, 26);
            this._btnDelete.TabIndex = 3;
            this._btnDelete.Text = "Удалить";
            this._btnDelete.UseVisualStyleBackColor = true;
            // 
            // _actionButtonsPanel
            // 
            this._actionButtonsPanel.Controls.Add(this._btnOk);
            this._actionButtonsPanel.Controls.Add(this._btnCancel);
            this._actionButtonsPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._actionButtonsPanel.FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft;
            this._actionButtonsPanel.Location = new System.Drawing.Point(570, 5);
            this._actionButtonsPanel.Margin = new System.Windows.Forms.Padding(3, 1, 3, 1);
            this._actionButtonsPanel.Name = "_actionButtonsPanel";
            this._actionButtonsPanel.Size = new System.Drawing.Size(557, 26);
            this._actionButtonsPanel.TabIndex = 1;
            this._actionButtonsPanel.WrapContents = false;
            // 
            // _btnOk
            // 
            this._btnOk.Location = new System.Drawing.Point(463, 0);
            this._btnOk.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this._btnOk.Name = "_btnOk";
            this._btnOk.Size = new System.Drawing.Size(90, 26);
            this._btnOk.TabIndex = 0;
            this._btnOk.Text = "Создать";
            this._btnOk.UseVisualStyleBackColor = true;
            // 
            // _btnCancel
            // 
            this._btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this._btnCancel.Location = new System.Drawing.Point(365, 0);
            this._btnCancel.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this._btnCancel.Name = "_btnCancel";
            this._btnCancel.Size = new System.Drawing.Size(90, 26);
            this._btnCancel.TabIndex = 1;
            this._btnCancel.Text = "Отмена";
            this._btnCancel.UseVisualStyleBackColor = true;
            // 
            // VelumTemplateSelectorForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1160, 772);
            this.Controls.Add(this._rootLayout);
            this.MinimizeBox = false;
            this.Name = "VelumTemplateSelectorForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Шаблоны документов";
            this._rootLayout.ResumeLayout(false);
            this._splitContainer.Panel1.ResumeLayout(false);
            this._splitContainer.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this._splitContainer)).EndInit();
            this._splitContainer.ResumeLayout(false);
            this._treePanel.ResumeLayout(false);
            this._treePanel.PerformLayout();
            this._folderSearchPanel.ResumeLayout(false);
            this._folderSearchPanel.PerformLayout();
            this._folderSearchButtonsRow.ResumeLayout(false);
            this._folderSearchButtonsRow.PerformLayout();
            this._listPanel.ResumeLayout(false);
            this._filtersRow.ResumeLayout(false);
            this._filtersRow.PerformLayout();
            this._paramsGroupBox.ResumeLayout(false);
            this._editorLayout.ResumeLayout(false);
            this._fieldsPanel.ResumeLayout(false);
            this._fieldsPanel.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this._paramsGrid)).EndInit();
            this._imagePanel.ResumeLayout(false);
            this._imageRow.ResumeLayout(false);
            this._imageRow.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this._previewPicture)).EndInit();
            this._btnRow.ResumeLayout(false);
            this._editButtonsPanel.ResumeLayout(false);
            this._actionButtonsPanel.ResumeLayout(false);
            this.ResumeLayout(false);

    }

    #endregion

    private System.Windows.Forms.TableLayoutPanel _rootLayout;
    private System.Windows.Forms.SplitContainer _splitContainer;
    private System.Windows.Forms.TableLayoutPanel _treePanel;
    private System.Windows.Forms.Label _lblTree;
    private System.Windows.Forms.TableLayoutPanel _folderSearchPanel;
    private System.Windows.Forms.Label _lblFolderSearchName;
    private System.Windows.Forms.TextBox _folderSearchNameBox;
    private System.Windows.Forms.Label _lblFolderSearchDescription;
    private System.Windows.Forms.TextBox _folderSearchDescriptionBox;
    private System.Windows.Forms.TableLayoutPanel _folderSearchButtonsRow;
    private System.Windows.Forms.CheckBox _chkShowDescriptions;
    private System.Windows.Forms.Button _btnFolderSearchPrev;
    private System.Windows.Forms.Button _btnFolderSearchNext;
    private System.Windows.Forms.Button _btnFolderSearchClear;
    private System.Windows.Forms.Label _folderSearchStatusLabel;
    private System.Windows.Forms.TreeView _folderTreeView;
    private System.Windows.Forms.TableLayoutPanel _listPanel;
    private System.Windows.Forms.TableLayoutPanel _filtersRow;
    private System.Windows.Forms.Label _lblFilterName;
    private System.Windows.Forms.TextBox _filterNameBox;
    private System.Windows.Forms.Label _lblFilterDescription;
    private System.Windows.Forms.TextBox _filterDescriptionBox;
    private System.Windows.Forms.Button _btnFilterReset;
    private System.Windows.Forms.Button _btnFilterHelp;
    private System.Windows.Forms.Label _listStatusLabel;
    private System.Windows.Forms.ListView _listView;
    private System.Windows.Forms.ColumnHeader _colName;
    private System.Windows.Forms.ColumnHeader _colDescription;
    private System.Windows.Forms.ColumnHeader _colFile;
    // Блок «Параметры шаблона» — редактор карточки
    private System.Windows.Forms.GroupBox _paramsGroupBox;
    private System.Windows.Forms.TableLayoutPanel _editorLayout;
    private System.Windows.Forms.TableLayoutPanel _fieldsPanel;
    private System.Windows.Forms.Label _lblCardId;
    private System.Windows.Forms.TextBox _cardIdBox;
    private System.Windows.Forms.Label _lblCardName;
    private System.Windows.Forms.TextBox _cardNameBox;
    private System.Windows.Forms.Label _lblCardDescription;
    private System.Windows.Forms.TextBox _cardDescriptionBox;
    private System.Windows.Forms.Label _lblCardType;
    private System.Windows.Forms.ComboBox _cardTypeBox;
    private System.Windows.Forms.Label _lblCardFile;
    private System.Windows.Forms.TextBox _cardFileBox;
    private System.Windows.Forms.Button _btnBrowseCardFile;
    private System.Windows.Forms.Label _lblCardFolder;
    private System.Windows.Forms.TextBox _cardFolderBox;
    private System.Windows.Forms.Button _btnBrowseCardFolder;
    private System.Windows.Forms.DataGridView _paramsGrid;
    private System.Windows.Forms.DataGridViewTextBoxColumn _colParamName;
    private System.Windows.Forms.DataGridViewTextBoxColumn _colParamDescription;
    private System.Windows.Forms.DataGridViewComboBoxColumn _colParamType;
    private System.Windows.Forms.DataGridViewTextBoxColumn _colParamValue;
    private System.Windows.Forms.TableLayoutPanel _imagePanel;
    private System.Windows.Forms.TableLayoutPanel _imageRow;
    private System.Windows.Forms.Label _lblCardImage;
    private System.Windows.Forms.TextBox _cardImageBox;
    private System.Windows.Forms.Button _btnBrowseCardImage;
    private System.Windows.Forms.PictureBox _previewPicture;
    // Строка кнопок
    private System.Windows.Forms.TableLayoutPanel _btnRow;
    private System.Windows.Forms.FlowLayoutPanel _editButtonsPanel;
    private System.Windows.Forms.Button _btnEdit;
    private System.Windows.Forms.Button _btnAdd;
    private System.Windows.Forms.Button _btnSave;
    private System.Windows.Forms.Button _btnDelete;
    private System.Windows.Forms.FlowLayoutPanel _actionButtonsPanel;
    private System.Windows.Forms.Button _btnCancel;
    private System.Windows.Forms.Button _btnOk;
        private System.Windows.Forms.DataGridViewTextBoxColumn colParamName;
        private System.Windows.Forms.DataGridViewTextBoxColumn colParamDescription;
        private System.Windows.Forms.DataGridViewComboBoxColumn colParamType;
        private System.Windows.Forms.DataGridViewTextBoxColumn colParamValue;
    }
}
