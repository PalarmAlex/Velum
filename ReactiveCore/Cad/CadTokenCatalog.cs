using System;
using System.Collections.Generic;
using System.Text;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Каталог токенов CadOps — статический контракт словаря «движок ↔ Velum» (§2.2, §3.4).
  /// Единственный источник истины по словарю — таблица ТЗ; имена обязаны совпадать
  /// буквально с первичниками <c>DefaultCadPrimaries.tmp</c> в движке, любое расхождение —
  /// дефект контракта.
  /// </summary>
  /// <remarks>
  /// Формат токена: строка из класса <c>[a-z.]</c> без символов <c>'|'</c> и <c>"|#|"</c>
  /// (разделители формата <c>.dat</c> деревьев и первичников). Расширять словарь можно
  /// только в этом классе символов — иначе формат <c>.dat</c> сломается.
  /// </remarks>
  internal static class CadTokenCatalog
  {
    /// <summary>Токен создания эскиза (структура эскиза в токен-поток не входит, §2.2).</summary>
    internal const string SketchCreate = "cad.sketch.create";

    /// <summary>Токен выдавливания.</summary>
    internal const string FeatureExtrude = "cad.feature.extrude";

    /// <summary>Токен выреза.</summary>
    internal const string FeatureCut = "cad.feature.cut";

    /// <summary>Токен скругления рёбер тела (случай 153).</summary>
    internal const string FeatureFillet = "cad.feature.fillet";

    /// <summary>Токен фаски рёбер тела (случай 153).</summary>
    internal const string FeatureChamfer = "cad.feature.chamfer";

    /// <summary>Токен опорной плоскости «Спереди».</summary>
    internal const string PlaneFront = "cad.plane.front";

    /// <summary>Токен опорной плоскости «Сверху».</summary>
    internal const string PlaneTop = "cad.plane.top";

    /// <summary>Токен опорной плоскости «Справа».</summary>
    internal const string PlaneRight = "cad.plane.right";

    /// <summary>Токен направления «по нормали».</summary>
    internal const string DirNormal = "cad.dir.normal";

    /// <summary>Токен направления «против нормали».</summary>
    internal const string DirOpposite = "cad.dir.opposite";

    /// <summary>Полный стартовый словарь токенов CadOps (порядок — как в §2.2).</summary>
    internal static readonly string[] All =
    {
      SketchCreate,
      FeatureExtrude,
      FeatureCut,
      FeatureFillet,
      FeatureChamfer,
      PlaneFront,
      PlaneTop,
      PlaneRight,
      DirNormal,
      DirOpposite
    };

    /// <summary>
    /// Допустим ли токен по контракту формата: только <c>[a-z.]</c>, без разделителей
    /// формата <c>.dat</c>. Проверка нужна и логгеру, и реплею — токен, нарушающий
    /// контракт, ломает дерево паттернов при сохранении.
    /// </summary>
    /// <param name="token">Имя токена.</param>
    /// <returns><c>true</c>, если токен допустим для записи в дерево/первичники.</returns>
    internal static bool IsValidTokenFormat(string token)
    {
      if (string.IsNullOrEmpty(token))
        return false;

      foreach (char symbol in token)
      {
        bool lower = symbol >= 'a' && symbol <= 'z';
        if (!lower && symbol != '.')
          return false;
      }

      return true;
    }

    /// <summary>Известен ли токен стартовому словарю.</summary>
    /// <param name="token">Имя токена.</param>
    /// <returns><c>true</c>, если токен есть в <see cref="All"/>.</returns>
    internal static bool IsKnown(string token)
    {
      return Array.IndexOf(All, token) >= 0;
    }
  }

  /// <summary>
  /// Токенизатор операций лога (§3.5): запись <c>type:"op"</c> → последовательность
  /// токенов CadOps для канала движка. Числовые значения и ссылки в токены не входят —
  /// иначе дерево паттернов взорвётся на микропримитивах.
  /// </summary>
  /// <remarks>
  /// Эскиз подаётся в поток одним токеном <c>cad.sketch.create</c> (+ токен плоскости);
  /// внутренняя структура эскиза живёт в DSL-записи лога. Порядок токенов внутри операции
  /// детерминирован — от него зависит ключ provenance-реестра (§3.6) и <c>pattern</c>
  /// в <c>replay_results.jsonl</c> (§5.1).
  /// </remarks>
  internal static class CadLogTokenizer
  {
    /// <summary>Разделитель токенов в строке-ключе (pattern) лога исходов и реестра.</summary>
    internal const string TokenSeparator = " ";

    /// <summary>
    /// Возвращает токены одной операции лога.
    /// </summary>
    /// <param name="record">Запись операции (<c>type:"op"</c>).</param>
    /// <returns>Список токенов; пустой — для операций вне контракта MVP.</returns>
    internal static List<string> Tokenize(CadLogRecord record)
    {
      var tokens = new List<string>();
      if (record == null || record.Kind != CadLogRecordKind.Operation)
        return tokens;

      if (string.Equals(record.Op, "sketch.create", StringComparison.Ordinal))
      {
        tokens.Add(CadTokenCatalog.SketchCreate);
        string planeToken = PlaneToken(record.Plane);
        if (!string.IsNullOrEmpty(planeToken))
          tokens.Add(planeToken);

        return tokens;
      }

      if (string.Equals(record.Op, "feature.extrude", StringComparison.Ordinal))
      {
        tokens.Add(CadTokenCatalog.FeatureExtrude);
        AddDirection(tokens, record.Dir);
        return tokens;
      }

      if (string.Equals(record.Op, "feature.cut", StringComparison.Ordinal))
      {
        tokens.Add(CadTokenCatalog.FeatureCut);
        AddDirection(tokens, record.Dir);
        return tokens;
      }

      // Скругление и фаска на уровне модели (случай 153): строятся по рёбрам готового
      // тела, направления и плоскости у них нет — в токены входит только имя операции.
      if (string.Equals(record.Op, "feature.fillet", StringComparison.Ordinal))
      {
        tokens.Add(CadTokenCatalog.FeatureFillet);
        return tokens;
      }

      if (string.Equals(record.Op, "feature.chamfer", StringComparison.Ordinal))
      {
        tokens.Add(CadTokenCatalog.FeatureChamfer);
        return tokens;
      }

      return tokens;
    }

    /// <summary>
    /// Токенизирует сессию целиком: последовательность токенов всех операций в порядке
    /// <c>seq</c>. Используется как ключ provenance-реестра (§3.6) и <c>pattern</c> (§5.1).
    /// </summary>
    /// <param name="result">Результат разбора лога.</param>
    /// <returns>Список токенов всей сессии.</returns>
    internal static List<string> TokenizeSession(CadParseResult result)
    {
      var tokens = new List<string>();
      if (result == null)
        return tokens;

      foreach (CadLogRecord record in result.Records)
      {
        if (record.Kind != CadLogRecordKind.Operation || !record.IsValid)
          continue;

        tokens.AddRange(Tokenize(record));
      }

      return tokens;
    }

    /// <summary>
    /// Собирает строковый ключ последовательности токенов (для <c>Params</c> образа
    /// рецепта и поля <c>pattern</c> лога исходов). Разделитель — пробел.
    /// </summary>
    /// <param name="tokens">Токены в порядке воспроизведения.</param>
    /// <returns>Строка-ключ; пустая — если токенов нет.</returns>
    internal static string BuildPattern(IEnumerable<string> tokens)
    {
      if (tokens == null)
        return string.Empty;

      var builder = new StringBuilder();
      foreach (string token in tokens)
      {
        if (string.IsNullOrEmpty(token))
          continue;

        if (builder.Length > 0)
          builder.Append(TokenSeparator);

        builder.Append(token);
      }

      return builder.ToString();
    }

    /// <summary>Токен опорной плоскости по имени из лога.</summary>
    /// <param name="plane">Имя плоскости (<c>front</c>/<c>top</c>/<c>right</c>).</param>
    /// <returns>Токен плоскости или пустая строка.</returns>
    private static string PlaneToken(string plane)
    {
      if (string.Equals(plane, "front", StringComparison.Ordinal))
        return CadTokenCatalog.PlaneFront;

      if (string.Equals(plane, "top", StringComparison.Ordinal))
        return CadTokenCatalog.PlaneTop;

      if (string.Equals(plane, "right", StringComparison.Ordinal))
        return CadTokenCatalog.PlaneRight;

      return string.Empty;
    }

    /// <summary>Добавляет токен направления (если направление задано).</summary>
    /// <param name="tokens">Куда добавить.</param>
    /// <param name="dir">Значение поля <c>dir</c> из лога.</param>
    private static void AddDirection(List<string> tokens, string dir)
    {
      if (string.Equals(dir, "normal", StringComparison.Ordinal))
        tokens.Add(CadTokenCatalog.DirNormal);
      else if (string.Equals(dir, "opposite", StringComparison.Ordinal))
        tokens.Add(CadTokenCatalog.DirOpposite);
    }
  }
}