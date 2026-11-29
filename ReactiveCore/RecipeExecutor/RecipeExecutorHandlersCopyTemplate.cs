using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.Configuration;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Handler copy_template — копирование шаблона детали из каталога
  /// <c>TemplatesPartsFolderPath</c> и открытие его как нового документа SolidWorks.
  /// </summary>
  internal static class RecipeExecutorHandlersCopyTemplate
  {
    /// <summary>Идентификатор handler'а copy_template.</summary>
    public const string CopyTemplateHandlerId = "copy_template";

    /// <summary>
    /// Копирует файл шаблона <c>*.sldprt</c> из каталога шаблонов в целевую папку,
    /// открывает его как новую деталь и активирует.
    /// </summary>
    /// <param name="index">Индекс шага рецепта.</param>
    /// <param name="parameters">Аргументы шага: template_id, target_dir (опц.), name (опц.).</param>
    /// <param name="modelDoc">Текущий активный документ (используется для target_dir, если не задан).</param>
    /// <param name="sw">COM-объект SolidWorks.</param>
    /// <param name="templateContext">Контекст шаблонов (не используется).</param>
    /// <param name="result">Результат шага.</param>
    /// <returns>true — шаг выполнен успешно.</returns>
    public static bool TryExecuteCopyTemplate(
        int index,
        IReadOnlyDictionary<string, string> parameters,
        ModelDoc2 modelDoc,
        SldWorks sw,
        IReadOnlyDictionary<string, string> templateContext,
        out RecipeStepExecutionResult result)
    {
      result = null;

      // 1. Читаем template_id
      string templateId = RecipeArgsParser.Get(parameters, "template_id");
      if (string.IsNullOrWhiteSpace(templateId))
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "missing_template_id");
        return false;
      }

      // 2. Определяем путь к шаблону
      string templatesDir = VelumAppConfig.TemplatesPartsFolderPath;
      if (string.IsNullOrWhiteSpace(templatesDir) || !Directory.Exists(templatesDir))
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "templates_dir_not_found");
        Logger.Warning("Velum copy_template: TemplatesPartsFolderPath не существует — " + templatesDir);
        return false;
      }

      string templatePath = Path.Combine(templatesDir, templateId + ".sldprt");
      if (!File.Exists(templatePath))
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "template_not_found:" + templateId);
        Logger.Warning("Velum copy_template: шаблон не найден — " + templatePath);
        return false;
      }

      // 3. Определяем целевую папку
      string targetDir = RecipeArgsParser.Get(parameters, "target_dir");
      if (string.IsNullOrWhiteSpace(targetDir))
      {
        if (modelDoc != null)
        {
          string docPath = modelDoc.GetPathName();
          if (!string.IsNullOrEmpty(docPath))
            targetDir = Path.GetDirectoryName(docPath);
        }
      }

      if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "target_dir_not_found");
        Logger.Warning("Velum copy_template: целевая папка не найдена");
        return false;
      }

      // 4. Определяем имя файла
      string fileName = RecipeArgsParser.Get(parameters, "name");
      if (string.IsNullOrWhiteSpace(fileName))
      {
        fileName = GenerateUniqueFileName(templateId, targetDir);
      }

      // Убеждаемся, что имя содержит расширение
      if (!fileName.EndsWith(".sldprt", StringComparison.OrdinalIgnoreCase))
        fileName += ".sldprt";

      string targetPath = Path.Combine(targetDir, fileName);

      // 5. Копируем файл
      try
      {
        File.Copy(templatePath, targetPath, overwrite: true);
      }
      catch (Exception ex)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "copy_failed");
        Logger.Error("Velum copy_template: не удалось скопировать " + templatePath + " -> " + targetPath + " — " + ex.Message);
        return false;
      }

      // 6. Открываем файл в SolidWorks
      int errors = 0;
      int warnings = 0;
      ModelDoc2 openedDoc = sw.OpenDoc6(
          targetPath,
          (int)swDocumentTypes_e.swDocPART,
          0,
          string.Empty,
          ref errors,
          ref warnings);

      if (openedDoc == null)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "open_failed");
        Logger.Error("Velum copy_template: sw.OpenDoc6 вернул null, errors=" + errors + " warnings=" + warnings);
        return false;
      }

      // 7. Активируем документ
      string docName = openedDoc.GetTitle();
      int activateErrors = 0;
      sw.ActivateDoc3(docName, true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activateErrors);

      result = new RecipeStepExecutionResult(
          index,
          "invoke",
          true,
          false,
          "copied " + targetPath);

      Logger.Info("Velum copy_template OK template=" + templateId + " target=" + targetPath);
      return true;
    }

    /// <summary>
    /// Генерирует уникальное имя файла шаблона в целевой папке.
    /// Если имя занято, добавляет суффикс _1, _2, …
    /// </summary>
    private static string GenerateUniqueFileName(string templateId, string targetDir)
    {
      StringBuilder sb = new StringBuilder(templateId.Length + 20);
      sb.Append(templateId);
      sb.Append('_');
      sb.Append(DateTime.UtcNow.ToString("yyyyMMdd_HHmmss"));

      string baseName = sb.ToString();
      string candidate = Path.Combine(targetDir, baseName + ".sldprt");

      int counter = 0;
      while (File.Exists(candidate))
      {
        counter++;
        candidate = Path.Combine(targetDir, baseName + "_" + counter + ".sldprt");
      }

      return Path.GetFileName(candidate);
    }
  }
}
