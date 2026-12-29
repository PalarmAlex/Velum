using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Velum.Configuration;
#if !VELUM_TESTS
using Velum.ReactiveCore.Export;
#endif

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Справочник кодов параметров шаблона: файл <c>parameter-codes.json</c> в каталоге шаблонов
  /// (<c>%ProgramData%\VELUM\Templates\</c> по умолчанию, путь берётся из настройки
  /// <see cref="VelumAppConfig.TemplatesFolderPath"/>).
  /// </summary>
  /// <remarks>
  /// Файл содержит массив объектов вида <c>{ "code": "thk", "meaning": "толщина" }</c>.
  /// Коды образуют первое звено имени параметра по соглашению об именах
  /// (<c>код_сущность[_сущность…]</c>), «смысл» используется как человекочитаемое описание.
  /// Чтение не падает при отсутствии или ошибке разбора — возвращается пустой справочник.
  /// </remarks>
  internal static class VelumTemplateParameterCodes
  {
    /// <summary>Имя файла справочника в каталоге шаблонов.</summary>
    internal const string FileName = "parameter-codes.json";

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
      codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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

      Parse(json, codes);
      return true;
    }

    /// <summary>
    /// Разбирает содержимое JSON-массива <c>[{ "code": …, "meaning": … }, …]</c>.
    /// </summary>
    /// <param name="json">Текст файла справочника.</param>
    /// <param name="codes">Куда складывать пары «код → смысл».</param>
    /// <remarks>
    /// Разбор собственный (без внешних JSON-библиотек): файл плоский, а битый или
    /// недописанный текст не должен ронять форму — разбор просто вернёт что удалось.
    /// </remarks>
    internal static void Parse(string json, Dictionary<string, string> codes)
    {
      if (codes == null)
        return;

      string text = (json ?? string.Empty).Trim();
      if (text.Length == 0)
        return;

      int i = 0;
      SkipWhitespace(text, ref i);
      if (i >= text.Length || text[i] != '[')
        return;
      i++;

      while (i < text.Length)
      {
        SkipWhitespace(text, ref i);
        if (i >= text.Length)
          break;
        if (text[i] == ']')
          break;
        if (text[i] == ',')
        {
          i++;
          SkipWhitespace(text, ref i);
        }

        if (i >= text.Length || text[i] != '{')
          break;
        i++;

        string code = null;
        string meaning = null;

        while (i < text.Length)
        {
          SkipWhitespace(text, ref i);
          if (i >= text.Length || text[i] == '}')
            break;
          if (text[i] == ',')
          {
            i++;
            SkipWhitespace(text, ref i);
          }

          string key = ReadString(text, ref i);
          SkipWhitespace(text, ref i);
          if (i < text.Length && text[i] == ':')
            i++;
          SkipWhitespace(text, ref i);
          string value = ReadString(text, ref i);

          if (string.Equals(key, "code", StringComparison.Ordinal))
            code = value;
          else if (string.Equals(key, "meaning", StringComparison.Ordinal))
            meaning = value;
        }

        if (i < text.Length && text[i] == '}')
          i++;

        if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(meaning))
          codes[code.Trim().ToLowerInvariant()] = meaning.Trim();
      }
    }

    private static void SkipWhitespace(string s, ref int i)
    {
      while (i < s.Length && char.IsWhiteSpace(s[i]))
        i++;
    }

    private static string ReadString(string s, ref int i)
    {
      if (i >= s.Length || s[i] != '"')
        return string.Empty;
      i++;

      var sb = new StringBuilder();
      while (i < s.Length)
      {
        char c = s[i];
        if (c == '"')
        {
          i++;
          return sb.ToString();
        }

        if (c == '\\' && i + 1 < s.Length)
        {
          i++;
          c = s[i];
          switch (c)
          {
            case '"': sb.Append('"'); break;
            case '\\': sb.Append('\\'); break;
            case '/': sb.Append('/'); break;
            case 'n': sb.Append('\n'); break;
            case 't': sb.Append('\t'); break;
            case 'r': sb.Append('\r'); break;
            default: sb.Append(c); break;
          }
        }
        else
        {
          sb.Append(c);
        }

        i++;
      }

      return sb.ToString();
    }
  }
}