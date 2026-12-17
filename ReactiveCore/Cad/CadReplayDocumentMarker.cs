using System;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Маркер документа-реплея (ТЗ CadOps R14): заголовок <c>velum_replay_&lt;sessionId&gt;</c>,
  /// который реплей-движок ставит сразу после <c>NewDocument</c>. По нему хост записи отличает
  /// собственные реплеи агента от сессий оператора и не подписывается на них — иначе контур
  /// обучения замыкается на самого себя.
  /// </summary>
  /// <remarks>
  /// Чистые правила без COM — линкуются в тестовый проект. Документы-реплеи на диск не
  /// сохраняются, поэтому переименование при save не возникает.
  /// </remarks>
  internal static class CadReplayDocumentMarker
  {
    /// <summary>Префикс заголовка документа-реплея.</summary>
    internal const string Prefix = "velum_replay_";

    /// <summary>
    /// Собирает заголовок документа-реплея. При пустом <paramref name="sessionId"/> используется
    /// префикс без суффикса — документ всё равно остаётся отличимым от сессии оператора.
    /// </summary>
    /// <param name="sessionId">Идентификатор сессии реплея (может быть пустым).</param>
    /// <returns>Заголовок документа.</returns>
    internal static string BuildTitle(string sessionId)
    {
      return string.IsNullOrEmpty(sessionId) ? Prefix : Prefix + sessionId;
    }

    /// <summary>
    /// Проверяет, является ли заголовок документом реплея агента.
    /// </summary>
    /// <param name="title">Заголовок документа (<c>ModelDoc2.GetTitle()</c>).</param>
    /// <returns><c>true</c> — документ создан реплеем агента.</returns>
    internal static bool IsReplayDocumentTitle(string title)
    {
      return !string.IsNullOrEmpty(title)
          && title.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
    }
  }
}