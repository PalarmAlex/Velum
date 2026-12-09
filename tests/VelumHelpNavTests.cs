using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Согласованность справки: единое левое меню <c>shared/nav.js</c> подключено на всех
  /// страницах, перечисляет все страницы, и ни одна ссылка меню/оглавления не ведёт в пустоту.
  /// </summary>
  /// <remarks>
  /// Регресс случая 89: на страницах BOM отсутствовал <c>&lt;script src="…/shared/nav.js"&gt;</c>,
  /// а «Шаблоны документов», «Диалоговые рецепты» и «Геометрические штампы» не были перечислены
  /// в <c>build()</c> — пункт меню не появлялся ни на одной странице.
  /// </remarks>
  public class VelumHelpNavTests
  {
    /// <summary>Подключение меню на странице (forms — <c>../shared/nav.js</c>, корень — <c>shared/nav.js</c>).</summary>
    private const string NavScriptMarker = "shared/nav.js";

    /// <summary>Пункт меню в <c>build()</c>: <c>{ t: "…", h: "forms/x.html" }</c>.</summary>
    private static readonly Regex NavItemRegex = new Regex(
        "h:\\s*\"(?<href>[^\"]+)\"", RegexOptions.CultureInvariant);

    /// <summary>Относительная ссылка на страницу справки в HTML.</summary>
    private static readonly Regex HtmlHrefRegex = new Regex(
        "href=\"(?<href>[^\"]+\\.html)\"", RegexOptions.CultureInvariant);

    /// <summary>Каждая страница справки подключает общее меню.</summary>
    [Fact]
    public void AllPages_IncludeNavScript()
    {
      string helpRoot = FindHelpRoot();
      var missing = new List<string>();

      foreach (string page in EnumeratePages(helpRoot))
      {
        if (!File.ReadAllText(page).Contains(NavScriptMarker, StringComparison.Ordinal))
          missing.Add(Relative(helpRoot, page));
      }

      Assert.True(missing.Count == 0,
          "Страницы без подключения shared/nav.js:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    /// <summary>Меню перечисляет все страницы справки, кроме оглавления.</summary>
    [Fact]
    public void NavMenu_ContainsEveryPage()
    {
      string helpRoot = FindHelpRoot();
      var listed = new HashSet<string>(ReadNavItems(helpRoot), StringComparer.OrdinalIgnoreCase);
      var missing = EnumeratePages(helpRoot)
          .Select(p => Relative(helpRoot, p))
          .Where(p => !p.Equals("index.html", StringComparison.OrdinalIgnoreCase))
          .Where(p => !listed.Contains(p))
          .ToList();

      Assert.True(missing.Count == 0,
          "Страницы, отсутствующие в меню nav.js:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    /// <summary>Все пункты меню ведут на существующие страницы.</summary>
    [Fact]
    public void NavMenu_ItemsExist()
    {
      string helpRoot = FindHelpRoot();
      var missing = ReadNavItems(helpRoot)
          .Where(href => !File.Exists(Path.Combine(helpRoot, href.Replace('/', Path.DirectorySeparatorChar))))
          .ToList();

      Assert.True(missing.Count == 0,
          "Пункты меню nav.js без файла:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    /// <summary>Оглавление <c>index.html</c> ссылается на все страницы справки и только на существующие.</summary>
    [Fact]
    public void IndexPage_LinksEveryPageAndNoBrokenLinks()
    {
      string helpRoot = FindHelpRoot();
      string indexPath = Path.Combine(helpRoot, "index.html");
      Assert.True(File.Exists(indexPath), "Не найден index.html в " + helpRoot);

      var linked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (Match match in HtmlHrefRegex.Matches(File.ReadAllText(indexPath)))
      {
        string href = match.Groups["href"].Value;
        if (href.StartsWith("http", StringComparison.OrdinalIgnoreCase))
          continue;

        linked.Add(href);
        Assert.True(File.Exists(Path.Combine(helpRoot, href.Replace('/', Path.DirectorySeparatorChar))),
            "index.html ссылается на отсутствующий файл: " + href);
      }

      var missing = EnumeratePages(helpRoot)
          .Select(p => Relative(helpRoot, p))
          .Where(p => !p.Equals("index.html", StringComparison.OrdinalIgnoreCase))
          .Where(p => !linked.Contains(p))
          .ToList();

      Assert.True(missing.Count == 0,
          "Страницы, не упомянутые в оглавлении index.html:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    /// <summary>Все HTML-страницы справки (рекурсивно, без служебных каталогов).</summary>
    private static IEnumerable<string> EnumeratePages(string helpRoot)
    {
      return Directory.EnumerateFiles(helpRoot, "*.html", SearchOption.AllDirectories)
          .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Путь страницы относительно корня справки, с прямыми слэшами.</summary>
    private static string Relative(string helpRoot, string page)
    {
      return page.Substring(helpRoot.Length).TrimStart('\\', '/').Replace('\\', '/');
    }

    /// <summary>Значения <c>h:</c> из <c>build()</c> в <c>shared/nav.js</c>.</summary>
    private static List<string> ReadNavItems(string helpRoot)
    {
      string navPath = Path.Combine(helpRoot, "shared", "nav.js");
      Assert.True(File.Exists(navPath), "Не найден nav.js: " + navPath);

      return NavItemRegex.Matches(File.ReadAllText(navPath))
          .Cast<Match>()
          .Select(m => m.Groups["href"].Value)
          .ToList();
    }

    /// <summary>Корень справки <c>docs\help</c> — поиск вверх от каталога тестовых сборок.</summary>
    private static string FindHelpRoot()
    {
      for (DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
      {
        string candidate = Path.Combine(dir.FullName, "docs", "help");
        if (File.Exists(Path.Combine(candidate, "index.html")))
          return candidate;
      }

      throw new InvalidOperationException(
          "Не найден каталог docs\\help выше по дереву от " + AppContext.BaseDirectory);
    }
  }
}
