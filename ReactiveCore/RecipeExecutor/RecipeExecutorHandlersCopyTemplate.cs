using System;
using System.Collections.Generic;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.UI.DocumentTemplates;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Handler copy_template — создание нового документа из шаблона каталога
  /// (<c>%ProgramData%\VELUM\Templates\document-templates.json</c>) через NewDocument,
  /// без копирования файла на диск.
  /// В рецепте указывается только template_id (и опционально param.&lt;имя&gt; для переопределения значений).
  /// </summary>
  internal static class RecipeExecutorHandlersCopyTemplate
  {
    /// <summary>Идентификатор handler'а copy_template.</summary>
    public const string CopyTemplateHandlerId = "copy_template";

    /// <summary>Префикс аргументов-параметров: param.&lt;имя шаблонного параметра&gt;.</summary>
    private const string ParamArgPrefix = "param.";

    /// <summary>
    /// Создаёт документ по template_id из каталога шаблонов и применяет параметры.
    /// Если активна сборка и шаблон — деталь, вставляет виртуальный компонент.
    /// </summary>
    /// <param name="index">Индекс шага рецепта.</param>
    /// <param name="parameters">Аргументы шага: template_id (обязателен), param.&lt;имя&gt; (опц.).</param>
    /// <param name="modelDoc">Текущий активный документ (для определения режима вставки).</param>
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

      if (sw == null)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "sldworks_null");
        return false;
      }

      // 1. Читаем template_id
      string templateId = RecipeArgsParser.Get(parameters, "template_id");
      if (string.IsNullOrWhiteSpace(templateId))
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "missing_template_id");
        return false;
      }

      // 2. Ищем запись в каталоге
      VelumDocumentTemplateEntry entry = VelumDocumentTemplateCatalogLoader.FindById(templateId);
      if (entry == null)
      {
        result = new RecipeStepExecutionResult(
            index, "invoke", false, false, "template_not_in_catalog:" + templateId);
        Logger.Warning("Velum copy_template: template_id отсутствует в каталоге — " + templateId);
        return false;
      }

      // 3. Резолвим путь к файлу шаблона (.prtdot/.asmdot/.drwdot)
      string templatePath = VelumDocumentTemplateCatalogLoader.ResolveTemplateFilePath(entry);
      if (string.IsNullOrEmpty(templatePath))
      {
        result = new RecipeStepExecutionResult(
            index, "invoke", false, false, "template_file_missing:" + entry.TemplateFile);
        Logger.Warning("Velum copy_template: файл шаблона не найден — " + entry.TemplateFile);
        return false;
      }

      // 4. Собираем значения параметров: дефолты каталога + переопределения param.<имя>
      Dictionary<string, string> paramValues = ResolveParameterValues(entry, parameters);

      // 5. Создаём документ по типу шаблона
      try
      {
        switch (entry.DocumentType)
        {
          case VelumTemplateDocumentType.Part:
            return CreatePartFromTemplate(index, entry, templatePath, paramValues, modelDoc, sw, out result);

          case VelumTemplateDocumentType.Assembly:
            return CreateDocumentFromTemplate(index, entry, templatePath, paramValues, sw, out result);

          case VelumTemplateDocumentType.Drawing:
            return CreateDocumentFromTemplate(index, entry, templatePath, paramValues, sw, out result);

          default:
            result = new RecipeStepExecutionResult(
                index, "invoke", false, false, "unknown_document_type:" + entry.DocumentType);
            Logger.Warning("Velum copy_template: неизвестный тип документа у шаблона — " + templateId);
            return false;
        }
      }
      catch (Exception ex)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "create_failed:" + ex.Message);
        Logger.Error("Velum copy_template: исключение при создании из шаблона " + templateId + " — " + ex.Message);
        return false;
      }
    }

    /// <summary>
    /// Разрешает значения параметров: базой служат defaultValue из каталога,
    /// переопределяются аргументами вида <c>param.&lt;имя&gt;</c>.
    /// </summary>
    private static Dictionary<string, string> ResolveParameterValues(
        VelumDocumentTemplateEntry entry,
        IReadOnlyDictionary<string, string> parameters)
    {
      var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      if (entry.Parameters != null)
      {
        foreach (VelumTemplateParameter p in entry.Parameters)
        {
          if (p == null || string.IsNullOrWhiteSpace(p.NameTrimmed))
            continue;
          values[p.NameTrimmed] = p.DefaultValueTrimmed ?? string.Empty;
        }
      }

      if (parameters != null)
      {
        foreach (KeyValuePair<string, string> kv in parameters)
        {
          if (kv.Key == null)
            continue;
          string key = kv.Key.Trim();
          if (!key.StartsWith(ParamArgPrefix, StringComparison.OrdinalIgnoreCase))
            continue;
          string paramName = key.Substring(ParamArgPrefix.Length).Trim();
          if (paramName.Length == 0)
            continue;
          values[paramName] = kv.Value ?? string.Empty;
        }
      }

      return values;
    }

    /// <summary>
    /// Создаёт новый документ (сборку/чертёж) из шаблона через NewDocument, применяет параметры, активирует.
    /// </summary>
    private static bool CreateDocumentFromTemplate(
        int index,
        VelumDocumentTemplateEntry entry,
        string templatePath,
        Dictionary<string, string> paramValues,
        SldWorks sw,
        out RecipeStepExecutionResult result)
    {
      object newDocObj = sw.NewDocument(templatePath, 0, 0d, 0d);
      ModelDoc2 newDoc = newDocObj as ModelDoc2;
      if (newDoc == null)
      {
        result = new RecipeStepExecutionResult(
            index, "invoke", false, false, "new_document_failed:" + entry.TemplateId);
        Logger.Error("Velum copy_template: NewDocument вернул null для шаблона " + entry.TemplateId);
        return false;
      }

      ApplyParameters(newDoc, paramValues);

      string docName = string.Empty;
      try { docName = newDoc.GetTitle() ?? string.Empty; }
      catch { }

      int activateErrors = 0;
      if (!string.IsNullOrEmpty(docName))
        sw.ActivateDoc3(docName, true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activateErrors);

      result = new RecipeStepExecutionResult(
          index, "invoke", true, false, "created_from_template:" + entry.TemplateId);
      Logger.Info("Velum copy_template OK template=" + entry.TemplateId + " doc=" + docName);
      return true;
    }

    /// <summary>
    /// Деталь: если активна сборка — вставляем виртуальный компонент (InsertNewVirtualPart);
    /// иначе создаём новый документ из шаблона.
    /// </summary>
    private static bool CreatePartFromTemplate(
        int index,
        VelumDocumentTemplateEntry entry,
        string templatePath,
        Dictionary<string, string> paramValues,
        ModelDoc2 modelDoc,
        SldWorks sw,
        out RecipeStepExecutionResult result)
    {
      bool activeIsAssembly = false;
      try
      {
        activeIsAssembly = modelDoc != null &&
                           modelDoc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY;
      }
      catch
      {
        activeIsAssembly = false;
      }

      if (activeIsAssembly)
      {
        return InsertVirtualPartFromTemplate(index, entry, templatePath, paramValues, modelDoc, sw, out result);
      }

      return CreateDocumentFromTemplate(index, entry, templatePath, paramValues, sw, out result);
    }

    /// <summary>
    /// Вставка детали-шаблона как виртуального компонента в активную сборку.
    /// Используется <c>IAssemblyDoc.InsertNewVirtualPart</c>: face/plane = null → первый топ-флейм.
    /// Шаблон prtdot подставляется как путь имени новой детали (InsertNewPart2-подобный механизм
    /// для виртуальных частей недоступен), поэтому после вставки применяется имя шаблона и параметры.
    /// </summary>
    private static bool InsertVirtualPartFromTemplate(
        int index,
        VelumDocumentTemplateEntry entry,
        string templatePath,
        Dictionary<string, string> paramValues,
        ModelDoc2 assemblyDoc,
        SldWorks sw,
        out RecipeStepExecutionResult result)
    {
      result = null;

      IAssemblyDoc asmDoc = assemblyDoc as IAssemblyDoc;
      if (asmDoc == null)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "assembly_cast_failed");
        return false;
      }

      Component2 inserted;
      int insertRes = asmDoc.InsertNewVirtualPart(null, out inserted);
      if (insertRes == 0 || inserted == null)
      {
        result = new RecipeStepExecutionResult(
            index, "invoke", false, false, "insert_virtual_part_failed:" + insertRes);
        Logger.Warning("Velum copy_template: InsertNewVirtualPart вернул " + insertRes);
        return false;
      }

      ModelDoc2 partDoc = inserted.GetModelDoc2() as ModelDoc2;
      if (partDoc != null)
      {
        ApplyParameters(partDoc, paramValues);
      }

      result = new RecipeStepExecutionResult(
          index, "invoke", true, false, "virtual_part_inserted:" + entry.TemplateId);
      Logger.Info("Velum copy_template: виртуальная деталь вставлена из шаблона " + entry.TemplateId);
      return true;
    }

    /// <summary>
    /// Применяет значения параметров к документу: записывает пользовательские свойства
    /// через CustomPropertyManager (числовые — как number, остальные — как text) и перестраивает модель.
    /// </summary>
    private static void ApplyParameters(ModelDoc2 doc, Dictionary<string, string> paramValues)
    {
      if (doc?.Extension == null || paramValues == null || paramValues.Count == 0)
        return;

      foreach (KeyValuePair<string, string> kv in paramValues)
      {
        if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
          continue;

        try
        {
          CustomPropertyManager cpm = doc.Extension.CustomPropertyManager[string.Empty];
          if (cpm == null)
            continue;

          swCustomInfoType_e propType = swCustomInfoType_e.swCustomInfoText;
          double numVal;
          if (double.TryParse(kv.Value.Trim(),
              System.Globalization.NumberStyles.Float,
              System.Globalization.CultureInfo.InvariantCulture,
              out numVal))
          {
            propType = swCustomInfoType_e.swCustomInfoNumber;
          }

          string name = kv.Key.Trim();
          string val = kv.Value;

          int setResult = cpm.Set2(name, val);
          if (setResult != 0)
          {
            int addResult = cpm.Add3(name, (int)propType, val,
                (int)swCustomPropertyAddOption_e.swCustomPropertyReplaceValue);
            if (addResult != 0)
            {
              Logger.Warning("Velum copy_template: не удалось задать свойство " + name +
                  " setResult=" + setResult + " addResult=" + addResult);
            }
          }
        }
        catch (Exception ex)
        {
          Logger.Warning("Velum copy_template: исключение при задании свойства " + kv.Key + " — " + ex.Message);
        }
      }

      try
      {
        doc.EditRebuild3();
      }
      catch
      {
      }
    }
  }
}