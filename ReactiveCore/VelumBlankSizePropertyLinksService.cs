using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.ReactiveCore.Export;
using Velum.SolidHomeostasis;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Ensure живых ссылок Толщина/Длина/Ширина (конфигурации) и Прокат=Лист (document).
  /// Листовая деталь — ссылки на свойства cut-list; нелистовая — на штатную фичу «Граничная рамка».
  /// </summary>
  internal static class VelumBlankSizePropertyLinksService
  {
    internal enum EnsureStatus
    {
      SkippedNotPart,
      SkippedNotSheetMetal,
      SkippedNoSolidBodies,
      Applied,
      Unchanged,
      Failed
    }

    private const string CutListLengthEn = "Bounding Box Length";
    private const string CutListWidthEn = "Bounding Box Width";
    private const string CutListThicknessEn = "Sheet Metal Thickness";
    private const string CutListLengthRu = "Длина граничной рамки";
    private const string CutListWidthRu = "Ширина граничной рамки";
    private const string CutListThicknessRu = "Толщина листового металла";

    private const string SwFormulaLength = "SW-Bounding Box Length";
    private const string SwFormulaWidth = "SW-Bounding Box Width";
    private const string SwFormulaThickness = "SW-Sheet Metal Thickness";

    // Свойства штатной фичи «Граничная рамка» (Bounding Box, SW 2018+) для нелистовой детали.
    // Имена локализованы: русская SW — «SW-Общая длина граничной рамки» и т.п.
    private const string TotalBoundingLengthEn = "SW-Total Bounding Box Length";
    private const string TotalBoundingWidthEn = "SW-Total Bounding Box Width";
    private const string TotalBoundingThicknessEn = "SW-Total Bounding Box Thickness";
    private const string TotalBoundingLengthRu = "SW-Общая длина граничной рамки";
    private const string TotalBoundingWidthRu = "SW-Общая ширина граничной рамки";
    private const string TotalBoundingThicknessRu = "SW-Общая толщина граничной рамки";

    private static readonly string[] TotalBoundingLengthCandidates =
        { TotalBoundingLengthRu, TotalBoundingLengthEn };
    private static readonly string[] TotalBoundingWidthCandidates =
        { TotalBoundingWidthRu, TotalBoundingWidthEn };
    private static readonly string[] TotalBoundingThicknessCandidates =
        { TotalBoundingThicknessRu, TotalBoundingThicknessEn };
    private static readonly string[] TotalBoundingLengthKeywords = { "длина", "length" };
    private static readonly string[] TotalBoundingWidthKeywords = { "ширина", "width" };
    private static readonly string[] TotalBoundingThicknessKeywords = { "толщина", "thickness" };

    /// <summary>
    /// Записывает или чинит ссылки по политике overwrite (<c>if_empty</c>/<c>repair</c>/<c>always</c>/<c>never</c>).
    /// По умолчанию пишет во все пользовательские конфигурации (вкладка конфигурации), не в document.
    /// </summary>
    internal static EnsureStatus TryEnsure(
        ModelDoc2 modelDoc,
        string overwrite,
        out string message)
    {
      return TryEnsure(modelDoc, overwrite, null, out message);
    }

    /// <summary>
    /// Записывает или чинит ссылки; целевые конфигурации задаёт <paramref name="configParameter"/>.
    /// </summary>
    /// <param name="modelDoc">Деталь SolidWorks.</param>
    /// <param name="overwrite">Политика: <c>if_empty</c>/<c>repair</c>/<c>always</c>/<c>never</c>.</param>
    /// <param name="configParameter">
    /// <c>null</c>/пусто — все конфиги DXF; <c>active</c> — активная; <c>document</c> — главная вкладка.
    /// </param>
    /// <param name="message">Краткий итог для лога.</param>
    internal static EnsureStatus TryEnsure(
        ModelDoc2 modelDoc,
        string overwrite,
        string configParameter,
        out string message)
    {
      message = string.Empty;
      if (modelDoc == null)
      {
        message = "skipped_not_part";
        return EnsureStatus.SkippedNotPart;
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
      {
        // Сборка: та же штатная фича «Граничная рамка», запись в document CPM
        // (Высота/Ширина/Длина — см. сопоставление по возрастанию размера).
        return TryEnsureAssembly(modelDoc, overwrite, out message);
      }

      if (docType != (int)swDocumentTypes_e.swDocPART)
      {
        message = "skipped_not_part";
        return EnsureStatus.SkippedNotPart;
      }

      if (!VelumSolidSheetMetalHelper.IsSheetMetalPart(modelDoc) ||
          VelumSolidSheetMetalHelper.TryFindFlatPatternFeature(modelDoc) == null)
      {
        // Нелистовая деталь: штатная фича «Граничная рамка» (Bounding Box).
        return TryEnsureSolidBodyPart(
            modelDoc,
            overwrite,
            configParameter,
            out message);
      }

      string mode = NormalizeOverwrite(overwrite);
      if (string.Equals(mode, "never", StringComparison.OrdinalIgnoreCase))
      {
        message = "overwrite_never";
        return EnsureStatus.Unchanged;
      }

      if (!TryEnsureSheetMetalCutList(modelDoc, out Feature cutListFeat, out string cutListError))
      {
        message = string.IsNullOrWhiteSpace(cutListError)
            ? "cut_list_unavailable"
            : cutListError;
        return EnsureStatus.Failed;
      }

      if (!TryBuildLinkValues(
              modelDoc,
              cutListFeat,
              out string thicknessLink,
              out string lengthLink,
              out string widthLink,
              out string buildError))
      {
        message = string.IsNullOrWhiteSpace(buildError) ? "link_build_failed" : buildError;
        return EnsureStatus.Failed;
      }

      IReadOnlyList<string> writeConfigs = ResolveWriteConfigurationKeys(modelDoc, configParameter);
      if (writeConfigs.Count == 0)
      {
        message = "no_write_configs";
        return EnsureStatus.Failed;
      }

      bool anyWritten = false;
      bool anyFailed = false;
      var log = new StringBuilder();

      VelumExportDocumentationGeometryStampHelper.RunWithGeometryPendingStampSyncSuppressed(() =>
      {
        bool writeToDocumentOnly =
            writeConfigs.Count == 1 && string.IsNullOrEmpty(writeConfigs[0]);
        if (!writeToDocumentOnly)
          TryClearDocumentBlankSizeProperties(modelDoc, log);

        // Главная вкладка документа: Прокат = Лист (только листовые).
        CustomPropertyManager docCpm = TryGetConfigurationPropertyManager(modelDoc, string.Empty);
        if (docCpm != null)
        {
          log.Append("[document] ");
          if (!TryWriteLiteralPropertyIfNeeded(
                  docCpm,
                  VelumBlankSizeProperties.RolledStock,
                  VelumBlankSizeProperties.RolledStockSheetValue,
                  mode,
                  ref anyWritten,
                  ref anyFailed,
                  log))
            return;
        }
        else
        {
          anyFailed = true;
          log.Append("cpm_fail:document; ");
        }

        for (int i = 0; i < writeConfigs.Count; i++)
        {
          string configKey = writeConfigs[i];
          CustomPropertyManager cpm = TryGetConfigurationPropertyManager(modelDoc, configKey);
          if (cpm == null)
          {
            anyFailed = true;
            log.Append("cpm_fail:").Append(configKey).Append("; ");
            continue;
          }

          string scopeTag = string.IsNullOrEmpty(configKey) ? "document" : configKey;
          log.Append('[').Append(scopeTag).Append("] ");

          if (!TryWritePropertyIfNeeded(
                  cpm,
                  VelumBlankSizeProperties.Thickness,
                  thicknessLink,
                  mode,
                  ref anyWritten,
                  ref anyFailed,
                  log))
            return;

          if (!TryWritePropertyIfNeeded(
                  cpm,
                  VelumBlankSizeProperties.Length,
                  lengthLink,
                  mode,
                  ref anyWritten,
                  ref anyFailed,
                  log))
            return;

          TryWritePropertyIfNeeded(
              cpm,
              VelumBlankSizeProperties.Width,
              widthLink,
              mode,
              ref anyWritten,
              ref anyFailed,
              log);
        }

        // Rebuild внутри suppress: иначе GetUpdateStamp/pending → ложный DXF IsOutdated.
        if (anyWritten && !anyFailed)
          TryForceRebuild(modelDoc);

        if (anyWritten && !anyFailed)
          TryResyncDxfStampsAfterPropertyWrite(modelDoc);
      });

      if (anyFailed)
      {
        message = log.Length > 0 ? log.ToString() : "write_failed";
        return EnsureStatus.Failed;
      }

      if (anyWritten)
      {
        VelumSolidProbeRefreshPlanner.MarkExportDocumentationStale();
        // Свойства изменены — проба LinksOk должна пересобраться на ближайшем пульсе,
        // а не только после смены документа (случай 82, CB3).
        VelumSolidProbeRefreshPlanner.MarkStale(VelumSolidProbeCategory.BlankSize);
        message = log.Length > 0 ? log.ToString() : "applied";
        return EnsureStatus.Applied;
      }

      message = "unchanged";
      return EnsureStatus.Unchanged;
    }

    /// <summary>
    /// Ключи CPM для записи: только именованные пользовательские конфигурации.
    /// Пустой ключ (document / главная вкладка) — только при явном <c>config=document</c>.
    /// </summary>
    private static IReadOnlyList<string> ResolveWriteConfigurationKeys(
        ModelDoc2 modelDoc,
        string overwriteConfigHint)
    {
      string hint = (overwriteConfigHint ?? string.Empty).Trim();
      if (string.Equals(hint, "document", StringComparison.OrdinalIgnoreCase))
        return new[] { string.Empty };

      if (string.Equals(hint, "active", StringComparison.OrdinalIgnoreCase))
      {
        string active = VelumRecipeSolidWorksCustomProperties.ResolveConfigurationKey(modelDoc, "active");
        if (!string.IsNullOrWhiteSpace(active))
          return new[] { active };
        return new string[0];
      }

      var result = new List<string>();
      IReadOnlyList<string> configs = VelumDxfArtifactResolver.TryGetConfigurationNames(modelDoc);
      if (configs != null)
      {
        for (int i = 0; i < configs.Count; i++)
        {
          string name = (configs[i] ?? string.Empty).Trim();
          // "" = document CPM — не писать габарит на главную вкладку.
          if (name.Length == 0)
            continue;
          result.Add(name);
        }
      }

      if (result.Count > 0)
        return result;

      string fallback = VelumRecipeSolidWorksCustomProperties.ResolveConfigurationKey(modelDoc, "active");
      if (!string.IsNullOrWhiteSpace(fallback))
        return new[] { fallback };

      return new string[0];
    }

    /// <summary>
    /// Удаляет Толщина/Длина/Ширина с главной вкладки документа, если пишем в конфигурации.
    /// </summary>
    private static void TryClearDocumentBlankSizeProperties(ModelDoc2 modelDoc, StringBuilder log)
    {
      CustomPropertyManager docCpm = TryGetConfigurationPropertyManager(modelDoc, string.Empty);
      if (docCpm == null)
        return;

      bool cleared = false;
      cleared |= TryDeletePropertyIfExists(docCpm, VelumBlankSizeProperties.Thickness);
      cleared |= TryDeletePropertyIfExists(docCpm, VelumBlankSizeProperties.Length);
      cleared |= TryDeletePropertyIfExists(docCpm, VelumBlankSizeProperties.Width);
      if (cleared && log != null)
        log.Append("[document] cleared blank-size; ");
    }

    private static bool TryDeletePropertyIfExists(CustomPropertyManager cpm, string propertyName)
    {
      if (cpm == null || string.IsNullOrWhiteSpace(propertyName))
        return false;

      try
      {
        if (!VelumRecipeSolidWorksCustomProperties.TryPropertyExists(cpm, propertyName))
          return false;

        cpm.Delete2(propertyName);
        return true;
      }
      catch
      {
        try
        {
          cpm.Delete(propertyName);
          return true;
        }
        catch
        {
          return false;
        }
      }
    }

    private static CustomPropertyManager TryGetConfigurationPropertyManager(
        ModelDoc2 modelDoc,
        string configurationName)
    {
      if (modelDoc?.Extension == null)
        return null;

      try
      {
        string key = configurationName ?? string.Empty;
        return modelDoc.Extension.CustomPropertyManager[key];
      }
      catch
      {
        return null;
      }
    }

    private static void TryResyncDxfStampsAfterPropertyWrite(ModelDoc2 modelDoc)
    {
      if (modelDoc == null)
        return;

      try
      {
        IReadOnlyList<string> configs = VelumDxfArtifactResolver.TryGetConfigurationNames(modelDoc);
        if (configs == null || configs.Count == 0)
          return;

        VelumExportDocumentationGeometryStampHelper.TryResyncPerConfigDxfGeometryStamps(
            modelDoc,
            configs);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum blank-size DXF stamp resync: " + ex.Message);
      }
    }

    /// <summary>
    /// Проверка валидности ссылок L/W/T (активная конфигурация) и Прокат=Лист (document).
    /// </summary>
    internal static bool TryEvaluateLinksValidity(
        ModelDoc2 modelDoc,
        out bool allValid,
        out string detail)
    {
      return TryEvaluateLinksValidity(modelDoc, true, out allValid, out detail);
    }

    /// <summary>
    /// Проверка валидности ссылок L/W/T (активная конфигурация). <paramref name="includeRolledStock"/>
    /// — проверять ли константу Прокат=Лист на главной вкладке (только для листовых деталей).
    /// </summary>
    internal static bool TryEvaluateLinksValidity(
        ModelDoc2 modelDoc,
        bool includeRolledStock,
        out bool allValid,
        out string detail)
    {
      allValid = false;
      detail = string.Empty;
      if (modelDoc == null)
        return false;

      CustomPropertyManager configCpm = VelumRecipeSolidWorksCustomProperties.TryGetManager(modelDoc, "active");
      if (configCpm == null)
        configCpm = VelumRecipeSolidWorksCustomProperties.TryGetManager(modelDoc, "document");
      if (configCpm == null)
      {
        detail = "CPM недоступен";
        return false;
      }

      var problems = new List<string>();
      if (!IsPropertyLinkValid(configCpm, VelumBlankSizeProperties.Thickness, out string tProblem))
        problems.Add(tProblem);
      if (!IsPropertyLinkValid(configCpm, VelumBlankSizeProperties.Length, out string lProblem))
        problems.Add(lProblem);
      if (!IsPropertyLinkValid(configCpm, VelumBlankSizeProperties.Width, out string wProblem))
        problems.Add(wProblem);

      if (includeRolledStock)
      {
        CustomPropertyManager docCpm = TryGetConfigurationPropertyManager(modelDoc, string.Empty);
        if (docCpm == null)
          problems.Add(VelumBlankSizeProperties.RolledStock + ": CPM документа недоступен");
        else if (!IsLiteralPropertyValid(
                     docCpm,
                     VelumBlankSizeProperties.RolledStock,
                     VelumBlankSizeProperties.RolledStockSheetValue,
                     out string rolledProblem))
          problems.Add(rolledProblem);
      }

      if (problems.Count > 0)
      {
        detail = string.Join("; ", problems);
        allValid = false;
        return true;
      }

      allValid = true;
      return true;
    }

    private static bool TryWriteLiteralPropertyIfNeeded(
        CustomPropertyManager cpm,
        string propertyName,
        string literalValue,
        string mode,
        ref bool anyWritten,
        ref bool anyFailed,
        StringBuilder log)
    {
      if (!ShouldWriteLiteralProperty(cpm, propertyName, literalValue, mode, out string reason))
      {
        if (!string.IsNullOrWhiteSpace(reason))
          log.Append(propertyName).Append('=').Append(reason).Append("; ");
        return true;
      }

      if (!VelumRecipeSolidWorksCustomProperties.TrySetValue(
              cpm,
              propertyName,
              literalValue,
              "always",
              "text",
              out _,
              out string setMessage))
      {
        anyFailed = true;
        log.Append(propertyName).Append("=fail:").Append(setMessage).Append("; ");
        return false;
      }

      anyWritten = true;
      log.Append(propertyName).Append("=written; ");
      return true;
    }

    private static bool ShouldWriteLiteralProperty(
        CustomPropertyManager cpm,
        string propertyName,
        string expectedValue,
        string mode,
        out string skipReason)
    {
      skipReason = string.Empty;
      if (string.IsNullOrWhiteSpace(expectedValue))
      {
        skipReason = "empty_literal";
        return false;
      }

      if (string.Equals(mode, "always", StringComparison.OrdinalIgnoreCase))
        return true;

      bool exists = VelumRecipeSolidWorksCustomProperties.TryGetRawAndResolved(
          cpm,
          propertyName,
          out string raw,
          out string resolved);

      string current = !string.IsNullOrWhiteSpace(resolved) ? resolved.Trim() : (raw ?? string.Empty).Trim();
      bool empty = !exists || string.IsNullOrWhiteSpace(current);
      bool matches = string.Equals(current, expectedValue.Trim(), StringComparison.OrdinalIgnoreCase);

      if (string.Equals(mode, "if_empty", StringComparison.OrdinalIgnoreCase))
      {
        if (!empty)
        {
          skipReason = "if_empty_skip";
          return false;
        }

        return true;
      }

      if (string.Equals(mode, "repair", StringComparison.OrdinalIgnoreCase))
      {
        if (matches)
        {
          skipReason = "repair_ok";
          return false;
        }

        return true;
      }

      skipReason = "unknown_mode";
      return false;
    }

    private static bool IsLiteralPropertyValid(
        CustomPropertyManager cpm,
        string propertyName,
        string expectedValue,
        out string problem)
    {
      problem = string.Empty;
      if (!VelumRecipeSolidWorksCustomProperties.TryGetRawAndResolved(
              cpm,
              propertyName,
              out string raw,
              out string resolved))
      {
        problem = propertyName + ": отсутствует";
        return false;
      }

      string current = !string.IsNullOrWhiteSpace(resolved) ? resolved.Trim() : (raw ?? string.Empty).Trim();
      if (!string.Equals(current, expectedValue.Trim(), StringComparison.OrdinalIgnoreCase))
      {
        problem = propertyName + ": ожидалось \"" + expectedValue + "\"";
        return false;
      }

      return true;
    }

    private static bool TryWritePropertyIfNeeded(
        CustomPropertyManager cpm,
        string propertyName,
        string linkValue,
        string mode,
        ref bool anyWritten,
        ref bool anyFailed,
        StringBuilder log)
    {
      if (!ShouldWriteProperty(cpm, propertyName, linkValue, mode, out string reason))
      {
        if (!string.IsNullOrWhiteSpace(reason))
          log.Append(propertyName).Append('=').Append(reason).Append("; ");
        return true;
      }

      if (!VelumRecipeSolidWorksCustomProperties.TrySetValue(
              cpm,
              propertyName,
              linkValue,
              "always",
              "text",
              out _,
              out string setMessage))
      {
        anyFailed = true;
        log.Append(propertyName).Append("=fail:").Append(setMessage).Append("; ");
        return false;
      }

      anyWritten = true;
      log.Append(propertyName).Append("=written; ");
      return true;
    }

    /// <summary>
    /// Пишет ссылку габарита сборки в правильную вкладку: в CPM конфигурации — если свойство там
    /// объявлено (SolidWorks перекрывает им документ-значение), иначе в CPM основной вкладки.
    /// </summary>
    private static bool TryWriteAssemblyLink(
        CustomPropertyManager docCpm,
        CustomPropertyManager configCpm,
        string propertyName,
        string linkValue,
        string mode,
        ref bool anyWritten,
        ref bool anyFailed,
        StringBuilder log)
    {
      bool toConfig = AssemblyLinkTargetsConfiguration(configCpm, propertyName);
      log.Append(propertyName).Append(toConfig ? "->config " : "->doc ");
      return TryWritePropertyIfNeeded(
          toConfig ? configCpm : docCpm,
          propertyName,
          linkValue,
          mode,
          ref anyWritten,
          ref anyFailed,
          log);
    }

    /// <summary>
    /// Резолвит, в какую вкладку писать/откуда читать ссылку сборки: решение принимает чистое
    /// правило <see cref="VelumAssemblyBlankSizeLinkTargetRules"/> по признаку наличия свойства
    /// в CPM конфигурации (<c>GetNames</c>). Тот же критерий используется при валидации, чтобы
    /// метрика оценивала то значение, которое реально отдаёт SolidWorks.
    /// </summary>
    private static bool AssemblyLinkTargetsConfiguration(
        CustomPropertyManager configCpm,
        string propertyName)
    {
      return VelumAssemblyBlankSizeLinkTargetRules.UseConfigurationTab(
          configCpm != null,
          configCpm != null
              && VelumRecipeSolidWorksCustomProperties.TryPropertyExists(configCpm, propertyName));
    }

    private static bool ShouldWriteProperty(
        CustomPropertyManager cpm,
        string propertyName,
        string linkValue,
        string mode,
        out string skipReason)
    {
      skipReason = string.Empty;
      if (string.IsNullOrWhiteSpace(linkValue))
      {
        skipReason = "empty_link";
        return false;
      }

      bool exists = VelumRecipeSolidWorksCustomProperties.TryGetRawAndResolved(
          cpm,
          propertyName,
          out string raw,
          out string resolved);

      // Явная заглушка «не применимо» — осознанный выбор пользователя (случай 88, CB3):
      // не перезаписываем её ссылкой ни в одном режиме, включая always.
      if (exists && VelumBlankSizeLinkRules.HasNotApplicablePlaceholder(raw, resolved))
      {
        skipReason = "not_applicable_skip";
        return false;
      }

      if (string.Equals(mode, "always", StringComparison.OrdinalIgnoreCase))
        return true;

      bool empty = !exists ||
          VelumBlankSizeLinkRules.IsEffectivelyEmpty(raw) &&
          VelumBlankSizeLinkRules.IsEffectivelyEmpty(resolved);
      bool validLink = exists && VelumBlankSizeLinkRules.IsValidLinkValue(raw, resolved);

      if (string.Equals(mode, "if_empty", StringComparison.OrdinalIgnoreCase))
      {
        if (!empty)
        {
          skipReason = "if_empty_skip";
          return false;
        }

        return true;
      }

      if (string.Equals(mode, "repair", StringComparison.OrdinalIgnoreCase))
      {
        if (validLink)
        {
          skipReason = "repair_ok";
          return false;
        }

        return true;
      }

      skipReason = "unknown_mode";
      return false;
    }

    private static bool IsPropertyLinkValid(
        CustomPropertyManager cpm,
        string propertyName,
        out string problem)
    {
      problem = string.Empty;
      if (!VelumRecipeSolidWorksCustomProperties.TryGetRawAndResolved(
              cpm,
              propertyName,
              out string raw,
              out string resolved))
      {
        problem = propertyName + ": отсутствует";
        return false;
      }

      if (!VelumBlankSizeLinkRules.IsValidLinkValue(raw, resolved))
      {
        problem = propertyName + ": пусто или невалидно";
        return false;
      }

      return true;
    }

    private static string DescribeCutListPropertyNames(CustomPropertyManager cutCpm)
    {
      try
      {
        string[] names = cutCpm?.GetNames() as string[];
        if (names == null || names.Length == 0)
          return "cut-list props: (none)";

        var sb = new StringBuilder("cut-list props: ");
        int limit = Math.Min(names.Length, 20);
        for (int i = 0; i < limit; i++)
        {
          if (i > 0)
            sb.Append(", ");
          sb.Append(names[i]);
        }

        if (names.Length > limit)
          sb.Append(", …");
        return sb.ToString();
      }
      catch
      {
        return "cut-list props: (error)";
      }
    }

    private static bool TryBuildLinkValues(
        ModelDoc2 modelDoc,
        Feature cutListFeat,
        out string thicknessLink,
        out string lengthLink,
        out string widthLink,
        out string error)
    {
      thicknessLink = null;
      lengthLink = null;
      widthLink = null;
      error = string.Empty;

      string fileName = TryGetPartFileNameWithExtension(modelDoc);
      string cutListName = (cutListFeat?.Name ?? string.Empty).Trim();
      if (string.IsNullOrWhiteSpace(cutListName))
      {
        error = "cut_list_name_empty";
        return false;
      }

      if (string.IsNullOrWhiteSpace(fileName))
      {
        error = "part_not_saved";
        return false;
      }

      CustomPropertyManager cutCpm = cutListFeat.CustomPropertyManager;
      if (cutCpm == null)
      {
        error = "cut_list_cpm_unavailable";
        return false;
      }

      if (!TryResolveThicknessLink(
              modelDoc,
              cutCpm,
              cutListName,
              fileName,
              out thicknessLink,
              out string thicknessError))
      {
        error = thicknessError;
        return false;
      }

      string lengthPropName = ResolveCutListPropertyName(
          cutCpm,
          new[] { CutListLengthRu, CutListLengthEn });
      string widthPropName = ResolveCutListPropertyName(
          cutCpm,
          new[] { CutListWidthRu, CutListWidthEn });

      if (string.IsNullOrWhiteSpace(lengthPropName) || string.IsNullOrWhiteSpace(widthPropName))
      {
        error = "cut_list_bbox_names_missing " + DescribeCutListPropertyNames(cutCpm);
        return false;
      }

      lengthLink = BuildPreferredCutListLink(
          cutCpm,
          lengthPropName,
          SwFormulaLength,
          cutListName,
          fileName,
          out string lengthDiag);
      widthLink = BuildPreferredCutListLink(
          cutCpm,
          widthPropName,
          SwFormulaWidth,
          cutListName,
          fileName,
          out string widthDiag);

      double lengthValue;
      double widthValue;
      bool haveLength = TryReadCutListResolved(cutCpm, new[] { lengthPropName }, out lengthValue);
      bool haveWidth = TryReadCutListResolved(cutCpm, new[] { widthPropName }, out widthValue);

      if (haveLength && haveWidth && widthValue > lengthValue)
      {
        string swap = lengthLink;
        lengthLink = widthLink;
        widthLink = swap;
      }
      else if (!haveLength || !haveWidth)
      {
        Logger.Info(
            "Velum blank-size: cut-list bbox numbers unresolved; using named Length/Width mapping. " +
            lengthDiag + "; " + widthDiag + "; " + DescribeCutListPropertyNames(cutCpm));
      }

      return true;
    }

    private static string ResolveCutListPropertyName(CustomPropertyManager cutCpm, string[] candidates)
    {
      if (cutCpm == null || candidates == null)
        return null;

      try
      {
        string[] names = cutCpm.GetNames() as string[];
        if (names != null)
        {
          for (int c = 0; c < candidates.Length; c++)
          {
            string wanted = candidates[c];
            for (int i = 0; i < names.Length; i++)
            {
              if (string.Equals(names[i], wanted, StringComparison.OrdinalIgnoreCase))
                return names[i];
            }
          }

          for (int c = 0; c < candidates.Length; c++)
          {
            string wanted = candidates[c];
            for (int i = 0; i < names.Length; i++)
            {
              string n = names[i] ?? string.Empty;
              if (n.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                return names[i];
            }
          }
        }
      }
      catch
      {
      }

      return candidates.Length > 0 ? candidates[0] : null;
    }

    /// <summary>
    /// Предпочитает сырое значение cut-list (как CodeStack), иначе формулу на локализованное имя,
    /// иначе <c>SW-Bounding Box …</c>.
    /// </summary>
    private static string BuildPreferredCutListLink(
        CustomPropertyManager cutCpm,
        string cutListPropertyName,
        string swEnglishFormulaName,
        string cutListName,
        string fileName,
        out string diagnostic)
    {
      diagnostic = cutListPropertyName ?? string.Empty;
      string raw;
      string resolved;
      if (TryReadCutListRawAndResolved(cutCpm, cutListPropertyName, out raw, out resolved))
      {
        diagnostic = cutListPropertyName + " raw=\"" + TruncateForLog(raw) + "\" res=\"" +
                     TruncateForLog(resolved) + "\"";
        if (VelumBlankSizeLinkRules.LooksLikeLink(raw))
          return raw.Trim();
      }

      // Локализованное имя свойства cut-list (русская SW).
      string localizedFormula = BuildCutListFormula(cutListPropertyName, cutListName, fileName);
      if (!string.IsNullOrWhiteSpace(localizedFormula))
        return localizedFormula;

      return BuildCutListFormula(swEnglishFormulaName, cutListName, fileName);
    }

    private static string TruncateForLog(string value)
    {
      string t = value ?? string.Empty;
      if (t.Length <= 80)
        return t;
      return t.Substring(0, 80) + "…";
    }

    private static bool TryResolveThicknessLink(
        ModelDoc2 modelDoc,
        CustomPropertyManager cutCpm,
        string cutListName,
        string fileName,
        out string thicknessLink,
        out string error)
    {
      thicknessLink = null;
      error = string.Empty;

      Feature sheetMetal = TryFindSheetMetalFeature(modelDoc);
      if (sheetMetal != null)
      {
        string featureName = (sheetMetal.Name ?? string.Empty).Trim();
        if (featureName.Length > 0 && !string.IsNullOrWhiteSpace(fileName))
        {
          // Русская SW: "Толщина@Листовой металл1@Part.SLDPRT" (не Thickness@… без файла).
          thicknessLink = "\"" + "Толщина@" + featureName + "@" + fileName + "\"";
          return true;
        }
      }

      string thicknessPropName = ResolveCutListPropertyName(
          cutCpm,
          new[] { CutListThicknessRu, CutListThicknessEn });
      if (!string.IsNullOrWhiteSpace(thicknessPropName))
      {
        thicknessLink = BuildPreferredCutListLink(
            cutCpm,
            thicknessPropName,
            SwFormulaThickness,
            cutListName,
            fileName,
            out _);
        if (!string.IsNullOrWhiteSpace(thicknessLink))
          return true;
      }

      thicknessLink = BuildCutListFormula(SwFormulaThickness, cutListName, fileName);
      if (string.IsNullOrWhiteSpace(thicknessLink))
      {
        error = "thickness_link_unavailable";
        return false;
      }

      return true;
    }

    private static string BuildCutListFormula(string swPropertyName, string cutListName, string fileName)
    {
      return "\"" + swPropertyName + "@@@" + cutListName + "@" + fileName + "\"";
    }

    private static string TryGetPartFileNameWithExtension(ModelDoc2 modelDoc)
    {
      try
      {
        string path = modelDoc?.GetPathName();
        if (string.IsNullOrWhiteSpace(path) || !VelumPathExists.FileExists(path))
          return null;

        return Path.GetFileName(path);
      }
      catch
      {
        return null;
      }
    }

    private static Feature TryFindSheetMetalFeature(ModelDoc2 modelDoc)
    {
      if (modelDoc == null)
        return null;

      try
      {
        Feature feature = modelDoc.FirstFeature() as Feature;
        while (feature != null)
        {
          string typeName = TryGetFeatureTypeName(feature);
          if (string.Equals(typeName, "SheetMetal", StringComparison.OrdinalIgnoreCase))
            return feature;

          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch
      {
      }

      return null;
    }

    // ─── Нелистовые детали: штатная фича «Граничная рамка» (Bounding Box, SW 2018+) ───

    /// <summary>
    /// Нелистовая деталь: создать/найти штатную фичу «Граничная рамка» и записать
    /// Толщина/Ширина/Длина живыми ссылками на её габариты по возрастанию размера
    /// (минимальный → Толщина, средний → Ширина, максимальный → Длина).
    /// </summary>
    private static EnsureStatus TryEnsureSolidBodyPart(
        ModelDoc2 modelDoc,
        string overwrite,
        string configParameter,
        out string message)
    {
      message = string.Empty;

      if (!VelumDxfPartGeometryHelper.HasSolidBodies(modelDoc))
      {
        message = "skipped_no_solid_bodies";
        return EnsureStatus.SkippedNoSolidBodies;
      }

      string mode = NormalizeOverwrite(overwrite);
      if (string.Equals(mode, "never", StringComparison.OrdinalIgnoreCase))
      {
        message = "overwrite_never";
        return EnsureStatus.Unchanged;
      }

      IReadOnlyList<string> writeConfigs = ResolveWriteConfigurationKeys(modelDoc, configParameter);
      if (writeConfigs.Count == 0)
      {
        message = "no_write_configs";
        return EnsureStatus.Failed;
      }

      if (!TryEnsureBoundingBoxFeature(modelDoc, out Feature boxFeat, out string boxError))
      {
        message = string.IsNullOrWhiteSpace(boxError)
            ? "bounding_box_unavailable"
            : boxError;
        return EnsureStatus.Failed;
      }

      string boxName = (boxFeat?.Name ?? string.Empty).Trim();
      string fileName = TryGetPartFileNameWithExtension(modelDoc);
      if (string.IsNullOrWhiteSpace(boxName))
      {
        message = "bounding_box_name_empty";
        return EnsureStatus.Failed;
      }

      if (string.IsNullOrWhiteSpace(fileName))
      {
        message = "part_not_saved";
        return EnsureStatus.Failed;
      }

      ResolveBoundingBoxDimensionOrder(
          boxFeat,
          out string thicknessProp,
          out string widthProp,
          out string lengthProp);

      bool anyWritten = false;
      bool anyFailed = false;
      var log = new StringBuilder();

      VelumExportDocumentationGeometryStampHelper.RunWithGeometryPendingStampSyncSuppressed(() =>
      {
        bool writeToDocumentOnly =
            writeConfigs.Count == 1 && string.IsNullOrEmpty(writeConfigs[0]);
        if (!writeToDocumentOnly)
          TryClearDocumentBlankSizeProperties(modelDoc, log);

        for (int i = 0; i < writeConfigs.Count; i++)
        {
          string configKey = writeConfigs[i];
          CustomPropertyManager cpm = TryGetConfigurationPropertyManager(modelDoc, configKey);
          if (cpm == null)
          {
            anyFailed = true;
            log.Append("cpm_fail:").Append(configKey).Append("; ");
            continue;
          }

          string scopeTag = string.IsNullOrEmpty(configKey) ? "document" : configKey;
          log.Append('[').Append(scopeTag).Append("] ");

          if (!TryWritePropertyIfNeeded(
                  cpm,
                  VelumBlankSizeProperties.Thickness,
                  BuildBoundingBoxLink(thicknessProp, boxName, configKey, fileName),
                  mode,
                  ref anyWritten,
                  ref anyFailed,
                  log))
            return;

          if (!TryWritePropertyIfNeeded(
                  cpm,
                  VelumBlankSizeProperties.Length,
                  BuildBoundingBoxLink(lengthProp, boxName, configKey, fileName),
                  mode,
                  ref anyWritten,
                  ref anyFailed,
                  log))
            return;

          TryWritePropertyIfNeeded(
              cpm,
              VelumBlankSizeProperties.Width,
              BuildBoundingBoxLink(widthProp, boxName, configKey, fileName),
              mode,
              ref anyWritten,
              ref anyFailed,
              log);
        }

        // Rebuild внутри suppress: иначе GetUpdateStamp/pending → ложный DXF IsOutdated.
        if (anyWritten && !anyFailed)
          TryForceRebuild(modelDoc);
      });

      if (anyFailed)
      {
        message = log.Length > 0 ? log.ToString() : "write_failed";
        return EnsureStatus.Failed;
      }

      if (anyWritten)
      {
        // Свойства изменены — проба LinksOk пересоберётся на ближайшем пульсе (случай 82, CB3).
        VelumSolidProbeRefreshPlanner.MarkStale(VelumSolidProbeCategory.BlankSize);
        message = log.Length > 0 ? log.ToString() : "applied";
        return EnsureStatus.Applied;
      }

      message = "unchanged";
      return EnsureStatus.Unchanged;
    }

    // ─── Сборка: та же штатная фича «Граничная рамка», запись в document CPM ───

    /// <summary>
    /// Сборка: создать/найти штатную фичу «Граничная рамка» и записать в свойства
    /// самого документа сборки (главная вкладка) Высота/Ширина/Длина живыми ссылками
    /// на габариты рамки по возрастанию размера (min → Высота, mid → Ширина, max → Длина).
    /// Подсборки обрабатываются отдельно (открыть и вызвать ensure для них).
    /// </summary>
    private static EnsureStatus TryEnsureAssembly(
        ModelDoc2 modelDoc,
        string overwrite,
        out string message)
    {
      message = string.Empty;

      if (!HasAssemblyComponents(modelDoc))
      {
        message = "skipped_no_components";
        return EnsureStatus.SkippedNoSolidBodies;
      }

      string mode = NormalizeOverwrite(overwrite);
      if (string.Equals(mode, "never", StringComparison.OrdinalIgnoreCase))
      {
        message = "overwrite_never";
        return EnsureStatus.Unchanged;
      }

      if (!TryEnsureBoundingBoxFeature(modelDoc, out Feature boxFeat, out string boxError))
      {
        message = string.IsNullOrWhiteSpace(boxError)
            ? "bounding_box_unavailable"
            : boxError;
        return EnsureStatus.Failed;
      }

      string boxName = (boxFeat?.Name ?? string.Empty).Trim();
      string fileName = TryGetPartFileNameWithExtension(modelDoc);
      if (string.IsNullOrWhiteSpace(boxName))
      {
        message = "bounding_box_name_empty";
        return EnsureStatus.Failed;
      }

      if (string.IsNullOrWhiteSpace(fileName))
      {
        message = "assembly_not_saved";
        return EnsureStatus.Failed;
      }

      ResolveBoundingBoxDimensionOrder(
          boxFeat,
          out string minHeightProp,
          out string midWidthProp,
          out string maxLengthProp);

      // Ссылка на свойство фичи обязана содержать сегмент конфигурации
      // ("<свойство>@@@<фича>@@<конфигурация>@<файл>"): без него SolidWorks не резолвит
      // её даже в главной вкладке документа сборки — поля оставались пустыми
      // (случай 81, CB3). У детали конфигурация всегда есть в writeConfigs, поэтому
      // там ссылки подставлялись.
      string linkConfig =
          VelumRecipeSolidWorksCustomProperties.ResolveConfigurationKey(modelDoc, "active");

      CustomPropertyManager docCpm = TryGetConfigurationPropertyManager(modelDoc, string.Empty);
      if (docCpm == null)
      {
        message = "cpm_fail:document";
        return EnsureStatus.Failed;
      }

      // CPM активной конфигурации — целевая вкладка, если свойство уже объявлено на вкладке
      // «Конфигурация» (SolidWorks перекрывает им document-значение → в отчётах было бы пусто).
      CustomPropertyManager configCpm = string.IsNullOrEmpty(linkConfig)
          ? null
          : TryGetConfigurationPropertyManager(modelDoc, linkConfig);

      bool anyWritten = false;
      bool anyFailed = false;
      var log = new StringBuilder();

      VelumExportDocumentationGeometryStampHelper.RunWithGeometryPendingStampSyncSuppressed(() =>
      {
        log.Append("[assembly] ");

        if (!TryWriteAssemblyLink(
                docCpm,
                configCpm,
                VelumBlankSizeProperties.AssemblyHeight,
                BuildBoundingBoxLink(minHeightProp, boxName, linkConfig, fileName),
                mode,
                ref anyWritten,
                ref anyFailed,
                log))
          return;

        if (!TryWriteAssemblyLink(
                docCpm,
                configCpm,
                VelumBlankSizeProperties.AssemblyWidth,
                BuildBoundingBoxLink(midWidthProp, boxName, linkConfig, fileName),
                mode,
                ref anyWritten,
                ref anyFailed,
                log))
          return;

        TryWriteAssemblyLink(
            docCpm,
            configCpm,
            VelumBlankSizeProperties.AssemblyLength,
            BuildBoundingBoxLink(maxLengthProp, boxName, linkConfig, fileName),
            mode,
            ref anyWritten,
            ref anyFailed,
            log);

        // Rebuild внутри suppress: иначе GetUpdateStamp/pending → ложный DXF IsOutdated.
        if (anyWritten && !anyFailed)
          TryForceRebuild(modelDoc);

        // Случай 86: служебный rebuild поднял GetUpdateStamp и пометил компоненты грязными
        // (regen-каскад) без правки их геометрии. Фиксируем отпечатки геометрии компонентов,
        // чтобы Save сборки не писал им DXF-pending (иначе чертежи деталей ложно устаревают).
        if (anyWritten && !anyFailed)
          VelumExportDocumentationGeometryStampHelper.CaptureAssemblyComponentFingerprintsAfterServiceRebuild(
              modelDoc as AssemblyDoc);
      });

      if (anyFailed)
      {
        message = log.Length > 0 ? log.ToString() : "write_failed";
        return EnsureStatus.Failed;
      }

      if (anyWritten)
      {
        // Свойства изменены — проба LinksOk пересоберётся на ближайшем пульсе (случай 82, CB3).
        VelumSolidProbeRefreshPlanner.MarkStale(VelumSolidProbeCategory.BlankSize);
        // Расчёт габарита поднял GetUpdateStamp сборки — иначе чертёж сборки ложно помечался бы
        // устаревшим по модели. Переснимаем ModelGeometryStamp сборки и PdfModelStampAtExport
        // связанного чертежа сборки (вне suppression-контура: это правка реестра, не COM-событие).
        Velum.UI.ProductRegistry.VelumProductRegistryExportMetaSync
            .TryResyncAssemblyDrawingPdfStampAfterBlankSize(modelDoc);
        message = log.Length > 0 ? log.ToString() : "applied";
        return EnsureStatus.Applied;
      }

      message = "unchanged";
      return EnsureStatus.Unchanged;
    }

    /// <summary>
    /// Есть ли в сборке учитываемые компоненты (не suppressed / не Envelope). Пустая или
    /// полностью подавленная сборка — габарит считать не по чему.
    /// </summary>
    internal static bool HasAssemblyComponents(ModelDoc2 modelDoc)
    {
      if (modelDoc == null)
        return false;

      try
      {
        AssemblyDoc assemblyDoc = modelDoc as AssemblyDoc;
        if (assemblyDoc == null)
          return false;

        object[] components = assemblyDoc.GetComponents(true) as object[];
        if (components == null || components.Length == 0)
          return false;

        for (int i = 0; i < components.Length; i++)
        {
          Component2 comp = components[i] as Component2;
          if (comp == null)
            continue;

          if (IsAssemblyComponentCounted(comp))
            return true;
        }

        return false;
      }
      catch
      {
        return false;
      }
    }

    private static bool IsAssemblyComponentCounted(Component2 comp)
    {
      try
      {
        if (comp.IsSuppressed())
          return false;
      }
      catch
      {
        return false;
      }

      try
      {
        if (comp.IsEnvelope())
          return false;
      }
      catch
      {
        return false;
      }

      return true;
    }

    /// <summary>
    /// Проверка валидности ссылок Высота/Ширина/Длина сборки на главной вкладке документа
    /// (активная конфигурация для сборки не используется — свойства живут в document CPM).
    /// </summary>
    internal static bool TryEvaluateAssemblyLinksValidity(
        ModelDoc2 assemblyModel,
        out bool allValid,
        out string detail)
    {
      allValid = false;
      detail = string.Empty;
      if (assemblyModel == null)
        return false;

      CustomPropertyManager docCpm = TryGetConfigurationPropertyManager(assemblyModel, string.Empty);
      if (docCpm == null)
      {
        detail = "CPM документа недоступен";
        return false;
      }

      // Читаем из той же вкладки, куда пишется ссылка (случай записи в конфигурацию): если
      // свойство объявлено на вкладке конфигурации — SolidWorks отдаёт её значение, и метрика
      // должна оценивать именно его, иначе «LinksOk» залипнет (document заполнен, config пуст).
      string activeConfig =
          VelumRecipeSolidWorksCustomProperties.ResolveConfigurationKey(assemblyModel, "active");
      CustomPropertyManager configCpm = string.IsNullOrEmpty(activeConfig)
          ? null
          : TryGetConfigurationPropertyManager(assemblyModel, activeConfig);

      var problems = new List<string>();
      if (!IsPropertyLinkValid(
              AssemblyLinkTargetsConfiguration(configCpm, VelumBlankSizeProperties.AssemblyHeight)
                  ? configCpm : docCpm,
              VelumBlankSizeProperties.AssemblyHeight,
              out string hProblem))
        problems.Add(hProblem);
      if (!IsPropertyLinkValid(
              AssemblyLinkTargetsConfiguration(configCpm, VelumBlankSizeProperties.AssemblyWidth)
                  ? configCpm : docCpm,
              VelumBlankSizeProperties.AssemblyWidth,
              out string wProblem))
        problems.Add(wProblem);
      if (!IsPropertyLinkValid(
              AssemblyLinkTargetsConfiguration(configCpm, VelumBlankSizeProperties.AssemblyLength)
                  ? configCpm : docCpm,
              VelumBlankSizeProperties.AssemblyLength,
              out string lProblem))
        problems.Add(lProblem);

      if (problems.Count > 0)
      {
        detail = string.Join("; ", problems);
        allValid = false;
        return true;
      }

      allValid = true;
      return true;
    }

    /// <summary>
    /// Находит существующую фичу «Граничная рамка» или создаёт её штатным средством SW
    /// (<c>CreateDefinition(swFmBoundingBox)</c> + <c>CreateFeature</c>, как эталонный макрос).
    /// </summary>
    private static bool TryEnsureBoundingBoxFeature(
        ModelDoc2 modelDoc,
        out Feature boxFeat,
        out string error)
    {
      boxFeat = null;
      error = string.Empty;
      try
      {
        boxFeat = TryFindBoundingBoxFeature(modelDoc);
        if (boxFeat != null)
          return true;

        modelDoc.ClearSelection2(true);

        FeatureManager featureManager = modelDoc.FeatureManager;
        if (featureManager == null)
        {
          error = "feature_manager_unavailable";
          return false;
        }

        object definition = featureManager.CreateDefinition((int)swFeatureNameID_e.swFmBoundingBox);
        IBoundingBoxFeatureData boxData = definition as IBoundingBoxFeatureData;
        if (boxData == null)
        {
          error = "bounding_box_definition_null";
          return false;
        }

        // Как в эталонном макросе: видимые твёрдые тела, ориентация рамки — по эталонной грани/плоскости (1).
        boxData.IncludeHiddenBodies = false;
        boxData.IncludeSurfaces = false;
        boxData.ReferenceFaceOrPlane = 1;

        boxFeat = featureManager.CreateFeature(boxData);
        try
        {
          modelDoc.ClearSelection2(true);
        }
        catch
        {
        }

        if (boxFeat == null)
        {
          error = "bounding_box_create_failed";
          return false;
        }

        TryForceRebuild(modelDoc);
        return true;
      }
      catch (Exception ex)
      {
        error = ex.Message;
        Logger.Warning("Velum blank-size bounding box: " + ex.Message);
        return false;
      }
    }

    /// <summary>
    /// Ищет существующую фичу «Граничная рамка»: по имени типа либо по наличию
    /// свойства <c>SW-Total Bounding Box Length</c> в её менеджере свойств.
    /// </summary>
    private static Feature TryFindBoundingBoxFeature(ModelDoc2 modelDoc)
    {
      if (modelDoc == null)
        return null;

      try
      {
        Feature feature = modelDoc.FirstFeature() as Feature;
        while (feature != null)
        {
          string typeName = TryGetFeatureTypeName(feature);
          if (typeName.IndexOf("BoundingBox", StringComparison.OrdinalIgnoreCase) >= 0)
            return feature;

          CustomPropertyManager cpm = null;
          try
          {
            cpm = feature.CustomPropertyManager;
          }
          catch
          {
          }

          if (cpm != null &&
              TryReadCutListResolved(cpm, TotalBoundingLengthCandidates, out _))
            return feature;

          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch
      {
      }

      return null;
    }

    /// <summary>
    /// Определяет, какое свойство рамки писать в Толщина/Ширина/Длина: по возрастанию
    /// значений (min → Толщина, mid → Ширина, max → Длина). Имена свойств берутся
    /// фактические из CPM фичи (русская/английская локализация SW). Если значения
    /// не читаются — именованное сопоставление Length/Width/Thickness.
    /// </summary>
    private static void ResolveBoundingBoxDimensionOrder(
        Feature boxFeat,
        out string thicknessProp,
        out string widthProp,
        out string lengthProp)
    {
      thicknessProp = TotalBoundingThicknessRu;
      widthProp = TotalBoundingWidthRu;
      lengthProp = TotalBoundingLengthRu;

      CustomPropertyManager cpm = null;
      try
      {
        cpm = boxFeat?.CustomPropertyManager;
      }
      catch
      {
      }

      if (cpm == null)
        return;

      bool hasLength = TryReadBoundingBoxValue(
          cpm, TotalBoundingLengthCandidates, TotalBoundingLengthKeywords,
          out string lengthName, out double lengthValue);
      bool hasWidth = TryReadBoundingBoxValue(
          cpm, TotalBoundingWidthCandidates, TotalBoundingWidthKeywords,
          out string widthName, out double widthValue);
      bool hasThickness = TryReadBoundingBoxValue(
          cpm, TotalBoundingThicknessCandidates, TotalBoundingThicknessKeywords,
          out string thicknessName, out double thicknessValue);

      if (hasLength)
        lengthProp = lengthName;
      if (hasWidth)
        widthProp = widthName;
      if (hasThickness)
        thicknessProp = thicknessName;

      if (!hasLength || !hasWidth || !hasThickness)
      {
        Logger.Info(
            "Velum blank-size bounding box: габариты рамки прочитаны не полностью ("
            + "L=" + hasLength + " W=" + hasWidth + " T=" + hasThickness
            + "), используется именованное сопоставление Length/Width/Thickness.");
        return;
      }

      var dims = new[]
      {
        new KeyValuePair<string, double>(thicknessName, thicknessValue),
        new KeyValuePair<string, double>(widthName, widthValue),
        new KeyValuePair<string, double>(lengthName, lengthValue)
      };
      Array.Sort(dims, (a, b) => a.Value.CompareTo(b.Value));

      thicknessProp = dims[0].Key;
      widthProp = dims[1].Key;
      lengthProp = dims[2].Key;
    }

    /// <summary>
    /// Читает значение свойства рамки: сначала по точным кандидатам имён (Ru/En),
    /// затем сканом фактических имён CPM по ключевым словам категории (другая локализация).
    /// </summary>
    private static bool TryReadBoundingBoxValue(
        CustomPropertyManager cpm,
        string[] candidateNames,
        string[] keywords,
        out string actualName,
        out double value)
    {
      actualName = null;
      value = 0;
      if (cpm == null || candidateNames == null)
        return false;

      for (int i = 0; i < candidateNames.Length; i++)
      {
        if (TryReadCutListPropertyResolved(cpm, candidateNames[i], out value))
        {
          actualName = candidateNames[i];
          return true;
        }
      }

      try
      {
        string[] names = cpm.GetNames() as string[];
        if (names != null && keywords != null)
        {
          for (int i = 0; i < names.Length; i++)
          {
            string n = names[i] ?? string.Empty;
            for (int k = 0; k < keywords.Length; k++)
            {
              if (n.IndexOf(keywords[k], StringComparison.OrdinalIgnoreCase) < 0)
                continue;

              if (TryReadCutListPropertyResolved(cpm, n, out value))
              {
                actualName = n;
                return true;
              }
            }
          }
        }
      }
      catch
      {
      }

      return false;
    }

    /// <summary>
    /// Ссылка на свойство фичи «Граничная рамка»:
    /// <c>"SW-Total Bounding Box Length@@@Граничная рамка1@@Конфигурация@Деталь.SLDPRT"</c>.
    /// Для главной вкладки документа (пустая конфигурация) сегмент <c>@@Конфигурация</c> опускается.
    /// </summary>
    private static string BuildBoundingBoxLink(
        string boundingBoxPropertyName,
        string boxFeatureName,
        string configurationName,
        string fileName)
    {
      string config = (configurationName ?? string.Empty).Trim();
      if (config.Length == 0)
        return "\"" + boundingBoxPropertyName + "@@@" + boxFeatureName + "@" + fileName + "\"";

      return "\"" + boundingBoxPropertyName + "@@@" + boxFeatureName + "@@" + config + "@" + fileName + "\"";
    }

    private static bool TryEnsureSheetMetalCutList(
        ModelDoc2 modelDoc,
        out Feature cutListFeat,
        out string error)
    {
      cutListFeat = null;
      error = string.Empty;
      try
      {
        TryForceRebuild(modelDoc);
        TryUpdateAutomaticCutLists(modelDoc);
        TryForceRebuild(modelDoc);

        List<Feature> sheetMetalCutLists = CollectSheetMetalCutLists(modelDoc);
        if (sheetMetalCutLists.Count == 0)
        {
          error = "no_sheet_metal_cut_list";
          return false;
        }

        cutListFeat = sheetMetalCutLists[0];
        return true;
      }
      catch (Exception ex)
      {
        error = ex.Message;
        Logger.Warning("Velum blank-size cut list: " + ex.Message);
        return false;
      }
    }

    private static void TryForceRebuild(ModelDoc2 modelDoc)
    {
      if (modelDoc == null)
        return;

      try
      {
        modelDoc.ForceRebuild3(false);
      }
      catch
      {
        try
        {
          modelDoc.EditRebuild3();
        }
        catch
        {
        }
      }
    }

    private static void TryUpdateAutomaticCutLists(ModelDoc2 modelDoc)
    {
      Feature feature = modelDoc.FirstFeature() as Feature;
      while (feature != null)
      {
        TryUpdateSolidBodyFolderCutList(feature);
        TraverseUpdateCutListSubFeatures(feature);
        feature = feature.GetNextFeature() as Feature;
      }
    }

    private static void TryUpdateSolidBodyFolderCutList(Feature feature)
    {
      if (feature == null)
        return;

      string typeName = TryGetFeatureTypeName(feature);
      if (!string.Equals(typeName, "SolidBodyFolder", StringComparison.OrdinalIgnoreCase))
        return;

      try
      {
        BodyFolder bodyFolder = feature.GetSpecificFeature2() as BodyFolder;
        if (bodyFolder == null)
          return;

        bodyFolder.SetAutomaticCutList(true);
        bodyFolder.SetAutomaticUpdate(true);
        bodyFolder.UpdateCutList();
      }
      catch
      {
      }
    }

    private static void TraverseUpdateCutListSubFeatures(Feature parent)
    {
      try
      {
        Feature child = parent.GetFirstSubFeature() as Feature;
        while (child != null)
        {
          TryUpdateSolidBodyFolderCutList(child);
          TraverseUpdateCutListSubFeatures(child);
          child = child.GetNextSubFeature() as Feature;
        }
      }
      catch
      {
      }
    }

    private static List<Feature> CollectSheetMetalCutLists(ModelDoc2 modelDoc)
    {
      var result = new List<Feature>();
      Feature feature = modelDoc.FirstFeature() as Feature;
      while (feature != null)
      {
        CollectCutListFromFeature(feature, result);
        CollectCutListFromSubFeatures(feature, result);
        feature = feature.GetNextFeature() as Feature;
      }

      return result;
    }

    private static void CollectCutListFromSubFeatures(Feature parent, List<Feature> result)
    {
      try
      {
        Feature child = parent.GetFirstSubFeature() as Feature;
        while (child != null)
        {
          CollectCutListFromFeature(child, result);
          CollectCutListFromSubFeatures(child, result);
          child = child.GetNextSubFeature() as Feature;
        }
      }
      catch
      {
      }
    }

    private static void CollectCutListFromFeature(Feature feature, List<Feature> result)
    {
      if (feature == null)
        return;

      string typeName = TryGetFeatureTypeName(feature);
      if (!string.Equals(typeName, "CutListFolder", StringComparison.OrdinalIgnoreCase))
        return;

      try
      {
        BodyFolder bodyFolder = feature.GetSpecificFeature2() as BodyFolder;
        if (bodyFolder == null)
          return;

        object bodiesObj = bodyFolder.GetBodies();
        object[] bodies = bodiesObj as object[];
        if (bodies == null || bodies.Length == 0)
          return;

        Body2 body = bodies[0] as Body2;
        if (body == null || !body.IsSheetMetal())
          return;

        for (int i = 0; i < result.Count; i++)
        {
          if (ReferenceEquals(result[i], feature))
            return;
        }

        result.Add(feature);
      }
      catch
      {
      }
    }

    private static bool TryReadCutListResolved(
        CustomPropertyManager cutCpm,
        string[] candidateNames,
        out double value)
    {
      value = 0;
      if (cutCpm == null || candidateNames == null)
        return false;

      for (int i = 0; i < candidateNames.Length; i++)
      {
        if (TryReadCutListPropertyResolved(cutCpm, candidateNames[i], out value))
          return true;
      }

      // Fallback: scan names for substring match (локализованные имена).
      try
      {
        string[] names = cutCpm.GetNames() as string[];
        if (names != null)
        {
          for (int i = 0; i < names.Length; i++)
          {
            string n = names[i] ?? string.Empty;
            for (int c = 0; c < candidateNames.Length; c++)
            {
              if (n.IndexOf(candidateNames[c], StringComparison.OrdinalIgnoreCase) < 0)
                continue;

              if (TryReadCutListPropertyResolved(cutCpm, n, out value))
                return true;
            }
          }
        }
      }
      catch
      {
      }

      return false;
    }

    /// <summary>
    /// Читает cut-list свойство по имени напрямую (без обязательного GetNames) —
    /// служебные Bounding Box Length/Width иногда не видны в GetNames до первого Get.
    /// </summary>
    private static bool TryReadCutListPropertyResolved(
        CustomPropertyManager cutCpm,
        string propertyName,
        out double value)
    {
      value = 0;
      if (!TryReadCutListRawAndResolved(cutCpm, propertyName, out _, out string resolved))
        return false;

      return VelumBlankSizeLinkRules.TryParsePositiveNumber(resolved, out value);
    }

    private static bool TryReadCutListRawAndResolved(
        CustomPropertyManager cutCpm,
        string propertyName,
        out string raw,
        out string resolved)
    {
      raw = string.Empty;
      resolved = string.Empty;
      if (cutCpm == null || string.IsNullOrWhiteSpace(propertyName))
        return false;

      try
      {
        string valOut;
        string resolvedValOut;
        cutCpm.Get2(propertyName, out valOut, out resolvedValOut);
        raw = valOut ?? string.Empty;
        resolved = resolvedValOut ?? string.Empty;
        if (string.IsNullOrEmpty(resolved) && !string.IsNullOrEmpty(raw))
          resolved = raw;
        return true;
      }
      catch
      {
      }

      if (VelumRecipeSolidWorksCustomProperties.TryGetRawAndResolved(
              cutCpm,
              propertyName,
              out raw,
              out resolved))
        return true;

      return false;
    }

    private static string TryGetFeatureTypeName(Feature feature)
    {
      if (feature == null)
        return string.Empty;

      try
      {
        string type2 = feature.GetTypeName2();
        if (!string.IsNullOrWhiteSpace(type2))
          return type2;
      }
      catch
      {
      }

      try
      {
        return feature.GetTypeName() ?? string.Empty;
      }
      catch
      {
        return string.Empty;
      }
    }

    private static string NormalizeOverwrite(string overwrite)
    {
      string mode = (overwrite ?? "repair").Trim();
      if (mode.Length == 0)
        return "repair";
      return mode;
    }
  }
}
