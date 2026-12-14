using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace Velum.ReactiveCore.Export
{
  /// <summary>
  /// Сканирует компоненты активной сборки верхнего уровня (Part/Assembly):
  /// читает флаги «Нужен чертеж», пути к чертежам и ищет одноимённые PDF рядом
  /// с чертежами. Массовые проверки путей выполняются пакетно по каталогам
  /// (<c>EnumerateFiles</c> + <see cref="HashSet{T}"/> с таймаутом), чтобы не вешать
  /// UI-поток SolidWorks на сетевых томах.
  /// <para>
  /// Рекурсивный обход суб-сборок отключён: в файл пакетной печати включаются только
  /// PDF чертежей узлов верхнего уровня (компоненты первой вложенности и сама сборка).
  /// </para>
  /// <para>
  /// Единственное условие попадания чертежа компонента в пакет — наличие одноимённого PDF
  /// в каталоге его чертежа. Свойство «Нужен чертеж» исключает компонент только при явном
  /// «Нет»: отсутствие свойства трактуется как «Да» (как в остальных контурах экспортной
  /// документации — E142/E145). Никакие другие метрики (в частности «Габарит заготовки»)
  /// на состав пакета не влияют.
  /// </para>
  /// </summary>
  internal static class VelumPrintListAssemblyScanner
  {
    /// <summary>Таймаут обхода одного каталога за PDF, мс.</summary>
    private const int DirectoryScanTimeoutMs = 4000;

    /// <summary>Запись «чертёж ожидает поиска PDF» (компонент с NeedDrawing=Yes).</summary>
    private sealed class PendingDrawing
    {
      public string Title { get; set; }
      public string DrawingPath { get; set; }
    }

    /// <summary>Результат сканирования: найденные PDF-пути и список неудач поиска.</summary>
    internal sealed class ScanResult
    {
      /// <summary>Пути к найденным PDF-файлам.</summary>
      public List<string> PdfPaths { get; } = new List<string>();

      /// <summary>Описания неудач поиска (что не нашлось и почему).</summary>
      public List<string> NotFound { get; } = new List<string>();

      /// <summary>
      /// Описания компонентов, осознанно исключённых из пакета (явное «Нужен чертеж = Нет»).
      /// Это не ошибка: список нужен только для диагностического лога.
      /// </summary>
      public List<string> Excluded { get; } = new List<string>();
    }

    /// <summary>
    /// Количество нерешённых lightweight-компонентов верхнего уровня сборки.
    /// Больше нуля — состав раскрыт частично, свойства компонентов могут быть недоступны.
    /// </summary>
    /// <param name="assemblyDoc">Модель сборки.</param>
    /// <returns>Число lightweight-компонентов (0 — все решены или ошибка чтения).</returns>
    internal static int CountUnresolvedLightweight(AssemblyDoc assemblyDoc)
    {
      int count = 0;
      if (assemblyDoc == null)
        return 0;

      try
      {
        object[] all = assemblyDoc.GetComponents(true) as object[];
        if (all == null)
          return 0;

        foreach (object obj in all)
        {
          Component2 comp = obj as Component2;
          if (comp == null)
            continue;
          try
          {
            if (comp.GetSuppression() == (int)swComponentSuppressionState_e.swComponentLightweight)
              count++;
          }
          catch
          {
          }
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum printList lightweight check: " + ex.Message);
      }

      return count;
    }

    /// <summary>
    /// Решает все лёгкие компоненты сборки и перестраивает модель
    /// (<c>ResolveAllLightWeightComponents(false)</c> + <c>EditRebuild3</c>).
    /// </summary>
    /// <param name="assemblyDoc">Модель сборки.</param>
    internal static void ResolveLightweight(AssemblyDoc assemblyDoc)
    {
      if (assemblyDoc == null)
        return;

      try
      {
        assemblyDoc.ResolveAllLightWeightComponents(false);
      }
      catch (Exception ex)
      {
        Logger.Warning("Velum printList resolve lightweight: " + ex.Message);
      }

      try
      {
        (assemblyDoc as ModelDoc2)?.EditRebuild3();
      }
      catch
      {
      }
    }

    /// <summary>
    /// Сканирует активную сборку: собирает пути PDF компонентов верхнего уровня
    /// и активной сборки с флагом «Нужен чертеж = Yes» (отсутствие свойства = «Yes»).
    /// Рекурсивный обход суб-сборок отключён — в пакет включаются только узлы первой
    /// вложенности. Вызывать после решения lightweight-компонентов.
    /// </summary>
    /// <param name="activeDoc">Активная сборка.</param>
    /// <param name="result">Результат сканирования.</param>
    /// <param name="error">Текст ошибки (пусто при успехе).</param>
    /// <returns>true — сканирование выполнено.</returns>
    internal static bool TryScan(ModelDoc2 activeDoc, out ScanResult result, out string error)
    {
      result = new ScanResult();
      error = string.Empty;

      if (activeDoc == null)
      {
        error = "no_active_model_doc";
        return false;
      }

      AssemblyDoc assemblyDoc = activeDoc as AssemblyDoc;
      if (assemblyDoc == null)
      {
        error = "not_assembly";
        return false;
      }

      var pending = new List<PendingDrawing>();

      object[] topLevel = null;
      try
      {
        topLevel = assemblyDoc.GetComponents(true) as object[];
      }
      catch (Exception ex)
      {
        error = "GetComponents: " + ex.Message;
        return false;
      }

      var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      if (topLevel != null)
      {
        foreach (object obj in topLevel)
          VisitComponent(obj as Component2, seen, pending, result.NotFound, result.Excluded);
      }

      // Активная сборка (её собственный чертёж/PDF), если NeedDrawing=Yes.
      CollectModel(activeDoc, pending, result.NotFound, result.Excluded);

      BuildPdfPaths(pending, result);
      return true;
    }

    /// <summary>
    /// Обрабатывает компонент верхнего уровня: читает флаг «Нужен чертеж» и путь к чертежу,
    /// добавляет чертёж в очередь поиска PDF. Рекурсивный обход суб-сборок не выполняется —
    /// в пакет печати включаются только узлы первой вложенности.
    /// </summary>
    private static void VisitComponent(
        Component2 comp,
        HashSet<string> seen,
        List<PendingDrawing> pending,
        List<string> notFound,
        List<string> excluded)
    {
      if (comp == null)
        return;

      try
      {
        if (comp.IsSuppressed() || comp.IsEnvelope())
          return;
      }
      catch
      {
        return;
      }

      string compPath;
      try
      {
        compPath = comp.GetPathName() ?? string.Empty;
      }
      catch
      {
        return;
      }

      if (string.IsNullOrWhiteSpace(compPath) || !seen.Add(compPath))
        return;

      ModelDoc2 model;
      try
      {
        model = comp.GetModelDoc2() as ModelDoc2;
      }
      catch
      {
        model = null;
      }

      if (model == null)
      {
        // Модель компонента недоступна (не загружена/не решена): свойства «Нужен чертеж»
        // и «путь чертежа» прочитать нельзя. Раньше такой компонент пропускался молча —
        // оператор не видел, почему его чертёж не попал в пакет. Фиксируем причину явно.
        notFound.Add(DescribeUnavailableComponent(comp, compPath));
        return;
      }

      int type;
      try
      {
        type = model.GetType();
      }
      catch
      {
        return;
      }

      if (type != (int)swDocumentTypes_e.swDocPART &&
          type != (int)swDocumentTypes_e.swDocASSEMBLY)
        return;

      CollectModel(model, pending, notFound, excluded);

      // Рекурсивный обход суб-сборок отключён: в файл пакетной печати включаются
      // только PDF чертежей узлов верхнего уровня (компоненты первой вложенности).
      // Компоненты суб-сборок не добавляются в пакет печати.
    }

    /// <summary>
    /// Пояснение для компонента, у которого недоступна модель: имя файла вместо заголовка,
    /// который тоже берётся из модели.
    /// </summary>
    private static string DescribeUnavailableComponent(Component2 comp, string compPath)
    {
      string name = string.Empty;
      try
      {
        name = (comp.Name2 ?? string.Empty).Trim();
      }
      catch
      {
      }

      if (string.IsNullOrWhiteSpace(name))
        name = Path.GetFileNameWithoutExtension(compPath);

      if (string.IsNullOrWhiteSpace(name))
        name = "Компонент";

      return name + " — модель компонента недоступна (свойства чертежа прочитать нельзя; " +
             "решите упрощённые компоненты и повторите)";
    }

    /// <summary>
    /// Если у модели «Нужен чертеж = Yes» (или свойство не задано — дефолт «Yes») —
    /// добавляет её чертёж в очередь поиска PDF; иначе фиксирует осознанное исключение.
    /// Пустой путь чертежа фиксируется как неудача; при его отсутствии берётся конвенция
    /// «одноимённый .slddrw рядом с моделью» — тогда PDF ищется в каталоге модели.
    /// </summary>
    private static void CollectModel(
        ModelDoc2 model,
        List<PendingDrawing> pending,
        List<string> notFound,
        List<string> excluded)
    {
      bool propertyRead = VelumDrawingPathPropertyHelper.TryReadNeedDrawing(
          model, out bool needDrawing);

      // Отсутствие свойства ≠ «Нет»: дефолт «чертёж нужен» (E142/E145). Пропуск только
      // при явном «Нужен чертеж = Нет».
      if (VelumPrintListSelectionRules.Evaluate(propertyRead, needDrawing)
          == PrintListSelection.SkipNeedDrawingNo)
      {
        if (excluded != null)
          excluded.Add(VelumPrintListSelectionRules.BuildNeedDrawingNoReason(SafeTitle(model)));
        return;
      }

      string drawingPath = VelumDrawingPathPropertyHelper.TryRead(model);
      string title = SafeTitle(model);

      // Свойство «путь чертежа» может быть не заполнено (чертёж создан, но связь не
      // пропагирована). Единственное условие попадания в пакет — наличие PDF рядом с
      // чертежом, поэтому берём конвенцию «одноимённый .slddrw рядом с моделью».
      if (string.IsNullOrWhiteSpace(drawingPath))
        drawingPath = VelumDrawingPathPropertyHelper.TryFindSiblingDrawingPath(model);

      if (string.IsNullOrWhiteSpace(drawingPath))
      {
        notFound.Add(VelumPrintListSelectionRules.BuildDrawingPathMissingReason(
            title, propertyRead));
        return;
      }

      pending.Add(new PendingDrawing { Title = title, DrawingPath = drawingPath });
    }

    /// <summary>
    /// По собранной очереди чертежей ищет одноимённые PDF в каталогах чертежей
    /// (пакетно на каталог). Найденные пути добавляет в <see cref="ScanResult.PdfPaths"/>.
    /// </summary>
    private static void BuildPdfPaths(List<PendingDrawing> pending, ScanResult result)
    {
      if (pending.Count == 0)
        return;

      var byDirectory = new Dictionary<string, List<PendingDrawing>>(StringComparer.OrdinalIgnoreCase);
      foreach (PendingDrawing item in pending)
      {
        string directory;
        try
        {
          directory = Path.GetDirectoryName(item.DrawingPath);
        }
        catch
        {
          directory = null;
        }

        if (string.IsNullOrWhiteSpace(directory))
        {
          result.NotFound.Add(item.Title + " — не удалось определить каталог чертежа: " + item.DrawingPath);
          continue;
        }

        if (!byDirectory.TryGetValue(directory, out List<PendingDrawing> list))
        {
          list = new List<PendingDrawing>();
          byDirectory[directory] = list;
        }
        list.Add(item);
      }

      foreach (KeyValuePair<string, List<PendingDrawing>> kv in byDirectory)
      {
        HashSet<string> pdfNames = EnumeratePdfBaseNames(kv.Key);
        foreach (PendingDrawing item in kv.Value)
        {
          string baseName = Path.GetFileNameWithoutExtension(item.DrawingPath);
          if (!string.IsNullOrWhiteSpace(baseName) && pdfNames.Contains(baseName))
            result.PdfPaths.Add(Path.Combine(kv.Key, baseName + ".pdf"));
          else
            result.NotFound.Add(item.Title + " — PDF не найден рядом с чертежом: " + item.DrawingPath);
        }
      }
    }

    /// <summary>
    /// Возвращает множество базовых имён PDF в каталоге (регистронезависимо).
    /// Обход каталога выполняется в фоновой задаче с таймаутом: недоступный сетевой
    /// том не вешает UI-поток SolidWorks.
    /// </summary>
    private static HashSet<string> EnumeratePdfBaseNames(string directory)
    {
      var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      try
      {
        Task task = Task.Run(() =>
        {
          foreach (string file in Directory.EnumerateFiles(directory, "*.pdf"))
          {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!string.IsNullOrWhiteSpace(name))
              names.Add(name);
          }
        });

        if (!task.Wait(DirectoryScanTimeoutMs))
          Logger.Warning("Velum printList: таймаут обхода каталога за PDF: " + directory);
      }
      catch
      {
        // Каталог недоступен или пуст.
      }

      return names;
    }

    private static string SafeTitle(ModelDoc2 model)
    {
      try
      {
        string title = model.GetTitle();
        if (!string.IsNullOrWhiteSpace(title))
          return title;
        string path = model.GetPathName();
        if (!string.IsNullOrWhiteSpace(path))
          return Path.GetFileNameWithoutExtension(path);
      }
      catch
      {
      }

      return "Компонент";
    }
  }
}
