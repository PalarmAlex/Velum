using System;
using System.Windows.Forms;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>Редактор описания каталога шаблонов документов.</summary>
  /// <remarks>
  /// Описание хранится только в каталоге шаблонов (<c>document-templates.json</c>) и
  /// показывается в дереве/подсказке; файлы шаблонов на диске не затрагиваются.
  /// </remarks>
  internal sealed partial class VelumTemplateFolderDescriptionForm : Form
  {
    /// <summary>Введённое описание каталога.</summary>
    internal string DescriptionText { get; private set; }

    /// <summary>Создаёт форму.</summary>
    internal VelumTemplateFolderDescriptionForm()
    {
      InitializeComponent();
      VelumFormIcon.Apply(this);
    }

    /// <summary>
    /// Создаёт форму редактирования описания каталога.
    /// </summary>
    /// <param name="folderName">Имя каталога (выводится в подписи).</param>
    /// <param name="description">Текущее описание.</param>
    internal VelumTemplateFolderDescriptionForm(string folderName, string description)
        : this()
    {
      _lblFolder.Text = string.IsNullOrWhiteSpace(folderName)
          ? "Каталог:"
          : ("Каталог: " + folderName.Trim());
      _descriptionBox.Text = description ?? string.Empty;
      _descriptionBox.Select(0, 0);

      var tip = new ToolTip();
      tip.SetToolTip(_btnApply, "Сохранить описание каталога");
      tip.SetToolTip(_btnClose, "Закрыть без сохранения");
    }

    private void OnApply(object sender, EventArgs e)
    {
      DescriptionText = _descriptionBox.Text ?? string.Empty;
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
