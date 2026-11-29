using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.UI.DocumentTemplates;
using Xarial.XCad.SolidWorks;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Host для открытия формы выбора шаблона и создания/вставки документа.
  /// </summary>
  internal static class VelumTemplateSelectorFormHost
  {
    private static int _formOpen;

    /// <summary>
    /// Открыть форму выбора шаблона и создать документ из выбранного шаблона.
    /// </summary>
    /// <param name="swApp">Обёртка над SolidWorks.</param>
    /// <returns>true — документ создан/вставлен; false — отмена или ошибка.</returns>
    internal static bool TryShow(ISwApplication swApp)
    {
      if (swApp == null)
      {
        Logger.Warning("Velum template selector: swApp is null");
        return false;
      }

      var sw = swApp.Sw as SldWorks;
      ModelDoc2 modelDoc = sw?.IActiveDoc2 as ModelDoc2;

      // Блокировка при активной детали
      if (modelDoc != null && modelDoc.GetType() == (int)swDocumentTypes_e.swDocPART)
      {
        Logger.Info("Velum template selector: blocked (active part document)");
        return false;
      }

      if (Interlocked.CompareExchange(ref _formOpen, 1, 0) != 0)
      {
        Logger.Info("Velum template selector: skipped (already open)");
        return false;
      }

      try
      {
        IList<VelumDocumentTemplateEntry> catalog = VelumDocumentTemplateCatalogLoader.Load();
        if (catalog.Count == 0)
        {
          Logger.Warning("Velum template selector: empty catalog");
          return false;
        }

        using (var form = new VelumTemplateSelectorForm(catalog))
        {
          if (form.ShowDialog() != DialogResult.OK)
            return false;

          VelumDocumentTemplateEntry selected = form.SelectedTemplate;
          if (selected == null)
            return false;

          string templatePath = VelumDocumentTemplateCatalogLoader.ResolveTemplateFilePath(selected);
          if (string.IsNullOrEmpty(templatePath))
          {
            Logger.Warning("Velum template selector: template file not found: " + selected.TemplateFile);
            return false;
          }

          switch (selected.DocumentType)
          {
            case VelumTemplateDocumentType.Part:
              return HandlePart(sw, modelDoc, selected, templatePath, form.ParameterValues);

            case VelumTemplateDocumentType.Assembly:
              return HandleAssembly(sw, modelDoc, selected, templatePath, form.ParameterValues);

            case VelumTemplateDocumentType.Drawing:
              return HandleDrawing(sw, modelDoc, selected, templatePath, form.ParameterValues);

            default:
              Logger.Warning("Velum template selector: unknown document type: " + selected.DocumentType);
              return false;
          }
        }
      }
      catch (Exception ex)
      {
        Logger.Error("Velum template selector: " + ex.Message);
        return false;
      }
      finally
      {
        Interlocked.Exchange(ref _formOpen, 0);
      }
    }

    /// <summary>
    /// Обработка выбора шаблона детали.
    /// </summary>
    private static bool HandlePart(SldWorks sw, ModelDoc2 modelDoc, VelumDocumentTemplateEntry entry, string templatePath, Dictionary<string, string> paramValues)
    {
      // Если активна сборка — вставляем виртуальный компонент
      if (modelDoc != null && modelDoc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
      {
        return InsertVirtualPart(sw, modelDoc, entry, paramValues);
      }

      // Иначе — создаём новую деталь из шаблона
      return CreateDocument(sw, templatePath, entry, paramValues);
    }

    /// <summary>
    /// Обработка выбора шаблона сборки — создаём новую сборку из шаблона.
    /// </summary>
    private static bool HandleAssembly(SldWorks sw, ModelDoc2 modelDoc, VelumDocumentTemplateEntry entry, string templatePath, Dictionary<string, string> paramValues)
    {
      return CreateDocument(sw, templatePath, entry, paramValues);
    }

    /// <summary>
    /// Обработка выбора шаблона чертежа — создаём новый чертёж из шаблона.
    /// </summary>
    private static bool HandleDrawing(SldWorks sw, ModelDoc2 modelDoc, VelumDocumentTemplateEntry entry, string templatePath, Dictionary<string, string> paramValues)
    {
      return CreateDocument(sw, templatePath, entry, paramValues);
    }

    /// <summary>
    /// Создать новый документ (деталь/сборку/чертёж) из шаблона.
    /// </summary>
    private static bool CreateDocument(SldWorks sw, string templatePath, VelumDocumentTemplateEntry entry, Dictionary<string, string> paramValues)
    {
      // Object NewDocument(String TemplateName, Int32 PaperSize, Double Width, Double Height)
      object newDocObj = sw.NewDocument(templatePath, 0, 0, 0);
      if (newDocObj == null)
      {
        Logger.Error("Velum template: NewDocument failed for " + entry.TemplateId);
        return false;
      }

      ModelDoc2 newDoc = newDocObj as ModelDoc2;
      if (newDoc == null)
      {
        Logger.Error("Velum template: NewDocument returned non-ModelDoc2");
        return false;
      }

      ApplyParameters(newDoc, entry, paramValues);

      string docName = newDoc.GetTitle();
      int errors = 0;
      sw.ActivateDoc3(docName, true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref errors);

      Logger.Info("Velum template: document created: " + docName);
      return true;
    }

    /// <summary>
    /// Вставить виртуальный компонент в активную сборку.
    /// </summary>
    private static bool InsertVirtualPart(SldWorks sw, ModelDoc2 assemblyDoc, VelumDocumentTemplateEntry entry, Dictionary<string, string> paramValues)
    {
      try
      {
        // Переключаемся на сборку
        int activateErrors = 0;
        sw.ActivateDoc3(assemblyDoc.GetTitle(), true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activateErrors);

        IAssemblyDoc asmDoc = assemblyDoc as IAssemblyDoc;
        if (asmDoc == null)
        {
          Logger.Warning("Velum template: cannot cast to IAssemblyDoc");
          return false;
        }

        // Int32 InsertNewVirtualPart(Object FaceOrPlaneToSelect, out Component2 InsertedComponent)
        Component2 comp;
        int insertResult = asmDoc.InsertNewVirtualPart(null, out comp);
        if (insertResult != 0 || comp == null)
        {
          Logger.Warning("Velum template: InsertNewVirtualPart returned " + insertResult);
          return false;
        }

        // Получаем модель виртуальной детали
        ModelDoc2 partDoc = comp.GetModelDoc2() as ModelDoc2;
        if (partDoc != null)
        {
          // Активируем виртуальную деталь
          string partName = partDoc.GetTitle();
          int partErrors = 0;
          sw.ActivateDoc3(partName, true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref partErrors);

          // Применяем параметры (устанавливаем свойства)
          ApplyParameters(partDoc, entry, paramValues);

          // Возвращаемся к сборке
          sw.ActivateDoc3(assemblyDoc.GetTitle(), true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activateErrors);
        }

        Logger.Info("Velum template: virtual part inserted in assembly");
        return true;
      }
      catch (Exception ex)
      {
        Logger.Error("Velum template: InsertVirtualPart error: " + ex.Message);
        return false;
      }
    }

    /// <summary>
    /// Применить параметры к документу: записываем пользовательские свойства
    /// через CustomPropertyManager.Add3 / Set2 и перестраиваем модель.
    /// </summary>
    private static void ApplyParameters(ModelDoc2 doc, VelumDocumentTemplateEntry entry, Dictionary<string, string> paramValues)
    {
      if (doc?.Extension == null || paramValues == null || paramValues.Count == 0)
        return;

      foreach (KeyValuePair<string, string> kv in paramValues)
      {
        if (string.IsNullOrWhiteSpace(kv.Key))
          continue;

        try
        {
          CustomPropertyManager cpm = doc.Extension.CustomPropertyManager[string.Empty];
          if (cpm == null)
            continue;

          // Определяем тип свойства: число или текст
          swCustomInfoType_e propType = swCustomInfoType_e.swCustomInfoText;
          double numVal;
          if (double.TryParse(kv.Value?.Trim() ?? string.Empty,
              System.Globalization.NumberStyles.Float,
              System.Globalization.CultureInfo.InvariantCulture,
              out numVal))
          {
            propType = swCustomInfoType_e.swCustomInfoNumber;
          }

          int typeInt = (int)propType;
          string val = kv.Value ?? string.Empty;
          string name = kv.Key.Trim();

          // Сначала пытаемся Set2 (обновить существующее), потом Add3 (создать/заменить)
          int setResult = cpm.Set2(name, val);
          if (setResult != 0)
          {
            int addResult = cpm.Add3(name, typeInt, val,
                (int)swCustomPropertyAddOption_e.swCustomPropertyReplaceValue);
            if (addResult != 0)
            {
              Logger.Warning("Velum template: ApplyParameters failed for " + name + " setResult=" + setResult + " addResult=" + addResult);
            }
          }
        }
        catch (Exception ex)
        {
          Logger.Warning("Velum template: ApplyParameters exception for " + kv.Key + " — " + ex.Message);
        }
      }

      try { doc.EditRebuild3(); }
      catch { }
    }
  }
}