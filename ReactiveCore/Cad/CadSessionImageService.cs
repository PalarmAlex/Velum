using System;
using System.Collections.Generic;
using ISIDA.Common;
using ISIDA.Psychic.Automatism;
using ISIDA.Psychic.Memory.Episodic;
using ISIDA.Reflexes;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Сервис образа рецепта завершённой CAD-сессии (§3.7 ТЗ
  /// <c>velum_tz_cadops_replay.md</c>): создаёт образ рецепта (<c>ActionsImage</c> с
  /// якорными <c>Params</c>), дописывает <c>imageId</c> в заголовок лога сессии,
  /// пишет provenance-реестр и эпизод в психику.
  /// </summary>
  /// <remarks>
  /// Дедупликация «sessionId → imageId» живёт в заголовке лога: если <c>imageId</c>
  /// уже записан, образ не создаётся и эпизод не переписывается (тест дублей после
  /// рестарта — повторное чтение заголовка). Незавершённые сессии (0 операций) образа
  /// не создают. Если <c>triggerId</c> не распознан (<c>LastTriggerStimulusID == 0</c>),
  /// эпизод не пишется, но образ рецепта создаётся; пропуск фиксируется как
  /// <c>episode_skipped: "no_trigger"</c> в реестре и в логе.
  /// </remarks>
  internal sealed class CadSessionImageService : IDisposable
  {
    /// <summary>Реестр provenance.</summary>
    private readonly CadProvenanceRegistry _provenance;

    /// <summary>
    /// Создаёт сервис образа рецепта.
    /// </summary>
    /// <param name="dataFolder">Каталог данных Velum (<c>%ProgramData%\VELUM</c>).</param>
    internal CadSessionImageService(string dataFolder)
    {
      _provenance = new CadProvenanceRegistry(dataFolder);
    }

    /// <summary>
    /// Завершает сессию: создаёт образ рецепта, дописывает <c>imageId</c> в заголовок
    /// лога, пишет provenance и эпизод в психику.
    /// </summary>
    /// <param name="logPath">Путь к JSONL-логу сессии.</param>
    /// <param name="triggerId">ID образа стимула завершения; 0 — fallback (§3.7).</param>
    /// <param name="replayOk">Исход реплея; <c>null</c> — результата нет.</param>
    /// <returns>Результат завершения сессии.</returns>
    internal CadSessionFinalizeResult FinalizeSession(string logPath, int triggerId, bool? replayOk)
    {
      var result = new CadSessionFinalizeResult();

      if (string.IsNullOrEmpty(logPath))
      {
        result.Error = "лог сессии не задан";
        return result;
      }

      CadParseResult parsed = CadLogParser.ParseFile(logPath);
      if (parsed == null || parsed.Header == null)
      {
        result.Error = "лог сессии не читается";
        return result;
      }

      string sessionId = parsed.Header.SessionId ?? string.Empty;
      result.SessionId = sessionId;

      // 1. Дедупликация: imageId уже в заголовке — образ не создаём, эпизод не переписываем (§3.7).
      int headerImageId = CadSessionImageRules.ResolveHeaderImageId(logPath);
      if (headerImageId > 0)
      {
        result.ImageAlreadyExists = true;
        result.ImageId = headerImageId;
        return result;
      }

      int operationCount = parsed.Operations == null ? 0 : parsed.Operations.Count;

      // Незавершённая сессия (нет операций) образа не создаёт.
      if (!CadSessionImageRules.ShouldCreateImage(headerImageId, operationCount))
      {
        result.Error = "сессия не содержит операций — образ рецепта не создан";
        return result;
      }

      // 2. Токен-последовательность и отпечаток последней операции.
      List<string> tokens = CadLogTokenizer.TokenizeSession(parsed);
      string tokenSequence = CadLogTokenizer.BuildPattern(tokens);

      int seqMin = int.MaxValue;
      int seqMax = int.MinValue;
      string lastFingerprint = string.Empty;
      var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

      foreach (CadLogRecord record in parsed.Operations)
      {
        if (record.Seq < seqMin)
          seqMin = record.Seq;
        if (record.Seq > seqMax)
          seqMax = record.Seq;
        if (!string.IsNullOrEmpty(record.FingerprintAfter?.Raw))
          lastFingerprint = record.FingerprintAfter.Raw;
      }

      if (seqMin == int.MaxValue)
        seqMin = 0;
      if (seqMax == int.MinValue)
        seqMax = 0;

      // 3. Образ рецепта через публичный API движка (§3.7).
      int imageId = 0;
      try
      {
        if (ActionsImagesSystem.IsInitialized)
        {
          // Значения Params не могут содержать `;` (разделитель формата без экранирования,
          // §3.7 ТЗ) — fingerprint вида `mass=…;vol=…` санитизируется до записи.
          var created = ActionsImagesSystem.Instance.CreateRecipeImage(
              CadSessionImageRules.SanitizeParamValue(sessionId),
              CadSessionImageRules.SanitizeParamValue(tokenSequence),
              CadSessionImageRules.SanitizeParamValue(lastFingerprint),
              checkUnicum: true);

          imageId = created.Id;
          result.ImageId = imageId;
          result.ImageCreated = created.Image != null;
        }
        else
        {
          Logger.Warning("CadSessionImageService: ActionsImagesSystem не инициализирован — образ не создан");
        }
      }
      catch (Exception ex)
      {
        Logger.Error("CadSessionImageService: ошибка создания образа рецепта — " + ex.Message);
      }

      if (imageId <= 0)
      {
        result.Error = "не удалось создать образ рецепта (imageId=" + imageId + ")";
        return result;
      }

      // 4. Персистентный ключ «sessionId → imageId» в заголовке лога (§3.1/§3.7).
      result.ImageIdWrittenToHeader = CadSessionLogRules.TryUpdateHeaderImageId(
          logPath,
          imageId.ToString());

      // 5. Эпизод в психику (§3.7).
      int effect = CadSessionImageRules.ResolveEpisodeEffect(replayOk);
      string skipReason = CadSessionImageRules.ResolveEpisodeSkipReason(
          triggerId,
          imageId,
          AppGlobalState.EvolutionStage);

      if (skipReason != null)
      {
        result.EpisodeSkipped = skipReason;
        Logger.Info("CadSessionImageService: episode_skipped — " + skipReason
            + " (session=" + sessionId + ", triggerId=" + triggerId
            + ", actionId=" + imageId + ")");
      }
      else
      {
        result.EpisodeWritten = TryWriteEpisode(triggerId, imageId, effect);
        if (!result.EpisodeWritten)
          result.EpisodeSkipped = CadSessionImageRules.SkipSaveFailed;
      }

      // 6. Реестр provenance (§3.6): в том числе при пропущенном эпизодe.
      _provenance.Upsert(
          sessionId,
          tokenSequence,
          seqMin,
          seqMax,
          lastFingerprint,
          parameters,
          result.EpisodeSkipped);
      result.ProvenanceWritten = true;

      return result;
    }

    /// <summary>
    /// Записывает эпизод в эпизодическую память (§3.7 ТЗ): <c>triggerId</c> — образ
    /// стимула завершения, <c>actionId</c> — образ рецепта, <c>effect</c> — исход реплея.
    /// </summary>
    /// <param name="triggerId">ID образа стимула завершения.</param>
    /// <param name="actionId">ID образа рецепта.</param>
    /// <param name="effect">Исход реплея (1 — успех, −1 — провал, 0 — нет данных).</param>
    /// <returns><c>true</c>, если эпизод записан.</returns>
    /// <remarks>
    /// Проверки <c>triggerId</c> и стадии эволюции выполняет вызывающий код
    /// (<see cref="CadSessionImageRules.ResolveEpisodeSkipReason"/>); при
    /// <c>EvolutionStage &lt; 4</c> <c>SaveNewEpisode</c> возвращает −1.
    /// </remarks>
    private static bool TryWriteEpisode(int triggerId, int actionId, int effect)
    {
      try
      {
        if (!EpisodicMemorySystem.IsInitialized)
        {
          Logger.Warning("CadSessionImageService: EpisodicMemorySystem не инициализирован — эпизод не записан");
          return false;
        }

        int savedId = EpisodicMemorySystem.Instance.SaveNewEpisode(
            triggerId,
            actionId,
            effect,
            effect);

        if (savedId <= 0)
        {
          Logger.Info("CadSessionImageService: episode_skipped — SaveNewEpisode вернул " + savedId);
          return false;
        }

        return true;
      }
      catch (Exception ex)
      {
        Logger.Warning("CadSessionImageService: ошибка записи эпизода — " + ex.Message);
        return false;
      }
    }

    /// <summary>
    /// Ре-индексирует сессию по файлу лога (§3.6).
    /// </summary>
    /// <param name="logPath">Путь к JSONL-файлу лога.</param>
    /// <returns>Запись provenance или <c>null</c>.</returns>
    internal CadProvenanceEntry ReindexSession(string logPath)
    {
      return _provenance.ReindexFromFile(logPath);
    }

    /// <summary>Освобождает ресурсы сервиса.</summary>
    public void Dispose()
    {
      // Реестр пишет файл сразу, освобождать нечего.
    }
  }

  /// <summary>
  /// Результат завершения CAD-сессии (этап «Образ сессии», §3.7).
  /// </summary>
  internal sealed class CadSessionFinalizeResult
  {
    /// <summary>Идентификатор сессии.</summary>
    public string SessionId { get; set; }

    /// <summary>ID образа рецепта (0 — не создан).</summary>
    public int ImageId { get; set; }

    /// <summary>Создан ли новый образ.</summary>
    public bool ImageCreated { get; set; }

    /// <summary>Образ уже существовал (в заголовке есть <c>imageId</c>).</summary>
    public bool ImageAlreadyExists { get; set; }

    /// <summary>Записан ли <c>imageId</c> в заголовок лога.</summary>
    public bool ImageIdWrittenToHeader { get; set; }

    /// <summary>Записан ли provenance-реестр.</summary>
    public bool ProvenanceWritten { get; set; }

    /// <summary>Записан ли эпизод в психику.</summary>
    public bool EpisodeWritten { get; set; }

    /// <summary>Причина пропуска эпизода (<c>null</c> — эпизод записан).</summary>
    public string EpisodeSkipped { get; set; }

    /// <summary>Ошибка при завершении (пусто — успех).</summary>
    public string Error { get; set; }
  }
}
