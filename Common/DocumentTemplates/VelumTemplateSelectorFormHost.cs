using System;
using System.Collections.Generic;
using System.IO;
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
  /// <remarks>
  /// Проверки каталога и файла шаблона выполняются до открытия формы и всегда сопровождаются
  /// сообщением: молчаливый отказ при выборе шаблона выглядит как «кнопка не работает»
  /// (см. DEBUG_CASEBOOK, случай «молчаливый отказ формы шаблонов»).
  /// </remarks>
  internal static class VelumTemplateSelectorFormHost
  {
    private const string Caption = "Шаблоны документов";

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
        string availabilityError;
        if (!VelumDocumentTemplateCatalogLoader.TryCheckCatalogAvailability(out availabilityError))
        {
          Logger.Warning("Velum template selector: catalog unavailable — " + availabilityError);
          MessageBox.Show(
              availabilityError + System.Environment.NewLine + System.Environment.NewLine +
              "Проверьте настройку «Каталог шаблонов» в настройках проекта Velum.",
              Caption,
              MessageBoxButtons.OK,
              MessageBoxIcon.Warning);
          return false;
        }

        var store = new VelumDocumentTemplateStore();
        try
        {
          store.Load();
        }
        catch (IOException ex)
        {
          Logger.Error("Velum template selector: catalog load failed — " + ex.Message);
          MessageBox.Show(ex.Message, Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
          return false;
        }

        if (store.Templates.Count == 0)
        {
          Logger.Warning("Velum template selector: empty catalog");
          MessageBox.Show(
              "В каталоге шаблонов нет ни одной записи:" + System.Environment.NewLine +
              VelumDocumentTemplateStore.CatalogFilePath + System.Environment.NewLine + System.Environment.NewLine +
              "Добавьте шаблоны в файл каталога и повторите выбор.",
              Caption,
              MessageBoxButtons.OK,
              MessageBoxIcon.Information);
          return false;
        }

        using (var form = new VelumTemplateSelectorForm(store, sw))
        {
          if (form.ShowDialog() != DialogResult.OK)
            return false;

          VelumDocumentTemplateEntry selected = form.SelectedTemplate;
          if (selected == null)
            return false;

          string templatePath;
          string resolveError;
          if (!VelumDocumentTemplateCatalogLoader.TryResolveTemplateFilePath(
                  selected, out templatePath, out resolveError))
          {
            Logger.Warning("Velum template selector: " + resolveError);
            MessageBox.Show(
                resolveError,
                Caption,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
          }

          Dictionary<string, string> paramValues = form.ParameterValues;
          string error;

          switch (selected.DocumentType)
          {
            case VelumTemplateDocumentType.Part:
              // Активна сборка — деталь вставляется компонентом (дерево построения из шаблона).
              if (modelDoc != null && modelDoc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
              {
                if (VelumTemplateDocumentFactory.TryInsertPartIntoAssembly(
                        sw, modelDoc, templatePath, selected, paramValues, out error))
                  return true;

                Logger.Error("Velum template selector: insert failed — " + error);
                MessageBox.Show(error, Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
              }

              if (VelumTemplateDocumentFactory.TryCreateDocument(
                      sw, templatePath, selected, paramValues, out error))
                return true;

              Logger.Error("Velum template selector: create failed — " + error);
              MessageBox.Show(error, Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
              return false;

            case VelumTemplateDocumentType.Assembly:
            case VelumTemplateDocumentType.Drawing:
              if (VelumTemplateDocumentFactory.TryCreateDocument(
                      sw, templatePath, selected, paramValues, out error))
                return true;

              Logger.Error("Velum template selector: create failed — " + error);
              MessageBox.Show(error, Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
              return false;

            default:
              Logger.Warning("Velum template selector: unknown document type: " + selected.DocumentType);
              MessageBox.Show(
                  "У шаблона «" + selected.DisplayNameTrimmed + "» не задан корректный тип документа " +
                  "(documentType: part / assembly / drawing).",
                  Caption,
                  MessageBoxButtons.OK,
                  MessageBoxIcon.Warning);
              return false;
          }
        }
      }
      catch (Exception ex)
      {
        Logger.Error("Velum template selector: " + ex.Message);
        MessageBox.Show(
            "Ошибка при создании документа из шаблона:" + System.Environment.NewLine + ex.Message,
            Caption,
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
        return false;
      }
      finally
      {
        Interlocked.Exchange(ref _formOpen, 0);
      }
    }
  }
}
