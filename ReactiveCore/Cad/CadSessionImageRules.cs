using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Чистые правила этапа «Образ сессии» (§3.7 ТЗ <c>velum_tz_cadops_replay.md</c>):
  /// сборка якорных <c>Params</c> образа рецепта, чтение <c>imageId</c> из заголовка лога
  /// сессии, решение о создании образа и причина пропуска эпизода.
  /// <para>
  /// Класс не зависит от ISIDA и COM, поэтому линкуется в тестовый проект
  /// <c>Velum.ReactiveCore.Tests</c>.
  /// </para>
  /// </summary>
  internal static class CadSessionImageRules
  {
    /// <summary>Ключ <c>Params</c> образа рецепта: идентификатор сессии.</summary>
    internal const string ParamSessionId = "sessionId";

    /// <summary>Ключ <c>Params</c> образа рецепта: токен-последовательность сессии.</summary>
    internal const string ParamTokenSequence = "token_sequence";

    /// <summary>Ключ <c>Params</c> образа рецепта: отпечаток геометрии после последней операции.</summary>
    internal const string ParamFingerprint = "fingerprint";

    /// <summary>Причина пропуска эпизода: не распознан образ стимула завершения (triggerId ≤ 0).</summary>
    internal const string SkipNoTrigger = "no_trigger";

    /// <summary>Причина пропуска эпизода: стадия эволюции ниже 4.</summary>
    internal const string SkipStageBelow4 = "stage_below_4";

    /// <summary>Причина пропуска эпизода: не создан образ рецепта (actionId ≤ 0).</summary>
    internal const string SkipNoAction = "no_action";

    /// <summary>Причина пропуска эпизода: запись эпизода не удалась.</summary>
    internal const string SkipSaveFailed = "save_failed";

    /// <summary>
    /// Санитизирует значение <c>Params</c> для движка ISIDA: формат <c>Params</c> —
    /// <c>key=value;key=value</c> без экранирования, поэтому разделитель <c>;</c>
    /// в значении запрещён и заменяется на <c>,</c>.
    /// </summary>
    /// <param name="value">Исходное значение (может быть <c>null</c>).</param>
    /// <returns>Значение без <c>;</c>.</returns>
    internal static string SanitizeParamValue(string value)
    {
      if (string.IsNullOrEmpty(value))
        return string.Empty;

      return value.Replace(';', ',');
    }

    /// <summary>
    /// Собирает якорные <c>Params</c> образа рецепта: <c>sessionId</c>,
    /// <c>token_sequence</c>, <c>fingerprint</c>. Пустые необязательные значения
    /// не включаются. <c>=</c> в значениях допустим и не заменяется.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <param name="tokenSequence">Токен-последовательность сессии.</param>
    /// <param name="fingerprint">Отпечаток геометрии.</param>
    /// <returns>Словарь <c>Params</c> образа рецепта.</returns>
    internal static Dictionary<string, string> BuildRecipeParams(
        string sessionId,
        string tokenSequence,
        string fingerprint)
    {
      var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      parameters[ParamSessionId] = SanitizeParamValue(sessionId);

      string tokens = SanitizeParamValue(tokenSequence);
      if (tokens.Length > 0)
        parameters[ParamTokenSequence] = tokens;

      string print = SanitizeParamValue(fingerprint);
      if (print.Length > 0)
        parameters[ParamFingerprint] = print;

      return parameters;
    }

    /// <summary>
    /// Читает <c>imageId</c> из первой строки (<c>session_header</c>) лога сессии.
    /// Используется для дедупликации: повторный вызов после рестарта не должен
    /// создавать второй образ для той же сессии (§3.7).
    /// </summary>
    /// <param name="logPath">Путь к <c>cad_session_*.jsonl</c>.</param>
    /// <returns>Положительный <c>imageId</c> либо 0, если его нет или лог не читается.</returns>
    internal static int ResolveHeaderImageId(string logPath)
    {
      if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath))
        return 0;

      try
      {
        foreach (string line in File.ReadLines(logPath))
        {
          string trimmed = line.Trim();
          if (trimmed.Length == 0)
            continue;

          JObject json = CadLogParser.ParseJson(trimmed);
          if (json == null)
            return 0;

          JToken imageId = json["imageId"];
          if (imageId == null)
            return 0;

          int parsed;
          return int.TryParse(imageId.ToString(), out parsed) && parsed > 0 ? parsed : 0;
        }
      }
      catch
      {
        return 0;
      }

      return 0;
    }

    /// <summary>
    /// Решает, нужно ли создавать образ рецепта: сессия завершена (есть операции) и
    /// в заголовке ещё нет <c>imageId</c>.
    /// </summary>
    /// <param name="headerImageId">Уже записанный в заголовок <c>imageId</c> (0 — нет).</param>
    /// <param name="operationCount">Число операций в сессии.</param>
    /// <returns><c>true</c>, если образ нужно создать.</returns>
    internal static bool ShouldCreateImage(int headerImageId, int operationCount)
    {
      return headerImageId <= 0 && operationCount > 0;
    }

    /// <summary>
    /// Определяет причину пропуска записи эпизода (<c>episode_skipped</c>).
    /// </summary>
    /// <param name="triggerId">ID образа стимула завершения.</param>
    /// <param name="actionId">ID образа рецепта.</param>
    /// <param name="evolutionStage">Текущая стадия эволюции.</param>
    /// <returns>Причина пропуска либо <c>null</c>, если эпизод записывается.</returns>
    internal static string ResolveEpisodeSkipReason(int triggerId, int actionId, int evolutionStage)
    {
      if (actionId <= 0)
        return SkipNoAction;

      if (triggerId <= 0)
        return SkipNoTrigger;

      if (evolutionStage < 4)
        return SkipStageBelow4;

      return null;
    }

    /// <summary>
    /// Переводит исход реплея в значение <c>effect</c> эпизода: успех → +1,
    /// провал → −1, нет данных → 0.
    /// </summary>
    /// <param name="replayOk">Вердикт реплея (<c>null</c> — результата нет).</param>
    /// <returns>Исход реплея для эпизода.</returns>
    internal static int ResolveEpisodeEffect(bool? replayOk)
    {
      if (!replayOk.HasValue)
        return 0;

      return replayOk.Value ? 1 : -1;
    }

    /// <summary>
    /// Находит вердикт последнего реплея для сессии в строках <c>replay_results.jsonl</c>.
    /// </summary>
    /// <param name="resultLines">Строки лога исходов.</param>
    /// <param name="sessionId">Идентификатор сессии.</param>
    /// <returns><c>true</c> — последний вердикт <c>ok</c>; <c>false</c> — иной вердикт;
    /// <c>null</c> — записей для сессии нет.</returns>
    internal static bool? ResolveReplayVerdict(IList<string> resultLines, string sessionId)
    {
      if (resultLines == null || string.IsNullOrEmpty(sessionId))
        return null;

      bool? verdict = null;
      for (int i = 0; i < resultLines.Count; i++)
      {
        string line = resultLines[i];
        if (string.IsNullOrEmpty(line) || line.IndexOf(sessionId, StringComparison.Ordinal) < 0)
          continue;

        try
        {
          JObject json = CadLogParser.ParseJson(line.Trim());
          if (json == null)
            continue;

          string session = json["session"] == null ? string.Empty : json["session"].ToString();
          if (!string.Equals(session, sessionId, StringComparison.Ordinal))
            continue;

          string raw = json["verdict"] == null ? string.Empty : json["verdict"].ToString();
          verdict = string.Equals(raw, "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
          // битая строка лога исходов не должна мешать завершению сессии
        }
      }

      return verdict;
    }
  }
}
