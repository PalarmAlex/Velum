using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using ISIDA.Common;
using Velum.Configuration;
using Velum.ReactiveCore;
using Velum.ReactiveCore.Export;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Синхронизация параметров карточки шаблона с параметрами файла шаблона SolidWorks.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Карточка шаблона (<see cref="VelumDocumentTemplateEntry"/>) хранит список параметров
  /// в JSON-каталоге. Файл шаблона (<c>*.prtdot</c>, <c>*.asmdot</c>, <c>*.drwdot</c>)
  /// содержит собственные параметры — Custom Properties и размеры эскизов (типа
  /// <c>D1@Эскиз1</c>), которые SolidWorks автоматически связывает с геометрией детали.
  /// </para>
  /// <para>
  /// Данный класс обеспечивает двустороннюю синхронизацию:
  /// </para>
  /// <list type="bullet">
  ///   <item><description>Чтение параметров из файла шаблона в карточку (при привязке файла).</description></item>
  ///   <item><description>Запись изменённых значений из карточки обратно в файл шаблона (при сохранении).</description></item>
  /// </list>
  /// <para>
  /// Все COM-вызовы выполняются на UI-потоке SolidWorks (см. AGENTS.md, раздел «COM SolidWorks PIА / COM»).
  /// Файл шаблона открывается только для чтения при чтении параметров; для записи
  /// используется обычный <c>OpenDoc6</c> с последующим <c>Save</c>.
  /// </para>
  /// <para>
  /// Сигнатуры COM-интерфейсов проверены по метаданным PIA проекта
  /// (Xarial.XCad.SolidWorks 0.8.1, net461, PIA 32.x):
  /// <list type="bullet">
  ///   <item><description>Размеры перебираются через <c>Feature.GetFirstDisplayDimension()</c> и <c>Feature.GetNextDisplayDimension()</c>.</description></item>
  ///   <item><description><c>Dimension.Name</c> — property (get/set), <c>Dimension.SystemValue</c> — property (get/set).</description></item>
  ///   <item><description><c>CustomPropertyManager.Set2(name, value)</c> — 2 параметра; <c>Add3(name, propType, value, options)</c> — для создания нового свойства.</description></item>
  /// </list>
  /// </para>
  /// </remarks>
  internal static class VelumTemplateParameterSyncHelper
  {
    /// <summary>
    /// Читает параметры из файла шаблона SolidWorks (Custom Properties + размеры эскизов).
    /// </summary>
    /// <param name="sw">Экземпляр SolidWorks.</param>
    /// <param name="fullPath">Полный путь к файлу шаблона.</param>
    /// <param name="parameters">Список прочитанных параметров (пустой при ошибке).</param>
    /// <param name="error">Сообщение об ошибке или <c>null</c>.</param>
    /// <returns>true — параметры успешно прочитаны.</returns>
    /// <remarks>
    /// Файл шаблона открывается как документ (<c>OpenDoc6</c>), затем закрывается без сохранения.
    /// Читаются:
    /// <list type="number">
    ///   <item><description>Custom Properties документа (<c>CustomPropertyManager.GetNames()</c>).</description></item>
    ///   <item><description>Размеры эскизов через <c>Feature.GetFirstDisplayDimension()</c> / <c>GetNextDisplayDimension()</c> — свойство <c>Dimension.Name</c> (имя типа <c>D1@Эскиз1</c>), <c>Dimension.SystemValue</c> (число).</description></item>
    /// </list>
    /// Для каждого параметра определяется тип (число/текст) по сигнатуре значения SW.
    /// Существующие имена в <paramref name="parameters"/> не дублируются.
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    internal static bool TryReadTemplateParameters(
        SldWorks sw,
        string fullPath,
        out IList<VelumTemplateParameter> parameters,
        out string error)
    {
      parameters = new List<VelumTemplateParameter>();
      error = null;

      if (sw == null)
      {
        error = "SolidWorks недоступен.";
        return false;
      }

      string path = (fullPath ?? string.Empty).Trim();
      if (path.Length == 0)
      {
        error = "Не задан путь к файлу шаблона.";
        return false;
      }

      swDocumentTypes_e docType = ResolveTemplateDocType(path);
      if (docType == swDocumentTypes_e.swDocNONE)
      {
        error = "Не удалось определить тип документа по расширению файла шаблона.";
        return false;
      }

      ModelDoc2 tempDoc = null;
      try
      {
        if (IsTemplateDocument(path))
        {
          // Создаём новый документ из шаблона — он не сохраняется, а только читается.
          object docObj = sw.NewDocument(path, (int)docType, 0d, 0d);
          tempDoc = docObj as ModelDoc2;
          if (tempDoc == null)
          {
            error = "SolidWorks не смог создать временный документ из шаблона: " + path;
            return false;
          }
        }
        else
        {
          // Обычный документ — открываем только для чтения.
          int openErrors = 0;
          int openWarnings = 0;
          tempDoc = sw.OpenDoc6(
              path,
              (int)docType,
              (int)(swOpenDocOptions_e.swOpenDocOptions_Silent | swOpenDocOptions_e.swOpenDocOptions_ReadOnly),
              string.Empty,
              ref openErrors,
              ref openWarnings) as ModelDoc2;
          if (tempDoc == null)
          {
            error = "Не удалось открыть файл шаблона для чтения (ошибки: " + openErrors + "): " + path;
            return false;
          }
        }

        ReadCustomProperties(tempDoc, parameters);
        ReadSketchDimensions(tempDoc, parameters);
        return true;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при чтении параметров — " + ex.Message);
        error = "SolidWorks вернул ошибку доступа при чтении параметров шаблона.";
        return false;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при чтении параметров — " + ex.Message);
        error = "SolidWorks вернул ошибку COM при чтении параметров шаблона.";
        return false;
      }
      catch (COMException ex)
      {
        error = "Ошибка COM при чтении параметров шаблона: " + ex.Message;
        return false;
      }
      catch (Exception ex)
      {
        error = "Ошибка при чтении параметров шаблона: " + ex.Message;
        return false;
      }
      finally
      {
        if (tempDoc != null)
        {
          try
          {
            CloseWithoutSave(sw, tempDoc);
          }
          catch
          {
            // Игнорируем ошибки закрытия.
          }
        }
      }
    }

    /// <summary>
    /// Записывает параметры из карточки в файл шаблона SolidWorks.
    /// </summary>
    /// <param name="sw">Экземпляр SolidWorks.</param>
    /// <param name="fullPath">Полный путь к файлу шаблона.</param>
    /// <param name="parameters">Список параметров из карточки.</param>
    /// <param name="errors">Список сообщений об ошибках (пустой при успехе).</param>
    /// <returns>Количество успешно записанных параметров.</returns>
    /// <remarks>
    /// <para>
    /// Для каждого параметра из карточки проверяется наличие соответствующего имени
    /// в файле шаблона:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>Если имя найдено среди Custom Properties — обновляется значение через <c>cpm.Set2()</c>.</description></item>
    ///   <item><description>Если имя не найдено — создаётся новое Custom Property через <c>cpm.Add3()</c>.</description></item>
    /// </list>
    /// <para>
    /// Файл шаблона открывается, изменяется и перестраивается (<c>doc.EditRebuild3()</c>).
    /// При ошибке сохранения возвращается сообщение в <paramref name="errors"/>.
    /// </para>
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    internal static int TryWriteTemplateParameters(
        SldWorks sw,
        string fullPath,
        IList<VelumTemplateParameter> parameters,
        out IList<string> errors)
    {
      errors = new List<string>();
      int written = 0;

      if (sw == null || parameters == null || parameters.Count == 0)
        return 0;

      string path = (fullPath ?? string.Empty).Trim();
      if (path.Length == 0)
      {
        errors.Add("Не задан путь к файлу шаблона.");
        return 0;
      }

      swDocumentTypes_e docType = ResolveTemplateDocType(path);
      if (docType == swDocumentTypes_e.swDocNONE)
      {
        errors.Add("Не удалось определить тип документа по расширению файла шаблона.");
        return 0;
      }

      ModelDoc2 templateDoc = null;
      bool docAlreadyOpen = false;
      try
      {
        // Открываем шаблон для редактирования.
        // Проверяем, не открыт ли уже этот файл.
        ModelDoc2 activeDoc = sw.ActiveDoc as ModelDoc2;
        if (activeDoc != null &&
            string.Equals(activeDoc.GetPathName() ?? string.Empty, path,
                StringComparison.OrdinalIgnoreCase))
        {
          // Документ уже открыт — используем его.
          templateDoc = activeDoc;
          docAlreadyOpen = true;
        }
        else
        {
          // Шаблон: открываем как новый документ (NewDocument создаёт редактируемый документ).
          object docObj = sw.NewDocument(path, (int)docType, 0d, 0d);
          templateDoc = docObj as ModelDoc2;
          if (templateDoc == null)
          {
            errors.Add("Не удалось создать документ из шаблона для записи: " + path);
            return 0;
          }
        }

        // Применяем параметры к документу.
        foreach (VelumTemplateParameter param in parameters)
        {
          if (param == null)
            continue;
          string name = param.NameTrimmed;
          if (name.Length == 0)
            continue;

          string value = (param.DefaultValue ?? string.Empty).Trim();
          string type = VelumTemplateCatalogRules.NormalizeParameterType(param.Type);

          if (TryApplyParameterToDocument(templateDoc, name, value, type, out string applyError))
            written++;
          else if (!string.IsNullOrEmpty(applyError))
            errors.Add(applyError);
        }

        // Перестраиваем документ после изменений.
        if (written > 0)
        {
          try
          {
            templateDoc.EditRebuild3();
          }
          catch
          {
            // Игнорируем ошибки перестройки.
          }
        }

        // Сохраняем изменения обратно в файл шаблона. Делаем это только когда документ
        // был открыт нами через NewDocument: уже открытый пользователем документ
        // не сохраняем насильно (он мог иметь несохранённые правки оператора).
        if (written > 0 && !docAlreadyOpen)
        {
          string saveError;
          if (!SaveTemplateDocumentAs(templateDoc, path, out saveError))
            errors.Add(saveError);
        }

        return written;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при записи параметров — " + ex.Message);
        errors.Add("SolidWorks вернул ошибку доступа при записи параметров шаблона.");
        return written;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при записи параметров — " + ex.Message);
        errors.Add("SolidWorks вернул ошибку COM при записи параметров шаблона.");
        return written;
      }
      catch (COMException ex)
      {
        errors.Add("Ошибка COM при записи параметров шаблона: " + ex.Message);
        return written;
      }
      catch (Exception ex)
      {
        errors.Add("Ошибка при записи параметров шаблона: " + ex.Message);
        return written;
      }
      finally
      {
        if (templateDoc != null && !docAlreadyOpen)
        {
          try
          {
            CloseWithoutSave(sw, templateDoc);
          }
          catch
          {
          }
        }
      }
    }

    /// <summary>
    /// Привязывает файл шаблона к карточке и синхронизирует параметры.
    /// </summary>
    /// <param name="sw">Экземпляр SolidWorks (может быть <c>null</c>).</param>
    /// <param name="entry">Карточка шаблона.</param>
    /// <param name="fullPath">Полный путь к файлу шаблона.</param>
    /// <param name="warnings">Предупреждения при частичной синхронизации.</param>
    /// <returns>true — файл существует и параметры обработаны (возможны предупреждения).</returns>
    /// <remarks>
    /// Вызывается при выборе файла шаблона в карточке. Если SolidWorks доступен,
    /// читает параметры из файла и добавляет в карточку те, которых там нет.
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    internal static bool TryBindTemplateFile(
        SldWorks sw,
        VelumDocumentTemplateEntry entry,
        string fullPath,
        out IList<string> warnings)
    {
      warnings = new List<string>();

      if (entry == null)
        return false;

      string path = (fullPath ?? string.Empty).Trim();
      if (path.Length == 0)
        return false;

      // Проверяем существование файла.
      if (!VelumPathExists.FileExists(path))
      {
        warnings.Add("Файл шаблона не найден: " + path);
        return false;
      }

      // Устанавливаем путь в карточку.
      string root = (VelumAppConfig.TemplatesFolderPath ?? string.Empty).Trim();
      entry.TemplateFile = VelumTemplateCatalogRules.MakeTemplateFileRelative(root, path);

      // Пытаемся прочитать параметры из файла.
      if (sw == null)
      {
        warnings.Add("SolidWorks недоступен — параметры из файла шаблона не загружены.");
        return true;
      }

      IList<VelumTemplateParameter> fileParams;
      string readError;
      if (!TryReadTemplateParameters(sw, path, out fileParams, out readError))
      {
        warnings.Add(readError);
        return true;
      }

      // Собираем существующие имена из карточки.
      var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (VelumTemplateParameter p in entry.Parameters)
      {
        if (p != null && p.NameTrimmed.Length > 0)
          existingNames.Add(p.NameTrimmed);
      }

      // Добавляем из файла те, которых нет в карточке.
      int added = 0;
      foreach (VelumTemplateParameter fp in fileParams)
      {
        if (fp == null || fp.NameTrimmed.Length == 0)
          continue;
        if (existingNames.Contains(fp.NameTrimmed))
          continue;
        entry.Parameters.Add(fp);
        existingNames.Add(fp.NameTrimmed);
        added++;
      }

      if (added > 0)
      {
        warnings.Add("Добавлено " + added + " параметр(ов) из файла шаблона в карточку.");
      }

      return true;
    }

    // ── Вспомогательные методы чтения ────────────────────────────────────────

    /// <summary>
    /// Читает Custom Properties документа.
    /// </summary>
    /// <remarks>
    /// PIA (Xarial.XCad.SolidWorks 0.8.1):
    /// <c>CustomPropertyManager.GetNames()</c> возвращает <c>string[]</c>.
    /// Значение читается через <see cref="VelumRecipeSolidWorksCustomProperties.TryGetRawAndResolved"/>:
    /// прямой <c>Get2</c> на несохранённом документе (а шаблон открывается именно несохранённым)
    /// резолвит SW-формулы <c>$PRP:</c> и на части установок даёт <see cref="AccessViolationException"/>,
    /// которая в .NET 4+ является CSE и обычным <c>catch</c> не ловится — процесс SolidWorks рушится.
    /// Поэтому метод помечен <see cref="HandleProcessCorruptedStateExceptionsAttribute"/> и читает
    /// свойства только защищённым способом.
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void ReadCustomProperties(ModelDoc2 doc, IList<VelumTemplateParameter> result)
    {
      if (doc == null)
        return;

      try
      {
        CustomPropertyManager cpm = VelumRecipeSolidWorksCustomProperties.TryGetManager(doc, "document");
        if (cpm == null)
          return;

        string[] names = cpm.GetNames() as string[];
        if (names == null)
          return;

        foreach (string propName in names)
        {
          string trimmed = (propName ?? string.Empty).Trim();
          if (trimmed.Length == 0)
            continue;

          // Проверяем, нет ли уже такого имени.
          bool exists = false;
          foreach (VelumTemplateParameter p in result)
          {
            if (string.Equals(p.NameTrimmed, trimmed, StringComparison.OrdinalIgnoreCase))
            {
              exists = true;
              break;
            }
          }
          if (exists)
            continue;

          // Защищённое чтение: Get2 с фолбэком на Get и перехватом AV/SEH.
          string raw;
          string resolved;
          bool read = VelumRecipeSolidWorksCustomProperties.TryGetRawAndResolved(
              cpm, trimmed, out raw, out resolved);
          if (!read)
          {
            Logger.Warning("Velum template parameter sync: свойство «" + trimmed +
                "» не читается — в карточку добавлено с пустым значением.");
          }

          string display = !string.IsNullOrWhiteSpace(resolved) ? resolved : (raw ?? string.Empty);
          string type = DetermineParameterType(display);
          result.Add(new VelumTemplateParameter(trimmed, string.Empty, type, display));
        }
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при чтении Custom Properties — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при чтении Custom Properties — " + ex.Message);
      }
      catch
      {
        // Ошибки чтения Custom Properties игнорируем — это необязательная часть.
      }
    }

    /// <summary>
    /// Читает размеры эскизов (D1@Эскиз1 и т.п.).
    /// </summary>
    /// <remarks>
    /// В PIA (Xarial.XCad.SolidWorks 0.8.1) нет <c>ModelDoc2.FirstDisplayDimension()</c> —
    /// размеры перебираются через <c>Feature.GetFirstDisplayDimension()</c> и
    /// <c>Feature.GetNextDisplayDimension()</c>. <c>DisplayDimension.GetNext()</c>
    /// возвращает <c>object</c>. <c>Dimension.Name</c> — property (get/set),
    /// <c>Dimension.SystemValue</c> — property (get/set).
    /// Обход всей树的 и чтение <c>SystemValue</c> на несохранённом документе могут дать
    /// CSE (<see cref="AccessViolationException"/>) — метод защищён атрибутом, а каждый
    /// размер читается отдельно, чтобы сбой одного не уронил чтение остальных.
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void ReadSketchDimensions(ModelDoc2 doc, IList<VelumTemplateParameter> result)
    {
      if (doc == null)
        return;

      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          try
          {
            DisplayDimension dispDim = feature.GetFirstDisplayDimension() as DisplayDimension;
            while (dispDim != null)
            {
              try
              {
                Dimension dim = dispDim.GetDimension() as Dimension;
                if (dim != null)
                {
                  // PIA: Dimension.Name — property (string), не GetName2().
                  string dimName = dim.Name;
                  if (!string.IsNullOrEmpty(dimName))
                  {
                    // Проверяем дубли.
                    bool exists = false;
                    foreach (VelumTemplateParameter p in result)
                    {
                      if (string.Equals(p.NameTrimmed, dimName, StringComparison.OrdinalIgnoreCase))
                      {
                        exists = true;
                        break;
                      }
                    }
                    if (!exists)
                    {
                      // PIA: Dimension.SystemValue — property (double).
                      double? numVal = TryReadDimensionValue(dim, dimName);

                      string valStr = numVal.HasValue
                          ? numVal.Value.ToString(CultureInfo.InvariantCulture)
                          : string.Empty;
                      string type = numVal.HasValue ? "number" : "text";
                      result.Add(new VelumTemplateParameter(dimName, "Размер эскиза", type, valStr));
                    }
                  }
                }
              }
              catch (AccessViolationException ex)
              {
                Logger.Warning("Velum template parameter sync: AV при чтении размера — " + ex.Message);
              }
              catch (SEHException ex)
              {
                Logger.Warning("Velum template parameter sync: SEH при чтении размера — " + ex.Message);
              }
              catch
              {
                // Игнорируем ошибки чтения отдельных размеров.
              }

              // PIA: DisplayDimension.GetNext() возвращает object.
              dispDim = dispDim.GetNext() as DisplayDimension;
            }
          }
          catch (AccessViolationException ex)
          {
            Logger.Warning("Velum template parameter sync: AV при переборе размеров фичи — " + ex.Message);
          }
          catch (SEHException ex)
          {
            Logger.Warning("Velum template parameter sync: SEH при переборе размеров фичи — " + ex.Message);
          }
          catch
          {
            // Не все фичи поддерживают DisplayDimension.
          }

          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при переборе дерева фич — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при переборе дерева фич — " + ex.Message);
      }
      catch
      {
        // Ошибки чтения размеров игнорируем — это необязательная часть.
      }
    }

    /// <summary>
    /// Безопасно читает <c>Dimension.SystemValue</c>: AV/SEH на отдельном размере не должны
    /// ронять ни чтение остальных размеров, ни процесс SolidWorks.
    /// </summary>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static double? TryReadDimensionValue(Dimension dim, string dimName)
    {
      try
      {
        return dim.SystemValue;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при чтении SystemValue «" +
            dimName + "» — " + ex.Message);
        return null;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при чтении SystemValue «" +
            dimName + "» — " + ex.Message);
        return null;
      }
      catch
      {
        // Размер может быть нечисловым или недоступным.
        return null;
      }
    }

    // ── Вспомогательные методы записи ────────────────────────────────────────

    /// <summary>
    /// Пытается применить параметр к документу (обновить Custom Property или создать новый).
    /// </summary>
    /// <remarks>
    /// PIA (Xarial.XCad.SolidWorks 0.8.1):
    /// <list type="bullet">
    ///   <item><description><c>CustomPropertyManager.Set2(name, value)</c> — 2 параметра. Если свойство существует — обновляет, иначе возвращает код ошибки.</description></item>
    ///   <item><description><c>CustomPropertyManager.Add3(name, propType, value, options)</c> — создаёт новое свойство.</description></item>
    /// </list>
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryApplyParameterToDocument(
        ModelDoc2 doc,
        string name,
        string value,
        string type,
        out string error)
    {
      error = null;
      if (doc == null)
      {
        error = "Документ недоступен.";
        return false;
      }

      // Пробуем через Custom Properties.
      try
      {
        CustomPropertyManager cpm = doc.Extension?.CustomPropertyManager[string.Empty];
        if (cpm == null)
        {
          error = "CustomPropertyManager недоступен.";
          return false;
        }

        string textValue = value;
        if (type == "number")
        {
          double numberValue = 0;
          if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out numberValue))
            textValue = numberValue.ToString(CultureInfo.InvariantCulture);
          else
            textValue = "0";
        }

        // PIA: Set2(name, value) — 2 параметра.
        int setResult = cpm.Set2(name, textValue);
        if (setResult == 0)
          return true;

        // Если Set2 вернул ошибку — свойство не существует, создаём через Add3.
        // PIA: Add3(name, propType, value, options) — propType = int, options = 0 = replace.
        int propType = type == "number"
            ? (int)swCustomInfoType_e.swCustomInfoNumber
            : (int)swCustomInfoType_e.swCustomInfoText;

        int addResult = cpm.Add3(name, propType, textValue,
            (int)swCustomPropertyAddOption_e.swCustomPropertyReplaceValue);
        return addResult == 0;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при установке свойства «" + name + "» — " + ex.Message);
        error = "SolidWorks вернул ошибку доступа при установке свойства «" + name + "».";
        return false;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при установке свойства «" + name + "» — " + ex.Message);
        error = "SolidWorks вернул ошибку COM при установке свойства «" + name + "».";
        return false;
      }
      catch (Exception ex)
      {
        error = "Не удалось установить свойство «" + name + "»: " + ex.Message;
        return false;
      }
    }

    /// <summary>
    /// Сохраняет документ обратно в файл шаблона через SaveAs4 (шаблон открыт как новый
    /// документ, поэтому прямое Save не пишет в .prtdot).
    /// </summary>
    /// <param name="doc">Документ, созданный из шаблона.</param>
    /// <param name="templatePath">Исходный путь файла шаблона.</param>
    /// <param name="error">Сообщение об ошибке или <c>null</c>.</param>
    /// <returns>true — файл перезаписан.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool SaveTemplateDocumentAs(ModelDoc2 doc, string templatePath, out string error)
    {
      error = null;
      if (doc == null)
      {
        error = "Документ для сохранения недоступен.";
        return false;
      }

      try
      {
        int saveErrors = 0;
        int saveWarnings = 0;
        bool saved = doc.SaveAs4(
            templatePath,
            (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
            (int)swSaveAsOptions_e.swSaveAsOptions_Silent |
                (int)swSaveAsOptions_e.swSaveAsOptions_Copy,
            ref saveErrors,
            ref saveWarnings);
        if (!saved)
        {
          error = "Не удалось сохранить параметры в файл шаблона (ошибки: " + saveErrors +
              ", предупреждения: " + saveWarnings + "): " + templatePath;
          return false;
        }
        return true;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при сохранении шаблона — " + ex.Message);
        error = "SolidWorks вернул ошибку доступа при сохранении файла шаблона: " + templatePath;
        return false;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при сохранении шаблона — " + ex.Message);
        error = "SolidWorks вернул ошибку COM при сохранении файла шаблона: " + templatePath;
        return false;
      }
      catch (Exception ex)
      {
        error = "Ошибка при сохранении файла шаблона: " + ex.Message;
        return false;
      }
    }

    /// <summary>
    /// Закрывает документ без сохранения.
    /// </summary>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void CloseWithoutSave(SldWorks sw, ModelDoc2 doc)
    {
      if (sw == null || doc == null)
        return;

      try
      {
        string title = doc.GetTitle() ?? string.Empty;
        sw.CloseDoc(title);
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при закрытии документа — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при закрытии документа — " + ex.Message);
      }
      catch
      {
        // Игнорируем ошибки закрытия.
      }
    }

    // ── Утилиты ──────────────────────────────────────────────────────────────

    /// <summary>Определяет тип параметра по строковому значению из SW.</summary>
    private static string DetermineParameterType(string value)
    {
      if (string.IsNullOrWhiteSpace(value))
        return "text";

      double d;
      if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
        return "number";

      return "text";
    }

    /// <summary>True — файл является шаблоном SolidWorks.</summary>
    private static bool IsTemplateDocument(string path)
    {
      string ext = Path.GetExtension((path ?? string.Empty).Trim()).ToLowerInvariant();
      return ext == ".prtdot" || ext == ".asmdot" || ext == ".drwdot";
    }

    /// <summary>Тип документа SolidWorks для API по файлу шаблона.</summary>
    private static swDocumentTypes_e ResolveTemplateDocType(string path)
    {
      switch (VelumTemplateCatalogRules.DetectDocumentTypeByExtension(path))
      {
        case VelumTemplateDocumentType.Part:
          return swDocumentTypes_e.swDocPART;
        case VelumTemplateDocumentType.Assembly:
          return swDocumentTypes_e.swDocASSEMBLY;
        case VelumTemplateDocumentType.Drawing:
          return swDocumentTypes_e.swDocDRAWING;
        default:
          return swDocumentTypes_e.swDocNONE;
      }
    }
  }
}
