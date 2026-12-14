using System;

namespace Velum.ReactiveCore.Export
{
  /// <summary>
  /// Чистые правила проверки свойства «путь чертежа» у источника (детали/сборки) —
  /// без COM, SolidWorks и обращения к ФС. Линкуется в тестовый проект
  /// <c>tests\Velum.ReactiveCore.Tests.csproj</c>.
  /// </summary>
  /// <remarks>
  /// Правила разделяют два разных исхода, которые раньше смешивались в одном «не пригодно»:
  /// <list type="bullet">
  /// <item><description>свойство пустое — путь ещё не зафиксирован (чертёж, созданный вне Velum,
  /// или экспорт, после которого пропагатор не отработал);</description></item>
  /// <item><description>свойство задано, но указывает не на этот чертёж — реальное расхождение.</description></item>
  /// </list>
  /// Регрессия, которую защищают правила (случай 94, CB3): контур экспорта PDF не вызывал
  /// <c>VelumDrawingPathSavePropagator</c>, поэтому у источников чертежа, созданного вне Velum,
  /// свойство оставалось пустым и проба <c>Velum.Solid.Pdf.DrawingPathAvailable</c> держала
  /// «Плохо» по P10 до первого Save самого чертежа.
  /// </remarks>
  internal static class VelumDrawingPathCheckRules
  {
    /// <summary>Свойство не задано (пустое значение) — путь к чертежу ещё не зафиксирован.</summary>
    internal const string ReasonEmpty = "empty";

    /// <summary>Свойство задано, но файл по этому пути недоступен.</summary>
    internal const string ReasonMissingFile = "missing_file";

    /// <summary>Свойство задано и файл есть, но это не ожидаемый чертёж.</summary>
    internal const string ReasonPathMismatch = "path_mismatch";

    /// <summary>
    /// Исход проверки свойства «путь чертежа» у источника.
    /// </summary>
    /// <param name="usable">Путь пригоден: задан, файл существует и совпадает с ожидаемым чертежом.</param>
    /// <param name="pathNotSet">
    /// Свойство просто не заполнено. От «расхождения» это отличает, чтобы контур, который умеет
    /// зафиксировать путь сам (экспорт PDF, рецепт <c>write_drawing_path</c>, Save чертежа),
    /// не считал незаполненное свойство безнадёжной ошибкой.
    /// </param>
    /// <param name="reason">
    /// Код исхода: <see cref="ReasonEmpty"/>, <see cref="ReasonMissingFile"/>,
    /// <see cref="ReasonPathMismatch"/> либо пустая строка при <paramref name="usable"/>.
    /// </param>
    /// <param name="storedPath">Полный путь из свойства (пустая строка, если свойство не задано).</param>
    /// <param name="expectedDrawingPath">Ожидаемый путь к чертежу (пустая строка — не проверяется).</param>
    /// <param name="fileExists">Есть ли файл по пути из свойства (результат проверки ФС на стороне вызывающего).</param>
    /// <param name="samePath">Совпадают ли хранимый путь и ожидаемый чертёж (нормализованное сравнение).</param>
    /// <returns>Полный исход проверки.</returns>
    internal static DrawingPathCheckResult Evaluate(
        string storedPath,
        string expectedDrawingPath,
        bool fileExists,
        bool samePath)
    {
      string stored = (storedPath ?? string.Empty).Trim();
      if (stored.Length == 0)
        return new DrawingPathCheckResult(false, true, ReasonEmpty, stored);

      if (!fileExists)
        return new DrawingPathCheckResult(false, false, ReasonMissingFile, stored);

      if (!string.IsNullOrWhiteSpace(expectedDrawingPath) && !samePath)
        return new DrawingPathCheckResult(false, false, ReasonPathMismatch, stored);

      return new DrawingPathCheckResult(true, false, string.Empty, stored);
    }

    /// <summary>
    /// Нужно ли контуру, который сам записывает путь в источник, попытаться его записать:
    /// свойство пустое или указывает на другой чертёж. Файл по хранимому пути отсутствует —
    /// тоже да (путь устарел и его надо перезаписать).
    /// </summary>
    /// <param name="result">Исход проверки из <see cref="Evaluate"/>.</param>
    /// <returns>true — запись имеет смысл.</returns>
    internal static bool NeedsWrite(in DrawingPathCheckResult result)
    {
      return !result.Usable;
    }

    /// <summary>
    /// Результат проверки свойства «путь чертежа» у источника.
    /// </summary>
    internal readonly struct DrawingPathCheckResult
    {
      /// <summary>Путь пригоден (задан, файл есть, совпадает с ожидаемым чертежом).</summary>
      public readonly bool Usable;

      /// <summary>Свойство не заполнено (в отличие от заполненного, но чужого пути).</summary>
      public readonly bool PathNotSet;

      /// <summary>Код исхода проверки.</summary>
      public readonly string Reason;

      /// <summary>Полный путь из свойства.</summary>
      public readonly string StoredPath;

      /// <summary>Создаёт результат проверки свойства «путь чертежа».</summary>
      /// <param name="usable">Путь пригоден.</param>
      /// <param name="pathNotSet">Свойство не заполнено.</param>
      /// <param name="reason">Код исхода.</param>
      /// <param name="storedPath">Полный путь из свойства.</param>
      public DrawingPathCheckResult(
          bool usable,
          bool pathNotSet,
          string reason,
          string storedPath)
      {
        Usable = usable;
        PathNotSet = pathNotSet;
        Reason = reason ?? string.Empty;
        StoredPath = storedPath ?? string.Empty;
      }
    }
  }
}