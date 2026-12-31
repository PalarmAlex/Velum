using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Репозиторий справочника токенов кодов параметров шаблона: загружает
  /// <c>parameter-codes.json</c> один раз за сессию, строит индексы <c>byCode</c>/<c>byKind</c>/<c>byMeaning</c>
  /// и хранит блок <c>conventions</c> целиком. Публичный API (<see cref="GetByKind"/>, <see cref="GetByCode"/>,
  /// <see cref="TryResolveMeaning"/>, <see cref="GetConventions"/>, <see cref="GetLoadIssues"/>) — общий
  /// для формы имён параметров и парсёра имён.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Загрузка выполняется при первом обращении и кэшируется до конца сессии (file-watcher нет:
  /// замена файла на диске подхватится только после перезапуска SolidWorks). Проблемы загрузки
  /// (отклонённые записи, коллизии) собираются в <see cref="GetLoadIssues"/> и не блокируют
  /// работу с загруженной частью справочника.
  /// </para>
  /// <para>
  /// Индекс <c>byMeaning</c> «смысл → код» строится по первому вхождению смысла: при коллизии
  /// смыслов второй код недостижим из поиска по смыслу (в <see cref="GetLoadIssues"/> — warning).
  /// </para>
  /// </remarks>
  internal sealed class VelumTemplateTokenRepository
  {
    /// <summary>Токены в порядке загрузки: индекс == порядок в массиве <c>tokens</c> справочника.</summary>
    private readonly List<VelumTemplateToken> _tokens = new List<VelumTemplateToken>();

    /// <summary>Индекс «код → токен» (код в нижнем регистре; дубликаты отклоняются парсером).</summary>
    private readonly Dictionary<string, VelumTemplateToken> _byCode =
        new Dictionary<string, VelumTemplateToken>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Индекс «kind → список токенов» (основной источник для слотов формы).</summary>
    private readonly Dictionary<VelumTemplateTokenKind, List<VelumTemplateToken>> _byKind =
        new Dictionary<VelumTemplateTokenKind, List<VelumTemplateToken>>();

    /// <summary>Индекс «смысл → код» (первое вхождение смысла; коллизии — warning при загрузке).</summary>
    private readonly Dictionary<string, string> _byMeaning =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Блок конвенций справочника целиком (читается как есть, без зашитых правил).</summary>
    private JObject _conventions = new JObject();

    /// <summary>Версия справочника из поля <c>version</c> (пустая строка, если поля нет).</summary>
    private string _version = string.Empty;

    /// <summary>Признак успешной загрузки файла и разбора JSON.</summary>
    private bool _loaded;

    /// <summary>Проблемы загрузки (отклонённые записи, нарушения инвариантов, коллизии).</summary>
    private readonly List<VelumTemplateCodesIssue> _issues = new List<VelumTemplateCodesIssue>();

    /// <summary>
    /// Загружает и разбирает справочник: пары «код → смысл» + полный разбор токенов
    /// (kind/valueType) из того же файла. Повторные вызовы перечитывают состояние;
    /// сессионный кэш обеспечивает вызывающий код (<see cref="VelumTemplateTokenCatalog"/>).
    /// </summary>
    /// <returns>true — файл прочитан и JSON разобран (даже если валидных токенов нет).</returns>
    internal bool Load()
    {
      _tokens.Clear();
      _byCode.Clear();
      _byKind.Clear();
      _byMeaning.Clear();
      _conventions = new JObject();
      _version = string.Empty;
      _issues.Clear();
      _loaded = false;

      Dictionary<string, string> codes;
      List<VelumTemplateCodesIssue> issues;
      if (!VelumTemplateParameterCodes.TryLoad(out codes, out issues))
      {
        _issues.Add(new VelumTemplateCodesIssue(
            VelumTemplateCodesIssueSeverity.Error,
            "Справочник не загружен: файл недоступен или пуст ("
            + VelumTemplateParameterCodes.GetFilePath() + ")."));
        return false;
      }

      _issues.AddRange(issues);

      string json = VelumTemplateParameterCodes.ReadJsonForParse();
      if (json == null)
        return false;

      _version = VelumTemplateParameterCodes.ReadVersion(json);
      _conventions = VelumTemplateParameterCodes.ReadConventions(json);

      var tokens = new List<VelumTemplateToken>();
      if (!VelumTemplateParameterCodes.ParseTokens(json, tokens, _issues))
        return false;

      BuildIndexes(codes, tokens);
      _loaded = true;
      return true;
    }

    /// <summary>
    /// Строит индексы по разобранному справочнику: пары «код → смысл» (для <c>byCode</c>/<c>byMeaning</c>)
    /// и токены с <c>kind</c> (для <c>byKind</c>).
    /// </summary>
    /// <param name="codes">Пары «код → смысл» из разбора.</param>
    /// <param name="tokens">Токены с заполненными <c>kind</c>/<c>valueType</c> из разбора.</param>
    private void BuildIndexes(
        Dictionary<string, string> codes,
        List<VelumTemplateToken> tokens)
    {
      var tokenByCode = new Dictionary<string, VelumTemplateToken>(StringComparer.OrdinalIgnoreCase);
      foreach (VelumTemplateToken token in tokens)
      {
        _tokens.Add(token);
        tokenByCode[token.Code] = token;

        List<VelumTemplateToken> list;
        if (!_byKind.TryGetValue(token.Kind, out list))
        {
          list = new List<VelumTemplateToken>();
          _byKind[token.Kind] = list;
        }

        list.Add(token);
      }

      foreach (KeyValuePair<string, string> pair in codes)
      {
        string code = pair.Key;
        string meaning = (pair.Value ?? string.Empty).Trim();

        VelumTemplateToken token;
        if (!tokenByCode.TryGetValue(code, out token))
        {
          token = new VelumTemplateToken { Code = code, Meaning = meaning };
          _tokens.Add(token);
          tokenByCode[code] = token;
        }
        else if (string.IsNullOrEmpty(token.Meaning))
        {
          token.Meaning = meaning;
        }

        _byCode[code] = token;

        string firstCode;
        if (!_byMeaning.TryGetValue(meaning, out firstCode))
          _byMeaning[meaning] = code;
      }
    }

    /// <summary>Признак успешной загрузки справочника.</summary>
    internal bool IsLoaded => _loaded;

    /// <summary>
    /// Наполняет репозиторий готовыми токенами без чтения файла (тестовый путь:
    /// индексы строятся из переданного списка, <see cref="IsLoaded"/> становится true).
    /// </summary>
    /// <param name="tokens">Токены справочника (копируются во внутренние индексы).</param>
    internal void SeedForTests(List<VelumTemplateToken> tokens)
    {
      if (tokens == null)
        return;

      _tokens.Clear();
      _byCode.Clear();
      _byKind.Clear();
      _byMeaning.Clear();
      _issues.Clear();

      foreach (VelumTemplateToken token in tokens)
      {
        if (token == null || string.IsNullOrEmpty(token.Code))
          continue;

        _tokens.Add(token);
        _byCode[token.Code] = token;

        List<VelumTemplateToken> list;
        if (!_byKind.TryGetValue(token.Kind, out list))
        {
          list = new List<VelumTemplateToken>();
          _byKind[token.Kind] = list;
        }

        list.Add(token);

        string meaning = (token.Meaning ?? string.Empty).Trim();
        if (meaning.Length > 0 && !_byMeaning.ContainsKey(meaning))
          _byMeaning[meaning] = token.Code;
      }

      _loaded = true;
    }

    /// <summary>Версия справочника из поля <c>version</c>.</summary>
    internal string Version => _version;

    /// <summary>
    /// Список токенов указанного <c>kind</c> (основной источник для слотов формы).
    /// </summary>
    /// <param name="kind">Роль токена в имени.</param>
    /// <returns>Список токенов (пустой, если токенов с таким <c>kind</c> нет).</returns>
    internal List<VelumTemplateToken> GetByKind(VelumTemplateTokenKind kind)
    {
      List<VelumTemplateToken> list;
      if (_byKind.TryGetValue(kind, out list))
        return list;
      return new List<VelumTemplateToken>();
    }

    /// <summary>
    /// Токен по коду (сравнение без учёта регистра).
    /// </summary>
    /// <param name="code">Код токена.</param>
    /// <returns>Токен или null, если код не найден.</returns>
    internal VelumTemplateToken GetByCode(string code)
    {
      string key = (code ?? string.Empty).Trim();
      VelumTemplateToken token;
      return key.Length > 0 && _byCode.TryGetValue(key, out token) ? token : null;
    }

    /// <summary>
    /// Попытка разобрать смысл в код: при коллизии смыслов возвращает код первой записи.
    /// </summary>
    /// <param name="meaning">Смысл токена.</param>
    /// <param name="code">Код токена (null, если смысл не найден).</param>
    /// <returns>true — смысл найден.</returns>
    internal bool TryResolveMeaning(string meaning, out string code)
    {
      string key = (meaning ?? string.Empty).Trim();
      code = null;
      return key.Length > 0 && _byMeaning.TryGetValue(key, out code);
    }

    /// <summary>
    /// Блок конвенций справочника целиком (<c>nameFormat</c>, <c>delimiter</c>, <c>parseRule</c>,
    /// <c>unitPolicy</c>, <c>derivedPolicy</c>, <c>duplicateMeaningPolicy</c>, <c>indexSuffixes</c>).
    /// </summary>
    /// <returns>Объект конвенций (пустой, если справочник не загружен или блока нет).</returns>
    internal JObject GetConventions()
    {
      return _conventions ?? new JObject();
    }

    /// <summary>Разделитель частей имени из <c>conventions.delimiter</c> (по умолчанию <c>_</c>).</summary>
    internal string GetDelimiter()
    {
      JToken token = GetConventions()["delimiter"];
      string value = token != null && token.Type == JTokenType.String ? ((string)token).Trim() : string.Empty;
      return value.Length > 0 ? value : "_";
    }

    /// <summary>
    /// Устанавливает блок конвенций (тестовый путь: <c>delimiter</c>/<c>indexSuffixes</c>
    /// без чтения файла).
    /// </summary>
    /// <param name="conventions">Объект конвенций.</param>
    internal void SetConventionsForTests(JObject conventions)
    {
      _conventions = conventions ?? new JObject();
    }

    /// <summary>
    /// Whitelisted индексные суффиксы из <c>conventions.indexSuffixes</c> (<c>a</c>, <c>b</c>, <c>x</c>, <c>y</c>, <c>u</c>, <c>d</c>).
    /// Последний сегмент имени с таким суффиксом — индексный, а не токен справочника.
    /// </summary>
    /// <returns>Список суффиксов (пустой, если блок отсутствует).</returns>
    internal List<string> GetIndexSuffixes()
    {
      var result = new List<string>();
      JToken token = GetConventions()["indexSuffixes"];
      JArray array = token as JArray;
      if (array == null)
        return result;

      foreach (JToken item in array)
      {
        string value = item != null && item.Type == JTokenType.String ? ((string)item).Trim() : string.Empty;
        if (value.Length > 0)
          result.Add(value);
      }

      return result;
    }

    /// <summary>Список проблем загрузки справочника (не блокируют работу).</summary>
    internal List<VelumTemplateCodesIssue> GetLoadIssues()
    {
      return _issues;
    }

    /// <summary>Все токены справочника в порядке загрузки.</summary>
    internal List<VelumTemplateToken> GetAllTokens()
    {
      return _tokens;
    }

    /// <summary>
    /// Разбивка числа загруженных токенов по <c>kind</c> (для диагностики пустых списков:
    /// «загружено 27 токенов: type=21, entity=3, qualifier=4»).
    /// </summary>
    /// <returns>Словарь «kind → число токенов».</returns>
    internal Dictionary<VelumTemplateTokenKind, int> GetKindBreakdown()
    {
      var result = new Dictionary<VelumTemplateTokenKind, int>();
      foreach (VelumTemplateToken token in _tokens)
      {
        int count;
        result.TryGetValue(token.Kind, out count);
        result[token.Kind] = count + 1;
      }

      return result;
    }
  }
}