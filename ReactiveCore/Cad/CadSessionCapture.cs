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

    /// <summary>Документ, на который навешаны подписки.</summary>
    private PartDoc _part;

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
      ModelDoc2 doc = TryGetActivePartDoc();
      if (doc == null)
      {
        AddError("активный документ — не деталь");
        return false;
      }

      string template = string.Empty;
      try
      {
        template = doc.GetPathName() ?? string.Empty;
      }
      catch
      {
        template = string.Empty;
      }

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
      Interlocked.Exchange(ref _capturePending, 0);
    }

    /// <summary>
    /// Такт съёма: если событие SolidWorks изменило документ с прошлого такта —
    /// снимает DSL последнего эскиза и отпечаток геометрии, пишет запись <c>op</c> в лог.
    /// </summary>
    /// <returns>Число записанных за такт операций.</returns>
    internal int TickOnUiThread()
    {
      if (_writer == null)
        return 0;

      if (Volatile.Read(ref _capturePending) == 0)
        return 0;

      ModelDoc2 doc = TryGetActivePartDoc();
      if (doc == null)
        return 0;

      int written = 0;
      try
      {
        written = CaptureDocument(doc);
      }
      catch (Exception ex)
      {
        AddError("съём документа: " + ex.Message);
      }
      finally
      {
        Interlocked.Exchange(ref _capturePending, 0);
      }

      _operationsWritten += written;
      return written;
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
        if (!TryCaptureExtrudeFeature(next, out isCut, out depthExpr))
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
    /// <param name="isCut">Признак выреза (<c>Cut-Extrude</c>).</param>
    /// <param name="depthExpr">Глубина в мм (инвариантная строка).</param>
    /// <returns><c>true</c>, если фича — выдавливание/вырез и параметры прочитаны.</returns>
    private static bool TryCaptureExtrudeFeature(Feature feature, out bool isCut, out string depthExpr)
    {
      isCut = false;
      depthExpr = string.Empty;

      string typeName;
      try
      {
        typeName = feature.GetTypeName() ?? string.Empty;
      }
      catch
      {
        return false;
      }

      isCut = string.Equals(typeName, CadReplayGeometryRules.CutExtrudeTypeName, StringComparison.OrdinalIgnoreCase);
      if (!isCut && !string.Equals(typeName, CadReplayGeometryRules.BossExtrudeTypeName, StringComparison.OrdinalIgnoreCase))
        return false;

      IExtrudeFeatureData data = null;
      try
      {
        data = feature.GetDefinition() as IExtrudeFeatureData;
      }
      catch
      {
        return false;
      }

      if (data == null)
        return false;

      double depthMeters;
      try
      {
        depthMeters = data.GetDepth(true);
      }
      catch
      {
        return false;
      }

      if (double.IsNaN(depthMeters) || double.IsInfinity(depthMeters) || depthMeters <= 0d)
        return false;

      depthExpr = (depthMeters * 1000d).ToString("0.######", CultureInfo.InvariantCulture);
      return true;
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
      int segmentOrdinal = 0;

      foreach (object item in segments)
      {
        var segment = item as SketchSegment;
        if (segment == null)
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

        // MVP контракта (§3.3) — только отрезки: дуги/сплайны в лог не пишутся,
        // иначе реплей не сможет их воспроизвести и сессия станет нечитаемой.
        if (kind != (int)swSketchSegments_e.swSketchLINE)
          continue;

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
        if (!points.ContainsKey(startRef))
        {
          points[startRef] = new CadSketchPoint { Ref = startRef, X = startX, Y = startY };
          pointOrder.Add(startRef);
        }

        if (!points.ContainsKey(endRef))
        {
          points[endRef] = new CadSketchPoint { Ref = endRef, X = endX, Y = endY };
          pointOrder.Add(endRef);
        }

        built.Segments.Add(new CadSketchSegment
        {
          Ref = "l" + (segmentOrdinal + 1).ToString("D1", CultureInfo.InvariantCulture),
          Kind = CadSegmentKind.Line,
          Start = startRef,
          End = endRef
        });
        segmentOrdinal++;
      }

      if (built.Segments.Count == 0)
      {
        error = "эскиз: ни одного отрезка (вне MVP)";
        return false;
      }

      // Точки переносятся в DSL после сегментов: их ref уже разложены по сегментам,
      // а порядок списка обязан совпадать с порядком появления (p1, p2, …).
      foreach (string reference in pointOrder)
        built.Points.Add(points[reference]);

      CaptureConstraints(segments, built);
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
        catch
        {
          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        if (dim == null)
        {
          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        // Линейные размеры: swDimensionParamTypeDoubleLinear = 0.
        // Угловые (1) и целочисленные (2) — вне MVP контракта (§3.3).
        int dimType;
        try
        {
          dimType = dim.GetType();
        }
        catch
        {
          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        if (dimType != VelumTemplateUnitsRules.SwDimensionParamTypeDoubleLinear)
        {
          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        double valueMm;
        try
        {
          // IDimension.SystemValue — в метрах (системные единицы SolidWorks).
          valueMm = dim.SystemValue * 1000d;
        }
        catch
        {
          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        if (double.IsNaN(valueMm) || double.IsInfinity(valueMm))
        {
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
        catch
        {
          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        if (attachedEntities != null && attachedEntities.Length == 2)
        {
          // Проверяем: оба конца — это SketchPoint? → distance.
          // Иначе — ищем совпадение с отрезком → length.
          var p1 = attachedEntities[0] as SketchPoint;
          var p2 = attachedEntities[1] as SketchPoint;

          if (p1 != null && p2 != null)
          {
            string ref1 = FindPointRefByCoords(p1, points, pointOrder);
            string ref2 = FindPointRefByCoords(p2, points, pointOrder);
            if (!string.IsNullOrEmpty(ref1) && !string.IsNullOrEmpty(ref2))
            {
              kind = CadReplayGeometryRules.DistanceDimensionKind;
              distanceTargets.Add(ref1);
              distanceTargets.Add(ref2);
            }
          }
        }

        if (string.IsNullOrEmpty(kind))
        {
          // Проверяем совпадение с сегментами: если оба конца размеров
          // совпадают с start/end (или end/start) одного сегмента — это length.
          foreach (CadSketchSegment seg in dsl.Segments)
          {
            if (seg.Start == seg.End)
              continue;

            bool matchesDirect = AreSketchPointsEqual(attachedEntities, 0, seg.Start, points)
                && AreSketchPointsEqual(attachedEntities, 1, seg.End, points);
            bool matchesReverse = AreSketchPointsEqual(attachedEntities, 0, seg.End, points)
                && AreSketchPointsEqual(attachedEntities, 1, seg.Start, points);

            if (matchesDirect || matchesReverse)
            {
              kind = CadReplayGeometryRules.LengthDimensionKind;
              lengthTarget = seg.Ref;
              break;
            }
          }
        }

        if (string.IsNullOrEmpty(kind))
        {
          dispDim = sketchFeature.GetNextDisplayDimension(dispDim) as DisplayDimension;
          continue;
        }

        var dimEntry = new CadSketchDimension
        {
          Ref = "dim" + (dimOrdinal + 1).ToString("D1", CultureInfo.InvariantCulture),
          Kind = kind,
          Expr = valueMm.ToString("0.######", CultureInfo.InvariantCulture)
        };

        if (string.Equals(kind, CadReplayGeometryRules.LengthDimensionKind, StringComparison.Ordinal))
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
    /// <param name="segments">Сегменты эскиза SolidWorks (полный перечень, включая не-MVP).</param>
    /// <param name="dsl">DSL, куда добавляются ограничения.</param>
    /// <remarks>
    /// Индексация по списку <c>Segments</c> DSL, а не по индексу сегмента SolidWorks:
    /// в DSL попадают только отрезки, и индексы перечней при наличии дуг расходятся.
    /// </remarks>
    private static void CaptureConstraints(object[] segments, CadSketchDsl dsl)
    {
      var horizontal = new CadSketchConstraint { Kind = "horizontal" };
      var vertical = new CadSketchConstraint { Kind = "vertical" };

      int segmentIndex = 0;
      foreach (object item in segments)
      {
        var segment = item as SketchSegment;
        if (segment == null)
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

        if (kind != (int)swSketchSegments_e.swSketchLINE)
          continue;

        if (segmentIndex < dsl.Segments.Count)
        {
          string segmentRef = dsl.Segments[segmentIndex].Ref;
          if (IsSegmentHorizontal(segment))
            horizontal.Entities.Add(segmentRef);
          else if (IsSegmentVertical(segment))
            vertical.Entities.Add(segmentRef);
        }

        segmentIndex++;
      }

      if (horizontal.Entities.Count > 0)
        dsl.Constraints.Add(horizontal);

      if (vertical.Entities.Count > 0)
        dsl.Constraints.Add(vertical);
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
    /// Имя опорной плоскости эскиза. Точная привязка к именованной опорной плоскости
    /// требует выбора сущности, что в логгере недопустимо (он не должен менять
    /// выделение оператора), поэтому для MVP эскиз сессии считается снятым на
    /// <c>front</c> — так же, как строится сессия приёмки (§7 ТЗ).
    /// </summary>
    /// <param name="sketch">Эскиз.</param>
    /// <returns>Имя плоскости DSL.</returns>
    private static string ResolveSketchPlane(Sketch sketch)
    {
      return "front";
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
