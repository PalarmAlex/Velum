using System;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Правила выбора шаблона детали для реплея CadOps-сессии (чистая логика, без COM и файлов —
  /// покрывается регрессионными тестами).
  /// </summary>
  /// <remarks>
  /// Источник шаблона — заголовок лога сессии (<c>session.template</c>), куда
  /// <see cref="CadSessionCapture"/> пишет путь к активной детали. Если оператор работал на
  /// несохранённой детали (<c>GetPathName()</c> пуст), путь документа неизвестен, и в заголовок
  /// записывается дефолтный шаблон детали SolidWorks. Для старых логов с пустым
  /// <c>template</c> реплей берёт тот же дефолтный шаблон как фолбэк.
  /// </remarks>
  internal static class CadReplayTemplateRules
  {
    /// <summary>
    /// Выбирает путь к шаблону детали для реплея.
    /// </summary>
    /// <param name="headerTemplate">Путь из заголовка лога сессии (может быть пустым).</param>
    /// <param name="defaultTemplate">Дефолтный шаблон детали SolidWorks (фолбэк).</param>
    /// <param name="template">Выбранный путь к шаблону (пустая строка при отказе).</param>
    /// <param name="source">Откуда взят путь: <c>header</c>, <c>default</c> или пустая строка.</param>
    /// <param name="reason">Текст причины отказа (пустая строка — шаблон выбран).</param>
    /// <returns><c>true</c> — путь к шаблону выбран; <c>false</c> — шаблона нет.</returns>
    internal static bool TryResolve(
        string headerTemplate,
        string defaultTemplate,
        out string template,
        out string source,
        out string reason)
    {
      template = string.Empty;
      source = string.Empty;
      reason = string.Empty;

      string fromHeader = (headerTemplate ?? string.Empty).Trim();
      if (fromHeader.Length > 0)
      {
        template = fromHeader;
        source = "header";
        return true;
      }

      string fallback = (defaultTemplate ?? string.Empty).Trim();
      if (fallback.Length > 0)
      {
        template = fallback;
        source = "default";
        return true;
      }

      reason = "в заголовке лога сессии шаблон не записан (документ оператора не сохранён) "
          + "и дефолтный шаблон детали SolidWorks не задан";
      return false;
    }

    /// <summary>
    /// Выбирает шаблон для записи в заголовок новой сессии: путь активной детали, а если
    /// документ не сохранён — дефолтный шаблон детали SolidWorks.
    /// </summary>
    /// <param name="documentPath">Путь активной детали (<c>GetPathName()</c>; может быть пустым).</param>
    /// <param name="defaultTemplate">Дефолтный шаблон детали SolidWorks (фолбэк).</param>
    /// <param name="source">Откуда взят путь: <c>document</c>, <c>default</c> или пустая строка.</param>
    /// <returns>Путь к шаблону либо пустая строка, если оба источника пусты.</returns>
    internal static string ResolveForHeader(
        string documentPath,
        string defaultTemplate,
        out string source)
    {
      source = string.Empty;

      string doc = (documentPath ?? string.Empty).Trim();
      if (doc.Length > 0)
      {
        source = "document";
        return doc;
      }

      string fallback = (defaultTemplate ?? string.Empty).Trim();
      if (fallback.Length > 0)
      {
        source = "default";
        return fallback;
      }

      return string.Empty;
    }
  }
}
