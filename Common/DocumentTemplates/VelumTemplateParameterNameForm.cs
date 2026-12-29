using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Модальный редактор имени параметра шаблона: имя собирается из кодов справочника
  /// <c>parameter-codes.json</c> (три списка-части имени), описание — из соответствующих смыслов.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Списки показывают пары «код — смысл» (<c>thk  толщина</c>, <c>len  длина</c>).
  /// Значение можно не выбирать ни в одном списке, выбрать в одном, двух или трёх:
  /// имя склеивается через <c>_</c>, описание — через пробел.
  /// </para>
  /// <para>
  /// Поля имени и описания — только чтение: они формируются выбором кодов, ручная правка
  /// не предусмотрена (имя параметра задаётся соглашением об именах).
  /// </para>
  /// </remarks>
  internal sealed partial class VelumTemplateParameterNameForm : Form
  {
    /// <summary>Число списков-частей имени (максимум три сегмента по соглашению об именах).</summary>
    private const int CodeSlotCount = 3;

    /// <summary>
    /// Справочник «код → смысл» (<see cref="VelumTemplateParameterCodes"/>); пуст, если файл недоступен.
    /// </summary>
    private readonly Dictionary<string, string> _meanings =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Коды списков в том же порядке, в котором они склеиваются в имя.</summary>
    private readonly List<ComboBox> _codeBoxes = new List<ComboBox>();

    /// <summary>Создаёт форму.</summary>
    internal VelumTemplateParameterNameForm()
    {
      InitializeComponent();
      VelumFormIcon.Apply(this);

      _codeBoxes.Add(_cmbCode1);
      _codeBoxes.Add(_cmbCode2);
      _codeBoxes.Add(_cmbCode3);

      PopulateCodeBoxes();
      WireEvents();
      ApplyIcons();
      ApplyTooltips();
    }

    /// <summary>
    /// Создаёт форму редактирования имени параметра.
    /// </summary>
    /// <param name="currentFullName">
    /// Текущее полное имя параметра в шаблоне (например <c>D1@Эскиз1</c>);
    /// показывается в подписи поля, на его основе подбираются выбранные коды.
    /// </param>
    /// <param name="currentDescription">Текущее описание параметра (сохраняется как есть).</param>
    /// <param name="existingNames">
    /// Полные имена всех остальных параметров шаблона — для проверки уникальности при «Применить».
    /// </param>
    internal VelumTemplateParameterNameForm(
        string currentFullName,
        string currentDescription,
        IEnumerable<string> existingNames)
        : this()
    {
      CurrentFullName = (currentFullName ?? string.Empty).Trim();
      CurrentDescription = (currentDescription ?? string.Empty).Trim();
      _existingNames = existingNames;

      _lblParameter.Text = CurrentFullName.Length == 0
          ? "Параметр:"
          : ("Параметр: " + CurrentFullName);

      if (_meanings.Count == 0)
        _lblHint.Text = "Справочник кодов не найден: " + VelumTemplateParameterCodes.GetFilePath();

      SelectCodesFromName(CurrentFullName);
      RefreshResult();
    }

    /// <summary>Полные имена остальных параметров шаблона (для проверки уникальности).</summary>
    private IEnumerable<string> _existingNames = new List<string>();

    /// <summary>Текущее полное имя редактируемого параметра.</summary>
    private string CurrentFullName { get; set; }

    /// <summary>Текущее описание редактируемого параметра.</summary>
    private string CurrentDescription { get; set; }

    /// <summary>Собранное имя параметра (часть до <c>@</c>, через <c>_</c>).</summary>
    internal string ParameterName { get; private set; }

    /// <summary>Собранное описание параметра (смыслы кодов через пробел).</summary>
    internal string ParameterDescription { get; private set; }

    /// <summary>Заполняет списки парами «код — смысл» и пустым значением по умолчанию.</summary>
    private void PopulateCodeBoxes()
    {
      Dictionary<string, string> loaded;
      VelumTemplateParameterCodes.TryLoad(out loaded);
      foreach (KeyValuePair<string, string> pair in loaded)
        _meanings[pair.Key] = pair.Value;

      // Списки показывают только смыслы (описания) — коды подставляются по выбранному смыслу.
      var meanings = new List<string>(_meanings.Values);
      meanings.Sort(StringComparer.OrdinalIgnoreCase);

      // Обратный словарь «смысл → код»: при одинаковых смыслах остаётся первый код.
      var codeByMeaning = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (KeyValuePair<string, string> pair in _meanings)
      {
        string meaning = (pair.Value ?? string.Empty).Trim();
        if (meaning.Length == 0 || codeByMeaning.ContainsKey(meaning))
          continue;
        codeByMeaning[meaning] = pair.Key;
      }

      // Первый элемент — пустой выбор: часть имени не обязательна.
      foreach (ComboBox box in _codeBoxes)
      {
        box.Items.Clear();
        box.Items.Add(new CodeItem(string.Empty, string.Empty));
        box.DisplayMember = "Display";
      }

      foreach (string meaning in meanings)
      {
        string code;
        codeByMeaning.TryGetValue(meaning, out code);

        foreach (ComboBox box in _codeBoxes)
          box.Items.Add(new CodeItem(code ?? string.Empty, meaning));
      }
    }

    /// <summary>Подписывает обработчики списков и кнопок.</summary>
    private void WireEvents()
    {
      EventHandler recompute = (s, e) =>
      {
        if (s is ComboBox)
          ((ComboBox)s).DropDownStyle = ComboBoxStyle.DropDownList;
        RefreshResult();
      };

      foreach (ComboBox box in _codeBoxes)
        box.SelectedIndexChanged += recompute;

      _btnApply.Click += OnApplyClick;
    }

    /// <summary>Назначает иконку «Применить» (Modify.png), если файл иконки есть.</summary>
    private void ApplyIcons()
    {
      Image modify = VelumTemplateIcons.TryLoad("Modify.png");
      if (modify == null)
        return;

      _btnApply.Image = modify;
      _btnApply.ImageAlign = ContentAlignment.MiddleLeft;
      _btnApply.Padding = new Padding(4, 0, 0, 0);
      _btnApply.TextAlign = ContentAlignment.MiddleCenter;
    }

    /// <summary>Расставляет всплывающие подсказки.</summary>
    private void ApplyTooltips()
    {
      var tip = new ToolTip();
      tip.SetToolTip(_codesRow,
          "Части имени параметра: в списках — описания величин из справочника кодов. "
          + "Можно выбрать значение в одном, двух или трёх списках.");
      tip.SetToolTip(_cmbCode1, "Описание первой части имени (например «толщина» — код thk)");
      tip.SetToolTip(_cmbCode2, "Описание второй части имени (например «слева» — код lnk)");
      tip.SetToolTip(_cmbCode3, "Описание третьей части имени (например «верхний» — код top)");
      tip.SetToolTip(_txtName,
          "Имя параметра собирается автоматически: коды выбранных описаний через подчёркивание. Только чтение.");
      tip.SetToolTip(_txtDescription,
          "Описание собирается автоматически из выбранных описаний; буквенный код в начале "
          + "(например «Ш:») сохраняется. Только чтение.");
      tip.SetToolTip(_btnApply, "Применить имя и описание параметра в таблице параметров");
      tip.SetToolTip(_btnCancel, "Закрыть без изменений");
    }

    /// <summary>
    /// Подбирает коды списков по текущему имени параметра: часть до <c>@</c> разбирается
    /// по подчёркиваниям, каждая часть ищется в справочнике (без учёта регистра).
    /// </summary>
    /// <param name="fullName">Полное имя параметра (например <c>len_lnk@Эскиз1</c>).</param>
    private void SelectCodesFromName(string fullName)
    {
      string namePart = (fullName ?? string.Empty).Trim();
      int at = namePart.IndexOf('@');
      if (at >= 0)
        namePart = namePart.Substring(0, at);

      string[] parts = namePart.Split('_');
      for (int i = 0; i < CodeSlotCount; i++)
      {
        string part = i < parts.Length ? parts[i].Trim() : string.Empty;
        _codeBoxes[i].SelectedIndex = FindCodeIndex(_codeBoxes[i], part);
      }
    }

    /// <summary>Индекс элемента списка с указанным кодом; 0 — пустой выбор.</summary>
    /// <param name="box">Список, в котором ищется код.</param>
    /// <param name="code">Код из имени параметра (пустая строка — пустой выбор).</param>
    private static int FindCodeIndex(ComboBox box, string code)
    {
      string value = (code ?? string.Empty).Trim();
      if (value.Length == 0)
        return 0;

      for (int i = 1; i < box.Items.Count; i++)
      {
        var item = box.Items[i] as CodeItem;
        if (item != null && string.Equals(item.Code, value, StringComparison.OrdinalIgnoreCase))
          return i;
      }

      return 0;
    }

    /// <summary>Пересобирает имя и описание по выбранным кодам и показывает их в полях.</summary>
    private void RefreshResult()
    {
      var codes = new List<string>(CodeSlotCount);
      foreach (ComboBox box in _codeBoxes)
      {
        var item = box.SelectedItem as CodeItem;
        if (item == null || item.Code.Length == 0)
          continue;
        codes.Add(item.Code);
      }

      ParameterName = VelumTemplateCatalogRules.BuildParameterNameFromCodes(codes);
      string meaning = VelumTemplateCatalogRules.BuildParameterDescriptionFromCodes(
          codes, _meanings);

      // Буквенный код в описании («Ш: ширина») сохраняется — обновляется только текст после «:».
      ParameterDescription = VelumTemplateCatalogRules.ApplyMeaningToDescription(
          CurrentDescription, meaning);

      _txtName.Text = ParameterName;
      _txtDescription.Text = ParameterDescription;

      // Кнопка «Применить» осмысленна только когда имя что-то содержит.
      _btnApply.Enabled = ParameterName.Length > 0;
    }

    /// <summary>Кнопка «Применить»: проверка уникальности и закрытие с результатом.</summary>
    /// <param name="sender">Источник события.</param>
    /// <param name="e">Аргументы события.</param>
    private void OnApplyClick(object sender, EventArgs e)
    {
      RefreshResult();

      string newName = ParameterName ?? string.Empty;
      if (newName.Length == 0)
      {
        MessageBox.Show(this,
            "Выберите хотя бы один код — имя параметра собирается из них.",
            "Имя параметра", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      // Полное имя в шаблоне = собранная часть + суффикс «@фича» прежнего имени.
      string suffix = FeatureSuffix(CurrentFullName);
      string fullName = newName + suffix;

      string error;
      if (!VelumTemplateCatalogRules.TryValidateParameterNameUnique(
              fullName, _existingNames, out error))
      {
        string message = error ?? string.Empty;
        if (message.Length == 0)
          message = "Имя параметра «" + newName + "» уже занято другим параметром шаблона.";

        MessageBox.Show(this, message, "Имя параметра",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return;
      }

      DialogResult = DialogResult.OK;
      Close();
    }

    /// <summary>
    /// Суффикс имени параметра после <c>@</c> (имя фичи, например <c>@Эскиз1</c>);
    /// при отсутствии <c>@</c> — пустая строка.
    /// </summary>
    /// <param name="fullName">Полное имя параметра.</param>
    private static string FeatureSuffix(string fullName)
    {
      string value = (fullName ?? string.Empty).Trim();
      int at = value.IndexOf('@');
      return at < 0 ? string.Empty : value.Substring(at);
    }

    /// <summary>
    /// Элемент списка кодов: код параметра и его смысл. В списке показывается только
    /// смысл (<see cref="Display"/>), код нужен для сборки имени параметра.
    /// </summary>
    private sealed class CodeItem
    {
      /// <summary>Создаёт элемент списка.</summary>
      /// <param name="code">Код параметра (пустая строка — пустой выбор).</param>
      /// <param name="meaning">Смысл кода из справочника.</param>
      internal CodeItem(string code, string meaning)
      {
        Code = code ?? string.Empty;
        Meaning = meaning ?? string.Empty;
      }

      /// <summary>Код параметра.</summary>
      internal string Code { get; }

      /// <summary>Смысл кода.</summary>
      internal string Meaning { get; }

      /// <summary>
      /// Подпись в списке: только смысл; для пустого выбора — пояснение.
      /// </summary>
      internal string Display
      {
        get
        {
          if (Code.Length == 0)
            return "(не выбрано)";
          return Meaning.Length == 0 ? Code : Meaning;
        }
      }

      /// <summary>Текст элемента (для списков с текстовым отображением).</summary>
      /// <returns>Подпись <see cref="Display"/>.</returns>
      public override string ToString()
      {
        return Display;
      }
    }
  }
}