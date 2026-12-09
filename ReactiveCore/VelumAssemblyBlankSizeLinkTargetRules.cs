namespace Velum.ReactiveCore
{
  /// <summary>
  /// Чистое (без COM) ядро выбора вкладки пользовательских свойств СБОРКИ, на которую писать
  /// и с которой читать ссылки габарита от «Граничной рамки» (Высота/Ширина/Длина).
  /// SolidWorks при опросе свойств ставит значения вкладки «Конфигурация» выше значений основной
  /// (document) вкладки: если свойство объявлено на вкладке конфигурации (даже пустое),
  /// document-значение перекрывается, и в отчётах/спецификациях/опросе свойств возвращается пусто.
  /// Поэтому ссылка пишется туда, где свойство реально резолвится: в конфигурацию — если оно там
  /// объявлено, иначе в основную вкладку. То же правило применяется при чтении, чтобы метрика
  /// <c>Velum.Solid.BlankSize.LinksOk</c> оценивала то же значение, что видит SolidWorks.
  /// </summary>
  public static class VelumAssemblyBlankSizeLinkTargetRules
  {
    /// <summary>
    /// Использовать ли для свойства вкладку «Конфигурация» (а не основную вкладку документа).
    /// Истина — только когда менеджер свойств конфигурации доступен И свойство там объявлено;
    /// иначе свойство резолвится по основной вкладке.
    /// </summary>
    /// <param name="configManagerAvailable">Доступен CPM активной конфигурации (конфигурация задана и менеджер не <c>null</c>).</param>
    /// <param name="propertyExistsInConfiguration">Свойство объявлено в CPM конфигурации (<c>GetNames</c> содержит имя).</param>
    /// <returns><c>true</c> — целевая вкладка «Конфигурация»; <c>false</c> — основная вкладка документа.</returns>
    public static bool UseConfigurationTab(bool configManagerAvailable, bool propertyExistsInConfiguration)
    {
      return configManagerAvailable && propertyExistsInConfiguration;
    }
  }
}
