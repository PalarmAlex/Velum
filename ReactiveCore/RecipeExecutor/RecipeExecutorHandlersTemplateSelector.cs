using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using Velum.UI.DocumentTemplates;
using Xarial.XCad.SolidWorks;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Handler show_template_dialog — интерактивный выбор шаблона документа
  /// через форму <see cref="VelumTemplateSelectorForm"/> и создание/вставку результата.
  /// </summary>
  internal static class RecipeExecutorHandlersTemplateSelector
  {
    /// <summary>Идентификатор handler'а show_template_dialog.</summary>
    public const string ShowTemplateDialogHandlerId = "show_template_dialog";

    /// <summary>
    /// Открывает диалог выбора шаблона. Отмена или блокировка (активна деталь)
    /// считаются успешным, но «пропущенным» шагом — рецепт продолжается без ошибки.
    /// </summary>
    /// <param name="index">Индекс шага рецепта.</param>
    /// <param name="result">Результат шага.</param>
    /// <returns>true — шаг не является фатальной ошибкой рецепта.</returns>
    public static bool TryExecuteShowTemplateDialog(
        int index,
        out RecipeStepExecutionResult result)
    {
      ISwApplication swApp = Velum.SolidHomeostasis.VelumSolidEnvironmentBridge.TryGetSolidWorksApplication();
      if (swApp == null)
      {
        result = new RecipeStepExecutionResult(index, "invoke", false, false, "solidworks_session_unavailable");
        return false;
      }

      bool created = VelumTemplateSelectorFormHost.TryShow(swApp);
      if (!created)
      {
        result = new RecipeStepExecutionResult(
            index, "invoke", true, true, "template_dialog_cancelled_or_blocked");
        Logger.Info("Velum show_template_dialog: отменён или заблокирован");
        return true;
      }

      result = new RecipeStepExecutionResult(
          index, "invoke", true, false, "template_dialog_ok");
      Logger.Info("Velum show_template_dialog: документ создан/вставлен");
      return true;
    }
  }
}