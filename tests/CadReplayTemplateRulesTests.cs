using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс выбора шаблона детали для реплея CadOps-сессии (случай 189,
  /// <c>DEBUG_CASEBOOK_3.md</c>): оператор работает на несохранённой детали, в заголовок лога
  /// сессии попадал пустой <c>template</c>, и реплей звена падал с вердиктом <c>sw_error</c>
  /// и сообщением «шаблон сессии недоступен: » (причина пустая).
  /// </summary>
  public class CadReplayTemplateRulesTests
  {
    /// <summary>Путь к шаблону детали (условный, реальных файлов тест не проверяет).</summary>
    private const string HeaderTemplate = @"C:\Parts\operator_part.sldprt";

    /// <summary>Дефолтный шаблон детали SolidWorks (условный).</summary>
    private const string DefaultTemplate = @"C:\Templates\part.prtdot";

    /// <summary>
    /// Главный регресс: пустой шаблон в заголовке (несохранённая деталь) больше не блокирует
    /// реплей — берётся дефолтный шаблон SolidWorks.
    /// </summary>
    [Fact]
    public void TryResolve_EmptyHeaderTemplate_FallsBackToDefaultTemplate()
    {
      string template;
      string source;
      string reason;

      bool resolved = CadReplayTemplateRules.TryResolve(
          string.Empty, DefaultTemplate, out template, out source, out reason);

      Assert.True(resolved);
      Assert.Equal(DefaultTemplate, template);
      Assert.Equal("default", source);
      Assert.Equal(string.Empty, reason);
    }

    /// <summary>Шаблон из заголовка лога имеет приоритет над дефолтным.</summary>
    [Fact]
    public void TryResolve_HeaderTemplateWins_OverDefault()
    {
      string template;
      string source;
      string reason;

      bool resolved = CadReplayTemplateRules.TryResolve(
          HeaderTemplate, DefaultTemplate, out template, out source, out reason);

      Assert.True(resolved);
      Assert.Equal(HeaderTemplate, template);
      Assert.Equal("header", source);
      Assert.Equal(string.Empty, reason);
    }

    /// <summary>
    /// Причина отказа обязана быть непустой: старое сообщение «шаблон сессии недоступен: »
    /// с пустым хвостом не позволяло понять, чего именно не хватает.
    /// </summary>
    [Fact]
    public void TryResolve_BothTemplatesEmpty_ReportsNonEmptyReason()
    {
      string template;
      string source;
      string reason;

      bool resolved = CadReplayTemplateRules.TryResolve(null, null, out template, out source, out reason);

      Assert.False(resolved);
      Assert.Equal(string.Empty, template);
      Assert.Equal(string.Empty, source);
      Assert.False(string.IsNullOrEmpty(reason));
    }

    /// <summary>Пробелы в пути не считаются валидным шаблоном.</summary>
    [Fact]
    public void TryResolve_WhitespaceTemplates_AreNotTemplates()
    {
      string template;
      string source;
      string reason;

      bool resolved = CadReplayTemplateRules.TryResolve("   ", "  ", out template, out source, out reason);

      Assert.False(resolved);
      Assert.False(string.IsNullOrEmpty(reason));
    }

    /// <summary>Пробелы обрезаются, путь до реплея доходит без мусора.</summary>
    [Fact]
    public void TryResolve_TemplatesAreTrimmed()
    {
      string template;
      string source;
      string reason;

      bool resolved = CadReplayTemplateRules.TryResolve("  " + HeaderTemplate + " ", null,
          out template, out source, out reason);

      Assert.True(resolved);
      Assert.Equal(HeaderTemplate, template);
      Assert.Equal("header", source);
    }

    /// <summary>Заголовок новой сессии: сохранённая деталь — её путь.</summary>
    [Fact]
    public void ResolveForHeader_SavedDocument_UsesDocumentPath()
    {
      string source;

      string template = CadReplayTemplateRules.ResolveForHeader(HeaderTemplate, DefaultTemplate, out source);

      Assert.Equal(HeaderTemplate, template);
      Assert.Equal("document", source);
    }

    /// <summary>Заголовок новой сессии: несохранённая деталь — дефолтный шаблон SolidWorks.</summary>
    [Fact]
    public void ResolveForHeader_UnsavedDocument_UsesDefaultTemplate()
    {
      string source;

      string template = CadReplayTemplateRules.ResolveForHeader(string.Empty, DefaultTemplate, out source);

      Assert.Equal(DefaultTemplate, template);
      Assert.Equal("default", source);
    }

    /// <summary>Заголовок новой сессии: оба источника пусты — шаблон пуст (реплей сообщит причину).</summary>
    [Fact]
    public void ResolveForHeader_NothingAvailable_ReturnsEmpty()
    {
      string source;

      string template = CadReplayTemplateRules.ResolveForHeader(null, "   ", out source);

      Assert.Equal(string.Empty, template);
      Assert.Equal(string.Empty, source);
    }
  }
}
