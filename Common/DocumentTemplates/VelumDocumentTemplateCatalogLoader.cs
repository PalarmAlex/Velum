using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Velum.Configuration;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Загрузчик каталога шаблонов документов из JSON-файла
  /// (<c>%ProgramData%\VELUM\Templates\document-templates.json</c>).
  /// </summary>
  public static class VelumDocumentTemplateCatalogLoader
  {
    private const string CatalogFileName = "document-templates.json";

    /// <summary>
    /// Загружает каталог шаблонов из настроек Velum.
    /// Пустой список при отсутствии файла или ошибке чтения.
    /// </summary>
    public static IList<VelumDocumentTemplateEntry> Load()
    {
      try
      {
        string catalogPath = ResolveCatalogPath();
        if (string.IsNullOrWhiteSpace(catalogPath) || !File.Exists(catalogPath))
          return new List<VelumDocumentTemplateEntry>();

        string json = File.ReadAllText(catalogPath);
        var dto = JsonConvert.DeserializeObject<CatalogDto>(json);
        if (dto?.templates == null)
          return new List<VelumDocumentTemplateEntry>();

        return dto.templates
            .Where(t => !string.IsNullOrWhiteSpace(t.templateId))
            .Select(MapToEntry)
            .ToList();
      }
      catch
      {
        return new List<VelumDocumentTemplateEntry>();
      }
    }

    /// <summary>
    /// Ищет шаблон по идентификатору. Возвращает <c>null</c>, если не найден.
    /// </summary>
    public static VelumDocumentTemplateEntry FindById(string templateId)
    {
      if (string.IsNullOrWhiteSpace(templateId))
        return null;

      string trimmed = templateId.Trim();
      return Load().FirstOrDefault(
          t => string.Equals(t.TemplateIdTrimmed, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Полный путь к файлу шаблона на диске (или пустая строка).</summary>
    public static string ResolveTemplateFilePath(VelumDocumentTemplateEntry entry)
    {
      if (entry == null || string.IsNullOrWhiteSpace(entry.TemplateFile))
        return string.Empty;

      string root = VelumAppConfig.TemplatesFolderPath ?? string.Empty;
      try
      {
        string full = Path.GetFullPath(Path.Combine(root, entry.TemplateFile));
        return File.Exists(full) ? full : string.Empty;
      }
      catch
      {
        return string.Empty;
      }
    }

    private static string ResolveCatalogPath()
    {
      string root = VelumAppConfig.TemplatesFolderPath;
      if (string.IsNullOrWhiteSpace(root))
        return string.Empty;
      return Path.Combine(root, CatalogFileName);
    }

    private static VelumDocumentTemplateEntry MapToEntry(TemplateDto dto)
    {
      var entry = new VelumDocumentTemplateEntry
      {
        TemplateId = dto.templateId ?? string.Empty,
        DisplayName = dto.displayName ?? string.Empty,
        Description = dto.description ?? string.Empty,
        DocumentType = ParseDocType(dto.documentType),
        TemplateFile = dto.templateFile ?? string.Empty
      };

      if (dto.parameters != null)
      {
        foreach (ParamDto p in dto.parameters)
        {
          if (string.IsNullOrWhiteSpace(p.name))
            continue;
          entry.Parameters.Add(new VelumTemplateParameter(p.name, p.type, p.defaultValue));
        }
      }

      return entry;
    }

    private static VelumTemplateDocumentType ParseDocType(string value)
    {
      if (string.IsNullOrWhiteSpace(value))
        return VelumTemplateDocumentType.Unknown;

      string v = value.Trim().ToLowerInvariant();
      if (v == "part") return VelumTemplateDocumentType.Part;
      if (v == "assembly") return VelumTemplateDocumentType.Assembly;
      if (v == "drawing") return VelumTemplateDocumentType.Drawing;
      return VelumTemplateDocumentType.Unknown;
    }

    // ── DTO ────────────────────────────────────────────────────────────────

    private sealed class CatalogDto
    {
      [JsonProperty("schemaVersion")]
      public string schemaVersion = string.Empty;

      [JsonProperty("templates")]
      public List<TemplateDto> templates = new List<TemplateDto>();
    }

    private sealed class TemplateDto
    {
      [JsonProperty("templateId")]
      public string templateId = string.Empty;

      [JsonProperty("displayName")]
      public string displayName = string.Empty;

      [JsonProperty("description")]
      public string description = string.Empty;

      [JsonProperty("documentType")]
      public string documentType = string.Empty;

      [JsonProperty("templateFile")]
      public string templateFile = string.Empty;

      [JsonProperty("parameters")]
      public List<ParamDto> parameters = new List<ParamDto>();
    }

    private sealed class ParamDto
    {
      [JsonProperty("name")]
      public string name = string.Empty;

      [JsonProperty("type")]
      public string type = string.Empty;

      [JsonProperty("defaultValue")]
      public string defaultValue = string.Empty;
    }
  }
}
