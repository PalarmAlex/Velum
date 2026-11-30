using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Velum.Configuration;
using Velum.ReactiveCore.Export;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Загрузчик каталога шаблонов документов из JSON-файла
  /// (<c>%ProgramData%\VELUM\Templates\document-templates.json</c>).
  /// </summary>
  /// <remarks>
  /// Тонкий фасад над <see cref="VelumDocumentTemplateStore"/>: нужен handler'ам рецептов,
  /// которым не интересно дерево каталогов. Проверки путей выполняются через
  /// <see cref="VelumPathExists"/> — форма и handler'ы работают в UI-потоке SolidWorks,
  /// где прямой <c>File.Exists</c> на недоступном сетевом каталоге вешает интерфейс.
  /// </remarks>
  internal static class VelumDocumentTemplateCatalogLoader
  {
    /// <summary>
    /// Загружает записи шаблонов из настроек Velum.
    /// Пустой список при отсутствии файла или ошибке чтения.
    /// </summary>
    internal static IList<VelumDocumentTemplateEntry> Load()
    {
      return VelumDocumentTemplateStore.LoadTemplatesOnly();
    }

    /// <summary>
    /// Ищет шаблон по идентификатору. Возвращает <c>null</c>, если не найден.
    /// </summary>
    internal static VelumDocumentTemplateEntry FindById(string templateId)
    {
      string trimmed = (templateId ?? string.Empty).Trim();
      if (trimmed.Length == 0)
        return null;

      return Load().FirstOrDefault(
          t => string.Equals(t.TemplateIdTrimmed, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Полный путь к файлу шаблона на диске (или пустая строка, если файла нет).
    /// </summary>
    internal static string ResolveTemplateFilePath(VelumDocumentTemplateEntry entry)
    {
      string path;
      string error;
      return TryResolveTemplateFilePath(entry, out path, out error) ? path : string.Empty;
    }

    /// <summary>
    /// Разрешает путь к файлу шаблона и возвращает причину отказа
    /// (не задан каталог шаблонов, не задан <c>templateFile</c>, файл отсутствует).
    /// </summary>
    /// <param name="entry">Запись каталога шаблонов.</param>
    /// <param name="path">Полный путь к существующему файлу шаблона.</param>
    /// <param name="error">Понятное пользователю сообщение об отказе.</param>
    /// <returns>true — файл найден.</returns>
    internal static bool TryResolveTemplateFilePath(
        VelumDocumentTemplateEntry entry,
        out string path,
        out string error)
    {
      path = string.Empty;
      error = null;

      if (entry == null)
      {
        error = "Шаблон не выбран.";
        return false;
      }

      string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
      if (root.Length == 0)
      {
        error = "Не задан каталог шаблонов (настройка TemplatesFolderPath).";
        return false;
      }

      if (!VelumPathExists.DirectoryExists(root))
      {
        error = "Каталог шаблонов недоступен:" + System.Environment.NewLine + root;
        return false;
      }

      if (string.IsNullOrWhiteSpace(entry.TemplateFile))
      {
        error = "У шаблона «" + entry.DisplayNameTrimmed + "» (" + entry.TemplateIdTrimmed +
                ") не задан файл шаблона (templateFile).";
        return false;
      }

      string full;
      try
      {
        full = Path.GetFullPath(Path.Combine(root, entry.TemplateFile.Trim()));
      }
      catch (Exception ex)
      {
        error = "Некорректный путь файла шаблона «" + entry.TemplateFile + "»: " + ex.Message;
        return false;
      }

      if (!VelumPathExists.FileExists(full))
      {
        error = "Файл шаблона не найден:" + System.Environment.NewLine + full;
        return false;
      }

      path = full;
      return true;
    }

    /// <summary>
    /// Проверяет наличие каталога шаблонов и файла описания.
    /// </summary>
    /// <param name="error">Сообщение, если каталог или файл описания недоступны.</param>
    /// <returns>true — каталог и <c>document-templates.json</c> на месте.</returns>
    internal static bool TryCheckCatalogAvailability(out string error)
    {
      error = null;
      string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
      if (root.Length == 0)
      {
        error = "Не задан каталог шаблонов (настройка TemplatesFolderPath).";
        return false;
      }

      if (!VelumPathExists.DirectoryExists(root))
      {
        error = "Каталог шаблонов недоступен:" + System.Environment.NewLine + root;
        return false;
      }

      string catalogPath = VelumDocumentTemplateStore.CatalogFilePath;
      if (string.IsNullOrEmpty(catalogPath) || !VelumPathExists.FileExists(catalogPath))
      {
        error = "Не найден файл каталога шаблонов:" + System.Environment.NewLine +
                (string.IsNullOrEmpty(catalogPath) ? root : catalogPath);
        return false;
      }

      return true;
    }
  }
}