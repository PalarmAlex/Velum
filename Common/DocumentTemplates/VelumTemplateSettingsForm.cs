using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Velum.Configuration;
using Velum.UI;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Форма настроек шаблонов — таблица «Код / Смысл / Примечание»
  /// с данными из JSON-файла в каталоге шаблонов.
  /// </summary>
  internal sealed partial class VelumTemplateSettingsForm : Form
  {
    private readonly string _settingsFile;

    internal VelumTemplateSettingsForm()
    {
      string templatesRoot = VelumAppConfig.TemplatesFolderPath ?? GetDefaultTemplatesPath();
      _settingsFile = Path.Combine(templatesRoot, "parameter-codes.json");

      InitializeComponent();
      VelumFormIcon.Apply(this);
      VelumFormHelp.Bind(this, VelumHelpTopics.TemplateSettings);
      LoadData();
    }

    private static string GetDefaultTemplatesPath()
    {
      string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
      return Path.Combine(programData, "VELUM", "Templates");
    }

    private sealed class CodeEntry
    {
      public string Code { get; set; }
      public string Meaning { get; set; }
      public string Note { get; set; }
    }

    private void LoadData()
    {
      if (!File.Exists(_settingsFile))
      {
        _paramsGrid.Rows.Clear();
        _statusLabel.Text = "Файл настроек не найден";
        return;
      }

      string json = File.ReadAllText(_settingsFile);
      var entries = DeserializeEntries(json);

      _paramsGrid.Rows.Clear();
      foreach (var e in entries)
      {
        _paramsGrid.Rows.Add(e.Code, e.Meaning, e.Note);
      }

      _statusLabel.Text = $"Записей: {_paramsGrid.Rows.Count}";
    }

    private static List<CodeEntry> DeserializeEntries(string json)
    {
      var result = new List<CodeEntry>();
      json = json.Trim();
      if (json.Length < 2)
        return result;

      // Простой парсер JSON-массива без внешних зависимостей
      int i = 0;
      SkipWhitespace(json, ref i);
      if (i >= json.Length || json[i] != '[')
        return result;
      i++; // [

      while (i < json.Length)
      {
        SkipWhitespace(json, ref i);
        if (i >= json.Length)
          break;
        if (json[i] == ']')
          break;
        if (json[i] == ',')
        {
          i++;
          SkipWhitespace(json, ref i);
        }

        var entry = new CodeEntry();
        // Ожидаем { ... }
        if (i >= json.Length || json[i] != '{')
          break;
        i++;

        while (i < json.Length)
        {
          SkipWhitespace(json, ref i);
          if (i >= json.Length || json[i] == '}')
            break;
          if (json[i] == ',')
          {
            i++;
            SkipWhitespace(json, ref i);
          }

          // Ключ
          string key = ReadString(json, ref i);
          SkipWhitespace(json, ref i);
          if (i < json.Length && json[i] == ':')
            i++;
          SkipWhitespace(json, ref i);
          // Значение
          string value = ReadString(json, ref i);

          switch (key)
          {
            case "code": entry.Code = value; break;
            case "meaning": entry.Meaning = value; break;
            case "note": entry.Note = value; break;
          }
        }

        if (i < json.Length && json[i] == '}')
          i++;

        if (entry.Code != null)
          result.Add(entry);
      }

      return result;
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
      i++; // открывающая "
      var sb = new System.Text.StringBuilder();
      while (i < s.Length)
      {
        char c = s[i];
        if (c == '"')
        {
          i++; // закрывающая "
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

    private void _btnClose_Click(object sender, EventArgs e)
    {
      Close();
    }
  }
}
