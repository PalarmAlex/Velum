using System;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.ReactiveCore;
using Velum.ReactiveCore.Export;

namespace Velum.SolidHomeostasis
{
  /// <summary>
  /// Метрика <see cref="VelumBlankSizeProperties.ProbeKeyLinksOk"/>:
  /// у любой детали ссылки Толщина/Длина/Ширина заполнены и резолвятся
  /// (габариты нужны не только для DXF, но и для спецификаций).
  /// Листовая — дополнительно проверяется Прокат=Лист; нелистовая — только ссылки на граничную рамку.
  /// Сборка — ссылки Высота/Ширина/Длина на главной вкладке документа (граничная рамка сборки).
  /// <para>
  /// Документ со свойством «Расчет габарита = Нет» в метрике не учитывается: расчёт габарита
  /// для него не требуется, проба возвращает «хорошо» (отсутствие свойства = «Да»).
  /// </para>
  /// </summary>
  internal static class VelumSolidBlankSizeProbe
  {
    internal static float ScoreLinksOk(ModelDoc2 modelDoc, out string detail)
    {
      detail = string.Empty;
      if (modelDoc == null)
      {
        detail = "Габарит заготовки:" + System.Environment.NewLine +
                 "Нет активного документа — проверка не требуется";
        return VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
      }

      // Явный «Расчет габарита = Нет» у детали/сборки — расчёт габарита для документа
      // отключён. Не учитываем документ в метрике (не давим).
      if (VelumDrawingPathPropertyHelper.TryReadBlankSizeCalc(modelDoc, out bool blankSizeCalc) && !blankSizeCalc)
      {
        detail = "Габарит заготовки:" + System.Environment.NewLine +
                 "«Расчет габарита = Нет» — метрика не учитывается.";
        return VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
      }

      int docType;
      try
      {
        docType = modelDoc.GetType();
      }
      catch
      {
        docType = 0;
      }

      if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
        return ScoreAssemblyLinksOk(modelDoc, out detail);

      if (docType != (int)swDocumentTypes_e.swDocPART)
      {
        detail = "Габарит заготовки:" + System.Environment.NewLine +
                 "Не деталь и не сборка — проверка не требуется";
        return VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
      }

      return ScorePartLinksOk(modelDoc, out detail);
    }

    private static float ScorePartLinksOk(ModelDoc2 partModel, out string detail)
    {
      bool sheetMetal = VelumSolidSheetMetalHelper.IsSheetMetalPart(partModel)
          && VelumSolidSheetMetalHelper.TryFindFlatPatternFeature(partModel) != null;

      if (!sheetMetal && !VelumDxfPartGeometryHelper.HasSolidBodies(partModel))
      {
        detail = "Габарит заготовки:" + System.Environment.NewLine +
                 "Нет твёрдых тел — проверка не требуется";
        return VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
      }

      if (!VelumBlankSizePropertyLinksService.TryEvaluateLinksValidity(
              partModel,
              includeRolledStock: sheetMetal,
              out bool allValid,
              out string validityDetail))
      {
        detail = "Габарит заготовки:" + System.Environment.NewLine +
                 (string.IsNullOrWhiteSpace(validityDetail)
                     ? "Не удалось прочитать свойства"
                     : validityDetail);
        return VelumSolidWorksHomeostasisMetrics.PartNoMaterialScore;
      }

      if (!allValid)
      {
        detail = "Габарит заготовки:" + System.Environment.NewLine +
                 (string.IsNullOrWhiteSpace(validityDetail)
                     ? "Ссылки Толщина/Длина/Ширина пусты или невалидны"
                     : validityDetail);
        return VelumSolidWorksHomeostasisMetrics.PartNoMaterialScore;
      }

      detail = "Габарит заготовки:" + System.Environment.NewLine +
               (sheetMetal
                   ? "Ссылки Толщина/Длина/Ширина и Прокат=Лист валидны"
                   : "Ссылки Толщина/Длина/Ширина (граничная рамка) валидны");
      return VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
    }

    private static float ScoreAssemblyLinksOk(ModelDoc2 assemblyModel, out string detail)
    {
      if (!VelumBlankSizePropertyLinksService.HasAssemblyComponents(assemblyModel))
      {
        detail = "Габарит заготовки:" + System.Environment.NewLine +
                 "Нет учитываемых компонентов — проверка не требуется";
        return VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
      }

      if (!VelumBlankSizePropertyLinksService.TryEvaluateAssemblyLinksValidity(
              assemblyModel,
              out bool allValid,
              out string validityDetail))
      {
        detail = "Габарит сборки:" + System.Environment.NewLine +
                 (string.IsNullOrWhiteSpace(validityDetail)
                     ? "Не удалось прочитать свойства"
                     : validityDetail);
        return VelumSolidWorksHomeostasisMetrics.PartNoMaterialScore;
      }

      if (!allValid)
      {
        detail = "Габарит сборки:" + System.Environment.NewLine +
                 (string.IsNullOrWhiteSpace(validityDetail)
                     ? "Ссылки Высота/Ширина/Длина пусты или невалидны"
                     : validityDetail);
        return VelumSolidWorksHomeostasisMetrics.PartNoMaterialScore;
      }

      detail = "Габарит сборки:" + System.Environment.NewLine +
               "Ссылки Высота/Ширина/Длина (граничная рамка) валидны";
      return VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
    }
  }
}