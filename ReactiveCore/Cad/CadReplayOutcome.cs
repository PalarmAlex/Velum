using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Newtonsoft.Json;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Вердикт реплея (§5.1). Записывается в <c>replay_results.jsonl</c> и служит
  /// будущим знаком эффекта (<c>Effect</c>) для правил с эффективностью (L2, §5.3).
  /// </summary>
  internal enum CadReplayVerdict
  {
    /// <summary>Реплей воспроизвёл геометрию: отпечаток совпал с допуском.</summary>
    Ok = 0,

    /// <summary>Отпечаток разошёлся с <c>fingerprint_after</c> лога.</summary>
    FingerprintMismatch = 1,

    /// <summary>Контур эскиза разомкнут (или граф нарушен) — построение невозможно.</summary>
    InvalidContour = 2,

    /// <summary>Ошибка SolidWorks API на шаге построения.</summary>
    SwError = 3,

    /// <summary>Непредвиденное исключение во время реплея.</summary>
    ReplayException = 4,

    /// <summary>
    /// Образ звена уже соответствует текущему дереву построения активного документа
    /// (отпечаток геометрии совпал с эталоном <c>fingerprint_after</c>): повторный запуск
    /// пропущен, построение не выполнялось.
    /// </summary>
    AlreadyBuilt = 5
  }

  /// <summary>
  /// Результат реплея одной сессии: вердикт, номер упавшей операции и признаки
  /// проверок. Используется и для записи в <c>replay_results.jsonl</c> (§5.1),
  /// и как источник <c>effect</c> для образа сессии (§3.7).
  /// </summary>
  internal sealed class CadReplayOutcome
  {
    /// <summary>Имя сессии (<c>s_YYYYMMDD_HHMM</c>).</summary>
    public string SessionId { get; set; }

    /// <summary>Токен-последовательность сессии (ключ привязки вместо эфемерного ID фразы).</summary>
    public string Pattern { get; set; }

    /// <summary>Номер операции, на которой реплей остановился (0 — все операции пройдены).</summary>
    public int SeqFailed { get; set; }

    /// <summary>Совпал ли отпечаток геометрии с логом (с допуском).</summary>
    public bool FingerprintOk { get; set; }

    /// <summary>Замкнут ли контур эскиза (проверка до выдавливания/выреза).</summary>
    public bool ClosedContourOk { get; set; }

    /// <summary>Сошлось ли состояние Fully Defined у эскиза после размеров.</summary>
    public bool DofOk { get; set; }

    /// <summary>Максимальная относительная погрешность массы.</summary>
    public double MassRelErr { get; set; }

    /// <summary>Максимальная относительная погрешность объёма.</summary>
    public double VolumeRelErr { get; set; }

    /// <summary>
    /// Погрешность габаритов bounding box в контракте лога (<c>max_rel_err.bbox</c>):
    /// относительная погрешность по максимальному габариту. Решение сравнения — по
    /// абсолютному допуску в метрах (R7), но формат §5.1 контракта не менялся.
    /// </summary>
    public double BboxRelErr { get; set; }

    /// <summary>Вердикт реплея.</summary>
    public CadReplayVerdict Verdict { get; set; }

    /// <summary>Коды нарушений контракта/геометрии (для отчёта).</summary>
    public List<string> Errors { get; } = new List<string>();

    /// <summary>Время записи результата (UTC, ISO-8601).</summary>
    public string TimestampUtc { get; set; }

    /// <summary>
    /// Собирает строку записи <c>replay_result</c> для <c>replay_results.jsonl</c> (§5.1).
    /// Формат совпадает с контрактом ТЗ: <c>type</c>, <c>session</c>, <c>pattern</c>,
    /// <c>seq_failed</c>, <c>fingerprint_ok</c>, <c>max_rel_err</c>, <c>dof_ok</c>,
    /// <c>closed_contour_ok</c>, <c>verdict</c>, <c>ts</c>.
    /// </summary>
    /// <returns>Одна строка JSON Lines (без завершающего перевода строки).</returns>
    public string ToJsonLine()
    {
      var payload = new Dictionary<string, object>
      {
        { "type", "replay_result" },
        { "session", SessionId ?? string.Empty },
        { "pattern", Pattern ?? string.Empty },
        { "seq_failed", SeqFailed },
        { "fingerprint_ok", FingerprintOk },
        {
          "max_rel_err",
          new Dictionary<string, object>
          {
            { "mass", MassRelErr },
            { "vol", VolumeRelErr },
            { "bbox", BboxRelErr }
          }
        },
        { "dof_ok", DofOk },
        { "closed_contour_ok", ClosedContourOk },
        { "verdict", VerdictToString(Verdict) },
        { "ts", TimestampUtc ?? string.Empty }
      };

      if (Errors.Count > 0)
        payload["errors"] = Errors;

      return JsonConvert.SerializeObject(payload);
    }

    /// <summary>
    /// Мост «вердикт реплея → оценка звена цепочки» (ТЗ CadOps R10/R12). Оценка уходит в
    /// <c>AutomatismResultTracker.NotifyMotorCompletedWithAssessment</c> и двигает полезность звена:
    /// совпал отпечаток — <c>+1</c>, разошёлся — <c>−1</c>.
    /// <para>
    /// Прочие вердикты (разомкнутый контур, ошибка API, исключение) дают <c>0</c>: построение не
    /// дошло до сверки отпечатка, и засчитывать провал геометрии было бы неверным — это сбой
    /// исполнения, а не расхождение формы.
    /// </para>
    /// </summary>
    /// <param name="verdict">Вердикт реплея звена.</param>
    /// <returns>Оценка звена: <c>+1</c>, <c>−1</c> или <c>0</c>.</returns>
    internal static int ToAssessment(CadReplayVerdict verdict)
    {
      switch (verdict)
      {
        case CadReplayVerdict.Ok:
          return 1;

        case CadReplayVerdict.FingerprintMismatch:
          return -1;

        default:
          return 0;
      }
    }

    /// <summary>
    /// Имя вердикта в контракте лога исходов (<c>ok</c>, <c>fingerprint_mismatch</c>, …).
    /// </summary>
    /// <param name="verdict">Вердикт реплея.</param>
    /// <returns>Строковое имя вердикта.</returns>
    internal static string VerdictToString(CadReplayVerdict verdict)
    {
      switch (verdict)
      {
        case CadReplayVerdict.Ok:
          return "ok";

        case CadReplayVerdict.FingerprintMismatch:
          return "fingerprint_mismatch";

        case CadReplayVerdict.InvalidContour:
          return "invalid_contour";

        case CadReplayVerdict.SwError:
          return "sw_error";

        case CadReplayVerdict.ReplayException:
          return "replay_exception";

        case CadReplayVerdict.AlreadyBuilt:
          return "already_built";

        default:
          return "sw_error";
      }
    }
  }

  /// <summary>
  /// Чистые правила сравнения отпечатков геометрии (§8.3). Точное сравнение строк
  /// непригодно: двойная точность и переупорядочивание решателя дают шум, поэтому
  /// сравнение ведётся по погрешности каждой компоненты.
  /// <para>
  /// Решение архитектора ревизии 6.5 (ТЗ CadOps R7): допуск — <b>абсолютный</b> (габариты
  /// в мм), для массы/объёма — гибрид «абсолютный пол + относительный потолок». Логика:
  /// относительный допуск на растущей по цепочке массе маскирует накопление малых ошибок;
  /// абсолютный порог не инвариантен к размеру детали, поэтому у массы/объёма он работает
  /// как пол (шум решателя ниже него не считается расхождением), а относительный — как
  /// потолок (расхождение на большой массе не «списывается» шумом).
  /// </para>
  /// </summary>
  internal static class CadFingerprintRules
  {
    /// <summary>
    /// Относительный допуск по умолчанию: 1e-6 (масса/объём) и 1e-6 (габариты).
    /// Значение согласуется с <c>max_rel_err</c> в контракте лога исходов (§5.1).
    /// Остался потолком гибридного правила массы/объёма.
    /// </summary>
    internal const double DefaultRelTolerance = 1e-6;

    /// <summary>
    /// Абсолютный допуск габаритов, метры (1e-3 м = 1 мм). Габариты в логе записываются
    /// в метрах (системные значения SolidWorks), поэтому порог задан в тех же единицах.
    /// </summary>
    internal const double DefaultBboxAbsToleranceMeters = 1e-3;

    /// <summary>
    /// Абсолютный пол по массе, кг: расхождение меньше пола — шум решателя, не дрейф.
    /// Подбирается по шаблону/проекту (инженерная пометка R7); заведомо выше уровня шума
    /// двойной точности для реальных деталей (десятки граммов).
    /// </summary>
    internal const double DefaultMassAbsFloorKg = 1e-5;

    /// <summary>
    /// Абсолютный пол по объёму, м³ (аналог <see cref="DefaultMassAbsFloorKg"/> для объёма).
    /// </summary>
    internal const double DefaultVolumeAbsFloorM3 = 1e-8;

    /// <summary>
    /// Относительная погрешность двух чисел: <c>|a-b| / max(|a|, |b|, 1)</c>.
    /// Знаменатель защищён единицей, чтобы нулевая база не давала деления на ноль.
    /// </summary>
    /// <param name="expected">Значение из лога.</param>
    /// <param name="actual">Значение, полученное при реплее.</param>
    /// <returns>Относительная погрешность.</returns>
    internal static double RelativeError(double expected, double actual)
    {
      double a = Math.Abs(expected);
      double b = Math.Abs(actual);
      double denominator = Math.Max(Math.Max(a, b), 1.0);
      return Math.Abs(expected - actual) / denominator;
    }

    /// <summary>
    /// Гибридное правило массы/объёма: абсолютный пол «прощает» шум решателя, относительный
    /// потолок не даёт списать дрейф на шум. Расхождение засчитывается, когда превышен
    /// относительный потолок ИЛИ (абсолютное отклонение выше пола и относительное выше потолка).
    /// Формулировка через «ИЛИ» строга: шум ниже пола проходит, реальный дрейф — нет.
    /// </summary>
    /// <param name="expected">Значение из лога.</param>
    /// <param name="actual">Значение после реплея.</param>
    /// <param name="absFloor">Абсолютный пол (кг или м³).</param>
    /// <param name="relCeiling">Относительный потолок (не больше нуля — берётся <see cref="DefaultRelTolerance"/>).</param>
    /// <param name="relErr">Относительная погрешность (для отчёта).</param>
    /// <returns><c>true</c>, если расхождение в пределах гибридного допуска.</returns>
    internal static bool WithinHybridTolerance(
        double expected,
        double actual,
        double absFloor,
        double relCeiling,
        out double relErr)
    {
      relErr = RelativeError(expected, actual);
      double ceiling = relCeiling > 0d ? relCeiling : DefaultRelTolerance;
      double absDelta = Math.Abs(expected - actual);

      if (relErr <= ceiling)
        return true;

      // Относительный потолок превышен — расхождение считается реальным, если оно
      // заметно и в абсолютных единицах (выше пола), иначе это шум на большой величине.
      return absDelta <= absFloor;
    }

    /// <summary>
    /// Сравнивает два отпечатка: масса/объём — гибрид «абсолютный пол + относительный потолок»
    /// (R7), габариты — абсолютный допуск в метрах (1 мм).
    /// </summary>
    /// <param name="expected">Отпечаток из лога (<c>fingerprint_after</c>).</param>
    /// <param name="actual">Отпечаток, вычисленный после реплея.</param>
    /// <param name="relTolerance">Относительный потолок массы/объёма (не больше нуля — <see cref="DefaultRelTolerance"/>).</param>
    /// <param name="bboxAbsToleranceMeters">Абсолютный допуск габаритов, метры (не больше нуля — <see cref="DefaultBboxAbsToleranceMeters"/>).</param>
    /// <param name="massErr">Относительная погрешность массы (для отчёта).</param>
    /// <param name="volumeErr">Относительная погрешность объёма (для отчёта).</param>
    /// <param name="bboxErr">Абсолютная погрешность габаритов, метры (для отчёта).</param>
    /// <returns><c>true</c>, если все компоненты уложились в допуск.</returns>
    internal static bool Matches(
        CadFingerprint expected,
        CadFingerprint actual,
        double relTolerance,
        double bboxAbsToleranceMeters,
        out double massErr,
        out double volumeErr,
        out double bboxErr)
    {
      massErr = 0d;
      volumeErr = 0d;
      bboxErr = 0d;

      if (expected == null || actual == null || expected.IsEmpty || actual.IsEmpty)
        return false;

      double bboxLimit = bboxAbsToleranceMeters > 0d
          ? bboxAbsToleranceMeters
          : DefaultBboxAbsToleranceMeters;

      bool massOk = WithinHybridTolerance(
          expected.Mass, actual.Mass, DefaultMassAbsFloorKg, relTolerance, out massErr);

      bool volumeOk = WithinHybridTolerance(
          expected.Volume, actual.Volume, DefaultVolumeAbsFloorM3, relTolerance, out volumeErr);

      bboxErr = Math.Max(
          Math.Max(Math.Abs(expected.BboxX - actual.BboxX), Math.Abs(expected.BboxY - actual.BboxY)),
          Math.Abs(expected.BboxZ - actual.BboxZ));

      return massOk && volumeOk && bboxErr <= bboxLimit;
    }

    /// <summary>
    /// Сравнивает отпечатки с допусками по умолчанию и возвращает только вердикт.
    /// </summary>
    /// <param name="expected">Отпечаток из лога.</param>
    /// <param name="actual">Отпечаток после реплея.</param>
    /// <returns><c>true</c>, если геометрия совпала.</returns>
    internal static bool Matches(CadFingerprint expected, CadFingerprint actual)
    {
      double massErr;
      double volumeErr;
      double bboxErr;
      return Matches(
          expected,
          actual,
          DefaultRelTolerance,
          DefaultBboxAbsToleranceMeters,
          out massErr,
          out volumeErr,
          out bboxErr);
    }

    /// <summary>
    /// Собирает строку отпечатка из компонентов (детерминированный формат, обратный
    /// <see cref="CadLogParser.ParseFingerprint"/>). Используется логгером после операции
    /// и реплеем для записи результата.
    /// </summary>
    /// <param name="mass">Масса.</param>
    /// <param name="volume">Объём.</param>
    /// <param name="bboxX">Габарит X.</param>
    /// <param name="bboxY">Габарит Y.</param>
    /// <param name="bboxZ">Габарит Z.</param>
    /// <returns>Строка вида <c>mass=…;vol=…;bbox=…</c>.</returns>
    internal static string Format(double mass, double volume, double bboxX, double bboxY, double bboxZ)
    {
      var builder = new StringBuilder();
      builder.Append("mass=").Append(mass.ToString("R", CultureInfo.InvariantCulture));
      builder.Append(";vol=").Append(volume.ToString("R", CultureInfo.InvariantCulture));
      builder.Append(";bbox=")
             .Append(bboxX.ToString("R", CultureInfo.InvariantCulture)).Append(',')
             .Append(bboxY.ToString("R", CultureInfo.InvariantCulture)).Append(',')
             .Append(bboxZ.ToString("R", CultureInfo.InvariantCulture));
      return builder.ToString();
    }
  }
}