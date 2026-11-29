using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Velum.UI.DocumentTemplates;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Диалоговая форма выбора шаблона документа.
  /// Содержит три вкладки (Детали / Сборки / Чертёж), поиск по id/имени/описанию
  /// и предпросмотр параметров шаблона с возможностью правки значений по умолчанию.
  /// </summary>
  internal sealed class VelumTemplateSelectorForm : Form
  {
    private readonly IList<VelumDocumentTemplateEntry> _catalog;

    private TabControl _tabControl;
    private TabPage _tabPart;
    private TabPage _tabAssembly;
    private TabPage _tabDrawing;
    private TextBox _searchPart;
    private TextBox _searchAssembly;
    private TextBox _searchDrawing;
    private ListBox _lbPart;
    private ListBox _lbAssembly;
    private ListBox _lbDrawing;
    private GroupBox _previewGroupBox;
    private FlowLayoutPanel _paramPanel;
    private Button _btnOk;
    private Button _btnCancel;

    /// <summary>Выбранный шаблон (null если отмена).</summary>
    public VelumDocumentTemplateEntry SelectedTemplate { get; private set; }

    /// <summary>Заполненные пользователем значения параметров (ключ — имя, значение — ввод).</summary>
    public Dictionary<string, string> ParameterValues { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Создаёт форму выбора шаблона.
    /// </summary>
    /// <param name="catalog">Записи каталога шаблонов.</param>
    public VelumTemplateSelectorForm(IList<VelumDocumentTemplateEntry> catalog)
    {
      _catalog = catalog ?? new List<VelumDocumentTemplateEntry>();

      Text = "Выбор шаблона";
      Width = 860;
      Height = 580;
      FormBorderStyle = FormBorderStyle.FixedDialog;
      MaximizeBox = false;
      MinimizeBox = false;
      ShowInTaskbar = false;
      StartPosition = FormStartPosition.CenterParent;

      VelumFormIcon.Apply(this);
      SetupUi();
      RefreshLists();
    }

    private void SetupUi()
    {
      // ── Вкладки ──
      _tabControl = new TabControl { Dock = DockStyle.Fill };
      _tabPart = new TabPage("Детали");
      _tabAssembly = new TabPage("Сборки");
      _tabDrawing = new TabPage("Чертёж");
      _tabControl.TabPages.Add(_tabPart);
      _tabControl.TabPages.Add(_tabAssembly);
      _tabControl.TabPages.Add(_tabDrawing);

      _searchPart = CreateSearchBox();
      _lbPart = CreateListBox();
      SetupTabPage(_tabPart, _searchPart, _lbPart);

      _searchAssembly = CreateSearchBox();
      _lbAssembly = CreateListBox();
      SetupTabPage(_tabAssembly, _searchAssembly, _lbAssembly);

      _searchDrawing = CreateSearchBox();
      _lbDrawing = CreateListBox();
      SetupTabPage(_tabDrawing, _searchDrawing, _lbDrawing);

      // Порядок Add важен: Fill добавляем первым, затем Top, затем Bottom.
      Controls.Add(_tabControl);

      // ── Предпросмотр ──
      _previewGroupBox = new GroupBox
      {
        Text = "Параметры шаблона",
        Dock = DockStyle.Top,
        Height = 240,
        Padding = new Padding(6)
      };
      _paramPanel = new FlowLayoutPanel
      {
        Dock = DockStyle.Fill,
        AutoScroll = true,
        WrapContents = false
      };
      _previewGroupBox.Controls.Add(_paramPanel);
      Controls.Add(_previewGroupBox);

      // ── Кнопки ──
      var btnRow = new FlowLayoutPanel
      {
        Dock = DockStyle.Bottom,
        Height = 44,
        FlowDirection = FlowDirection.RightToLeft,
        Padding = new Padding(4)
      };

      _btnCancel = new Button
      {
        Text = "Отмена",
        DialogResult = DialogResult.Cancel,
        Width = 90,
        Margin = new Padding(4, 6, 4, 4)
      };
      _btnCancel.Click += OnCancelClick;

      _btnOk = new Button
      {
        Text = "Создать",
        Width = 90,
        Margin = new Padding(4, 6, 4, 4)
      };
      _btnOk.Click += OnOkClick;

      btnRow.Controls.Add(_btnCancel);
      btnRow.Controls.Add(_btnOk);
      Controls.Add(btnRow);

      AcceptButton = _btnOk;
      CancelButton = _btnCancel;

      _tabControl.SelectedIndexChanged += (s, e) => UpdatePreviewFromSelection();
    }

    private static TextBox CreateSearchBox()
    {
      var box = new TextBox
      {
        Dock = DockStyle.Top,
        Margin = new Padding(4),
        Tag = ""
      };
      return box;
    }

    private ListBox CreateListBox()
    {
      var lb = new ListBox
      {
        Dock = DockStyle.Fill,
        IntegralHeight = false,
        ItemHeight = 20
      };
      lb.SelectedIndexChanged += (s, e) => UpdatePreviewFromSelection();
      return lb;
    }

    private void SetupTabPage(TabPage page, TextBox search, ListBox list)
    {
      // Порядок: сначала Fill-контрол, затем Top — иначе ListBox перекроет поиск.
      page.Controls.Add(list);
      page.Controls.Add(search);
      search.TextChanged += (s, e) => RefreshLists();
    }

    private static bool Matches(VelumDocumentTemplateEntry entry, string filter)
    {
      if (string.IsNullOrEmpty(filter))
        return true;
      return Contains(entry.DisplayName, filter)
          || Contains(entry.Description, filter)
          || Contains(entry.TemplateId, filter);
    }

    private static bool Contains(string haystack, string needle)
    {
      return !string.IsNullOrEmpty(haystack)
          && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void RefreshLists()
    {
      FillList(_lbPart, VelumTemplateDocumentType.Part, _searchPart.Text.Trim());
      FillList(_lbAssembly, VelumTemplateDocumentType.Assembly, _searchAssembly.Text.Trim());
      FillList(_lbDrawing, VelumTemplateDocumentType.Drawing, _searchDrawing.Text.Trim());
      UpdatePreviewFromSelection();
    }

    private void FillList(ListBox lb, VelumTemplateDocumentType type, string filter)
    {
      object previous = lb.SelectedItem;
      lb.BeginUpdate();
      lb.Items.Clear();
      foreach (VelumDocumentTemplateEntry entry in _catalog)
      {
        if (entry == null || entry.DocumentType != type)
          continue;
        if (!Matches(entry, filter))
          continue;
        lb.Items.Add(new TemplateListItem(entry));
      }
      lb.EndUpdate();

      if (previous is TemplateListItem oldItem)
      {
        int index = IndexOfEntry(lb, oldItem.Entry);
        if (index >= 0)
          lb.SelectedIndex = index;
      }
    }

    private static int IndexOfEntry(ListBox lb, VelumDocumentTemplateEntry entry)
    {
      for (int i = 0; i < lb.Items.Count; i++)
      {
        if (lb.Items[i] is TemplateListItem item && ReferenceEquals(item.Entry, entry))
          return i;
      }
      return -1;
    }

    private ListBox ActiveListBox
    {
      get
      {
        TabPage page = _tabControl.SelectedTab;
        if (page == _tabAssembly) return _lbAssembly;
        if (page == _tabDrawing) return _lbDrawing;
        return _lbPart;
      }
    }

    private void UpdatePreviewFromSelection()
    {
      TemplateListItem item = ActiveListBox?.SelectedItem as TemplateListItem;
      if (item != null)
      {
        ShowPreview(item.Entry);
        return;
      }

      // На активной вкладке ничего не выбрано — ищем выбор на других вкладках.
      foreach (ListBox lb in new[] { _lbPart, _lbAssembly, _lbDrawing })
      {
        if (lb.SelectedItem is TemplateListItem other)
        {
          ShowPreview(other.Entry);
          return;
        }
      }
      ClearPreview();
    }

    private void ShowPreview(VelumDocumentTemplateEntry entry)
    {
      _paramPanel.SuspendLayout();
      _paramPanel.Controls.Clear();

      if (entry == null)
      {
        _paramPanel.ResumeLayout();
        return;
      }

      var lblName = new Label
      {
        Text = entry.DisplayName + " (" + entry.TemplateId + ")",
        Font = new Font("Segoe UI", 9.75f, FontStyle.Bold),
        AutoSize = true,
        Margin = new Padding(0, 0, 0, 6)
      };
      _paramPanel.Controls.Add(lblName);

      if (!string.IsNullOrEmpty(entry.Description))
      {
        var lblDesc = new Label
        {
          Text = entry.Description,
          AutoSize = false,
          Width = 780,
          Height = 34,
          Margin = new Padding(0, 0, 0, 8)
        };
        _paramPanel.Controls.Add(lblDesc);
      }

      if (entry.Parameters != null && entry.Parameters.Count > 0)
      {
        foreach (VelumTemplateParameter param in entry.Parameters)
        {
          if (param == null || string.IsNullOrWhiteSpace(param.Name))
            continue;

          var lbl = new Label
          {
            Text = param.Name,
            AutoSize = true,
            Margin = new Padding(0, 6, 4, 0)
          };
          _paramPanel.Controls.Add(lbl);

          var tb = new TextBox
          {
            Width = 140,
            Margin = new Padding(0, 4, 16, 4),
            Tag = param.Name
          };
          tb.Text = param.DefaultValue ?? string.Empty;
          string captured = param.Name;
          tb.Enter += (s, e) => { tb.SelectAll(); };
          _paramPanel.Controls.Add(tb);
        }
      }
      else
      {
        var lbl = new Label
        {
          Text = "Параметры не заданы",
          ForeColor = Color.Gray,
          AutoSize = true
        };
        _paramPanel.Controls.Add(lbl);
      }

      _paramPanel.ResumeLayout();
    }

    private void ClearPreview()
    {
      _paramPanel.Controls.Clear();
    }

    private void CollectParameterValues()
    {
      ParameterValues.Clear();
      foreach (Control c in _paramPanel.Controls)
      {
        if (c is TextBox tb && tb.Tag is string paramName)
          ParameterValues[paramName] = tb.Text ?? string.Empty;
      }
    }

    private void OnOkClick(object sender, EventArgs e)
    {
      TemplateListItem item = FindAnySelection();
      if (item == null)
      {
        MessageBox.Show(this, "Выберите шаблон из списка.", "Velum",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      // Если выбран элемент на неактивной вкладке — переключаемся, чтобы предпросмотр совпадал.
      SelectedTemplate = item.Entry;
      CollectParameterValues();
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

    private TemplateListItem FindAnySelection()
    {
      foreach (ListBox lb in new[] { ActiveListBox, _lbPart, _lbAssembly, _lbDrawing })
      {
        if (lb != null && lb.SelectedItem is TemplateListItem item)
          return item;
      }
      return null;
    }

    /// <summary>Элемент списка шаблонов: подпись — отображаемое имя.</summary>
    private sealed class TemplateListItem
    {
      /// <summary>
      /// Создаёт элемент списка.
      /// </summary>
      /// <param name="entry">Запись каталога.</param>
      public TemplateListItem(VelumDocumentTemplateEntry entry)
      {
        Entry = entry;
      }

      /// <summary>Запись каталога.</summary>
      public VelumDocumentTemplateEntry Entry { get; }

      public override string ToString()
      {
        return Entry != null ? Entry.DisplayNameTrimmed : "(безымянный шаблон)";
      }
    }
  }
}