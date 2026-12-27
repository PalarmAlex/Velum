using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.UI.DocumentTemplates;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// COM-обвязка логгера живой Cad-сессии (Слой 2 ТЗ <c>velum_tz_cadops_replay.md</c>):
  /// подписывается на события активной детали, снимает DSL эскиза и отпечаток геометрии
  /// после каждой операции и пишет их в <see cref="CadSessionLogWriter"/>.
  /// </summary>
  /// <remarks>
  /// Все вызовы SolidWorks выполняются в UI-потоке панели задач
  /// (<see cref="Velum.SolidHomeostasis.VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread"/>):
  /// COM-объекты SolidWorks потокобезопасны только в этом потоке. События <c>PartDoc</c>
  /// приходят из потока SolidWorks, поэтому обработчики только ставят флаг «документ
  /// изменён», а съём данных и запись лога выполняются на такте UI-потока.
  /// <para>
  /// Снимок DSL эскиза — «слепок по изменению»: логгер не участвует в построении и не
  /// выделяет сущности, поэтому не мешает оператору и агенту работать в окне SolidWorks.
  /// </para>
  /// </remarks>
  internal sealed class CadSessionCapture
  {
    /// <summary>COM-объект SolidWorks (только UI-поток).</summary>
    private readonly SldWorks _sw;

    /// <summary>Каталог данных Velum (для пути к логу сессии).</summary>
    private readonly string _dataFolder;

    /// <summary>Режим агента, записываемый в заголовок сессии.</summary>
    private readonly string _agentMode;

    /// <summary>Писатель лога сессии (создаётся при старте).</summary>
    private CadSessionLogWriter _writer;

    /// <summary>
    /// ID последнего записанного эскиза — ссылка <c>from</c> для операций выдавливания/выреза.
    /// Писатель назначает <c>sk_001</c>, <c>sk_002</c>, … по порядку, поэтому логгер ведёт
    /// счётчик сам и ссылается на фактический ID.
    /// </summary>
    private string _lastSketchId = string.Empty;

    /// <summary>
    /// Кэш токенов кромок скруглений/фасок по имени фичи (случай 153): повторное чтение
    /// кромок — это лишние COM-обращения к определению фичи. Кэш убирает повторные
    /// обращения к одной и той же фиче (случай 157: откат модели из чтения кромок убран).
    /// </summary>
    private readonly Dictionary<string, List<string>> _solidEdgeTokenCache = new Dictionary<string, List<string>>();

    /// <summary>
    /// Кэш размеров фич по рёбрам (случай 153): <c>[радиус, ширина, угол]</c> в мм/рад —
    /// чтобы не перечитывать параметры той же фичи на каждом проходе съёма.
    /// </summary>
    private readonly Dictionary<string, double[]> _solidFeatureSizes = new Dictionary<string, double[]>();

    /// <summary>
    /// Ключи фич, для которых кромки уже пробовали читать и не получились (случай 156):
    /// без этого кэша каждая следующая фича-кандидат на каждом проходе съёма повторяет
    /// полный обход путей чтения кромок.
    /// </summary>
    private readonly HashSet<string> _solidEdgeMissCache = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Документ, на который навешаны подписки.</summary>
    private PartDoc _part;

    /// <summary>
    /// Документ детали, на которой начата сессия: используется финальным съёмом
    /// истории построения по дереву, даже если оператор переключил активный документ.
    /// </summary>
    private ModelDoc2 _doc;

    /// <summary>Флаг «документ изменился»: ставится обработчиками событий, сбрасывается тактом съёма.</summary>
    private int _capturePending;

    /// <summary>Подписка <c>RegenPostNotify2</c> детали.</summary>
    private DPartDocEvents_RegenPostNotify2EventHandler _regen;

    /// <summary>Подписка <c>ModifyNotify</c> детали.</summary>
    private DPartDocEvents_ModifyNotifyEventHandler _modify;

    /// <summary>Подписка <c>FileSavePostNotify</c> детали.</summary>
    private DPartDocEvents_FileSavePostNotifyEventHandler _savePost;

    /// <summary>Счётчик сессии: сколько операций записано (для диагностики).</summary>
    private int _operationsWritten;

    /// <summary>Ошибки съёма за текущую сессию (показываются в отчёте).</summary>
    private readonly List<string> _errors = new List<string>();

    /// <summary>
    /// Создаёт перехватчик сессии.
    /// </summary>
    /// <param name="sw">COM-объект SolidWorks.</param>
    /// <param name="dataFolder">Каталог данных Velum (<c>%ProgramData%\VELUM</c>).</param>
    /// <param name="agentMode">Режим агента (<c>pulse-on</c> и т.п.).</param>
    internal CadSessionCapture(SldWorks sw, string dataFolder, string agentMode)
    {
      _sw = sw;
      _dataFolder = dataFolder;
      _agentMode = agentMode ?? string.Empty;
    }

    /// <summary>Путь к файлу лога текущей сессии (пустая строка — сессия не начата).</summary>
    internal string LogPath
    {
      get { return _writer == null ? string.Empty : _writer.FilePath; }
    }

    /// <summary>Идентификатор текущей сессии (пустая строка — сессия не начата).</summary>
    internal string SessionId
    {
      get { return _writer == null ? string.Empty : _writer.SessionId; }
    }

    /// <summary>Помечена ли сессия как <c>dirty</c> (были ручные правки мимо DSL).</summary>
    internal bool IsDirty
    {
      get { return _writer != null && _writer.IsDirty; }
    }

    /// <summary>Число записанных операций.</summary>
    internal int OperationsWritten
    {
      get { return _operationsWritten; }
    }

    /// <summary>
    /// Открыт ли документ сессии в SolidWorks (терминатор «закрытие документа», ТЗ CadOps R7).
    /// Вызывается из UI-потока: проверяет, что <see cref="_doc"/> сессии ещё присутствует
    /// в списке открытых документов. Закрытый/освобождённый документ — терминатор сессии.
    /// </summary>
    /// <returns><c>true</c>, если сессия ещё имеет документ; <c>false</c> — документ закрыт.</returns>
    internal bool IsSessionDocumentOpen()
    {
      if (_doc == null)
        return false;

      try
      {
        // Сравнение по COM-объекту документа: если он ещё открыт — TitlePath не пуст и
        // объект валиден; закрытый документ бросает исключение при обращении.
        string title = _doc.GetTitle();
        return !string.IsNullOrEmpty(title);
      }
      catch (Exception)
      {
        return false;
      }
    }

    /// <summary>Ошибки съёма за сессию (копия).</summary>
    internal List<string> Errors
    {
      get { return new List<string>(_errors); }
    }

    /// <summary>
    /// Начинает сессию записи на активной детали: создаёт файл лога с заголовком
    /// и навешивает подписки на события <c>PartDoc</c>.
    /// </summary>
    /// <returns><c>true</c>, если сессия начата.</returns>
    internal bool StartOnUiThread()
    {
      // Кэш кромок (случай 153) живёт ровно одну сессию: новый документ — новые фичи.
      _solidEdgeTokenCache.Clear();
      _solidFeatureSizes.Clear();
      _solidEdgeMissCache.Clear();

      ModelDoc2 doc = TryGetActivePartDoc();
      if (doc == null)
      {
        AddError("активный документ — не деталь");
        return false;
      }

      string documentPath = string.Empty;
      try
      {
        documentPath = doc.GetPathName() ?? string.Empty;
      }
      catch
      {
        documentPath = string.Empty;
      }

      // У несохранённой детали путь пуст — реплею не из чего создать документ. Пишем в заголовок
      // дефолтный шаблон детали SolidWorks (E189: «шаблон сессии недоступен: » на реплее).
      string templateSource;
      string template = CadReplayTemplateRules.ResolveForHeader(
          documentPath, TryGetDefaultPartTemplate(), out templateSource);
      Logger.Info("CadLog: шаблон сессии — source=" + templateSource
          + ", path=" + (string.IsNullOrEmpty(template) ? "(пусто)" : template)
          + ", docPath=" + (string.IsNullOrEmpty(documentPath) ? "(не сохранён)" : documentPath));

      _writer = CadSessionLogWriter.Start(
          _dataFolder,
          null,
          template,
          ResolveSwVersion(),
          _agentMode,
          CadReplayResultsLog.CurrentTimestampUtc());

      HookPart(doc);
      Interlocked.Exchange(ref _capturePending, 1);
      return true;
    }

    /// <summary>
    /// Возвращает дефолтный шаблон детали SolidWorks (путь к <c>.prtdot</c>) — фолбэк для
    /// заголовка сессии, когда активная деталь оператора не сохранена и её путь неизвестен.
    /// </summary>
    /// <returns>Полный путь к шаблону детали либо пустая строка.</returns>
    private string TryGetDefaultPartTemplate()
    {
      try
      {
        string path = _sw == null
            ? null
            : _sw.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
        return string.IsNullOrEmpty(path) ? string.Empty : path.Trim();
      }
      catch (Exception ex)
      {
        Logger.Warning("CadLog: дефолтный шаблон детали недоступен — " + ex.Message);
        return string.Empty;
      }
    }

    /// <summary>
    /// Останавливает сессию: снимает подписки и (при наличии <c>imageId</c>) дописывает
    /// его в заголовок лога (§3.1/§3.7).
    /// </summary>
    /// <param name="imageId">ID образа рецепта; пустой — заголовок не меняется.</param>
    internal void StopOnUiThread(string imageId)
    {
      UnhookPart();

      if (_writer != null && !string.IsNullOrEmpty(imageId))
      {
        if (!_writer.Complete(imageId))
          AddError("не удалось дописать imageId в заголовок лога");
      }

      _writer = null;
      _doc = null;
      Interlocked.Exchange(ref _capturePending, 0);
    }

    /// <summary>
    /// Финальный съём истории построения (§3.2): обходит дерево фич документа от
    /// <c>FirstFeature</c> до последней и записывает в лог все операции построения
    /// в порядке дерева — эскизы (<c>sketch.create</c>) и выдавливания/вырезы
    /// (<c>feature.extrude</c>/<c>feature.cut</c>) с глубиной и привязкой <c>from</c>
    /// к эскизу.
    /// </summary>
    /// <remarks>
    /// Основной механизм съёма истории: тактовый съём по событиям SolidWorks может
    /// не сработать (событие не пришло, документ не активен на такте), поэтому при
    /// остановке сессии история строится заново по дереву построения — оно уже
    /// содержит все созданные оператором эскизы и фичи. Если тактовый съём уже
    /// записал операции, финальный обход их не дублирует.
    /// <para>
    /// Вызывается в UI-потоке панели задач до <c>CadSessionImageService.FinalizeSession</c>.
    /// </para>
    /// </remarks>
    /// <returns>Число записанных за обход операций.</returns>
    internal int CaptureFullHistoryOnUiThread()
    {
      if (_writer == null)
        return 0;

      // Тактовый съём уже что-то записал — историю построения не дублируем.
      if (_writer.OperationCount > 0)
        return 0;

      ModelDoc2 doc = _doc ?? TryGetActivePartDoc();
      if (doc == null)
      {
        AddError("финальный съём: документ детали недоступен");
        return 0;
      }

      int written = 0;
      try
      {
        written = CaptureTree(doc);
      }
      catch (Exception ex)
      {
        AddError("финальный съём: " + ex.Message);
      }

      _operationsWritten += written;
      return written;
    }

    /// <summary>
    /// Съём истории построения <b>по требованию</b> — вне остановки сессии (нажатие
    /// «Отправить» на панели задач). Нужен потому, что промежуточные такты съёма операций
    /// не пишут (<see cref="TickOnUiThread"/>), а финальный обход срабатывает только при
    /// остановке: до этого момента лог сессии пуст и токены отправить нечем, хотя
    /// оператор уже нарисовал эскиз или сделал вытяжку.
    /// </summary>
    /// <remarks>
    /// <b>Инкрементален</b>: обходит дерево и пропускает операции, которые уже есть в логе,
    /// поэтому повторный вызов дописывает только то, что оператор сделал с прошлого раза
    /// (эскиз → вытяжка → новый набор токенов). Раньше здесь был вызов
    /// <see cref="CaptureFullHistoryOnUiThread"/>, а тот отказывался работать при
    /// <c>OperationCount &gt; 0</c>: после первого «Отправить» лог считался «уже снятым»,
    /// вытяжка не записывалась и дедуп по сигнатуре честно отвечал «тот же набор».
    /// <para>
    /// Дедуп внутри съёма — по паре (операция, привязка <c>from</c>): эскиз узнаётся по
    /// <c>sketch.create</c> без <c>from</c>, фича — по своей операции и <c>from</c>-эскизу.
    /// Идентификаторы фич SolidWorks (<c>Name2</c>/<c>Id</c>) в сопоставлении не используются:
    /// имя фичи оператор может переименовать, а <c>Id</c> не стабилен между сессиями.
    /// </para>
    /// Все вызовы COM — в UI-потоке SolidWorks (вызывающая сторона обязана обеспечить поток
    /// через <c>RunOnTaskPaneUiThread</c>).
    /// </remarks>
    /// <returns>Число записанных за обход операций (0 — новых операций нет).</returns>
    internal int CaptureHistoryOnDemandOnUiThread()
    {
      if (_writer == null)
        return 0;

      ModelDoc2 doc = _doc ?? TryGetActivePartDoc();
      if (doc == null)
        return 0;

      try
      {
        return CaptureTreeIncrementalOnUiThread(doc);
      }
      catch (Exception ex)
      {
        AddError("съём по требованию: " + ex.Message);
        return 0;
      }
    }

    /// <summary>
    /// Кандидат на запись в лог: операция, извлечённая из одной фичи дерева.
    /// </summary>
    private sealed class CaptureCandidate
    {
      /// <summary>Операция контракта (<c>sketch.create</c>, <c>feature.extrude</c>, <c>feature.cut</c>).</summary>
      internal string Op { get; set; }

      /// <summary>Снимок эскиза — только для <c>sketch.create</c>.</summary>
      internal CadSketchDsl Sketch { get; set; }

      /// <summary>Плоскость эскиза — только для <c>sketch.create</c>.</summary>
      internal string Plane { get; set; }

      /// <summary>Выражение глубины — только для фич выдавливания/выреза.</summary>
      internal string DepthExpr { get; set; }

      /// <summary>Признак выреза — только для фич выдавливания/выреза.</summary>
      internal bool IsCut { get; set; }

      /// <summary>Радиус скругления, мм — только для <c>feature.fillet</c>.</summary>
      internal double RadiusMm { get; set; }

      /// <summary>Ширина фаски, мм — только для <c>feature.chamfer</c>.</summary>
      internal double WidthMm { get; set; }

      /// <summary>Угол фаски, радианы — только для <c>feature.chamfer</c>.</summary>
      internal double AngleRad { get; set; }

      /// <summary>Токены кромок тела — только для <c>feature.fillet</c>/<c>feature.chamfer</c>.</summary>
      internal List<string> EdgeTokens { get; } = new List<string>();
    }

    /// <summary>
    /// Инкрементальный обход дерева фич: записывает только операции, которых ещё нет в логе.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <returns>Число дописанных операций.</returns>
    /// <remarks>
    /// Отличается от <see cref="CaptureTree"/> двумя вещами: не требует пустого лога и
    /// не переснимает уже записанные операции. Порядок дерева при этом сохраняется —
    /// пишется хвост после общего отрезка (<see cref="CadIncrementalCaptureRules"/>).
    /// </remarks>
    private int CaptureTreeIncrementalOnUiThread(ModelDoc2 doc)
    {
      // Случай 156: пропущенные кромки («не прочитались») актуальны только до изменения модели —
      // после него фича могла достроиться, поэтому miss-кэш сбрасывается.
      if (Interlocked.Exchange(ref _capturePending, 0) != 0)
        _solidEdgeMissCache.Clear();

      var features = new List<Feature>();
      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          features.Add(feature);
          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch (Exception ex)
      {
        AddError("обход дерева фич: " + ex.Message);
        return 0;
      }

      // Диагностика (случай 153): состав дерева фич до разбора кандидатов — по этим
      // строкам видно, доходит ли съём до скругления/фаски и что за фичи в дереве.
      Logger.Info(
          "CadSessionCapture: инкрементальный съём — фич в дереве "
          + features.Count.ToString() + ": " + DescribeTreeFeatures(features));

      // Первый проход: собираем кандидатов и последовательность их операций в порядке дерева.
      var candidates = new List<CaptureCandidate>();
      var treeOps = new List<string>();
      foreach (Feature feature in features)
      {
        string featureTypeName = ResolveFeatureTypeNameSafe(feature);
        bool isCut;
        string depthExpr;
        if (TryCaptureExtrudeFeature(feature, doc, out isCut, out depthExpr))
        {
          candidates.Add(new CaptureCandidate
          {
            Op = CadReplayGeometryRules.ResolveFeatureOp(isCut),
            IsCut = isCut,
            DepthExpr = depthExpr
          });
          treeOps.Add(CadReplayGeometryRules.ResolveFeatureOp(isCut));
          continue;
        }

        // Скругление/фаска на уровне модели (случай 153): строятся по рёбрам тела,
        // проверяются до эскиза — их определение не совпадает с ProfileFeature.
        double radiusMm;
        List<string> filletEdges;
        if (TryCaptureFilletFeature(feature, doc, out radiusMm, out filletEdges))
        {
          var candidate = new CaptureCandidate { Op = "feature.fillet", RadiusMm = radiusMm };
          candidate.EdgeTokens.AddRange(filletEdges);
          candidates.Add(candidate);
          treeOps.Add(candidate.Op);
          continue;
        }

        double chamferWidth;
        double chamferAngle;
        List<string> chamferEdges;
        if (TryCaptureChamferFeature(feature, doc, out chamferWidth, out chamferAngle, out chamferEdges))
        {
          var candidate = new CaptureCandidate
          {
            Op = "feature.chamfer",
            WidthMm = chamferWidth,
            AngleRad = chamferAngle
          };
          candidate.EdgeTokens.AddRange(chamferEdges);
          candidates.Add(candidate);
          treeOps.Add(candidate.Op);
          continue;
        }

        string typeName = string.IsNullOrEmpty(featureTypeName) ? ResolveFeatureTypeName(feature) : featureTypeName;
        if (string.IsNullOrEmpty(typeName))
          continue;

        if (!string.Equals(typeName, CadReplayGeometryRules.SketchTypeName, StringComparison.OrdinalIgnoreCase))
          continue;

        CadSketchDsl dsl;
        string plane;
        string error;
        if (!TryCaptureSketch(doc, feature, out dsl, out plane, out error))
        {
          AddError(error);
          continue;
        }

        candidates.Add(new CaptureCandidate { Op = "sketch.create", Sketch = dsl, Plane = plane });
        treeOps.Add("sketch.create");
      }

      Logger.Info(
          "CadSessionCapture: инкрементальный съём — кандидатов " + candidates.Count.ToString()
          + ", ops=" + string.Join(",", treeOps.ToArray()));

      if (candidates.Count == 0)
        return 0;

      // Что уже в логе — из самого лога: переживает перезапуск панели и не зависит
      // от состояния в памяти.
      var writtenOps = new List<string>();
      var writtenSketchIds = new List<string>();
      try
      {
        CadParseResult written = CadLogParser.ParseFile(_writer.FilePath);
        foreach (CadLogRecord record in written.Operations)
        {
          if (record == null || string.IsNullOrEmpty(record.Op))
            continue;

          writtenOps.Add(record.Op);
          if (string.Equals(record.Op, "sketch.create", StringComparison.Ordinal))
            writtenSketchIds.Add(record.Id ?? string.Empty);
        }
      }
      catch (Exception ex)
      {
        AddError("инкрементальный съём: разбор лога — " + ex.Message);
      }

      List<int> newIndices = CadIncrementalCaptureRules.SelectNewOperationIndices(treeOps, writtenOps);
      Logger.Info(
          "CadSessionCapture: инкрементальный съём — ops в логе=" + DescribeOps(writtenOps)
          + ", новые индексы=" + DescribeIndices(newIndices));
      if (newIndices.Count == 0)
        return 0;

      // Второй проход: пишем выбранные кандидаты, ведя привязку «фича → её эскиз».
      // Id уже снятого эскиза берём из лога — на этом заходе он повторно не снимается.
      var newRecords = new List<CadLogRecord>();
      int sketchOrdinal = 0;
      int featureOrdinal = 0;
      string currentSketchId = _lastSketchId ?? string.Empty;

      // Отпечаток геометрии снимается ДО записи операций: AppendOperation сразу
      // сериализует запись в файл, поэтому «дописать» отпечаток в уже записанную
      // операцию нельзя (E194). Несёт его последняя новая операция — реплей сравнивает
      // последний непустой fingerprint_after (§3.2, §4).
      CadFingerprint fingerprint = null;
      string fingerprintError;
      if (!TryCaptureFingerprint(doc, out fingerprint, out fingerprintError))
        AddError(fingerprintError);

      int carrierIndex = CadIncrementalCaptureRules.ResolveFingerprintCarrierIndex(newIndices);

      foreach (int index in newIndices)
      {
        bool isCarrier = index == carrierIndex;
        CaptureCandidate candidate = candidates[index];

        if (string.Equals(candidate.Op, "sketch.create", StringComparison.Ordinal))
        {
          sketchOrdinal++;
          var sketchRecord = new CadLogRecord
          {
            Op = "sketch.create",
            Plane = candidate.Plane,
            Source = "human",
            Sketch = candidate.Sketch
          };
          if (isCarrier && fingerprint != null)
            sketchRecord.FingerprintAfter = fingerprint;
          CadLogRecord appended = _writer.AppendOperation(sketchRecord);
          newRecords.Add(appended);
          currentSketchId = appended.Id ?? string.Empty;
          continue;
        }

        // Скругление/фаска не привязаны к эскизу (случай 153): пишется без 'from'.
        if (string.Equals(candidate.Op, "feature.fillet", StringComparison.Ordinal)
            || string.Equals(candidate.Op, "feature.chamfer", StringComparison.Ordinal))
        {
          var solidRecord = new CadLogRecord
          {
            Op = candidate.Op,
            RadiusMm = candidate.RadiusMm,
            WidthMm = candidate.WidthMm,
            AngleRad = candidate.AngleRad,
            Source = "human"
          };
          solidRecord.EdgeTokens.AddRange(candidate.EdgeTokens);
          if (isCarrier && fingerprint != null)
            solidRecord.FingerprintAfter = fingerprint;
          newRecords.Add(_writer.AppendOperation(solidRecord));
          continue;
        }

        if (sketchOrdinal == 0)
          currentSketchId = CadIncrementalCaptureRules.ResolveWrittenSketchId(writtenSketchIds, featureOrdinal + 1);

        if (string.IsNullOrEmpty(currentSketchId))
          continue;

        featureOrdinal++;
        var featureRecord = new CadLogRecord
        {
          Op = candidate.Op,
          From = currentSketchId,
          Dir = "normal",
          DepthExpr = candidate.DepthExpr,
          Source = "human"
        };
        if (isCarrier && fingerprint != null)
          featureRecord.FingerprintAfter = fingerprint;
        newRecords.Add(_writer.AppendOperation(featureRecord));
      }

      if (newRecords.Count == 0)
        return 0;

      _lastSketchId = currentSketchId ?? string.Empty;
      _operationsWritten += newRecords.Count;
      return newRecords.Count;
    }

    /// <summary>
    /// Обходит дерево фич и записывает в лог операции построения в порядке дерева.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <returns>Число записанных операций.</returns>
    private int CaptureTree(ModelDoc2 doc)
    {
      var features = new List<Feature>();
      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          features.Add(feature);
          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch (Exception ex)
      {
        AddError("обход дерева фич: " + ex.Message);
        return 0;
      }

      // Отпечаток геометрии в финале один (документ уже построен) — его несёт
      // последняя операция лога: реплей сравнивает последний непустой
      // fingerprint_after (§3.2, §4).
      CadFingerprint finalFingerprint = null;
      string fingerprintError;
      if (!TryCaptureFingerprint(doc, out finalFingerprint, out fingerprintError))
      {
        AddError(fingerprintError);
        finalFingerprint = null;
      }

      var records = new List<CadLogRecord>();
      int sketchOrdinal = 0;
      int featureOrdinal = 0;
      string currentSketchId = string.Empty;

      foreach (Feature feature in features)
      {
        // Вытяжка/вырез проверяются ПЕРВЫМИ: их GetTypeName2() даёт "ProfileFeature"
        // (как у эскиза, см. CadReplayGeometryRules.ResolveFeatureOp), а имя типа
        // вытяжки/выреза несёт только GetTypeName() ("Boss-Extrude"/"Cut-Extrude").
        bool isCut;
        string depthExpr;
        if (TryCaptureExtrudeFeature(feature, doc, out isCut, out depthExpr))
        {
          if (string.IsNullOrEmpty(currentSketchId))
            continue;

          var featureRecord = new CadLogRecord
          {
            Op = CadReplayGeometryRules.ResolveFeatureOp(isCut),
            From = currentSketchId,
            Dir = "normal",
            DepthExpr = depthExpr,
            Source = "human"
          };
          featureRecord.Id = CadSessionLogRules.BuildOperationId(featureRecord.Op, ++featureOrdinal);
          records.Add(featureRecord);
          continue;
        }

        // Скругление/фаска рёбер тела (случай 153): от эскиза не зависят, пишутся
        // в порядке дерева как самостоятельные операции.
        double filletRadiusMm;
        List<string> filletEdges;
        if (TryCaptureFilletFeature(feature, doc, out filletRadiusMm, out filletEdges))
        {
          var filletRecord = new CadLogRecord
          {
            Op = "feature.fillet",
            RadiusMm = filletRadiusMm,
            Source = "human"
          };
          filletRecord.EdgeTokens.AddRange(filletEdges);
          filletRecord.Id = CadSessionLogRules.BuildOperationId(filletRecord.Op, ++featureOrdinal);
          records.Add(filletRecord);
          continue;
        }

        double chamferWidthMm;
        double chamferAngleRad;
        List<string> chamferEdges;
        if (TryCaptureChamferFeature(feature, doc, out chamferWidthMm, out chamferAngleRad, out chamferEdges))
        {
          var chamferRecord = new CadLogRecord
          {
            Op = "feature.chamfer",
            WidthMm = chamferWidthMm,
            AngleRad = chamferAngleRad,
            Source = "human"
          };
          chamferRecord.EdgeTokens.AddRange(chamferEdges);
          chamferRecord.Id = CadSessionLogRules.BuildOperationId(chamferRecord.Op, ++featureOrdinal);
          records.Add(chamferRecord);
          continue;
        }

        string typeName = ResolveFeatureTypeName(feature);
        if (string.IsNullOrEmpty(typeName))
          continue;

        if (string.Equals(typeName, CadReplayGeometryRules.SketchTypeName, StringComparison.OrdinalIgnoreCase))
        {
          CadSketchDsl dsl;
          string plane;
          string error;
          if (!TryCaptureSketch(doc, feature, out dsl, out plane, out error))
          {
            AddError(error);
            continue;
          }

          var sketchRecord = new CadLogRecord
          {
            Op = "sketch.create",
            Plane = plane,
            Source = "human",
            Sketch = dsl
          };
          sketchRecord.Id = CadSessionLogRules.BuildOperationId(sketchRecord.Op, ++sketchOrdinal);
          records.Add(sketchRecord);
          currentSketchId = sketchRecord.Id;
          continue;
        }
      }

      if (records.Count == 0)
        return 0;

      if (finalFingerprint != null)
        records[records.Count - 1].FingerprintAfter = finalFingerprint;

      foreach (CadLogRecord record in records)
      {
        if (record.Sketch != null)
        {
          if (string.IsNullOrEmpty(record.Sketch.Id))
            record.Sketch.Id = record.Id;
          if (string.IsNullOrEmpty(record.Sketch.Plane))
            record.Sketch.Plane = record.Plane;
        }

        _writer.AppendOperation(record);
      }

      if (!string.IsNullOrEmpty(currentSketchId))
        _lastSketchId = currentSketchId;

      return records.Count;
    }

    /// <summary>
    /// Такт съёма: история построения снимается только в финале обходом дерева фич
    /// (<see cref="CaptureFullHistoryOnUiThread"/>), так что такт операций не пишет —
    /// иначе один и тот же эскиз записывался бы повторно и ломал порядок дерева.
    /// Метод оставлен для совместимости с таймером панели.
    /// </summary>
    /// <returns>Всегда 0.</returns>
    internal int TickOnUiThread()
    {
      if (_writer == null)
        return 0;

      // Сброс флага события: съём идёт в финале, промежуточные такты не пишут.
      Interlocked.Exchange(ref _capturePending, 0);
      return 0;
    }

    /// <summary>
    /// Записывает ручную правку мимо DSL (<c>manual_patch</c>) и помечает сессию
    /// как <c>dirty</c> (§3.2). Вызывается, когда событие SolidWorks не привязано
    /// к операции DSL (правка размера/ограничения вручную).
    /// </summary>
    /// <param name="description">Краткое описание правки.</param>
    /// <returns><c>true</c>, если запись сделана.</returns>
    internal bool MarkManualPatchOnUiThread(string description)
    {
      if (_writer == null)
        return false;

      _writer.AppendManualPatch(description, "human");
      return true;
    }

    /// <summary>
    /// Снимает с активного документа DSL последнего эскиза и отпечаток геометрии.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <returns>Число записанных операций.</returns>
    private int CaptureDocument(ModelDoc2 doc)
    {
      Feature sketchFeature = FindLastSketchFeature(doc);
      if (sketchFeature == null)
        return 0;

      CadSketchDsl dsl;
      string plane;
      string error;
      if (!TryCaptureSketch(doc, sketchFeature, out dsl, out plane, out error))
      {
        AddError(error);
        return 0;
      }

      var record = new CadLogRecord
      {
        Op = "sketch.create",
        Plane = plane,
        Source = "human",
        Sketch = dsl
      };

      CadFingerprint fingerprint;
      string fingerprintError;
      if (TryCaptureFingerprint(doc, out fingerprint, out fingerprintError))
        record.FingerprintAfter = fingerprint;
      else
        AddError(fingerprintError);

      _writer.AppendOperation(record);
      _lastSketchId = record.Id ?? string.Empty;

      // Фичи, построенные на этом эскизе, — отдельный вид операций контракта (§3.2).
      return 1 + CaptureFeatures(doc, sketchFeature);
    }

    /// <summary>
    /// Снимает операции выдавливания/выреза, построенные на эскизе: обход
    /// <c>FirstFeature</c>/<c>GetNextFeature</c> после эскиза, отбор фич с типом
    /// <c>Boss-Extrude</c>/<c>Cut-Extrude</c> (<c>IFeature.GetTypeName</c>, константы
    /// <see cref="CadReplayGeometryRules.BossExtrudeTypeName"/> /
    /// <see cref="CadReplayGeometryRules.CutExtrudeTypeName"/>), глубина —
    /// из <c>IExtrudeFeatureData.GetDepth</c> (метры → мм).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketchFeature">Фича эскиза, на котором построены выдавливания/вырезы.</param>
    /// <returns>Число записанных операций.</returns>
    private int CaptureFeatures(ModelDoc2 doc, Feature sketchFeature)
    {
      int written = 0;
      if (string.IsNullOrEmpty(_lastSketchId))
        return 0;

      // Фичи идут в дереве после своего эскиза; съём начинается со следующей
      // за эскизом фичи, а не с самого эскиза.
      Feature feature = null;
      try
      {
        feature = sketchFeature.GetNextFeature() as Feature;
      }
      catch (Exception ex)
      {
        AddError("обход дерева фич: " + ex.Message);
        return 0;
      }

      while (feature != null)
      {
        Feature next = feature;
        feature = null;
        try
        {
          feature = next.GetNextFeature() as Feature;
        }
        catch
        {
          feature = null;
        }

        bool isCut;
        string depthExpr;
        if (!TryCaptureExtrudeFeature(next, doc, out isCut, out depthExpr))
          continue;

        var record = new CadLogRecord
        {
          Op = CadReplayGeometryRules.ResolveFeatureOp(isCut),
          From = _lastSketchId,
          Dir = "normal",
          DepthExpr = depthExpr,
          Source = "human"
        };

        CadFingerprint fingerprint;
        string fingerprintError;
        if (TryCaptureFingerprint(doc, out fingerprint, out fingerprintError))
          record.FingerprintAfter = fingerprint;
        else
          AddError(fingerprintError);

        _writer.AppendOperation(record);
        written++;
      }

      return written;
    }

    /// <summary>
    /// Снимает параметры выдавливания/выреза фичи: признак выреза и глубину в мм.
    /// </summary>
    /// <param name="feature">Фича дерева SolidWorks.</param>
    /// <param name="doc">Документ детали (для габарита при «насквозь»).</param>
    /// <param name="isCut">Признак выреза (<c>Cut-Extrude</c>).</param>
    /// <param name="depthExpr">Глубина в мм (инвариантная строка).</param>
    /// <returns><c>true</c>, если фича — выдавливание/вырез и параметры прочитаны.</returns>
    private static bool TryCaptureExtrudeFeature(Feature feature, ModelDoc2 doc, out bool isCut, out string depthExpr)
    {
      isCut = false;
      depthExpr = string.Empty;

      // Признак «вытяжка/вырез» — определение фичи, а не имя типа: имена типов
      // GetTypeName()/GetTypeName2() локализованы/различаются между версиями SW
      // (см. случай 114/E175), а определение вытяжки/выреза реализует
      // IExtrudeFeatureData2 (новая версия PIA) либо IExtrudeFeatureData.
      object definition = null;
      try
      {
        definition = feature.GetDefinition();
      }
      catch
      {
        return false;
      }

      if (definition == null)
        return false;

      double depthMeters;
      bool isThrough;
      if (!TryReadExtrudeDepth(definition, out depthMeters, out isThrough))
        return false;

      // Признак выреза — по имени типа фичи: GetTypeName()/GetTypeName2() содержат
      // "Cut-Extrude"/"Boss-Extrude" (англ.) либо "Вырез-Вытянуть"/"Бобышка-Вытянуть" (рус.).
      isCut = ResolveIsCutFeature(feature);

      if (isThrough)
      {
        // «Насквозь»: глубина в модели не задана — записываем токен, а не габарит
        // детали: при реплее признак строится с условием «Насквозь» (случай 152).
        depthExpr = CadReplayGeometryRules.ThroughAllDepthToken;
        return true;
      }

      if (double.IsNaN(depthMeters) || double.IsInfinity(depthMeters) || depthMeters <= 0d)
        return false;

      depthExpr = (depthMeters * 1000d).ToString("0.######", CultureInfo.InvariantCulture);
      return true;
    }

    /// <summary>
    /// Снимает скругление рёбер тела (<c>feature.fillet</c>, случай 153): радиус и токены
    /// кромок. Признак фичи — определение (<c>ISimpleFilletFeatureData2</c> /
    /// <c>ISimpleFilletFeatureData</c>), а не имя типа: имена типов локализованы.
    /// </summary>
    /// <remarks>
    /// Случай 157: кромки читаются <b>без отката модели</b> (<c>AccessSelections</c> не
    /// вызывается — он откатывает модель к состоянию «до фичи» и на SW 2019 валит процесс
    /// кодом <c>0xC0000374</c>). Исходная кромка восстанавливается по геометрии фичи
    /// (<see cref="CadFeatureEdgeGeometryRules"/>).
    /// </remarks>
    /// <param name="feature">Фича дерева SolidWorks.</param>
    /// <param name="doc">Документ детали (для диагностики; COM-вызовов не делает).</param>
    /// <param name="radiusMm">Радиус скругления, мм.</param>
    /// <param name="edgeTokens">Токены кромок (<c>edge:x1,y1,z1;x2,y2,z2</c>, мм).</param>
    /// <returns><c>true</c>, если фича распознана как скругление.</returns>
    private bool TryCaptureFilletFeature(
        Feature feature,
        ModelDoc2 doc,
        out double radiusMm,
        out List<string> edgeTokens)
    {
      radiusMm = 0d;
      edgeTokens = new List<string>();
      if (feature == null)
        return false;

      string featureTypeName = ResolveFeatureTypeNameSafe(feature);
      string cacheKey = ResolveFeatureCacheKey(feature, featureTypeName, "fillet");

      // Кэш (случай 153): повторное чтение кромок той же фичи — лишние COM-обращения,
      // поэтому кромки читаются один раз.
      if (TryGetCachedSolidEdges(cacheKey, edgeTokens))
      {
        radiusMm = ReadCachedSolidSize(cacheKey, 0);
        return radiusMm > 0d && edgeTokens.Count > 0;
      }

      object definition;
      try
      {
        definition = feature.GetDefinition();
      }
      catch (Exception ex)
      {
        Logger.Warning(
            "CadSessionCapture: скругление — GetDefinition не прочитан (фича '" + featureTypeName
            + "'): " + ex.Message);
        return false;
      }

      var data2 = definition as ISimpleFilletFeatureData2;
      if (data2 != null)
      {
        radiusMm = ReadFilletRadiusSafe2(data2);
        ReadFeatureEdgeTokens(data2, feature, edgeTokens, ResolveFeatureNameSafe(feature));
        Logger.Info(
            "CadSessionCapture: Скругление (ISimpleFilletFeatureData2) — фича '" + featureTypeName
            + "', radius=" + radiusMm.ToString("0.######", CultureInfo.InvariantCulture) + " мм"
            + ", кромок=" + edgeTokens.Count.ToString());

        if (radiusMm > 0d && edgeTokens.Count > 0)
          CacheSolidEdges(cacheKey, new double[] { radiusMm }, edgeTokens);
        else
          MarkSolidEdgesMiss(cacheKey);

        return radiusMm > 0d && edgeTokens.Count > 0;
      }

      var data = definition as ISimpleFilletFeatureData;
      if (data != null)
      {
        radiusMm = ReadFilletRadiusSafe(data);
        ReadLegacyFilletEdgeTokens(data, edgeTokens);
        Logger.Info(
            "CadSessionCapture: скругление (ISimpleFilletFeatureData) — фича '" + featureTypeName
            + "', radius=" + radiusMm.ToString("0.######", CultureInfo.InvariantCulture) + " мм"
            + ", кромок=" + edgeTokens.Count.ToString());

        if (radiusMm > 0d && edgeTokens.Count > 0)
          CacheSolidEdges(cacheKey, new double[] { radiusMm }, edgeTokens);
        else
          MarkSolidEdgesMiss(cacheKey);

        return radiusMm > 0d && edgeTokens.Count > 0;
      }

      // Диагностика (случай 153): если фича в дереве есть, но определение не подошло ни
      // к одному интерфейсу скругления — это единственный след для разбора.
      if (IsSolidEdgeFeatureName(featureTypeName))
        Logger.Warning(
            "CadSessionCapture: фича '" + featureTypeName + "' похожа на скругление, но определение — "
            + ResolveDefinitionTypeName(definition) + " (не ISimpleFilletFeatureData2/ISimpleFilletFeatureData)");

      return false;
    }

    /// <summary>
    /// Имя фичи в дереве без исключений — для диагностики чтения кромок (случай 157):
    /// по нему видно, на какой именно фиче SolidWorks завис/упал.
    /// </summary>
    /// <param name="feature">Фича дерева SolidWorks.</param>
    /// <returns>Имя фичи либо <c>string.Empty</c>.</returns>
    private static string ResolveFeatureNameSafe(Feature feature)
    {
      try
      {
        return feature == null ? string.Empty : feature.Name ?? string.Empty;
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Ключ кэша кромок фичи по рёбрам (случай 153): имя фичи в дереве + её тип.
    /// </summary>
    /// <param name="feature">Фича дерева SolidWorks.</param>
    /// <param name="featureTypeName">Имя типа фичи.</param>
    /// <param name="kind">Вид операции (<c>fillet</c>/<c>chamfer</c>).</param>
    /// <returns>Ключ кэша.</returns>
    private static string ResolveFeatureCacheKey(Feature feature, string featureTypeName, string kind)
    {
      string featureName = string.Empty;
      try
      {
        featureName = feature == null ? string.Empty : feature.Name ?? string.Empty;
      }
      catch
      {
        featureName = string.Empty;
      }

      return kind + "|" + featureName + "|" + featureTypeName;
    }

    /// <summary>
    /// Забирает токены кромок из кэша (случай 153) — чтобы не повторять
    /// чтение кромок и не делать лишних COM-обращений.
    /// </summary>
    /// <param name="cacheKey">Ключ фичи.</param>
    /// <param name="edgeTokens">Сюда добавляются токены кромок.</param>
    /// <returns><c>true</c>, если в кэше есть готовые кромок.</returns>
    private bool TryGetCachedSolidEdges(string cacheKey, List<string> edgeTokens)
    {
      // Случай 156: кромки уже пробовали читать и не получились — повторять обход путей
      // чтения нет смысла, поэтому фича пропускается без COM-чтения кромок.
      if (_solidEdgeMissCache.Contains(cacheKey))
      {
        Logger.Info(
            "CadSessionCapture: кромки фичи '" + cacheKey + "' уже не читались — проход пропущен");
        return true;
      }

      List<string> cached;
      if (!_solidEdgeTokenCache.TryGetValue(cacheKey, out cached) || cached == null || cached.Count == 0)
        return false;

      edgeTokens.AddRange(cached);
      Logger.Info(
          "CadSessionCapture: кромки взяты из кэша (" + cacheKey + ") — "
          + cached.Count.ToString() + ", без чтения из модели");
      return true;
    }

    /// <summary>
    /// Сохраняет размеры и токены кромок фичи в кэш (случай 153).
    /// </summary>
    /// <param name="cacheKey">Ключ фичи.</param>
    /// <param name="sizes">Размеры (<c>[радиус]</c> или <c>[ширина, угол]</c>, мм/рад).</param>
    /// <param name="edgeTokens">Токены кромок.</param>
    private void CacheSolidEdges(string cacheKey, double[] sizes, List<string> edgeTokens)
    {
      if (string.IsNullOrEmpty(cacheKey))
        return;

      // Случай 156: пустой результат тоже фиксируем — иначе каждая следующая фича-кандидат
      // повторяла бы обход всех путей чтения кромок на каждом проходе съёма.
      if (edgeTokens == null || edgeTokens.Count == 0)
      {
        MarkSolidEdgesMiss(cacheKey);
        return;
      }

      _solidEdgeTokenCache[cacheKey] = new List<string>(edgeTokens);
      _solidFeatureSizes[cacheKey] = sizes ?? new double[0];
      Logger.Info(
          "CadSessionCapture: кромки фичи '" + cacheKey + "' положены в кэш ("
          + edgeTokens.Count.ToString() + ") — повторного чтения кромок не будет");
    }

    /// <summary>
    /// Помечает фичу как «кромки не прочитаны» (случай 156): до конца сессии она
    /// пропускается без чтения кромок, чтобы не повторять заведомо пустой обход.
    /// </summary>
    /// <param name="cacheKey">Ключ фичи.</param>
    private void MarkSolidEdgesMiss(string cacheKey)
    {
      if (string.IsNullOrEmpty(cacheKey))
        return;

      if (!_solidEdgeMissCache.Add(cacheKey))
        return;

      Logger.Info(
          "CadSessionCapture: кромки фичи '" + cacheKey + "' не получены — повторное чтение пропущено");
    }

    /// <summary>
    /// Читает размер фичи из кэша (случай 153).
    /// </summary>
    /// <param name="cacheKey">Ключ фичи.</param>
    /// <param name="index">Индекс размера (0 — радиус/ширина, 1 — угол).</param>
    /// <returns>Размер либо 0.</returns>
    private double ReadCachedSolidSize(string cacheKey, int index)
    {
      double[] sizes;
      if (!_solidFeatureSizes.TryGetValue(cacheKey, out sizes) || sizes == null || index >= sizes.Length)
        return 0d;

      return sizes[index];
    }

    /// <summary>
    /// Читает имя типа фичи (<c>IFeature.GetTypeName</c>) без исключений — для диагностики.
    /// </summary>
    /// <param name="feature">Фича дерева SolidWorks.</param>
    /// <returns>Имя типа либо <c>string.Empty</c>.</returns>
    private static string ResolveFeatureTypeNameSafe(Feature feature)
    {
      if (feature == null)
        return string.Empty;

      try
      {
        return feature.GetTypeName() ?? string.Empty;
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Список операций через запятую — для диагностики (случай 153).
    /// </summary>
    /// <param name="ops">Операции.</param>
    /// <returns>Строка для лога.</returns>
    private static string DescribeOps(List<string> ops)
    {
      return ops == null || ops.Count == 0 ? "(пусто)" : string.Join(",", ops.ToArray());
    }

    /// <summary>
    /// Список индексов через запятую — для диагностики (случай 153).
    /// </summary>
    /// <param name="indices">Индексы.</param>
    /// <returns>Строка для лога.</returns>
    private static string DescribeIndices(List<int> indices)
    {
      if (indices == null || indices.Count == 0)
        return "(нет)";

      var parts = new List<string>();
      foreach (int index in indices)
        parts.Add(index.ToString());

      return string.Join(",", parts.ToArray());
    }

    /// <summary>
    /// Список фич дерева — для диагностики (случай 153): «ИмяФичи(ТипФичи)».
    /// </summary>
    /// <param name="features">Фичи дерева в порядке построения.</param>
    /// <returns>Строка для лога.</returns>
    /// <remarks>
    /// Случай 157: <c>GetDefinition()</c> здесь больше НЕ вызывается. Диагностика раньше
    /// брала определение каждой фичи и не освобождала его — на дереве со скруглениями и
    /// фасками одновременно висело N лишних определений, а съём затем открывал
    /// <c>AccessSelections</c> на своих определениях тех же фич (SolidWorks падал).
    /// Тип фичи (<c>GetTypeName</c>) для диагностики достаточно.
    /// </remarks>
    private static string DescribeTreeFeatures(List<Feature> features)
    {
      if (features == null || features.Count == 0)
        return "нет фич";

      var parts = new List<string>();
      foreach (Feature feature in features)
        parts.Add(ResolveFeatureNameSafe(feature) + "(" + ResolveFeatureTypeNameSafe(feature) + ")");

      return string.Join(" → ", parts.ToArray());
    }

    /// <summary>
    /// Имя CLR-типа определения фичи — для диагностики (случай 153).
    /// </summary>
    /// <param name="definition">Определение фичи.</param>
    /// <returns>Имя типа либо <c>null</c>.</returns>
    private static string ResolveDefinitionTypeName(object definition)
    {
      return definition == null ? "null" : definition.GetType().Name;
    }

    /// <summary>
    /// Похоже ли имя типа фичи на скругление (для диагностики, не для логики): имена
    /// типов локализованы, поэтому проверка только по подстрокам.
    /// </summary>
    /// <param name="featureTypeName">Имя типа фичи.</param>
    /// <returns><c>true</c>, если имя содержит «fillet»/«скруглен».</returns>
    private static bool IsSolidEdgeFeatureName(string featureTypeName)
    {
      if (string.IsNullOrEmpty(featureTypeName))
        return false;

      return featureTypeName.IndexOf("fillet", StringComparison.OrdinalIgnoreCase) >= 0
          || featureTypeName.IndexOf("скруглен", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Похоже ли имя типа фичи на фаску (для диагностики, не для логики).
    /// </summary>
    /// <param name="featureTypeName">Имя типа фичи.</param>
    /// <returns><c>true</c>, если имя содержит «chamfer»/«фаск».</returns>
    private static bool IsChamferFeatureName(string featureTypeName)
    {
      if (string.IsNullOrEmpty(featureTypeName))
        return false;

      return featureTypeName.IndexOf("chamfer", StringComparison.OrdinalIgnoreCase) >= 0
          || featureTypeName.IndexOf("фаск", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>Переводит длину из метров SolidWorks в миллиметры.</summary>
    /// <param name="meters">Длина в метрах.</param>
    /// <returns>Длина в мм; для некорректного значения — 0.</returns>
    private static double MetersToMm(double meters)
    {
      if (double.IsNaN(meters) || double.IsInfinity(meters) || meters <= 0d)
        return 0d;

      return meters * 1000d;
    }

    /// <summary>
    /// Снимает фаску рёбер тела (<c>feature.chamfer</c>, случай 153): ширину, угол и токены
    /// кромок. Признак фичи — определение (<c>IChamferFeatureData2</c> /
    /// <c>IChamferFeatureData</c>).
    /// </summary>
    /// <remarks>
    /// Случай 157: кромки читаются <b>без отката модели</b> (<c>AccessSelections</c> не
    /// вызывается — он откатывает модель к состоянию «до фичи» и на SW 2019 валит процесс
    /// кодом <c>0xC0000374</c>). Исходная кромка восстанавливается по геометрии фичи
    /// (<see cref="CadFeatureEdgeGeometryRules"/>).
    /// </remarks>
    /// <param name="feature">Фича дерева SolidWorks.</param>
    /// <param name="doc">Документ детали (для диагностики; COM-вызовов не делает).</param>
    /// <param name="widthMm">Ширина фаски, мм.</param>
    /// <param name="angleRad">Угол фаски, радианы.</param>
    /// <param name="edgeTokens">Токены кромок (<c>edge:x1,y1,z1;x2,y2,z2</c>, мм).</param>
    /// <returns><c>true</c>, если фича распознана как фаска.</returns>
    private bool TryCaptureChamferFeature(
        Feature feature,
        ModelDoc2 doc,
        out double widthMm,
        out double angleRad,
        out List<string> edgeTokens)
    {
      widthMm = 0d;
      angleRad = 0d;
      edgeTokens = new List<string>();
      if (feature == null)
        return false;

      string featureTypeName = ResolveFeatureTypeNameSafe(feature);
      string cacheKey = ResolveFeatureCacheKey(feature, featureTypeName, "chamfer");

      // Кэш (случай 153): см. комментарий в TryCaptureFilletFeature.
      if (TryGetCachedSolidEdges(cacheKey, edgeTokens))
      {
        widthMm = ReadCachedSolidSize(cacheKey, 0);
        angleRad = ReadCachedSolidSize(cacheKey, 1);
        return widthMm > 0d && edgeTokens.Count > 0;
      }

      object definition;
      try
      {
        definition = feature.GetDefinition();
      }
      catch (Exception ex)
      {
        Logger.Warning(
            "CadSessionCapture: фаска — GetDefinition не прочитан (фича '" + featureTypeName
            + "'): " + ex.Message);
        return false;
      }

      var data2 = definition as IChamferFeatureData2;
      if (data2 != null)
      {
        widthMm = ReadChamferWidthSafe2(data2);
        angleRad = ReadChamferAngleSafe2(data2);
        ReadFeatureEdgeTokens(data2, feature, edgeTokens, ResolveFeatureNameSafe(feature));
        Logger.Info(
            "CadSessionCapture: Фаска (IChamferFeatureData2) — фича '" + featureTypeName
            + "', width=" + widthMm.ToString("0.######", CultureInfo.InvariantCulture) + " мм"
            + ", angle=" + angleRad.ToString("0.######", CultureInfo.InvariantCulture) + " рад"
            + ", кромок=" + edgeTokens.Count.ToString());

        if (widthMm > 0d && edgeTokens.Count > 0)
          CacheSolidEdges(cacheKey, new double[] { widthMm, angleRad }, edgeTokens);
        else
          MarkSolidEdgesMiss(cacheKey);

        return widthMm > 0d && edgeTokens.Count > 0;
      }

      var data = definition as IChamferFeatureData;
      if (data != null)
      {
        widthMm = ReadChamferWidthSafe(data);
        angleRad = ReadChamferAngleSafe(data);
        Logger.Info(
            "CadSessionCapture: фаска (IChamferFeatureData) — фича '" + featureTypeName
            + "', width=" + widthMm.ToString("0.######", CultureInfo.InvariantCulture) + " мм"
            + ", angle=" + angleRad.ToString("0.######", CultureInfo.InvariantCulture) + " рад"
            + " (кромки у старого интерфейса недоступны)");
        return widthMm > 0d;
      }

      // Диагностика (случай 153): фича похожа на фаску, но определение не подошло.
      if (IsChamferFeatureName(featureTypeName))
        Logger.Warning(
            "CadSessionCapture: фича '" + featureTypeName + "' похожа на фаску, но определение — "
            + ResolveDefinitionTypeName(definition) + " (не IChamferFeatureData2/IChamferFeatureData)");

      return false;
    }

    /// <summary>╨з╨╕╤В╨░╨╡╤В ╤А╨░╨┤╨╕╤Г╤Б ╤Б╨║╤А╤Г╨│╨╗╨╡╨╜╨╕╤П ╨╕╨╖ <c>ISimpleFilletFeatureData2</c>.</summary>
    /// <param name="data">╨Ф╨░╨╜╨╜╤Л╨╡ ╤Б╨║╤А╤Г╨│╨╗╨╡╨╜╨╕╤П.</param>
    /// <returns>╨а╨░╨┤╨╕╤Г╤Б ╨▓ ╨╝╨╝ ╨╗╨╕╨▒╨╛ 0.</returns>
    private static double ReadFilletRadiusSafe2(ISimpleFilletFeatureData2 data)
    {
      try
      {
        return MetersToMm(data.DefaultRadius);
      }
      catch
      {
        return 0d;
      }
    }

    /// <summary>╨з╨╕╤В╨░╨╡╤В ╤А╨░╨┤╨╕╤Г╤Б ╤Б╨║╤А╤Г╨│╨╗╨╡╨╜╨╕╤П ╨╕╨╖ <c>ISimpleFilletFeatureData</c>.</summary>
    /// <param name="data">╨Ф╨░╨╜╨╜╤Л╨╡ ╤Б╨║╤А╤Г╨│╨╗╨╡╨╜╨╕╤П.</param>
    /// <returns>╨а╨░╨┤╨╕╤Г╤Б ╨▓ ╨╝╨╝ ╨╗╨╕╨▒╨╛ 0.</returns>
    private static double ReadFilletRadiusSafe(ISimpleFilletFeatureData data)
    {
      try
      {
        return MetersToMm(data.DefaultRadius);
      }
      catch
      {
        return 0d;
      }
    }

    /// <summary>╨з╨╕╤В╨░╨╡╤В ╤И╨╕╤А╨╕╨╜╤Г ╤Д╨░╤Б╨║╨╕ ╨╕╨╖ <c>IChamferFeatureData2</c>.</summary>
    /// <param name="data">╨Ф╨░╨╜╨╜╤Л╨╡ ╤Д╨░╤Б╨║╨╕.</param>
    /// <returns>╨и╨╕╤А╨╕╨╜╨░ ╨▓ ╨╝╨╝ ╨╗╨╕╨▒╨╛ 0.</returns>
    private static double ReadChamferWidthSafe2(IChamferFeatureData2 data)
    {
      try
      {
        return MetersToMm(data.GetEdgeChamferDistance(0));
      }
      catch
      {
        return 0d;
      }
    }

    /// <summary>╨з╨╕╤В╨░╨╡╤В ╤И╨╕╤А╨╕╨╜╤Г ╤Д╨░╤Б╨║╨╕ ╨╕╨╖ <c>IChamferFeatureData</c>.</summary>
    /// <param name="data">╨Ф╨░╨╜╨╜╤Л╨╡ ╤Д╨░╤Б╨║╨╕.</param>
    /// <returns>╨и╨╕╤А╨╕╨╜╨░ ╨▓ ╨╝╨╝ ╨╗╨╕╨▒╨╛ 0.</returns>
    private static double ReadChamferWidthSafe(IChamferFeatureData data)
    {
      try
      {
        return MetersToMm(data.GetEdgeChamferDistance(0));
      }
      catch
      {
        return 0d;
      }
    }

    /// <summary>Читает угол фаски из <c>IChamferFeatureData2</c> (радианы).</summary>
    /// <param name="data">Данные фаски.</param>
    /// <returns>Угол в радианах либо 0.</returns>
    private static double ReadChamferAngleSafe2(IChamferFeatureData2 data)
    {
      try
      {
        return data.EdgeChamferAngle;
      }
      catch
      {
        return 0d;
      }
    }

    /// <summary>Читает угол фаски из <c>IChamferFeatureData</c> (радианы).</summary>
    /// <param name="data">Данные фаски.</param>
    /// <returns>Угол в радианах либо 0.</returns>
    private static double ReadChamferAngleSafe(IChamferFeatureData data)
    {
      try
      {
        return data.EdgeChamferAngle;
      }
      catch
      {
        return 0d;
      }
    }

    /// <summary>
    /// Читает кромки фичи скругления/фаски (пара членов <c>GetEdgeCount</c>/<c>IGetEdges</c>
    /// у <c>ISimpleFilletFeatureData2</c> и <c>IChamferFeatureData2</c>) и переводит их
    /// в токены <c>edge:…</c> (мм).
    /// </summary>
    /// <param name="data">Данные фичи со списком кромок.</param>
    /// <param name="feature">Фича дерева SolidWorks — для восстановления кромки по геометрии (случай 157).</param>
    /// <param name="edgeTokens">Сюда добавляются токены кромок.</param>
    /// <param name="featureLabel">Имя фичи — для диагностики.</param>
    /// <remarks>
    /// Случай 157: откат модели (<c>AccessSelections</c>) из чтения кромок убран полностью —
    /// на SW 2019 он валил процесс кодом <c>0xC0000374</c>. Без отката <c>IGetEdges(i)</c>
    /// возвращает <c>null</c> (хотя <c>GetEdgeCount()</c> &gt; 0), поэтому добавлен
    /// геометрический путь <see cref="ReadEdgeTokensByGeometry"/>.
    /// </remarks>
    private static void ReadFeatureEdgeTokens(
        object data,
        Feature feature,
        List<string> edgeTokens,
        string featureLabel)
    {
      // Случай 153: вызовы <c>GetEdgeCount</c>/<c>IGetEdges</c> через IDispatch
      // (<c>InvokeMember</c> по <c>__ComObject</c>) падают с <c>TargetInvocationException</c>,
      // поэтому кромки читаются прямыми вызовами через интерфейс (vtable) и с запасными
      // путями: свойство <c>Edges</c>, геометрия фичи и <c>FilletItemsCount</c>/<c>GetFilletItemAtIndex</c>.
      var fillet2 = data as ISimpleFilletFeatureData2;
      if (fillet2 != null)
      {
        if (ReadEdgeTokensByIndex(() => fillet2.GetEdgeCount(), i => fillet2.IGetEdges(i), edgeTokens, "fillet:GetEdgeCount/IGetEdges"))
          return;

        if (ReadEdgeTokensByArray(fillet2.Edges, edgeTokens, "fillet:Edges"))
          return;

        if (ReadEdgeTokensByGeometry(feature, edgeTokens, featureLabel))
          return;

        ReadEdgeTokensByIndex(() => fillet2.FilletItemsCount, i => fillet2.GetFilletItemAtIndex(i), edgeTokens, "fillet:FilletItemsCount/GetFilletItemAtIndex");
        return;
      }

      var chamfer2 = data as IChamferFeatureData2;
      if (chamfer2 != null)
      {
        if (ReadEdgeTokensByIndex(() => chamfer2.GetEdgeCount(), i => chamfer2.IGetEdges(i), edgeTokens, "chamfer:GetEdgeCount/IGetEdges"))
          return;

        if (ReadEdgeTokensByArray(chamfer2.Edges, edgeTokens, "chamfer:Edges"))
          return;

        ReadEdgeTokensByGeometry(feature, edgeTokens, featureLabel);
      }
    }

    /// <summary>
    /// Восстанавливает кромку скругления/фаски по геометрии фичи <b>без отката модели</b>
    /// (случай 157): исходная кромка — линия пересечения двух плоских граней, затронутых
    /// фичей (<c>IFeature.GetAffectedFaces</c> → <c>ISurface.PlaneParams</c>), а концы —
    /// крайние проекции вершин рёбер граней самой фичи (<c>IFeature.GetFaces</c> →
    /// <c>IFace2.GetEdges</c>) на эту линию (<see cref="CadFeatureEdgeGeometryRules"/>).
    /// </summary>
    /// <param name="feature">Фича дерева SolidWorks.</param>
    /// <param name="edgeTokens">Сюда добавляются токены кромок.</param>
    /// <param name="featureLabel">Имя фичи — для диагностики.</param>
    /// <returns><c>true</c>, если кромка восстановлена.</returns>
    private static bool ReadEdgeTokensByGeometry(
        Feature feature,
        List<string> edgeTokens,
        string featureLabel)
    {
      if (feature == null)
        return false;

      try
      {
        var planes = new List<double[]>();
        object[] affectedFaces = null;
        try
        {
          affectedFaces = feature.GetAffectedFaces() as object[];
        }
        catch (Exception ex)
        {
          Logger.Warning(
              "CadSessionCapture: кромки (geometry) — GetAffectedFaces не прочитан (фича '"
              + featureLabel + "'): " + ex.Message);
        }

        if (affectedFaces != null)
        {
          foreach (object faceObj in affectedFaces)
          {
            var face = faceObj as Face2;
            if (face == null)
              continue;

            var surface = face.GetSurface() as Surface;
            if (surface == null || !surface.IsPlane())
              continue;

            var raw = surface.PlaneParams as double[];
            if (raw == null || raw.Length < 6)
              continue;

            // PlaneParams: нормаль + точка на плоскости в метрах → точка в мм.
            planes.Add(new[]
            {
              raw[0], raw[1], raw[2],
              raw[3] * 1000d, raw[4] * 1000d, raw[5] * 1000d
            });
          }
        }

        var vertices = new List<double[]>();
        object[] featureFaces = null;
        try
        {
          featureFaces = feature.GetFaces() as object[];
        }
        catch (Exception ex)
        {
          Logger.Warning(
              "CadSessionCapture: кромки (geometry) — GetFaces не прочитан (фича '"
              + featureLabel + "'): " + ex.Message);
        }

        if (featureFaces != null)
        {
          foreach (object faceObj in featureFaces)
          {
            var face = faceObj as Face2;
            if (face == null)
              continue;

            object[] edges = null;
            try
            {
              edges = face.GetEdges() as object[];
            }
            catch
            {
              continue;
            }

            if (edges == null)
              continue;

            foreach (object edgeObj in edges)
            {
              var edge = edgeObj as Edge;
              if (edge == null)
                continue;

              AddVertexMm(vertices, edge.GetStartVertex() as Vertex);
              AddVertexMm(vertices, edge.GetEndVertex() as Vertex);
            }
          }
        }

        double[] coords;
        if (!CadFeatureEdgeGeometryRules.TryResolveEdgeEndsMm(planes, vertices, out coords))
        {
          Logger.Info(
              "CadSessionCapture: кромки (geometry) — кромка не восстановлена, фича '"
              + featureLabel + "': плоскостей=" + planes.Count.ToString()
              + ", вершин=" + vertices.Count.ToString());
          return false;
        }

        string token = CadReplayGeometryRules.FormatEdgeToken(coords);
        if (string.IsNullOrEmpty(token))
          return false;

        edgeTokens.Add(token);
        Logger.Info(
            "CadSessionCapture: кромки (geometry) — кромка восстановлена, фича '"
            + featureLabel + "': " + token);
        return true;
      }
      catch (Exception ex)
      {
        Logger.Warning(
            "CadSessionCapture: кромки (geometry) не восстановлены (фича '" + featureLabel
            + "'): " + ex.Message + (ex.InnerException == null ? string.Empty : " → " + ex.InnerException.Message));
        return false;
      }
    }

    /// <summary>
    /// Добавляет координаты вершины (мм) в список — для восстановления кромки по геометрии
    /// (случай 157).
    /// </summary>
    /// <param name="vertices">Список координат вершин.</param>
    /// <param name="vertex">Вершина SolidWorks.</param>
    private static void AddVertexMm(List<double[]> vertices, Vertex vertex)
    {
      if (vertices == null || vertex == null)
        return;

      double[] coords;
      if (CadSolidEdgeReader.TryGetVertexMm(vertex, out coords))
        vertices.Add(coords);
    }

    /// <summary>
    /// Читает кромки по счётчику и геттеру индекса (<c>GetEdgeCount</c>/<c>IGetEdges</c>,
    /// <c>FilletItemsCount</c>/<c>GetFilletItemAtIndex</c>) — случай 153.
    /// </summary>
    /// <param name="countGetter">Счётчик кромок.</param>
    /// <param name="edgeGetter">Получение кромок по индексу.</param>
    /// <param name="edgeTokens">Сюда добавляются токены кромок.</param>
    /// <param name="source">Название источника — для лога.</param>
    /// <returns><c>true</c>, если хотя бы одна кромка прочитана.</returns>
    private static bool ReadEdgeTokensByIndex(
        Func<int> countGetter,
        Func<int, object> edgeGetter,
        List<string> edgeTokens,
        string source)
    {
      try
      {
        int count = countGetter();
        Logger.Info(
            "CadSessionCapture: кромки (" + source + ") — счётчик=" + count.ToString());

        for (int i = 0; i < count; i++)
        {
          var edge = edgeGetter(i) as Edge;
          if (edge == null)
            continue;

          double[] coords;
          if (CadSolidEdgeReader.TryGetEdgeEndsMm(edge, out coords))
            edgeTokens.Add(CadReplayGeometryRules.FormatEdgeToken(coords));
        }

        if (edgeTokens.Count > 0)
          return true;

        Logger.Warning(
            "CadSessionCapture: кромки (" + source + ") — счётчик есть, но кромок не получено ("
            + count.ToString() + ")");
        return false;
      }
      catch (Exception ex)
      {
        // Кромки не прочитаны — операция не будет записана (проверка в вызывающем коде).
        Logger.Warning(
            "CadSessionCapture: кромки не прочитаны (" + source + "): "
            + ex.Message + (ex.InnerException == null ? string.Empty : " → " + ex.InnerException.Message));
        return false;
      }
    }

    /// <summary>
    /// Читает кромки из свойства <c>Edges</c> (<c>object</c>/<c>object[]</c>) — запасной
    /// путь для случая 153.
    /// </summary>
    /// <param name="edges">Значение свойства <c>Edges</c>.</param>
    /// <param name="edgeTokens">Сюда добавляются токены кромок.</param>
    /// <param name="source">Название источника — для лога.</param>
    /// <returns><c>true</c>, если хотя бы одна кромка прочитана.</returns>
    private static bool ReadEdgeTokensByArray(object edges, List<string> edgeTokens, string source)
    {
      if (edges == null)
        return false;

      try
      {
        var array = edges as Array ?? new object[] { edges };
        Logger.Info(
            "CadSessionCapture: кромки (" + source + ") — элементов "
            + array.Length.ToString() + ", тип " + edges.GetType().Name);

        foreach (object edgeObj in array)
        {
          var edge = edgeObj as Edge;
          if (edge == null)
            continue;

          double[] coords;
          if (CadSolidEdgeReader.TryGetEdgeEndsMm(edge, out coords))
            edgeTokens.Add(CadReplayGeometryRules.FormatEdgeToken(coords));
        }

        if (edgeTokens.Count > 0)
          return true;

        Logger.Warning(
            "CadSessionCapture: кромки (" + source + ") — элементов есть, но ни один не стал Edge");
        return false;
      }
      catch (Exception ex)
      {
        Logger.Warning(
            "CadSessionCapture: кромки не прочитаны (" + source + "): "
            + ex.Message + (ex.InnerException == null ? string.Empty : " → " + ex.InnerException.Message));
        return false;
      }
    }

    /// <summary>
    /// Читает кромки из старого <c>ISimpleFilletFeatureData</c> через
    /// <c>FilletItemsCount</c>/<c>GetFilletItemAtIndex</c>.
    /// </summary>
    /// <param name="data">Данные скругления.</param>
    /// <param name="edgeTokens">Сюда добавляются токены кромок.</param>
    private static void ReadLegacyFilletEdgeTokens(ISimpleFilletFeatureData data, List<string> edgeTokens)
    {
      if (data == null)
        return;

      ReadEdgeTokensByIndex(() => data.FilletItemsCount, i => data.GetFilletItemAtIndex(i), edgeTokens, "fillet:legacy");
    }

    /// <summary>
    /// Читает глубину и признак сквозного условия завершения из определения
    /// вытяжки/выреза: поддерживаются оба интерфейса PIA —
    /// <c>IExtrudeFeatureData2</c> и <c>IExtrudeFeatureData</c>.
    /// </summary>
    /// <param name="definition">Определение фичи (<c>IFeature.GetDefinition</c>).</param>
    /// <param name="depthMeters">Глубина в метрах (0, если не задана).</param>
    /// <param name="isThrough">Сквозное условие завершения.</param>
    /// <returns><c>true</c>, если определение распознано.</returns>
    private static bool TryReadExtrudeDepth(object definition, out double depthMeters, out bool isThrough)
    {
      depthMeters = 0d;
      isThrough = false;

      var data2 = definition as IExtrudeFeatureData2;
      if (data2 != null)
      {
        double depth = ReadDepthSafe2(data2);
        int condition = ReadEndConditionSafe2(data2);
        depthMeters = depth;
        isThrough = IsThroughEndConditionCode(condition);
        return true;
      }

      var data = definition as IExtrudeFeatureData;
      if (data != null)
      {
        double depth = ReadDepthSafe(data);
        int condition = ReadEndConditionSafe(data);
        depthMeters = depth;
        isThrough = IsThroughEndConditionCode(condition);
        return true;
      }

      return false;
    }

    /// <summary>Читает глубину из <c>IExtrudeFeatureData2</c> (прямое/обратное направление).</summary>
    /// <param name="data">Данные вытяжки/выреза.</param>
    /// <returns>Глубина в метрах либо 0.</returns>
    private static double ReadDepthSafe2(IExtrudeFeatureData2 data)
    {
      double depth = 0d;
      try
      {
        depth = data.GetDepth(true);
      }
      catch
      {
        depth = 0d;
      }

      if (double.IsNaN(depth) || depth <= 0d)
      {
        try
        {
          depth = data.GetDepth(false);
        }
        catch
        {
          depth = 0d;
        }
      }

      return depth;
    }

    /// <summary>Читает глубину из <c>IExtrudeFeatureData</c> (прямое/обратное направление).</summary>
    /// <param name="data">Данные вытяжки/выреза.</param>
    /// <returns>Глубина в метрах либо 0.</returns>
    private static double ReadDepthSafe(IExtrudeFeatureData data)
    {
      double depth = 0d;
      try
      {
        depth = data.GetDepth(true);
      }
      catch
      {
        depth = 0d;
      }

      if (double.IsNaN(depth) || depth <= 0d)
      {
        try
        {
          depth = data.GetDepth(false);
        }
        catch
        {
          depth = 0d;
        }
      }

      return depth;
    }

    /// <summary>Читает условие завершения из <c>IExtrudeFeatureData2</c>.</summary>
    /// <param name="data">Данные вытяжки/выреза.</param>
    /// <returns>Код <c>swEndConditions_e</c> либо 0.</returns>
    private static int ReadEndConditionSafe2(IExtrudeFeatureData2 data)
    {
      try
      {
        return data.GetEndCondition(true);
      }
      catch
      {
        return 0;
      }
    }

    /// <summary>Читает условие завершения из <c>IExtrudeFeatureData</c>.</summary>
    /// <param name="data">Данные вытяжки/выреза.</param>
    /// <returns>Код <c>swEndConditions_e</c> либо 0.</returns>
    private static int ReadEndConditionSafe(IExtrudeFeatureData data)
    {
      try
      {
        return data.GetEndCondition(true);
      }
      catch
      {
        return 0;
      }
    }

    /// <summary>
    /// Определяет, является ли код условия завершения сквозным:
    /// <c>swEndCondThroughAll</c>=1, <c>swEndCondThroughNext</c>=2,
    /// <c>swEndCondThroughAllBoth</c>=9, <c>swEndCondUpToNext</c>=11.
    /// </summary>
    /// <param name="condition">Код <c>swEndConditions_e</c>.</param>
    /// <returns><c>true</c>, если условие сквозное.</returns>
    private static bool IsThroughEndConditionCode(int condition)
    {
      return condition == 1 || condition == 2 || condition == 9 || condition == 11;
    }

    /// <summary>
    /// Возвращает тип фичи дерева SolidWorks: сначала <c>IFeature.GetTypeName2</c>
    /// (например, <c>ProfileFeature</c>, <c>Boss-Extrude</c>, <c>Cut-Extrude</c>),
    /// при пустом результате — <c>IFeature.GetTypeName</c>.
    /// </summary>
    /// <param name="feature">Фича дерева.</param>
    /// <returns>Имя типа фичи либо пустая строка.</returns>
    private static string ResolveFeatureTypeName(Feature feature)
    {
      if (feature == null)
        return string.Empty;

      string typeName = string.Empty;
      try
      {
        typeName = feature.GetTypeName2() ?? string.Empty;
      }
      catch
      {
        typeName = string.Empty;
      }

      if (typeName.Length > 0)
        return typeName;

      try
      {
        return feature.GetTypeName() ?? string.Empty;
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Определяет, является ли фича вырезом: имя типа фичи (<c>GetTypeName()</c> или
    /// <c>GetTypeName2()</c>) содержит «cut»/«вырез» (англ. <c>Cut-Extrude</c>, рус.
    /// «Вырез-Вытянуть»). Имена типов локализованы и различаются между версиями SW,
    /// поэтому признак выреза берётся из имени, а не из точного совпадения.
    /// </summary>
    /// <param name="feature">Фича дерева SolidWorks.</param>
    /// <returns><c>true</c>, если фича — вырез.</returns>
    private static bool ResolveIsCutFeature(Feature feature)
    {
      if (feature == null)
        return false;

      string[] names = new string[2];
      try
      {
        names[0] = feature.GetTypeName() ?? string.Empty;
      }
      catch
      {
        names[0] = string.Empty;
      }

      try
      {
        names[1] = feature.GetTypeName2() ?? string.Empty;
      }
      catch
      {
        names[1] = string.Empty;
      }

      foreach (string name in names)
      {
        if (string.IsNullOrEmpty(name))
          continue;

        if (name.IndexOf("cut", StringComparison.OrdinalIgnoreCase) >= 0)
          return true;

        if (name.IndexOf("вырез", StringComparison.OrdinalIgnoreCase) >= 0)
          return true;
      }

      return false;
    }

    /// <summary>
    /// Возвращает имя типа фичи для распознавания выдавливания/выреза: сначала
    /// <c>IFeature.GetTypeName</c> (<c>Boss-Extrude</c>/<c>Cut-Extrude</c>), при
    /// пустом результате — <c>IFeature.GetTypeName2</c>. Для этих фич имя типа
    /// несёт именно <c>GetTypeName</c> (<c>GetTypeName2</c> его не даёт).
    /// </summary>
    /// <param name="feature">Фича дерева.</param>
    /// <returns>Имя типа фичи либо пустая строка.</returns>
    private static string ResolveLegacyTypeName(Feature feature)
    {
      if (feature == null)
        return string.Empty;

      string typeName = string.Empty;
      try
      {
        typeName = feature.GetTypeName() ?? string.Empty;
      }
      catch
      {
        typeName = string.Empty;
      }

      if (typeName.Length > 0)
        return typeName;

      try
      {
        return feature.GetTypeName2() ?? string.Empty;
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Снимает DSL эскиза: точки и отрезки в системе координат эскиза, ограничения
    /// «горизонталь/вертикаль» и линейные размеры.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketchFeature">Фича эскиза в дереве.</param>
    /// <param name="dsl">Снятый DSL.</param>
    /// <param name="plane">Опорная плоскость (<c>front</c>/<c>top</c>/<c>right</c>).</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если эскиз снят.</returns>
    private static bool TryCaptureSketch(
        ModelDoc2 doc,
        Feature sketchFeature,
        out CadSketchDsl dsl,
        out string plane,
        out string error)
    {
      dsl = null;
      plane = null;
      error = null;

      Sketch sketch = null;
      try
      {
        sketch = sketchFeature.GetSpecificFeature2() as Sketch;
      }
      catch (Exception ex)
      {
        error = "эскиз: не удалось получить Sketch: " + ex.Message;
        return false;
      }

      if (sketch == null)
      {
        error = "эскиз: GetSpecificFeature2 вернул null";
        return false;
      }

      plane = ResolveSketchPlane(sketch);

      var points = new Dictionary<string, CadSketchPoint>(StringComparer.Ordinal);
      var pointOrder = new List<string>();
      var pointOrdinal = 0;

      object[] segments = null;
      try
      {
        segments = sketch.GetSketchSegments() as object[];
      }
      catch (Exception ex)
      {
        error = "эскиз: не удалось прочитать сегменты: " + ex.Message;
        return false;
      }

      if (segments == null || segments.Length == 0)
      {
        error = "эскиз: сегментов нет";
        return false;
      }

      var built = new CadSketchDsl { Plane = plane };
      int lineOrdinal = 0;
      int arcOrdinal = 0;
      int circleOrdinal = 0;

      // Пары «линейный сегмент SolidWorks → ref в DSL» для ограничений горизонталь/вертикаль:
      // индексировать по позиции в полном списке сегментов нельзя, потому что в DSL
      // попадают не все (вспомогательная геометрия и дуги/окружности отфильтрованы).
      var lineRefs = new List<KeyValuePair<SketchSegment, string>>();

      // Пары «дуга SolidWorks → ref в DSL» для ограничения «равенство» (равные
      // радиусы скруглений — случай 139: признак одинаковости в обучении был,
      // при реплее терялся — проставлялся только один радиус).
      var arcRefs = new List<KeyValuePair<SketchSegment, string>>();

      foreach (object item in segments)
      {
        var segment = item as SketchSegment;
        if (segment == null)
          continue;

        // Вспомогательная геометрия (например, окружность, которую SolidWorks создаёт
        // внутри многоугольника) в лог не пишется: реплей её не воспроизводит.
        bool construction = false;
        try
        {
          construction = segment.ConstructionGeometry;
        }
        catch
        {
          construction = false;
        }

        if (construction)
          continue;

        int kind;
        try
        {
          kind = segment.GetType();
        }
        catch
        {
          continue;
        }

        if (kind == (int)swSketchSegments_e.swSketchLINE)
        {
          var line = segment as SketchLine;
          if (line == null)
            continue;

          double startX;
          double startY;
          double endX;
          double endY;
          if (!TryGetSketchPointMm(line.GetStartPoint2() as SketchPoint, out startX, out startY)
              || !TryGetSketchPointMm(line.GetEndPoint2() as SketchPoint, out endX, out endY))
            continue;

          string startRef = PointRef(points, pointOrder, startX, startY, ref pointOrdinal);
          string endRef = PointRef(points, pointOrder, endX, endY, ref pointOrdinal);
          EnsurePoint(points, pointOrder, startRef, startX, startY);
          EnsurePoint(points, pointOrder, endRef, endX, endY);

          string lineRef = "l" + (lineOrdinal + 1).ToString("D1", CultureInfo.InvariantCulture);
          built.Segments.Add(new CadSketchSegment
          {
            Ref = lineRef,
            Kind = CadSegmentKind.Line,
            Start = startRef,
            End = endRef
          });
          lineRefs.Add(new KeyValuePair<SketchSegment, string>(segment, lineRef));
          lineOrdinal++;
          continue;
        }

        if (kind == (int)swSketchSegments_e.swSketchARC)
        {
          var arc = segment as SketchArc;
          if (arc == null)
            continue;

          double centerX;
          double centerY;
          if (!TryGetSketchPointMm(arc.GetCenterPoint2() as SketchPoint, out centerX, out centerY))
            continue;

          bool isCircle;
          try
          {
            isCircle = arc.IsCircle() != 0;
          }
          catch
          {
            isCircle = false;
          }

          string centerRef = PointRef(points, pointOrder, centerX, centerY, ref pointOrdinal);
          EnsurePoint(points, pointOrder, centerRef, centerX, centerY);

          if (isCircle)
          {
            double radiusMm;
            try
            {
              radiusMm = arc.GetRadius() * 1000d;
            }
            catch
            {
              continue;
            }

            if (radiusMm <= 0d || double.IsNaN(radiusMm) || double.IsInfinity(radiusMm))
              continue;

            built.Segments.Add(new CadSketchSegment
            {
              Ref = "c" + (circleOrdinal + 1).ToString("D1", CultureInfo.InvariantCulture),
              Kind = CadSegmentKind.Circle,
              Center = centerRef,
              Radius = radiusMm
            });
            circleOrdinal++;
            continue;
          }

          double startX;
          double startY;
          double endX;
          double endY;
          if (!TryGetSketchPointMm(arc.GetStartPoint2() as SketchPoint, out startX, out startY)
              || !TryGetSketchPointMm(arc.GetEndPoint2() as SketchPoint, out endX, out endY))
            continue;

          int direction;
          try
          {
            direction = arc.GetRotationDir();
          }
          catch
          {
            continue;
          }

          if (direction == 0)
            direction = 1;

          string startRef = PointRef(points, pointOrder, startX, startY, ref pointOrdinal);
          string endRef = PointRef(points, pointOrder, endX, endY, ref pointOrdinal);
          EnsurePoint(points, pointOrder, startRef, startX, startY);
          EnsurePoint(points, pointOrder, endRef, endX, endY);

          built.Segments.Add(new CadSketchSegment
          {
            Ref = "a" + (arcOrdinal + 1).ToString("D1", CultureInfo.InvariantCulture),
            Kind = CadSegmentKind.Arc,
            Start = startRef,
            End = endRef,
            Center = centerRef,
            Direction = direction
          });
          arcRefs.Add(new KeyValuePair<SketchSegment, string>(segment, built.Segments[built.Segments.Count - 1].Ref));
          arcOrdinal++;
          continue;
        }

        // Сплайны/эллипсы/параболы/текст в контракт реплея не входят — пропускаются.
      }

      if (built.Segments.Count == 0)
      {
        error = "эскиз: нет поддерживаемых примитивов (отрезки, дуги, окружности)";
        return false;
      }

      // Точки переносятся в DSL после сегментов: их ref уже разложены по сегментам,
      // а порядок списка обязан совпадать с порядком появления (p1, p2, …).
      foreach (string reference in pointOrder)
        built.Points.Add(points[reference]);

      CaptureConstraints(lineRefs, built);
      CaptureEqualArcRelations(sketch, arcRefs, built);
      CaptureSketchRelations(sketch, lineRefs, arcRefs, built);
      CaptureDimensions(sketchFeature, built, points, pointOrder);
      dsl = built;
      return true;
    }

    /// <summary>
    /// Снимает размеры эскиза: перебор <c>IFeature.GetFirstDisplayDimension</c> /
    /// <c>GetNextDisplayDimension</c>, определение вида (длина отрезка <c>length</c> /
    /// расстояние точка–точка <c>distance</c>) через <c>IAnnotation.GetAttachedEntities3</c>,
    /// значение — из <c>IDimension.SystemValue</c> (метры → мм).
    /// </summary>
    /// <param name="sketchFeature">Фича эскиза в дереве SolidWorks.</param>
    /// <param name="dsl">DSL, куда добавляются размеры.</param>
    /// <param name="points">Снятые точки по <c>ref</c>.</param>
    /// <param name="pointOrder">Порядок появления точек.</param>
    private static void CaptureDimensions(
        Feature sketchFeature,
        CadSketchDsl dsl,
        IDictionary<string, CadSketchPoint> points,
        IList<string> pointOrder)
    {
      // ISketch.GetDimensions отсутствует в PIA 32.x — размеры перебираются
      // через Feature.GetFirstDisplayDimension / GetNextDisplayDimension
      // (как в VelumTemplateParameterSyncHelper.ReadSketchDimensions).
      // Примечание: в PIA 32.x эти методы возвращают object — требуется приведение.
      DisplayDimension dispDim = null;
      try
      {
        dispDim = sketchFeature.GetFirstDisplayDimension() as DisplayDimension;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadSessionCapture: GetFirstDisplayDimension — " + ex.Message);
        return;
      }

      int dimOrdinal = 0;
      while (dispDim != null)
      {
        Dimension dim = null;
        try
        {
          dim = dispDim.GetDimension() as Dimension;
        }
        catch (Exception ex)
        {
          // E196(а): пропуск без лога недопустим (случай 137).
          Logger.Warning("CadSessionCapture: размер #" + (dimOrdinal + 1).ToString(CultureInfo.InvariantCulture)
              + " пропущен: GetDimension — " + ex.Message);

          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        if (dim == null)
        {
          // E196(а): пропуск без лога недопустим (случай 137).
          Logger.Warning("CadSessionCapture: размер #" + (dimOrdinal + 1).ToString(CultureInfo.InvariantCulture)
              + " пропущен: GetDimension вернул null");

          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        // Линейные размеры: swDimensionParamTypeDoubleLinear = 0. Угловые
        // (swDimensionParamTypeDoubleAngular = 1) поддерживаются с случая 145
        // (вид angle, значение в градусах). Целочисленные (2) — вне MVP контракта (§3.3).
        int dimType;
        try
        {
          dimType = dim.GetType();
        }
        catch (Exception ex)
        {
          // E196(а): пропуск без лога недопустим (случай 137).
          Logger.Warning("CadSessionCapture: размер #" + (dimOrdinal + 1).ToString(CultureInfo.InvariantCulture)
              + " пропущен: GetType — " + ex.Message);

          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        bool isAngular = dimType == VelumTemplateUnitsRules.SwDimensionParamTypeDoubleAngular;
        if (dimType != VelumTemplateUnitsRules.SwDimensionParamTypeDoubleLinear && !isAngular)
        {
          // E196(а): пропуск без лога недопустим — линейные размеры в логе сессии
          // и без того теряются, а тип (0 — линейный, 1 — угловой, 2 — целочисленный)
          // определяет, доходят ли размеры до съёма вообще (случай 137).
          Logger.Warning("CadSessionCapture: размер #" + (dimOrdinal + 1).ToString(CultureInfo.InvariantCulture)
              + " пропущен: тип " + dimType.ToString(CultureInfo.InvariantCulture)
              + " (ожидается линейный " + VelumTemplateUnitsRules.SwDimensionParamTypeDoubleLinear
              + " или угловой " + VelumTemplateUnitsRules.SwDimensionParamTypeDoubleAngular + ")");

          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        double valueMm;
        try
        {
          // IDimension.SystemValue — в метрах (линейные) или радианах (угловые).
          // Угловой размер хранится в DSL в градусах (случай 145).
          valueMm = isAngular
              ? CadReplayGeometryRules.RadiansToDegrees(dim.SystemValue)
              : dim.SystemValue * 1000d;
        }
        catch (Exception ex)
        {
          // E196(а): пропуск без лога недопустим (случай 137).
          Logger.Warning("CadSessionCapture: размер #" + (dimOrdinal + 1).ToString(CultureInfo.InvariantCulture)
              + " пропущен: SystemValue — " + ex.Message);

          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        if (double.IsNaN(valueMm) || double.IsInfinity(valueMm))
        {
          // E196(а): пропуск без лога недопустим (случай 137).
          Logger.Warning("CadSessionCapture: размер #" + (dimOrdinal + 1).ToString(CultureInfo.InvariantCulture)
              + " пропущен: некорректное значение SystemValue");

          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        // Определяем вид размера через IAnnotation.GetAttachedEntities3
        // (Dimension.GetLinkedEntities2 отсутствует в PIA 32.x).
        string kind = string.Empty;
        var lengthTarget = string.Empty;
        var distanceTargets = new List<string>();

        object[] attachedEntities = null;
        try
        {
          // GetAnnotation() возвращает object в PIA 32.x — требуется приведение.
          Annotation ann = dispDim.GetAnnotation() as Annotation;
          attachedEntities = ann.GetAttachedEntities3() as object[];
        }
        catch (Exception ex)
        {
          // E196(а): пропуск без лога недопустим (случай 137).
          Logger.Warning("CadSessionCapture: размер #" + (dimOrdinal + 1).ToString(CultureInfo.InvariantCulture)
              + " пропущен: GetAttachedEntities3 — " + ex.Message);

          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        // Вид размера распознаётся чистым правилом CadReplayGeometryRules.TryResolveDimensionKind
        // (общим с регресс-тестом): связанные сущности переводятся в «вид + цель» без COM.
        //
        // ВАЖНО (случай 137, уточнение): attached-сущности приходят как __ComObject —
        // приведение `entity as SketchPoint`/`as SketchArc` к интерфейсам PIA даёт null
        // (RCW не кастуется, класс случая 73). Поэтому тип и координаты читаются через
        // GetTypeName2/GetCoords (COM late-bound), а не через каст к PIA-типу.
        var attachedKinds = new List<int>();
        var attachedPoints = new List<double[]>();
        if (attachedEntities != null)
        {
          foreach (object entity in attachedEntities)
          {
            int entityKind;
            double[] coords;
            if (TryReadAttachedEntity(entity, out entityKind, out coords))
            {
              attachedKinds.Add(entityKind);
              attachedPoints.Add(coords);
            }
            else
            {
              attachedKinds.Add(CadReplayGeometryRules.AttachedUnknownKind);
              attachedPoints.Add(null);
            }
          }
        }

        string targetRef;
        IList<string> targetRefs;
        if (isAngular)
        {
          // Угловой размер (случай 145): две связанные линии — вид angle, цели —
          // ref двух отрезков (TryResolveAngleDimensionKind). TryResolveDimensionKind
          // для пары линий вернул бы line_distance — угловой вид определяется типом
          // размера, а не геометрией.
          if (CadReplayGeometryRules.TryResolveAngleDimensionKind(
                  dsl.Segments, attachedKinds, attachedPoints, points, out targetRefs))
          {
            kind = CadReplayGeometryRules.AngleDimensionKind;
            distanceTargets.Clear();
            distanceTargets.AddRange(targetRefs);
          }
        }
        else if (CadReplayGeometryRules.TryResolveDimensionKind(
                points, dsl.Segments, attachedKinds, attachedPoints,
                out kind, out targetRef, out targetRefs))
        {
          if (string.Equals(kind, CadReplayGeometryRules.LengthDimensionKind, StringComparison.Ordinal)
              || string.Equals(kind, CadReplayGeometryRules.RadiusDimensionKind, StringComparison.Ordinal))
            lengthTarget = targetRef;
          else
          {
            distanceTargets.Clear();
            distanceTargets.AddRange(targetRefs);
          }

          // Случай 148/149: диаметральный размер окружности — SolidWorks отдаёт attached =
          // SketchArc и SystemValue = диаметр (а не радиус). Вид определяется по типу
          // размера SolidWorks (IDisplayDimension.Type2: 6 — диаметральный, 5 — радиальный);
          // фолбэк по значению (value ≈ 2 × radius) — только если тип недоступен.
          if (string.Equals(kind, CadReplayGeometryRules.RadiusDimensionKind, StringComparison.Ordinal))
          {
            int displayTypeCode = 0;
            try
            {
              var display = dispDim as IDisplayDimension;
              if (display != null)
                displayTypeCode = display.Type2;
            }
            catch
            {
              displayTypeCode = 0;
            }

            CadSketchSegment radialSegment = FindSegmentByRef(dsl.Segments, targetRef);
            kind = CadReplayGeometryRules.ResolveRadialDimensionKind(displayTypeCode, valueMm, radialSegment);
          }
        }

        if (string.IsNullOrEmpty(kind))
        {
          // E196(а): пропуск без лога недопустим — размер теряется молча, и в лог
          // сессии уходит "dimensions":[] при живых размерах в эскизе (случай 137).
          // Логируем тип и связанные сущности, чтобы причину можно было установить
          // по логу SolidWorks, не воспроизводя сценарий.
          Logger.Warning("CadSessionCapture: размер #" + (dimOrdinal + 1).ToString(CultureInfo.InvariantCulture)
              + " не распознан: type=" + dimType.ToString(CultureInfo.InvariantCulture)
              + ", value=" + valueMm.ToString("0.######", CultureInfo.InvariantCulture) + " мм, "
              + DescribeAttachedEntities(attachedEntities));

          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        var dimEntry = new CadSketchDimension
        {
          Ref = "dim" + (dimOrdinal + 1).ToString("D1", CultureInfo.InvariantCulture),
          Kind = kind,
          Expr = valueMm.ToString("0.######", CultureInfo.InvariantCulture)
        };

        if (string.Equals(kind, CadReplayGeometryRules.LengthDimensionKind, StringComparison.Ordinal)
            || string.Equals(kind, CadReplayGeometryRules.RadiusDimensionKind, StringComparison.Ordinal)
            || string.Equals(kind, CadReplayGeometryRules.DiameterDimensionKind, StringComparison.Ordinal))
          dimEntry.Target = lengthTarget;
        else
          dimEntry.Targets.AddRange(distanceTargets);

        dsl.Dimensions.Add(dimEntry);
        dimOrdinal++;

        dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
      }
    }

    /// <summary>
    /// Ищет <c>ref</c> точки DSL по координатам <c>SketchPoint</c>.
    /// </summary>
    /// <param name="point">Точка SolidWorks.</param>
    /// <param name="points">Уже снятые точки.</param>
    /// <param name="pointOrder">Порядок появления точек.</param>
    /// <returns><c>ref</c> точки или пустая строка.</returns>
    private static string FindPointRefByCoords(SketchPoint point,
        IDictionary<string, CadSketchPoint> points,
        IList<string> pointOrder)
    {
      const double ToleranceMm = 1e-3;
      double px;
      double py;
      try
      {
        px = point.X * 1000d;
        py = point.Y * 1000d;
      }
      catch
      {
        return string.Empty;
      }

      foreach (string reference in pointOrder)
      {
        CadSketchPoint p = points[reference];
        if (Math.Abs(p.X - px) <= ToleranceMm && Math.Abs(p.Y - py) <= ToleranceMm)
          return reference;
      }

      return string.Empty;
    }

    /// <summary>
    /// Читает тип и координаты связанной с размером сущности SolidWorks.
    /// </summary>
    /// <remarks>
    /// У сущностей эскиза (в отличие от <c>IFeature</c>) у <c>IDispatch</c> НЕТ члена
    /// <c>GetTypeName2</c> — вызов даёт <c>DISP_E_UNKNOWNNAME</c> (0x80020006, подтверждено
    /// живым логом, случай 138). Поэтому тип определяется структурно по доступным членам
    /// PIA: <c>GetCenterPoint2</c> — дуга, <c>X</c>/<c>Y</c> — точка; координаты читаются
    /// напрямую через PIA-свойства/методы (у attached-сущностей PIA-интерфейсы доступны —
    /// в том же файле <c>as SketchPoint</c>/<c>as SketchArc</c> для сегментов работает).
    /// </remarks>
    /// <param name="entity">Связанная сущность из <c>IAnnotation.GetAttachedEntities3</c>.</param>
    /// <param name="kind">Тип сущности (<see cref="CadReplayGeometryRules.AttachedPointKind"/> и т.п.).</param>
    /// <param name="coords">Координаты (мм): для точки — [x, y]; для дуги — [центрX, центрY];
    /// для отрезка — [startX, startY, endX, endY].</param>
    /// <returns><c>true</c>, если тип распознан и координаты прочитаны.</returns>
    private static bool TryReadAttachedEntity(object entity, out int kind, out double[] coords)
    {
      kind = CadReplayGeometryRules.AttachedUnknownKind;
      coords = null;
      if (entity == null)
        return false;

      // Дуга: есть GetCenterPoint2 (у ISketchArc; у точки и отрезка такого члена нет).
      var arc = entity as SketchArc;
      if (arc != null)
      {
        double centerX;
        double centerY;
        if (TryGetSketchPointMm(arc.GetCenterPoint2() as SketchPoint, out centerX, out centerY))
        {
          kind = CadReplayGeometryRules.AttachedArcKind;
          coords = new[] { centerX, centerY };
          return true;
        }
      }

      // Точка: PIA-свойства X/Y (у ISketchPoint; у дуги/отрезка их нет).
      var point = entity as SketchPoint;
      if (point != null)
      {
        double px;
        double py;
        if (TryGetSketchPointMm(point, out px, out py))
        {
          kind = CadReplayGeometryRules.AttachedPointKind;
          coords = new[] { px, py };
          return true;
        }
      }

      // Отрезок (случай 139): линейный размер, снятый по отрезку, приходит как два
      // связанных SketchSegment (не точки). Тип — по GetType() (swSketchSegments_e:
      // 0 — LINE, 1 — ARC, 2 — CUBIC, …); координаты — концы GetStartPoint2/GetEndPoint2.
      var segment = entity as SketchSegment;
      if (segment != null)
      {
        int segmentType;
        try
        {
          segmentType = segment.GetType();
        }
        catch
        {
          segmentType = -1;
        }

        if (segmentType == (int)swSketchSegments_e.swSketchLINE)
        {
          var line = segment as SketchLine;
          double startX;
          double startY;
          double endX;
          double endY;
          if (line != null
              && TryGetSketchPointMm(line.GetStartPoint2() as SketchPoint, out startX, out startY)
              && TryGetSketchPointMm(line.GetEndPoint2() as SketchPoint, out endX, out endY))
          {
            // Для правила важны концы отрезка: attachedPoints у отрезка — 4 значения
            // [startX, startY, endX, endY] (правило FindLineRefByEnds сопоставляет эти
            // концы с концами отрезков DSL — случай 140: линейный размер привязан к
            // отрезкам, а не к точкам).
            kind = CadReplayGeometryRules.AttachedLineKind;
            coords = new[] { startX, startY, endX, endY };
            return true;
          }
        }
      }

      // Кромка тела (случай 148): линейный размер, снятый с кромки пластины, приходит
      // как IEdge — к сущностям эскиза (точка/дуга/отрезок) не кастуется. Концы кромки
      // читаются через GetStartVertex()/GetEndVertex() → Vertex.GetPoint() (метры).
      var edge = entity as Edge;
      if (edge != null)
      {
        double[] edgeCoords;
        if (CadSolidEdgeReader.TryGetEdgeEndsMm(edge, out edgeCoords))
        {
          kind = CadReplayGeometryRules.AttachedEdgeKind;
          coords = edgeCoords;
          return true;
        }
      }

      // Прочие типы (окружность, …) — вне распознавания MVP: возвращаем тип
      // как неизвестный, чтобы правило не приняло их за точку/дугу/отрезок.
      return false;
    }

    /// <summary>
    /// Строит человекочитаемое описание связанных с размером сущностей для диагностики
    /// (<c>SketchPoint(10, 7)</c>, <c>SketchArc</c>, …) — по ним видно, почему размер
    /// не распознан как <c>length</c>/<c>distance</c> (случай 137).
    /// </summary>
    /// <remarks>
    /// Тип определяется структурно (как в <see cref="TryReadAttachedEntity"/>): у сущностей
    /// эскиза у <c>IDispatch</c> нет <c>GetTypeName2</c> (<c>DISP_E_UNKNOWNNAME</c>, случай 138),
    /// а <c>entity.GetType().Name</c> для RCW всегда <c>__ComObject</c> и диагностике не верит.
    /// </remarks>
    /// <param name="entities">Связанные сущности из <c>IAnnotation.GetAttachedEntities3</c>.</param>
    /// <returns>Строка вида <c>attached=SketchPoint(30, 0), SketchPoint(40, 10)</c>.</returns>
    private static string DescribeAttachedEntities(object[] entities)
    {
      if (entities == null || entities.Length == 0)
        return "attached=<нет>";

      var parts = new List<string>();
      foreach (object entity in entities)
      {
        if (entity == null)
        {
          parts.Add("<null>");
          continue;
        }

        var arc = entity as SketchArc;
        if (arc != null)
        {
          parts.Add("SketchArc");
          continue;
        }

        var point = entity as SketchPoint;
        if (point != null)
        {
          double px;
          double py;
          if (TryGetSketchPointMm(point, out px, out py))
            parts.Add("SketchPoint(" + px.ToString("0.###", CultureInfo.InvariantCulture)
                + ", " + py.ToString("0.###", CultureInfo.InvariantCulture) + ")");
          else
            parts.Add("SketchPoint(?)");

          continue;
        }

        var segment = entity as SketchSegment;
        if (segment != null)
        {
          int segmentType;
          try
          {
            segmentType = segment.GetType();
          }
          catch
          {
            segmentType = -1;
          }

          string typeName = segmentType == (int)swSketchSegments_e.swSketchLINE
              ? "LINE"
              : segmentType == (int)swSketchSegments_e.swSketchARC ? "ARC"
              : segmentType.ToString(CultureInfo.InvariantCulture);

          var line = segment as SketchLine;
          double startX;
          double startY;
          double endX;
          double endY;
          if (segmentType == (int)swSketchSegments_e.swSketchLINE
              && line != null
              && TryGetSketchPointMm(line.GetStartPoint2() as SketchPoint, out startX, out startY)
              && TryGetSketchPointMm(line.GetEndPoint2() as SketchPoint, out endX, out endY))
          {
            parts.Add("SketchLine(" + startX.ToString("0.###", CultureInfo.InvariantCulture)
                + ", " + startY.ToString("0.###", CultureInfo.InvariantCulture) + ") -> "
                + endX.ToString("0.###", CultureInfo.InvariantCulture) + ", "
                + endY.ToString("0.###", CultureInfo.InvariantCulture) + ")");
            continue;
          }

          parts.Add("SketchSegment(" + typeName + ")");
          continue;
        }

        // Кромка тела (случай 148): attached-сущность, не кастующаяся к эскизу,
        // — <c>IEdge</c>; печатаем её концы в мм, иначе в логе только <c>__ComObject</c>.
        var edge = entity as Edge;
        if (edge != null)
        {
          double[] edgeCoords;
          if (CadSolidEdgeReader.TryGetEdgeEndsMm(edge, out edgeCoords))
          {
            parts.Add("Edge(" + edgeCoords[0].ToString("0.###", CultureInfo.InvariantCulture)
                + ", " + edgeCoords[1].ToString("0.###", CultureInfo.InvariantCulture)
                + ", " + edgeCoords[2].ToString("0.###", CultureInfo.InvariantCulture) + ") -> ("
                + edgeCoords[3].ToString("0.###", CultureInfo.InvariantCulture)
                + ", " + edgeCoords[4].ToString("0.###", CultureInfo.InvariantCulture)
                + ", " + edgeCoords[5].ToString("0.###", CultureInfo.InvariantCulture) + ")");
          }
          else
            parts.Add("Edge(?)");

          continue;
        }

        parts.Add(entity.GetType().Name);
      }

      return "attached=" + string.Join(", ", parts.ToArray());
    }

    /// <summary>
    /// Проверяет, совпадает ли N-й связанный с размером объект с точкой DSL по <c>ref</c>.
    /// </summary>
    private static bool AreSketchPointsEqual(
        object[] linkedEntities,
        int index,
        string refName,
        IDictionary<string, CadSketchPoint> points)
    {
      if (linkedEntities == null || index < 0 || index >= linkedEntities.Length)
        return false;

      if (string.IsNullOrEmpty(refName) || !points.ContainsKey(refName))
        return false;

      var sketchPoint = linkedEntities[index] as SketchPoint;
      if (sketchPoint == null)
        return false;

      double px;
      double py;
      try
      {
        px = sketchPoint.X * 1000d;
        py = sketchPoint.Y * 1000d;
      }
      catch
      {
        return false;
      }

      CadSketchPoint target = points[refName];
      const double ToleranceMm = 1e-3;
      return Math.Abs(target.X - px) <= ToleranceMm && Math.Abs(target.Y - py) <= ToleranceMm;
    }

    /// <summary>
    /// Снимает ограничения «горизонталь/вертикаль» по координатам концов отрезков:
    /// строго горизонтальный/вертикальный отрезок при съёме считается связанным
    /// ограничением того же вида (в DSL оно затем проставляется реплеем).
    /// </summary>
    /// <param name="lineRefs">Пары «отрезок SolidWorks → его <c>ref</c> в DSL».</param>
    /// <param name="dsl">DSL, куда добавляются ограничения.</param>
    /// <remarks>
    /// Ссылка берётся из пары, а не по индексу сегмента SolidWorks: в DSL попадают
    /// не все сегменты (вспомогательная геометрия отфильтрована, дуги и окружности
    /// лежат в общем списке <c>Segments</c>), и индексы перечней расходятся.
    /// </remarks>
    private static void CaptureConstraints(
        IList<KeyValuePair<SketchSegment, string>> lineRefs,
        CadSketchDsl dsl)
    {
      var horizontal = new CadSketchConstraint { Kind = "horizontal" };
      var vertical = new CadSketchConstraint { Kind = "vertical" };

      foreach (KeyValuePair<SketchSegment, string> pair in lineRefs)
      {
        if (IsSegmentHorizontal(pair.Key))
          horizontal.Entities.Add(pair.Value);
        else if (IsSegmentVertical(pair.Key))
          vertical.Entities.Add(pair.Value);
      }

      if (horizontal.Entities.Count > 0)
        dsl.Constraints.Add(horizontal);

      if (vertical.Entities.Count > 0)
        dsl.Constraints.Add(vertical);
    }

    /// <summary>
    /// Снимает ограничение «равенство» (равные радиусы дуг — «Симметричные» в UI
    /// SolidWorks) через <c>ISketch.GetRelationManager</c> / <c>ISketchRelationManager.GetRelations</c>:
    /// перебираются relation'ы типа <c>Equal</c> (<c>swSketchFullyDefineRelationType_e.Equal = 1</c>)
    /// и для каждой группы дуг записывается ограничение <c>equal</c> с Entities = дуги (случай 139).
    /// </summary>
    /// <param name="sketch">Эскиз SolidWorks.</param>
    /// <param name="arcRefs">Пары «дуга SolidWorks → ref в DSL».</param>
    /// <param name="dsl">Снятый DSL (ограничения добавляются в <c>Constraints</c>).</param>
    private static void CaptureEqualArcRelations(
        Sketch sketch,
        IList<KeyValuePair<SketchSegment, string>> arcRefs,
        CadSketchDsl dsl)
    {
      if (arcRefs.Count < 2)
        return;

      SketchRelationManager relationManager;
      try
      {
        relationManager = sketch.RelationManager;
      }
      catch
      {
        return;
      }
      if (relationManager == null)
        return;

      object relations;
      try
      {
        relations = relationManager.GetRelations(0);
      }
      catch
      {
        return;
      }

      var list = relations as object[];
      if (list == null || list.Length == 0)
        return;

      // Словарь «COM-ссылка на дугу → ref DSL» (ReferenceEquals: RCW могут быть разными
      // объектами при разных вызовах, поэтому сравнение по значению ненадёжно — но
      // GetEntities возвращает те же RCW, что и GetSketchSegments, в пределах одного
      // вызова съёма; для надёжности сравним и по типу/координатам центра).
      foreach (object item in list)
      {
        var relation = item as SketchRelation;
        if (relation == null)
          continue;

        int relationType;
        try
        {
          relationType = relation.GetRelationType();
        }
        catch
        {
          continue;
        }

        // GetRelationType возвращает swConstraintType_e, а НЕ
        // swSketchFullyDefineRelationType_e (случай 143): Equal здесь —
        // swConstraintType_SAMELENGTH = 14 (сравнение с 1 давало ложные срабатывания).
        if (relationType != CadReplayGeometryRules.EqualRelationTypeCode)
          continue;

        object entities;
        try
        {
          entities = relation.GetEntities();
        }
        catch
        {
          continue;
        }

        var entityList = entities as object[];
        if (entityList == null || entityList.Length < 2)
          continue;

        var constraint = new CadSketchConstraint { Kind = "equal" };
        foreach (object entity in entityList)
        {
          var segment = entity as SketchSegment;
          if (segment == null)
            continue;

          // Случай 144: ReferenceEquals может не сработать (сущности из GetEntities()
          // — отдельные COM-объекты), FindSegmentRef дополняет сопоставление геометрией.
          string refName = FindSegmentRef(segment, new List<KeyValuePair<SketchSegment, string>>(), arcRefs);
          if (refName != null && !constraint.Entities.Contains(refName))
            constraint.Entities.Add(refName);
        }

        if (constraint.Entities.Count >= 2)
          dsl.Constraints.Add(constraint);
        else
          Logger.Warning("CadSessionCapture: relation equal не сопоставлен с дугами — пропущен");
      }
    }

    /// <summary>
    /// Снимает ограничения «касательность» и «средняя точка» через
    /// <c>ISketch.GetRelationManager</c> / <c>ISketchRelationManager.GetRelations</c>:
    /// перебираются relation'ы типа <c>Tangent</c> (<c>swConstraintType_TANGENT = 6</c>)
    /// и <c>Midpoint</c> (<c>swConstraintType_ATMIDDLE = 12</c>) и для каждой пары
    /// записывается ограничение <c>tangent</c>/<c>midpoint</c> с Entities = сущности
    /// relation'а (случай 141: сопряжения касательных скруглений углов и линия,
    /// привязанная к нулевой точке по центру линии, при съёме не снимались — эскиз
    /// реплея оставался недоопределённым).
    /// <para>
    /// ВАЖНО (случай 143): <c>GetRelationType</c> возвращает значение
    /// <c>swConstraintType_e</c>, а НЕ <c>swSketchFullyDefineRelationType_e</c> —
    /// сравнение с 8/256 давало пустой результат (Tangent/Midpoint никогда не
    /// снимались); теперь сравниваются коды 6/12.
    /// </para>
    /// </summary>
    /// <param name="sketch">Эскиз SolidWorks.</param>
    /// <param name="lineRefs">Пары «отрезок SolidWorks → ref в DSL».</param>
    /// <param name="arcRefs">Пары «дуга SolidWorks → ref в DSL».</param>
    /// <param name="dsl">Снятый DSL (ограничения добавляются в <c>Constraints</c>).</param>
    private static void CaptureSketchRelations(
        Sketch sketch,
        IList<KeyValuePair<SketchSegment, string>> lineRefs,
        IList<KeyValuePair<SketchSegment, string>> arcRefs,
        CadSketchDsl dsl)
    {
      SketchRelationManager relationManager;
      try
      {
        relationManager = sketch.RelationManager;
      }
      catch
      {
        return;
      }
      if (relationManager == null)
      {
        Logger.Warning("CadSessionCapture: RelationManager вернул null — relation'ы не сняты");
        return;
      }

      object relations;
      try
      {
        relations = relationManager.GetRelations(0);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadSessionCapture: GetRelations — " + ex.Message);
        return;
      }

      var list = relations as object[];
      Logger.Info("CadSessionCapture: relation'ов в эскизе — "
          + (list == null ? 0 : list.Length).ToString(CultureInfo.InvariantCulture));
      if (list == null || list.Length == 0)
        return;

      // Словарь «COM-ссылка на сущность → ref DSL»: relation'ы возвращают те же RCW,
      // что и перечни сегментов в пределах одного вызова съёма (ReferenceEquals),
      // но на всякий случай сравниваем и по типу/координатам центра дуги.
      foreach (object item in list)
      {
        var relation = item as SketchRelation;
        if (relation == null)
        {
          Logger.Warning("CadSessionCapture: relation — элемент не SketchRelation: "
              + (item == null ? "<null>" : item.GetType().Name));
          continue;
        }

        int relationType;
        try
        {
          relationType = relation.GetRelationType();
        }
        catch (Exception ex)
        {
          Logger.Warning("CadSessionCapture: GetRelationType — " + ex.Message);
          continue;
        }

        // Диагностика (случай 144): логируется КАЖДЫЙ relation — по коду типа видно,
        // в каком пространстве кодов их возвращает GetRelationType() (swConstraintType_e
        // vs swSketchFullyDefineRelationType_e).
        Logger.Info("CadSessionCapture: relation type=" + relationType.ToString(CultureInfo.InvariantCulture));

        // GetRelationType возвращает swConstraintType_e, а НЕ
        // swSketchFullyDefineRelationType_e (случай 143): Tangent здесь — 6
        // (swConstraintType_TANGENT), Midpoint — 12 (swConstraintType_ATMIDDLE),
        // Coincident — 9 (swConstraintType_COINCIDENT, случай 145).
        // Раньше сравнивали с 8/256 и relation'ы не снимались — слепая зона съёма.
        string kind;
        if (relationType == CadReplayGeometryRules.TangentRelationTypeCode)
          kind = "tangent";
        else if (relationType == CadReplayGeometryRules.MidpointRelationTypeCode)
          kind = "midpoint";
        else if (relationType == CadReplayGeometryRules.CoincidentRelationTypeCode)
          kind = "coincident";
        else
          continue;

        object entities;
        try
        {
          entities = relation.GetEntities();
        }
        catch (Exception ex)
        {
          Logger.Warning("CadSessionCapture: GetEntities (relation " + kind + ") — " + ex.Message);
          continue;
        }

        var entityList = entities as object[];
        Logger.Info("CadSessionCapture: relation " + kind + " type="
            + relationType.ToString(CultureInfo.InvariantCulture) + " "
            + DescribeAttachedEntities(entityList));
        if (entityList == null || entityList.Length < 2)
          continue;

        var constraint = new CadSketchConstraint { Kind = kind };

        if (string.Equals(kind, "coincident", StringComparison.Ordinal))
        {
          // Совпадение точки с началом координат (случай 145): обе сущности relation'а —
          // SketchPoint с координатами (0, 0) (origin и точка эскиза), поэтому общий
          // цикл ниже схлопнул бы их в один токен origin. Записываем пару [origin, ref
          // точки DSL у нуля]: при реплее она воспроизводится sgCOINCIDENT.
          int coincidentPointCount = 0;
          foreach (object entity in entityList)
          {
            if (entity as SketchPoint != null)
              coincidentPointCount++;
          }

          string originPointRef = FindDslPointAtOrigin(dsl.Points);
          if (coincidentPointCount >= 2 && !string.IsNullOrEmpty(originPointRef))
          {
            constraint.Entities.Add(CadReplayGeometryRules.OriginEntityToken);
            constraint.Entities.Add(originPointRef);
            dsl.Constraints.Add(constraint);
          }

          // Иные совпадения (точка-точка) в DSL уже выражены общими точками по ref —
          // пропускаем без предупреждения.
          continue;
        }

        foreach (object entity in entityList)
        {
          if (entity == null)
            continue;

          // Точка начала координат (случай 141: линия, привязанная к нулевой точке
          // по центру линии) — origin не является сегментом эскиза, поэтому в цели
          // записывается токен OriginEntityToken.
          var point = entity as SketchPoint;
          if (point != null)
          {
            double px;
            double py;
            if (TryGetSketchPointMm(point, out px, out py)
                && Math.Abs(px) <= CadReplayGeometryRules.OriginAnchorToleranceMm
                && Math.Abs(py) <= CadReplayGeometryRules.OriginAnchorToleranceMm)
            {
              if (!constraint.Entities.Contains(CadReplayGeometryRules.OriginEntityToken))
                constraint.Entities.Add(CadReplayGeometryRules.OriginEntityToken);
              continue;
            }
          }

          var segment = entity as SketchSegment;
          if (segment == null)
            continue;

          string refName = FindSegmentRef(segment, lineRefs, arcRefs);
          if (refName != null && !constraint.Entities.Contains(refName))
            constraint.Entities.Add(refName);
        }

        if (constraint.Entities.Count >= 2)
          dsl.Constraints.Add(constraint);
        else
          Logger.Warning("CadSessionCapture: relation " + kind + " не сопоставлен с сегментами эскиза — пропущен");
      }
    }

    /// <summary>
    /// Ищет <c>ref</c> точки DSL, которая находится в начале координат (в пределах
    /// <see cref="CadReplayGeometryRules.OriginAnchorToleranceMm"/>). Нужна для съёма
    /// relation'а <c>coincident</c> точки с origin (случай 145): в <c>GetEntities()</c>
    /// origin и точка эскиза приходят обе как <c>SketchPoint(0, 0)</c>, и различает их
    /// только наличие такой точки в DSL.
    /// </summary>
    /// <param name="points">Точки DSL.</param>
    /// <returns><c>ref</c> точки у нуля либо пустая строка.</returns>
    private static string FindDslPointAtOrigin(IList<CadSketchPoint> points)
    {
      if (points == null)
        return string.Empty;

      foreach (CadSketchPoint point in points)
      {
        if (point == null || string.IsNullOrEmpty(point.Ref))
          continue;

        if (Math.Abs(point.X) <= CadReplayGeometryRules.OriginAnchorToleranceMm
            && Math.Abs(point.Y) <= CadReplayGeometryRules.OriginAnchorToleranceMm)
          return point.Ref;
      }

      return string.Empty;
    }

    /// <summary>
    /// Ищет сегмент DSL по его <c>ref</c> (случай 148: уточнение вида радиального размера
    /// «диаметр/радиус» требует радиуса окружности-цели).
    /// </summary>
    /// <param name="segments">Сегменты DSL.</param>
    /// <param name="ref">Имя сегмента (<c>c1</c>, <c>a1</c>, …).</param>
    /// <returns>Сегмент либо <c>null</c>.</returns>
    private static CadSketchSegment FindSegmentByRef(IList<CadSketchSegment> segments, string @ref)
    {
      if (segments == null || string.IsNullOrEmpty(@ref))
        return null;

      foreach (CadSketchSegment segment in segments)
      {
        if (segment != null && string.Equals(segment.Ref, @ref, StringComparison.Ordinal))
          return segment;
      }

      return null;
    }

    /// <summary>
    /// Ищет <c>ref</c> сегмента DSL по COM-ссылке на сущность (сначала в <c>lineRefs</c>,
    /// затем в <c>arcRefs</c>): <c>ReferenceEquals</c> — основной способ, при его неудаче
    /// (случай 144: <c>GetEntities()</c> отдаёт сущности отдельными COM-объектами)
    /// сопоставление геометрическое — отрезок по координатам концов (в любом порядке),
    /// дуга по координатам центра.
    /// </summary>
    /// <param name="segment">Сущность из relation'а.</param>
    /// <param name="lineRefs">Пары «отрезок → ref».</param>
    /// <param name="arcRefs">Пары «дуга → ref».</param>
    /// <returns><c>ref</c> сегмента или <c>null</c>.</returns>
    private static string FindSegmentRef(
        SketchSegment segment,
        IList<KeyValuePair<SketchSegment, string>> lineRefs,
        IList<KeyValuePair<SketchSegment, string>> arcRefs)
    {
      foreach (KeyValuePair<SketchSegment, string> pair in lineRefs)
      {
        if (ReferenceEquals(pair.Key, segment))
          return pair.Value;
      }

      foreach (KeyValuePair<SketchSegment, string> pair in arcRefs)
      {
        if (ReferenceEquals(pair.Key, segment))
          return pair.Value;
      }

      double toleranceMm = CadReplayGeometryRules.DimensionAttachToleranceMm;

      var line = segment as SketchLine;
      if (line != null)
      {
        double sx;
        double sy;
        double ex;
        double ey;
        if (TryGetLineEndsMm(line, out sx, out sy, out ex, out ey))
        {
          foreach (KeyValuePair<SketchSegment, string> pair in lineRefs)
          {
            var candidate = pair.Key as SketchLine;
            double csx;
            double csy;
            double cex;
            double cey;
            if (candidate == null
                || !TryGetLineEndsMm(candidate, out csx, out csy, out cex, out cey))
              continue;

            bool direct = Math.Abs(sx - csx) <= toleranceMm && Math.Abs(sy - csy) <= toleranceMm
                && Math.Abs(ex - cex) <= toleranceMm && Math.Abs(ey - cey) <= toleranceMm;
            bool reversed = Math.Abs(sx - cex) <= toleranceMm && Math.Abs(sy - cey) <= toleranceMm
                && Math.Abs(ex - csx) <= toleranceMm && Math.Abs(ey - csy) <= toleranceMm;
            if (direct || reversed)
              return pair.Value;
          }
        }

        return null;
      }

      var arc = segment as SketchArc;
      if (arc != null)
      {
        double cx;
        double cy;
        if (TryGetSketchPointMm(arc.GetCenterPoint2() as SketchPoint, out cx, out cy))
        {
          foreach (KeyValuePair<SketchSegment, string> pair in arcRefs)
          {
            var candidate = pair.Key as SketchArc;
            double ccx;
            double ccy;
            if (candidate == null
                || !TryGetSketchPointMm(candidate.GetCenterPoint2() as SketchPoint, out ccx, out ccy))
              continue;

            if (Math.Abs(cx - ccx) <= toleranceMm && Math.Abs(cy - ccy) <= toleranceMm)
              return pair.Value;
          }
        }
      }

      return null;
    }

    /// <summary>
    /// Читает координаты концов отрезка эскиза в миллиметрах.
    /// </summary>
    /// <param name="line">Отрезок эскиза.</param>
    /// <param name="startX">X начала, мм.</param>
    /// <param name="startY">Y начала, мм.</param>
    /// <param name="endX">X конца, мм.</param>
    /// <param name="endY">Y конца, мм.</param>
    /// <returns><c>true</c>, если координаты прочитаны.</returns>
    private static bool TryGetLineEndsMm(
        SketchLine line,
        out double startX,
        out double startY,
        out double endX,
        out double endY)
    {
      startX = 0d;
      startY = 0d;
      endX = 0d;
      endY = 0d;
      if (line == null)
        return false;

      try
      {
        return TryGetSketchPointMm(line.GetStartPoint2() as SketchPoint, out startX, out startY)
            && TryGetSketchPointMm(line.GetEndPoint2() as SketchPoint, out endX, out endY);
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Добавляет точку в словарь и порядок появления, если её ещё нет (по <c>ref</c>).
    /// </summary>
    /// <param name="points">Точки по <c>ref</c>.</param>
    /// <param name="pointOrder">Порядок появления точек.</param>
    /// <param name="pointRef">Имя точки.</param>
    /// <param name="x">Координата X, мм.</param>
    /// <param name="y">Координата Y, мм.</param>
    private static void EnsurePoint(
        IDictionary<string, CadSketchPoint> points,
        IList<string> pointOrder,
        string pointRef,
        double x,
        double y)
    {
      if (points.ContainsKey(pointRef))
        return;

      points[pointRef] = new CadSketchPoint { Ref = pointRef, X = x, Y = y };
      pointOrder.Add(pointRef);
    }

    /// <summary>Проверяет, горизонтален ли отрезок (по координатам его концов).</summary>
    /// <param name="segment">Отрезок эскиза.</param>
    /// <returns><c>true</c>, если отрезок горизонтален.</returns>
    private static bool IsSegmentHorizontal(SketchSegment segment)
    {
      var line = segment as SketchLine;
      if (line == null)
        return false;

      double startX;
      double startY;
      double endX;
      double endY;
      if (!TryGetSketchPointMm(line.GetStartPoint2() as SketchPoint, out startX, out startY)
          || !TryGetSketchPointMm(line.GetEndPoint2() as SketchPoint, out endX, out endY))
        return false;

      return Math.Abs(endY - startY) <= CadReplayGeometryRules.DegenerateSegmentToleranceMeters * 1000d;
    }

    /// <summary>Проверяет, вертикален ли отрезок (по координатам его концов).</summary>
    /// <param name="segment">Отрезок эскиза.</param>
    /// <returns><c>true</c>, если отрезок вертикален.</returns>
    private static bool IsSegmentVertical(SketchSegment segment)
    {
      var line = segment as SketchLine;
      if (line == null)
        return false;

      double startX;
      double startY;
      double endX;
      double endY;
      if (!TryGetSketchPointMm(line.GetStartPoint2() as SketchPoint, out startX, out startY)
          || !TryGetSketchPointMm(line.GetEndPoint2() as SketchPoint, out endX, out endY))
        return false;

      return Math.Abs(endX - startX) <= CadReplayGeometryRules.DegenerateSegmentToleranceMeters * 1000d;
    }

    /// <summary>
    /// Имя опорной плоскости эскиза. Для эскиза на опорной плоскости (или если привязку
    /// прочитать не удалось) — <c>front</c> (как и раньше). Для эскиза, построенного на
    /// грани тела (случай 150: отверстие рисуется на верхней грани пластины, и при
    /// реплее эскиз на передней плоскости даёт точку и кромки не в одной плоскости),
    /// возвращается токен плоскости-грани <see cref="CadReplayGeometryRules.FacePlanePrefix"/>:
    /// нормаль плоскости и точка на ней.
    /// </summary>
    /// <param name="sketch">Эскиз.</param>
    /// <returns>Имя плоскости DSL либо токен плоскости-грани.</returns>
    private static string ResolveSketchPlane(Sketch sketch)
    {
      if (sketch == null)
        return "front";

      object reference = null;
      try
      {
        int entityType = 0;
        reference = sketch.GetReferenceEntity(ref entityType);
      }
      catch
      {
        reference = null;
      }

      var face = reference as Face2;
      if (face != null)
      {
        string token = TryReadFacePlaneToken(face);
        if (!string.IsNullOrEmpty(token))
          return token;
      }

      return "front";
    }

    /// <summary>
    /// Читает плоскость грани SolidWorks в токен <see cref="CadReplayGeometryRules.FacePlanePrefix"/>
    /// (случай 150): <c>ISurface.IsPlane</c> → <c>ISurface.PlaneParams</c> (нормаль и точка
    /// в метрах, переводятся в мм).
    /// </summary>
    /// <param name="face">Грань тела (<c>IFace2</c>).</param>
    /// <returns>Токен плоскости-грани либо <c>null</c>, если грань не плоская.</returns>
    private static string TryReadFacePlaneToken(Face2 face)
    {
      try
      {
        var surface = face.GetSurface() as Surface;
        if (surface == null || !surface.IsPlane())
          return null;

        var raw = surface.PlaneParams as double[];
        if (raw == null || raw.Length < 6)
          return null;

        var normal = new[] { raw[0], raw[1], raw[2] };
        var pointMm = new[] { raw[3] * 1000d, raw[4] * 1000d, raw[5] * 1000d };
        return CadReplayGeometryRules.FormatFacePlaneToken(normal, pointMm);
      }
      catch
      {
        return null;
      }
    }

    /// <summary>
    /// Возвращает имя точки DSL по координатам: если точка с такими координатами уже
    /// есть — переиспользуется её <c>ref</c> (совпадения в DSL неявные, через общий
    /// <c>ref</c>, §3.3), иначе создаётся новая (<c>p1</c>, <c>p2</c>, …).
    /// </summary>
    /// <param name="points">Уже снятые точки по <c>ref</c>.</param>
    /// <param name="order">Порядок появления точек.</param>
    /// <param name="x">X в миллиметрах.</param>
    /// <param name="y">Y в миллиметрах.</param>
    /// <param name="ordinal">Счётчик созданных точек.</param>
    /// <returns>Имя точки.</returns>
    private static string PointRef(
        IDictionary<string, CadSketchPoint> points,
        List<string> order,
        double x,
        double y,
        ref int ordinal)
    {
      const double ToleranceMm = 1e-6;

      foreach (string reference in order)
      {
        CadSketchPoint point = points[reference];
        if (Math.Abs(point.X - x) <= ToleranceMm && Math.Abs(point.Y - y) <= ToleranceMm)
          return reference;
      }

      string newRef = "p" + (ordinal + 1).ToString(CultureInfo.InvariantCulture);
      ordinal++;
      return newRef;
    }

    /// <summary>
    /// Координаты точки эскиза в миллиметрах системы координат эскиза.
    /// </summary>
    /// <param name="point">Точка SolidWorks.</param>
    /// <param name="x">X, мм.</param>
    /// <param name="y">Y, мм.</param>
    /// <returns><c>true</c>, если координаты прочитаны.</returns>
    private static bool TryGetSketchPointMm(SketchPoint point, out double x, out double y)
    {
      x = 0d;
      y = 0d;
      if (point == null)
        return false;

      try
      {
        // ISketchPoint.GetCoords в PIA 32.x возвращает Double (не массив) — см.
        // CadReplayGeometryRules/SketchPoint: get_X/get_Y/get_Z.
        x = point.X * 1000d;
        y = point.Y * 1000d;
        return true;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>Последняя фича-эскиз в дереве SolidWorks (<c>ProfileFeature</c>).</summary>
    /// <param name="doc">Документ детали.</param>
    /// <returns>Фича эскиза либо <c>null</c>.</returns>
    private static Feature FindLastSketchFeature(ModelDoc2 doc)
    {
      Feature last = null;
      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          string typeName = null;
          try
          {
            typeName = feature.GetTypeName2();
          }
          catch
          {
            typeName = null;
          }

          if (string.Equals(
                  typeName,
                  CadReplayGeometryRules.SketchTypeName,
                  StringComparison.OrdinalIgnoreCase))
            last = feature;

          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch (Exception ex)
      {
        Logger.Warning("CadSessionCapture: обход дерева фич — " + ex.Message);
      }

      return last;
    }

    /// <summary>
    /// Отпечаток геометрии детали: масса и объём из <c>GetMassProperties2</c>,
    /// габариты — из <c>GetPartBox</c> (как в <c>CadReplayEngine</c>).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="fingerprint">Отпечаток (при успехе).</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если отпечаток снят.</returns>
    private static bool TryCaptureFingerprint(ModelDoc2 doc, out CadFingerprint fingerprint, out string error)
    {
      fingerprint = null;
      error = null;

      int status = 0;
      double[] properties = null;
      try
      {
        properties = doc.GetMassProperties2(ref status) as double[];
      }
      catch (Exception ex)
      {
        error = "отпечаток: GetMassProperties2 — " + ex.Message;
        return false;
      }

      if (properties == null || properties.Length < 6)
      {
        error = "отпечаток: GetMassProperties2 не вернул свойства (status=" + status + ")";
        return false;
      }

      var part = doc as PartDoc;
      if (part == null)
      {
        error = "отпечаток: документ не является деталью";
        return false;
      }

      double[] box = null;
      try
      {
        box = part.GetPartBox(true) as double[];
      }
      catch (Exception ex)
      {
        error = "отпечаток: GetPartBox — " + ex.Message;
        return false;
      }

      if (box == null || box.Length < 6)
      {
        error = "отпечаток: GetPartBox не вернул габариты";
        return false;
      }

      fingerprint = new CadFingerprint
      {
        Mass = properties[5],
        Volume = properties[3],
        BboxX = box[3] - box[0],
        BboxY = box[4] - box[1],
        BboxZ = box[5] - box[2],
        Raw = CadFingerprintRules.Format(properties[5], properties[3], box[3] - box[0], box[4] - box[1], box[5] - box[2])
      };

      return true;
    }

    /// <summary>Активная деталь SolidWorks (если активен не часть — <c>null</c>).</summary>
    /// <returns>Документ детали либо <c>null</c>.</returns>
    private ModelDoc2 TryGetActivePartDoc()
    {
      try
      {
        ModelDoc2 doc = _sw == null ? null : _sw.IActiveDoc2 as ModelDoc2;
        if (doc == null)
          return null;

        if (doc.GetType() != (int)swDocumentTypes_e.swDocPART)
          return null;

        return doc;
      }
      catch (Exception ex)
      {
        AddError("активный документ: " + ex.Message);
        return null;
      }
    }

    /// <summary>Версия SolidWorks для заголовка сессии.</summary>
    /// <returns>Строка версии либо пустая строка.</returns>
    private string ResolveSwVersion()
    {
      try
      {
        return _sw == null ? string.Empty : _sw.RevisionNumber() ?? string.Empty;
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>Навешивает подписки на события детали.</summary>
    /// <param name="doc">Документ детали.</param>
    private void HookPart(ModelDoc2 doc)
    {
      UnhookPart();

      _doc = doc;
      _part = doc as PartDoc;
      if (_part == null)
        return;

      _regen = OnPartRegenPostNotify2;
      _part.RegenPostNotify2 += _regen;

      _modify = OnPartModifyNotify;
      _part.ModifyNotify += _modify;

      _savePost = OnPartFileSavePostNotify;
      _part.FileSavePostNotify += _savePost;
    }

    /// <summary>Снимает подписки с события детали.</summary>
    private void UnhookPart()
    {
      if (_part == null)
        return;

      try
      {
        if (_regen != null)
          _part.RegenPostNotify2 -= _regen;
        if (_modify != null)
          _part.ModifyNotify -= _modify;
        if (_savePost != null)
          _part.FileSavePostNotify -= _savePost;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadSessionCapture: снятие подписок — " + ex.Message);
      }

      _regen = null;
      _modify = null;
      _savePost = null;
      _part = null;
    }

    /// <summary>Событие <c>RegenPostNotify2</c>: документ перестроен — нужен съём.</summary>
    /// <param name="regeneratingObject">Объект перестройки.</param>
    /// <returns>Код возврата SolidWorks.</returns>
    private int OnPartRegenPostNotify2(object regeneratingObject)
    {
      MarkCapturePending();
      return 0;
    }

    /// <summary>Событие <c>ModifyNotify</c>: правка геометрии — нужен съём.</summary>
    /// <returns>Код возврата SolidWorks.</returns>
    private int OnPartModifyNotify()
    {
      MarkCapturePending();
      return 0;
    }

    /// <summary>Событие <c>FileSavePostNotify</c>: документ сохранён — нужен съём.</summary>
    /// <param name="saveType">Тип сохранения.</param>
    /// <param name="fileName">Имя сохранённого файла.</param>
    /// <returns>Код возврата SolidWorks.</returns>
    private int OnPartFileSavePostNotify(int saveType, string fileName)
    {
      MarkCapturePending();
      return 0;
    }

    /// <summary>
    /// Ставит флаг съёма. События приходят из потока SolidWorks, а COM-деталь в этом
    /// потоке читать нельзя — обработчик только поднимает флаг, съём выполняется
    /// на такте UI-потока (<see cref="TickOnUiThread"/>).
    /// </summary>
    private void MarkCapturePending()
    {
      Interlocked.Exchange(ref _capturePending, 1);
    }

    /// <summary>Добавляет ошибку съёма (не более 20 за сессию).</summary>
    /// <param name="message">Текст ошибки.</param>
    private void AddError(string message)
    {
      if (_errors.Count >= 20)
        return;

      _errors.Add(message);
      Logger.Warning("CadSessionCapture: " + message);
    }
  }
}
