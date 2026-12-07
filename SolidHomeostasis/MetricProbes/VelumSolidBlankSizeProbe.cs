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
  /// </summary>
  internal static class VelumSolidBlankSizeProbe
  {
    internal static float ScoreLinksOk(ModelDoc2 partModel, out string detail)
    {
      detail = string.Empty;
      if (partModel == null || partModel.GetType() != (int)swDocumentTypes_e.swDocPART)
      {
        detail = "Габарит заготовки:" + System.Environment.NewLine +
                 "Не деталь — проверка не требуется";
        return VelumSolidWorksHomeostasisMetrics.MaterialCompleteScore;
      }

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
  }
}
