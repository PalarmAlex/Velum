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
                      double? numVal = TryReadDimensionValue(doc, dim, dimName, lengthUnit);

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
    }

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
    /// Безопасно читает значение размера в единицах длины документа.
    /// Сначала пробуем <c>ModelDocExtension.GetParameterValue(name, units)</c>,
    /// при сбое — <c>Dimension.SystemValue</c> (метры) с конвертацией в единицы документа.
    /// </summary>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static double? TryReadDimensionValue(ModelDoc2 doc, Dimension dim, string dimName, int lengthUnit)
    {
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

      // Применяются только числовые параметры — размеры эскизов (D1@Эскиз1).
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

      try
      {
        ModelDocExtension ext = doc.Extension;
        if (ext == null)
        {
          error = "Extension недоступен.";
          return false;
        }

        // SetParameterValue(name, value, units) — записывает размер в единицах документа.
        int setResult = ext.SetParameterValue(name, numberValue, lengthUnit);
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
