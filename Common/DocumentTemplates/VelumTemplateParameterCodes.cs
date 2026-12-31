using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Velum.Configuration;
#if !VELUM_TESTS
using ISIDA.Common;
using Velum.ReactiveCore.Export;
#endif

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Роль токена в имени параметра шаблона (поле <c>kind</c> справочника кодов).
  /// </summary>
  internal enum VelumTemplateTokenKind
  {
    /// <summary>Не задан / неизвестное значение в справочнике — запись отклоняется.</summary>
    Unknown = 0,

    /// <summary>Тип величины; первый (обязательный) токен имени.</summary>
    Type = 1,

    /// <summary>Сущность; опциональный второй токен имени.</summary>
    Entity = 2,

    /// <summary>Уточнитель; опциональный третий токен имени.</summary>
    Qualifier = 3
  }

  /// <summary>
  /// Тип величины токена (поле <c>valueType</c> справочника кодов).
  /// Обязателен при <see cref="VelumTemplateTokenKind.Type"/>; для остальных ролей — null.
  /// </summary>
  internal enum VelumTemplateTokenValueType
  {
    /// <summary>Не задан / неизвестное значение в справочнике.</summary>
    Unknown = 0,

    /// <summary>Размерная величина (длина, угол, количество…).</summary>
    Dimension = 1,

    /// <summary>Технологический параметр (например K-фактор).</summary>
    Tech = 2,

    /// <summary>Производная величина (вычисляется из других параметров).</summary>
    Derived = 3
  }

  /// <summary>
  /// Severity записи проблем загрузки справочника кодов параметров.
  /// </summary>
  internal enum VelumTemplateCodesIssueSeverity
  {
    /// <summary>Предупреждение: справочник работает, запись пропущена/деградировала.</summary>
    Warning = 0,

    /// <summary>Ошибка загрузки: запись отклонена (например дубликат <c>code</c>).</summary>
    Error = 1
  }

  /// <summary>
  /// Проблема загрузки справочника кодов: отклонённая запись, нарушение инварианта
  /// или коллизия, не блокирующая работу со справочником в целом.
  /// </summary>
  internal sealed class VelumTemplateCodesIssue
  {
    /// <summary>Создаёт проблему загрузки.</summary>
    /// <param name="severity">Severity записи (error — отклонение записи, warning — предупреждение).</param>
    /// <param name="message">Сообщение для лога и диагностики формы.</param>
    internal VelumTemplateCodesIssue(VelumTemplateCodesIssueSeverity severity, string message)
    {
      Severity = severity;
      Message = message ?? string.Empty;
    }

    /// <summary>Severity записи.</summary>
    internal VelumTemplateCodesIssueSeverity Severity { get; }

    /// <summary>Сообщение проблемы.</summary>
    internal string Message { get; }
  }

  /// <summary>
  /// Токен справочника кодов параметров шаблона: код, смысл, роль в имени, тип величины,
  /// единица измерения и примечание.
  /// </summary>
  internal sealed class VelumTemplateToken
  {
    /// <summary>Код токена (3–4 латинские буквы, нижний регистр); идентификатор в имени.</summary>
    internal string Code { get; set; }

    /// <summary>Человекочитаемый смысл; используется как описание параметра.</summary>
    internal string Meaning { get; set; }

    /// <summary>Роль токена в имени (type / entity / qualifier).</summary>
    internal VelumTemplateTokenKind Kind { get; set; }

    /// <summary>Тип величины; обязателен при <see cref="VelumTemplateTokenKind.Type"/>.</summary>
    internal VelumTemplateTokenValueType ValueType { get; set; }

    /// <summary>Единица измерения (<c>deg</c>, <c>шт</c>, <c>ratio</c>) или null — единица по умолчанию.</summary>
    internal string Unit { get; set; }

    /// <summary>Примечание (может быть пустой строкой).</summary>
    internal string Note { get; set; }
  }

  /// <summary>
  /// Справочник кодов параметров шаблона: файл <c>parameter-codes.json</c> в каталоге шаблонов
  /// (<c>%ProgramData%\VELUM\Templates\</c> по умолчанию, путь берётся из настройки
  /// <see cref="VelumAppConfig.TemplatesFolderPath"/>).
  /// </summary>
  /// <remarks>
  /// Файл — JSON-объект: <c>{ "version": …, "conventions": { … }, "tokens": [ … ] }</c>,
  /// где токен — <c>{ "code": "thk", "meaning": "толщина", "kind": "type",
  /// "valueType": "dimension", "unit": null, "note": … }</c>.
  /// Грамматика имени — фиксированный порядок <c>type → entity → qualifier</c> с разделителем
  /// из <c>conventions.delimiter</c>; индексные суффиксы (<c>conventions.indexSuffixes</c>)
  /// резервируются. Нарушения инвариантов и отклонённые записи собираются в список проблем
  /// (<see cref="Parse"/> → <c>issues</c>) и не блокируют загрузку остального справочника.
  /// Чтение не падает при отсутствии или ошибке разбора — возвращается пустой справочник.
  /// </remarks>
  internal static class VelumTemplateParameterCodes
  {
    /// <summary>Имя файла справочника в каталоге шаблонов.</summary>
    internal const string FileName = "parameter-codes.json";

    /// <summary>Маска кода токена: 3–4 латинские буквы в нижнем регистре.</summary>
    private static readonly Regex CodeMask =
        new Regex("^[a-z]{2,4}$", RegexOptions.Compiled);

    /// <summary>Значения поля <c>kind</c> справочника.</summary>
    private static readonly Dictionary<string, VelumTemplateTokenKind> KindByName =
        new Dictionary<string, VelumTemplateTokenKind>(StringComparer.Ordinal)
        {
          { "type", VelumTemplateTokenKind.Type },
          { "entity", VelumTemplateTokenKind.Entity },
          { "qualifier", VelumTemplateTokenKind.Qualifier }
        };

    /// <summary>Значения поля <c>valueType</c> справочника.</summary>
    private static readonly Dictionary<string, VelumTemplateTokenValueType> ValueTypeByName =
        new Dictionary<string, VelumTemplateTokenValueType>(StringComparer.Ordinal)
        {
          { "dimension", VelumTemplateTokenValueType.Dimension },
          { "tech", VelumTemplateTokenValueType.Tech },
          { "derived", VelumTemplateTokenValueType.Derived }
        };

    /// <summary>
    /// Полный путь к файлу справочника кодов (каталог шаблонов + <see cref="FileName"/>).
    /// </summary>
    /// <returns>Полный путь или пустая строка, если каталог шаблонов не задан.</returns>
    internal static string GetFilePath()
    {
      string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
      if (root.Length == 0)
      {
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        root = Path.Combine(programData, "VELUM", "Templates");
      }

      try
      {
        return Path.Combine(root, FileName);
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Читает справочник кодов: код → смысл (сравнение без учёта регистра).
    /// </summary>
    /// <param name="codes">Заполненный справочник (пустой, если файл недоступен или пуст).</param>
    /// <returns>true — файл прочитан и разобран (даже если записей нет).</returns>
    internal static bool TryLoad(out Dictionary<string, string> codes)
    {
      return TryLoad(out codes, out _);
    }

    /// <summary>
    /// Читает справочник кодов: код → смысл (сравнение без учёта регистра) и список
    /// проблем загрузки (отклонённые записи, нарушения инвариантов, коллизии смыслов).
    /// </summary>
    /// <param name="codes">Заполненный справочник (пустой, если файл недоступен или пуст).</param>
    /// <param name="issues">Проблемы загрузки; не блокируют работу со справочником.</param>
    /// <returns>true — файл прочитан и разобран (даже если записей нет).</returns>
    internal static bool TryLoad(
        out Dictionary<string, string> codes,
        out List<VelumTemplateCodesIssue> issues)
    {
      codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      issues = new List<VelumTemplateCodesIssue>();

      string path = GetFilePath();
      if (path.Length == 0)
        return false;

#if VELUM_TESTS
      // Тестовый проект линкует только чистый разбор JSON: чтение файла здесь не тестируется.
      if (!File.Exists(path))
        return false;
      byte[] bytes = File.ReadAllBytes(path);
#else
      if (!VelumPathExists.FileExists(path))
        return false;
      byte[] bytes = VelumPathExists.ReadAllBytesWithTimeout(path);
#endif
      if (bytes == null || bytes.Length == 0)
        return false;

      string json;
      try
      {
        json = new UTF8Encoding(false).GetString(bytes);
      }
      catch
      {
        return false;
      }

      return Parse(json, codes, issues);
    }

    /// <summary>
    /// Читает текст файла справочника (UTF-8) для повторного разбора репозиторием токенов.
    /// </summary>
    /// <returns>Текст файла или null, если файл недоступен/пуст.</returns>
    internal static string ReadJsonForParse()
    {
      string path = GetFilePath();
      if (path.Length == 0)
        return null;

#if VELUM_TESTS
      if (!File.Exists(path))
        return null;
      byte[] bytes = File.ReadAllBytes(path);
#else
      if (!VelumPathExists.FileExists(path))
        return null;
      byte[] bytes = VelumPathExists.ReadAllBytesWithTimeout(path);
#endif
      if (bytes == null || bytes.Length == 0)
        return null;

      try
      {
        return new UTF8Encoding(false).GetString(bytes);
      }
      catch
      {
        return null;
      }
    }

    /// <summary>Читает поле <c>version</c> JSON-текста справочника (пустая строка, если поля нет).</summary>
    /// <param name="json">Текст файла справочника.</param>
    /// <returns>Значение <c>version</c> или пустая строка.</returns>
    internal static string ReadVersion(string json)
    {
      JObject root = TryParseRoot(json);
      if (root == null)
        return string.Empty;

      JToken token;
      if (root.TryGetValue("version", out token) && token.Type == JTokenType.String)
        return ((string)token).Trim();
      return string.Empty;
    }

    /// <summary>Читает блок <c>conventions</c> JSON-текста справочника целиком.</summary>
    /// <param name="json">Текст файла справочника.</param>
    /// <returns>Объект конвенций (пустой, если блока нет).</returns>
    internal static JObject ReadConventions(string json)
    {
      JObject root = TryParseRoot(json);
      if (root == null)
        return new JObject();

      JToken token;
      if (root.TryGetValue("conventions", out token) && token.Type == JTokenType.Object)
        return (JObject)token;
      return new JObject();
    }

    /// <summary>Пытается разобрать JSON-текст в объект; не-объект/ошибка → null.</summary>
    /// <param name="json">Текст файла справочника.</param>
    /// <returns>Корневой объект или null.</returns>
    private static JObject TryParseRoot(string json)
    {
      try
      {
        JToken root = JToken.Parse((json ?? string.Empty).Trim());
        return root.Type == JTokenType.Object ? (JObject)root : null;
      }
      catch
      {
        return null;
      }
    }

    /// <summary>
    /// Разбирает содержимое JSON-объекта справочника:
    /// <c>{ "version": …, "conventions": { … }, "tokens": [ { "code": …, "meaning": …,
    /// "kind": …, "valueType": …, "unit": …, "note": … }, … ] }</c>.
    /// </summary>
    /// <param name="json">Текст файла справочника.</param>
    /// <param name="codes">Куда складывать пары «код → смысл» (сравнение без учёта регистра).</param>
    /// <param name="issues">Сюда добавляются проблемы загрузки (не блокируют разбор).</param>
    /// <returns>true — JSON разобран как объект справочника (даже если токенов нет).</returns>
    /// <remarks>
    /// Запись отклоняется (с записью в <paramref name="issues"/>), если отсутствуют или пусты
    /// <c>code</c>/<c>meaning</c>/<c>kind</c>, <c>kind</c> неизвестен, код не соответствует
    /// маске <c>[a-z]{2,4}</c>, у <c>kind=type</c> нет <c>valueType</c> либо у
    /// <c>kind=entity/qualifier</c> <c>valueType</c> указан. Дубликат <c>code</c> — ошибка:
    /// в <paramref name="codes"/> попадает первая запись, последующие отклоняются.
    /// Дубликат <c>meaning</c> — предупреждение (обратный поиск по смыслу деградирует).
    /// Старый формат (массив без <c>kind</c>) не поддерживается: разбор возвращает false
    /// и добавляет ошибку в <paramref name="issues"/>.
    /// </remarks>
    internal static bool Parse(
        string json,
        Dictionary<string, string> codes,
        List<VelumTemplateCodesIssue> issues)
    {
      if (codes == null)
        return false;

      string text = (json ?? string.Empty).Trim();
      if (text.Length == 0)
        return false;

      JToken root;
      try
      {
        root = JToken.Parse(text);
      }
      catch (Exception ex)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Error,
            "JSON справочника не разобран: " + ex.Message);
        return false;
      }

      if (root.Type != JTokenType.Object)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Error,
            "Справочник должен быть JSON-объектом { version, conventions, tokens }; "
            + "старый формат (массив токенов) не поддерживается.");
        return false;
      }

      JObject rootObj = (JObject)root;
      JToken tokens = rootObj["tokens"];
      if (tokens == null || tokens.Type != JTokenType.Array)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Error,
            "В справочнике отсутствует массив «tokens».");
        return false;
      }

      var firstCodeByMeaning = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      int index = 0;
      foreach (JToken item in tokens)
      {
        index++;
        ParseToken(item, index, codes, firstCodeByMeaning, issues);
      }

      return true;
    }

    /// <summary>
    /// Разбирает справочник в полный список токенов (с <c>kind</c>/<c>valueType</c>/<c>unit</c>/<c>note</c>).
    /// Инварианты и отклонения записей — те же, что у <see cref="Parse"/>.
    /// </summary>
    /// <param name="json">Текст файла справочника.</param>
    /// <param name="tokens">Куда складывать валидные токены (в порядке массива <c>tokens</c>).</param>
    /// <param name="issues">Сюда добавляются проблемы загрузки (не блокируют разбор).</param>
    /// <returns>true — JSON разобран как объект справочника (даже если токенов нет).</returns>
    internal static bool ParseTokens(
        string json,
        List<VelumTemplateToken> tokens,
        List<VelumTemplateCodesIssue> issues)
    {
      if (tokens == null)
        return false;

      string text = (json ?? string.Empty).Trim();
      if (text.Length == 0)
        return false;

      JObject root;
      try
      {
        root = JToken.Parse(text) as JObject;
      }
      catch (Exception ex)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Error,
            "JSON справочника не разобран: " + ex.Message);
        return false;
      }

      if (root == null)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Error,
            "Справочник должен быть JSON-объектом { version, conventions, tokens }; "
            + "старый формат (массив токенов) не поддерживается.");
        return false;
      }

      JToken tokensNode = root["tokens"];
      if (tokensNode == null || tokensNode.Type != JTokenType.Array)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Error,
            "В справочнике отсутствует массив «tokens».");
        return false;
      }

      int index = 0;
      foreach (JToken item in tokensNode)
      {
        index++;
        VelumTemplateToken token;
        if (ParseTokenFull(item, index, issues, out token))
          tokens.Add(token);
      }

      return true;
    }

    /// <summary>
    /// Разбирает одну запись справочника в токен: проверяет обязательные поля и инварианты
    /// (те же правила, что и в <see cref="ParseToken"/>).
    /// </summary>
    /// <param name="item">Элемент массива <c>tokens</c>.</param>
    /// <param name="index">Позиция записи в массиве (нумерация с 1, для сообщений).</param>
    /// <param name="issues">Сюда добавляются отклонения и предупреждения записи.</param>
    /// <param name="token">Разобранный токен (null при отклонении).</param>
    /// <returns>true — запись валидна и добавлена.</returns>
    private static bool ParseTokenFull(
        JToken item,
        int index,
        List<VelumTemplateCodesIssue> issues,
        out VelumTemplateToken token)
    {
      token = null;

      if (item == null || item.Type != JTokenType.Object)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен #" + index + ": запись не является объектом — пропущен.");
        return false;
      }

      JObject obj = (JObject)item;
      string code = ReadTrimmedString(obj, "code");
      string meaning = ReadTrimmedString(obj, "meaning");
      string kindText = ReadTrimmedString(obj, "kind");

      if (code.Length == 0 || meaning.Length == 0 || kindText.Length == 0)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен #" + index + (code.Length > 0 ? " («" + code + "»)" : string.Empty)
            + ": обязательные поля code/meaning/kind отсутствуют или пусты — запись пропущена.");
        return false;
      }

      if (!KindByName.TryGetValue(kindText, out VelumTemplateTokenKind kind))
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: неизвестное значение kind «" + kindText + "» — запись пропущена.");
        return false;
      }

      if (!CodeMask.IsMatch(code))
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: код не соответствует маске [a-z]{2,4} — запись пропущена.");
        return false;
      }

      string valueTypeText = ReadTrimmedString(obj, "valueType");
      VelumTemplateTokenValueType valueType = VelumTemplateTokenValueType.Unknown;
      if (valueTypeText.Length > 0 && !ValueTypeByName.TryGetValue(valueTypeText, out valueType))
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: неизвестное значение valueType «" + valueTypeText + "» — запись пропущена.");
        return false;
      }

      if (kind == VelumTemplateTokenKind.Type && valueType == VelumTemplateTokenValueType.Unknown)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: kind=type требует valueType (dimension/tech/derived) — запись пропущена.");
        return false;
      }

      if (kind != VelumTemplateTokenKind.Type && valueType != VelumTemplateTokenValueType.Unknown)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: kind=" + kindText + " не допускает valueType — запись пропущена.");
        return false;
      }

      string unit = ReadTrimmedString(obj, "unit");
      string note = ReadTrimmedString(obj, "note");

      token = new VelumTemplateToken
      {
        Code = code,
        Meaning = meaning,
        Kind = kind,
        ValueType = valueType,
        Unit = unit.Length > 0 ? unit : null,
        Note = note
      };
      return true;
    }

    /// <summary>
    /// Разбирает одну запись справочника: проверяет обязательные поля и инварианты,
    /// при успехе добавляет пару «код → смысл».
    /// </summary>
    /// <param name="item">Элемент массива <c>tokens</c>.</param>
    /// <param name="index">Позиция записи в массиве (нумерация с 1, для сообщений).</param>
    /// <param name="codes">Куда складывать пару «код → смысл».</param>
    /// <param name="firstCodeByMeaning">Индекс «смысл → первый код» (для предупреждений о коллизиях).</param>
    /// <param name="issues">Сюда добавляются отклонения и предупреждения записи.</param>
    private static void ParseToken(
        JToken item,
        int index,
        Dictionary<string, string> codes,
        Dictionary<string, string> firstCodeByMeaning,
        List<VelumTemplateCodesIssue> issues)
    {
      if (item == null || item.Type != JTokenType.Object)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен #" + index + ": запись не является объектом — пропущен.");
        return;
      }

      JObject token = (JObject)item;
      string code = ReadTrimmedString(token, "code");
      string meaning = ReadTrimmedString(token, "meaning");
      string kindText = ReadTrimmedString(token, "kind");

      if (code.Length == 0 || meaning.Length == 0 || kindText.Length == 0)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен #" + index + (code.Length > 0 ? " («" + code + "»)" : string.Empty)
            + ": обязательные поля code/meaning/kind отсутствуют или пусты — запись пропущена.");
        return;
      }

      if (!KindByName.TryGetValue(kindText, out VelumTemplateTokenKind kind))
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: неизвестное значение kind «" + kindText + "» — запись пропущена.");
        return;
      }

      if (!CodeMask.IsMatch(code))
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: код не соответствует маске [a-z]{2,4} — запись пропущена.");
        return;
      }

      string valueTypeText = ReadTrimmedString(token, "valueType");
      VelumTemplateTokenValueType valueType = VelumTemplateTokenValueType.Unknown;
      if (valueTypeText.Length > 0 && !ValueTypeByName.TryGetValue(valueTypeText, out valueType))
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: неизвестное значение valueType «" + valueTypeText + "» — запись пропущена.");
        return;
      }

      if (kind == VelumTemplateTokenKind.Type && valueType == VelumTemplateTokenValueType.Unknown)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: kind=type требует valueType (dimension/tech/derived) — запись пропущена.");
        return;
      }

      if (kind != VelumTemplateTokenKind.Type && valueType != VelumTemplateTokenValueType.Unknown)
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Токен «" + code + "»: kind=" + kindText + " не допускает valueType — запись пропущена.");
        return;
      }

      if (codes.ContainsKey(code))
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Error,
            "Дубликат кода «" + code + "»: смысл «" + meaning + "» отклонён, "
            + "в справочнике остаётся «" + codes[code] + "».");
        return;
      }

      string firstCode;
      if (firstCodeByMeaning.TryGetValue(meaning, out firstCode))
      {
        AddIssue(issues, VelumTemplateCodesIssueSeverity.Warning,
            "Дубликат смысла «" + meaning + "»: токен «" + code + "» разрешён в код «" + firstCode
            + "», код «" + code + "» недостижим из поиска по смыслу.");
      }
      else
      {
        firstCodeByMeaning[meaning] = code;
      }

      codes[code] = meaning;
    }

    /// <summary>
    /// Читает строковое поле записи справочника; <c>null</c>/пустое/не-строка → пустая строка,
    /// результат без обрамляющих пробелов.
    /// </summary>
    /// <param name="token">Запись справочника.</param>
    /// <param name="field">Имя поля.</param>
    /// <returns>Значение поля или пустая строка.</returns>
    private static string ReadTrimmedString(JObject token, string field)
    {
      JToken value;
      if (!token.TryGetValue(field, out value) || value.Type != JTokenType.String)
        return string.Empty;
      return ((string)value).Trim();
    }

    /// <summary>
    /// Добавляет проблему загрузки в список и (вне тестов) дублирует её в лог ISIDA.
    /// </summary>
    /// <param name="issues">Список проблем (может быть null — тогда только лог).</param>
    /// <param name="severity">Severity записи.</param>
    /// <param name="message">Сообщение проблемы.</param>
    private static void AddIssue(
        List<VelumTemplateCodesIssue> issues,
        VelumTemplateCodesIssueSeverity severity,
        string message)
    {
      if (issues != null)
        issues.Add(new VelumTemplateCodesIssue(severity, message));

#if !VELUM_TESTS
      try
      {
        Logger.Warning("Velum parameter codes: " + message);
      }
      catch
      {
      }
#endif
    }
  }
}