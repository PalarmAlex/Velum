using System;
using System.Collections.Generic;
using ISIDA.Common;
using ISIDA.Reflexes;
using ISIDA.Sensors;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Провод CadOps-токенов в канал движка (Слой 3 ТЗ <c>velum_tz_cadops_replay.md</c>, фаза B):
  /// последовательность токенов CAD-сессии пушится в <see cref="VerbalSensorChannel"/>
  /// (<c>SensorySystem.CadOpsChannel</c>) через <c>ProcessWord</c>/<c>ProcessPhrase</c> в
  /// авторитарном режиме — дерево токенов и паттернов строится вживую. При распознавании фразы
  /// (узла <c>CadOpPhrases</c>) создаётся CAD-образ восприятия (<see cref="PerceptionImagesSystem.AddPerceptionImage"/>
  /// с <c>CadPhraseId = узел</c> и <c>ChannelId = CadOps</c>; <c>PhraseIdList</c> остаётся пустым —
  /// PLAN-4 D21) — явным вызовом из Velum (R6/Q9),
  /// под гейтом <see cref="AppGlobalState.TeachingSwitch"/> (R4/R6).
  /// </summary>
  /// <remarks>
  /// Канал и образы передаются в метод явно (не через <c>*.Instance</c>): провод вызывается из
  /// хоста записи сессии, который владеет моментом распознавания. Авторитарный режим канала
  /// выставляется на время пуша и восстанавливается — провод не должен менять глобальное
  /// состояние канала после завершения.
  /// <para>
  /// Токены берутся из операций лога через <see cref="CadLogTokenizer"/> (детерминированный
  /// порядок внутри операции — от него зависит ключ provenance и <c>pattern</c> лога исходов).
  /// </para>
  /// </remarks>
  internal sealed class CadOpsTokenBridge
  {
    /// <summary>
    /// Пушит последовательность токенов в канал и возвращает ID распознанного узла
    /// <c>CadOpPhrases</c> для полной последовательности (0 — фраза не собрана).
    /// Порядок вызова предписан ТЗ CadOps R8: <c>ResolvePrimaryIds</c> (резолв токенов в узлы
    /// дерева слов, отсутствующие регистрируются) → <c>ProcessPhrase</c> → <c>phraseId</c>.
    /// </summary>
    /// <param name="channel">CadOps-канал движка (<see cref="SensorySystem.CadOpsChannel"/>).</param>
    /// <param name="tokens">Токены в порядке воспроизведения (из <see cref="CadLogTokenizer.TokenizeSession"/>).</param>
    /// <returns>ID узла дерева фраз канала; 0 — если фраза не собрана (пустой вход или канал не авторитарен).</returns>
    internal static int PushTokens(VerbalSensorChannel channel, IEnumerable<string> tokens)
    {
      if (channel == null || tokens == null)
        return 0;

      var tokenList = new List<string>();
      foreach (string token in tokens)
      {
        if (string.IsNullOrWhiteSpace(token))
          continue;

        tokenList.Add(token);
      }

      if (tokenList.Count == 0)
        return 0;

      var wordIds = channel.ResolvePrimaryIds(tokenList);
      if (wordIds.Count == 0)
        return 0;

      int? phraseId = channel.ProcessPhrase(wordIds);
      return phraseId.HasValue ? phraseId.Value : 0;
    }

    /// <summary>
    /// Создаёт CAD-образ восприятия для распознанного узла <c>CadOpPhrases</c> (R6/Q9, PLAN-4 D21):
    /// <c>CadPhraseId = branchNodeId</c>, <c>ChannelId = CadOps</c>, <c>PhraseIdList</c> пуст.
    /// Вызывается явным образом из Velum в момент распознавания; дедупликация
    /// <see cref="PerceptionImagesSystem"/> защищает от дублей при повторных вызовах.
    /// Возвращает ID образа (0 — образ не создан).
    /// </summary>
    /// <remarks>
    /// CAD-узел кладётся в отдельное поле <c>CadPhraseId</c>, а не в <c>PhraseIdList</c>:
    /// это разные пространства ID (дерево <c>CadOpPhrases</c> против вербального), и
    /// <c>PhraseIdList</c> навсегда остаётся чисто вербальным — иначе резолв имён
    /// (тултипы журнала) читает CAD-ID через вербальный канал и даёт мусор.
    /// </remarks>
    /// <param name="images">Система образов восприятия.</param>
    /// <param name="branchNodeId">ID узла дерева <c>CadOpPhrases</c> (результат <see cref="PushTokens"/>).</param>
    /// <returns>ID созданного/существующего образа; 0 — если вход невалиден.</returns>
    internal static int CreateCadOpImage(PerceptionImagesSystem images, int branchNodeId)
    {
      if (images == null || branchNodeId <= 0)
        return 0;

      return images.AddPerceptionImage(
          new List<int>(),
          new List<int>(),
          AgentVisualColor.White,
          null,
          PerceptionImagesSystem.PerceptionChannel.CadOps,
          branchNodeId);
    }
  }
}