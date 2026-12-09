using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс доработки: ссылки габарита сборки должны писаться на вкладку «Конфигурация»,
  /// если свойство там объявлено (SolidWorks перекрывает им документ-значение → в отчётах было
  /// бы пусто), иначе — на основную вкладку. Покрывает чистое ядро выбора целевой вкладки.
  /// </summary>
  public class VelumAssemblyBlankSizeLinkTargetRulesTests
  {
    [Fact]
    public void UseConfigurationTab_WhenManagerAvailableAndPropertyDeclared()
    {
      // Свойство объявлено на вкладке конфигурации → пишем туда, иначе документ перекроется пустым.
      Assert.True(VelumAssemblyBlankSizeLinkTargetRules.UseConfigurationTab(
          configManagerAvailable: true, propertyExistsInConfiguration: true));
    }

    [Fact]
    public void UseDocumentTab_WhenPropertyNotDeclaredInConfiguration()
    {
      // Конфигурация доступна, но свойства там нет → резолвится по основной вкладке.
      Assert.False(VelumAssemblyBlankSizeLinkTargetRules.UseConfigurationTab(
          configManagerAvailable: true, propertyExistsInConfiguration: false));
    }

    [Fact]
    public void UseDocumentTab_WhenConfigurationManagerUnavailable()
    {
      // Нет активной конфигурации / CPM конфигурации недоступен → только основная вкладка.
      Assert.False(VelumAssemblyBlankSizeLinkTargetRules.UseConfigurationTab(
          configManagerAvailable: false, propertyExistsInConfiguration: false));
    }

    [Fact]
    public void UseDocumentTab_WhenManagerUnavailableEvenIfFlaggedDeclared()
    {
      // Защита от несогласованных флагов: без доступного менеджера писать в конфигурацию нельзя.
      Assert.False(VelumAssemblyBlankSizeLinkTargetRules.UseConfigurationTab(
          configManagerAvailable: false, propertyExistsInConfiguration: true));
    }
  }
}
