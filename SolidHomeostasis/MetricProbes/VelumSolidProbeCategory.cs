using System;

namespace Velum.SolidHomeostasis
{
  /// <summary>
  /// Категории проб метрик среды для частичного пересбора снимка на такте пульса.
  /// </summary>
  [Flags]
  internal enum VelumSolidProbeCategory
  {
    None = 0,
    Document = 1,
    PartMaterial = 4,
    ExportDocumentation = 16,
    /// <summary>Host-global пробы (реестр документов и т.п.) — без привязки к активному документу SW.</summary>
    HostGlobal = 32,
    /// <summary>
    /// Пробы файла пакетной печати <c>*.flist</c> активной сборки. Входит в <see cref="Full"/>,
    /// но НЕ в <see cref="VelumSolidProbeCategoryPolicy.ResolveCategoriesForContext"/>: скан состава
    /// сборки дорогой, поэтому пересбор привязан к событиям Save/Update сборки, смене документа,
    /// старту пульса и рецепту <c>build_print_list</c> — но не к «тихой» пульсации.
    /// </summary>
    AssemblyPrintList = 64,
    /// <summary>
    /// Габарит заготовки (проба <c>Velum.Solid.BlankSize.LinksOk</c>): живые ссылки
    /// Толщина/Длина/Ширина у детали либо Высота/Ширина/Длина у сборки (граничная рамка).
    /// Опрос дешёвый (чтение CPM), поэтому пересобирается вместе с <see cref="Document"/>,
    /// а не только при edit-target, как <see cref="ExportDocumentation"/>.
    /// </summary>
    BlankSize = 128,
    Full = Document | PartMaterial | ExportDocumentation | HostGlobal | AssemblyPrintList | BlankSize
  }
}
