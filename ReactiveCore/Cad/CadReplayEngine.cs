using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.SolidHomeostasis;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// COM-обвязка реплея Cad-сессии (§4 ТЗ <c>velum_tz_cadops_replay.md</c>): создаёт
  /// деталь из шаблона, воспроизводит шаги плана через SolidWorks API и сравнивает
  /// отпечаток геометрии с <c>fingerprint_after</c> лога.
  /// </summary>
  /// <remarks>
  /// Все сигнатуры и значения перечислений сверены рефлексией по PIA
  /// <c>Xarial.XCad.SolidWorks 0.8.1</c> (см. §8.5–8.6 ТЗ), а не по памяти.
  /// Вызов COM обязан идти в UI-потоке SolidWorks — для этого есть
  /// <see cref="ReplayOnUiThread"/>.
  /// </remarks>
  internal sealed class CadReplayEngine
  {
    /// <summary>COM-объект SolidWorks.</summary>
    private readonly SldWorks _sw;

    /// <summary>Полный путь к шаблону детали (<c>*.prtdot</c>).</summary>
    private readonly string _templatePath;

    /// <summary>Полный путь к логу исходов <c>replay_results.jsonl</c>.</summary>
    private readonly string _resultsLogPath;

    /// <summary>
    /// Документ цепочки: живёт между звеньями слайс-реплея (ТЗ CadOps R10) — состояние
    /// звена N сохраняется для звена N+1. Закрывается вызывающим через <see cref="CloseChainDocument"/>.
    /// </summary>
    private ModelDoc2 _chainDocument;

    /// <summary>
    /// Идентификатор сессии реплея. Используется для заголовка документа-реплея
    /// (<see cref="CadReplayDocumentMarker"/>), по которому хост записи отличает собственные
    /// реплеи агента от сессий оператора (ТЗ CadOps R14).
    /// </summary>
    internal string SessionId { get; set; }

    /// <summary>
    /// Создаёт движок реплея.
    /// </summary>
    /// <param name="sw">COM-объект SolidWorks.</param>
    /// <param name="templatePath">Полный путь к шаблону детали.</param>
    /// <param name="resultsLogPath">Полный путь к логу исходов реплеев.</param>
    internal CadReplayEngine(SldWorks sw, string templatePath, string resultsLogPath)
    {
      _sw = sw;
      _templatePath = templatePath;
      _resultsLogPath = resultsLogPath;
    }

    /// <summary>
    /// Выполняет реплей в UI-потоке SolidWorks (маршалинг через
    /// <see cref="VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread"/>).
    /// </summary>
    /// <param name="sw">COM-объект SolidWorks.</param>
    /// <param name="templatePath">Полный путь к шаблону детали.</param>
    /// <param name="resultsLogPath">Полный путь к логу исходов реплеев.</param>
    /// <param name="parsed">Разобранный лог сессии.</param>
    /// <returns>Результат реплея (запись в лог исходов выполняется движком).</returns>
    internal static CadReplayOutcome ReplayOnUiThread(
        SldWorks sw,
        string templatePath,
        string resultsLogPath,
        CadParseResult parsed)
    {
      CadReplayOutcome outcome = null;
      var engine = new CadReplayEngine(sw, templatePath, resultsLogPath);
      VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread(() =>
      {
        outcome = engine.Replay(parsed);
      });

      if (outcome == null)
      {
        outcome = new CadReplayOutcome
        {
          SessionId = parsed != null && parsed.Header != null ? parsed.Header.SessionId : string.Empty,
          Verdict = CadReplayVerdict.ReplayException
        };
        outcome.Errors.Add("реплей не выполнен: задача UI-потока не отработала");
        engine.Record(outcome);
      }

      return outcome;
    }

    /// <summary>
    /// Выполняет реплей разобранной сессии. Обязан вызываться в UI-потоке SolidWorks.
    /// </summary>
    /// <param name="parsed">Разобранный лог сессии.</param>
    /// <returns>Результат реплея.</returns>
    internal CadReplayOutcome Replay(CadParseResult parsed)
    {
      CadReplayPlan plan = CadReplayPlanner.BuildPlan(parsed);
      var outcome = new CadReplayOutcome
      {
        SessionId = plan.SessionId ?? string.Empty,
        Pattern = plan.Pattern ?? string.Empty,
        Verdict = CadReplayVerdict.SwError
      };

      if (!plan.CanReplay)
      {
        foreach (string error in plan.Errors)
          outcome.Errors.Add(error);
        Record(outcome);
        return outcome;
      }

      ModelDoc2 doc = null;
      CadReplayVerdict verdict = CadReplayVerdict.Ok;
      int seqFailed = 0;
      bool closedContourOk = false;
      bool dofOk = true;

      try
      {
        doc = CreateDocument();
        if (doc == null)
        {
          outcome.Errors.Add("не удалось создать деталь из шаблона: " + (_templatePath ?? string.Empty));
          Record(outcome);
          return outcome;
        }

        RunPlanSteps(doc, plan, outcome, out verdict, out seqFailed, out closedContourOk, out dofOk);

        if (verdict == CadReplayVerdict.Ok)
          CompareFingerprint(doc, parsed, outcome, ref verdict);
      }
      catch (Exception ex)
      {
        verdict = CadReplayVerdict.ReplayException;
        outcome.Errors.Add("исключение реплея: " + ex.Message);
      }
      finally
      {
        CloseDocument(doc);
      }

      outcome.ClosedContourOk = closedContourOk;
      outcome.DofOk = dofOk;
      outcome.SeqFailed = seqFailed;
      outcome.Verdict = verdict;
      Record(outcome);
      return outcome;
    }

    /// <summary>
    /// Реплей слайса звена цепочки (ТЗ CadOps R10/R12): диапазон <c>[seqFrom, seqTo]</c> записей
    /// лога в <em>общем</em> документе цепочки. Документ между звеньями не закрывается — звено N
    /// продолжает состояние звена N−1; закрывает его вызывающий (<see cref="CloseChainDocument"/>).
    /// </summary>
    /// <param name="parsed">Полный разбор лога сессии.</param>
    /// <param name="seqFrom">Первая операция слайса (включительно).</param>
    /// <param name="seqTo">Последняя операция слайса (включительно).</param>
    /// <returns>Результат реплея звена (эталон — <c>fingerprint_after</c> последней записи слайса).</returns>
    internal CadReplayOutcome ReplaySlice(CadParseResult parsed, int seqFrom, int seqTo)
    {
      CadParseResult slice = CadChainSegmentationRules.SliceByRange(parsed, seqFrom, seqTo);
      if (slice == null)
      {
        var empty = NewOutcome(parsed, string.Empty, string.Empty);
        empty.Errors.Add("слайс [" + seqFrom + ".." + seqTo + "] пуст: в логе нет таких записей");
        Record(empty);
        return empty;
      }

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(slice);
      var outcome = NewOutcome(parsed, plan.SessionId, plan.Pattern);

      if (!plan.CanReplay)
      {
        foreach (string error in plan.Errors)
          outcome.Errors.Add(error);
        Record(outcome);
        return outcome;
      }

      CadReplayVerdict verdict = CadReplayVerdict.Ok;
      int seqFailed = 0;
      bool closedContourOk = false;
      bool dofOk = true;

      try
      {
        ModelDoc2 doc = EnsureChainDocument();
        if (doc == null)
        {
          outcome.Errors.Add("не удалось создать деталь из шаблона: " + (_templatePath ?? string.Empty));
          Record(outcome);
          return outcome;
        }

        RunPlanSteps(doc, plan, outcome, out verdict, out seqFailed, out closedContourOk, out dofOk);

        if (verdict == CadReplayVerdict.Ok)
          CompareFingerprint(doc, slice, outcome, ref verdict);
      }
      catch (Exception ex)
      {
        verdict = CadReplayVerdict.ReplayException;
        outcome.Errors.Add("исключение реплея звена: " + ex.Message);
      }

      outcome.ClosedContourOk = closedContourOk;
      outcome.DofOk = dofOk;
      outcome.SeqFailed = seqFailed;
      outcome.Verdict = verdict;
      Record(outcome);
      return outcome;
    }

    /// <summary>
    /// Реплей слайса звена в <b>активном документе оператора</b> (живой сдвиг стадии 3):
    /// оператор нарисовал эскиз и нажал «Отправить» — агент достраивает выученный следующий шаг
    /// в том же окне. В отличие от <see cref="ReplaySlice"/> документ не создаётся из шаблона
    /// и не закрывается. Режим исполнения шагов создания эскиза определяется состоянием дерева
    /// построения (<see cref="CadReplayGeometryRules.ShouldBuildSketches"/>): свободный эскиз
    /// в дереве есть — шаги создания эскиза пропускаются (профиль операции — последний свободный
    /// эскиз, см. <see cref="TrySelectLastSketch"/>); свободного эскиза нет — эскиз строится,
    /// поэтому шаг исполняется и на пустом дереве построения. Флажок «Cad-обучение» на режим
    /// реплея не влияет — он управляет только записью обучения (случай 136, E198).
    /// Перед построением выполняется гейт: если образ звена уже совпадает с текущим деревом
    /// (отпечаток геометрии совпал с эталоном), запуск пропускается.
    /// Эталон геометрии обучающей сессии после построения здесь не сверяется — у оператора свой документ.
    /// </summary>
    /// <param name="parsed">Полный разбор лога сессии.</param>
    /// <param name="seqFrom">Первая операция слайса (включительно).</param>
    /// <param name="seqTo">Последняя операция слайса (включительно).</param>
    /// <returns>Результат реплея шага (эталон не сверяется; <c>ok</c> — фича построена).</returns>
    internal CadReplayOutcome ReplaySliceInActiveDocument(
        CadParseResult parsed,
        int seqFrom,
        int seqTo)
    {
      CadParseResult slice = CadChainSegmentationRules.SliceByRange(parsed, seqFrom, seqTo);
      if (slice == null)
      {
        var empty = NewOutcome(parsed, string.Empty, string.Empty);
        empty.Errors.Add("слайс [" + seqFrom + ".." + seqTo + "] пуст: в логе нет таких записей");
        Record(empty);
        return empty;
      }

      CadReplayPlan plan = CadReplayPlanner.BuildPlan(slice);
      var outcome = NewOutcome(parsed, plan.SessionId, plan.Pattern);

      if (!plan.CanReplay)
      {
        foreach (string error in plan.Errors)
          outcome.Errors.Add(error);
        Record(outcome);
        return outcome;
      }

      CadReplayVerdict verdict = CadReplayVerdict.Ok;
      int seqFailed = 0;
      bool closedContourOk = false;
      bool dofOk = true;

      try
      {
        ModelDoc2 doc = _sw != null ? _sw.IActiveDoc2 as ModelDoc2 : null;
        if (doc == null)
        {
          outcome.Errors.Add("нет активного документа SolidWorks для исполнения шага");
          Record(outcome);
          return outcome;
        }

        // Гейт повторного запуска: если образ звена уже построен в текущем дереве
        // (отпечаток геометрии документа совпал с эталоном слайса), повторно строить нечего —
        // иначе каждый повтор «пр» плодил бы новую пластину поверх существующей.
        if (IsImageAlreadyInTree(doc, slice))
        {
          Logger.Info("CadReplay: образ звена уже соответствует дереву построения — запуск пропущен ["
              + seqFrom + ".." + seqTo + "]");

          var skipped = NewOutcome(parsed, plan.SessionId, plan.Pattern);
          skipped.Verdict = CadReplayVerdict.AlreadyBuilt;
          skipped.Errors.Add("образ звена уже соответствует текущему дереву построения — повторный запуск пропущен");
          Record(skipped);
          return skipped;
        }

        // Режим шагов создания эскиза — по состоянию дерева построения (случай 136, E198):
        // свободный эскиз в дереве есть — оператор уже нарисовал профиль, достраиваем шаг;
        // нет — строим эскиз сами, иначе на пустом дереве профиль не выделился бы.
        int freeSketchCount = CountFreeSketches(doc);
        bool buildSketches = CadReplayGeometryRules.ShouldBuildSketches(freeSketchCount);
        Logger.Info("CadReplay: режим эскиза — " + (buildSketches
            ? "строится (свободных эскизов в дереве нет)"
            : "пропускается (свободных эскизов в дереве: " + freeSketchCount + ")"));

        RunPlanSteps(
            doc,
            plan,
            outcome,
            out verdict,
            out seqFailed,
            out closedContourOk,
            out dofOk,
            skipSketches: !buildSketches);
      }
      catch (Exception ex)
      {
        verdict = CadReplayVerdict.ReplayException;
        outcome.Errors.Add("исключение реплея шага: " + ex.Message);
      }

      outcome.ClosedContourOk = closedContourOk;
      outcome.DofOk = dofOk;
      outcome.SeqFailed = seqFailed;
      outcome.Verdict = verdict;
      Record(outcome);
      return outcome;
    }

    /// <summary>
    /// Проверяет, совпадает ли образ звена с текущим деревом построения активного документа:
    /// отпечаток геометрии документа снимается и сравнивается с эталоном <c>fingerprint_after</c>
    /// слайса. Используется как гейт повторного запуска автоматизма — если образ уже построен,
    /// повторять построение не нужно.
    /// </summary>
    /// <param name="doc">Активный документ оператора.</param>
    /// <param name="slice">Слайс звена (эталон берётся из его записей лога).</param>
    /// <returns><c>true</c>, если отпечаток документа совпал с эталоном слайса.</returns>
    private static bool IsImageAlreadyInTree(ModelDoc2 doc, CadParseResult slice)
    {
      CadFingerprint expected = FindExpectedFingerprint(slice);
      if (expected == null || expected.IsEmpty)
        return false;

      CadFingerprint actual;
      string fingerprintError;
      if (!TryComputeFingerprint(doc, out actual, out fingerprintError))
        return false;

      double massErr;
      double volumeErr;
      double bboxErr;
      bool matches = CadFingerprintRules.Matches(
          expected,
          actual,
          CadFingerprintRules.DefaultRelTolerance,
          CadFingerprintRules.DefaultBboxAbsToleranceMeters,
          out massErr,
          out volumeErr,
          out bboxErr);

      // Диагностика (случай 153): отпечаток эталона берётся с последней операции слайса.
      // Если в логе нет операций скругления/фаски, отпечаток соответствует телу БЕЗ них —
      // и реплей честно считает образ «уже построенным».
      var ci = System.Globalization.CultureInfo.InvariantCulture;
      Logger.Info(
          "CadReplay: сверка с деревом — эталон mass=" + expected.Mass.ToString("0.######", ci)
          + " vol=" + expected.Volume.ToString("0.###E+0", ci)
          + " bbox=" + expected.BboxX.ToString("0.###", ci) + "/" + expected.BboxY.ToString("0.###", ci)
          + "/" + expected.BboxZ.ToString("0.###", ci)
          + " | факт mass=" + actual.Mass.ToString("0.######", ci)
          + " vol=" + actual.Volume.ToString("0.###E+0", ci)
          + " bbox=" + actual.BboxX.ToString("0.###", ci) + "/" + actual.BboxY.ToString("0.###", ci)
          + "/" + actual.BboxZ.ToString("0.###", ci)
          + " | совпало=" + matches);

      return matches;
    }

    /// <summary>
    /// Присваивает последнему построенному эскизу уникальное имя в дереве фич
    /// («ЭскизN», N — первый свободный номер). SolidWorks при <c>AddToDB=true</c> может
    /// оставить дефолтное «Эскиз1» даже когда имя уже занято, из-за чего повторный реплей
    /// создавал бы дубликаты имён эскизов.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    private static void TryAssignUniqueSketchName(ModelDoc2 doc)
    {
      Feature sketchFeature = FindLastSketchFeature(doc);
      if (sketchFeature == null)
        return;

      var takenNames = new HashSet<string>(StringComparer.Ordinal);
      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          string name = null;
          try
          {
            name = feature.Name;
          }
          catch
          {
            name = null;
          }

          if (!string.IsNullOrEmpty(name))
            takenNames.Add(name);

          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch
      {
        return;
      }

      string uniqueName = CadReplayGeometryRules.BuildUniqueSketchName(takenNames);
      try
      {
        sketchFeature.Name = uniqueName;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadReplay: переименование эскиза в '" + uniqueName + "' — " + ex.Message);
      }
    }

    /// <summary>
    /// Число свободных эскизов в дереве фич документа (тип <c>ProfileFeature</c> на верхнем
    /// уровне, см. <see cref="CadReplayGeometryRules.SketchTypeName"/>). Свободный эскиз —
    /// профиль для операции выдавливания/выреза (<see cref="TrySelectLastSketch"/>);
    /// поглощённые признаком эскизы в обход <c>FirstFeature</c>/<c>GetNextFeature</c> не попадают.
    /// Используется для режима шагов создания эскиза при реплее в активном документе
    /// (<see cref="CadReplayGeometryRules.ShouldBuildSketches"/>, случай 136).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <returns>Число свободных эскизов; 0 — если обход не удался или эскизов нет.</returns>
    private static int CountFreeSketches(ModelDoc2 doc)
    {
      if (doc == null)
        return 0;

      try
      {
        int count = 0;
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
            count++;

          feature = feature.GetNextFeature() as Feature;
        }

        return count;
      }
      catch
      {
        return 0;
      }
    }

    /// <summary>
    /// Находит последний свободный эскиз в дереве фич (тип <c>ProfileFeature</c>, см.
    /// <see cref="CadReplayGeometryRules.SketchTypeName"/>). Поглощённый бобышкой эскиз
    /// имеет тот же тип, но в обход <c>FirstFeature</c>/<c>GetNextFeature</c> не попадает.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <returns>Фича-эскиз либо <c>null</c>, если эскизов нет.</returns>
    private static Feature FindLastSketchFeature(ModelDoc2 doc)
    {
      if (doc == null)
        return null;

      try
      {
        Feature lastSketch = null;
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
          {
            lastSketch = feature;
          }

          feature = feature.GetNextFeature() as Feature;
        }

        return lastSketch;
      }
      catch
      {
        return null;
      }
    }

    /// <summary>
    /// Закрывает документ цепочки без сохранения (вызывается после завершения цепочки).
    /// </summary>
    internal void CloseChainDocument()
    {
      ModelDoc2 doc = _chainDocument;
      _chainDocument = null;

      if (doc == null)
        return;

      CloseDocument(doc);
    }

    /// <summary>Собирает пустой результат реплея звена с идентификаторами сессии.</summary>
    /// <param name="parsed">Разбор сессии (источник <c>session_id</c>).</param>
    /// <param name="sessionId">Имя сессии для результата.</param>
    /// <param name="pattern">Токен-последовательность для результата.</param>
    /// <returns>Новый результат реплея.</returns>
    private static CadReplayOutcome NewOutcome(CadParseResult parsed, string sessionId, string pattern)
    {
      return new CadReplayOutcome
      {
        SessionId = string.IsNullOrEmpty(sessionId)
            ? (parsed != null && parsed.Header != null ? parsed.Header.SessionId ?? string.Empty : string.Empty)
            : sessionId,
        Pattern = pattern ?? string.Empty,
        Verdict = CadReplayVerdict.SwError
      };
    }

    /// <summary>
    /// Выполняет шаги плана в документе: эскизы и фичи, остановка на первом сбое.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="plan">План реплея.</param>
    /// <param name="outcome">Результат — сюда добавляются ошибки шагов.</param>
    /// <param name="verdict">Вердикт исполнения шагов.</param>
    /// <param name="seqFailed">Номер упавшей операции (0 — все пройдены).</param>
    /// <param name="closedContourOk">Замкнутость контуров.</param>
    /// <param name="dofOk">Полная определённость эскизов.</param>
    /// <param name="skipSketches">
    /// Пропускать создание эскизов (исполнение шага в активном документе оператора: эскиз
    /// оператор уже нарисовал, профилем операции служит последний свободный эскиз дерева).
    /// При этом исполняется только последний сегмент снимка
    /// (<see cref="CadReplayPlanner.ResolveSketchSkipStartIndex"/>) — ранние сегменты снимка
    /// уже отражены в дереве построения оператора.
    /// </param>
    private void RunPlanSteps(
        ModelDoc2 doc,
        CadReplayPlan plan,
        CadReplayOutcome outcome,
        out CadReplayVerdict verdict,
        out int seqFailed,
        out bool closedContourOk,
        out bool dofOk,
        bool skipSketches = false)
    {
      verdict = CadReplayVerdict.Ok;
      seqFailed = 0;
      closedContourOk = false;
      dofOk = true;

      int startIndex = skipSketches
          ? CadReplayPlanner.ResolveSketchSkipStartIndex(plan)
          : 0;

      for (int i = startIndex; i < plan.Steps.Count; i++)
      {
        CadReplayStep step = plan.Steps[i];
        string error;
        if (step.Kind == CadReplayStepKind.CreateSketch)
        {
          CadContourCheckResult contour = CadSketchContourRules.CheckClosedContour(step.Record.Sketch);
          if (!contour.IsValid)
          {
            AddStepErrors(outcome, step.Seq, contour.Errors);
            verdict = CadReplayVerdict.InvalidContour;
            seqFailed = step.Seq;
            return;
          }

          closedContourOk = true;

          bool fullyConstrained;
          if (!TryBuildSketch(doc, step.Record.Sketch, out fullyConstrained, out error))
          {
            AddStepErrors(outcome, step.Seq, new[] { error });
            verdict = CadReplayVerdict.SwError;
            seqFailed = step.Seq;
            return;
          }

          dofOk = dofOk && fullyConstrained;
          continue;
        }

        // Скругление и фаска строятся по рёбрам готового тела и глубины не имеют
        // (случай 153): разбираются до разбора depth.expr.
        if (step.Kind == CadReplayStepKind.Fillet || step.Kind == CadReplayStepKind.Chamfer)
        {
          Logger.Info(
              "CadReplay: шаг " + step.Seq.ToString() + " — " + step.Record.Op
              + ", кромок в записи " + step.Record.EdgeTokens.Count.ToString());

          Feature solidFeature = step.Kind == CadReplayStepKind.Fillet
              ? TryFillet(doc, step.Record, out error)
              : TryChamfer(doc, step.Record, out error);

          if (solidFeature == null)
          {
            AddStepErrors(outcome, step.Seq, new[] { error });
            verdict = CadReplayVerdict.SwError;
            seqFailed = step.Seq;
            return;
          }

          continue;
        }

        bool throughAll = CadReplayGeometryRules.IsThroughDepth(step.Record.DepthExpr);
        double depthMm = 0d;
        if (!throughAll && !CadReplayGeometryRules.TryResolveLengthMm(step.Record.DepthExpr, out depthMm))
        {
          AddStepErrors(outcome, step.Seq, new[] { "глубина операции не является числом: " + step.Record.DepthExpr });
          verdict = CadReplayVerdict.SwError;
          seqFailed = step.Seq;
          return;
        }

        Feature feature = step.Kind == CadReplayStepKind.Extrude
            ? TryExtrude(doc, depthMm, step.Record.Dir, throughAll)
            : TryCut(doc, depthMm, step.Record.Dir, throughAll);

        if (feature == null)
        {
          AddStepErrors(outcome, step.Seq, new[] { "SolidWorks не построил признак по операции '" + step.Id + "'" });
          verdict = CadReplayVerdict.SwError;
          seqFailed = step.Seq;
          return;
        }
      }
    }

    /// <summary>
    /// Снимает отпечаток документа и сверяет его с эталоном лога (<c>fingerprint_after</c>
    /// последней записи разбора). Заполняет погрешности в результате.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="reference">Разбор (сессия или слайс), из которого берётся эталон.</param>
    /// <param name="outcome">Результат — сюда пишутся погрешности и ошибки.</param>
    /// <param name="verdict">Вердикт: меняется на <see cref="CadReplayVerdict.FingerprintMismatch"/> при расхождении.</param>
    private void CompareFingerprint(
        ModelDoc2 doc,
        CadParseResult reference,
        CadReplayOutcome outcome,
        ref CadReplayVerdict verdict)
    {
      CadFingerprint actual;
      string fingerprintError;
      if (!TryComputeFingerprint(doc, out actual, out fingerprintError))
      {
        verdict = CadReplayVerdict.SwError;
        outcome.Errors.Add(fingerprintError);
        return;
      }

      CadFingerprint expected = FindExpectedFingerprint(reference);
      if (expected == null || expected.IsEmpty)
      {
        // В логе нет отпечатка для сравнения — проверять нечего, геометрия построена.
        outcome.FingerprintOk = true;
        return;
      }

      double massErr;
      double volumeErr;
      double bboxErr;
      // Допуски по умолчанию: масса/объём — гибрид «абсолютный пол + относительный потолок»,
      // габариты — абсолютные 1 мм (решение архитектора ревизии 6.5, ТЗ CadOps R7).
      bool matches = CadFingerprintRules.Matches(
          expected,
          actual,
          CadFingerprintRules.DefaultRelTolerance,
          CadFingerprintRules.DefaultBboxAbsToleranceMeters,
          out massErr,
          out volumeErr,
          out bboxErr);

      outcome.MassRelErr = massErr;
      outcome.VolumeRelErr = volumeErr;
      // В контракте лога поле bbox осталось относительным (max_rel_err.bbox) — пишем
      // относительную погрешность по максимальному габариту, формат §5.1 не меняем.
      double bboxBase = Math.Max(
          Math.Max(Math.Abs(expected.BboxX), Math.Abs(expected.BboxY)),
          Math.Max(Math.Abs(expected.BboxZ), 1e-9));
      outcome.BboxRelErr = bboxErr / bboxBase;
      outcome.FingerprintOk = matches;

      if (!matches)
      {
        verdict = CadReplayVerdict.FingerprintMismatch;
        outcome.Errors.Add(
            "отпечаток не совпал: mass=" + actual.Mass.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            + ";vol=" + actual.Volume.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
      }
    }

    /// <summary>Создаёт деталь из шаблона (<c>SldWorks.NewDocument</c>).</summary>
    /// <returns>Документ детали либо <c>null</c> при сбое.</returns>
    private ModelDoc2 CreateDocument()
    {
      if (_sw == null || string.IsNullOrEmpty(_templatePath))
        return null;

      try
      {
        ModelDoc2 doc = _sw.NewDocument(_templatePath, 0, 0d, 0d) as ModelDoc2;
        MarkReplayDocument(doc);
        return doc;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadReplay: NewDocument failed — " + ex.Message);
        return null;
      }
    }

    /// <summary>
    /// Возвращает документ цепочки, создавая его при первом звене (слайс-режим, ТЗ CadOps R10).
    /// </summary>
    /// <returns>Документ цепочки либо <c>null</c> при сбое.</returns>
    private ModelDoc2 EnsureChainDocument()
    {
      if (_chainDocument != null)
        return _chainDocument;

      _chainDocument = CreateDocument();
      return _chainDocument;
    }

    /// <summary>
    /// Ставит заголовок документа-реплея <c>velum_replay_&lt;sessionId&gt;</c> (ТЗ CadOps R14).
    /// Без этого маркера хост записи не отличает реплей агента от сессии оператора, и контур
    /// самообучения замыкается на самого себя. Документ-реплей на диск не сохраняется, поэтому
    /// переименование при save не возникает (приём — см. <c>VelumSolidWorksSaveFileNameHelper</c>).
    /// </summary>
    /// <param name="doc">Документ, созданный из шаблона.</param>
    private void MarkReplayDocument(ModelDoc2 doc)
    {
      if (doc == null)
        return;

      string title = CadReplayDocumentMarker.BuildTitle(SessionId);

      try
      {
        if (doc.SetTitle2(title))
          return;

        Logger.Warning("CadReplay: SetTitle2 вернул false — документ не помечен (" + title + ")");
      }
      catch (Exception ex)
      {
        Logger.Warning("CadReplay: SetTitle2 — " + ex.Message);
      }
    }

    /// <summary>
    /// Строит эскиз по DSL: плоскость → режим эскиза → отрезки → ограничения →
    /// размеры → выход из эскиза. Порядок обязателен (§3.3): решатель SolidWorks
    /// достраивает геометрию после размеров.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="dsl">DSL эскиза.</param>
    /// <param name="fullyConstrained">Получил ли эскиз статус «полностью определён».</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если эскиз построен.</returns>
    private bool TryBuildSketch(ModelDoc2 doc, CadSketchDsl dsl, out bool fullyConstrained, out string error)
    {
      fullyConstrained = false;
      error = null;

      ModelDocExtension extension = doc.Extension;
      SketchManager sketchManager = doc.SketchManager;
      if (extension == null || sketchManager == null)
      {
        error = "у документа нет ModelDocExtension/SketchManager";
        return false;
      }

      // Случай 150: эскиз, записанный на грани тела (face-токен), строится на той же
      // грани — иначе точка эскиза и кромки тела оказываются не в одной плоскости,
      // размер point_edge_distance не ставится, и вырез не проходит.
      double[] faceNormal;
      double[] facePointMm;
      bool isFacePlane = CadReplayGeometryRules.TryParseFacePlaneToken(
          dsl.Plane, out faceNormal, out facePointMm);

      if (isFacePlane)
      {
        // Перед выбором грани снимаем старое выделение (после предыдущего признака
        // оно может остаться и мешать Select4/InsertSketch).
        doc.ClearSelection2(true);

        Face2 face = TryFindModelFace(doc, faceNormal, facePointMm);
        if (face == null)
        {
          error = "не удалось найти грань для эскиза (плоскость " + dsl.Plane + ")";
          return false;
        }

        var entity = face as Entity;
        if (entity == null || !entity.Select4(false, null))
        {
          error = "не удалось выбрать грань для эскиза";
          return false;
        }

        bool alreadyInSketchFace = sketchManager.ActiveSketch != null;
        if (!alreadyInSketchFace)
          sketchManager.InsertSketch(true);

        if (sketchManager.ActiveSketch == null)
        {
          error = "эскиз не стал активным после вставки на грань";
          return false;
        }
      }
      else
      {
        int planeOrdinal;
        if (!CadReplayGeometryRules.TryResolvePlaneOrdinal(dsl.Plane, out planeOrdinal))
        {
          error = "неизвестная опорная плоскость: " + dsl.Plane;
          return false;
        }

        string planeName;
        string planeError;
        if (!TryFindRefPlaneName(doc, planeOrdinal, out planeName, out planeError))
        {
          error = planeError;
          return false;
        }

        // Перед выбором плоскости снимаем старое выделение (после предыдущего признака
        // оно может остаться и мешать SelectByID2/InsertSketch).
        doc.ClearSelection2(true);

        if (!extension.SelectByID2(
            planeName,
            CadReplayGeometryRules.PlaneSelectionType,
            0d, 0d, 0d, false, 0, null, 0))
        {
          error = "не удалось выбрать плоскость " + planeName;
          return false;
        }

        // Повторный InsertSketch(true) на уже открытом эскизе ВЫХОДИТ из него, после
        // чего CreateLine возвращает null. Если эскиз активен — рисуем в нём.
        bool alreadyInSketch = sketchManager.ActiveSketch != null;
        if (!alreadyInSketch)
          sketchManager.InsertSketch(true);

        if (sketchManager.ActiveSketch == null)
        {
          error = "эскиз не стал активным после вставки на плоскость " + planeName;
          return false;
        }
      }

      // Макрос-эталон делает ClearSelection2 после входа в эскиз и перед CreateLine.
      doc.ClearSelection2(true);

      var pointCoords = new Dictionary<string, double[]>(StringComparer.Ordinal);
      foreach (CadSketchPoint point in dsl.Points)
      {
        pointCoords[point.Ref] = new[]
        {
          CadReplayGeometryRules.ToMeters(point.X),
          CadReplayGeometryRules.ToMeters(point.Y)
        };
      }

      // AddToDB=true обходит UI-конвейер создания сущностей и авто-привязки: при рисовании
      // на плоскости, совпадающей с гранью существующего тела, без него CreateLine
      // молча возвращает null (случай 101 DEBUG_CASEBOOK_3.md).
      bool previousAddToDB = sketchManager.AddToDB;
      bool previousDisplayWhenAdded = sketchManager.DisplayWhenAdded;
      sketchManager.AddToDB = true;
      sketchManager.DisplayWhenAdded = false;

      var segments = new Dictionary<string, SketchSegment>(StringComparer.Ordinal);
      try
      {
        foreach (CadSketchSegment segment in dsl.Segments)
        {
          if (sketchManager.ActiveSketch == null)
          {
            error = "перед сегментом '" + segment.Ref + "' эскиз не активен (плоскость: " + dsl.Plane + ")";
            return false;
          }

          SketchSegment created;
          string segmentError;
          if (!TryCreateSegment(doc, sketchManager, segment, pointCoords, out created, out segmentError))
          {
            error = segmentError;
            return false;
          }

          segments[segment.Ref] = created;
        }
      }
      finally
      {
        sketchManager.AddToDB = previousAddToDB;
        sketchManager.DisplayWhenAdded = previousDisplayWhenAdded;
      }

      if (error != null)
      {
        ExitSketch(doc);
        return false;
      }

      var sketch = sketchManager.ActiveSketch as Sketch;
      if (sketch == null)
      {
        ExitSketch(doc);
        error = "эскиз не стал активным после вставки";
        return false;
      }

      string relationError;
      if (!TryApplyConstraints(doc, sketch, segments, pointCoords, dsl, out relationError))
      {
        ExitSketch(doc);
        error = relationError;
        return false;
      }

      // Привязка точки эскиза к началу координат: при AddToDB=true SolidWorks не ставит
      // авто-привязку к origin, и эскиз остаётся недоопределённым (синим), хотя в обучении
      // был полностью определён. Ошибка привязки не валит реплей — только предупреждение.
      string anchorError;
      if (!TryAnchorSketchToOrigin(doc, sketch, dsl, pointCoords, out anchorError))
        Logger.Warning("CadReplay: привязка эскиза к началу координат — " + anchorError);

      string dimensionError;
      if (!TryApplyDimensions(doc, sketch, segments, pointCoords, dsl, out dimensionError))
      {
        ExitSketch(doc);
        error = dimensionError;
        return false;
      }

      // Команда «Полностью определить эскиз» (FullyDefineSketch) — автономный механизм
      // доопределения: SolidWorks сам ставит недостающие взаимосвязи (касательность, средняя
      // точка, совпадение) и размеры (случай 142, пользователь подтвердил эффект на живом
      // эскизе). Вызывается ПОСЛЕ собственных размеров: FullyDefineSketch не трогает уже
      // существующие размеры, а недостающие добирает; статус проверяется ниже.
      TryFullyDefineSketch(doc, sketchManager);

      fullyConstrained = sketch.GetConstrainedStatus() == CadReplayGeometryRules.FullyConstrainedStatus;

      ExitSketch(doc);
      doc.EditRebuild3();

      // Имя эскиза в дереве должно быть уникальным: SolidWorks при AddToDB=true/
      // DisplayWhenAdded=false может оставить дефолтное «Эскиз1» даже когда имя уже занято,
      // из-за чего повторный реплей создавал бы дубликаты имён эскизов.
      TryAssignUniqueSketchName(doc);

      return true;
    }

    /// <summary>Применяет ограничения эскиза (горизонталь/вертикаль/совпадение) к сущностям эскиза.</summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketch">Активный эскиз (нужен для поиска точек при <c>coincident</c>).</param>
    /// <param name="segments">Сегменты по <c>ref</c> лога.</param>
    /// <param name="pointCoords">Координаты точек в метрах по <c>ref</c> лога.</param>
    /// <param name="dsl">DSL эскиза.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если все ограничения применены.</returns>
    private static bool TryApplyConstraints(
        ModelDoc2 doc,
        Sketch sketch,
        IDictionary<string, SketchSegment> segments,
        IDictionary<string, double[]> pointCoords,
        CadSketchDsl dsl,
        out string error)
    {
      error = null;
      if (dsl.Constraints.Count == 0)
        return true;

      foreach (CadSketchConstraint constraint in dsl.Constraints)
      {
        int relationType;
        IList<string> targets;
        string constraintError;
        if (!CadReplayGeometryRules.TryResolveConstraintTargets(
                constraint.Kind,
                constraint.Entities,
                out relationType,
                out targets,
                out constraintError))
        {
          error = constraintError;
          return false;
        }

        if (relationType == CadReplayGeometryRules.CoincidentConstraintType)
        {
          // Совпадение точки с началом координат (случай 145): DSL-пара [origin, ref
          // точки]. Точка ищется по координатам в созданном эскизе, origin — SelectByID2;
          // далее одна команда sgCOINCIDENT (TryAnchorSketchToOrigin покрывает только
          // точки, у которых в DSL нет явного совпадения — см. TryApplyCoincidentToOrigin).
          if (targets.Count != 2)
          {
            error = "ограничение '" + constraint.Kind + "': ожидается ровно 2 сущности";
            return false;
          }

          if (!TryApplyCoincidentToOrigin(doc, sketch, targets, pointCoords, constraint.Kind, out error))
            return false;

          continue;
        }

        if (relationType == CadReplayGeometryRules.EqualConstraintType
            || relationType == CadReplayGeometryRules.TangentConstraintType
            || relationType == CadReplayGeometryRules.MidpointConstraintType)
        {
          // Ограничения на ПАРУ сущностей: «равенство» (равные радиусы дуг),
          // «касательность» (сопряжённые скругления углов — дуга + отрезок, случай 141),
          // «средняя точка» (точка в середине отрезка — линия, привязанная к нулевой
          // точке по центру, случай 141): обе сущности выделяются, затем одна команда
          // (AddRelation на API-созданном эскизе даёт AV — случай 98).
          // Цель «origin» — начало координат (не сегмент): выделяется SelectByID2.
          int expected = relationType == CadReplayGeometryRules.MidpointConstraintType
              ? CadReplayGeometryRules.MidpointTargetCount
              : 2;
          if (targets.Count != expected)
          {
            error = "ограничение '" + constraint.Kind + "': ожидается ровно "
                + expected.ToString() + " сущностей";
            return false;
          }

          if (!TryAddPairRelation(doc, segments, targets, relationType, constraint.Kind, out error))
            return false;

          continue;
        }

        foreach (string entityRef in targets)
        {
          SketchSegment segment;
          if (!segments.TryGetValue(entityRef ?? string.Empty, out segment))
          {
            error = "ограничение '" + constraint.Kind + "' ссылается на неизвестный отрезок: " + entityRef;
            return false;
          }

          if (!TryAddSegmentRelation(doc, segment, relationType, constraint.Kind, entityRef, out error))
            return false;
        }
      }

      return true;
    }

    /// <summary>
    /// Ставит ограничение на пару сущностей (равенство радиусов дуг): обе сущности
    /// выделяются, затем одна команда <c>SketchAddConstraints</c>.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="segments">Сегменты по <c>ref</c> лога.</param>
    /// <param name="targets">Ссылки на сущности (не менее двух).</param>
    /// <param name="relationType">Тип ограничения.</param>
    /// <param name="kind">Вид ограничения (для сообщения об ошибке).</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если ограничение поставлено.</returns>
    private static bool TryAddPairRelation(
        ModelDoc2 doc,
        IDictionary<string, SketchSegment> segments,
        IList<string> targets,
        int relationType,
        string kind,
        out string error)
    {
      error = null;
      string command = CadReplayGeometryRules.ResolveConstraintCommand(relationType);
      if (command == null)
      {
        error = "ограничение '" + kind + "' не имеет команды SolidWorks";
        return false;
      }

      try
      {
        doc.ClearSelection2(true);
        for (int i = 0; i < targets.Count; i++)
        {
          // Цель «origin» (случай 141) — начало координат: не сегмент эскиза,
          // выделяется SelectByID2 по локализованным именам признака (случай 135).
          if (string.Equals(targets[i], CadReplayGeometryRules.OriginEntityToken, StringComparison.Ordinal))
          {
            if (!TrySelectOriginPoint(doc.Extension, targets[i]))
            {
              error = "ограничение '" + kind + "': начало координат не выделилось";
              return false;
            }

            continue;
          }

          SketchSegment segment;
          if (!segments.TryGetValue(targets[i] ?? string.Empty, out segment))
          {
            error = "ограничение '" + kind + "' ссылается на неизвестный отрезок: " + targets[i];
            return false;
          }

          if (!segment.Select2(i > 0, 0))
          {
            error = "ограничение '" + kind + "': не удалось выделить сущность '" + targets[i] + "'";
            return false;
          }
        }

        doc.SketchAddConstraints(command);
        doc.ClearSelection2(true);
        return true;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning(
            "Velum CadReplay SketchAddConstraints AV kind=" + kind + ": " + ex.Message);
        error = "ограничение '" + kind + "' вызвало AccessViolation";
        return false;
      }
      catch (SEHException ex)
      {
        Logger.Warning(
            "Velum CadReplay SketchAddConstraints SEH kind=" + kind + ": " + ex.Message);
        error = "ограничение '" + kind + "' вызвало SEH";
        return false;
      }
    }

    /// <summary>
    /// Создаёт один сегмент эскиза по DSL: отрезок, дугу или окружность.
    /// </summary>
    /// <remarks>
    /// Многоугольник отдельным видом не создаётся: в SolidWorks он и есть набор отрезков
    /// (плюс вспомогательная окружность, которая при съёме отфильтрована), поэтому в логе
    /// он приходит как несколько <see cref="CadSegmentKind.Line"/>.
    /// </remarks>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketchManager">Менеджер эскиза (активный эскиз).</param>
    /// <param name="segment">Сегмент DSL.</param>
    /// <param name="pointCoords">Координаты точек DSL в метрах.</param>
    /// <param name="created">Созданный сегмент SolidWorks.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если сегмент создан.</returns>
    private static bool TryCreateSegment(
        ModelDoc2 doc,
        SketchManager sketchManager,
        CadSketchSegment segment,
        IDictionary<string, double[]> pointCoords,
        out SketchSegment created,
        out string error)
    {
      created = null;
      error = null;

      switch (segment.Kind)
      {
        case CadSegmentKind.Line:
          return TryCreateLineSegment(doc, sketchManager, segment, pointCoords, out created, out error);
        case CadSegmentKind.Arc:
          return TryCreateArcSegment(sketchManager, segment, pointCoords, out created, out error);
        case CadSegmentKind.Circle:
          return TryCreateCircleSegment(sketchManager, segment, pointCoords, out created, out error);
        default:
          error = "сегмент '" + segment.Ref + "': неизвестный вид примитива";
          return false;
      }
    }

    /// <summary>Создаёт отрезок эскиза (<c>ISketchManager.CreateLine</c>).</summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketchManager">Менеджер эскиза (активный эскиз).</param>
    /// <param name="segment">Сегмент DSL.</param>
    /// <param name="pointCoords">Координаты точек DSL в метрах.</param>
    /// <param name="created">Созданный сегмент SolidWorks.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если отрезок создан.</returns>
    private static bool TryCreateLineSegment(
        ModelDoc2 doc,
        SketchManager sketchManager,
        CadSketchSegment segment,
        IDictionary<string, double[]> pointCoords,
        out SketchSegment created,
        out string error)
    {
      created = null;
      error = null;

      double[] start;
      double[] end;
      if (!pointCoords.TryGetValue(segment.Start, out start) || !pointCoords.TryGetValue(segment.End, out end))
      {
        error = "отрезок '" + segment.Ref + "' ссылается на неизвестную точку";
        return false;
      }

      if (CadReplayGeometryRules.IsDegenerateSegment(
              start[0], start[1], 0d, end[0], end[1], 0d,
              CadReplayGeometryRules.DegenerateSegmentToleranceMeters))
      {
        error = "отрезок '" + segment.Ref + "' вырожден (начало совпадает с концом: "
            + FormatMillimeters(start) + ")";
        return false;
      }

      // CreateLine поверх выделенной сущности возвращает null: после создания каждой
      // сущности SolidWorks её выделяет, поэтому выделение снимается перед каждым вызовом
      // (эвристика E155). Активность эскиза проверяется до каждого сегмента: при
      // неактивном эскизе CreateLine тоже молча возвращает null.
      doc.ClearSelection2(true);

      var line = sketchManager.CreateLine(start[0], start[1], 0d, end[0], end[1], 0d) as SketchSegment;
      if (line == null)
      {
        bool stillInSketch = sketchManager.ActiveSketch != null;
        error = "не удалось создать отрезок '" + segment.Ref + "' (" + FormatMillimeters(start)
            + " -> " + FormatMillimeters(end) + "; эскиз активен: "
            + (stillInSketch ? "да" : "нет") + ")";
        return false;
      }

      created = line;
      return true;
    }

    /// <summary>
    /// Создаёт дугу эскиза (<c>ISketchManager.CreateArc</c>: центр, начало, конец, направление).
    /// </summary>
    /// <remarks>
    /// Направление обхода (<see cref="CadSketchSegment.Direction"/>) сохраняется из
    /// <c>ISketchArc.GetRotationDir</c> и передаётся в <c>CreateArc</c> без изменений:
    /// пересчитывать его по координатам нельзя — знак зависит от того, с какой стороны
    /// SolidWorks откладывает дугу, и ошибка повернула бы дугу в другую сторону.
    /// </remarks>
    /// <param name="sketchManager">Менеджер эскиза (активный эскиз).</param>
    /// <param name="segment">Сегмент DSL.</param>
    /// <param name="pointCoords">Координаты точек DSL в метрах.</param>
    /// <param name="created">Созданный сегмент SolidWorks.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если дуга создана.</returns>
    private static bool TryCreateArcSegment(
        SketchManager sketchManager,
        CadSketchSegment segment,
        IDictionary<string, double[]> pointCoords,
        out SketchSegment created,
        out string error)
    {
      created = null;
      error = null;

      double[] center;
      double[] start;
      double[] end;
      if (!pointCoords.TryGetValue(segment.Center, out center)
          || !pointCoords.TryGetValue(segment.Start, out start)
          || !pointCoords.TryGetValue(segment.End, out end))
      {
        error = "дуга '" + segment.Ref + "' ссылается на неизвестную точку";
        return false;
      }

      if (CadReplayGeometryRules.IsDegenerateSegment(
              start[0], start[1], 0d, end[0], end[1], 0d,
              CadReplayGeometryRules.DegenerateSegmentToleranceMeters))
      {
        error = "дуга '" + segment.Ref + "' вырождена (начало совпадает с концом: "
            + FormatMillimeters(start) + ")";
        return false;
      }

      int direction = segment.Direction == 0 ? 1 : segment.Direction;

      var arc = sketchManager.CreateArc(
          center[0], center[1], 0d,
          start[0], start[1], 0d,
          end[0], end[1], 0d,
          (short)direction) as SketchSegment;
      if (arc == null)
      {
        error = "не удалось создать дугу '" + segment.Ref + "' (центр: " + FormatMillimeters(center)
            + ", начало: " + FormatMillimeters(start) + ", конец: " + FormatMillimeters(end)
            + ", направление: " + direction + ")";
        return false;
      }

      created = arc;
      return true;
    }

    /// <summary>
    /// Создаёт окружность эскиза (<c>ISketchManager.CreateCircleByRadius</c>: центр + радиус).
    /// </summary>
    /// <param name="sketchManager">Менеджер эскиза (активный эскиз).</param>
    /// <param name="segment">Сегмент DSL.</param>
    /// <param name="pointCoords">Координаты точек DSL в метрах.</param>
    /// <param name="created">Созданный сегмент SolidWorks.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если окружность создана.</returns>
    private static bool TryCreateCircleSegment(
        SketchManager sketchManager,
        CadSketchSegment segment,
        IDictionary<string, double[]> pointCoords,
        out SketchSegment created,
        out string error)
    {
      created = null;
      error = null;

      double[] center;
      if (!pointCoords.TryGetValue(segment.Center, out center))
      {
        error = "окружность '" + segment.Ref + "' ссылается на неизвестный центр";
        return false;
      }

      if (segment.Radius <= 0d)
      {
        error = "окружность '" + segment.Ref + "': радиус должен быть больше нуля";
        return false;
      }

      double radiusMeters = CadReplayGeometryRules.ToMeters(segment.Radius);
      var circle = sketchManager.CreateCircleByRadius(center[0], center[1], 0d, radiusMeters) as SketchSegment;
      if (circle == null)
      {
        error = "не удалось создать окружность '" + segment.Ref + "' (центр: " + FormatMillimeters(center)
            + ", радиус: " + segment.Radius.ToString("R", CultureInfo.InvariantCulture) + ")";
        return false;
      }

      created = circle;
      return true;
    }

    /// <summary>
    /// Сцепляет точки эскиза, которые в обучении были у нуля (<see cref="CadReplayGeometryRules.OriginAnchorToleranceMm"/>),
    /// с началом координат ограничением <c>sgCOINCIDENT</c>: при <c>AddToDB=true</c> SolidWorks
    /// не ставит авто-привязку к origin, поэтому без этого шага эскиз реплея остаётся
    /// недоопределённым (синим), хотя в обучении был полностью определён.
    /// </summary>
    /// <remarks>
    /// Точки берутся из эскиза SolidWorks по координатам DSL (<see cref="FindSketchPoint"/>),
    /// начало координат — перебором кандидатов имени
    /// (<see cref="CadReplayGeometryRules.GetOriginPointCandidateNames"/>, приём макросов
    /// SolidWorks: <c>SelectByID2</c> с типом <see cref="CadReplayGeometryRules.OriginPointSelectionType"/>;
    /// имя признака Origin локализовано — случай 135). Повторные совпадающие
    /// точки пропускаются: у них один и тот же <c>SketchPoint</c> в эскизе.
    /// <para>
    /// Неудача привязки не считается сбоем реплея (вызывается только предупреждением):
    /// геометрия построена, недоопределённость эскиза фиксируется в <c>dofOk</c>.
    /// </para>
    /// </remarks>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketch">Активный эскиз.</param>
    /// <param name="dsl">DSL эскиза (точки в мм).</param>
    /// <param name="pointCoords">Координаты точек в метрах по <c>ref</c> лога.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если привязка выполнена или привязывать нечего.</returns>
    private static bool TryAnchorSketchToOrigin(
        ModelDoc2 doc,
        Sketch sketch,
        CadSketchDsl dsl,
        IDictionary<string, double[]> pointCoords,
        out string error)
    {
      error = null;

      IList<string> anchors = CadReplayGeometryRules.FindOriginAnchorPoints(
          dsl.Points,
          CadReplayGeometryRules.OriginAnchorToleranceMm);

      if (anchors.Count == 0)
        return true;

      var anchored = new List<double[]>();
      ModelDocExtension extension = doc.Extension;

      foreach (string anchorRef in anchors)
      {
        // Совпадение с origin уже применено из DSL (случай 145) — повторная привязка
        // не нужна и только добавила бы дубль relation'а.
        if (HasCoincidentWithOrigin(dsl, anchorRef))
          continue;

        double[] coords;
        if (!pointCoords.TryGetValue(anchorRef ?? string.Empty, out coords))
          continue;

        if (IsAlreadyAnchored(anchored, coords))
          continue;

        SketchPoint anchorPoint = FindSketchPoint(sketch, coords[0], coords[1]);
        if (anchorPoint == null)
        {
          Logger.Warning("CadReplay: точка '" + anchorRef + "' не найдена в эскизе — привязка к origin пропущена");
          continue;
        }

        doc.ClearSelection2(true);
        if (!anchorPoint.Select2(false, 0))
        {
          Logger.Warning("CadReplay: точка '" + anchorRef + "' не выделилась — привязка к origin пропущена");
          continue;
        }

        if (!TrySelectOriginPoint(extension, anchorRef))
        {
          doc.ClearSelection2(true);
          continue;
        }

        if (!TryAddCoincidentConstraint(doc, anchorRef, out error))
          return false;

        anchored.Add(coords);
      }

      return true;
    }

    /// <summary>
    /// Выделяет начало координат эскиза (<c>SelectByID2</c> с типом
    /// <see cref="CadReplayGeometryRules.OriginPointSelectionType"/>). Имя признака Origin
    /// **локализовано** (в английской SolidWorks — «Origin», в русской — «Исходная точка»),
    /// поэтому перебираются кандидаты <see cref="CadReplayGeometryRules.GetOriginPointCandidateNames"/>;
    /// выигрывает первый выделившийся (случай 135, E197). Точка-кандидат должна быть уже выделена —
    /// начало координат добавляется к текущему выделению (<c>add=true</c>).
    /// </summary>
    /// <param name="extension">Расширение документа (<c>IModelDocExtension</c>).</param>
    /// <param name="anchorRef">Имя точки-кандидата из лога (для текста сообщения).</param>
    /// <returns><c>true</c>, если начало координат выделено.</returns>
    private static bool TrySelectOriginPoint(ModelDocExtension extension, string anchorRef)
    {
      if (extension == null)
      {
        Logger.Warning("CadReplay: расширение документа недоступно — начало координат не выделилось");
        return false;
      }

      IList<string> candidates = CadReplayGeometryRules.GetOriginPointCandidateNames();
      foreach (string candidateName in candidates)
      {
        if (extension.SelectByID2(
                candidateName,
                CadReplayGeometryRules.OriginPointSelectionType,
                0d, 0d, 0d, true, 0, null, 0))
        {
          Logger.Info("CadReplay: начало координат выделено по имени '" + candidateName
              + "' (точка '" + anchorRef + "')");
          return true;
        }
      }

      Logger.Warning("CadReplay: начало координат не выделилось (перебраны имена: "
          + string.Join(", ", candidates) + ") — привязка точки '" + anchorRef + "' пропущена");
      return false;
    }

    /// <summary>
    /// Проверка, что точка с такими координатами уже была сцеплена с началом координат.
    /// </summary>
    /// <param name="anchored">Координаты уже привязанных точек, метры.</param>
    /// <param name="coords">Координаты проверяемой точки, метры.</param>
    /// <returns><c>true</c>, если точка уже привязана.</returns>
    private static bool IsAlreadyAnchored(IList<double[]> anchored, double[] coords)
    {
      foreach (double[] anchoredCoords in anchored)
      {
        if (Math.Abs(anchoredCoords[0] - coords[0]) <= 1e-9
            && Math.Abs(anchoredCoords[1] - coords[1]) <= 1e-9)
          return true;
      }

      return false;
    }

    /// <summary>
    /// Есть ли в DSL ограничение «совпадение точки с началом координат»
    /// (<c>coincident</c>, entities = [<c>origin</c>, ref точки], случай 145).
    /// </summary>
    /// <param name="dsl">DSL эскиза.</param>
    /// <param name="pointRef">Ссылка на точку.</param>
    /// <returns><c>true</c>, если ограничение есть.</returns>
    private static bool HasCoincidentWithOrigin(CadSketchDsl dsl, string pointRef)
    {
      foreach (CadSketchConstraint constraint in dsl.Constraints)
      {
        if (!string.Equals(constraint.Kind, "coincident", StringComparison.Ordinal))
          continue;

        if (constraint.Entities.Contains(pointRef)
            && constraint.Entities.Contains(CadReplayGeometryRules.OriginEntityToken))
          return true;
      }

      return false;
    }

    /// <summary>
    /// Применяет ограничение «совпадение точки с началом координат» (случай 145):
    /// точка ищется по координатам в созданном эскизе, начало координат выделяется
    /// <c>SelectByID2</c>, затем одна команда <c>sgCOINCIDENT</c>. Неудача выделения —
    /// предупреждение и пропуск (привязка к origin не валит реплей).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketch">Активный эскиз.</param>
    /// <param name="targets">Сущности ограничения (<c>origin</c> и ref точки).</param>
    /// <param name="pointCoords">Координаты точек в метрах по <c>ref</c> лога.</param>
    /// <param name="kind">Вид ограничения из лога (для сообщения об ошибке).</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если ограничение применено или безопасно пропущено.</returns>
    private static bool TryApplyCoincidentToOrigin(
        ModelDoc2 doc,
        Sketch sketch,
        IList<string> targets,
        IDictionary<string, double[]> pointCoords,
        string kind,
        out string error)
    {
      error = null;

      string pointRef = null;
      foreach (string target in targets)
      {
        if (!string.Equals(target, CadReplayGeometryRules.OriginEntityToken, StringComparison.Ordinal))
          pointRef = target;
      }

      if (string.IsNullOrEmpty(pointRef))
      {
        error = "ограничение '" + kind + "': ожидается пара [origin, точка]";
        return false;
      }

      double[] coords;
      if (!pointCoords.TryGetValue(pointRef, out coords))
      {
        error = "ограничение '" + kind + "' ссылается на неизвестную точку: " + pointRef;
        return false;
      }

      SketchPoint point = FindSketchPoint(sketch, coords[0], coords[1]);
      if (point == null)
      {
        Logger.Warning("CadReplay: точка '" + pointRef + "' не найдена в эскизе — совпадение с origin пропущено");
        return true;
      }

      doc.ClearSelection2(true);
      if (!point.Select2(false, 0))
      {
        Logger.Warning("CadReplay: точка '" + pointRef + "' не выделилась — совпадение с origin пропущено");
        return true;
      }

      if (!TrySelectOriginPoint(doc.Extension, pointRef))
      {
        doc.ClearSelection2(true);
        return true;
      }

      return TryAddCoincidentConstraint(doc, pointRef, out error);
    }

    /// <summary>
    /// Ставит ограничение совпадения по текущему выделению (точка эскиза + начало координат).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="anchorRef">Имя точки из лога (для текста ошибки).</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если команда выполнена.</returns>
    /// <remarks>
    /// <c>ISketchRelationManager.AddRelation</c> на API-созданном эскизе в этой связке
    /// (PIA 32.x / SW 2019) даёт <c>AccessViolationException</c> (случай 98
    /// <c>DEBUG_CASEBOOK_3.md</c>), поэтому ограничение ставится штатной командой
    /// <c>IModelDoc2.SketchAddConstraints</c> по выделенным точкам — как в записанном макросе.
    /// Вызов помечен <see cref="HandleProcessCorruptedStateExceptionsAttribute"/>, AV/SEH ловятся.
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryAddCoincidentConstraint(ModelDoc2 doc, string anchorRef, out string error)
    {
      error = null;

      try
      {
        doc.SketchAddConstraints(CadReplayGeometryRules.CoincidentConstraintCommand);
        doc.ClearSelection2(true);
        return true;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning("Velum CadReplay SketchAddConstraints AV sgCOINCIDENT ref=" + anchorRef + ": " + ex.Message);
        error = "привязка к началу координат вызвала AccessViolation для точки '" + anchorRef + "'";
        return false;
      }
      catch (SEHException ex)
      {
        Logger.Warning("Velum CadReplay SketchAddConstraints SEH sgCOINCIDENT ref=" + anchorRef + ": " + ex.Message);
        error = "привязка к началу координат вызвала SEH для точки '" + anchorRef + "'";
        return false;
      }
    }

    /// <summary>
    /// Добавляет ограничение (<c>horizontal</c>/<c>vertical</c>) к одному сегменту эскиза.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="segment">Сегмент эскиза.</param>
    /// <param name="relationType">Тип ограничения (<c>swConstraintType_e</c>).</param>
    /// <param name="kind">Вид ограничения из лога (для текста ошибки).</param>
    /// <param name="entityRef">Ссылка на сегмент из лога (для текста ошибки).</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если команда ограничения выполнена.</returns>
    /// <remarks>
    /// <c>ISketchRelationManager.AddRelation</c> на API-созданном эскизе в этой связке
    /// (PIA 32.x / SW 2019) даёт <c>AccessViolationException</c> даже для одного сегмента
    /// (случай 98 <c>DEBUG_CASEBOOK_3.md</c>). Поэтому ограничение ставится штатной
    /// командой <c>IModelDoc2.SketchAddConstraints</c> по выделенному сегменту — так же,
    /// как это делает записанный макрос SolidWorks.
    /// <para>
    /// В .NET 4+ AV — это CSE: обычный <c>catch</c> его не перехватывает, а аддин
    /// выполняется внутри процесса SolidWorks — неперехваченный CSE роняет весь SolidWorks
    /// (случай 65, эвристика E110). Поэтому вызов помечен
    /// <see cref="HandleProcessCorruptedStateExceptionsAttribute"/> и ловит AV/SEH.
    /// </para>
    /// </remarks>
    [HandleProcessCorruptedStateExceptions]
    [SecurityCritical]
    private static bool TryAddSegmentRelation(
        ModelDoc2 doc,
        SketchSegment segment,
        int relationType,
        string kind,
        string entityRef,
        out string error)
    {
      error = null;
      string command = CadReplayGeometryRules.ResolveConstraintCommand(relationType);
      if (command == null)
      {
        error = "ограничение '" + kind + "' не имеет команды SolidWorks";
        return false;
      }

      try
      {
        doc.ClearSelection2(true);
        if (!segment.Select2(false, 0))
        {
          error = "ограничение '" + kind + "': не удалось выделить отрезок '" + entityRef + "'";
          return false;
        }

        doc.SketchAddConstraints(command);
        doc.ClearSelection2(true);
        return true;
      }
      catch (AccessViolationException ex)
      {
        Logger.Warning(
            "Velum CadReplay SketchAddConstraints AV kind=" + kind + " ref=" + entityRef + ": " + ex.Message);
        error = "ограничение '" + kind + "' вызвало AccessViolation для отрезка '" + entityRef + "'";
        return false;
      }
      catch (SEHException ex)
      {
        Logger.Warning(
            "Velum CadReplay SketchAddConstraints SEH kind=" + kind + " ref=" + entityRef + ": " + ex.Message);
        error = "ограничение '" + kind + "' вызвало SEH для отрезка '" + entityRef + "'";
        return false;
      }
    }

    /// <summary>Применяет размеры эскиза (длина отрезка и расстояние точка–точка).</summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketch">Активный эскиз.</param>
    /// <param name="segments">Сегменты по <c>ref</c> лога.</param>
    /// <param name="pointCoords">Координаты точек в метрах по <c>ref</c> лога.</param>
    /// <param name="dsl">DSL эскиза.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если все размеры применены.</returns>
    private bool TryApplyDimensions(
        ModelDoc2 doc,
        Sketch sketch,
        IDictionary<string, SketchSegment> segments,
        IDictionary<string, double[]> pointCoords,
        CadSketchDsl dsl,
        out string error)
    {
      error = null;

      if (_sw == null)
      {
        error = "нет COM-объекта SolidWorks для управления настройкой ввода размера";
        return false;
      }

      // Диалог ввода значения размера («Modify») выключается на время простановки размеров:
      // иначе SolidWorks ждёт нажатия «ОК», реплей перестаёт быть автономным, а следующий
      // вызов AddDimension получает пустой результат (случай 99, DEBUG_CASEBOOK_3.md).
      // Настройка системная (уровень приложения): IModelDoc2.SetUserPreferenceToggle на неё
      // не действует, нужен ISldWorks (случай 100, DEBUG_CASEBOOK_3.md).
      int toggle = CadReplayGeometryRules.InputDimensionValueOnCreateToggle;
      bool inputDimValueOnCreate = _sw.GetUserPreferenceToggle(toggle);
      _sw.SetUserPreferenceToggle(toggle, false);
      if (_sw.GetUserPreferenceToggle(toggle))
      {
        error = "не удалось отключить диалог ввода значения размера (swInputDimValOnCreate)";
        if (inputDimValueOnCreate)
          _sw.SetUserPreferenceToggle(toggle, true);
        return false;
      }

      try
      {
        return ApplyDimensions(doc, sketch, segments, pointCoords, dsl, out error);
      }
      finally
      {
        _sw.SetUserPreferenceToggle(toggle, inputDimValueOnCreate);
      }
    }

    /// <summary>Последовательная простановка размеров эскиза по DSL (вызывается при выключенном диалоге ввода значения).</summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="sketch">Активный эскиз.</param>
    /// <param name="segments">Сегменты по <c>ref</c> лога.</param>
    /// <param name="pointCoords">Координаты точек в метрах по <c>ref</c> лога.</param>
    /// <param name="dsl">DSL эскиза.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если все размеры применены.</returns>
    private static bool ApplyDimensions(
        ModelDoc2 doc,
        Sketch sketch,
        IDictionary<string, SketchSegment> segments,
        IDictionary<string, double[]> pointCoords,
        CadSketchDsl dsl,
        out string error)
    {
      error = null;

      foreach (CadSketchDimension dimension in dsl.Dimensions)
      {
        double valueMm;
        if (!CadReplayGeometryRules.TryResolveLengthMm(dimension.Expr, out valueMm))
        {
          error = "размер '" + dimension.Ref + "': выражение не является числом: " + dimension.Expr;
          return false;
        }

        double valueMeters = CadReplayGeometryRules.ToMeters(valueMm);

        if (string.Equals(dimension.Kind, CadReplayGeometryRules.LengthDimensionKind, StringComparison.OrdinalIgnoreCase))
        {
          SketchSegment segment;
          if (!segments.TryGetValue(dimension.Target ?? string.Empty, out segment))
          {
            error = "размер '" + dimension.Ref + "' ссылается на неизвестный отрезок: " + dimension.Target;
            return false;
          }

          double[] start;
          double[] end;
          if (!pointCoords.TryGetValue(FindSegmentStart(dsl, dimension.Target), out start)
              || !pointCoords.TryGetValue(FindSegmentEnd(dsl, dimension.Target), out end))
          {
            error = "размер '" + dimension.Ref + "': у отрезка не найдены концевые точки";
            return false;
          }

          if (!TryAddDimension(doc, dimension.Ref, segment, start, end, valueMeters, out error))
            return false;

          continue;
        }

        if (string.Equals(dimension.Kind, CadReplayGeometryRules.DistanceDimensionKind, StringComparison.OrdinalIgnoreCase))
        {
          if (dimension.Targets.Count != 2)
          {
            error = "размер '" + dimension.Ref + "': distance требует две точки";
            return false;
          }

          string firstPointRef = dimension.Targets[0] ?? string.Empty;
          string secondPointRef = dimension.Targets[1] ?? string.Empty;
          double[] first;
          double[] second;
          if (!pointCoords.TryGetValue(firstPointRef, out first)
              || !pointCoords.TryGetValue(secondPointRef, out second))
          {
            error = "размер '" + dimension.Ref + "' ссылается на неизвестную точку";
            return false;
          }

          // Правило DSL (§3.3): если точки — концы существующего отрезка, размерируем сам
          // отрезок (размер по выделенному сегменту ставится надёжнее пары точек).
          CadSketchSegment linkedSegment;
          if (CadReplayGeometryRules.TryFindSegmentForPoints(dsl.Segments, firstPointRef, secondPointRef, out linkedSegment))
          {
            SketchSegment swSegment;
            double[] segmentStart;
            double[] segmentEnd;
            if (segments.TryGetValue(linkedSegment.Ref ?? string.Empty, out swSegment)
                && pointCoords.TryGetValue(linkedSegment.Start, out segmentStart)
                && pointCoords.TryGetValue(linkedSegment.End, out segmentEnd))
            {
              if (!TryAddDimension(doc, dimension.Ref, swSegment, segmentStart, segmentEnd, valueMeters, out error))
                return false;

              continue;
            }
          }

          SketchPoint pointA = FindSketchPoint(sketch, first[0], first[1]);
          SketchPoint pointB = FindSketchPoint(sketch, second[0], second[1]);
          if (pointA == null || pointB == null)
          {
            error = "размер '" + dimension.Ref + "': точки не найдены в эскизе SolidWorks";
            return false;
          }

          doc.ClearSelection2(true);
          if (!pointA.Select2(false, 0) || !pointB.Select2(true, 0))
          {
            error = "размер '" + dimension.Ref + "': не удалось выделить точки для расстояния";
            return false;
          }

          if (!TryCreateDimension(doc, first, second, dimension.Ref, valueMeters, out error))
            return false;

          continue;
        }

        if (string.Equals(dimension.Kind, CadReplayGeometryRules.RadiusDimensionKind, StringComparison.OrdinalIgnoreCase)
            || string.Equals(dimension.Kind, CadReplayGeometryRules.DiameterDimensionKind, StringComparison.OrdinalIgnoreCase))
        {
          // Радиус дуги и диаметр окружности (случай 148): одинаковый путь — выделение
          // сегмента + AddRadialDimension2. Для окружности SolidWorks создаёт диаметральный
          // размер, поэтому вид выставляется явно через IDisplayDimension.Diametric
          // (случай 149: без этого радиальный размер на окружности получал значение как
          // диаметр — радиус выходил в 2 раза меньше).
          SketchSegment segment;
          if (!segments.TryGetValue(dimension.Target ?? string.Empty, out segment))
          {
            error = "размер '" + dimension.Ref + "' ссылается на неизвестный сегмент: " + dimension.Target;
            return false;
          }

          CadSketchSegment dslSegment = null;
          foreach (CadSketchSegment candidate in dsl.Segments)
          {
            if (candidate != null && string.Equals(candidate.Ref, dimension.Target, StringComparison.Ordinal))
            {
              dslSegment = candidate;
              break;
            }
          }

          bool isCircle = dslSegment != null && dslSegment.Kind == CadSegmentKind.Circle;
          bool isDiameter = string.Equals(dimension.Kind, CadReplayGeometryRules.DiameterDimensionKind, StringComparison.OrdinalIgnoreCase);

          if (!TryAddRadialDimension(doc, segment, dimension.Ref, valueMeters, isCircle, isDiameter, out error))
            return false;

          continue;
        }

        if (string.Equals(dimension.Kind, CadReplayGeometryRules.LineDistanceDimensionKind, StringComparison.OrdinalIgnoreCase))
        {
          // Случай 140: расстояние между двумя параллельными отрезками (стороны пластины).
          // Цели — два отрезка; реплей выделяет оба и создаёт линейный размер между ними.
          if (dimension.Targets.Count != 2)
          {
            error = "размер '" + dimension.Ref + "': line_distance требует два отрезка";
            return false;
          }

          SketchSegment segA;
          SketchSegment segB;
          if (!segments.TryGetValue(dimension.Targets[0] ?? string.Empty, out segA)
              || !segments.TryGetValue(dimension.Targets[1] ?? string.Empty, out segB))
          {
            error = "размер '" + dimension.Ref + "' ссылается на неизвестный отрезок";
            return false;
          }

          double[] aStart;
          double[] aEnd;
          double[] bStart;
          double[] bEnd;
          if (!pointCoords.TryGetValue(FindSegmentStart(dsl, dimension.Targets[0]), out aStart)
              || !pointCoords.TryGetValue(FindSegmentEnd(dsl, dimension.Targets[0]), out aEnd)
              || !pointCoords.TryGetValue(FindSegmentStart(dsl, dimension.Targets[1]), out bStart)
              || !pointCoords.TryGetValue(FindSegmentEnd(dsl, dimension.Targets[1]), out bEnd))
          {
            error = "размер '" + dimension.Ref + "': у отрезков не найдены концевые точки";
            return false;
          }

          if (!TryAddLineDistanceDimension(
                  doc, segA, segB, aStart, aEnd, bStart, bEnd,
                  dimension.Ref, valueMeters, out error))
            return false;

          continue;
        }

        if (string.Equals(dimension.Kind, CadReplayGeometryRules.AngleDimensionKind, StringComparison.OrdinalIgnoreCase))
        {
          // Случай 145: угловой размер между двумя непараллельными отрезками.
          // В DSL значение хранится в градусах; SystemValue углового размера — в радианах.
          if (dimension.Targets.Count != 2)
          {
            error = "размер '" + dimension.Ref + "': angle требует два отрезка";
            return false;
          }

          SketchSegment segA;
          SketchSegment segB;
          if (!segments.TryGetValue(dimension.Targets[0] ?? string.Empty, out segA)
              || !segments.TryGetValue(dimension.Targets[1] ?? string.Empty, out segB))
          {
            error = "размер '" + dimension.Ref + "' ссылается на неизвестный отрезок";
            return false;
          }

          double[] aStart;
          double[] aEnd;
          double[] bStart;
          double[] bEnd;
          if (!pointCoords.TryGetValue(FindSegmentStart(dsl, dimension.Targets[0]), out aStart)
              || !pointCoords.TryGetValue(FindSegmentEnd(dsl, dimension.Targets[0]), out aEnd)
              || !pointCoords.TryGetValue(FindSegmentStart(dsl, dimension.Targets[1]), out bStart)
              || !pointCoords.TryGetValue(FindSegmentEnd(dsl, dimension.Targets[1]), out bEnd))
          {
            error = "размер '" + dimension.Ref + "': у отрезков не найдены концевые точки";
            return false;
          }

          double valueRadians = CadReplayGeometryRules.DegreesToRadians(valueMm);
          if (!TryAddAngleDimension(
                  doc, segA, segB, aStart, aEnd, bStart, bEnd,
                  dimension.Ref, valueRadians, out error))
            return false;

          continue;
        }

        if (string.Equals(dimension.Kind, CadReplayGeometryRules.PointLineDistanceDimensionKind, StringComparison.OrdinalIgnoreCase))
        {
          // Случай 145: расстояние от точки до отрезка. Цели — ref точки и ref отрезка
          // (порядок не важен; SolidWorks отдаёт пару в своём порядке attached-сущностей).
          if (dimension.Targets.Count != 2)
          {
            error = "размер '" + dimension.Ref + "': point_line_distance требует точку и отрезок";
            return false;
          }

          string pointRef = null;
          string lineRef = null;
          foreach (string target in dimension.Targets)
          {
            if (pointCoords.ContainsKey(target ?? string.Empty))
              pointRef = target;
            else if (segments.ContainsKey(target ?? string.Empty))
              lineRef = target;
          }

          if (string.IsNullOrEmpty(pointRef) || string.IsNullOrEmpty(lineRef))
          {
            error = "размер '" + dimension.Ref + "': point_line_distance требует точку и отрезок";
            return false;
          }

          double[] pointCoordsMeters;
          pointCoords.TryGetValue(pointRef, out pointCoordsMeters);
          SketchPoint point = FindSketchPoint(sketch, pointCoordsMeters[0], pointCoordsMeters[1]);
          if (point == null)
          {
            error = "размер '" + dimension.Ref + "': точка не найдена в эскизе SolidWorks";
            return false;
          }

          SketchSegment segment = segments[lineRef];
          double[] lineStart;
          double[] lineEnd;
          if (!pointCoords.TryGetValue(FindSegmentStart(dsl, lineRef), out lineStart)
              || !pointCoords.TryGetValue(FindSegmentEnd(dsl, lineRef), out lineEnd))
          {
            error = "размер '" + dimension.Ref + "': у отрезка не найдены концевые точки";
            return false;
          }

          if (!TryAddPointLineDistanceDimension(
                  doc, point, segment, pointCoordsMeters, lineStart, lineEnd,
                  dimension.Ref, valueMeters, out error))
            return false;

          continue;
        }

        if (string.Equals(dimension.Kind, CadReplayGeometryRules.PointEdgeDistanceDimensionKind, StringComparison.OrdinalIgnoreCase))
        {
          // Случай 148: расстояние от точки эскиза до кромки тела. Цели — ref точки и
          // токен кромки edge:x1,y1,z1;x2,y2,z2 (кромка вне эскиза, ищется перебором рёбер).
          if (dimension.Targets.Count != 2)
          {
            error = "размер '" + dimension.Ref + "': point_edge_distance требует точку и кромку";
            return false;
          }

          string pointRef = dimension.Targets[0] ?? string.Empty;
          double[] pointCoordsMeters;
          if (!pointCoords.TryGetValue(pointRef, out pointCoordsMeters))
          {
            error = "размер '" + dimension.Ref + "' ссылается на неизвестную точку: " + pointRef;
            return false;
          }

          SketchPoint point = FindSketchPoint(sketch, pointCoordsMeters[0], pointCoordsMeters[1]);
          if (point == null)
          {
            error = "размер '" + dimension.Ref + "': точка не найдена в эскизе SolidWorks";
            return false;
          }

          double[] edgeCoordsMm;
          if (!CadReplayGeometryRules.TryParseEdgeToken(dimension.Targets[1], out edgeCoordsMm))
          {
            error = "размер '" + dimension.Ref + "': некорректный токен кромки: " + dimension.Targets[1];
            return false;
          }

          // Случай 150: кромка ищется сначала точно, затем по проекции на плоскость
          // эскиза (эскиз может быть на опорной плоскости, а кромка — на грани тела).
          double sketchPlaneZMm = 0d;
          double[] faceNormalForZ;
          double[] facePointMmForZ;
          if (CadReplayGeometryRules.TryParseFacePlaneToken(
                  dsl.Plane, out faceNormalForZ, out facePointMmForZ))
            sketchPlaneZMm = facePointMmForZ[2];

          List<Edge> edgeCandidates = FindModelEdgeCandidates(doc, edgeCoordsMm, sketchPlaneZMm);
          if (edgeCandidates.Count == 0)
          {
            error = "размер '" + dimension.Ref + "': кромка не найдена в модели SolidWorks";
            return false;
          }

          Edge edge = edgeCandidates[0];

          if (!TryAddPointEdgeDistanceDimension(
                  doc, point, edge, pointCoordsMeters,
                  dimension.Ref, valueMeters, out error))
            return false;

          continue;
        }

        error = "неизвестный вид размера: " + dimension.Kind;
        return false;
      }

      return true;
    }

    /// <summary>
    /// Создаёт угловой размер между двумя отрезками (случай 145) и задаёт его значение:
    /// оба отрезка выделяются, затем <c>AddDimension2</c> (SolidWorks по выделению двух
    /// непараллельных линий создаёт угловой размер), значение задаётся в радианах.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="segA">Первый отрезок эскиза.</param>
    /// <param name="segB">Второй отрезок эскиза.</param>
    /// <param name="aStart">Начало отрезка A, метры.</param>
    /// <param name="aEnd">Конец отрезка A, метры.</param>
    /// <param name="bStart">Начало отрезка B, метры.</param>
    /// <param name="bEnd">Конец отрезка B, метры.</param>
    /// <param name="dimensionRef">Имя размера в логе (для сообщения об ошибке).</param>
    /// <param name="valueRadians">Значение угла в радианах.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если размер создан и задан.</returns>
    private static bool TryAddAngleDimension(
        ModelDoc2 doc,
        SketchSegment segA,
        SketchSegment segB,
        double[] aStart,
        double[] aEnd,
        double[] bStart,
        double[] bEnd,
        string dimensionRef,
        double valueRadians,
        out string error)
    {
      error = null;
      doc.ClearSelection2(true);
      if (!segA.Select2(false, 0) || !segB.Select2(true, 0))
      {
        error = "размер '" + dimensionRef + "': не удалось выделить отрезки для углового размера";
        return false;
      }

      // Точка постановки углового размера — середина между серединами отрезков.
      double placementX = (aStart[0] + aEnd[0] + bStart[0] + bEnd[0]) / 4d;
      double placementY = (aStart[1] + aEnd[1] + bStart[1] + bEnd[1]) / 4d;

      DisplayDimension display = null;
      try
      {
        display = doc.AddDimension2(placementX, placementY, 0d) as DisplayDimension;
      }
      catch
      {
        display = null;
      }

      if (display == null)
      {
        error = "размер '" + dimensionRef + "': AddDimension2 не создал угловой размер";
        return false;
      }

      return TryAssignDimensionValue(display, dimensionRef, valueRadians, out error);
    }

    /// <summary>
    /// Создаёт размер «расстояние от точки до отрезка» (случай 145) и задаёт его значение:
    /// выделяются точка и отрезок, затем <c>AddDimension2</c>; при неудаче — горизонтальный
    /// или вертикальный размер по направлению от точки к отрезку.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="point">Точка эскиза.</param>
    /// <param name="segment">Отрезок эскиза.</param>
    /// <param name="pointCoordsMeters">Координаты точки, метры.</param>
    /// <param name="lineStart">Начало отрезка, метры.</param>
    /// <param name="lineEnd">Конец отрезка, метры.</param>
    /// <param name="dimensionRef">Имя размера в логе (для сообщения об ошибке).</param>
    /// <param name="valueMeters">Значение размера в метрах.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если размер создан и задан.</returns>
    private static bool TryAddPointLineDistanceDimension(
        ModelDoc2 doc,
        SketchPoint point,
        SketchSegment segment,
        double[] pointCoordsMeters,
        double[] lineStart,
        double[] lineEnd,
        string dimensionRef,
        double valueMeters,
        out string error)
    {
      error = null;
      doc.ClearSelection2(true);
      if (!point.Select2(false, 0) || !segment.Select2(true, 0))
      {
        error = "размер '" + dimensionRef + "': не удалось выделить точку и отрезок";
        return false;
      }

      double placementX = (pointCoordsMeters[0] + lineStart[0] + lineEnd[0]) / 3d;
      double placementY = (pointCoordsMeters[1] + lineStart[1] + lineEnd[1]) / 3d;
      int direction = CadReplayGeometryRules.ResolveDimensionDirection(
          pointCoordsMeters[0], pointCoordsMeters[1], lineStart[0], lineStart[1]);

      DisplayDimension display = TryCreateDisplayDimension(doc, placementX, placementY, direction);
      if (display == null)
      {
        error = "размер '" + dimensionRef + "': AddDimension не создал размер от точки до отрезка";
        return false;
      }

      return TryAssignDimensionValue(display, dimensionRef, valueMeters, out error);
    }

    /// <summary>
    /// Создаёт размер «расстояние от точки эскиза до кромки тела» (случай 148) и задаёт его
    /// значение: выделяются точка эскиза и кромка (<c>IEntity.Select4</c>), затем
    /// <c>AddDimension</c>/<c>AddDimension2</c> (с направлением и без), затем <c>SystemValue</c>.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="point">Точка эскиза.</param>
    /// <param name="edge">Кромка тела (<c>IEdge</c>).</param>
    /// <param name="pointCoordsMeters">Координаты точки эскиза, метры.</param>
    /// <param name="dimensionRef">Имя размера в логе (для сообщения об ошибке).</param>
    /// <param name="valueMeters">Значение размера в метрах.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если размер создан и задан.</returns>
    private static bool TryAddPointEdgeDistanceDimension(
        ModelDoc2 doc,
        SketchPoint point,
        Edge edge,
        double[] pointCoordsMeters,
        string dimensionRef,
        double valueMeters,
        out string error)
    {
      error = null;
      doc.ClearSelection2(true);
      if (!point.Select2(false, 0))
      {
        error = "размер '" + dimensionRef + "': не удалось выделить точку для расстояния до кромки";
        return false;
      }

      var entity = edge as Entity;
      if (entity == null || !entity.Select4(true, null))
      {
        error = "размер '" + dimensionRef + "': не удалось выделить кромку для расстояния до точки";
        return false;
      }

      // Точка постановки — со смещением от точки: точка на размерируемой геометрии даёт
      // AddDimension2 = null (см. DimensionPlacementOffsetMeters).
      double placementX = pointCoordsMeters[0] + CadReplayGeometryRules.DimensionPlacementOffsetMeters;
      double placementY = pointCoordsMeters[1] + CadReplayGeometryRules.DimensionPlacementOffsetMeters;

      DisplayDimension display = TryCreateDisplayDimension(doc, placementX, placementY, 0);
      if (display == null)
        display = TryCreateDisplayDimension(doc, placementX, placementY, 1);

      if (display == null)
      {
        error = "размер '" + dimensionRef + "': AddDimension не создал размер от точки до кромки";
        return false;
      }

      return TryAssignDimensionValue(display, dimensionRef, valueMeters, out error);
    }

    /// <summary>
    /// Ищет кромки тела SolidWorks по записанным координатам концов (мм) — случай 148:
    /// кромка вне эскиза, поэтому ищется перебором тел и их рёбер (<c>GetBodies2</c> →
    /// <c>GetEdges</c> → <c>GetStartVertex/GetEndVertex</c> → <c>Vertex.GetPoint</c>),
    /// порядок концов не важен.
    /// </summary>
    /// <remarks>
    /// Случай 150: в обучении эскиз отверстия мог быть построен на грани тела (кромка
    /// лежит в плоскости эскиза), а реплей строит эскиз на передней плоскости — та же
    /// кромка оказывается в <c>ModelEdgeMatchToleranceMm</c> по X/Y, но не по Z, и точное
    /// сравнение её не находило. Поэтому сначала собираются точные совпадения, затем
    /// совпадения по проекции на плоскость эскиза (кромка, параллельная этой плоскости),
    /// упорядоченные по близости к плоскости эскиза.
    /// </remarks>
    /// <param name="doc">Документ детали.</param>
    /// <param name="edgeCoordsMm">Координаты концов кромки, мм (<c>[x1, y1, z1, x2, y2, z2]</c>).</param>
    /// <param name="sketchPlaneZMm">Координата Z плоскости эскиза, мм.</param>
    /// <returns>Кромки-кандидаты: сначала точные совпадения, затем совпадения по проекции.</returns>
    private static List<Edge> FindModelEdgeCandidates(ModelDoc2 doc, double[] edgeCoordsMm, double sketchPlaneZMm)
    {
      var result = new List<Edge>();
      if (doc == null || edgeCoordsMm == null || edgeCoordsMm.Length < CadReplayGeometryRules.EdgeTokenCoordCount)
        return result;

      var part = doc as PartDoc;
      if (part == null)
        return result;

      object[] bodies;
      try
      {
        bodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true) as object[];
      }
      catch
      {
        return result;
      }

      if (bodies == null)
        return result;

      var exact = new List<Edge>();
      var projected = new List<KeyValuePair<Edge, double>>();
      double tolerance = CadReplayGeometryRules.ModelEdgeMatchToleranceMm;

      // Диагностика (случай 153): сколько рёбер просмотрено и какие координаты ищутся.
      int scannedEdges = 0;

      foreach (object bodyObj in bodies)
      {
        var body = bodyObj as Body2;
        if (body == null)
          continue;

        object[] edges;
        try
        {
          edges = body.GetEdges() as object[];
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

          double[] coords;
          if (!CadSolidEdgeReader.TryGetEdgeEndsMm(edge, out coords))
            continue;

          scannedEdges++;

          if (EdgeEndsMatch(edgeCoordsMm, coords))
          {
            exact.Add(edge);
            continue;
          }

          // Кромка параллельна плоскости эскиза (оба конца на одной Z) — сравниваем
          // проекцию: X/Y концов; расстояние до плоскости эскиза — приоритет.
          if (Math.Abs(coords[2] - coords[5]) > tolerance)
            continue;

          if (EdgeEndsMatchProjected(edgeCoordsMm, coords))
            projected.Add(new KeyValuePair<Edge, double>(edge, Math.Abs(coords[2] - sketchPlaneZMm)));
        }
      }

      result.AddRange(exact);
      projected.Sort(delegate(KeyValuePair<Edge, double> left, KeyValuePair<Edge, double> right)
      {
        return left.Value.CompareTo(right.Value);
      });

      foreach (KeyValuePair<Edge, double> candidate in projected)
        result.Add(candidate.Key);

      // Диагностика (случай 153): найдено ли совпадение и с чем сравнивали.
      Logger.Info(
          "CadReplay: поиск кромки — ищем [" + FormatMm(edgeCoordsMm) + "], рёбер просмотрено "
          + scannedEdges.ToString() + ", точных=" + exact.Count.ToString()
          + ", по проекции=" + projected.Count.ToString() + ", всего=" + result.Count.ToString());

      return result;
    }

    /// <summary>
    /// Формирует координаты концов кромки для лога (мм).
    /// </summary>
    /// <param name="coordsMm">Координаты <c>[x1, y1, z1, x2, y2, z2]</c>.</param>
    /// <returns>Строка для лога.</returns>
    private static string FormatMm(double[] coordsMm)
    {
      if (coordsMm == null || coordsMm.Length < CadReplayGeometryRules.EdgeTokenCoordCount)
        return string.Empty;

      var ci = System.Globalization.CultureInfo.InvariantCulture;
      return string.Join(",", new List<string>
      {
        coordsMm[0].ToString("0.###", ci),
        coordsMm[1].ToString("0.###", ci),
        coordsMm[2].ToString("0.###", ci),
        coordsMm[3].ToString("0.###", ci),
        coordsMm[4].ToString("0.###", ci),
        coordsMm[5].ToString("0.###", ci)
      }.ToArray());
    }

    /// <summary>
    /// Совпадают ли концы кромки SolidWorks с записанными координатами (мм, допуск
    /// <see cref="CadReplayGeometryRules.ModelEdgeMatchToleranceMm"/>); порядок концов не важен.
    /// </summary>
    private static bool EdgeEndsMatch(double[] expectedMm, double[] actualMm)
    {
      double tolerance = CadReplayGeometryRules.ModelEdgeMatchToleranceMm;

      bool direct = Math.Abs(actualMm[0] - expectedMm[0]) <= tolerance
          && Math.Abs(actualMm[1] - expectedMm[1]) <= tolerance
          && Math.Abs(actualMm[2] - expectedMm[2]) <= tolerance
          && Math.Abs(actualMm[3] - expectedMm[3]) <= tolerance
          && Math.Abs(actualMm[4] - expectedMm[4]) <= tolerance
          && Math.Abs(actualMm[5] - expectedMm[5]) <= tolerance;

      bool reverse = Math.Abs(actualMm[0] - expectedMm[3]) <= tolerance
          && Math.Abs(actualMm[1] - expectedMm[4]) <= tolerance
          && Math.Abs(actualMm[2] - expectedMm[5]) <= tolerance
          && Math.Abs(actualMm[3] - expectedMm[0]) <= tolerance
          && Math.Abs(actualMm[4] - expectedMm[1]) <= tolerance
          && Math.Abs(actualMm[5] - expectedMm[2]) <= tolerance;

      return direct || reverse;
    }

    /// <summary>
    /// Ищет грань тела SolidWorks по плоскости (нормаль + точка, мм) — случай 150:
    /// эскиз, записанный на грани, при реплее строится на той же грани. Перебираются
    /// тела и их плоские грани (<c>GetBodies2</c> → <c>GetFaces</c> → <c>IFace2.GetSurface</c>
    /// → <c>ISurface.IsPlane</c> → <c>PlaneParams</c>), сравниваются нормаль и расстояние
    /// между плоскостями (<see cref="CadReplayGeometryRules.FacePlaneMatches"/>).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="normal">Нормаль плоскости из токена.</param>
    /// <param name="pointMm">Точка на плоскости из токена, мм.</param>
    /// <returns>Грань либо <c>null</c>.</returns>
    private static Face2 TryFindModelFace(ModelDoc2 doc, double[] normal, double[] pointMm)
    {
      if (doc == null || normal == null || pointMm == null)
        return null;

      var part = doc as PartDoc;
      if (part == null)
        return null;

      object[] bodies;
      try
      {
        bodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true) as object[];
      }
      catch
      {
        return null;
      }

      if (bodies == null)
        return null;

      foreach (object bodyObj in bodies)
      {
        var body = bodyObj as Body2;
        if (body == null)
          continue;

        object[] faces;
        try
        {
          faces = body.GetFaces() as object[];
        }
        catch
        {
          continue;
        }

        if (faces == null)
          continue;

        foreach (object faceObj in faces)
        {
          var face = faceObj as Face2;
          if (face == null)
            continue;

          double[] faceNormal;
          double[] facePointMm;
          if (!TryReadFacePlaneMm(face, out faceNormal, out facePointMm))
            continue;

          if (CadReplayGeometryRules.FacePlaneMatches(normal, pointMm, faceNormal, facePointMm))
            return face;
        }
      }

      return null;
    }

    /// <summary>
    /// Читает плоскость грани SolidWorks в мм: <c>ISurface.IsPlane</c> → <c>PlaneParams</c>
    /// (нормаль и точка в метрах).
    /// </summary>
    /// <param name="face">Грань (<c>IFace2</c>).</param>
    /// <param name="normal">Нормаль плоскости.</param>
    /// <param name="pointMm">Точка на плоскости, мм.</param>
    /// <returns><c>true</c>, если грань плоская и параметры прочитаны.</returns>
    private static bool TryReadFacePlaneMm(Face2 face, out double[] normal, out double[] pointMm)
    {
      normal = null;
      pointMm = null;
      if (face == null)
        return false;

      try
      {
        var surface = face.GetSurface() as Surface;
        if (surface == null || !surface.IsPlane())
          return false;

        var raw = surface.PlaneParams as double[];
        if (raw == null || raw.Length < 6)
          return false;

        normal = new[] { raw[0], raw[1], raw[2] };
        pointMm = new[] { raw[3] * 1000d, raw[4] * 1000d, raw[5] * 1000d };
        return true;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Совпадают ли концы кромки SolidWorks с записанными координатами по X/Y (Z не
    /// сравнивается) — кромка, отстоящая от плоскости эскиза (случай 150).
    /// </summary>
    private static bool EdgeEndsMatchProjected(double[] expectedMm, double[] actualMm)
    {
      double tolerance = CadReplayGeometryRules.ModelEdgeMatchToleranceMm;

      bool direct = Math.Abs(actualMm[0] - expectedMm[0]) <= tolerance
          && Math.Abs(actualMm[1] - expectedMm[1]) <= tolerance
          && Math.Abs(actualMm[3] - expectedMm[3]) <= tolerance
          && Math.Abs(actualMm[4] - expectedMm[4]) <= tolerance;

      bool reverse = Math.Abs(actualMm[0] - expectedMm[3]) <= tolerance
          && Math.Abs(actualMm[1] - expectedMm[4]) <= tolerance
          && Math.Abs(actualMm[3] - expectedMm[0]) <= tolerance
          && Math.Abs(actualMm[4] - expectedMm[1]) <= tolerance;

      return direct || reverse;
    }

    /// <summary>
    /// Создаёт линейный размер отрезка и задаёт его значение. Порядок вызовов повторяет
    /// макрос-эталон SolidWorks: сначала <c>AddDimension2</c> (документный метод, возвращает
    /// <c>DisplayDimension</c>), при неудаче — <c>AddDimension</c> с направлением.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="dimensionRef">Имя размера в логе (для сообщения об ошибке).</param>
    /// <param name="segment">Отрезок эскиза.</param>
    /// <param name="start">Координаты начала отрезка, метры.</param>
    /// <param name="end">Координаты конца отрезка, метры.</param>
    /// <param name="valueMeters">Значение размера в метрах.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если размер создан и задан.</returns>
    private static bool TryAddDimension(
        ModelDoc2 doc,
        string dimensionRef,
        SketchSegment segment,
        double[] start,
        double[] end,
        double valueMeters,
        out string error)
    {
      error = null;
      doc.ClearSelection2(true);
      if (!segment.Select2(false, 0))
      {
        error = "размер '" + dimensionRef + "': не удалось выделить отрезок";
        return false;
      }

      double placementX;
      double placementY;
      CadReplayGeometryRules.ResolveDimensionPlacementPoint(start[0], start[1], end[0], end[1], out placementX, out placementY);
      int direction = CadReplayGeometryRules.ResolveDimensionDirection(start[0], start[1], end[0], end[1]);

      DisplayDimension display = TryCreateDisplayDimension(doc, placementX, placementY, direction);
      if (display == null)
      {
        error = "размер '" + dimensionRef + "': AddDimension не создал размер (направление="
            + direction.ToString() + ")";
        return false;
      }

      return TryAssignDimensionValue(display, dimensionRef, valueMeters, out error);
    }

    /// <summary>
    /// Создаёт радиальный/диаметральный размер и задаёт его значение: выделение сегмента
    /// + <c>AddRadialDimension2</c> (порядок — как в макросе-эталоне SolidWorks:
    /// <c>SelectByID2</c> дуги → <c>AddRadialDimension2</c>), затем <c>SystemValue</c>.
    /// Для окружности вид размера выставляется явно через <c>IDisplayDimension.Diametric</c>
    /// (случай 149): <c>AddRadialDimension2</c> на окружности создаёт диаметральный размер,
    /// и радиальный размер получал бы значение как диаметр (радиус в 2 раза меньше).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="segment">Сегмент эскиза (дуга или окружность).</param>
    /// <param name="dimensionRef">Имя размера в логе (для сообщения об ошибке).</param>
    /// <param name="valueMeters">Значение размера в метрах (радиус для <c>radius</c>, диаметр для <c>diameter</c>).</param>
    /// <param name="isCircle"><c>true</c>, если цель — окружность (а не дуга).</param>
    /// <param name="isDiameter"><c>true</c>, если размер должен быть диаметральным.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если размер создан и задан.</returns>
    private static bool TryAddRadialDimension(
        ModelDoc2 doc,
        SketchSegment segment,
        string dimensionRef,
        double valueMeters,
        bool isCircle,
        bool isDiameter,
        out string error)
    {
      error = null;
      doc.ClearSelection2(true);
      if (!segment.Select2(false, 0))
      {
        error = "размер '" + dimensionRef + "': не удалось выделить дугу";
        return false;
      }

      DisplayDimension display = null;
      try
      {
        // IModelDoc2.AddRadialDimension2(x, y, z) — радиальный размер по выделенной дуге.
        display = doc.AddRadialDimension2(0d, 0d, 0d) as DisplayDimension;
      }
      catch
      {
        display = null;
      }

      if (display == null)
      {
        error = "размер '" + dimensionRef + "': AddRadialDimension2 не создал радиусный размер";
        return false;
      }

      if (isCircle)
      {
        try
        {
          var displayInterface = display as IDisplayDimension;
          if (displayInterface != null)
            displayInterface.Diametric = isDiameter;
        }
        catch
        {
          // Вид не переключился — значение всё равно присвоится по SystemValue.
        }
      }

      return TryAssignDimensionValue(display, dimensionRef, valueMeters, out error);
    }

    /// <summary>
    /// Создаёт размер «расстояние между двумя параллельными отрезками» (<see cref="CadReplayGeometryRules.LineDistanceDimensionKind"/>)
    /// и задаёт его значение: выделяются ОБА отрезка, затем линейный размер по выделению
    /// (<see cref="CadReplayGeometryRules.ResolveLineDistancePlacement"/> задаёт точку постановки
    /// и направление), затем <c>SystemValue</c>. Порядок — как в макросе-эталоне SolidWorks
    /// (два выделенных параллельных отрезка → линейный размер между ними).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="segA">Первый отрезок эскиза.</param>
    /// <param name="segB">Второй отрезок эскиза.</param>
    /// <param name="aStart">Концы отрезка A, метры.</param>
    /// <param name="aEnd">Конец отрезка A, метры.</param>
    /// <param name="bStart">Концы отрезка B, метры.</param>
    /// <param name="bEnd">Конец отрезка B, метры.</param>
    /// <param name="dimensionRef">Имя размера в логе (для сообщения об ошибке).</param>
    /// <param name="valueMeters">Значение размера в метрах.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если размер создан и задан.</returns>
    private static bool TryAddLineDistanceDimension(
        ModelDoc2 doc,
        SketchSegment segA,
        SketchSegment segB,
        double[] aStart,
        double[] aEnd,
        double[] bStart,
        double[] bEnd,
        string dimensionRef,
        double valueMeters,
        out string error)
    {
      error = null;
      doc.ClearSelection2(true);
      if (!segA.Select2(false, 0) || !segB.Select2(true, 0))
      {
        error = "размер '" + dimensionRef + "': не удалось выделить отрезки для расстояния";
        return false;
      }

      double placementX;
      double placementY;
      int direction;
      CadReplayGeometryRules.ResolveLineDistancePlacement(
          aStart[0], aStart[1], aEnd[0], aEnd[1],
          bStart[0], bStart[1], bEnd[0], bEnd[1],
          out placementX, out placementY, out direction);

      DisplayDimension display = TryCreateDisplayDimension(doc, placementX, placementY, direction);
      if (display == null)
      {
        error = "размер '" + dimensionRef + "': AddDimension не создал размер между отрезками (направление="
            + direction.ToString() + ")";
        return false;
      }

      return TryAssignDimensionValue(display, dimensionRef, valueMeters, out error);
    }

    /// <summary>
    /// Создаёт размер по текущему выделению (две точки эскиза) в точке постановки
    /// и с направлением по преобладающей оси, затем задаёт системное значение.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="first">Координаты первой точки, метры.</param>
    /// <param name="second">Координаты второй точки, метры.</param>
    /// <param name="dimensionRef">Имя размера в логе (для сообщения об ошибке).</param>
    /// <param name="valueMeters">Значение размера в метрах.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если размер создан и задан.</returns>
    private static bool TryCreateDimension(
        ModelDoc2 doc,
        double[] first,
        double[] second,
        string dimensionRef,
        double valueMeters,
        out string error)
    {
      error = null;
      double placementX;
      double placementY;
      CadReplayGeometryRules.ResolveDimensionPlacementPoint(first[0], first[1], second[0], second[1], out placementX, out placementY);
      int direction = CadReplayGeometryRules.ResolveDimensionDirection(first[0], first[1], second[0], second[1]);

      DisplayDimension display = TryCreateDisplayDimension(doc, placementX, placementY, direction);
      if (display == null)
      {
        error = "размер '" + dimensionRef + "': AddDimension не создал размер (направление="
            + direction.ToString() + ")";
        return false;
      }

      return TryAssignDimensionValue(display, dimensionRef, valueMeters, out error);
    }

    /// <summary>
    /// Пытается создать размер по текущему выделению несколькими способами SolidWorks API
    /// (от наиболее употребимого к специализированному): <c>IModelDocExtension.AddDimension</c>,
    /// <c>IModelDoc2.AddDimension2</c>, затем горизонтальный/вертикальный
    /// <c>IModelDoc2.AddHorizontalDimension2</c>/<c>AddVerticalDimension2</c>.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="x">X точки постановки, метры.</param>
    /// <param name="y">Y точки постановки, метры.</param>
    /// <param name="direction">Направление размера (<c>0</c> — горизонтально, <c>1</c> — вертикально).</param>
    /// <returns>Созданный размер либо <c>null</c>.</returns>
    private static DisplayDimension TryCreateDisplayDimension(ModelDoc2 doc, double x, double y, int direction)
    {
      DisplayDimension display = null;

      ModelDocExtension extension = doc.Extension;
      if (extension != null)
        display = extension.AddDimension(x, y, 0d, direction) as DisplayDimension;

      if (display == null)
        display = doc.AddDimension2(x, y, 0d) as DisplayDimension;

      if (display == null)
      {
        display = direction == 0
            ? doc.AddHorizontalDimension2(x, y, 0d) as DisplayDimension
            : doc.AddVerticalDimension2(x, y, 0d) as DisplayDimension;
      }

      return display;
    }

    /// <summary>Задаёт системное значение (метры) созданному размеру.</summary>
    /// <param name="display">Отображаемый размер SolidWorks.</param>
    /// <param name="dimensionRef">Имя размера в логе (для сообщения об ошибке).</param>
    /// <param name="valueMeters">Значение размера в метрах.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если значение задано.</returns>
    private static bool TryAssignDimensionValue(
        DisplayDimension display,
        string dimensionRef,
        double valueMeters,
        out string error)
    {
      error = null;
      var dimension = display.GetDimension() as Dimension;
      if (dimension == null)
      {
        error = "размер '" + dimensionRef + "': не удалось получить Dimension";
        return false;
      }

      dimension.SystemValue = valueMeters;
      return true;
    }

    /// <summary>
    /// Ищет точку эскиза SolidWorks по координатам (допуск — микрон в метрах). Если точки
    /// с такими координатами нет среди <c>GetSketchPoints2</c>, дополнительно перебираются
    /// центры окружностей и дуг (<c>ISketchArc.GetCenterPoint2</c>) — случай 150.
    /// </summary>
    /// <param name="sketch">Активный эскиз.</param>
    /// <param name="x">X в метрах.</param>
    /// <param name="y">Y в метрах.</param>
    /// <returns>Точка эскиза либо <c>null</c>.</returns>
    private static SketchPoint FindSketchPoint(Sketch sketch, double x, double y)
    {
      const double Tolerance = 1e-6;

      SketchPoint nearest = null;
      double nearestDistance = double.MaxValue;

      object raw = sketch.GetSketchPoints2();
      var points = raw as object[];
      if (points != null)
      {
        foreach (object item in points)
        {
          var point = item as SketchPoint;
          if (point == null)
            continue;

          double distance = Math.Abs(point.X - x) + Math.Abs(point.Y - y);
          if (distance < nearestDistance)
          {
            nearestDistance = distance;
            nearest = point;
          }
        }
      }

      if (nearestDistance <= Tolerance)
        return nearest;

      // Центр окружности может не попасть в GetSketchPoints2 (случай 150: размер
      // point_edge_distance от центра окружности не находил точку, эскиз не строился
      // и вырез не исполнялся) — ищем среди центров сегментов-дуг и окружностей.
      object rawSegments = sketch.GetSketchSegments();
      var sketchSegments = rawSegments as object[];
      if (sketchSegments == null)
        return null;

      foreach (object item in sketchSegments)
      {
        var arc = item as SketchArc;
        if (arc == null)
          continue;

        var center = arc.GetCenterPoint2() as SketchPoint;
        if (center == null)
          continue;

        double distance = Math.Abs(center.X - x) + Math.Abs(center.Y - y);
        if (distance < nearestDistance)
        {
          nearestDistance = distance;
          nearest = center;
        }
      }

      return nearestDistance <= Tolerance ? nearest : null;
    }

    /// <summary>
    /// Форматирует точку эскиза в миллиметрах для диагностических сообщений
    /// (<c>(10, 7.5)</c>), независимо от текущей культуры.
    /// </summary>
    /// <param name="pointMeters">Координаты точки в метрах.</param>
    /// <returns>Строка вида <c>(10, 7.5)</c> в миллиметрах.</returns>
    private static string FormatMillimeters(double[] pointMeters)
    {
      if (pointMeters == null || pointMeters.Length < 2)
        return "(?)";

      double x = pointMeters[0] / CadReplayGeometryRules.MetersPerMillimeter;
      double y = pointMeters[1] / CadReplayGeometryRules.MetersPerMillimeter;

      return "("
          + x.ToString("0.###", CultureInfo.InvariantCulture)
          + ", "
          + y.ToString("0.###", CultureInfo.InvariantCulture)
          + ")";
    }

    /// <summary>Возвращает <c>ref</c> начальной точки отрезка по <c>ref</c> отрезка.</summary>
    /// <param name="dsl">DSL эскиза.</param>
    /// <param name="segmentRef">Имя отрезка.</param>
    /// <returns>Имя точки либо <c>null</c>.</returns>
    private static string FindSegmentStart(CadSketchDsl dsl, string segmentRef)
    {
      foreach (CadSketchSegment segment in dsl.Segments)
      {
        if (string.Equals(segment.Ref, segmentRef, StringComparison.Ordinal))
          return segment.Start;
      }

      return null;
    }

    /// <summary>Возвращает <c>ref</c> конечной точки отрезка по <c>ref</c> отрезка.</summary>
    /// <param name="dsl">DSL эскиза.</param>
    /// <param name="segmentRef">Имя отрезка.</param>
    /// <returns>Имя точки либо <c>null</c>.</returns>
    private static string FindSegmentEnd(CadSketchDsl dsl, string segmentRef)
    {
      foreach (CadSketchSegment segment in dsl.Segments)
      {
        if (string.Equals(segment.Ref, segmentRef, StringComparison.Ordinal))
          return segment.End;
      }

      return null;
    }

    /// <summary>
    /// Имя опорной плоскости для <c>SelectByID2</c>: обход дерева фич
    /// (<c>FirstFeature</c>/<c>GetNextFeature</c>), отбор фич с
    /// <c>GetTypeName2() == "RefPlane"</c> и взятие <c>Feature.Name</c> нужной по счёту.
    /// «Каноническое» <c>"*Front Plane"</c> не используется: <c>SelectByID2</c> его не
    /// принимает (имя в дереве локализовано). См. случай 97 <c>DEBUG_CASEBOOK_3.md</c>.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="ordinal">Порядковый номер опорной плоскости (front=0, top=1, right=2).</param>
    /// <param name="planeName">Имя плоскости для <c>SelectByID2</c>.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если плоскость найдена.</returns>
    private static bool TryFindRefPlaneName(
        ModelDoc2 doc,
        int ordinal,
        out string planeName,
        out string error)
    {
      planeName = null;
      error = null;

      var names = new List<string>();
      var typeNames = new List<string>();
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

          names.Add(feature.Name);
          typeNames.Add(typeName);
          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch (Exception ex)
      {
        error = "не удалось перечислить фичи документа: " + ex.Message;
        return false;
      }

      return CadReplayGeometryRules.TryResolveRefPlaneName(
          names,
          typeNames,
          ordinal,
          out planeName,
          out error);
    }

    /// <summary>Выходит из режима эскиза (повторный <c>InsertSketch</c>).</summary>
    /// <param name="doc">Документ детали.</param>
    private static void ExitSketch(ModelDoc2 doc)
    {
      try
      {
        doc.InsertSketch();
      }
      catch (Exception ex)
      {
        Logger.Warning("CadReplay: выход из эскиза — " + ex.Message);
      }
    }

    /// <summary>
    /// Вызывает команду «Полностью определить эскиз» (<c>ISketchManager.FullyDefineSketch</c>)
    /// без диалога: SolidWorks сам проставляет недостающие взаимосвязи (касательность, средняя
    /// точка, совпадение) и размеры. Это автономный механизм доопределения эскиза (случай 142):
    /// пользователь подтвердил, что в живом SolidWorks та же команда с параметрами «все объекты,
    /// взаимосвязи, размеры» делает эскиз чёрным. Вызывается после собственных размеров реплея:
    /// FullyDefineSketch не трогает уже существующие размеры, а недостающие добирает.
    /// </summary>
    /// <param name="doc">Документ детали (активный эскиз должен быть открыт).</param>
    /// <param name="sketchManager">Менеджер эскиза документа.</param>
    private static void TryFullyDefineSketch(ModelDoc2 doc, SketchManager sketchManager)
    {
      if (sketchManager == null)
        return;

      try
      {
        // Все объекты (EntitiesToFullyDefine=true), взаимосвязи (RelationsToApply=1023 —
        // сумма всех типов swSketchFullyDefineRelationType_e) и размеры (UseDimensions=true).
        // Схемы/расположения размеров — дефолты диалога SolidWorks (0).
        int result = sketchManager.FullyDefineSketch(
            true,
            true,
            CadReplayGeometryRules.FullyDefineAllRelations,
            true,
            CadReplayGeometryRules.FullyDefineHorizontalDimScheme,
            null,
            CadReplayGeometryRules.FullyDefineVerticalDimScheme,
            null,
            CadReplayGeometryRules.FullyDefineHorizontalDimPlacement,
            CadReplayGeometryRules.FullyDefineVerticalDimPlacement);
        if (result != 0)
          Logger.Warning("CadReplay: FullyDefineSketch вернул код " + result);
        else
          Logger.Info("CadReplay: FullyDefineSketch применён (все объекты, взаимосвязи, размеры)");
      }
      catch (Exception ex)
      {
        Logger.Warning("CadReplay: FullyDefineSketch не выполнен — " + ex.Message);
      }
    }

    /// <summary>
    /// Строит скругление рёбер готового тела (<c>feature.fillet</c>, случай 153):
    /// выделяются кромки по токенам <c>edges</c> и вызывается <c>FeatureFillet3</c>
    /// (14 параметров) с параметрами макроса-эталона (<c>Options=195</c>).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="record">Запись операции с радиусом и токенами кромок.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns>Признак скругления либо <c>null</c>.</returns>
    private static Feature TryFillet(ModelDoc2 doc, CadLogRecord record, out string error)
    {
      error = null;

      List<Edge> edges;
      if (!TrySelectModelEdges(doc, record, out edges, out error))
        return null;

      double radiusMeters = CadReplayGeometryRules.ToMeters(record.RadiusMm);
      Logger.Info(
          "CadReplay: скругление — radius=" + record.RadiusMm.ToString(System.Globalization.CultureInfo.InvariantCulture)
          + " мм (" + radiusMeters.ToString(System.Globalization.CultureInfo.InvariantCulture) + " м)"
          + ", кромок=" + edges.Count.ToString());

      // Options=195 = Propagate(1) + UniformRadius(2) + AttachEdges(64) + KeepFeatures(128)
      // — тот же набор, что записал макрос-эталон.
      Feature feature = InvokeFillet3(doc, radiusMeters, true) as Feature;
      if (feature != null)
      {
        Logger.Info(
            "CadReplay: скругление построено — " + DescribeFeatureName(feature)
            + ", кромок=" + edges.Count.ToString());
        return feature;
      }

      Logger.Warning(
          "CadReplay: FeatureFillet3 вернул null (radius="
          + record.RadiusMm.ToString(System.Globalization.CultureInfo.InvariantCulture)
          + ", кромок: " + edges.Count.ToString()
          + ") — повтор без массива радиусов");

      feature = InvokeFillet3(doc, radiusMeters, false) as Feature;
      if (feature == null)
        error = "SolidWorks не построил скругление по " + edges.Count.ToString() + " кром(кам)";
      else
        Logger.Info(
            "CadReplay: скругление построено повтором (без массива радиусов) — "
            + DescribeFeatureName(feature));

      return feature;
    }

    /// <summary>Имя фичи для лога (<c>Name2</c>) — диагностика (случай 153).</summary>
    /// <param name="feature">Построенная фича.</param>
    /// <returns>Имя либо <c>string.Empty</c>.</returns>
    private static string DescribeFeatureName(Feature feature)
    {
      if (feature == null)
        return string.Empty;

      try
      {
        return feature.Name ?? string.Empty;
      }
      catch
      {
        return string.Empty;
      }
    }

    /// <summary>
    /// Вызывает <c>FeatureFillet3</c> с выделенными кромками.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="radiusMeters">Радиус в метрах.</param>
    /// <param name="withRadiiArray">
    /// Передавать ли массив радиусов (<c>true</c>) или полагаться на <c>R1</c>/<c>R2</c>.
    /// </param>
    /// <returns>Признак либо <c>null</c>.</returns>
    private static object InvokeFillet3(ModelDoc2 doc, double radiusMeters, bool withRadiiArray)
    {
      object radii = withRadiiArray
          ? new double[] { radiusMeters }
          : null;

      return doc.FeatureManager.FeatureFillet3(
          195,                        // Options — как в макросе-эталоне
          radiusMeters,               // R1
          radiusMeters,               // R2
          0d,                         // Rho
          0,                          // Ftyp — Simple
          0,                          // OverflowType — Default
          0,                          // ConicRhoType — Circular
          radii,                      // Radii
          null,                       // Dist2Arr
          null,                       // RhoArr
          null,                       // SetBackDistances
          null,                       // PointRadiusArray
          null,                       // PointDist2Array
          null);                      // PointRhoArray
    }

    /// <summary>
    /// Строит фаску рёбер готового тела (<c>feature.chamfer</c>, случай 153): кромки
    /// выделяются по токенам <c>edges</c>, затем <c>InsertFeatureChamfer</c>
    /// (8 параметров) с параметрами макроса-эталона (<c>Options=6</c>, тип 1 — угол-расстояние).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="record">Запись операции с шириной, углом и токенами кромок.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns>Признак фаски либо <c>null</c>.</returns>
    private static Feature TryChamfer(ModelDoc2 doc, CadLogRecord record, out string error)
    {
      error = null;

      List<Edge> edges;
      if (!TrySelectModelEdges(doc, record, out edges, out error))
        return null;

      double widthMeters = CadReplayGeometryRules.ToMeters(record.WidthMm);
      Logger.Info(
          "CadReplay: фаска — width=" + record.WidthMm.ToString(System.Globalization.CultureInfo.InvariantCulture)
          + " мм, angle=" + record.AngleRad.ToString(System.Globalization.CultureInfo.InvariantCulture)
          + " рад, кромок=" + edges.Count.ToString());

      // Options=6 = KeepFeature(2) + TangentPropagation(4); ChamferType=1 —
      // «угол-расстояние» (swChamferAngleDistance), как в макросе-эталоне.
      Feature feature = doc.FeatureManager.InsertFeatureChamfer(
          6,                          // Options
          1,                          // ChamferType — угол-расстояние
          widthMeters,                // Width
          record.AngleRad,            // Angle — радианы
          0d,                         // OtherDist
          0d,                         // VertexChamDist1
          0d,                         // VertexChamDist2
          0d) as Feature;             // VertexChamDist3

      if (feature == null)
      {
        error = "SolidWorks не построил фаску по " + edges.Count.ToString() + " кром(кам)";
        Logger.Warning("CadReplay: InsertFeatureChamfer вернул null (" + error + ")");
      }
      else
      {
        Logger.Info(
            "CadReplay: фаска построена — " + DescribeFeatureName(feature)
            + ", кромок=" + edges.Count.ToString());
      }

      return feature;
    }

    /// <summary>
    /// Выделяет кромки тела по токенам <c>edges</c> записи операции (случай 153):
    /// каждая кромка ищется перебором рёбер тел (<see cref="FindModelEdgeCandidates"/>)
    /// и добавляется к выделению (<c>Entity.Select4</c> с накоплением).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="record">Запись операции со списком токенов кромок.</param>
    /// <param name="edges">Сюда добавляются найденные кромки.</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если все кромки найдены и выделены.</returns>
    private static bool TrySelectModelEdges(
        ModelDoc2 doc,
        CadLogRecord record,
        out List<Edge> edges,
        out string error)
    {
      error = null;
      edges = new List<Edge>();
      if (record.EdgeTokens.Count == 0)
      {
        error = "операция '" + record.Op + "': в логе нет кромок";
        return false;
      }

      doc.ClearSelection2(true);
      Logger.Info(
          "CadReplay: выделение кромок '" + record.Op + "' — токенов "
          + record.EdgeTokens.Count.ToString() + ": " + string.Join(" | ", record.EdgeTokens.ToArray()));

      foreach (string token in record.EdgeTokens)
      {
        double[] coords;
        if (!CadReplayGeometryRules.TryParseEdgeToken(token, out coords))
        {
          error = "операция '" + record.Op + "': некорректный токен кромки '" + token + "'";
          return false;
        }

        // Скругление/фаска не привязаны к эскизу, поэтому Z плоскости эскиза не
        // известно: точные совпадения находятся независимо от него, проекционные
        // сортируются по близости к нулевой плоскости (см. FindModelEdgeCandidates).
        List<Edge> candidates = FindModelEdgeCandidates(doc, coords, 0d);
        if (candidates.Count == 0)
        {
          error = "операция '" + record.Op + "': кромка '" + token + "' не найдена в теле модели";
          return false;
        }

        var entity = candidates[0] as Entity;
        if (entity == null || !entity.Select4(true, null))
        {
          error = "операция '" + record.Op + "': кромку '" + token + "' не удалось выделить";
          return false;
        }

        edges.Add(candidates[0]);
      }

      return true;
    }

    /// <summary>
    /// Выдавливает последний построенный эскиз на заданную глубину
    /// (<c>FeatureExtrusion2</c>, 23 параметра).
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="depthMm">Глубина в миллиметрах (игнорируется при <c>throughAll</c>).</param>
    /// <param name="dir">Направление (<c>normal</c>/<c>opposite</c>).</param>
    /// <param name="throughAll">Условие окончания «Насквозь» (<c>depth.expr="through"</c>, случай 152).</param>
    /// <returns>Признак либо <c>null</c>.</returns>
    private static Feature TryExtrude(ModelDoc2 doc, double depthMm, string dir, bool throughAll)
    {
      if (!TrySelectLastSketch(doc, out string selectionError))
      {
        Logger.Warning("CadReplay: FeatureExtrusion2 — профиль не выделен: " + selectionError);
        return null;
      }

      bool dirReverse = CadReplayGeometryRules.ResolveBossDirection(dir);
      double depthMeters = throughAll
          ? 0d
          : CadReplayGeometryRules.ToMeters(depthMm);
      int endCondition = throughAll
          ? CadReplayGeometryRules.ThroughAllEndCondition
          : CadReplayGeometryRules.BlindEndCondition;

      return doc.FeatureManager.FeatureExtrusion2(
          true,                                           // Sd — в одну сторону
          false,                                          // Flip — направление задаёт Dir
          dirReverse,                                     // Dir — реверс дефолта (нормаль эскиза)
          endCondition,                                   // T1 — глубина или «Насквозь»
          0,                                              // T2
          depthMeters,                                    // D1
          0d,                                             // D2
          false, false, false, false,                     // Dchk1, Dchk2, Ddir1, Ddir2
          0d, 0d,                                         // Dang1, Dang2
          false, false, false, false,                     // OffsetReverse1/2, TranslateSurface1/2
          true,                                           // Merge
          false,                                          // UseFeatScope
          true,                                           // UseAutoSelect
          0,                                              // T0
          0d,                                             // StartOffset
          false) as Feature;                              // FlipStartOffset
    }

    /// <summary>
    /// Вырезает последним построенным эскизом на заданную глубину
    /// (<c>FeatureCut3</c>, 26 параметров).
    /// </summary>
    /// <remarks>
    /// Эскиз реплея создаётся на опорной плоскости, а не на грани существующего тела,
    /// поэтому «автоматического» выбора профиля у <c>FeatureCut3</c> нет: профиль обязан
    /// быть выделен заранее (<see cref="TrySelectLastSketch"/>) и передаётся явным
    /// параметром <c>UseFeatScope=false</c>.
    /// <para>
    /// Направление задаёт <c>Dir</c>, а не <c>Flip</c>: у выреза дефолт **противо положению
    /// нормали эскиза**, у бобышки — по нормали, поэтому бит <c>Dir</c> для выреза инверсен
    /// (<see cref="CadReplayGeometryRules.ResolveCutDirection"/>). <c>Flip</c> у <c>FeatureCut3</c>
    /// означает «снимать материал снаружи профиля» и направлением не является. Без этой
    /// инверсии вырез уходил в пустое пространство и API возвращала <c>null</c> при
    /// неизменном объёме (случай 104, <c>DEBUG_CASEBOOK_3.md</c>).
    /// </para>
    /// </remarks>
    /// <param name="doc">Документ детали.</param>
    /// <param name="depthMm">Глубина в миллиметрах (игнорируется при <c>throughAll</c>).</param>
    /// <param name="dir">Направление (<c>normal</c>/<c>opposite</c>).</param>
    /// <param name="throughAll">Условие окончания «Насквозь» (<c>depth.expr="through"</c>, случай 152).</param>
    /// <returns>Признак либо <c>null</c>.</returns>
    /// <remarks>
    /// Случай 151: направление выреза зависит от того, с какой стороны плоскости эскиза
    /// находится материал, а съём пишет <c>dir="normal"</c> без учёта этого. Для выреза на
    /// передней плоскости (случай 104) материал лежит по нормали эскиза, для выреза на грани
    /// тела (случай 150) — по противоположной стороне. Если <c>FeatureCut3</c> вернула
    /// <c>null</c> (достоверный сигнал «вырез ушёл в пустое пространство», случай 104),
    /// выполняется повтор с противоположным битом <c>Dir</c>.
    /// </remarks>
    private static Feature TryCut(ModelDoc2 doc, double depthMm, string dir, bool throughAll)
    {
      bool dirReverse = CadReplayGeometryRules.ResolveCutDirection(dir);
      double depthMeters = throughAll
          ? 0d
          : CadReplayGeometryRules.ToMeters(depthMm);

      Feature feature = InvokeCut3(doc, dirReverse, depthMeters, throughAll, out string selectionError);
      if (feature != null)
        return feature;

      Logger.Warning(
          "CadReplay: FeatureCut3 вернул null (dir=" + dirReverse.ToString()
          + ", depth=" + depthMeters.ToString(System.Globalization.CultureInfo.InvariantCulture)
          + "; профиль: " + selectionError + ") — повтор с противоположным направлением");

      feature = InvokeCut3(doc, !dirReverse, depthMeters, throughAll, out selectionError);
      if (feature == null)
        Logger.Warning(
            "CadReplay: FeatureCut3 вернул null и с противоположным направлением (профиль: "
            + selectionError + ")");

      return feature;
    }

    /// <summary>
    /// Вызывает <c>FeatureCut3</c> с заданным битом <c>Dir</c>: выделяет профиль
    /// (<see cref="TrySelectLastSketch"/>) и выполняет вырез на заданную глубину.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="dirReverse">Бит <c>Dir</c> (<c>true</c> — реверс дефолта выреза).</param>
    /// <param name="depthMeters">Глубина в метрах (0 при «Насквозь»).</param>
    /// <param name="throughAll">Условие окончания «Насквозь» (<c>depth.expr="through"</c>, случай 152).</param>
    /// <param name="selectionError">Описание состояния выделения для диагностики.</param>
    /// <returns>Признак либо <c>null</c>.</returns>
    private static Feature InvokeCut3(ModelDoc2 doc, bool dirReverse, double depthMeters, bool throughAll, out string selectionError)
    {
      if (!TrySelectLastSketch(doc, out selectionError))
        return null;

      int endCondition = throughAll
          ? CadReplayGeometryRules.ThroughAllEndCondition
          : CadReplayGeometryRules.BlindEndCondition;

      return doc.FeatureManager.FeatureCut3(
          true,                                           // Sd — в одну сторону
          false,                                          // Flip — не «снаружи профиля»
          dirReverse,                                     // Dir — реверс дефолта выреза
          endCondition,                                   // T1 — глубина или «Насквозь»
          0,                                              // T2
          depthMeters,                                    // D1
          0d,                                             // D2
          false, false, false, false,                     // Dchk1, Dchk2, Ddir1, Ddir2
          0d, 0d,                                         // Dang1, Dang2
          false, false, false, false,                     // OffsetReverse1/2, TranslateSurface1/2
          false,                                          // NormalCut
          false,                                          // UseFeatScope
          true,                                           // UseAutoSelect
          false,                                          // AssemblyFeatureScope
          false,                                          // AutoSelectComponents
          false,                                          // PropagateFeatureToParts
          0,                                              // T0
          0d,                                             // StartOffset
          false) as Feature;                              // FlipStartOffset
    }

    /// <summary>
    /// Выделяет профиль операции — последний построенный эскиз в дереве фич.
    /// </summary>
    /// <remarks>
    /// <c>FeatureByPositionReverse(0)</c> возвращает хвост дерева, а после появления тела
    /// в хвосте оказывается папка тел (<c>SolidBodyFolder</c>) или иной служебный элемент,
    /// а не эскиз: для второго признака (<c>feature.cut</c>) профиль выделялся неверно
    /// и <c>FeatureCut3</c> возвращал <c>null</c> (случай 103). Поэтому выполняется обход
    /// дерева <c>FirstFeature</c>/<c>GetNextFeature</c> и берётся последняя фича с типом
    /// <see cref="CadReplayGeometryRules.SketchTypeName"/>. Поглощённый бобышкой эскиз
    /// имеет тип <c>ProfileFeature</c> и не выбирается.
    /// </remarks>
    /// <param name="doc">Документ детали.</param>
    /// <param name="selectionError">Описание состояния дерева/выделения для диагностики.</param>
    /// <returns><c>true</c>, если профиль выделен.</returns>
    private static bool TrySelectLastSketch(ModelDoc2 doc, out string selectionError)
    {
      selectionError = null;
      doc.ClearSelection2(true);

      Feature lastSketch = null;
      string lastSketchName = null;
      string tailName = null;
      string tailType = null;

      try
      {
        Feature feature = doc.FirstFeature() as Feature;
        while (feature != null)
        {
          string typeName = null;
          string name = null;
          try
          {
            typeName = feature.GetTypeName2();
            name = feature.Name;
          }
          catch
          {
            typeName = null;
            name = null;
          }

          if (string.Equals(
                  typeName,
                  CadReplayGeometryRules.SketchTypeName,
                  StringComparison.OrdinalIgnoreCase))
          {
            lastSketch = feature;
            lastSketchName = name;
          }

          tailName = name;
          tailType = typeName;
          feature = feature.GetNextFeature() as Feature;
        }
      }
      catch (Exception ex)
      {
        selectionError = "обход дерева фич: " + ex.Message;
        return false;
      }

      if (lastSketch == null)
      {
        selectionError = "в дереве не найден свободный эскиз (последняя фича: name="
            + (tailName ?? "?") + ", type=" + (tailType ?? "?") + ")";
        return false;
      }

      bool selected = lastSketch.Select2(false, 0);
      selectionError = "эскиз: name=" + (lastSketchName ?? "?")
          + ", Select2=" + (selected ? "ok" : "failed")
          + " (последняя фича дерева: name=" + (tailName ?? "?")
          + ", type=" + (tailType ?? "?") + ")";

      return selected;
    }

    /// <summary>
    /// Снимает отпечаток геометрии детали: масса и объём из <c>GetMassProperties2</c>
    /// (индексы 5 и 3), габариты — из <c>IPartDoc.GetPartBox(true)</c>.
    /// </summary>
    /// <param name="doc">Документ детали.</param>
    /// <param name="fingerprint">Отпечаток (при успехе).</param>
    /// <param name="error">Текст ошибки при неудаче.</param>
    /// <returns><c>true</c>, если отпечаток снят.</returns>
    private static bool TryComputeFingerprint(ModelDoc2 doc, out CadFingerprint fingerprint, out string error)
    {
      fingerprint = null;
      error = null;

      // Сигнатура PIA: GetMassProperties2(ref Int32 Status) — статус передаётся по ссылке.
      int status = 0;
      var properties = doc.GetMassProperties2(ref status) as double[];
      if (properties == null || properties.Length < 6)
      {
        error = "GetMassProperties2 не вернул массив свойств (status=" + status + ")";
        return false;
      }

      var part = doc as PartDoc;
      if (part == null)
      {
        error = "документ не является деталью";
        return false;
      }

      var box = part.GetPartBox(true) as double[];
      if (box == null || box.Length < 6)
      {
        error = "GetPartBox не вернул габариты детали";
        return false;
      }

      double mass = properties[5];
      double volume = properties[3];
      double bboxX = box[3] - box[0];
      double bboxY = box[4] - box[1];
      double bboxZ = box[5] - box[2];

      fingerprint = new CadFingerprint
      {
        Mass = mass,
        Volume = volume,
        BboxX = bboxX,
        BboxY = bboxY,
        BboxZ = bboxZ,
        Raw = CadFingerprintRules.Format(mass, volume, bboxX, bboxY, bboxZ)
      };
      return true;
    }

    /// <summary>
    /// Берёт последний непустой <c>fingerprint_after</c> из операций лога — эталон
    /// для сравнения после реплея всей сессии.
    /// </summary>
    /// <param name="parsed">Разобранный лог сессии.</param>
    /// <returns>Отпечаток-эталон либо <c>null</c>, если в логе его нет.</returns>
    private static CadFingerprint FindExpectedFingerprint(CadParseResult parsed)
    {
      CadFingerprint expected = null;
      if (parsed == null)
        return null;

      foreach (CadLogRecord record in parsed.Operations)
      {
        if (record.FingerprintAfter != null && !record.FingerprintAfter.IsEmpty)
          expected = record.FingerprintAfter;
      }

      return expected;
    }

    /// <summary>Дописывает ошибки шага с префиксом номера операции.</summary>
    /// <param name="outcome">Результат реплея.</param>
    /// <param name="seq">Номер операции.</param>
    /// <param name="errors">Тексты ошибок.</param>
    private static void AddStepErrors(CadReplayOutcome outcome, int seq, IEnumerable<string> errors)
    {
      foreach (string error in errors)
      {
        if (!string.IsNullOrEmpty(error))
          outcome.Errors.Add("seq " + seq + ": " + error);
      }
    }

    /// <summary>Закрывает документ реплея без сохранения.</summary>
    /// <param name="doc">Документ детали либо <c>null</c>.</param>
    private void CloseDocument(ModelDoc2 doc)
    {
      if (doc == null || _sw == null)
        return;

      try
      {
        string title = doc.GetTitle();
        if (!string.IsNullOrEmpty(title))
          _sw.CloseDoc(title);
      }
      catch (Exception ex)
      {
        Logger.Warning("CadReplay: CloseDoc — " + ex.Message);
      }
    }

    /// <summary>
    /// Проставляет время результата и дописывает его в <c>replay_results.jsonl</c>.
    /// Сбой записи не отменяет результат.
    /// </summary>
    /// <param name="outcome">Результат реплея.</param>
    private void Record(CadReplayOutcome outcome)
    {
      if (outcome == null)
        return;

      outcome.TimestampUtc = CadReplayResultsLog.CurrentTimestampUtc();

      if (string.IsNullOrEmpty(_resultsLogPath))
        return;

      if (!CadReplayResultsLog.Append(_resultsLogPath, outcome))
        Logger.Warning("CadReplay: не удалось дописать результат в " + _resultsLogPath);
    }
  }
}
