using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Модальный редактор имени параметра шаблона: имя собирается из кодов справочника
  /// <c>parameter-codes.json</c> по фиксированной грамматике <c>type → entity → qualifier → индекс</c>
  /// (разделитель — из <c>conventions.delimiter</c>), описание — из соответствующих смыслов.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Слот 1 — только токены <c>kind=type</c> (тип обязателен); слот 2 — <c>kind=entity</c>
  /// (опционально); слот 3 — <c>kind=qualifier</c> (опционально); слот 4 — индексный суффикс
  /// из <c>conventions.indexSuffixes</c> (опционально, доступен только после выбора сущности).
  /// Списки кодов показывают «код — смысл» (<c>thk  толщина</c>), список индексов — сам суффикс
  /// (у суффиксов нет смысла); имя склеивается через разделитель из конвенций,
  /// описание — через пробел.
  /// </para>
  /// <para>
  /// Поля имени и описания — только чтение: они формируются выбором кодов, ручная правка
  /// не предусмотрена (имя параметра задаётся соглашением об именах). При пустом списке
  /// выводится причина (справочник не загружен / нет токенов нужного kind с разбивкой по kind /
  /// пуст <c>conventions.indexSuffixes</c>), а не молчание.
  /// </para>
  /// </remarks>
  internal sealed partial class VelumTemplateParameterNameForm : Form
  {
    /// <summary>Число списков-частей имени из токенов справочника (максимум три сегмента по соглашению об именах).</summary>
    private const int CodeSlotCount = 3;

    /// <summary>Роли слотов в фиксированном порядке грамматики: type → entity → qualifier.</summary>
    private static readonly VelumTemplateTokenKind[] SlotKinds =
    {
      VelumTemplateTokenKind.Type,
      VelumTemplateTokenKind.Entity,
      VelumTemplateTokenKind.Qualifier
    };

    /// <summary>
    /// Репозиторий справочника токенов (сессонный кэш <see cref="VelumTemplateTokenCatalog"/>);
    /// пуст, если файл недоступен.
    /// </summary>
    private readonly VelumTemplateTokenRepository _repository;

    /// <summary>
    /// Справочник «код → смысл» (<see cref="VelumTemplateParameterCodes"/>); пуст, если файл недоступен.
    /// </summary>
    private readonly Dictionary<string, string> _meanings =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Коды списков в том же порядке, в котором они склеиваются в имя.</summary>
    private readonly List<ComboBox> _codeBoxes = new List<ComboBox>();

    /// <summary>
    /// Whitelisted индексные суффиксы (<c>conventions.indexSuffixes</c>) — единственный
    /// источник списка <see cref="_cmbIndex"/>; пуст, если блок в справочнике отсутствует.
    /// </summary>
    private readonly List<string> _indexSuffixes = new List<string>();

    /// <summary>Создаёт форму.</summary>
    internal VelumTemplateParameterNameForm()
    {
      InitializeComponent();
      VelumFormIcon.Apply(this);

      _codeBoxes.Add(_cmbCode1);
      _codeBoxes.Add(_cmbCode2);
      _codeBoxes.Add(_cmbCode3);

      _repository = VelumTemplateTokenCatalog.GetRepository();

      // Индекс наполняется первым: UpdateHint() внутри PopulateCodeBoxes учитывает
      // состояние списка индексных суффиксов (диагностика пустого conventions.indexSuffixes).
      PopulateIndexBox();
      PopulateCodeBoxes();
      WireEvents();
      ApplyIcons();
      ApplyTooltips();
      ApplyDropDownWidths();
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

    /// <summary>
    /// Заполняет списки по ролям слотов (<c>type</c>/<c>entity</c>/<c>qualifier</c>) из
    /// репозитория токенов; при пустом списке выводит причину в подсказку формы.
    /// </summary>
    private void PopulateCodeBoxes()
    {
      // Первый элемент — пустой выбор: часть имени не обязательна (кроме слота типа).
      foreach (ComboBox box in _codeBoxes)
      {
        box.Items.Clear();
        box.Items.Add(new CodeItem(string.Empty, string.Empty, string.Empty));
        box.DisplayMember = "Display";
      }

      for (int i = 0; i < _codeBoxes.Count; i++)
      {
        ComboBox box = _codeBoxes[i];
        List<VelumTemplateToken> tokens = _repository.GetByKind(SlotKinds[i]);

        if (tokens.Count == 0)
        {
          AppendSlotDiagnostic(i);
          continue;
        }

        foreach (VelumTemplateToken token in tokens)
        {
          string meaning = (token.Meaning ?? string.Empty).Trim();
          _meanings[token.Code] = meaning;
          box.Items.Add(new CodeItem(token.Code, meaning, token.Unit));
        }
      }

      UpdateHint();
    }

    /// <summary>
    /// Наполняет список «Индекс» ТОЛЬКО из <c>conventions.indexSuffixes</c> (не из словаря
    /// токенов): первый элемент — служебная запись «(нет)» (пустое значение), остальные —
    /// сами суффиксы (у суффиксов нет смысла, поэтому «код — смысл» не показывается).
    /// При пустом списке причина выводится в подсказку формы (<see cref="UpdateHint"/>),
    /// а слот остаётся видимым в отключённом состоянии.
    /// </summary>
    private void PopulateIndexBox()
    {
      _indexSuffixes.Clear();
      _indexSuffixes.AddRange(_repository.GetIndexSuffixes());

      _cmbIndex.Items.Clear();
      _cmbIndex.Items.Add(new IndexItem(string.Empty, "(нет)"));
      foreach (string suffix in _indexSuffixes)
        _cmbIndex.Items.Add(new IndexItem(suffix, suffix));
      _cmbIndex.DisplayMember = "Display";
      _cmbIndex.SelectedIndex = 0;

      UpdateIndexAvailability();
    }

    /// <summary>
    /// Применяет правило «индекс только после сущности»: пока в слоте сущности нет выбора,
    /// «Индекс» отключён, а выбор сбрасывается в «(нет)». При пустом
    /// <c>conventions.indexSuffixes</c> слот отключён независимо от сущности.
    /// </summary>
    private void UpdateIndexAvailability()
    {
      bool entitySelected = SelectedCode(_cmbCode2).Length > 0;
      _cmbIndex.Enabled = entitySelected && _indexSuffixes.Count > 0;

      if (!entitySelected && _cmbIndex.SelectedIndex != 0)
        _cmbIndex.SelectedIndex = 0;
    }

    /// <summary>Код, выбранный в списке кодов (пустая строка — выбор отсутствует).</summary>
    /// <param name="box">Список кодов.</param>
    /// <returns>Код выбранного элемента.</returns>
    private static string SelectedCode(ComboBox box)
    {
      var item = box.SelectedItem as CodeItem;
      return item == null ? string.Empty : item.Code;
    }

    /// <summary>Выбранный индексный суффикс (пустая строка — «(нет)»).</summary>
    /// <returns>Значение выбранного элемента списка «Индекс».</returns>
    private string SelectedIndexValue()
    {
      var item = _cmbIndex.SelectedItem as IndexItem;
      return item == null ? string.Empty : item.Value;
    }

    /// <summary>Проверяет, что сегмент имени совпадает с одним из whitelisted индексных суффиксов.</summary>
    /// <param name="segment">Сегмент имени (сравнение без учёта регистра).</param>
    /// <returns>true — сегмент входит в <c>conventions.indexSuffixes</c>.</returns>
    private bool IsIndexSuffix(string segment)
    {
      string value = (segment ?? string.Empty).Trim();
      if (value.Length == 0)
        return false;

      foreach (string suffix in _indexSuffixes)
      {
        if (string.Equals(suffix, value, StringComparison.OrdinalIgnoreCase))
          return true;
      }

      return false;
    }

    /// <summary>Индекс элемента списка «Индекс» с указанным суффиксом; 0 — «(нет)».</summary>
    /// <param name="suffix">Суффикс из имени параметра.</param>
    /// <returns>Индекс элемента списка.</returns>
    private int FindSuffixIndex(string suffix)
    {
      string value = (suffix ?? string.Empty).Trim();
      if (value.Length == 0)
        return 0;

      for (int i = 1; i < _cmbIndex.Items.Count; i++)
      {
        var item = _cmbIndex.Items[i] as IndexItem;
        if (item != null && string.Equals(item.Value, value, StringComparison.OrdinalIgnoreCase))
          return i;
      }

      return 0;
    }

    /// <summary>
    /// Добавляет в подсказку формы причину пустого списка слота: справочник не загружен
    /// (путь и ошибки) либо токенов нужного <c>kind</c> нет (с разбивкой по kind).
    /// </summary>
    /// <param name="slotIndex">Индекс слота (0 — тип, 1 — сущность, 2 — уточнитель).</param>
    private void AppendSlotDiagnostic(int slotIndex)
    {
      string slotName = SlotName(slotIndex);

      if (!_repository.IsLoaded)
      {
        UpdateHint("Справочник кодов не загружен: " + VelumTemplateParameterCodes.GetFilePath()
            + " — слот «" + slotName + "» пуст.");
        return;
      }

      var parts = new StringBuilder();
      foreach (KeyValuePair<VelumTemplateTokenKind, int> pair in _repository.GetKindBreakdown())
      {
        if (parts.Length > 0)
          parts.Append(", ");
        parts.Append(SlotKindName(pair.Key)).Append("=").Append(pair.Value);
      }

      UpdateHint("Справочник загружен, но нет токенов «" + slotName + "»: "
          + "загружено " + _repository.GetAllTokens().Count + " токенов: " + parts + ".");
    }

    /// <summary>Человекочитаемое имя слота по индексу.</summary>
    /// <param name="slotIndex">Индекс слота.</param>
    /// <returns>«Тип», «Сущность» или «Уточнитель».</returns>
    private static string SlotName(int slotIndex)
    {
      switch (slotIndex)
      {
        case 0: return "Тип";
        case 1: return "Сущность";
        default: return "Уточнитель";
      }
    }

    /// <summary>Человекочитаемое имя <c>kind</c> для диагностики.</summary>
    /// <param name="kind">Роль токена.</param>
    /// <returns>Имя kind в нижнем регистре (type/entity/qualifier).</returns>
    private static string SlotKindName(VelumTemplateTokenKind kind)
    {
      switch (kind)
      {
        case VelumTemplateTokenKind.Type: return "type";
        case VelumTemplateTokenKind.Entity: return "entity";
        case VelumTemplateTokenKind.Qualifier: return "qualifier";
        default: return "unknown";
      }
    }

    /// <summary>Устанавливает текст подсказки формы (заменяет предыдущий).</summary>
    /// <param name="text">Текст подсказки.</param>
    private void UpdateHint(string text)
    {
      _lblHint.Text = text ?? string.Empty;
    }

    /// <summary>Возвращает подсказку к состоянию слотов после заполнения.</summary>
    private void UpdateHint()
    {
      bool emptyType = _codeBoxes[0].Items.Count <= 1;
      if (emptyType)
        return;

      // Пустой whitelist индексных суффиксов — причина видна в подсказке, слот не прячется.
      if (_indexSuffixes.Count == 0)
      {
        UpdateHint("Список индексных суффиксов пуст — проверьте блок conventions справочника.");
        return;
      }

      UpdateHint("Тип обязателен; сущность, уточнитель и индекс — опционально. "
          + "Имя собирается в порядке: тип → сущность → уточнитель → индекс.");
    }

    /// <summary>Подписывает обработчики списков и кнопок.</summary>
    private void WireEvents()
    {
      EventHandler recompute = (s, e) =>
      {
        if (s is ComboBox)
          ((ComboBox)s).DropDownStyle = ComboBoxStyle.DropDownList;
        UpdateIndexAvailability();
        RefreshResult();
      };

      foreach (ComboBox box in _codeBoxes)
        box.SelectedIndexChanged += recompute;

      _cmbIndex.SelectedIndexChanged += recompute;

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

    /// <summary>
    /// Раскрывает выпадающие списки на 30% шире самого списка: по умолчанию ширина раскрывающегося
    /// списка равна ширине комбобокса, и длинные значения («код — смысл») обрезались. Ширина
    /// выставляется по событию <see cref="Control.DropDown"/> — когда комбобокс уже отразился
    /// и его фактическая ширина известна (в конструкторе размер ещё не финален).
    /// </summary>
    private void ApplyDropDownWidths()
    {
      const double DropDownWidthFactor = 1.3;

      EventHandler widen = (s, e) =>
      {
        ComboBox box = s as ComboBox;
        if (box != null && box.Width > 0)
          box.DropDownWidth = (int)(box.Width * DropDownWidthFactor);
      };

      foreach (ComboBox box in _codeBoxes)
        box.DropDown += widen;

      _cmbIndex.DropDown += widen;
    }

    /// <summary>Расставляет всплывающие подсказки.</summary>
    private void ApplyTooltips()
    {
      string delimiter = _repository.GetDelimiter();
      var tip = new ToolTip();
      tip.SetToolTip(_codesRow,
          "Части имени параметра по грамматике «Тип / Сущность / Уточнитель / Индекс»: "
          + "в списках — коды и смыслы из справочника кодов, в списке индексов — суффиксы из "
          + "conventions.indexSuffixes. Тип обязателен, сущность, уточнитель и индекс — "
          + "опционально (индекс — только после сущности).");
      tip.SetToolTip(_cmbCode1, "Тип величины (kind=type), например «толщина» — код thk. Обязателен.");
      tip.SetToolTip(_cmbCode2, "Сущность (kind=entity), например «резьба» — код thr. Опционально.");
      tip.SetToolTip(_cmbCode3, "Уточнитель (kind=qualifier), например «слева» — код lnk. Опционально.");
      tip.SetToolTip(_cmbIndex,
          "Индекс — суффикс из списка conventions.indexSuffixes (a, b, c, x, y, u, d); последний "
          + "сегмент имени (например dia_hol_a). Доступен только после выбора сущности; в описании "
          + "не участвует.");
      tip.SetToolTip(_txtName,
          "Имя параметра собирается автоматически: коды выбранных частей через «"
          + delimiter + "» в порядке Тип → Сущность → Уточнитель → Индекс. Только чтение.");
      tip.SetToolTip(_txtDescription,
          "Описание собирается автоматически из выбранных смыслов; буквенный код в начале "
          + "(например «Ш:») сохраняется. Только чтение.");
      tip.SetToolTip(_btnApply, "Применить имя и описание параметра в таблице параметров");
      tip.SetToolTip(_btnCancel, "Закрыть без изменений");
    }

    /// <summary>
    /// Подбирает коды списков по текущему имени параметра: часть до <c>@</c> разбирается
    /// по разделителю из конвенций, каждый сегмент ищется в справочнике (без учёта регистра)
    /// и расставляется по слоту его роли (<c>kind</c>). Последний сегмент, совпадающий с
    /// индексным суффиксом (<c>conventions.indexSuffixes</c>), трактуется как индекс и в словарь
    /// не ищется. Сегменты, не найденные в справочнике, игнорируются (имя «не парсится» —
    /// статус реестра, не ошибка формы).
    /// </summary>
    /// <param name="fullName">Полное имя параметра (например <c>dia_thr@Эскиз1</c>).</param>
    private void SelectCodesFromName(string fullName)
    {
      string namePart = (fullName ?? string.Empty).Trim();
      int at = namePart.IndexOf('@');
      if (at >= 0)
        namePart = namePart.Substring(0, at);

      string delimiter = _repository.GetDelimiter();
      string[] parts = string.IsNullOrEmpty(delimiter)
          ? new[] { namePart }
          : namePart.Split(new[] { delimiter }, StringSplitOptions.None);

      for (int i = 0; i < CodeSlotCount; i++)
        _codeBoxes[i].SelectedIndex = 0;
      _cmbIndex.SelectedIndex = 0;

      // Индексный суффикс (conventions.parseRule): последний сегмент, совпадающий с элементом
      // indexSuffixes, — индекс. Выбор ставится ПОСЛЕ сущности: UpdateIndexAvailability
      // сохраняет его только при выбранной сущности (индекс без сущности недопустим).
      int tokenPartCount = parts.Length;
      string indexPart = null;
      if (tokenPartCount >= 2 && IsIndexSuffix(parts[tokenPartCount - 1]))
      {
        indexPart = parts[tokenPartCount - 1];
        tokenPartCount--;
      }

      for (int i = 0; i < tokenPartCount; i++)
      {
        string code = (parts[i] ?? string.Empty).Trim();
        if (code.Length == 0)
          continue;

        VelumTemplateToken token = _repository.GetByCode(code);
        if (token == null)
          continue;

        int slot = SlotIndexForKind(token.Kind);
        if (slot < 0)
          continue;

        _codeBoxes[slot].SelectedIndex = FindCodeIndex(_codeBoxes[slot], code);
      }

      if (indexPart != null)
        _cmbIndex.SelectedIndex = FindSuffixIndex(indexPart);
    }

    /// <summary>Индекс слота для роли токена (type → 0, entity → 1, qualifier → 2).</summary>
    /// <param name="kind">Роль токена.</param>
    /// <returns>Индекс слота или -1 для неизвестной роли.</returns>
    private static int SlotIndexForKind(VelumTemplateTokenKind kind)
    {
      switch (kind)
      {
        case VelumTemplateTokenKind.Type: return 0;
        case VelumTemplateTokenKind.Entity: return 1;
        case VelumTemplateTokenKind.Qualifier: return 2;
        default: return -1;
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

      // Индекс — последний сегмент имени (тип → сущность → уточнитель → индекс); порядка
      // сегментов жёсткий. Смысла в словаре нет — в описание не входит.
      string index = SelectedIndexValue();
      var nameCodes = new List<string>(codes);
      if (index.Length > 0)
        nameCodes.Add(index);

      string delimiter = _repository.GetDelimiter();
      ParameterName = VelumTemplateCatalogRules.BuildParameterNameFromCodes(nameCodes, delimiter);
      string meaning = VelumTemplateCatalogRules.BuildParameterDescriptionFromCodes(
          codes, _meanings);

      // Буквенный код в описании («Ш: ширина») сохраняется — обновляется только текст после «:».
      ParameterDescription = VelumTemplateCatalogRules.ApplyMeaningToDescription(
          CurrentDescription, meaning);

      _txtName.Text = ParameterName;
      _txtDescription.Text = ParameterDescription;

      // Кнопка «Применить» осмысленна только когда имя содержит тип (первый сегмент обязателен).
      _btnApply.Enabled = codes.Count > 0;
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
            "Выберите тип — имя параметра начинается с него.",
            "Имя параметра", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }

      // Валидация собранного имени перед передачей наружу: первый токен — тип (kind=type),
      // коды не повторяются, индекс допускается только после сущности. Комбобоксы делают
      // некорректный выбор невозможным, но валидатор дублирует проверку на случай
      // программной сборки имени.
      string grammarError;
      if (!VelumTemplateCatalogRules.TryValidateParameterName(newName, _repository, out grammarError))
      {
        MessageBox.Show(this,
            grammarError ?? "Имя параметра не соответствует грамматике справочника.",
            "Имя параметра", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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

      // Предупреждение о производной величине: имя собирается, но агент не показывает
      // derived-параметр как редактируемый вход (conventions.derivedPolicy).
      string derivedWarning = BuildDerivedWarning(newName);
      if (derivedWarning.Length > 0)
      {
        DialogResult choice = MessageBox.Show(this, derivedWarning, "Имя параметра",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (choice != DialogResult.Yes)
          return;
      }

      DialogResult = DialogResult.OK;
      Close();
    }

    /// <summary>
    /// Формирует предупреждение, если первый токен имени — производная величина
    /// (<c>valueType=derived</c>); иначе пустая строка.
    /// </summary>
    /// <param name="name">Собранное имя параметра (часть до <c>@</c>).</param>
    /// <returns>Текст предупреждения или пустая строка.</returns>
    private string BuildDerivedWarning(string name)
    {
      string first = (name ?? string.Empty).Trim();
      int delimiterIndex = first.IndexOf(_repository.GetDelimiter(), StringComparison.Ordinal);
      if (delimiterIndex >= 0)
        first = first.Substring(0, delimiterIndex);

      VelumTemplateToken token = _repository.GetByCode(first);
      if (token == null || token.ValueType != VelumTemplateTokenValueType.Derived)
        return string.Empty;

      return "Производная величина («" + token.Code + " — " + token.Meaning
          + "»): параметр не должен быть редактируемым входом.\n\n"
          + "Продолжить сохранение имени?";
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
    /// Элемент списка кодов: код параметра, его смысл и единица измерения. Подпись —
    /// «код — смысл» (например <c>len — длина</c>), чтобы выбор был читаем без справки.
    /// </summary>
    private sealed class CodeItem
    {
      /// <summary>Создаёт элемент списка.</summary>
      /// <param name="code">Код параметра (пустая строка — пустой выбор).</param>
      /// <param name="meaning">Смысл кода из справочника.</param>
      /// <param name="unit">Единица измерения токена (пустая строка — единица по умолчанию).</param>
      internal CodeItem(string code, string meaning, string unit)
      {
        Code = code ?? string.Empty;
        Meaning = meaning ?? string.Empty;
        Unit = unit ?? string.Empty;
      }

      /// <summary>Код параметра.</summary>
      internal string Code { get; }

      /// <summary>Смысл кода.</summary>
      internal string Meaning { get; }

      /// <summary>Единица измерения токена.</summary>
      internal string Unit { get; }

      /// <summary>
      /// Подпись в списке: «код — смысл» (для пустого выбора — пояснение).
      /// </summary>
      internal string Display
      {
        get
        {
          if (Code.Length == 0)
            return "(не выбрано)";
          if (Meaning.Length == 0)
            return Code;
          return Code + " — " + Meaning;
        }
      }

      /// <summary>Текст элемента (для списков с текстовым отображением).</summary>
      /// <returns>Подпись <see cref="Display"/>.</returns>
      public override string ToString()
      {
        return Display;
      }
    }

    /// <summary>
    /// Элемент списка «Индекс»: значение суффикса (часть имени) и подпись. В отличие от
    /// <see cref="CodeItem"/>, подписи «код — смысл» нет: индексные суффиксы не являются
    /// токенами словаря и смысла не имеют — отображается сам суффикс.
    /// </summary>
    private sealed class IndexItem
    {
      /// <summary>Создаёт элемент списка.</summary>
      /// <param name="value">Значение суффикса (пустая строка — служебная запись «(нет)»).</param>
      /// <param name="display">Подпись в списке (сам суффикс или «(нет)»).</param>
      internal IndexItem(string value, string display)
      {
        Value = value ?? string.Empty;
        Display = display ?? string.Empty;
      }

      /// <summary>Значение суффикса (входит в имя параметра).</summary>
      internal string Value { get; }

      /// <summary>Подпись в списке (сам суффикс или «(нет)»).</summary>
      internal string Display { get; }

      /// <summary>Текст элемента (для списков с текстовым отображением).</summary>
      /// <returns>Подпись <see cref="Display"/>.</returns>
      public override string ToString()
      {
        return Display;
      }
    }
  }
}