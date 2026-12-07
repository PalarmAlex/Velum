using Velum.UI.ProductRegistry;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс-тест чистых правил расширений реестра: файл пакетной печати
  /// <c>*.flist</c> должен считаться связанным документом (цель копирования
  /// «Наименование» с одноименной сборки) и распознаваться как <c>.flist</c>.
  /// Воспроизводит сценарий доработки «Обновить свойства» для *.flist: раньше
  /// <c>.flist</c> не входил в <see cref="VelumProductRegistryExtensionRules.IsRelatedDocumentPath"/>
  /// и пропускался командой как неподдерживаемый тип.
  /// </summary>
  public class VelumProductRegistryExtensionRulesTests
  {
    [Fact]
    public void IsFlistPath_RecognizesFlistExtension()
    {
      Assert.True(VelumProductRegistryExtensionRules.IsFlistPath(@"C:\cat\SB-001.flist"));
      Assert.True(VelumProductRegistryExtensionRules.IsFlistPath(@"C:\cat\SB-001.FLIST"));
      Assert.False(VelumProductRegistryExtensionRules.IsFlistPath(@"C:\cat\SB-001.sldasm"));
      Assert.False(VelumProductRegistryExtensionRules.IsFlistPath(@"C:\cat\SB-001.pdf"));
      Assert.False(VelumProductRegistryExtensionRules.IsFlistPath(null));
      Assert.False(VelumProductRegistryExtensionRules.IsFlistPath(string.Empty));
    }

    [Fact]
    public void IsRelatedDocumentPath_IncludesFlist()
    {
      // .flist — цель копирования наименования, как чертеж/DXF/PDF.
      Assert.True(VelumProductRegistryExtensionRules.IsRelatedDocumentPath(@"C:\cat\SB-001.flist"));
      Assert.True(VelumProductRegistryExtensionRules.IsRelatedDocumentPath(@"C:\cat\SB-001.slddrw"));
      Assert.True(VelumProductRegistryExtensionRules.IsRelatedDocumentPath(@"C:\cat\SB-001.dxf"));
      Assert.True(VelumProductRegistryExtensionRules.IsRelatedDocumentPath(@"C:\cat\SB-001.pdf"));
    }

    [Fact]
    public void IsRelatedDocumentPath_ExcludesModelsAndUnknown()
    {
      // Модель — источник наименования, не цель копирования.
      Assert.False(VelumProductRegistryExtensionRules.IsRelatedDocumentPath(@"C:\cat\SB-001.sldasm"));
      Assert.False(VelumProductRegistryExtensionRules.IsRelatedDocumentPath(@"C:\cat\SB-001.sldprt"));
      Assert.False(VelumProductRegistryExtensionRules.IsRelatedDocumentPath(@"C:\cat\readme.txt"));
      Assert.False(VelumProductRegistryExtensionRules.IsRelatedDocumentPath(null));
    }

    [Fact]
    public void IsPartOrAssemblyPath_StillWorks()
    {
      // Делегирование в чистый класс не должно менять поведение для моделей.
      Assert.True(VelumProductRegistryExtensionRules.IsPartOrAssemblyPath(@"C:\cat\SB-001.sldasm"));
      Assert.True(VelumProductRegistryExtensionRules.IsPartOrAssemblyPath(@"C:\cat\P-001.sldprt"));
      Assert.False(VelumProductRegistryExtensionRules.IsPartOrAssemblyPath(@"C:\cat\SB-001.flist"));
    }

    [Fact]
    public void GetExtension_HandlesLongPathPrefixes()
    {
      // Префиксы \\?\ и \\?\UNC\ снимаются до взятия расширения (случай 23).
      Assert.Equal(".flist", VelumProductRegistryExtensionRules.GetExtension(@"\\?\C:\cat\SB.flist"));
      Assert.Equal(".flist", VelumProductRegistryExtensionRules.GetExtension(@"\\?\UNC\server\share\SB.flist"));
      Assert.Equal(string.Empty, VelumProductRegistryExtensionRules.GetExtension(null));
    }
  }
}