using System.Collections.Generic;

namespace ISIDA.Common
{
  /// <summary>
  /// Заглушка логгера ISIDA для тестов: сообщения накапливаются в памяти.
  /// </summary>
  internal static class Logger
  {
    /// <summary>Сообщения уровня Info, накопленные в памяти.</summary>
    internal static readonly List<string> InfoMessages = new List<string>();

    /// <summary>Сообщения уровня Warning, накопленные в памяти.</summary>
    internal static readonly List<string> WarningMessages = new List<string>();

    /// <summary>Сообщения уровня Error, накопленные в памяти.</summary>
    internal static readonly List<string> ErrorMessages = new List<string>();

    /// <summary>Записывает сообщение уровня Info.</summary>
    /// <param name="message">Текст сообщения.</param>
    internal static void Info(string message)
    {
      InfoMessages.Add(message ?? string.Empty);
    }

    /// <summary>Записывает сообщение уровня Warning.</summary>
    /// <param name="message">Текст сообщения.</param>
    internal static void Warning(string message)
    {
      WarningMessages.Add(message ?? string.Empty);
    }

    /// <summary>Записывает сообщение уровня Error.</summary>
    /// <param name="message">Текст сообщения.</param>
    internal static void Error(string message)
    {
      ErrorMessages.Add(message ?? string.Empty);
    }
  }
}
