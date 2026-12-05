using System.Collections.Generic;
using Velum.ReactiveCore.Export;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты pure-правил файла пакетной печати FinePrint <c>*.flist</c>:
  /// сборка содержимого, разбор путей, roundtrip и сравнение составов.
  /// </summary>
  public class VelumPrintListFlistRulesTests
  {
    [Fact]
    public void BuildContent_Empty_HeadersWithZeroItems()
    {
      string content = VelumPrintListFlistRules.BuildContent(new List<string>());

      Assert.Contains("[FileList-PC]", content);
      Assert.Contains("FLVersion=f7.0", content);
      Assert.Contains("Items=0", content);
      Assert.DoesNotContain("[F_0]", content);
    }

    [Fact]
    public void BuildContent_TwoPaths_SectionsAndItemsMatch()
    {
      string content = VelumPrintListFlistRules.BuildContent(new List<string>
      {
        @"Z:\a\010.005.PDF",
        @"Z:\a\010.003.PDF"
      });

      Assert.Contains("Items=2", content);
      Assert.Contains("[F_0]", content);
      Assert.Contains("[F_1]", content);
      Assert.Contains("Path=\"Z:\\a\\010.005.PDF\"", content);
      Assert.Contains("Path=\"Z:\\a\\010.003.PDF\"", content);
      // Служебные поля из эталона.
      Assert.Contains("Root=91", content);
      Assert.Contains("Type=\"File\",\"Waiting\"", content);
    }

    [Fact]
    public void ParsePaths_ExtractsQuotedPathsFromSections()
    {
      string content = VelumPrintListFlistRules.BuildContent(new List<string>
      {
        @"Z:\a\010.005.PDF",
        @"Z:\a\010.003.PDF"
      });

      IReadOnlyList<string> paths = VelumPrintListFlistRules.ParsePaths(content);

      Assert.Equal(2, paths.Count);
      Assert.Equal(@"Z:\a\010.005.PDF", paths[0]);
      Assert.Equal(@"Z:\a\010.003.PDF", paths[1]);
    }

    [Fact]
    public void Roundtrip_BuildThenParse_PreservesPaths()
    {
      var original = new List<string>
      {
        @"Z:\03_Производство\Сборки\Изделие.SPDF",
        @"Z:\03_Производство\Детали\010.002.PDF"
      };

      string content = VelumPrintListFlistRules.BuildContent(original);
      IReadOnlyList<string> parsed = VelumPrintListFlistRules.ParsePaths(content);

      Assert.Equal(original, parsed);
    }

    [Fact]
    public void ParsePaths_IgnoresFieldsOutsideFileSections()
    {
      const string content =
          "[FileList-PC]\r\nFLVersion=f7.0\r\nItems=1\r\n\r\n" +
          "[F_0]\r\nAttachments=-1\r\nPath=\"C:\\x\\a.PDF\"\r\nPrinted=0\r\n";

      IReadOnlyList<string> paths = VelumPrintListFlistRules.ParsePaths(content);

      Assert.Single(paths);
      Assert.Equal(@"C:\x\a.PDF", paths[0]);
    }

    [Fact]
    public void Compare_SameSetWithDifferentSeparatorsAndCase_IsEmpty()
    {
      var file = new List<string> { @"Z:\a\010.PDF" };
      var assembly = new List<string> { @"z:/a/010.pdf" };

      PrintListDiff diff = VelumPrintListFlistRules.Compare(file, assembly);

      Assert.True(diff.IsEmpty);
    }

    [Fact]
    public void Compare_ClassifiesOnlyInFileAndOnlyInAssembly()
    {
      var file = new List<string> { @"Z:\a\old.PDF", @"Z:\a\same.PDF" };
      var assembly = new List<string> { @"Z:\a\same.PDF", @"Z:\a\new.PDF" };

      PrintListDiff diff = VelumPrintListFlistRules.Compare(file, assembly);

      Assert.False(diff.IsEmpty);
      Assert.Equal(new List<string> { @"Z:\a\old.PDF" }, diff.OnlyInFile);
      Assert.Equal(new List<string> { @"Z:\a\new.PDF" }, diff.OnlyInAssembly);
    }

    [Fact]
    public void Normalize_ConvertsSlashesAndTrimsTrailingSeparator()
    {
      string a = VelumPrintListFlistRules.Normalize(@"C:/Temp/a.PDF");
      string b = VelumPrintListFlistRules.Normalize(@"C:\Temp\a.PDF");

      Assert.Equal(a, b);
    }

    [Fact]
    public void Normalize_Empty_ReturnsEmpty()
    {
      Assert.Equal(string.Empty, VelumPrintListFlistRules.Normalize("   "));
    }
  }
}
