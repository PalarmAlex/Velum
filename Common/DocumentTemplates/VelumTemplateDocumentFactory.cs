using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.ReactiveCore;
using Velum.ReactiveCore.Export;
using Velum.SolidHomeostasis;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Создание документов SolidWorks по шаблону каталога и вставка детали-шаблона
  /// в активную сборку с сохранением дерева построения.
  /// </summary>
  /// <remarks>
  /// <c>IAssemblyDoc.InsertNewVirtualPart</c> создаёт ПУСТУЮ виртуальную деталь
  /// (дерево построения шаблона в неё не переносится). Поэтому вставка выполняется в два
  /// шага: документ создаётся из <c>.prtdot</c> через <c>NewDocument</c>, применяются
  /// параметры, деталь сохраняется во временный файл, добавляется в сборку
  /// (<c>AddComponent5</c>) и только затем преобразуется в виртуальную
  /// (<c>IComponent2.MakeVirtual2</c>). Временный файл удаляется после преобразования.
  /// </remarks>
  internal static class VelumTemplateDocumentFactory
  {
    /// <summary>
    /// Создаёт новый документ из шаблона, применяет параметры и активирует его.
    /// </summary>
    /// <param name="sw">COM-объект SolidWorks.</param>
    /// <param name="templatePath">Полный путь к файлу шаблона.</param>
    /// <param name="entry">Запись каталога шаблонов.</param>
    /// <param name="paramValues">Значения геометрических параметров (полное имя размера → значение).</param>
    /// <param name="error">Сообщение об ошибке.</param>
    /// <returns>true — документ создан.</returns>
    internal static bool TryCreateDocument(
        SldWorks sw,
        string templatePath,
        VelumDocumentTemplateEntry entry,
        IDictionary<string, string> paramValues,
        out string error)
    {
      error = null;
      if (sw == null)
      {
        error = "SolidWorks недоступен.";
        return false;
      }

      object newDocObj;
      try
      {
        newDocObj = sw.NewDocument(templatePath, 0, 0d, 0d);
      }
      catch (Exception ex)
      {
        error = "Не удалось создать документ из шаблона: " + ex.Message;
        return false;
      }

      var newDoc = newDocObj as ModelDoc2;
      if (newDoc == null)
      {
        error = "SolidWorks не смог создать документ из шаблона:" + System.Environment.NewLine + templatePath;
        return false;
      }

      // ВАЖНО: активируем документ ДО применения параметров. SetParameterValue на
      // только что созданном из шаблона неактивном документе молча не применяется
      // (SolidWorks игнорирует запись размера, пока документ не стал активным).
      string docName = string.Empty;
      try { docName = newDoc.GetTitle() ?? string.Empty; }
      catch { }

      if (docName.Length > 0)
      {
        int activateErrors = 0;
        try
        {
          sw.ActivateDoc3(docName, true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activateErrors);
        }
        catch (Exception ex)
        {
          Logger.Warning("Velum template: ActivateDoc3 failed for " + docName + " — " + ex.Message);
        }
      }

      int applied = ApplyParameters(newDoc, entry, paramValues);

      // Автоназначение имени КБ (шаг рецепта save_file_name) — сразу при создании
      // документа: иначе остаётся служебное имя шаблона («Деталь1»).
      // TryApplyAutoNameToNewDocument(newDoc, sw);

      Logger.Info("Velum template: документ создан из шаблона " + entry?.TemplateIdTrimmed + " ("
          + docName + "), применено параметров: " + applied);
      return true;
    }

    /// <summary>
    /// Вставляет деталь по шаблону в активную сборку как виртуальный компонент
    /// с сохранением дерева построения шаблона.
    /// </summary>
    /// <param name="sw">COM-объект SolidWorks.</param>
    /// <param name="assemblyDoc">Активная сборка.</param>
    /// <param name="templatePath">Полный путь к файлу шаблона (<c>.prtdot</c>/<c>.sldprt</c>).</param>
    /// <param name="entry">Запись каталога шаблонов.</param>
    /// <param name="paramValues">Значения геометрических параметров (полное имя размера → значение).</param>
    /// <param name="error">Сообщение об ошибке.</param>
    /// <returns>true — компонент вставлен.</returns>
    internal static bool TryInsertPartIntoAssembly(
        SldWorks sw,
        ModelDoc2 assemblyDoc,
        string templatePath,
        VelumDocumentTemplateEntry entry,
        IDictionary<string, string> paramValues,
        out string error)
    {
      error = null;
      if (sw == null || assemblyDoc == null)
      {
        error = "SolidWorks недоступен.";
        return false;
      }

      var asmDoc = assemblyDoc as IAssemblyDoc;
      if (asmDoc == null)
      {
        error = "Активный документ не является сборкой.";
        return false;
      }

      string tempFile = BuildTempPartPath(entry);
      VelumPathExists.TryCreateDirectory(Path.GetDirectoryName(tempFile) ?? string.Empty);
      string assemblyTitle = string.Empty;
      try { assemblyTitle = assemblyDoc.GetTitle() ?? string.Empty; }
      catch { }

      ModelDoc2 partDoc = null;
      try
      {
        // 1. Деталь из шаблона — дерево построения берётся из .prtdot.
        object newDocObj = sw.NewDocument(templatePath, 0, 0d, 0d);
        partDoc = newDocObj as ModelDoc2;
        if (partDoc == null)
        {
          error = "SolidWorks не смог создать деталь из шаблона:" + System.Environment.NewLine + templatePath;
          return false;
        }

        // Активируем деталь перед применением параметров.
        string partTitle = string.Empty;
        try { partTitle = partDoc.GetTitle() ?? string.Empty; }
        catch { }

        if (partTitle.Length > 0)
        {
          int partActivateErrors = 0;
          try
          {
            sw.ActivateDoc3(partTitle, true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref partActivateErrors);
          }
          catch (Exception ex)
          {
            Logger.Warning("Velum template: ActivateDoc3 failed for part " + partTitle + " — " + ex.Message);
          }
        }

        ApplyParameters(partDoc, entry, paramValues);

        // Имя будущего компонента: автоназначение КБ важнее имени шаблона. Подбираем
        // до сохранения во временный файл, чтобы автоимя не попало в имя tmp-файла.
        string autoComponentName = TryResolveAutoBaseName(partDoc);

        // 2. Сохраняем деталь во временный файл — AddComponent5 работает с файлом.
        int saveErrors = 0;
        int saveWarnings = 0;
        bool saved;
        try
        {
          saved = partDoc.SaveAs4(
              tempFile,
              (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
              (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
              ref saveErrors,
              ref saveWarnings);
        }
        catch (Exception ex)
        {
          error = "Не удалось сохранить деталь во временный файл: " + ex.Message;
          return false;
        }

        if (!saved)
        {
          error = "Не удалось сохранить деталь во временный файл (ошибки: " + saveErrors +
                  ", предупреждения: " + saveWarnings + "):" + System.Environment.NewLine + tempFile;
          return false;
        }

        // 3. Возвращаемся в сборку и добавляем компонент.
        int activateErrors = 0;
        if (assemblyTitle.Length > 0)
          sw.ActivateDoc3(assemblyTitle, true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activateErrors);

        Component2 component = asmDoc.AddComponent5(
            tempFile,
            (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig,
            string.Empty,
            false,
            string.Empty,
            0d,
            0d,
            0d);

        if (component == null)
        {
          error = "Не удалось добавить деталь в сборку:" + System.Environment.NewLine + tempFile;
          return false;
        }

        // 4. Только теперь преобразуем компонент в виртуальный — дерево построения
        //    уже перенесено из шаблона, поэтому деталь не пустая.
        bool madeVirtual;
        try
        {
          madeVirtual = component.MakeVirtual2(true);
        }
        catch (Exception ex)
        {
          madeVirtual = false;
          Logger.Warning("Velum template: MakeVirtual2 exception — " + ex.Message);
        }

        if (!madeVirtual)
          Logger.Warning("Velum template: компонент добавлен, но не преобразован в виртуальный");

        // 5. SolidWorks при MakeVirtual2 сам переименовывает компонент в
        //    «Копия <имя временного файла>», а во временном имени сидит Guid
        //    (см. BuildTempPartPath) — дерево сборки засоряется. Возвращаем
        //    читаемое имя: автоназначение КБ, если оно определилось, иначе имя
        //    шаблона, через IComponent2.Name2 (случай 69).
        RenameVirtualComponent(asmDoc, component, entry, autoComponentName);

        Logger.Info("Velum template: деталь " + entry?.TemplateIdTrimmed + " вставлена в сборку " + assemblyTitle);
        return true;
      }
      catch (Exception ex)
      {
        error = "Ошибка вставки детали в сборку: " + ex.Message;
        return false;
      }
      finally
      {
        CloseTemporaryDocument(sw, partDoc, assemblyTitle);
        TryDeleteTemporaryFile(tempFile);
      }
    }

    /// <summary>
    /// Применяет параметры карточки к документу как размеры эскизов
    /// (<c>ModelDocExtension.SetParameterValue</c> в единицах длины документа)
    /// и перестраивает модель. Пользовательские свойства не записываются.
    /// </summary>
    /// <returns>Количество успешно применённых параметров.</returns>
    /// <param name="doc">Документ SolidWorks.</param>
    /// <param name="entry">Запись каталога (источник объявленных типов параметров).</param>
    /// <param name="paramValues">Значения параметров (полное имя размера → значение).</param>
    /// <remarks>
    /// Геометрические параметры имеют полное имя типа <c>D1@Эскиз1</c>. Значение задаётся
    /// в единицах длины документа (по умолчанию миллиметры): <c>GetUnits()[0]</c> читается
    /// один раз и передаётся в <c>SetParameterValue</c>. Нечисловые значения и параметры,
    /// которых нет в геометрии, пропускаются (логируются) — свойства документа не создаются.
    /// Документ только что создан из шаблона и ещё не сохранён, поэтому запись размера
    /// защищена от <c>AccessViolationException</c>/<c>SEHException</c> (см. случай 65).
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    internal static int ApplyParameters(
        ModelDoc2 doc,
        VelumDocumentTemplateEntry entry,
        IDictionary<string, string> paramValues)
    {
      if (doc == null || paramValues == null || paramValues.Count == 0)
        return 0;

      // Единицы длины документа — чтобы перевести значение карточки (мм/ед.) в SystemValue (метры).
      int lengthUnit = VelumTemplateParameterSyncHelper.ReadLengthUnit(doc);

      // Собираем целевые значения: нормализованное полное имя размера → значение в единицах карточки
      // (мм/ед. длины либо градусы для угловых). Перевод в системные единицы — при записи,
      // потому что природа размера (линейный/угловой) известна только у COM-размера (случай 74).
      var targets = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
      foreach (KeyValuePair<string, string> kv in paramValues)
      {
        if (string.IsNullOrWhiteSpace(kv.Key))
          continue;

        string name = VelumTemplateCatalogRules.NormalizeDimensionName(kv.Key.Trim());
        if (name.Length == 0)
          continue;

        string val = (kv.Value ?? string.Empty).Trim();
        double parsed;
        if (!double.TryParse(val,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out parsed)
            && !double.TryParse(val,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.CurrentCulture,
            out parsed))
        {
          Logger.Warning("Velum template: пропущен нечисловой параметр " + name + " = «" + val + "»");
          continue;
        }

        targets[name] = parsed;
      }

      if (targets.Count == 0)
        return 0;

      int applied = 0;
      // Имена, применённые через DisplayDimension-перебор.
      var appliedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          DisplayDimension dispDim = null;
          try { dispDim = feature.GetFirstDisplayDimension() as DisplayDimension; }
          catch { }

          while (dispDim != null)
          {
            Dimension dim = null;
            try { dim = dispDim.GetDimension() as Dimension; }
            catch { }

            if (dim != null)
            {
              string fullName = ReadDimensionFullNameSafe(dim);
              double displayValue;
              if (fullName.Length > 0 && targets.TryGetValue(fullName, out displayValue))
              {
                try
                {
                  // Прямая запись значения размера в системных единицах (SystemValue) работает
                  // и на несохранённом документе из шаблона, в отличие от SetParameterValue.
                  // Для угловых размеров SystemValue — радианы, для линейных — метры (случай 74),
                  // для целочисленных (кол-во позиций массива) — само число без единиц (случай 77).
                  int paramType = ReadDimensionParamTypeSafe(dim);
                  bool angular = VelumTemplateUnitsRules.IsAngularDimensionType(paramType);
                  bool integer = VelumTemplateUnitsRules.IsIntegerDimensionType(paramType);
                  dim.SystemValue = integer
                      ? displayValue
                      : VelumTemplateUnitsRules.ConvertDisplayToSystemValue(
                          displayValue, angular, lengthUnit);
                  applied++;
                  appliedNames.Add(fullName);
                }
                catch (Exception ex)
                {
                  Logger.Warning("Velum template: AV/SEH/COM при задании SystemValue " + fullName + " — " + ex.Message);
                }
              }
            }

            try { dispDim = feature.GetNextDisplayDimension(dispDim) as DisplayDimension; }
            catch { dispDim = null; }
          }

          try { feature = feature.GetNextFeature() as Feature; }
          catch { break; }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: ошибка перебора размеров при применении параметров — " + ex.Message);
      }

      // Параметры листового металла (Толщина@Листовой металл, D1@Листовой металл …) не являются
      // DisplayDimension и не находятся выше — добираем их напрямую по имени (случай 72).
      foreach (KeyValuePair<string, double> target in targets)
      {
        if (appliedNames.Contains(target.Key))
          continue;

        if (TryApplyNonDisplayedParameter(doc, target.Key, target.Value, lengthUnit))
          applied++;
        else
          Logger.Warning("Velum template: параметр «" + target.Key + "» не применён (не DisplayDimension).");
      }

      if (applied == 0)
      {
        Logger.Warning("Velum template: 0 параметров применено — деталь создана с дефолтными размерами.");
        return 0;
      }

      try
      {
        doc.EditRebuild3();
      }
      catch
      {
      }

      return applied;
    }

    /// <summary>
    /// Применяет параметр, недоступный как DisplayDimension (размеры листового металла,
    /// именованные параметры уравнений): сначала прямая запись <c>SystemValue</c> через
    /// <c>ModelDoc2.Parameter</c>, при неудаче — <c>SetParameterValue</c> в единицах карточки.
    /// </summary>
    /// <param name="doc">Документ SolidWorks.</param>
    /// <param name="name">Нормализованное полное имя размера (<c>Толщина@Листовой металл</c>).</param>
    /// <param name="displayValue">Значение в единицах карточки (единицы длины либо градусы).</param>
    /// <param name="lengthUnit">Единицы длины документа (<c>swLengthUnit_e</c>).</param>
    /// <returns>true — значение записано.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryApplyNonDisplayedParameter(
        ModelDoc2 doc, string name, double displayValue, int lengthUnit)
    {
      double unitFactor = VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
      if (unitFactor <= 0d)
        unitFactor = 1000.0;

      // Именованные параметры листа (Толщина@…, Радиус гиба@…, K-фактор@…) не являются
      // размерами: Parameter/SetParameterValue их не принимают — пишем через определение
      // фичи листового металла (GetDefinition → ModifyDefinition), случай 73.
      // Метод-обёртка принимает системные метры, поэтому переводим единицы карточки обратно.
      string sheetMetalError;
      if (VelumTemplateParameterSyncHelper.TryApplySheetMetalFeatureFromMeters(
          doc, name, displayValue / unitFactor, lengthUnit, out sheetMetalError))
        return true;
      if (!string.IsNullOrEmpty(sheetMetalError))
        Logger.Warning("Velum template: " + sheetMetalError);

      // Путь 1: прямая запись SystemValue (надёжна на несохранённом документе — E112).
      try
      {
        Dimension dim = null;
        try { dim = doc.Parameter(name) as Dimension; }
        catch (Exception probeEx)
        {
          Logger.Warning("Velum template: Parameter «" + name + "» — " + probeEx.Message);
        }

        if (dim != null)
        {
          try
          {
            int paramType = ReadDimensionParamTypeSafe(dim);
            bool angular = VelumTemplateUnitsRules.IsAngularDimensionType(paramType);
            bool integer = VelumTemplateUnitsRules.IsIntegerDimensionType(paramType);
            // Счётный (целочисленный) размер безразмерен — пишем число как есть (случай 77).
            dim.SystemValue = integer
                ? displayValue
                : VelumTemplateUnitsRules.ConvertDisplayToSystemValue(
                    displayValue, angular, lengthUnit);
            return true;
          }
          catch (Exception sysEx)
          {
            Logger.Warning("Velum template: AV/SEH/COM при SystemValue " + name + " — " + sysEx.Message);
            // Откат к SetParameterValue.
          }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: ошибка пути Parameter/SystemValue " + name + " — " + ex.Message);
      }

      // Путь 2: SetParameterValue принимает значения в единицах документа; для углового
      // размера единицы — градусы (swDEGREES), для линейного — единицы длины документа.
      try
      {
        ModelDocExtension ext = doc.Extension;
        if (ext == null)
          return false;

        int angleUnitDegrees = (int)swAngleUnit_e.swDEGREES;
        int setResult = ext.SetParameterValue(name, displayValue, angleUnitDegrees);
        if (setResult != 0)
          setResult = ext.SetParameterValue(name, displayValue, lengthUnit);
        if (setResult == 0)
          return true;
        Logger.Warning("Velum template: SetParameterValue «" + name + "» вернул " + setResult);
        return false;
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: AV/SEH/COM при SetParameterValue " + name + " — " + ex.Message);
        return false;
      }
    }

    /// <summary>
    /// Безопасно читает тип размера (<c>Dimension.GetType()</c> → <c>swDimensionParamType_e</c>);
    /// при сбое — <c>swDimensionParamTypeUnknown</c>.
    /// </summary>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static int ReadDimensionParamTypeSafe(Dimension dim)
    {
      if (dim == null)
        return VelumTemplateUnitsRules.SwDimensionParamTypeUnknown;

      try
      {
        return dim.GetType();
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: AV/SEH при GetType размера — " + ex.Message);
        return VelumTemplateUnitsRules.SwDimensionParamTypeUnknown;
      }
    }

    /// <summary>Безопасно читает полное имя размера (<c>D1@Эскиз1</c>) у живого документа.</summary>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static string ReadDimensionFullNameSafe(Dimension dim)
    {
      try
      {
        string full = dim.FullName;
        if (!string.IsNullOrWhiteSpace(full))
          return VelumTemplateCatalogRules.NormalizeDimensionName(full.Trim());
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: AV/SEH при чтении FullName размера — " + ex.Message);
      }

      try
      {
        string n = dim.Name ?? string.Empty;
        return n.Trim();
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Назначает новому документу по шаблону автоимя из обученной последовательности КБ
    /// (<see cref="VelumFileNameSequenceState"/>), чтобы документ не остался с именем
    /// шаблона. Для чертежей и при необученной последовательности ничего не делает.
    /// </summary>
    /// <param name="doc">Только что созданный документ.</param>
    /// <param name="sw">COM-объект SolidWorks (запасной путь <c>SetPromptFilename2</c>).</param>
    private static void TryApplyAutoNameToNewDocument(ModelDoc2 doc, SldWorks sw)
    {
      if (doc == null)
        return;

      try
      {
        VelumSolidDocumentKind kind = VelumFileNameSequenceState.ClassifyDocumentKind(doc);
        if (kind != VelumSolidDocumentKind.Part && kind != VelumSolidDocumentKind.Assembly)
          return;
        if (!VelumFileNameSequenceState.IsReadyForDocumentKind(kind))
          return;
        if (VelumFileNameSequenceState.WasAutoNameAppliedToDocument(doc))
          return;

        string baseName;
        string suffix;
        if (!VelumFileNameSequenceState.TryResolveNextBaseName(kind, out baseName, out suffix)
            || string.IsNullOrWhiteSpace(baseName))
          return;

        if (VelumFileNameSequenceState.DocumentBaseNameMatches(doc, baseName))
        {
          VelumFileNameSequenceState.CommitSuffix(kind, suffix);
          VelumFileNameSequenceState.MarkAutoNameAppliedToDocument(doc);
          return;
        }

        string extension = VelumSolidWorksSaveFileNameHelper.TryGetDefaultExtension(doc);
        if (!VelumSolidWorksSaveFileNameHelper.TrySetSuggestedSaveFileName(doc, sw, baseName, extension))
        {
          Logger.Warning("Velum template: не удалось назначить автоимя «" + baseName + "» новому документу");
          return;
        }

        VelumFileNameSequenceState.CommitSuffix(kind, suffix);
        VelumFileNameSequenceState.MarkAutoNameAppliedToDocument(doc);
        Logger.Info("Velum template: новому документу назначено автоимя «" + baseName + "»");
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: автоназначение имени документа — " + ex.Message);
      }
    }

    /// <summary>
    /// Подбирает автоназначенное имя новой детали/сборки по обученной последовательности КБ
    /// и фиксирует израсходованный суффикс.
    /// </summary>
    /// <param name="doc">Созданный из шаблона документ (определяет тип документа).</param>
    /// <returns>Базовое имя без расширения либо null, если автоназначение недоступно.</returns>
    private static string TryResolveAutoBaseName(ModelDoc2 doc)
    {
      if (doc == null)
        return null;

      try
      {
        VelumSolidDocumentKind kind = VelumFileNameSequenceState.ClassifyDocumentKind(doc);
        if (kind != VelumSolidDocumentKind.Part && kind != VelumSolidDocumentKind.Assembly)
          return null;
        if (!VelumFileNameSequenceState.IsReadyForDocumentKind(kind))
          return null;

        string baseName;
        string suffix;
        if (!VelumFileNameSequenceState.TryResolveNextBaseName(kind, out baseName, out suffix)
            || string.IsNullOrWhiteSpace(baseName))
          return null;

        VelumFileNameSequenceState.CommitSuffix(kind, suffix);
        Logger.Info("Velum template: автоимя новой детали «" + baseName + "»");
        return baseName;
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: автоназначение имени детали — " + ex.Message);
        return null;
      }
    }

    /// <summary>Путь временного файла детали (уникальный на вставку).</summary>
    private static string BuildTempPartPath(VelumDocumentTemplateEntry entry)
    {
      string name = entry == null ? "template" : entry.TemplateIdTrimmed;
      if (name.Length == 0)
        name = "template";
      foreach (char invalid in Path.GetInvalidFileNameChars())
        name = name.Replace(invalid, '_');

      string dir = Path.Combine(Path.GetTempPath(), "VelumTemplates");
      return Path.Combine(dir, name + "_" + Guid.NewGuid().ToString("N") + ".sldprt");
    }

    /// <summary>
    /// Переименовывает виртуальный компонент в читаемое имя.
    /// SolidWorks при <c>MakeVirtual2</c> ставит имя «Копия
    /// &lt;имя временного файла&gt;», а во временном имени сидит Guid
    /// (см. <see cref="BuildTempPartPath">BuildTempPartPath</see>) — дерево
    /// сборки засоряется. Имя берётся из автоназначения КБ (если оно определилось),
    /// иначе из отображаемого имени записи каталога; при коллизии получает суффикс
    /// «-2», «-3» … Ошибка переименования не отменяет вставку.
    /// </summary>
    /// <param name="asmDoc">Активная сборка.</param>
    /// <param name="component">Вставленный компонент.</param>
    /// <param name="entry">Запись каталога шаблонов (запасное имя).</param>
    /// <param name="autoBaseName">Автоназначенное имя новой детали или null.</param>
    private static void RenameVirtualComponent(
        IAssemblyDoc asmDoc,
        Component2 component,
        VelumDocumentTemplateEntry entry,
        string autoBaseName)
    {
      try
      {
        string baseName = VelumTemplateCatalogRules.ResolveVirtualComponentBaseName(
            autoBaseName, entry?.DisplayNameTrimmed, entry?.TemplateIdTrimmed);

        var taken = new List<string>();
        try
        {
          object[] components = asmDoc.GetComponents(false) as object[];
          if (components != null)
          {
            foreach (object obj in components)
            {
              var comp = obj as Component2;
              if (comp == null) continue;
              try { if (!ReferenceEquals(comp, component)) taken.Add(comp.Name2); }
              catch { }
            }
          }
        }
        catch (Exception ex)
        {
          Logger.Warning("Velum template: GetComponents для уникального имени — " + ex.Message);
        }

        string desired = VelumTemplateCatalogRules.BuildUniqueVirtualComponentName(baseName, taken);
        component.Name2 = desired;
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: не удалось переименовать виртуальный компонент — " + ex.Message);
      }
    }

    /// <summary>
    /// Закрывает временный документ детали, если он ещё открыт, и активирует сборку.
    /// </summary>
    private static void CloseTemporaryDocument(SldWorks sw, ModelDoc2 partDoc, string assemblyTitle)
    {
      if (sw == null || partDoc == null)
        return;

      try
      {
        string title = partDoc.GetTitle();
        if (!string.IsNullOrEmpty(title))
          sw.CloseDoc(title);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: CloseDoc temporary part — " + ex.Message);
      }

      if (string.IsNullOrEmpty(assemblyTitle))
        return;

      try
      {
        int errors = 0;
        sw.ActivateDoc3(assemblyTitle, true, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref errors);
      }
      catch
      {
      }
    }

    /// <summary>
    /// Удаляет временный файл детали. Проверка и удаление — вне UI-потока
    /// (<see cref="VelumPathExists"/>), чтобы недоступный %TEMP% не вешал SolidWorks.
    /// </summary>
    private static void TryDeleteTemporaryFile(string path)
    {
      if (string.IsNullOrEmpty(path))
        return;

      try
      {
        if (VelumPathExists.FileExists(path))
          File.Delete(path);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template: не удалось удалить временный файл " + path + " — " + ex.Message);
      }
    }
  }
}
