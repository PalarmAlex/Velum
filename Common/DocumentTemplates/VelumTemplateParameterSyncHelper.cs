using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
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
  /// содержит размеры эскизов (полное имя типа <c>D1@Эскиз1</c>), которые SolidWorks
  /// автоматически связывает с геометрией детали. Пользовательские свойства (Custom Properties)
  /// НЕ читаются и НЕ записываются — синхронизируются только параметры геометрии.
  /// </para>
  /// <para>
  /// Данный класс обеспечивает двустороннюю синхронизацию:
  /// </para>
  /// <list type="bullet">
  ///   <item><description>Чтение параметров из файла шаблона в карточку (при привязке файла).</description></item>
  ///   <item><description>Запись изменённых значений из карточки обратно в файл шаблона (при сохранении).</description></item>
  /// </list>
  /// <para>
  /// Геометрические значения хранятся в единицах длины документа (<c>GetUnits()[0]</c>,
  /// <c>swLengthUnit_e</c>): базовые <c>SystemValue</c> — метры, а в карточку попадает
  /// значение в единицах отображения (по умолчанию миллиметры).
  /// </para>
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
  ///   <item><description><c>Dimension.FullName</c> — полное имя (<c>D1@Эскиз1</c>), <c>Dimension.SystemValue</c> — метры.</description></item>
  ///   <item><description><c>ModelDocExtension.GetParameterValue(name, units)</c> / <c>SetParameterValue(name, value, units)</c> — чтение/запись размера в единицах <c>swLengthUnit_e</c>.</description></item>
  ///   <item><description><c>ModelDoc2.GetUnits()</c> — массив единиц; элемент [0] — длина (<c>swLengthUnit_e</c>).</description></item>
  /// </list>
  /// </para>
  /// </remarks>
  internal static class VelumTemplateParameterSyncHelper
  {
    /// <summary>
    /// Читает параметры из файла шаблона SolidWorks (только размеры эскизов).
    /// </summary>
    /// <param name="sw">Экземпляр SolidWorks.</param>
    /// <param name="fullPath">Полный путь к файлу шаблона.</param>
    /// <param name="parameters">Список прочитанных параметров (пустой при ошибке).</param>
    /// <param name="error">Сообщение об ошибке или <c>null</c>.</param>
    /// <returns>true — параметры успешно прочитаны.</returns>
    /// <remarks>
    /// Файл шаблона открывается как документ (<c>OpenDoc6</c>), затем закрывается без сохранения.
    /// Читаются размеры эскизов через <c>Feature.GetFirstDisplayDimension()</c> /
    /// <c>GetNextDisplayDimension()</c>: полное имя (<c>Dimension.FullName</c>, типа
    /// <c>D1@Эскиз1</c>) и значение в единицах длины документа (<c>GetParameterValue</c>
    /// с единицами из <c>GetUnits()</c>). Пользовательские свойства не читаются.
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

        ReadSketchDimensions(tempDoc, parameters);
        Logger.Info("Velum template parameter sync: всего параметров прочитано из «" + path + "»: "
            + parameters.Count);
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
    /// Для каждого параметра из карточки:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>Числовой параметр с полным именем (<c>D1@Эскиз1</c>) записывается как размер через <c>SetParameterValue(name, value, units)</c>.</description></item>
    ///   <item><description>Текстовые параметры не записываются (пишутся только размеры эскизов).</description></item>
    /// </list>
    /// <para>
    /// Значение задаётся в единицах длины документа (<c>GetUnits()</c>).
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

        // Единицы длины документа (для SetParameterValue).
        int lengthUnit = ReadLengthUnit(templateDoc);

        // Переименования параметров карточки, чьих имён в файле шаблона нет:
        // старые имена файлов «D1@Эскиз1» ищутся по значению параметра (баг 3).
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectFileDimensionNames(templateDoc, fileNames);

        // Применяем параметры к документу.
        foreach (VelumTemplateParameter param in parameters)
        {
          if (param == null)
            continue;
          string name = param.NameTrimmed;
          if (name.Length == 0)
            continue;

          // Имя параметра разобрано по справочнику токенов, но в файле шаблона такого
          // размера нет — значит, это переименование прежнего «D1@…»: переименовываем
          // размер в файле и записываем значение под новым именем.
          if (!fileNames.Contains(VelumTemplateCatalogRules.NormalizeDimensionName(name))
              && TryRenameParameterToTemplateFile(templateDoc, param, name, lengthUnit, out string renameError))
          {
            written++;
            continue;
          }

          string value = (param.DefaultValue ?? string.Empty).Trim();
          string type = VelumTemplateCatalogRules.NormalizeParameterType(param.Type);

          if (TryApplyParameterToDocument(templateDoc, name, value, type, lengthUnit, out string applyError))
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
    /// Безопасно читает <c>GetPathName</c> документа для диагностики (пустая строка при сбое).
    /// </summary>
    /// <param name="doc">Документ SolidWorks.</param>
    /// <returns>Полный путь документа или пустая строка.</returns>
    private static string SafeGetPathName(ModelDoc2 doc)
    {
      try
      {
        return doc == null ? string.Empty : (doc.GetPathName() ?? string.Empty);
      }
      catch
      {
        return string.Empty;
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
    /// Читает размеры эскизов (D1@Эскиз1 и т.п.).
    /// </summary>
    /// <remarks>
    /// PIA (Xarial.XCad.SolidWorks 0.8.1):
    /// размеры перебираются через <c>Feature.GetFirstDisplayDimension()</c> и
    /// <c>Feature.GetNextDisplayDimension()</c>. <c>DisplayDimension.GetNext()</c>
    /// возвращает <c>object</c>. <c>Dimension.FullName</c> — полное имя (типа <c>D1@Эскиз1</c>),
    /// <c>Dimension.SystemValue</c> — в метрах.
    /// Перед чтением считываются единицы длины документа (<c>GetUnits()</c>) для конвертации
    /// значений из метров в единицы отображения (по умолчанию миллиметры).
    /// Обход всей дерева и чтение <c>SystemValue</c> на несохранённом документе могут дать
    /// CSE (<see cref="AccessViolationException"/>) — метод защищён атрибутом, а каждый
    /// размер читается отдельно, чтобы сбой одного не уронил чтение остальных.
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void ReadSketchDimensions(ModelDoc2 doc, IList<VelumTemplateParameter> result)
    {
      if (doc == null)
        return;

      // Единицы длины документа (swLengthUnit_e) — чтобы вернуть значение в единицах
      // отображения (по умолчанию миллиметры), а не в метрах (SystemValue).
      int lengthUnit = ReadLengthUnit(doc);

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
                  // Полное имя размера (типа D1@Эскиз1) — именно по нему можно изменить
                  // значение через SetParameterValue. Короткое Name (D1) неоднозначно.
                  string dimName = ReadDimensionFullName(dim);
                  if (!string.IsNullOrEmpty(dimName) && !ContainsName(result, dimName))
                  {
                    double? numVal = TryReadDimensionValue(doc, dim, dimName, lengthUnit);

                    string valStr = numVal.HasValue
                        ? numVal.Value.ToString(CultureInfo.InvariantCulture)
                        : string.Empty;
                    string type = numVal.HasValue ? "number" : "text";
                    result.Add(new VelumTemplateParameter(dimName, "Размер эскиза", type, valStr));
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

              // PIA: следующий размер ТОЙ ЖЕ фичи — Feature.GetNextDisplayDimension(current).
              // DisplayDimension.GetNext() даёт следующее отображение того же размера (обычно
              // null), из-за чего цикл умирал после первого размера (случай 70).
              object current = dispDim;
              dispDim = feature.GetNextDisplayDimension(current) as DisplayDimension;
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

      // Размеры листового металла (толщина, радиус гиба, коэф. смещения — имена вида
      // «Толщина@Листовой металл», «D1@Листовой металл») и параметры-уравнения НЕ являются
      // DisplayDimension и не перечисляются через GetFirstDisplayDimension/GetNextDisplayDimension,
      // поэтому отдельным проходом добираем их через ModelDoc2.Parameter и IEquationMgr (случай 72).
      ReadSheetMetalFeatureDimensions(doc, result, lengthUnit);
      ReadEquationParameters(doc, result, lengthUnit);
    }

    /// <summary>
    /// True — в списке уже есть параметр с таким именем (без учёта регистра).
    /// </summary>
    private static bool ContainsName(IList<VelumTemplateParameter> result, string name)
    {
      if (string.IsNullOrEmpty(name))
        return false;
      foreach (VelumTemplateParameter p in result)
      {
        if (string.Equals(p.NameTrimmed, name, StringComparison.OrdinalIgnoreCase))
          return true;
      }
      return false;
    }

    /// <summary>
    /// Добавляет размеры листового металла: перебирает фичи, у которых
    /// <c>GetSpecificFeature2()</c> возвращает данные листового металла
    /// (<c>ISheetMetalFeatureData</c>/<c>IBaseFlangeFeatureData</c>/<c>IEdgeFlangeFeatureData</c>),
    /// и для каждой зондирует размеры <c>D1@&lt;фича&gt;</c> … <c>D&lt;N&gt;@&lt;фича&gt;</c>
    /// через <c>ModelDoc2.Parameter</c>. Найденные добавляются как числовые параметры.
    /// </summary>
    /// <remarks>
    /// Эти размеры фичи листового металла не показаны в графике, поэтому не попадают в
    /// <c>GetFirstDisplayDimension</c> (случай 72). Зондирование по D-номерам не зависит от локали,
    /// а именованный размер («Толщина@…») добирается через <see cref="ReadEquationParameters"/>.
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void ReadSheetMetalFeatureDimensions(
        ModelDoc2 doc, IList<VelumTemplateParameter> result, int lengthUnit)
    {
      if (doc == null)
        return;

      int before = result.Count;
      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          try
          {
            // Обнаружение листового металла по типу фичи (GetTypeName2), а НЕ через
            // `GetSpecificFeature2() is ISheetMetalFeatureData`: COM-объект (RCW), который
            // возвращает GetSpecificFeature2, не приводится к интерфейсу через оператор `is`
            // и проверка всегда даёт false — зондирование не запускалось вообще (случай 73).
            string typeName = ReadFeatureTypeName(feature);
            if (IsSheetMetalFeatureType(typeName))
            {
              string featureName = ReadFeatureName(feature);
              Logger.Info("Velum template parameter sync: фича листового металла «" + featureName
                  + "» (тип " + typeName + ")");

              // Источник 1 (основной): определение фичи — Thickness/BendRadius/KFactor читаются
              // всегда, независимо от локализации имён и наличия DisplayDimension (случай 73).
              ReadSheetMetalFeatureData(feature, result, lengthUnit);

              if (featureName.Length > 0)
              {
                // Источник 2: именованные параметры («Коэф. смещения@…»), которых нет в
                // определении фичи, но которые резолвятся по имени.
                ProbeSheetMetalFeatureNames(doc, featureName, result, lengthUnit);

                // Источник 3: D-размеры фичи, не показанные в графике.
                ProbeFeatureDimensions(doc, featureName, result, lengthUnit);
              }
            }
          }
          catch (AccessViolationException ex)
          {
            Logger.Warning("Velum template parameter sync: AV при чтении размеров фичи листового металла — " + ex.Message);
          }
          catch (SEHException ex)
          {
            Logger.Warning("Velum template parameter sync: SEH при чтении размеров фичи листового металла — " + ex.Message);
          }
          catch
          {
            // Пропускаем фичу.
          }

          try { feature = feature.GetNextFeature() as Feature; }
          catch { break; }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка перебора фич листового металла — " + ex.Message);
      }

      Logger.Info("Velum template parameter sync: листовых размеров добавлено: "
          + (result.Count - before) + " (всего параметров: " + result.Count + ")");
    }

    /// <summary>
    /// Имена типов фич листового металла (<c>Feature.GetTypeName2()</c>). Список не зависит от
    /// локали (это внутренние имена типов SW, а не отображаемые).
    /// </summary>
    private static readonly HashSet<string> SheetMetalFeatureTypeNames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
          "SheetMetal", "BaseFlange", "EdgeFlange", "MiterFlange", "SketchedBend",
          "Hem", "Jog", "SheetMetalGussetBend", "LoftedBend", "ProcessBend"
        };

    /// <summary>
    /// Локализованные имена свойств листового металла (русский + английский).
    /// Используются для зондирования GetParameterValue — если имя резолвится,
    /// значит это реальный именованный параметр, а не абстрактный D-номер (случай 73).
    /// Сопоставление с свойствами определения фичи — <see cref="VelumTemplateCatalogRules.TryParseSheetMetalParameter"/>.
    /// </summary>
    private static readonly string[] SheetMetalLocalizedPropertyNames =
    {
      "Толщина", "Радиус гиба", "K-фактор", "Гибка", "Коэф. смещения",
      "Thickness", "Bend Radius", "K-Factor", "Bend Allowance", "Offset Ratio"
    };

    /// <summary>
    /// Обратный маппинг: имя свойства <c>ISheetMetalFeatureData</c> → локализованное имя
    /// параметра в документе (для прямого поиска именованного размера, напр.
    /// <c>Толщина@Листовой металл</c> — толщина часто является именованным размером, а не D-номером).
    /// </summary>
    private static readonly Dictionary<string, string> LocalizedNameByProperty =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
          { "Thickness", "Толщина" },
          { "BendRadius", "Радиус гиба" },
          { "KFactor", "K-фактор" },
          { "BendAllowance", "Гибка" },
          { "OffsetRatio", "Коэф. смещения" }
        };

    /// <summary>True — тип фичи (по <c>GetTypeName2()</c>) относится к листовому металлу.</summary>
    private static bool IsSheetMetalFeatureType(string typeName)
    {
      return !string.IsNullOrEmpty(typeName) && SheetMetalFeatureTypeNames.Contains(typeName);
    }

    /// <summary>
    /// Безопасно читает тип фичи. Сначала <c>GetTypeName2()</c> (стабильное внутреннее имя,
    /// не зависит от локали), при недоступности — <c>GetTypeName()</c>.
    /// </summary>
    private static string ReadFeatureTypeName(Feature feature)
    {
      try
      {
        string t2 = feature.GetTypeName2();
        if (!string.IsNullOrWhiteSpace(t2))
          return t2.Trim();
      }
      catch { }

      try { return (feature.GetTypeName() ?? string.Empty).Trim(); }
      catch { return string.Empty; }
    }

    /// <summary>
    /// Безопасно читает имя фичи (<c>Feature.Name</c>).</summary>
    private static string ReadFeatureName(Feature feature)
    {
      try { return (feature.Name ?? string.Empty).Trim(); }
      catch { return string.Empty; }
    }

    /// <summary>
    /// Зондирует именные параметры листового металла (Толщина, K-фактор и т. п.)
    /// через <c>GetParameterValue</c>. Локализованные имена резолвят именованные
    /// параметры SW, которые не являются DisplayDimension и не перечисляются
    /// как D-размеры (случай 73). Найденные имена добавляются в <paramref name="result"/>.
    /// </summary>
    private static void ProbeSheetMetalFeatureNames(
        ModelDoc2 doc, string featureName, IList<VelumTemplateParameter> result, int lengthUnit)
    {
      if (string.IsNullOrEmpty(featureName))
        return;

      foreach (string propName in SheetMetalLocalizedPropertyNames)
      {
        string candidate = propName + "@" + featureName;
        string dimName = VelumTemplateCatalogRules.NormalizeDimensionName(candidate);
        if (string.IsNullOrEmpty(dimName) || ContainsName(result, dimName))
          continue;

        double? value = TryReadParameterValueByName(doc, candidate, lengthUnit);
        if (value.HasValue)
        {
          result.Add(new VelumTemplateParameter(
              dimName, "Параметр листового металла", "number",
              value.Value.ToString(CultureInfo.InvariantCulture)));
          Logger.Info("Velum template parameter sync: именной параметр листового металла «"
              + dimName + "» = " + value.Value.ToString(CultureInfo.InvariantCulture));
        }
      }
    }

    /// <summary>
    /// Читает параметры листового металла напрямую из определения фичи
    /// (<c>IFeature.GetDefinition()</c> → <c>ISheetMetalFeatureData</c>):
    /// Thickness, BendRadius, KFactor/BendAllowance.
    /// Используется как основной и надёжный источник — не зависит от
    /// локализованных имён, DisplayDimension или менеджера уравнений (случай 73).
    /// </summary>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void ReadSheetMetalFeatureData(
        Feature feature, IList<VelumTemplateParameter> result, int lengthUnit)
    {
      object def = null;
      try { def = feature.GetDefinition(); }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при GetDefinition — " + ex.Message);
        return;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при GetDefinition — " + ex.Message);
        return;
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка при GetDefinition — " + ex.Message);
        return;
      }

      if (def == null)
        return;

      ISheetMetalFeatureData smData = def as ISheetMetalFeatureData;
      if (smData == null)
      {
        Logger.Warning("Velum template parameter sync: GetDefinition не привёлся к ISheetMetalFeatureData — "
            + "получен тип «" + def.GetType().FullName + "»");
        return;
      }

      string featureName = ReadFeatureName(feature);
      double unitFactor = VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
      if (unitFactor <= 0d)
        unitFactor = 1000.0;

      // Толщина и радиус гиба в COM — метры; в карточку пишем единицы документа.
      AddSheetMetalNumber(result, "Толщина", featureName,
          TryReadSmDouble(() => smData.Thickness, "Thickness"), unitFactor);
      AddSheetMetalNumber(result, "Радиус гиба", featureName,
          TryReadSmDouble(() => smData.BendRadius, "BendRadius"), unitFactor);

      // Активный способ расчёта задаёт BendAllowanceType: K-фактор безразмерен,
      // гибка — длина (метрическая база та же, что и у толщины).
      int? allowanceType = TryReadSmInt(() => smData.BendAllowanceType, "BendAllowanceType");
      if (allowanceType == (int)swBendAllowanceTypes_e.swBendAllowanceKFactor)
      {
        AddSheetMetalNumber(result, "K-фактор", featureName,
            TryReadSmDouble(() => smData.KFactor, "KFactor"), 1.0);
      }
      else if (allowanceType.HasValue)
      {
        AddSheetMetalNumber(result, "Гибка", featureName,
            TryReadSmDouble(() => smData.BendAllowance, "BendAllowance"), unitFactor);
      }
    }

    /// <summary>
    /// Добавляет числовой параметр листового металла с именем <c>&lt;свойство&gt;@&lt;фича&gt;</c>
    /// (именование совпадает с тем, как SolidWorks показывает эти параметры в уравнениях).
    /// </summary>
    /// <param name="result">Список параметров карточки.</param>
    /// <param name="propertyName">Локализованное имя свойства (Толщина, Радиус гиба, …).</param>
    /// <param name="featureName">Имя фичи листового металла.</param>
    /// <param name="value">Значение из определения фичи или <c>null</c> (не прочитано).</param>
    /// <param name="unitFactor">Множитель пересчёта из метров в единицы документа (1 — безразмерные).</param>
    private static void AddSheetMetalNumber(
        IList<VelumTemplateParameter> result, string propertyName, string featureName,
        double? value, double unitFactor)
    {
      if (!value.HasValue)
        return;

      double converted = value.Value * unitFactor;
      string dimName = VelumTemplateCatalogRules.NormalizeDimensionName(
          propertyName + "@" + featureName);
      if (string.IsNullOrEmpty(dimName) || ContainsName(result, dimName))
        return;

      string text = converted.ToString(CultureInfo.InvariantCulture);
      result.Add(new VelumTemplateParameter(dimName, "Параметр листового металла", "number", text));
      Logger.Info("Velum template parameter sync: листовая фича — «" + dimName + "» = " + text);
    }

    /// <summary>
    /// Безопасно читает вещественное свойство определения фичи; <c>null</c> — сбой чтения
    /// или неинициализированное (≤ 0) значение.
    /// </summary>
    private static double? TryReadSmDouble(Func<double> reader, string propertyName)
    {
      try
      {
        double value = reader();
        return value > 0d ? (double?)value : null;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при чтении «" + propertyName + "» — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при чтении «" + propertyName + "» — " + ex.Message);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: сбой чтения «" + propertyName + "» — " + ex.Message);
      }
      return null;
    }

    /// <summary>Безопасно читает целочисленное свойство определения фичи; <c>null</c> — сбой чтения.</summary>
    private static int? TryReadSmInt(Func<int> reader, string propertyName)
    {
      try { return reader(); }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при чтении «" + propertyName + "» — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при чтении «" + propertyName + "» — " + ex.Message);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: сбой чтения «" + propertyName + "» — " + ex.Message);
      }
      return null;
    }

    /// <summary>
    /// Зондирует размеры фичи по D-номерам <c>D1@&lt;featureName&gt;</c> … <c>D&lt;N&gt;@&lt;featureName&gt;</c>
    /// (<see cref="MaxProbedFeatureDimensions"/>). Для каждого кандидата сначала пробуем
    /// <c>ModelDocExtension.GetParameterValue</c> (он резолвит размеры листового металла, не
    /// показанные в графике), при −1 (ошибка) откатываемся к <c>ModelDoc2.Parameter</c>.
    /// Найденные добавляют как числовые параметры, если ещё не присутствуют в <paramref name="result"/>.
    /// </summary>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void ProbeFeatureDimensions(
        ModelDoc2 doc, string featureName, IList<VelumTemplateParameter> result, int lengthUnit)
    {
      for (int n = 1; n <= MaxProbedFeatureDimensions; n++)
      {
        string candidate = "D" + n.ToString(CultureInfo.InvariantCulture) + "@" + featureName;
        string dimName = VelumTemplateCatalogRules.NormalizeDimensionName(candidate);
        if (string.IsNullOrEmpty(dimName) || ContainsName(result, dimName))
          continue;

        // Путь 1: GetParameterValue работает для размеров листового металла, не показанных
        // в графике (doc.Parameter для них возвращает null). Возвращает −1, если имени нет.
        double? byValue = TryReadParameterValueByName(doc, candidate, lengthUnit);
        if (byValue.HasValue)
        {
          result.Add(new VelumTemplateParameter(
              dimName, "Размер листового металла", "number",
              byValue.Value.ToString(CultureInfo.InvariantCulture)));
          Logger.Info("Velum template parameter sync: найден размер листового металла «"
              + dimName + "» = " + byValue.Value.ToString(CultureInfo.InvariantCulture));
          continue;
        }

        // Путь 2 (фолбэк): COM-размер через ModelDoc2.Parameter (для части установок).
        Dimension dim = null;
        try { dim = doc.Parameter(candidate) as Dimension; }
        catch (AccessViolationException ex)
        {
          Logger.Warning("Velum template parameter sync: AV при Parameter «" + candidate + "» — " + ex.Message);
        }
        catch (SEHException ex)
        {
          Logger.Warning("Velum template parameter sync: SEH при Parameter «" + candidate + "» — " + ex.Message);
        }
        catch
        {
          // Размера с таким номером нет — продолжаем зондирование.
        }

        if (dim == null)
          continue;

        string fullName = ReadDimensionFullName(dim);
        if (!string.IsNullOrEmpty(fullName))
          dimName = fullName;
        if (string.IsNullOrEmpty(dimName) || ContainsName(result, dimName))
          continue;

        double? numVal = TryReadDimensionValue(doc, dim, dimName, lengthUnit);
        string valStr = numVal.HasValue
            ? numVal.Value.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        string type = numVal.HasValue ? "number" : "text";
        result.Add(new VelumTemplateParameter(dimName, "Размер листового металла", type, valStr));
        Logger.Info("Velum template parameter sync: найден размер листового металла (Parameter) «"
            + dimName + "» = " + valStr);
      }
    }

    /// <summary>
    /// Добавляет параметры из менеджера уравнений (<c>ModelDoc2.GetEquationMgr()</c>):
    /// для каждого уравнения берёт левую часть (именованный параметр в кавычках, напр.
    /// <c>"Толщина@Листовой металл"</c>) и, если она ссылается на размер фичи (содержит <c>@</c>)
    /// и читается через <c>GetParameterValue</c>, добавляет её как числовой параметр.
    /// </summary>
    /// <remarks>
    /// Именованные размеры листового металла («Толщина@Листовой металл», «Коэф. смещения@…»)
    /// доступны по полному имени через <c>GetParameterValue</c>, но не перечисляются как
    /// DisplayDimension. Менеджер уравнений даёт их точные (локале-зависимые) имена,
    /// которые принимает <c>Get/SetParameterValue</c> (случай 72). Глобальные переменные <c>$…</c>
    /// пропускаются — это не геометрия документа.
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void ReadEquationParameters(
        ModelDoc2 doc, IList<VelumTemplateParameter> result, int lengthUnit)
    {
      if (doc == null)
        return;

      EquationMgr mgr = null;
      try { mgr = doc.GetEquationMgr() as EquationMgr; }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: GetEquationMgr — " + ex.Message);
        return;
      }
      if (mgr == null)
        return;

      int count = 0;
      try { count = mgr.GetCount(); }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: EquationMgr.GetCount — " + ex.Message);
        return;
      }

      Logger.Info("Velum template parameter sync: уравнений в менеджере: " + count);

      for (int i = 0; i < count; i++)
      {
        try
        {
          string name = VelumTemplateCatalogRules.ParseEquationParameterName(mgr.Equation[i]);
          // Интересуют только ссылки на размеры фич (содержат «@»); глобальные переменные «$…» — нет.
          if (string.IsNullOrEmpty(name) || name.IndexOf('@') < 0)
            continue;
          if (ContainsName(result, name))
            continue;

          double value = -1.0;
          try { value = mgr.Value[i]; }
          catch { }

          // Предпочитаем значение в единицах документа из GetParameterValue; при недоступности —
          // берём значение уравнения (оно в единицах документа).
          double? numVal = TryReadParameterValueByName(doc, name, lengthUnit) ?? (value > -0.5 ? (double?)value : null);
          if (!numVal.HasValue)
            continue;

          result.Add(new VelumTemplateParameter(
              name, "Параметр уравнения", "number",
              numVal.Value.ToString(CultureInfo.InvariantCulture)));
          Logger.Info("Velum template parameter sync: добавлен параметр уравнения «"
              + name + "» = " + numVal.Value.ToString(CultureInfo.InvariantCulture));
        }
        catch (AccessViolationException ex)
        {
          Logger.Warning("Velum template parameter sync: AV при чтении уравнения #" + i + " — " + ex.Message);
        }
        catch (SEHException ex)
        {
          Logger.Warning("Velum template parameter sync: SEH при чтении уравнения #" + i + " — " + ex.Message);
        }
        catch
        {
          // Пропускаем отдельное уравнение.
        }
      }
    }

    /// <summary>
    /// Читает значение параметра/размера по полному имени через
    /// <c>ModelDocExtension.GetParameterValue</c>; возвращает <c>null</c>, если имя
    /// не резолвится (SolidWorks возвращает −1 как маркер ошибки).
    /// </summary>
    private static double? TryReadParameterValueByName(ModelDoc2 doc, string name, int lengthUnit)
    {
      try
      {
        ModelDocExtension ext = doc.Extension;
        if (ext == null)
          return null;
        double value = ext.GetParameterValue(name, lengthUnit);
        return value > -0.5 ? (double?)value : null;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при GetParameterValue «" + name + "» — " + ex.Message);
        return null;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при GetParameterValue «" + name + "» — " + ex.Message);
        return null;
      }
      catch
      {
        return null;
      }
    }

    /// <summary>
    /// Собирает нормализованные полные имена всех размеров, доступных в документе
    /// (размеры эскизов через <c>GetFirstDisplayDimension</c>/<c>GetNextDisplayDimension</c>
    /// и D-размеры фич листового металла <c>D1..D40@&lt;фича&gt;</c> через <c>doc.Parameter</c>).
    /// Нужен для отличия «имя уже есть в файле» от «имя переименовано в карточке» (баг 3).
    /// </summary>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="names">Множество имён (регистронезависимое сравнение).</param>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static void CollectFileDimensionNames(ModelDoc2 doc, HashSet<string> names)
    {
      if (doc == null || names == null)
        return;

      // Источник 1: размеры эскизов (DisplayDimension) — тот же обход, что и при чтении параметров.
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
                  string dimName = ReadDimensionFullName(dim);
                  if (!string.IsNullOrEmpty(dimName))
                    names.Add(dimName);
                }
              }
              catch { /* размер может быть недоступен */ }

              object current = dispDim;
              dispDim = feature.GetNextDisplayDimension(current) as DisplayDimension;
            }
          }
          catch { /* не все фичи поддерживают DisplayDimension */ }

          try { feature = feature.GetNextFeature() as Feature; }
          catch { break; }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка перебора размеров для переименования — " + ex.Message);
      }

      // Источник 2: D-размеры фич листового металла (в графике не показываются).
      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          try
          {
            if (IsSheetMetalFeatureType(ReadFeatureTypeName(feature)))
            {
              string featureName = ReadFeatureName(feature);
              if (featureName.Length > 0)
              {
                for (int n = 1; n <= MaxProbedFeatureDimensions; n++)
                {
                  string candidate = "D" + n.ToString(CultureInfo.InvariantCulture) + "@" + featureName;
                  if (TryReadParameterValueByName(doc, candidate, 0).HasValue)
                    names.Add(candidate);
                }
              }
            }
          }
          catch { /* пропускаем фичу */ }

          try { feature = feature.GetNextFeature() as Feature; }
          catch { break; }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка перебора D-размеров листа для переименования — " + ex.Message);
      }
    }

    /// <summary>
    /// Переименовывает размер в файле шаблона под имя, заданное в карточке (баг 3):
    /// имя параметра разобрано по грамматике справочника, но в файле такого размера нет —
    /// значит, в карточке было переименование прежнего «D1@Эскиз1». Старый размер ищется
    /// по суффиксу фичи и значению параметра (совпадение с точностью 1e-6), переименование
    /// — через свойство <c>Dimension.Name</c> (set-аксессор <c>set_Name</c> подтверждён
    /// рефлексией в обеих PIA: Xarial.XCad.SolidWorks 0.8.1 и системная
    /// SolidWorks.Interop.sldworks; метода <c>SetName</c> у размера НЕТ — InvokeMember
    /// «SetName» даёт DISP_E_UNKNOWNNAME 0x80020006, случай 159), после чего значение
    /// карточки записывается под новым именем.
    /// </summary>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="param">Параметр карточки с новым именем.</param>
    /// <param name="name">Новое нормализованное имя параметра.</param>
    /// <param name="lengthUnit">Единица длины документа.</param>
    /// <param name="error">Сообщение об ошибке или <c>null</c> при успехе.</param>
    /// <returns>true — размер переименован и значение записано.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryRenameParameterToTemplateFile(
        ModelDoc2 doc, VelumTemplateParameter param, string name, int lengthUnit, out string error)
    {
      error = null;
      if (doc == null || param == null)
        return false;

      // Имя должно разбираться по грамматике справочника — иначе это не переименование,
      // а новое имя, которое в файле быть не обязано (легаси «D1@…» переименованию не подлежит).
      List<string> codes;
      VelumTemplateTokenRepository repository = VelumTemplateTokenCatalog.GetRepository();
      if (!repository.IsLoaded
          || !VelumTemplateCatalogRules.TryParseParameterName(name, repository, out codes)
          || codes.Count == 0)
        return false;

      // Числовое значение параметра — для поиска старого размера по совпадению значения.
      double numberValue;
      if (!double.TryParse((param.DefaultValue ?? string.Empty).Trim(),
              NumberStyles.Float, CultureInfo.InvariantCulture, out numberValue))
        return false;

      // Суффикс фичи «@Эскиз1» сохраняется: новое имя = новое код-имя + прежний суффикс.
      string featureSuffix;
      string oldNamePart;
      VelumTemplateCatalogRules.TrySplitDimensionName(name, out oldNamePart, out featureSuffix);
      if (featureSuffix.Length == 0)
        return false;

      Dimension dim = FindDimensionByValue(doc, featureSuffix, numberValue);
      if (dim == null)
        return false;

      string oldName = ReadDimensionFullName(dim);
      string newName = name;

      // Имя размера задаётся через свойство Dimension.Name (set-аксессор set_Name есть
      // в обеих PIA). Метода SetName у размера НЕТ: InvokeMember «SetName» даёт
      // DISP_E_UNKNOWNNAME 0x80020006 (случай 159).
      // ВАЖНО (случай 161): свойству Name передаётся ТОЛЬКО часть до «@» (oldNamePart),
      // без суффикса фичи. Суффикс «@Эскиз1» SolidWorks дописывает к FullName сам;
      // если передать полное имя «hgt@Эскиз1», часть имени станет «hgt@Эскиз1» и
      // FullName — «hgt@Эскиз1@Эскиз1» (двойная ссылка на фичу).
      if (!TrySetComProperty(dim, "Name", oldNamePart))
      {
        error = "Не удалось переименовать размер «" + oldName + "» в «" + newName
            + "»: свойство Name не задано (см. журнал).";
        return false;
      }

      Logger.Info("Velum template parameter sync: размер переименован «" + oldName
          + "» → «" + newName + "»");

      // Значение карточки записывается под новым именем (обычные пути записи).
      string applyError;
      if (!TryApplyParameterToDocument(doc, newName,
              numberValue.ToString(CultureInfo.InvariantCulture), "number", lengthUnit, out applyError))
      {
        error = "Размер переименован в «" + newName + "», но значение не записано: " + applyError;
        return false;
      }

      return true;
    }

    /// <summary>
    /// Ищет в документе размер фичи <c>&lt;суффикс&gt;</c> (например <c>@Эскиз1</c>)
    /// с заданным значением: сначала обход DisplayDimension всех фич с сопоставлением
    /// по имени фичи и значению (находит размеры, уже переименованные в карточках —
    /// они больше не доступны по D-номерам), затем зондирование D-номеров
    /// <c>D1..D40</c> этого фичи (запасной путь для ещё не переименованных размеров).
    /// </summary>
    /// <param name="doc">Документ SolidWorks.</param>
    /// <param name="featureSuffix">Суффикс имени после <c>@</c> вместе с <c>@</c>.</param>
    /// <param name="targetValue">Целевое значение (единицы карточки).</param>
    /// <returns>Найденный размер или <c>null</c>.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static Dimension FindDimensionByValue(ModelDoc2 doc, string featureSuffix, double targetValue)
    {
      if (doc == null || string.IsNullOrEmpty(featureSuffix))
        return null;

      int lengthUnit = ReadLengthUnit(doc);
      string featureName = featureSuffix.TrimStart('@');

      // Источник 1 (основной): обход DisplayDimension — находит уже переименованные размеры.
      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          try
          {
            bool matchFeature = string.Equals(ReadFeatureName(feature), featureName,
                StringComparison.OrdinalIgnoreCase);
            DisplayDimension dispDim = feature.GetFirstDisplayDimension() as DisplayDimension;
            while (dispDim != null)
            {
              try
              {
                Dimension dim = dispDim.GetDimension() as Dimension;
                if (dim != null && matchFeature)
                {
                  string dimName = ReadDimensionFullName(dim);
                  double? value = TryReadDimensionValue(doc, dim, dimName, lengthUnit);
                  if (value.HasValue && Math.Abs(value.Value - targetValue) <= 1e-6)
                  {
                    Logger.Info("Velum template parameter sync: размер «" + dimName
                        + "» найден обходом DisplayDimension (значение "
                        + value.Value.ToString(CultureInfo.InvariantCulture) + ")");
                    return dim;
                  }
                }
              }
              catch { /* размер может быть недоступен */ }

              object current = dispDim;
              dispDim = feature.GetNextDisplayDimension(current) as DisplayDimension;
            }
          }
          catch { /* не все фичи поддерживают DisplayDimension */ }

          try { feature = feature.GetNextFeature() as Feature; }
          catch { break; }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка обхода DisplayDimension в FindDimensionByValue — " + ex.Message);
      }

      // Источник 2 (запасной): зондирование D-номеров — для ещё не переименованных размеров.
      for (int n = 1; n <= MaxProbedFeatureDimensions; n++)
      {
        string candidate = "D" + n.ToString(CultureInfo.InvariantCulture) + featureSuffix;
        try
        {
          Dimension dim = doc.Parameter(candidate) as Dimension;
          if (dim == null)
            continue;

          double? value = TryReadDimensionValue(doc, dim, candidate, lengthUnit);
          if (value.HasValue && Math.Abs(value.Value - targetValue) <= 1e-6)
          {
            Logger.Info("Velum template parameter sync: размер «" + candidate
                + "» найден зондированием D-номера (значение "
                + value.Value.ToString(CultureInfo.InvariantCulture) + ")");
            return dim;
          }
        }
        catch { /* размер с таким номером нет */ }
      }

      return null;
    }

    /// <summary>
    /// Ограничение на количество зондируемых D-размеров одной фичи листового металла.
    /// </summary>
    private const int MaxProbedFeatureDimensions = 40;

    /// <summary>
    /// Читает полное имя размера (<c>Dimension.FullName</c>, типа <c>D1@Эскиз1</c>) и
    /// нормализует его (<see cref="VelumTemplateCatalogRules.NormalizeDimensionName"/>);
    /// при недоступности — короткое <c>Dimension.Name</c>.
    /// </summary>
    /// <remarks>
    /// У документа, созданного из шаблона, SolidWorks может вернуть <c>FullName</c> с хвостом
    /// имени тела/документа: <c>D1@Бобышка-Вытянуть1@Деталь1.Part</c>. Без нормализации такое
    /// имя попадало в таблицу карточки и в JSON каталога, а через
    /// <c>GetParameterValue</c>/<c>SetParameterValue</c> не резолвилось (см. случай 68).
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static string ReadDimensionFullName(Dimension dim)
    {
      try
      {
        string full = dim.FullName;
        if (!string.IsNullOrWhiteSpace(full))
          return VelumTemplateCatalogRules.NormalizeDimensionName(full.Trim());
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при чтении FullName размера — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при чтении FullName размера — " + ex.Message);
      }
      catch
      {
        // Падение FullName — откатываемся на короткое имя.
      }

      try
      {
        return (dim.Name ?? string.Empty).Trim();
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Безопасно определяет тип размера (<c>Dimension.GetType()</c> →
    /// <c>swDimensionParamType_e</c>); при сбое — <c>swDimensionParamTypeUnknown</c>.
    /// </summary>
    /// <param name="dim">COM-размер SolidWorks.</param>
    /// <returns>Значение <c>swDimensionParamType_e</c>.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static int ReadDimensionParamType(Dimension dim)
    {
      if (dim == null)
        return VelumTemplateUnitsRules.SwDimensionParamTypeUnknown;

      try
      {
        return dim.GetType();
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при GetType размера — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при GetType размера — " + ex.Message);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка GetType размера — " + ex.Message);
      }
      return VelumTemplateUnitsRules.SwDimensionParamTypeUnknown;
    }

    /// <summary>True — размер угловой (<c>swDimensionParamTypeDoubleAngular</c>).</summary>
    private static bool IsAngularDimension(Dimension dim)
      => VelumTemplateUnitsRules.IsAngularDimensionType(ReadDimensionParamType(dim));

    /// <summary>True — размер целочисленный (счётный, <c>swDimensionParamTypeInteger</c>).</summary>
    private static bool IsIntegerDimension(Dimension dim)
      => VelumTemplateUnitsRules.IsIntegerDimensionType(ReadDimensionParamType(dim));

    /// <summary>
    /// Безопасно читает значение размера в единицах карточки: для угловых — в градусах
    /// (из <c>SystemValue</c> в радианах), для целочисленных (кол-во позиций) — как есть,
    /// для линейных — в единицах длины документа
    /// (<c>ModelDocExtension.GetParameterValue(name, units)</c>, фолбэк
    /// <c>Dimension.SystemValue</c> × <c>MeterToUnitFactor</c>).
    /// </summary>
    /// <remarks>
    /// Угловой размер нельзя читать через <c>GetParameterValue(name, lengthUnit)</c>:
    /// значение хранится в радианах, а метод применяет к нему единицы ДЛИНЫ, из-за чего
    /// 30° (0.5236 рад) превращаются в 523.6. Для угловых единственный корректный путь —
    /// <c>Dimension.SystemValue</c> (радианы) с переводом в градусы (случай 74).
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static double? TryReadDimensionValue(ModelDoc2 doc, Dimension dim, string dimName, int lengthUnit)
    {
      // Угловой размер: SystemValue — радианы; в карточку пишем градусы, округлённые до
      // 2 знаков (COM даёт 30.0000000000001 вместо 30 — случай 77).
      if (IsAngularDimension(dim))
      {
        try
        {
          double radians = dim.SystemValue;
          double degrees = VelumTemplateUnitsRules.RoundToDisplayPrecision(
              VelumTemplateUnitsRules.RadiansToDegrees(radians));
          Logger.Info("Velum template parameter sync: угловой размер «" + dimName
              + "» (GetType=" + ReadDimensionParamType(dim) + "), SystemValue="
              + radians.ToString(CultureInfo.InvariantCulture) + " рад → "
              + degrees.ToString(CultureInfo.InvariantCulture) + "°");
          return degrees;
        }
        catch (AccessViolationException ex)
        {
          Logger.Warning("Velum template parameter sync: AV при чтении углового SystemValue «" +
              dimName + "» — " + ex.Message);
          return null;
        }
        catch (SEHException ex)
        {
          Logger.Warning("Velum template parameter sync: SEH при чтении углового SystemValue «" +
              dimName + "» — " + ex.Message);
          return null;
        }
        catch (Exception ex)
        {
          Logger.Warning("Velum template parameter sync: ошибка чтения углового размера «" +
              dimName + "» — " + ex.Message);
          return null;
        }
      }

      // Целочисленный (счётный) размер — кол-во позиций кругового/линейного массива и т. п.
      // SystemValue хранит само число (безразмерно); GetParameterValue(name, lengthUnit) его
      // не резолвит (→ −1), а фолбэк SystemValue × MeterToUnitFactor давал 4 → 4000 (случай 77).
      // Читаем SystemValue как есть (только округление от артефактов двойной точности).
      if (IsIntegerDimension(dim))
      {
        try
        {
          double count = VelumTemplateUnitsRules.RoundToDisplayPrecision(dim.SystemValue);
          Logger.Info("Velum template parameter sync: целочисленный размер «" + dimName
              + "» (GetType=" + ReadDimensionParamType(dim) + "), SystemValue="
              + count.ToString(CultureInfo.InvariantCulture));
          return count;
        }
        catch (AccessViolationException ex)
        {
          Logger.Warning("Velum template parameter sync: AV при чтении целочисленного SystemValue «" +
              dimName + "» — " + ex.Message);
          return null;
        }
        catch (SEHException ex)
        {
          Logger.Warning("Velum template parameter sync: SEH при чтении целочисленного SystemValue «" +
              dimName + "» — " + ex.Message);
          return null;
        }
        catch (Exception ex)
        {
          Logger.Warning("Velum template parameter sync: ошибка чтения целочисленного размера «" +
              dimName + "» — " + ex.Message);
          return null;
        }
      }

      // Основной путь: значение сразу в единицах документа (мм, если настройка — мм).
      // SolidWorks возвращает -1 как маркер ошибки (например, когда полное имя размера
      // не резолвится через GetParameterValue) — в этом случае не принимаем -1 за значение,
      // а проваливаемся к фолбэку через Dimension.SystemValue.
      try
      {
        ModelDocExtension ext = doc.Extension;
        if (ext != null)
        {
          double value = ext.GetParameterValue(dimName, lengthUnit);
          if (value > -0.5)
            return value;
        }
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при GetParameterValue «" +
            dimName + "» — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при GetParameterValue «" +
            dimName + "» — " + ex.Message);
      }
      catch
      {
        // Размер может быть нелинейным (угол) или недоступным — переходим к фолбэку.
      }

      // Фолбэк: SystemValue всегда в метрах — конвертируем в единицы документа.
      try
      {
        double meters = dim.SystemValue;
        return meters * VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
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

    /// <summary>
    /// Читает единицы длины документа (<c>GetUnits()[0]</c>, <c>swLengthUnit_e</c>).
    /// При недоступности возвращает <c>0</c> (swMM) — базовые единицы по умолчанию.
    /// </summary>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    internal static int ReadLengthUnit(ModelDoc2 doc)
    {
      try
      {
        object[] units = doc.GetUnits() as object[];
        return VelumTemplateUnitsRules.ResolveLengthUnit(units, 0);
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при GetUnits — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при GetUnits — " + ex.Message);
      }
      catch
      {
        // Не удалось прочитать единицы — по умолчанию миллиметры.
      }
      return 0;
    }

    // ── Вспомогательные методы записи ────────────────────────────────────────

    /// <summary>
    /// Пытается применить параметр к документу.
    /// Числовой параметр с полным именем (типа <c>D1@Эскиз1</c>) записывается
    /// через <c>ModelDocExtension.SetParameterValue</c> — это обновляет размер
    /// эскиза в единицах длины документа.
    /// Текстовые параметры не записываются (пишутся только размеры).
    /// </summary>
    /// <remarks>
    /// PIA (Xarial.XCad.SolidWorks 0.8.1):
    /// <list type="bullet">
    ///   <item><description><c>ModelDocExtension.SetParameterValue(name, value, units)</c> — записывает значение размера в единицах <c>units</c> (<c>swLengthUnit_e</c>).</description></item>
    /// </list>
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryApplyParameterToDocument(
        ModelDoc2 doc,
        string name,
        string value,
        string type,
        int lengthUnit,
        out string error)
    {
      error = null;
      if (doc == null)
      {
        error = "Документ недоступен.";
        return false;
      }

      // Имя размера могло быть сохранено прежним сервисом с расширением документа
      // (…@Деталь1.Part); через SetParameterValue оно не резолвится — отрезаем расширение.
      name = VelumTemplateCatalogRules.NormalizeDimensionName(name);

      // Применяются только числовые параметры — размеры эскизов (D1@Эскиз1) и параметры
      // листового металла (Толщина@Листовой металл и т. п.).
      // Текстовые параметры не записываются (требование: не писать Custom Properties).
      if (type != "number")
      {
        error = "Параметр «" + name + "»: применяется только числовое значение; текстовые параметры не записываются.";
        return false;
      }

      double numberValue;
      if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out numberValue))
      {
        error = "Параметр «" + name + "»: не является числом («" + value + "»).";
        return false;
      }

      // Именованные параметры листа («Толщина@Листовой металл1», «Радиус гиба@…») не являются
      // размерами: doc.Parameter и SetParameterValue их не принимают — значение пишется через
      // определение фичи (GetDefinition → ModifyDefinition), случай 73.
      string sheetMetalError;
      if (TryApplySheetMetalFeature(doc, name, numberValue, lengthUnit, out sheetMetalError))
        return true;

      string dimensionError;
      if (TryApplyDimensionValue(doc, name, numberValue, lengthUnit, out dimensionError))
        return true;

      error = sheetMetalError ?? dimensionError
          ?? ("Не удалось применить параметр «" + name + "».");
      return false;
    }

    /// <summary>
    /// Записывает значение общими путями: <c>Dimension.SystemValue</c> (линейные — метры,
    /// угловые — радианы) и фолбэк <c>ModelDocExtension.SetParameterValue</c>
    /// в единицах документа (для угловых — <c>swDEGREES</c>).
    /// </summary>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="name">Нормализованное имя размера.</param>
    /// <param name="numberValue">Значение в единицах карточки (единицы длины либо градусы).</param>
    /// <param name="lengthUnit">Единица длины документа (<c>swLengthUnit_e</c>).</param>
    /// <param name="error">Сообщение об ошибке или <c>null</c>.</param>
    /// <returns>true — значение записано.</returns>
    /// <remarks>
    /// Признак углового размера определяется по <c>Dimension.GetType()</c>
    /// (<c>swDimensionParamTypeDoubleAngular</c>). Угловой нельзя писать через
    /// <c>SetParameterValue(name, value, lengthUnit)</c>: единицы ДЛИНЫ применяются к
    /// радианам, и 30° улетают в неверную геометрию (случай 74).
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryApplyDimensionValue(
        ModelDoc2 doc, string name, double numberValue, int lengthUnit, out string error)
    {
      error = null;

      // Путь 1: прямая запись SystemValue через COM-размер — работает и на
      // несохранённом документе, созданном из шаблона, в отличие от SetParameterValue (E112).
      // Метрическая база зависит от природы размера: метры для линейных, радианы для угловых.
      double unitFactor = VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
      if (unitFactor <= 0d)
        unitFactor = 1000.0;

      try
      {
        Dimension dim = null;
        try { dim = doc.Parameter(name) as Dimension; }
        catch (AccessViolationException ex)
        {
          Logger.Warning("Velum template parameter sync: AV при Parameter «" + name + "» — " + ex.Message);
        }
        catch (SEHException ex)
        {
          Logger.Warning("Velum template parameter sync: SEH при Parameter «" + name + "» — " + ex.Message);
        }
        catch
        {
          // Имя не резолвится как COM-размер — переходим к SetParameterValue.
        }

        if (dim != null)
        {
          int paramType = ReadDimensionParamType(dim);
          bool angular = VelumTemplateUnitsRules.IsAngularDimensionType(paramType);
          bool integer = VelumTemplateUnitsRules.IsIntegerDimensionType(paramType);
          // Счётный (целочисленный) размер безразмерен — SystemValue хранит само число,
          // конвертация единиц к нему неприменима (иначе 4 → 0,004, случай 77).
          double systemValue = integer
              ? numberValue
              : VelumTemplateUnitsRules.ConvertDisplayToSystemValue(numberValue, angular, lengthUnit);
          try
          {
            dim.SystemValue = systemValue;
            if (angular)
            {
              Logger.Info("Velum template parameter sync: угловой размер «" + name + "» записан "
                  + numberValue.ToString(CultureInfo.InvariantCulture) + "° → SystemValue="
                  + systemValue.ToString(CultureInfo.InvariantCulture) + " рад");
            }
            else if (integer)
            {
              Logger.Info("Velum template parameter sync: целочисленный размер «" + name
                  + "» записан как есть (без конвертации единиц) = "
                  + systemValue.ToString(CultureInfo.InvariantCulture));
            }
            return true;
          }
          catch (Exception sysEx)
          {
            Logger.Warning("Velum template parameter sync: AV/SEH/COM при SystemValue «" +
                name + "» — " + sysEx.Message);
            // Откат к SetParameterValue.
          }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка пути SystemValue «" +
            name + "» — " + ex.Message);
      }

      // Путь 2 (фолбэк): SetParameterValue. Второй аргумент единиц трактуется SW по природе
      // размера — для угловых это swAngleUnit_e, поэтому градусы передаём со swDEGREES (=0),
      // а не с единицами длины документа.
      try
      {
        ModelDocExtension ext = doc.Extension;
        if (ext == null)
        {
          error = "Extension недоступен.";
          return false;
        }

        int angleUnitDegrees = (int)swAngleUnit_e.swDEGREES;
        int setResult = ext.SetParameterValue(name, numberValue, angleUnitDegrees);
        if (setResult == 0)
          return true;
        setResult = ext.SetParameterValue(name, numberValue, lengthUnit);
        if (setResult == 0)
          return true;
        error = "Не удалось установить размер «" + name + "» — SetParameterValue вернул " + setResult;
        return false;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при SetParameterValue «" +
            name + "» — " + ex.Message);
        error = "SolidWorks вернул ошибку доступа при установке размера «" + name + "».";
        return false;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при SetParameterValue «" +
            name + "» — " + ex.Message);
        error = "SolidWorks вернул ошибку COM при установке размера «" + name + "».";
        return false;
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка при SetParameterValue «" +
            name + "» — " + ex.Message);
        error = "Не удалось установить размер «" + name + "»: " + ex.Message;
        return false;
      }
    }

    /// <summary>
    /// Записывает именованный параметр листового металла через определение фичи:
    /// поиск фичи по имени после <c>@</c> → <c>GetDefinition()</c> →
    /// <c>ISheetMetalFeatureData.&lt;свойство&gt;</c> → <c>ModifyDefinition</c>.
    /// </summary>
    /// <remarks>
    /// SolidWorks не считает параметры листа размерами: <c>doc.Parameter("Толщина@…")</c>
    /// возвращает <c>null</c>, а <c>SetParameterValue</c> не находит имя, поэтому для
    /// <c>Толщина</c>/<c>Радиус гиба</c>/<c>K-фактор</c>/<c>Гибка</c> единственная надёжная
    /// запись — через определение фичи (случай 73). Свойства <c>Thickness</c>/
    /// <c>BendRadius</c>/<c>BendAllowance</c> принимают метры, <c>KFactor</c> безразмерен.
    /// </remarks>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="name">Имя параметра вида <c>&lt;свойство&gt;@&lt;фича&gt;</c>.</param>
    /// <param name="numberValue">Значение в единицах документа.</param>
    /// <param name="lengthUnit">Единица длины документа (<c>swLengthUnit_e</c>).</param>
    /// <param name="error">Сообщение об ошибке; <c>null</c> — имя не относится к параметрам листа.</param>
    /// <returns>true — свойство фичи изменено.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryApplySheetMetalFeature(
        ModelDoc2 doc, string name, double numberValue, int lengthUnit, out string error)
    {
      error = null;

      string mapped;
      string featureName;
      if (!VelumTemplateCatalogRules.TryParseSheetMetalParameter(name, out mapped, out featureName))
        return false;   // обычное имя размера — обрабатывается общими путями

      if (mapped == "OffsetRatio")
      {
        error = "Параметр «" + name + "»: запись коэффициента смещения не поддерживается "
            + "используемой версией SolidWorks API.";
        return false;
      }

      Feature feature = FindSheetMetalFeature(doc, featureName);
      if (feature == null)
      {
        error = "Параметр «" + name + "»: фича листового металла «" + featureName + "» не найдена.";
        return false;
      }

      // ModifyDefinition и GetSpecificFeature2 для листовой фичи требуют, чтобы фича была
      // выбрана (иначе GetSpecificFeature2 возвращает null, а ModifyDefinition даёт ложный
      // true без изменения геометрии — живая проверка 2026-12-05). Выбираем через Select2.
      bool selected = false;
      try { selected = feature.Select2(false, 0); }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: Select2 «" + name + "» — " + ex.Message);
      }
      Logger.Info("Velum template parameter sync: выбор листовой фичи «" + featureName + "» Select2=" + selected);

      object def = null;
      try { def = feature.GetDefinition(); }
      catch (Exception ex)
      {
        error = "Параметр «" + name + "»: GetDefinition — " + ex.Message;
        return false;
      }

      Logger.Info("Velum template parameter sync: GetDefinition «" + name + "» вернул тип «"
          + (def == null ? "null" : def.GetType().FullName) + "»");

      ISheetMetalFeatureData smData = def as ISheetMetalFeatureData;
      if (smData == null)
      {
        error = "Параметр «" + name + "»: определение фичи не является данными листового металла.";
        return false;
      }

      // Толщина/радиус/гибка — метры; K-фактор безразмерен.
      double unitFactor = VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
      if (unitFactor <= 0d)
        unitFactor = 1000.0;
      bool isRatio = mapped == "KFactor";
      double target = isRatio ? numberValue : numberValue / unitFactor;

      // Листовые length-параметры (толщина, радиус гиба, гибка) в SolidWorks — настоящие
      // параметры: надёжнее всего пишутся SetParameterValue/Parameter.SystemValue. Для фичи
      // типа SheetMetal ModifyDefinition часто возвращает true, но геометрию НЕ меняет
      // (значение берётся из параметра/таблицы). Пробуем параметрические пути первыми и
      // верифицируем чтением обратно (случай 73, запись).
      if (!isRatio)
      {
        string via;
        string readBack;
        if (TryWriteLengthParameterByName(doc, name, numberValue, lengthUnit, out via, out readBack))
        {
          try { doc.ForceRebuild3(false); }
          catch (Exception rbEx)
          {
            Logger.Warning("Velum template parameter sync: ForceRebuild3 после «" + name + "» — " + rbEx.Message);
          }
          Logger.Info("Velum template parameter sync: листовой параметр «" + name + "» записан (" + via
              + "), запрошено=" + numberValue.ToString(CultureInfo.InvariantCulture)
              + ", прочитано обратно=" + readBack);
          return true;
        }
        Logger.Info("Velum template parameter sync: листовой параметр «" + name + "» не применён параметрически"
            + " (запрошено=" + numberValue.ToString(CultureInfo.InvariantCulture)
            + ", прочитано=" + readBack + ") — пробуем запись через GetSpecificFeature2");
      }

      // Толщина в шаблоне может управляться глобальной переменной с тем же именем
      // (скриншот: глобальная переменная «Толщина» = 5, размер «Толщина@Листовой металл» = 5).
      // Изменение свойства Thickness/ModifyDefinition тогда игнорируется — правим переменную.
      if (mapped == "Thickness")
      {
        string gvDetail;
        if (TrySetGlobalVariable(doc, "Толщина", numberValue, out gvDetail))
        {
          try { doc.ForceRebuild3(false); } catch { }
          string rb = ReadBackSheetMetalProperty(feature, mapped, unitFactor);
          Logger.Info("Velum template parameter sync: листовой параметр «" + name + "» записан через "
              + gvDetail + ", прочитано обратно (ед. док.)=" + rb);
          return true;
        }
        Logger.Info("Velum template parameter sync: глобальная переменная «Толщина» не изменена ("
            + gvDetail + ")");
      }

      // Прямой именованный размер: толщина в шаблоне — «Толщина@Листовой металл» (без
      // числового суффикса фичи «…1»), поэтому пробуем оба варианта имени. Именованный размер
      // резолвится Parameter.SystemValue/SetParameterValue даже когда свойство Thickness
      // перекрыто (скриншот шаблона, доработка 8).
      string localizedName;
      if (LocalizedNameByProperty.TryGetValue(mapped, out localizedName))
      {
        string baseFeature = StripTrailingDigits(featureName);
        string[] namedCandidates =
        {
          localizedName + "@" + baseFeature,
          localizedName + "@" + featureName
        };

        foreach (string cand in namedCandidates)
        {
          string via;
          string rb;
          if (TryWriteLengthParameterByName(doc, cand, numberValue, lengthUnit, out via, out rb))
          {
            try { doc.ForceRebuild3(false); } catch { }
            string rb2 = ReadBackSheetMetalProperty(feature, mapped, unitFactor);
            Logger.Info("Velum template parameter sync: листовой параметр «" + name + "» записан через"
                + " именованный размер «" + cand + "» (" + via + "), прочитано=" + rb
                + ", прочитано обратно (ед. док.)=" + rb2);
            return true;
          }
        }
      }

      // Радиус гиба в шаблоне — это размер (D1@Листовой металл), а не свойство BendRadius:
      // ищем D-размер по текущему значению свойства и пишем в него.
      double? currentDoc = TryReadSheetMetalPropertyValue(feature, mapped, unitFactor);
      if (currentDoc.HasValue && currentDoc.Value > 0d)
      {
        string dimDetail;
        if (TryWriteSheetMetalDimensionByValue(doc, featureName, currentDoc.Value, numberValue,
            lengthUnit, isRatio, out dimDetail))
        {
          try { doc.ForceRebuild3(false); } catch { }
          string rb = ReadBackSheetMetalProperty(feature, mapped, unitFactor);
          Logger.Info("Velum template parameter sync: листовой параметр «" + name + "» записан через "
              + dimDetail + ", прочитано обратно (ед. док.)=" + rb);
          return true;
        }
        Logger.Info("Velum template parameter sync: размер для «" + name + "» не найден ("
            + dimDetail + ")");
      }

      // Путь через GetSpecificFeature2 + InvokeMember (без приведения к интерфейсу).
      // ModifyDefinition для листовых фич ожидает объект из GetSpecificFeature2, а не из
      // GetDefinition: передача GetDefinition-объекта даёт ModifyDefinition=true без изменения
      // геометрии (живая проверка 2026-12-05). Свойства ставим InvokeMember (E121: as/is к
      // RCW из GetSpecificFeature2 не работает). Верификация — чтение через InvokeMember.
      string smErr;
      if (TryApplySheetMetalFeatureViaSpecific(feature, doc, mapped, target, out smErr))
      {
        try { doc.ForceRebuild3(false); }
        catch (Exception rbEx)
        {
          Logger.Warning("Velum template parameter sync: ForceRebuild3 после «" + name + "» — " + rbEx.Message);
        }
        Logger.Info("Velum template parameter sync: листовой параметр «" + name + "» записан"
            + " через GetSpecificFeature2/ModifyDefinition, запрошено="
            + numberValue.ToString(CultureInfo.InvariantCulture) + ", " + smErr);
        return true;
      }
      Logger.Info("Velum template parameter sync: листовой параметр «" + name + "» не применён через"
          + " GetSpecificFeature2 (" + smErr + ") — пробуем ModifyDefinition(GetDefinition)");

      // Изменение определения фичи требует предварительного захвата ссылок (AccessSelections):
      // без него SolidWorks молча отклоняет запись (ModifyDefinition возвращает true, но
      // геометрия не меняется). AccessSelections(doc, null) переводит модель в состояние
      // отката; ReleaseSelectionAccess обязателен в finally, иначе документ «зависает» в rollback.
      bool accessed = false;
      try
      {
        ModelDoc mdoc = doc as ModelDoc;
        accessed = mdoc != null && smData.AccessSelections(mdoc, null);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: AccessSelections «" + name + "» — " + ex.Message);
      }
      if (!accessed)
        Logger.Warning("Velum template parameter sync: AccessSelections вернул false для «" + name
            + "» — запись определения может не примениться.");

      try
      {
        // Толщина из материала перекрывает ручное значение — снимаем флаг, иначе Thickness игнорируется.
        if (mapped == "Thickness")
        {
          try { smData.UseMaterialSheetMetalParameters = false; }
          catch (Exception ex)
          {
            Logger.Warning("Velum template parameter sync: UseMaterialSheetMetalParameters — " + ex.Message);
          }
        }

        // K-фактор значим только при способе расчёта «K-фактор»; иначе SW отбросит запись.
        if (mapped == "KFactor")
        {
          try { smData.BendAllowanceType = (int)swBendAllowanceTypes_e.swBendAllowanceKFactor; }
          catch (Exception ex)
          {
            Logger.Warning("Velum template parameter sync: BendAllowanceType — " + ex.Message);
          }
        }

        switch (mapped)
        {
          case "Thickness":
            smData.Thickness = target;
            break;
          case "BendRadius":
            smData.BendRadius = target;
            break;
          case "KFactor":
            smData.KFactor = target;
            break;
          case "BendAllowance":
            smData.BendAllowance = target;
            break;
        }

        bool modified = false;
        try { modified = feature.ModifyDefinition(def, doc, null); }
        catch (Exception modEx)
        {
          Logger.Warning("Velum template parameter sync: ModifyDefinition «" + name + "» — " + modEx.Message);
        }

        if (!modified)
        {
          error = "Параметр «" + name + "»: ModifyDefinition отклонил изменение (вернул false).";
          return false;
        }

        // Лист пересобирается только форсированным rebuild: обычный EditRebuild3 не
        // пересчитывает фичу листа после ModifyDefinition (значения остаются дефолтными).
        try { doc.ForceRebuild3(false); }
        catch (Exception rbEx)
        {
          Logger.Warning("Velum template parameter sync: ForceRebuild3 после «" + name + "» — " + rbEx.Message);
        }

        // Read-back: перечитать значение из свежего GetDefinition, чтобы отличить
        // «ModifyDefinition не применил» (старое значение) от «применил, но геометрию
        // перекрывает переопределение материала/тела» (новое значение, но деталь дефолтная).
        string readBack = ReadBackSheetMetalProperty(feature, mapped, unitFactor);
        Logger.Info("Velum template parameter sync: записан параметр листового металла «"
            + name + "» = " + numberValue.ToString(CultureInfo.InvariantCulture)
            + " через определение фичи (ModifyDefinition=true, accessed=" + accessed
            + "), прочитано обратно (ед. док.)=" + readBack);
        return true;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при записи «" + name + "» — " + ex.Message);
        error = "SolidWorks вернул ошибку доступа при записи «" + name + "».";
        return false;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при записи «" + name + "» — " + ex.Message);
        error = "SolidWorks вернул ошибку COM при записи «" + name + "».";
        return false;
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка записи «" + name + "» — " + ex.Message);
        error = "Не удалось записать «" + name + "»: " + ex.Message;
        return false;
      }
      finally
      {
        if (accessed)
        {
          try { smData.ReleaseSelectionAccess(); }
          catch (Exception ex)
          {
            Logger.Warning("Velum template parameter sync: ReleaseSelectionAccess «" + name + "» — " + ex.Message);
          }
        }
      }
    }

    /// <summary>
    /// Публичная обёртка для записи именованного параметра листа из фабрики,
    /// где значение уже конвертировано в метры (<c>parsed / unitFactor</c>).
    /// Для K-фактора (безразмерный) конвертер фабрики делит значение на единицу
    /// длины — здесь восстанавливаем документ-единицы умножением обратно.
    /// </summary>
    internal static bool TryApplySheetMetalFeatureFromMeters(
        ModelDoc2 doc, string name, double meters, int lengthUnit, out string error)
    {
      int at = name.IndexOf('@');
      if (at <= 0 || at >= name.Length - 1)
      {
        error = null;
        return false;
      }

      string mapped;
      string featureName;
      if (!VelumTemplateCatalogRules.TryParseSheetMetalParameter(name, out mapped, out featureName))
      {
        error = null;
        return false;
      }

      // meters * unitFactor = исходное значение карточки в единицах документа.
      double unitFactor = VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
      if (unitFactor <= 0d)
        unitFactor = 1000.0;
      double docUnits = meters * unitFactor;
      return TryApplySheetMetalFeature(doc, name, docUnits, lengthUnit, out error);
    }

    /// <summary>
    /// Записывает length-параметр листа по полному имени и верифицирует чтением обратно.
    /// Пробует два пути: <c>ModelDocExtension.SetParameterValue</c> (единицы документа) и
    /// <c>ModelDoc2.Parameter(name).SystemValue</c> (метры). Успех — когда прочитанное обратно
    /// значение совпало с запрошенным (для фичи <c>SheetMetal</c> <c>ModifyDefinition</c> может
    /// врать, поэтому верификация обязательна — случай 73).
    /// </summary>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="name">Полное имя параметра (<c>Толщина@Листовой металл1</c>).</param>
    /// <param name="docValue">Значение в единицах документа.</param>
    /// <param name="lengthUnit">Единица длины документа (<c>swLengthUnit_e</c>).</param>
    /// <param name="via">Сработавший путь (<c>SetParameterValue</c> / <c>Parameter.SystemValue</c>).</param>
    /// <param name="readBack">Прочитанное обратно значение (для журнала) или пустая строка.</param>
    /// <returns>true — значение записано и подтверждено чтением.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryWriteLengthParameterByName(
        ModelDoc2 doc, string name, double docValue, int lengthUnit,
        out string via, out string readBack)
    {
      via = string.Empty;
      readBack = string.Empty;
      double tol = Math.Max(1e-4, Math.Abs(docValue) * 1e-3);

      // Путь 1: SetParameterValue в единицах документа.
      try
      {
        ModelDocExtension ext = doc.Extension;
        if (ext != null)
        {
          int setRes = ext.SetParameterValue(name, docValue, lengthUnit);
          double rb = ext.GetParameterValue(name, lengthUnit);
          readBack = rb.ToString(CultureInfo.InvariantCulture);
          if (setRes == 0 && rb > -0.5 && Math.Abs(rb - docValue) <= tol)
          {
            via = "SetParameterValue";
            return true;
          }
        }
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum template parameter sync: AV при SetParameterValue «" + name + "» — " + ex.Message);
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum template parameter sync: SEH при SetParameterValue «" + name + "» — " + ex.Message);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: SetParameterValue «" + name + "» — " + ex.Message);
      }

      // Путь 2: Parameter(name).SystemValue (метры).
      try
      {
        double factor = VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
        if (factor <= 0d)
          factor = 1000.0;
        Dimension dim = doc.Parameter(name) as Dimension;
        if (dim != null)
        {
          dim.SystemValue = docValue / factor;
          double rb2 = dim.SystemValue * factor;
          readBack = rb2.ToString(CultureInfo.InvariantCulture);
          if (Math.Abs(rb2 - docValue) <= tol)
          {
            via = "Parameter.SystemValue";
            return true;
          }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: Parameter/SystemValue «" + name + "» — " + ex.Message);
      }

      return false;
    }

    /// <summary>
    /// Записывает свойство листа через <c>GetSpecificFeature2()</c> и <c>InvokeMember</c>
    /// (без приведения RCW к COM-интерфейсу), затем <c>ModifyDefinition(specific, doc, null)</c>.
    /// </summary>
    /// <remarks>
    /// Для листовых фич <c>ModifyDefinition</c> ожидает объект из <c>GetSpecificFeature2()</c>,
    /// а не из <c>GetDefinition()</c>: передача GetDefinition-объекта даёт возврат <c>true</c>
    /// без изменения геометрии (живая проверка 2026-12-05). Свойства читаются/ставятся через
    /// <c>Type.InvokeMember</c>, т.к. <c>as</c>/<c>is</c> к RCW из <c>GetSpecificFeature2()</c>
    /// не применяются (E121). Верификация — повторное чтение свойства (read-back).
    /// </remarks>
    /// <param name="feature">Фича листового металла.</param>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="mapped">Имя свойства (<c>Thickness</c>/<c>BendRadius</c>/<c>KFactor</c>/<c>BendAllowance</c>).</param>
    /// <param name="target">Значение в метрах (для <c>KFactor</c> — безразмерное).</param>
    /// <param name="detail">Диагностика: результат и read-back для журнала.</param>
    /// <returns>true — значение применено и подтверждено чтением.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryApplySheetMetalFeatureViaSpecific(
        Feature feature, ModelDoc2 doc, string mapped, double target, out string detail)
    {
      detail = string.Empty;

      object specific;
      try { specific = feature.GetSpecificFeature2(); }
      catch (Exception ex)
      {
        detail = "GetSpecificFeature2: " + ex.Message;
        return false;
      }
      if (specific == null)
      {
        detail = "GetSpecificFeature2 вернул null";
        return false;
      }

      // Толщина из материала перекрывает ручное значение — снимаем флаг до записи.
      if (mapped == "Thickness")
        TrySetComProperty(specific, "UseMaterialSheetMetalParameters", false);

      // K-фактор значим только при способе расчёта «K-фактор».
      if (mapped == "KFactor")
        TrySetComProperty(specific, "BendAllowanceType", (int)swBendAllowanceTypes_e.swBendAllowanceKFactor);

      bool accessed = false;
      object accRes;
      if (TryInvokeCom(specific, "AccessSelections", new object[] { doc, null }, out accRes))
        accessed = accRes is bool && (bool)accRes;

      try
      {
        if (!TrySetComProperty(specific, mapped, target))
        {
          detail = "InvokeMember SetProperty «" + mapped + "» не выполнен";
          return false;
        }

        bool modified = false;
        object modRes;
        if (TryInvokeCom(feature, "ModifyDefinition", new object[] { specific, doc, null }, out modRes))
          modified = modRes is bool && (bool)modRes;

        // Read-back: перечитаем свойство из свежего GetSpecificFeature2.
        string readBack = "н/д";
        bool matched = false;
        try
        {
          object spec2 = feature.GetSpecificFeature2();
          object rb;
          if (spec2 != null && TryGetComProperty(spec2, mapped, out rb) && rb != null)
          {
            double rbVal = Convert.ToDouble(rb, CultureInfo.InvariantCulture);
            readBack = rbVal.ToString(CultureInfo.InvariantCulture);
            matched = Math.Abs(rbVal - target) <= Math.Max(1e-5, Math.Abs(target) * 1e-3);
          }
        }
        catch (Exception ex)
        {
          readBack = "ошибка: " + ex.Message;
        }

        detail = "ModifyDefinition=" + modified + ", accessed=" + accessed
            + ", прочитано обратно=" + readBack;
        return modified && matched;
      }
      finally
      {
        if (accessed)
        {
          object rel;
          TryInvokeCom(specific, "ReleaseSelectionAccess", null, out rel);
        }
      }
    }

    /// <summary>Вызывает COM-метод через <c>InvokeMember</c>; возвращает false при сбое.</summary>
    private static bool TryInvokeCom(object target, string member, object[] args, out object result)
    {
      result = null;
      if (target == null)
        return false;
      try
      {
        result = target.GetType().InvokeMember(member,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.InvokeMethod,
            null, target, args);
        return true;
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: InvokeMember «" + member + "» — " + ex.Message);
        return false;
      }
    }

    /// <summary>Ставит COM-свойство через <c>InvokeMember(SetProperty)</c>; возвращает false при сбое.</summary>
    private static bool TrySetComProperty(object target, string member, object value)
    {
      if (target == null)
        return false;
      try
      {
        target.GetType().InvokeMember(member,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.SetProperty,
            null, target, new object[] { value });
        return true;
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: SetProperty «" + member + "» — " + ex.Message);
        return false;
      }
    }

    /// <summary>Читает COM-свойство через <c>InvokeMember(GetProperty)</c>; возвращает false при сбое.</summary>
    private static bool TryGetComProperty(object target, string member, out object result)
    {
      result = null;
      if (target == null)
        return false;
      try
      {
        result = target.GetType().InvokeMember(member,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.GetProperty,
            null, target, null);
        return true;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Перечитывает свойство листа из свежего <c>GetDefinition()</c> (в единицах документа;
    /// для <c>KFactor</c> — безразмерно) для диагностики после <c>ModifyDefinition</c>.
    /// </summary>
    /// <param name="feature">Фича листового металла.</param>
    /// <param name="mapped">Имя свойства (<c>Thickness</c>/<c>BendRadius</c>/<c>KFactor</c>/<c>BendAllowance</c>).</param>
    /// <param name="unitFactor">Множитель метры→единицы документа.</param>
    /// <returns>Значение в единицах документа (строка) или «н/д» при сбое чтения.</returns>
    private static string ReadBackSheetMetalProperty(Feature feature, string mapped, double unitFactor)
    {
      try
      {
        object fresh = feature.GetDefinition();
        ISheetMetalFeatureData d = fresh as ISheetMetalFeatureData;
        if (d == null)
          return "н/д (as=null)";

        double v;
        switch (mapped)
        {
          case "Thickness": v = d.Thickness * unitFactor; break;
          case "BendRadius": v = d.BendRadius * unitFactor; break;
          case "BendAllowance": v = d.BendAllowance * unitFactor; break;
          case "KFactor": v = d.KFactor; break;
          default: return "н/д";
        }
        return v.ToString(CultureInfo.InvariantCulture);
      }
      catch (Exception ex)
      {
        return "ошибка: " + ex.Message;
      }
    }

    /// <summary>
    /// Читает числовое значение свойства листа из свежего <c>GetDefinition()</c>
    /// (в единицах документа; <c>KFactor</c> — безразмерно); <c>null</c> — сбой.
    /// </summary>
    /// <param name="feature">Фича листового металла.</param>
    /// <param name="mapped">Имя свойства (<c>Thickness</c>/<c>BendRadius</c>/<c>KFactor</c>/<c>BendAllowance</c>).</param>
    /// <param name="unitFactor">Множитель метры→единицы документа.</param>
    /// <returns>Значение в единицах документа или <c>null</c>.</returns>
    private static double? TryReadSheetMetalPropertyValue(Feature feature, string mapped, double unitFactor)
    {
      try
      {
        object fresh = feature.GetDefinition();
        ISheetMetalFeatureData d = fresh as ISheetMetalFeatureData;
        if (d == null)
          return null;

        switch (mapped)
        {
          case "Thickness": return d.Thickness * unitFactor;
          case "BendRadius": return d.BendRadius * unitFactor;
          case "BendAllowance": return d.BendAllowance * unitFactor;
          case "KFactor": return d.KFactor;
          default: return null;
        }
      }
      catch
      {
        return null;
      }
    }

    /// <summary>
    /// Отрезает числовой суффикс в конце имени (<c>Листовой металл1</c> → <c>Листовой металл</c>).
    /// Имена размеров листа в менеджере уравнений могут быть без суффикса фичи
    /// (скриншот шаблона: <c>Толщина@Листовой металл</c>, а фича — «Листовой металл1»).
    /// </summary>
    private static string StripTrailingDigits(string name)
    {
      string value = (name ?? string.Empty).Trim();
      int i = value.Length;
      while (i > 0 && char.IsDigit(value[i - 1]))
        i--;
      return i > 0 && i < value.Length ? value.Substring(0, i).Trim() : value;
    }

    /// <summary>
    /// Записывает глобальную переменную SolidWorks (<c>IEquationMgr.GlobalVariable[i]</c>)
    /// по имени: толщина листа в шаблоне может управляться глобальной переменной
    /// «Толщина» (скриншот шаблона), и тогда изменение свойства <c>Thickness</c> игнорируется.
    /// </summary>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="varName">Имя глобальной переменной (<c>Толщина</c>).</param>
    /// <param name="docValue">Значение в единицах документа.</param>
    /// <param name="detail">Диагностика для журнала.</param>
    /// <returns>true — переменная найдена и изменена.</returns>
    private static bool TrySetGlobalVariable(ModelDoc2 doc, string varName, double docValue, out string detail)
    {
      detail = string.Empty;
      EquationMgr mgr;
      try { mgr = doc.GetEquationMgr() as EquationMgr; }
      catch (Exception ex)
      {
        detail = "GetEquationMgr: " + ex.Message;
        return false;
      }
      if (mgr == null)
      {
        detail = "EquationMgr=null";
        return false;
      }

      int count = 0;
      try { count = mgr.GetCount(); }
      catch (Exception ex)
      {
        detail = "GetCount: " + ex.Message;
        return false;
      }

      for (int i = 0; i < count; i++)
      {
        try
        {
          if (!mgr.GlobalVariable[i])
            continue;

          string name = VelumTemplateCatalogRules.ParseEquationParameterName(mgr.Equation[i]);
          if (!string.Equals(name, varName, StringComparison.OrdinalIgnoreCase))
            continue;

          string newEquation = "\"" + varName + "\" = "
              + docValue.ToString(CultureInfo.InvariantCulture);
          mgr.Equation[i] = newEquation;
          detail = "глобальная переменная «" + varName + "» = "
              + docValue.ToString(CultureInfo.InvariantCulture) + " («" + newEquation + "»)";
          return true;
        }
        catch (Exception ex)
        {
          detail = "уравнение #" + i + ": " + ex.Message;
        }
      }

      detail = "глобальная переменная «" + varName + "» не найдена (уравнений=" + count + ")";
      return false;
    }

    /// <summary>
    /// Находит размер листа по его ТЕКУЩЕМУ значению и записывает новое: перебирает
    /// <c>D1..D20@&lt;фича&gt;</c> и <c>D1..D20@&lt;фича без суффикса&gt;</c>, сравнивает
    /// прочитанное значение с текущим свойством фичи. Нужен для радиуса гиба, который в
    /// шаблоне является размером (<c>D1@Листовой металл</c>), а не свойством <c>BendRadius</c>.
    /// </summary>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="featureName">Имя фичи листового металла.</param>
    /// <param name="currentDocValue">Текущее значение свойства в единицах документа.</param>
    /// <param name="targetDocValue">Новое значение в единицах документа.</param>
    /// <param name="lengthUnit">Единица длины документа.</param>
    /// <param name="isDimensionless">true — значение безразмерное (<c>KFactor</c>): не пересчитывать в метры.</param>
    /// <param name="detail">Диагностика для журнала.</param>
    /// <returns>true — размер найден, записан и подтверждён чтением.</returns>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryWriteSheetMetalDimensionByValue(
        ModelDoc2 doc, string featureName, double currentDocValue, double targetDocValue,
        int lengthUnit, bool isDimensionless, out string detail)
    {
      detail = string.Empty;
      string baseName = StripTrailingDigits(featureName);
      double factor = VelumTemplateUnitsRules.MeterToUnitFactor(lengthUnit);
      if (factor <= 0d)
        factor = 1000.0;
      double tol = Math.Max(1e-2, Math.Abs(currentDocValue) * 5e-2);

      for (int n = 1; n <= 20; n++)
      {
        string[] names =
        {
          "D" + n.ToString(CultureInfo.InvariantCulture) + "@" + featureName,
          "D" + n.ToString(CultureInfo.InvariantCulture) + "@" + baseName
        };

        foreach (string candidate in names)
        {
          double? value = TryReadParameterValueByName(doc, candidate, lengthUnit);
          if (!value.HasValue)
          {
            try
            {
              Dimension d = doc.Parameter(candidate) as Dimension;
              if (d != null)
                value = isDimensionless ? d.SystemValue : d.SystemValue * factor;
            }
            catch { }
          }

          if (!value.HasValue || Math.Abs(value.Value - currentDocValue) > tol)
            continue;

          if (isDimensionless)
          {
            // Безразмерный размер (K-фактор): SystemValue пишется как есть, без пересчёта в метры.
            try
            {
              Dimension d = doc.Parameter(candidate) as Dimension;
              if (d == null)
                continue;
              d.SystemValue = targetDocValue;
              double rb = d.SystemValue;
              if (Math.Abs(rb - targetDocValue) <= Math.Max(1e-5, Math.Abs(targetDocValue) * 1e-3))
              {
                detail = "размер «" + candidate + "» (SystemValue), прочитано="
                    + rb.ToString(CultureInfo.InvariantCulture);
                return true;
              }
            }
            catch { }
            continue;
          }

          string via;
          string readBack;
          if (TryWriteLengthParameterByName(doc, candidate, targetDocValue, lengthUnit, out via, out readBack))
          {
            detail = "размер «" + candidate + "» (" + via + "), прочитано=" + readBack;
            return true;
          }
        }
      }

      detail = "D-размер со значением " + currentDocValue.ToString(CultureInfo.InvariantCulture)
          + " не найден";
      return false;
    }

    /// <summary>
    /// Ищет фичу листового металла по имени (<c>Feature.Name</c>, без учёта регистра);
    /// тип проверяется по <c>GetTypeName2()</c> (см. E121).
    /// </summary>
    /// <param name="doc">Документ шаблона.</param>
    /// <param name="featureName">Имя фичи из параметра (часть после <c>@</c>).</param>
    /// <returns>Найденная фича или <c>null</c>.</returns>
    private static Feature FindSheetMetalFeature(ModelDoc2 doc, string featureName)
    {
      if (doc == null || string.IsNullOrEmpty(featureName))
        return null;

      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          if (string.Equals(ReadFeatureName(feature), featureName, StringComparison.OrdinalIgnoreCase)
              && IsSheetMetalFeatureType(ReadFeatureTypeName(feature)))
            return feature;

          try { feature = feature.GetNextFeature() as Feature; }
          catch { return null; }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum template parameter sync: ошибка поиска фичи «" + featureName
            + "» — " + ex.Message);
      }

      return null;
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
