using System.Collections.Generic;
using System.Linq;
using Velum.UI.DocumentTemplates;
using Xunit;

namespace Velum.ReactiveCore.Tests;

/// <summary>
/// Регрессионные тесты чистых правил каталога шаблонов: дерево каталогов
/// (перемещение, циклы, порядок, пути, фильтры) и валидация параметров по типу.
/// </summary>
/// <remarks>
/// Каталог шаблонов хранит только ссылки: файлы на диске не участвуют в правилах,
/// поэтому все проверки выполняются на моделях в памяти.
/// </remarks>
public sealed class VelumTemplateCatalogRulesTests
{
  private static VelumTemplateFolder Folder(int id, int parentId, string name, int sortOrder = 0, string description = "")
  {
    return new VelumTemplateFolder
    {
      Id = id,
      ParentId = parentId,
      Name = name,
      Description = description,
      SortOrder = sortOrder
    };
  }

  private static VelumDocumentTemplateEntry Template(string id, int folderId, string name, string description = "")
  {
    return new VelumDocumentTemplateEntry
    {
      TemplateId = id,
      FolderId = folderId,
      DisplayName = name,
      Description = description,
      DocumentType = VelumTemplateDocumentType.Part
    };
  }

  [Theory]
  [InlineData("number", "number")]
  [InlineData("int", "number")]
  [InlineData("Integer", "number")]
  [InlineData("double", "number")]
  [InlineData("float", "number")]
  [InlineData(" NUMBER ", "number")]
  [InlineData("text", "text")]
  [InlineData("", "text")]
  [InlineData(null, "text")]
  [InlineData("string", "text")]
  public void НормализацияТипаПараметра(string declared, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.NormalizeParameterType(declared));
  }

  [Fact]
  public void ЧисловойПараметр_РаспознаётсяПоТипу()
  {
    Assert.True(VelumTemplateCatalogRules.IsNumberParameter("int"));
    Assert.False(VelumTemplateCatalogRules.IsNumberParameter("text"));
  }

  [Theory]
  [InlineData("12")]
  [InlineData("12.5")]
  [InlineData("-3.25")]
  [InlineData(" 7 ")]
  [InlineData("")]
  public void ЧисловоеЗначение_ПроходитВалидацию(string value)
  {
    string error;
    Assert.True(VelumTemplateCatalogRules.TryValidateParameterValue("number", value, out error));
    Assert.Null(error);
  }

  [Theory]
  [InlineData("abc")]
  [InlineData("12 мм")]
  [InlineData("1.2.3")]
  public void НечисловоеЗначение_ДляЧисловогоПараметраОтклоняется(string value)
  {
    string error;
    Assert.False(VelumTemplateCatalogRules.TryValidateParameterValue("number", value, out error));
    Assert.False(string.IsNullOrWhiteSpace(error));
  }

  [Fact]
  public void ТекстовыйПараметр_ПринимаетЛюбоеЗначение()
  {
    string error;
    Assert.True(VelumTemplateCatalogRules.TryValidateParameterValue("text", "12 мм", out error));
    Assert.Null(error);
  }

  [Fact]
  public void СборкаПотомков_ВключаетСамКаталогИВсеВложенные()
  {
    var folders = new List<VelumTemplateFolder>
    {
      Folder(1, 0, "Детали"),
      Folder(2, 1, "Плиты"),
      Folder(3, 2, "Толстые"),
      Folder(4, 0, "Сборки")
    };

    List<int> ids = VelumTemplateCatalogRules.CollectDescendantFolderIds(folders, 1);

    Assert.Equal(3, ids.Count);
    Assert.Contains(1, ids);
    Assert.Contains(2, ids);
    Assert.Contains(3, ids);
    Assert.DoesNotContain(4, ids);
  }

  [Fact]
  public void ПеремещениеВСебяИлиВПотомка_Запрещено()
  {
    var folders = new List<VelumTemplateFolder>
    {
      Folder(1, 0, "Детали"),
      Folder(2, 1, "Плиты"),
      Folder(3, 2, "Толстые")
    };

    Assert.False(VelumTemplateCatalogRules.CanMoveFolder(folders, 1, 1));
    Assert.False(VelumTemplateCatalogRules.CanMoveFolder(folders, 1, 2));
    Assert.False(VelumTemplateCatalogRules.CanMoveFolder(folders, 1, 3));
    Assert.True(VelumTemplateCatalogRules.CanMoveFolder(folders, 3, 1));
    Assert.True(VelumTemplateCatalogRules.CanMoveFolder(folders, 3, 0));
    Assert.False(VelumTemplateCatalogRules.CanMoveFolder(folders, 3, 99));
  }

  [Fact]
  public void БитыеСсылкиИЦиклы_ИсправляютсяПриЗагрузке()
  {
    var folders = new List<VelumTemplateFolder>
    {
      Folder(1, 0, "Детали"),
      Folder(2, 99, "Потерянный родитель"),
      Folder(3, 4, "Цикл A"),
      Folder(4, 3, "Цикл B")
    };

    int repaired = VelumTemplateCatalogRules.RepairFolderTree(folders);

    Assert.True(repaired >= 2);
    Assert.Equal(0, folders[1].ParentId);
    Assert.True(folders[2].ParentId == 0 || folders[3].ParentId == 0);
  }

  [Fact]
  public void ДочерниеКаталоги_УпорядоченыПоПорядкуЗатемПоИмени()
  {
    var folders = new List<VelumTemplateFolder>
    {
      Folder(1, 0, "Якорь"),
      Folder(2, 1, "Бета", 1),
      Folder(3, 1, "Альфа", 1),
      Folder(4, 1, "Гамма", 0)
    };

    List<VelumTemplateFolder> children = VelumTemplateCatalogRules.GetChildFolders(folders, 1);

    Assert.Equal(new[] { 4, 3, 2 }, new[] { children[0].Id, children[1].Id, children[2].Id });
  }

  [Fact]
  public void СдвигВнутриСоседей_МеняетПорядокИSortOrder()
  {
    var siblings = new List<VelumTemplateFolder>
    {
      Folder(1, 0, "Первый", 0),
      Folder(2, 0, "Второй", 1),
      Folder(3, 0, "Третий", 2)
    };

    Assert.True(VelumTemplateCatalogRules.TryMoveWithinSiblings(siblings, 3, -1));
    Assert.Equal(new[] { 1, 3, 2 }, new[] { siblings[0].Id, siblings[1].Id, siblings[2].Id });
    Assert.Equal(0, siblings[0].SortOrder);
    Assert.Equal(1, siblings[1].SortOrder);
    Assert.Equal(2, siblings[2].SortOrder);

    Assert.False(VelumTemplateCatalogRules.TryMoveWithinSiblings(siblings, 1, -1));
    Assert.False(VelumTemplateCatalogRules.TryMoveWithinSiblings(siblings, 2, 1));
  }

  [Fact]
  public void ПутьКаталога_СобираетсяОтКорня()
  {
    var folders = new List<VelumTemplateFolder>
    {
      Folder(1, 0, "Детали"),
      Folder(2, 1, "Плиты"),
      Folder(3, 2, "Толстые")
    };

    Assert.Equal("Детали / Плиты / Толстые", VelumTemplateCatalogRules.BuildFolderPath(folders, 3));
    Assert.Equal(string.Empty, VelumTemplateCatalogRules.BuildFolderPath(folders, 0));
  }

  [Fact]
  public void ФильтрКаталогов_ПроверяетИмяИОписание()
  {
    VelumTemplateFolder folder = Folder(1, 0, "Плиты", 0, "Базовая оснастка");

    Assert.True(VelumTemplateCatalogRules.MatchesFolderFilter(folder, string.Empty, string.Empty));
    Assert.True(VelumTemplateCatalogRules.MatchesFolderFilter(folder, "плит", string.Empty));
    Assert.True(VelumTemplateCatalogRules.MatchesFolderFilter(folder, string.Empty, "оснаст"));
    Assert.True(VelumTemplateCatalogRules.MatchesFolderFilter(folder, "плит", "оснаст"));
    Assert.False(VelumTemplateCatalogRules.MatchesFolderFilter(folder, "сборк", string.Empty));
    Assert.False(VelumTemplateCatalogRules.MatchesFolderFilter(folder, "плит", "сборк"));
    Assert.False(VelumTemplateCatalogRules.MatchesFolderFilter(null, "плит", string.Empty));
  }

  [Fact]
  public void ФильтрШаблонов_ПроверяетИдентификаторИмяИОписание()
  {
    VelumDocumentTemplateEntry entry = Template("base_plate", 3, "Плита базовая", "Основание");

    Assert.True(VelumTemplateCatalogRules.MatchesTemplateFilter(entry, string.Empty));
    Assert.True(VelumTemplateCatalogRules.MatchesTemplateFilter(entry, "base"));
    Assert.True(VelumTemplateCatalogRules.MatchesTemplateFilter(entry, "ПЛИТА"));
    Assert.True(VelumTemplateCatalogRules.MatchesTemplateFilter(entry, "основ"));
    Assert.False(VelumTemplateCatalogRules.MatchesTemplateFilter(entry, "крышка"));
    Assert.False(VelumTemplateCatalogRules.MatchesTemplateFilter(null, "плита"));
  }

  [Theory]
  [InlineData("Base Plate", "base_plate")]
  [InlineData("  Вал 12мм  ", "вал_12мм")]
  [InlineData("a//b..c", "a_b..c")]
  [InlineData("__x__", "x")]
  [InlineData("", "")]
  [InlineData(null, "")]
  public void ИдентификаторШаблона_НормализуетсяВКлюч(string input, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.NormalizeTemplateId(input));
  }

  [Fact]
  public void СвободныйИдентификатор_ДобавляетСчётчикПриКонфликте()
  {
    var taken = new[] { "plate", "plate_2" };

    Assert.Equal("plate_3", VelumTemplateCatalogRules.BuildUniqueTemplateId("plate", taken));
    Assert.Equal("cover", VelumTemplateCatalogRules.BuildUniqueTemplateId("cover", taken));
    // Пустой базовый ключ не остаётся пустым — используется резервное имя.
    Assert.Equal("template", VelumTemplateCatalogRules.BuildUniqueTemplateId("   ", taken));
  }

  [Fact]
  public void ЧисловойИдентификатор_ЭтоСледующийПоПорядку()
  {
    // Пустой каталог — первый id равен 1.
    Assert.Equal("1", VelumTemplateCatalogRules.ComputeNextTemplateId(new string[0]));
    Assert.Equal("1", VelumTemplateCatalogRules.ComputeNextTemplateId(null));

    // Шаг счётчика — 1 от максимального занятого числового id, порядок перечисления не важен.
    Assert.Equal("4", VelumTemplateCatalogRules.ComputeNextTemplateId(new[] { "1", "3", "2" }));
    Assert.Equal("11", VelumTemplateCatalogRules.ComputeNextTemplateId(new[] { "10", "2" }));

    // Пробелы допустимы, пустые элементы игнорируются.
    Assert.Equal("6", VelumTemplateCatalogRules.ComputeNextTemplateId(new[] { " 5 ", "", "  " }));
  }

  [Fact]
  public void ЧисловойИдентификатор_ИгнорируетЛегасиСтроковыеId()
  {
    // Легаси-ключи вида «вал_1» не участвуют в числовом счётчике и не конфликтуют с ним:
    // следующий id — 1, даже если строковый ключ содержит цифры.
    Assert.Equal("1", VelumTemplateCatalogRules.ComputeNextTemplateId(new[] { "вал", "вал_1", "plate_3" }));

    // Максимум считается только по чисто числовым ключам («вал_7» — не число).
    Assert.Equal("5", VelumTemplateCatalogRules.ComputeNextTemplateId(new[] { "4", "вал_7", "шаблон_99" }));
  }

  [Theory]
  [InlineData(@"C:\Templates\Parts\base.prtdot", @"C:\Templates", @"Parts\base.prtdot")]
  [InlineData(@"C:\Templates\", @"C:\Templates", "")]
  [InlineData(@"D:\Other\base.prtdot", @"C:\Templates", @"D:\Other\base.prtdot")]
  [InlineData("Parts/base.prtdot", @"C:\Templates", @"Parts\base.prtdot")]
  [InlineData("", @"C:\Templates", "")]
  public void ФайлШаблона_ДелаетсяОтносительнымКорня(string path, string root, string expected)
  {
    string result = VelumTemplateCatalogRules.MakeTemplateFileRelative(root, path);
    Assert.Equal(expected.Replace('/', System.IO.Path.DirectorySeparatorChar), result);
  }

  [Theory]
  [InlineData("Parts/base.prtdot", VelumTemplateDocumentType.Part)]
  [InlineData(@"Asm\unit.sldasm", VelumTemplateDocumentType.Assembly)]
  [InlineData("A3.drwdot", VelumTemplateDocumentType.Drawing)]
  [InlineData("readme.txt", VelumTemplateDocumentType.Unknown)]
  [InlineData("", VelumTemplateDocumentType.Unknown)]
  public void ТипДокумента_ОпределяетсяПоРасширению(string file, VelumTemplateDocumentType expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.DetectDocumentTypeByExtension(file));
  }

  [Theory]
  [InlineData(VelumTemplateDocumentType.Part, "part")]
  [InlineData(VelumTemplateDocumentType.Assembly, "assembly")]
  [InlineData(VelumTemplateDocumentType.Drawing, "drawing")]
  [InlineData(VelumTemplateDocumentType.Unknown, "unknown")]
  public void ТипДокумента_КодируетсяИЧитаетсяОбратно(VelumTemplateDocumentType type, string text)
  {
    Assert.Equal(text, VelumTemplateCatalogRules.ToDocumentTypeText(type));
    Assert.Equal(type, VelumTemplateCatalogRules.ParseDocumentType(text));
    Assert.Equal(type, VelumTemplateCatalogRules.ParseDocumentType("  " + text.ToUpperInvariant() + " "));
  }

  [Fact]
  public void ИмяИзФайла_БерётсяБезРасширения()
  {
    Assert.Equal("base", VelumTemplateCatalogRules.SuggestDisplayName(@"Parts\base.prtdot"));
    Assert.Equal(string.Empty, VelumTemplateCatalogRules.SuggestDisplayName(null));
  }

  [Theory]
  [InlineData("Parts/base.png", true)]
  [InlineData(@"Img\cover.JPG", true)]
  [InlineData("a.jpeg", true)]
  [InlineData("a.gif", true)]
  [InlineData("a.bmp", true)]
  [InlineData("a.tiff", true)]
  [InlineData("Parts/base.prtdot", false)]
  [InlineData("readme.txt", false)]
  [InlineData("", false)]
  [InlineData(null, false)]
  public void Рисунки_РаспознаютсяПоРасширению(string path, bool expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.IsSupportedImageFile(path));
  }

  /// <summary>
  /// Случай 68: SolidWorks у документа, созданного из шаблона, возвращает
  /// <c>Dimension.FullName</c> с хвостом имени тела/документа
  /// (<c>D1@Бобышка-Вытянуть1@Деталь1.Part</c>). Такое имя попадало в карточку и JSON
  /// каталога и не резолвилось через <c>Get/SetParameterValue</c>.
  /// </summary>
  [Theory]
  [InlineData("D1@Бобышка-Вытянуть1", "D1@Бобышка-Вытянуть1")]
  [InlineData("D1@Бобышка-Вытянуть1@Деталь1.Part", "D1@Бобышка-Вытянуть1")]
  [InlineData("D1@Эскиз1@Деталь1.Part", "D1@Эскиз1")]
  [InlineData("D1@Эскиз1.Деталь1", "D1@Эскиз1")]
  [InlineData("  D24@Эскиз3@Сборка1.SLDASM  ", "D24@Эскиз3")]
  [InlineData("D1@Эскиз1", "D1@Эскиз1")]
  [InlineData("Материал", "Материал")]
  [InlineData("", "")]
  [InlineData(null, "")]
  public void ИмяРазмера_НормализуетсяБезТелаИРасширения(string name, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.NormalizeDimensionName(name));
  }

  [Fact]
  public void ИмяРазмера_ПослеНормализацииРезолвитсяЧерезSetParameterValue()
  {
    // Нормализация идемпотентна: повторный проход не меняет короткое имя фичи.
    string normalized = VelumTemplateCatalogRules.NormalizeDimensionName("D1@Обычка-Вытянут1@Деталь1.Part");
    Assert.Equal("D1@Обычка-Вытянут1", normalized);
    Assert.Equal(normalized, VelumTemplateCatalogRules.NormalizeDimensionName(normalized));
    Assert.DoesNotContain(".", normalized);
  }

  /// <summary>
  /// Случай 69: имя виртуального компонента строится из читаемого имени шаблона.
  /// <c>SanitizeVirtualComponentName</c> обязан убирать пробелы, заменять недопустимые
  /// символы и обрезать длинные имена — иначе <c>Component2.Name2</c> принимает мусор
  /// или SolidWorks сам переименовывает компонент.
  /// </summary>
  [Theory]
  [InlineData("Пластина", "Пластина")]
  [InlineData("  Пластина толстая  ", "Пластина толстая")]
  [InlineData("Пластина/Корпус", "Пластина_Корпус")]
  [InlineData("Вал:Ø20", "Вал_Ø20")]
  [InlineData("", "")]
  [InlineData(null, "")]
  [InlineData("   ", "")]
  public void ИмяКомпонента_Санфицируется(string raw, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.SanitizeVirtualComponentName(raw));
  }

  /// <summary>Случай 69: слишком длинное имя обрезается до лимита дерева сборки.</summary>
  [Fact]
  public void ИмяКомпонента_ОбрезаетсяДоЛимита()
  {
    string longName = new string('А', 200);
    string sanitized = VelumTemplateCatalogRules.SanitizeVirtualComponentName(longName);
    Assert.Equal(VelumTemplateCatalogRules.MaxVirtualComponentNameLength, sanitized.Length);
  }

  /// <summary>
  /// Случай 69: при коллизии имён в сборке компонент получает суффикс «-2», «-3» …
  /// (регистронезависимое сравнение), свободное имя остаётся как есть.
  /// </summary>
  [Fact]
  public void ИмяКомпонента_УникализируетсяПриКоллизии()
  {
    var taken = new List<string> { "Пластина", "Вал-2" };

    Assert.Equal("Кольцо", VelumTemplateCatalogRules.BuildUniqueVirtualComponentName("Кольцо", taken));
    Assert.Equal("Пластина-2", VelumTemplateCatalogRules.BuildUniqueVirtualComponentName("Пластина", taken));
    // Коллизия без учёта регистра.
    Assert.Equal("пластина-2", VelumTemplateCatalogRules.BuildUniqueVirtualComponentName("пластина", taken));
    // «Вал-2» занят → следующий свободный кандидату «Вал-2-2» (базовое имя не «Вал»).
    Assert.Equal("Вал-2-2", VelumTemplateCatalogRules.BuildUniqueVirtualComponentName("Вал-2", taken));
    // Пустое базовое имя → запасное.
    Assert.Equal("Компонент", VelumTemplateCatalogRules.BuildUniqueVirtualComponentName("", null));
  }

  /// <summary>
  /// Случай 69: повторное уникализирование того же базового имени против уже занятого
  /// результата даёт следующую итерацию суффикса (деталь не получает дубль в дереве).
  /// </summary>
  [Fact]
  public void ИмяКомпонента_ПовторнаяВставкаДаётСледующийСуффикс()
  {
    var taken = new List<string> { "Пластина" };
    string first = VelumTemplateCatalogRules.BuildUniqueVirtualComponentName("Пластина", taken);
    taken.Add(first);
    string second = VelumTemplateCatalogRules.BuildUniqueVirtualComponentName("Пластина", taken);
    Assert.Equal("Пластина-2", first);
    Assert.Equal("Пластина-3", second);
  }

  /// <summary>
  /// Случай 93: автоназначенное имя КБ важнее имени шаблона; пустые варианты
  /// пропускаются по цепочке, полностью пустой набор даёт «Компонент».
  /// </summary>
  [Theory]
  [InlineData("Вал-7", "Пластина", "2", "Вал-7")]
  [InlineData(null, "Пластина", "2", "Пластина")]
  [InlineData("", "Пластина", "2", "Пластина")]
  [InlineData(null, null, "2", "2")]
  [InlineData(null, "", "", "Компонент")]
  [InlineData("Вал/7", "Пластина", "2", "Вал_7")]
  public void ИмяКомпонента_АвтоИмяВажнееШаблона(
      string autoName, string displayName, string templateId, string expected)
  {
    Assert.Equal(
        expected,
        VelumTemplateCatalogRules.ResolveVirtualComponentBaseName(autoName, displayName, templateId));
  }

  /// <summary>
  /// Случай 72: базовый идентификатор шаблона строится из имени файла, а не из имени записи;
  /// двойное расширение шаблона (.prtdot) и папки отбрасываются.
  /// </summary>
  [Theory]
  [InlineData("Вал.prtdot", "вал")]
  [InlineData("C:\\Templates\\Каталоги\\Ось.asmdot", "ось")]
  [InlineData("/templates/лист.drwdot", "лист")]
  [InlineData("Шаблон вала.sldprt", "шаблон_вала")]
  [InlineData("Мой Файл.PRTDOT", "мой_файл")]
  public void ИдентификаторИзФайла_БерётИмяБезРасширений(string file, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.SuggestTemplateId(file));
  }

  /// <summary>
  /// Случай 72: пустой путь или имя, состоящее только из расширения, — пустая подсказка id
  /// (тогда вызывающий откатывается на имя записи).
  /// </summary>
  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData(".prtdot")]
  public void ИдентификаторИзФайла_ПустойВходДаётПустуюПодсказку(string file)
  {
    Assert.Equal(string.Empty, VelumTemplateCatalogRules.SuggestTemplateId(file));
  }

  /// <summary>
  /// Случай 72: версия в имени файла не режется до цифр — срезаются только остаточные
  /// расширения документов (.prt/.asm/.drw после первого среза).
  /// </summary>
  [Theory]
  [InlineData("Вал_v1.2.prtdot", "вал_v1.2")]
  [InlineData("Кронейн.2.prt", "кронейн.2")]
  public void ИдентификаторИзФайла_НеРежетТочкиВерсий(string file, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.SuggestTemplateId(file));
  }

  /// <summary>
  /// Случай 73: параметры листового металла («Толщина@Листовой металл», «Коэф. смещения@…»)
  /// не являются DisplayDimension и читаются через менеджер уравнений. Левая часть уравнения
  /// (<c>"Толщина@Листовой металл"=2</c>) разбирается в имя параметра; имена фич с точкой
  /// внутри не обрезаются (точка есть только в имени размера, до <c>@</c>).
  /// </summary>
  [Theory]
  [InlineData("\"Толщина@Листовой металл\"=2", "Толщина@Листовой металл")]
  [InlineData("\"D12@Листовой металл\"= 3.5", "D12@Листовой металл")]
  [InlineData("D1@Эскиз1=10", "D1@Эскиз1")]
  [InlineData("\"Коэф. смещения@Листовой металл\"=0.45", "Коэф. смещения@Листовой металл")]
  [InlineData("$G_GLOBAL=5", "$G_GLOBAL")]
  [InlineData("\"Толщина@Листовой металл@Деталь1.Part\"=2", "Толщина@Листовой металл")]
  [InlineData("", "")]
  [InlineData(null, "")]
  [InlineData("   ", "")]
  public void Уравнение_ЛеваяЧастьРазбираетсяВИмяПараметра(string equation, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.ParseEquationParameterName(equation));
  }

  /// <summary>
  /// Случай 73: имена листового металла с точкой в имени размера («Коэф. смещения@…»)
  /// нормализация не портит — точка в первом сегменте (до <c>@</c>) остаётся.
  /// </summary>
  [Theory]
  [InlineData("Толщина@Листовой металл", "Толщина@Листовой металл")]
  [InlineData("D1@Листовой металл", "D1@Листовой металл")]
  public void ИмяРазмера_ЛистовойМеталл_СохраняетсяБезПотерь(string name, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.NormalizeDimensionName(name));
  }

  /// <summary>
  /// Случай 73: TryParseSheetMetalParameter распознаёт именные параметры листового металла
  /// и возвращает имя свойства ISheetMetalFeatureData + имя фичи.
  /// </summary>
  [Theory]
  [InlineData("Толщина@Листовой металл1", "Thickness", "Листовой металл1")]
  [InlineData("Радиус гиба@Листовой металл1", "BendRadius", "Листовой металл1")]
  [InlineData("K-фактор@Листовой металл1", "KFactor", "Листовой металл1")]
  [InlineData("Гибка@Листовой металл1", "BendAllowance", "Листовой металл1")]
  [InlineData("D1@Листовой металл1", null, null)]   // D-номер — не именованный параметр
  [InlineData("Толщина", null, null)]               // нет @ — не параметр листа
  [InlineData("D1@Эскиз1", null, null)]             // размер эскиза — не листовой
  public void TryParseSheetMetalParameter_РазбираетИмяПараметраЛиста(
      string name, string expectedProperty, string expectedFeature)
  {
    bool ok = VelumTemplateCatalogRules.TryParseSheetMetalParameter(name, out string prop, out string feat);
    if (expectedProperty == null)
    {
      Assert.False(ok);
      Assert.Equal(string.Empty, prop);
      Assert.Equal(string.Empty, feat);
    }
    else
    {
      Assert.True(ok);
      Assert.Equal(expectedProperty, prop);
      Assert.Equal(expectedFeature, feat);
    }
  }

  /// <summary>
  /// Случай 92: путь временного файла детали-шаблона (<c>&lt;temp&gt;\VelumTemplates\&lt;id&gt;_&lt;guid&gt;.sldprt</c>)
  /// распознаётся, чтобы ExternalId не записывался для виртуального компонента.
  /// </summary>
  [Theory]
  [InlineData(@"C:\Users\test\AppData\Local\Temp\VelumTemplates\2_ef7086b601d14dfca9e148c06570fb9b.sldprt",
      @"C:\Users\test\AppData\Local\Temp\", true)]
  [InlineData(@"C:\Users\test\AppData\Local\Temp\VelumTemplates\2_ef7086b601d14dfca9e148c06570fb9b.SLDPRT",
      @"C:\Users\test\AppData\Local\Temp", true)]
  [InlineData(@"C:\Work\Parts\detail.sldprt", @"C:\Users\test\AppData\Local\Temp\", false)]
  [InlineData(@"C:\Users\test\AppData\Local\Temp\Other\detail.sldprt",
      @"C:\Users\test\AppData\Local\Temp\", false)]
  [InlineData(@"C:\Users\test\AppData\Local\Temp\VelumTemplates\detail.sldasm",
      @"C:\Users\test\AppData\Local\Temp\", false)]
  [InlineData("", @"C:\Users\test\AppData\Local\Temp\", false)]
  [InlineData(null, @"C:\Users\test\AppData\Local\Temp\", false)]
  public void IsTemporaryTemplatePartPath_РаспознаётВременныйФайлШаблона(
      string path, string tempRoot, bool expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.IsTemporaryTemplatePartPath(path, tempRoot));
  }

  // ── Имя параметра по кодам справочника (контекстное меню таблицы параметров) ──

  /// <summary>
  /// Имя параметра собирается из выбранных кодов через <c>_</c>: часть можно не выбирать
  /// ни в одном из трёх списков, выбрать в одном, двух или трёх.
  /// </summary>
  [Theory]
  [InlineData(new[] { "len", "", "" }, "len")]
  [InlineData(new[] { "len", "lnk", "" }, "len_lnk")]
  [InlineData(new[] { "len", "lnk", "top" }, "len_lnk_top")]
  [InlineData(new[] { "", "lnk", "" }, "lnk")]
  [InlineData(new[] { "", "", "" }, "")]
  [InlineData(null, "")]
  public void BuildParameterNameFromCodes_СклеиваетКодыЧерезПодчёркивание(
      string[] codes, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.BuildParameterNameFromCodes(codes));
  }

  /// <summary>
  /// Описание параметра — смыслы выбранных кодов через пробел; коды без записи
  /// в справочнике и пустые части пропускаются.
  /// </summary>
  [Fact]
  public void BuildParameterDescriptionFromCodes_СклеиваетСмыслыЧерезПробел()
  {
    var meanings = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
    {
      { "len", "длина" },
      { "lnk", "слева" },
      { "thk", "толщина" }
    };

    Assert.Equal("длина слева",
        VelumTemplateCatalogRules.BuildParameterDescriptionFromCodes(
            new[] { "len", "lnk", "" }, meanings));
    Assert.Equal("толщина",
        VelumTemplateCatalogRules.BuildParameterDescriptionFromCodes(
            new[] { "thk", "", "" }, meanings));
    Assert.Equal(string.Empty,
        VelumTemplateCatalogRules.BuildParameterDescriptionFromCodes(
            new[] { "???", "", "" }, meanings));
    Assert.Equal(string.Empty,
        VelumTemplateCatalogRules.BuildParameterDescriptionFromCodes(
            new string[0], meanings));
  }

  /// <summary>
  /// Полное имя параметра в шаблоне должно быть уникальным: коллизия (в том числе
  /// без учёта регистра и при другом суффиксе фичи) блокирует применение имени.
  /// Список <paramref name="others"/> — имена других параметров (редактируемое исключено).
  /// </summary>
  [Theory]
  [InlineData("len_lnk@Эскиз1", new[] { "len_lnk@Эскиз1" }, false)]
  [InlineData("LEN_LNK@Эскиз1", new[] { "len_lnk@Эскиз1" }, false)]
  [InlineData("len_lnk@Эскиз2", new[] { "len_lnk@Эскиз1" }, true)]
  [InlineData("wid@Эскиз1", new[] { "len_lnk@Эскиз1" }, true)]
  [InlineData("len_lnk@Эскиз1", new string[0], true)]
  [InlineData("", new[] { "len_lnk@Эскиз1" }, false)]
  public void TryValidateParameterNameUnique_ПроверяетУникальностьПолногоИмени(
      string newName, string[] others, bool expected)
  {
    string error;
    bool ok = VelumTemplateCatalogRules.TryValidateParameterNameUnique(
        newName, others, out error);

    Assert.Equal(expected, ok);
    if (!expected)
      Assert.False(string.IsNullOrEmpty(error));
  }

  /// <summary>
  /// Буквенный код в описании параметра («Ш: ширина») отделяется от текста;
  /// кодом считается только последовательность букв перед двоеточием.
  /// </summary>
  [Theory]
  [InlineData("Ш: ширина", "Ш", "ширина", true)]
  [InlineData("Ш:ширина", "Ш", "ширина", true)]
  [InlineData("Длина: длина кромки", "Длина", "длина кромки", true)]
  [InlineData("Ширина", "", "Ширина", false)]
  [InlineData("", "", "", false)]
  [InlineData("D1: Ширина", "D1", "Ширина", true)]
  [InlineData("12: Ширина", "", "12: Ширина", false)]
  [InlineData("Оченьдлинноеимя: Ширина", "", "Оченьдлинноеимя: Ширина", false)]
  public void TrySplitDescriptionCode_ОтделяетБуквенныйКод(
      string description, string expectedCode, string expectedText, bool expected)
  {
    string code;
    string text;
    bool ok = VelumTemplateCatalogRules.TrySplitDescriptionCode(description, out code, out text);

    Assert.Equal(expected, ok);
    Assert.Equal(expectedCode, code);
    Assert.Equal(expectedText, text);
  }

  /// <summary>
  /// Обновление описания по смыслу из справочника сохраняет буквенный код:
  /// «Ш: ширина» + «длина» → «Ш: длина». Без кода описание заменяется смыслом.
  /// </summary>
  [Theory]
  [InlineData("Ш: ширина", "длина", "Ш: длина")]
  [InlineData("Ш:ширина", "длина", "Ш: длина")]
  [InlineData("Ширина", "длина", "длина")]
  [InlineData("", "длина", "длина")]
  [InlineData(null, "длина", "длина")]
  public void ApplyMeaningToDescription_СохраняетБуквенныйКод(
      string description, string meaning, string expected)
  {
    Assert.Equal(expected, VelumTemplateCatalogRules.ApplyMeaningToDescription(description, meaning));
  }

  /// <summary>
  /// Разбор JSON-объекта справочника кодов: берутся записи массива <c>tokens</c> с валидным
  /// <c>code</c>/<c>meaning</c>/<c>kind</c>; битый или пустой текст не роняет разбор
  /// (возвращается false и ошибка в проблемах загрузки).
  /// </summary>
  [Fact]
  public void ParseСправочникаКодов_БерётТокеныСKind()
  {
    const string json = @"{
      ""version"": ""2026-12-31"",
      ""conventions"": { ""delimiter"": ""_"" },
      ""tokens"": [
        { ""code"": ""thk"", ""meaning"": ""толщина"", ""kind"": ""type"", ""valueType"": ""dimension"", ""note"": ""аналог s"" },
        { ""code"": ""len"", ""meaning"": ""длина"", ""kind"": ""type"", ""valueType"": ""dimension"" },
        { ""code"": ""lnk"", ""meaning"": ""слева"", ""kind"": ""qualifier"", ""valueType"": null }
      ]
    }";
    var codes = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    var issues = new List<VelumTemplateCodesIssue>();

    bool ok = VelumTemplateParameterCodes.Parse(json, codes, issues);

    Assert.True(ok);
    Assert.Equal(3, codes.Count);
    Assert.Equal("толщина", codes["thk"]);
    Assert.Equal("длина", codes["len"]);
    Assert.Equal("слева", codes["lnk"]);
    Assert.Empty(issues);
  }

  /// <summary>Пустой и битый текст справочника дают пустой результат без исключения.</summary>
  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("не json")]
  [InlineData(@"{ ""version"": ""1"" }")]
  [InlineData(@"{ ""version"": ""1"", ""tokens"": [] }")]
  public void ParseСправочникаКодов_ПустойИлиБитыйТекст(string json)
  {
    var codes = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    var issues = new List<VelumTemplateCodesIssue>();
    VelumTemplateParameterCodes.Parse(json, codes, issues);
    Assert.Empty(codes);
  }

  /// <summary>
  /// Старый формат (массив токенов без <c>kind</c>) не поддерживается: разбор возвращает
  /// false и добавляет ошибку в проблемы загрузки.
  /// </summary>
  [Fact]
  public void ParseСправочникаКодов_СтарыйМассивОтклоняется()
  {
    const string json = @"[{ ""code"": ""len"", ""meaning"": ""длина"" }]";
    var codes = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    var issues = new List<VelumTemplateCodesIssue>();

    bool ok = VelumTemplateParameterCodes.Parse(json, codes, issues);

    Assert.False(ok);
    Assert.Empty(codes);
    Assert.Contains(issues, i => i.Severity == VelumTemplateCodesIssueSeverity.Error);
  }

  /// <summary>
  /// Инварианты записи: битые записи отклоняются с предупреждением, остальные работают
  /// (запись K-фактора со старым kind-дефектом не роняет справочник).
  /// </summary>
  [Fact]
  public void ParseСправочникаКодов_БитыеЗаписиОтклоняютсяСWarning()
  {
    const string json = @"{
      ""tokens"": [
        { ""code"": ""len"", ""meaning"": ""длина"", ""kind"": ""type"", ""valueType"": ""dimension"" },
        { ""code"": ""kfa"", ""meaning"": ""K-фактор"", ""kind"": ""type"", ""valueType"": null },
        { ""code"": ""ang"", ""meaning"": ""угол"", ""kind"": ""qualifier"", ""valueType"": ""dimension"" },
        { ""code"": ""LEN"", ""meaning"": ""дубликат"", ""kind"": ""type"", ""valueType"": ""dimension"" },
        { ""code"": ""too_long"", ""meaning"": ""маска"", ""kind"": ""type"", ""valueType"": ""dimension"" },
        { ""code"": ""num"", ""meaning"": ""количество"", ""kind"": ""unknown_kind"", ""valueType"": ""dimension"" },
        { ""code"": ""dst"", ""meaning"": ""расстояние"", ""kind"": ""type"" },
        { ""code"": ""gap"", ""meaning"": ""зазор"", ""kind"": ""type"", ""valueType"": ""mystery"" }
      ]
    }";
    var codes = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    var issues = new List<VelumTemplateCodesIssue>();

    bool ok = VelumTemplateParameterCodes.Parse(json, codes, issues);

    Assert.True(ok);
    Assert.Single(codes);
    Assert.Equal("длина", codes["len"]);
    int warnings = issues.Where(i => i.Severity == VelumTemplateCodesIssueSeverity.Warning).Count();
    Assert.Equal(7, warnings);
  }

  /// <summary>
  /// Дубликат кода — ошибка загрузки: в справочнике остаётся первая запись,
  /// вторая отклоняется с указанием обоих смыслов.
  /// </summary>
  [Fact]
  public void ParseСправочникаКодов_ДубликатКодаЕстьОшибка()
  {
    const string json = @"{
      ""tokens"": [
        { ""code"": ""len"", ""meaning"": ""длина"", ""kind"": ""type"", ""valueType"": ""dimension"" },
        { ""code"": ""len"", ""meaning"": ""длина окружности"", ""kind"": ""type"", ""valueType"": ""dimension"" }
      ]
    }";
    var codes = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    var issues = new List<VelumTemplateCodesIssue>();

    bool ok = VelumTemplateParameterCodes.Parse(json, codes, issues);

    Assert.True(ok);
    Assert.Single(codes);
    Assert.Equal("длина", codes["len"]);
    var error = Assert.Single(issues, i => i.Severity == VelumTemplateCodesIssueSeverity.Error);
    Assert.Contains("длина", error.Message);
    Assert.Contains("длина окружности", error.Message);
  }

  /// <summary>
  /// Дубликат смысла — предупреждение: оба кода в справочнике, но второй недостижим
  /// из поиска по смыслу.
  /// </summary>
  [Fact]
  public void ParseСправочникаКодов_ДубликатСмыслаЕстьWarning()
  {
    const string json = @"{
      ""tokens"": [
        { ""code"": ""len"", ""meaning"": ""длина"", ""kind"": ""type"", ""valueType"": ""dimension"" },
        { ""code"": ""lng"", ""meaning"": ""длина"", ""kind"": ""type"", ""valueType"": ""dimension"" }
      ]
    }";
    var codes = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    var issues = new List<VelumTemplateCodesIssue>();

    bool ok = VelumTemplateParameterCodes.Parse(json, codes, issues);

    Assert.True(ok);
    Assert.Equal(2, codes.Count);
    var warning = Assert.Single(issues, i => i.Severity == VelumTemplateCodesIssueSeverity.Warning);
    Assert.Contains("lng", warning.Message);
    Assert.Contains("len", warning.Message);
  }

  /// <summary>
  /// Разбор имени параметра по грамматике справочника: <c>type → entity → qualifier</c>.
  /// Кейсы приёмки ТЗ: <c>dia_thr</c>, <c>num_hol</c>; имя с qualifier первым токеном —
  /// «не парсится». Индексные суффиксы разбираются отдельным тестом
  /// <c>TryParseParameterName_ИндексныйСуффиксНеЯвляетсяТокеном</c> (случай 160); здесь
  /// конвенции без <c>indexSuffixes</c>, поэтому «pos_x» остаётся «не парсится».
  /// </summary>
  [Theory]
  [InlineData("dia_thr@Эскиз1", new[] { "dia", "thr" }, true)]
  [InlineData("num_hol", new[] { "num", "hol" }, true)]
  [InlineData("thr_dia", null, false)]
  [InlineData("thr_len", null, false)]
  [InlineData("pos_x", null, false)]
  [InlineData("D1@Эскиз1", null, false)]
  [InlineData("Толщина@Листовой металл1", null, false)]
  [InlineData("", null, false)]
  public void TryParseParameterName_РазбираетПоГрамматике(string fullName, string[] expected, bool expectedParsed)
  {
    var repository = new VelumTemplateTokenRepository();
    // Тестовый проект линкует чистый разбор: репозиторий загружается из fixture-каталога,
    // поэтому проверяем поведение на пустом (не загруженном) репозитории и на разобранном вручную.
    Assert.False(VelumTemplateCatalogRules.TryParseParameterName(fullName, repository, out _));

    var tokens = new List<VelumTemplateToken>
    {
      new VelumTemplateToken { Code = "dia", Meaning = "диаметр", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "num", Meaning = "количество", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "len", Meaning = "длина", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "thr", Meaning = "резьба", Kind = VelumTemplateTokenKind.Entity },
      new VelumTemplateToken { Code = "hol", Meaning = "отверстие", Kind = VelumTemplateTokenKind.Entity },
      new VelumTemplateToken { Code = "lnk", Meaning = "слева", Kind = VelumTemplateTokenKind.Qualifier },
      new VelumTemplateToken { Code = "out", Meaning = "наружный", Kind = VelumTemplateTokenKind.Qualifier }
    };

    // Репозиторий без загрузки не парсит; GrammarRepository — тестовая обёртка с теми же индексами.
    var grammar = new GrammarRepository(tokens);
    grammar.Repository.SetConventionsForTests(Newtonsoft.Json.Linq.JObject.Parse(
        @"{ ""delimiter"": ""_"" }"));
    List<string> codes;
    bool parsed = VelumTemplateCatalogRules.TryParseParameterName(fullName, grammar.Repository, out codes);

    Assert.Equal(expectedParsed, parsed);
    if (expectedParsed)
      Assert.Equal(expected, codes);
  }

  /// <summary>
  /// Миграция описаний проверяется по ВСЕМ токенам имени (баг 1): для составного
  /// <c>dia_in</c> ожидаемое описание — «диаметр внутренний» (смыслы dia + in),
  /// а не «диаметр» по одному первому коду. Составное описание, соответствующее всем
  /// токенам, не даёт предложения; расхождение — даёт, с сохранением буквенного кода.
  /// </summary>
  [Fact]
  public void TryBuildDescriptionMigrationSuggestion_СоставноеИмяСравнениеПоВсемТокенам()
  {
    var grammar = new GrammarRepository(new List<VelumTemplateToken>
    {
      new VelumTemplateToken { Code = "dia", Meaning = "диаметр", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "thr", Meaning = "резьба", Kind = VelumTemplateTokenKind.Entity },
      new VelumTemplateToken { Code = "in", Meaning = "внутренний", Kind = VelumTemplateTokenKind.Qualifier },
      new VelumTemplateToken { Code = "out", Meaning = "наружный", Kind = VelumTemplateTokenKind.Qualifier },
      new VelumTemplateToken { Code = "len", Meaning = "длина", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "lnk", Meaning = "слева", Kind = VelumTemplateTokenKind.Qualifier },
      new VelumTemplateToken { Code = "d", Meaning = "диаметр", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension }
    });
    grammar.Repository.SetConventionsForTests(Newtonsoft.Json.Linq.JObject.Parse(
        @"{ ""delimiter"": ""_"" }"));
    VelumTemplateTokenRepository repository = grammar.Repository;

    // Прямая проверка разбора на том же репозитории: «dia_in» = Type+Qualifier — парсится
    // (промежуточная роль entity опциональна: сегменты сопоставляются с ролями по порядку,
    // пропуская роли, которых в имени нет).
    List<string> parseCodes;
    bool parsedOk = VelumTemplateCatalogRules.TryParseParameterName("dia_in@Эскиз1", repository, out parseCodes);
    Assert.True(parsedOk, "ожидался разбор «dia_in» (dia=type, in=qualifier); codes="
        + string.Join(",", parseCodes.ToArray()));
    Assert.Equal(new[] { "dia", "in" }, parseCodes);

    // Составное описание соответствует всем токенам — миграция не нужна.
    string proposed;
    Assert.False(VelumTemplateCatalogRules.TryBuildDescriptionMigrationSuggestion(
        "dia_in@Эскиз1", "диаметр внутренний", repository, out proposed));
    Assert.Equal(string.Empty, proposed);

    // Регистр и кратность пробелов не учитываются.
    Assert.False(VelumTemplateCatalogRules.TryBuildDescriptionMigrationSuggestion(
        "dia_in@Эскиз1", "Диаметр  внутренний", repository, out proposed));

    // Описание по одному первому коду («диаметр») — расхождение с ожидаемым «диаметр
    // внутренний»: миграция ПРЕДЛАГАЕТСЯ (старый код сравнивал описание только со смыслом
    // «dia» и ложно считал его корректным — баг 1).
    Assert.True(VelumTemplateCatalogRules.TryBuildDescriptionMigrationSuggestion(
        "dia_in@Эскиз1", "диаметр", repository, out proposed),
        "ожидалась миграция: «диаметр» не равно «диаметр внутренний»");
    Assert.Equal("диаметр внутренний", proposed);

    // Расхождение — миграция предлагается, текст после «:» заменяется смыслом всех токенов.
    Assert.True(VelumTemplateCatalogRules.TryBuildDescriptionMigrationSuggestion(
        "dia_in@Эскиз1", "П1: диаметр наружный", repository, out proposed),
        "ожидалась миграция: описание «П1: диаметр наружный» не равно «диаметр внутренний»");
    Assert.Equal("П1: диаметр внутренний", proposed);

    // Буквенный код не мешает сравнению: «П1: диаметр внутренний» эквивалентен ожидаемому.
    Assert.False(VelumTemplateCatalogRules.TryBuildDescriptionMigrationSuggestion(
        "dia_in@Эскиз1", "П1: диаметр внутренний", repository, out proposed));

    // Неразбираемое имя (легаси D1@…) — предложения нет (E224).
    Assert.False(VelumTemplateCatalogRules.TryBuildDescriptionMigrationSuggestion(
        "D1@Эскиз1", "какой-то текст", repository, out proposed));

    // Пустое описание — миграция не нужна.
    Assert.False(VelumTemplateCatalogRules.TryBuildDescriptionMigrationSuggestion(
        "dia_in@Эскиз1", "", repository, out proposed));
  }

  /// <summary>
  /// Деление полного имени на код-часть и суффикс фичи (баг 3): новое имя = новое
  /// код-имя + прежний суффикс <c>@фича</c>.
  /// </summary>
  [Theory]
  [InlineData("dia_in@Эскиз1", "dia_in", "@Эскиз1")]
  [InlineData("D1@Эскиз1", "D1", "@Эскиз1")]
  [InlineData("dia_in", "dia_in", "")]
  [InlineData("@Эскиз1", "", "@Эскиз1")]
  [InlineData("", "", "")]
  public void TrySplitDimensionName_ДелитИмяНаЧастьИСуффикс(
      string fullName, string expectedNamePart, string expectedSuffix)
  {
    string namePart;
    string featureSuffix;
    VelumTemplateCatalogRules.TrySplitDimensionName(fullName, out namePart, out featureSuffix);

    Assert.Equal(expectedNamePart, namePart);
    Assert.Equal(expectedSuffix, featureSuffix);
  }

  /// <summary>
  /// Валидация собранного имени (слот «Индекс»): индекс допускается только после сущности;
  /// индекс вне whitelist, первый сегмент не-тип и повтор кода отклоняются.
  /// Кейсы приёмки ТЗ: <c>dia_hol_a</c> валидно; <c>dia_a</c> (индекс без сущности) — нет.
  /// </summary>
  [Theory]
  [InlineData("dia", true)]              // только тип
  [InlineData("dia_thr", true)]          // тип + сущность
  [InlineData("dia_in", true)]           // тип + уточнитель (сущность опциональна)
  [InlineData("dia_hol_a", true)]        // тип + сущность + индекс
  [InlineData("dia_hol_in_a", true)]     // тип + сущность + уточнитель + индекс
  [InlineData("", false)]                // пустое имя
  [InlineData("dia__a", false)]          // пустой сегмент
  [InlineData("dia_a", false)]           // индекс без сущности
  [InlineData("dia_hol_z", false)]       // суффикс вне whitelist — не токен и не индекс
  [InlineData("dia_hol_a_b", false)]     // индекс только последний сегмент
  [InlineData("hol_dia", false)]         // первый сегмент — не тип
  [InlineData("dia_dia", false)]         // повтор кода
  public void TryValidateParameterName_ИндексТолькоПослеСущности(string name, bool expectedValid)
  {
    VelumTemplateTokenRepository repository = NewIndexTestRepository();

    string error;
    bool valid = VelumTemplateCatalogRules.TryValidateParameterName(name, repository, out error);

    Assert.Equal(expectedValid, valid);
    if (!expectedValid)
      Assert.False(string.IsNullOrEmpty(error), "для невалидного имени ожидалось сообщение об ошибке");
  }

  /// <summary>
  /// Текст ошибки «индекс без сущности» — из ТЗ: «индекс допускается только после сущности».
  /// </summary>
  [Fact]
  public void TryValidateParameterName_ИндексБезСущности_ТекстОшибки()
  {
    VelumTemplateTokenRepository repository = NewIndexTestRepository();

    string error;
    Assert.False(VelumTemplateCatalogRules.TryValidateParameterName("dia_a", repository, out error));
    Assert.Contains("Индекс допускается только после сущности", error);
  }

  /// <summary>
  /// Пустой <c>conventions.indexSuffixes</c>: валидатор дублирует проверку whitelist —
  /// суффикс <c>a</c> отклоняется как неизвестный сегмент (программная сборка имени).
  /// </summary>
  [Fact]
  public void TryValidateParameterName_ПустойWhitelist_СуффиксОтклоняется()
  {
    var grammar = new GrammarRepository(new List<VelumTemplateToken>
    {
      new VelumTemplateToken { Code = "dia", Meaning = "диаметр", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "hol", Meaning = "отверстие", Kind = VelumTemplateTokenKind.Entity }
    });
    grammar.Repository.SetConventionsForTests(Newtonsoft.Json.Linq.JObject.Parse(
        @"{ ""delimiter"": ""_"" }"));

    Assert.True(grammar.Repository.GetIndexSuffixes().Count == 0);

    string error;
    Assert.False(VelumTemplateCatalogRules.TryValidateParameterName(
        "dia_hol_a", grammar.Repository, out error));
    Assert.Contains("conventions.indexSuffixes", error);
  }

  /// <summary>Незагруженный репозиторий: валидация невозможна — имя отклоняется.</summary>
  [Fact]
  public void TryValidateParameterName_РепозиторийНеЗагружен_Отклоняет()
  {
    var repository = new VelumTemplateTokenRepository();

    string error;
    Assert.False(VelumTemplateCatalogRules.TryValidateParameterName(
        "dia_hol_a", repository, out error));
    Assert.Contains("Справочник токенов не загружен", error);
  }

  /// <summary>
  /// Разбор имени с индексным суффиксом (случай 160): последний сегмент, совпадающий с
  /// <c>conventions.indexSuffixes</c>, трактуется как индекс (<c>conventions.parseRule</c>) —
  /// не токен словаря и не входит в codes. До правки <c>dia_hol_a</c> не разбиралось
  /// (индексные суффиксы были «резервом»), и переименование в файле шаблона пропускалось —
  /// имя оставалось <c>D1@Эскиз1</c>.
  /// </summary>
  [Theory]
  [InlineData("dia_hol_a", new[] { "dia", "hol" })]
  [InlineData("dst_hol_a", new[] { "dst", "hol" })]
  [InlineData("num_hol_a", new[] { "num", "hol" })]
  [InlineData("dia_hol_in_a", new[] { "dia", "hol", "in" })]
  [InlineData("dia_hol_a@Эскиз1", new[] { "dia", "hol" })]
  [InlineData("dia_a", new[] { "dia" })]
  [InlineData("dia_in_a", new[] { "dia", "in" })]
  [InlineData("pos_x", new[] { "pos" })]
  public void TryParseParameterName_ИндексныйСуффиксНеЯвляетсяТокеном(
      string fullName, string[] expectedCodes)
  {
    VelumTemplateTokenRepository repository = NewIndexParseRepository();

    List<string> codes;
    bool parsed = VelumTemplateCatalogRules.TryParseParameterName(fullName, repository, out codes);

    Assert.True(parsed, "имя с индексным суффиксом должно разбираться: " + fullName);
    Assert.Equal(expectedCodes, codes);
  }

  /// <summary>
  /// Границы разбора индекса (случай 160): одиночный суффикс именем не является.
  /// Индекс без сущности («dia_a») разбором допускается — запрет «индекс только после
  /// сущности» живёт в <c>TryValidateParameterName</c> (валидация формы), а разбор
  /// шире: имена попадают в переименование и статусы независимо от валидатора.
  /// </summary>
  [Fact]
  public void TryParseParameterName_ОдиночныйСуффиксНеРазбирается()
  {
    VelumTemplateTokenRepository repository = NewIndexParseRepository();

    List<string> codes;
    Assert.False(VelumTemplateCatalogRules.TryParseParameterName("a", repository, out codes));
    Assert.Empty(codes);
  }

  /// <summary>
  /// Сегмент вне whitelist («z») токеном не является — имя «dia_hol_z» не парсится
  /// (молчаливого отбрасывания неизвестного сегмента нет); два суффикса подряд
  /// («dia_hol_a_b») не парсятся — отсечён только последний сегмент, «a» остаётся неизвестным.
  /// </summary>
  [Theory]
  [InlineData("dia_hol_z", null, false)]
  [InlineData("dia_hol_a_b", null, false)]
  public void TryParseParameterName_СегментВнеWhitelistНеРазбирается(string fullName, string[] expected, bool expectedParsed)
  {
    VelumTemplateTokenRepository repository = NewIndexParseRepository();

    List<string> codes;
    bool parsed = VelumTemplateCatalogRules.TryParseParameterName(fullName, repository, out codes);

    Assert.Equal(expectedParsed, parsed);
    if (expectedParsed)
      Assert.Equal(expected, codes);
  }

  /// <summary>
  /// Без <c>indexSuffixes</c> в конвенциях суффикс <c>a</c> неизвестен — имя с ним
  /// не парсится (поведение до появления слота «Индекс» сохраняется для справочников
  /// без блока indexSuffixes).
  /// </summary>
  [Fact]
  public void TryParseParameterName_БезIndexSuffixesСуффиксНеРазбирается()
  {
    var grammar = new GrammarRepository(new List<VelumTemplateToken>
    {
      new VelumTemplateToken { Code = "dia", Meaning = "диаметр", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "hol", Meaning = "отверстие", Kind = VelumTemplateTokenKind.Entity }
    });
    grammar.Repository.SetConventionsForTests(Newtonsoft.Json.Linq.JObject.Parse(
        @"{ ""delimiter"": ""_"" }"));

    List<string> codes;
    Assert.False(VelumTemplateCatalogRules.TryParseParameterName(
        "dia_hol_a", grammar.Repository, out codes));
  }

  /// <summary>
  /// Репозиторий для тестов разбора с индексом: токены dia/dst/num/hol/in/pos +
  /// <c>indexSuffixes</c> из справочника (a, b, c, x, y, u, d).
  /// </summary>
  /// <returns>Репозиторий с наполненными индексами и конвенциями.</returns>
  private static VelumTemplateTokenRepository NewIndexParseRepository()
  {
    var grammar = new GrammarRepository(new List<VelumTemplateToken>
    {
      new VelumTemplateToken { Code = "dia", Meaning = "диаметр", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "dst", Meaning = "расстояние", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "num", Meaning = "количество", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "pos", Meaning = "координата", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "hol", Meaning = "отверстие", Kind = VelumTemplateTokenKind.Entity },
      new VelumTemplateToken { Code = "in", Meaning = "внутренний", Kind = VelumTemplateTokenKind.Qualifier }
    });
    grammar.Repository.SetConventionsForTests(Newtonsoft.Json.Linq.JObject.Parse(
        @"{ ""delimiter"": ""_"", ""indexSuffixes"": [""a"", ""b"", ""c"", ""x"", ""y"", ""u"", ""d""] }"));
    return grammar.Repository;
  }

  /// <summary>
  /// Репозиторий для индексных тестов: токены dia/thr/hol/in/lnk + conventions с
  /// <c>indexSuffixes</c> из справочника (a, b, c, x, y, u, d).
  /// </summary>
  /// <returns>Репозиторий с наполненными индексами и конвенциями.</returns>
  private static VelumTemplateTokenRepository NewIndexTestRepository()
  {
    var grammar = new GrammarRepository(new List<VelumTemplateToken>
    {
      new VelumTemplateToken { Code = "dia", Meaning = "диаметр", Kind = VelumTemplateTokenKind.Type, ValueType = VelumTemplateTokenValueType.Dimension },
      new VelumTemplateToken { Code = "thr", Meaning = "резьба", Kind = VelumTemplateTokenKind.Entity },
      new VelumTemplateToken { Code = "hol", Meaning = "отверстие", Kind = VelumTemplateTokenKind.Entity },
      new VelumTemplateToken { Code = "in", Meaning = "внутренний", Kind = VelumTemplateTokenKind.Qualifier },
      new VelumTemplateToken { Code = "lnk", Meaning = "слева", Kind = VelumTemplateTokenKind.Qualifier }
    });
    grammar.Repository.SetConventionsForTests(Newtonsoft.Json.Linq.JObject.Parse(
        @"{ ""delimiter"": ""_"", ""indexSuffixes"": [""a"", ""b"", ""c"", ""x"", ""y"", ""u"", ""d""] }"));
    return grammar.Repository;
  }

  /// <summary>
  /// Тестовая обёртка: наполняет репозиторий токенами без чтения файла
  /// (<see cref="VelumTemplateTokenRepository.SeedForTests"/>).
  /// </summary>
  private sealed class GrammarRepository
  {
    /// <summary>Создаёт обёртку и наполняет репозиторий токенами.</summary>
    /// <param name="tokens">Токены справочника.</param>
    internal GrammarRepository(List<VelumTemplateToken> tokens)
    {
      Repository = new VelumTemplateTokenRepository();
      Repository.SeedForTests(tokens);
    }

    /// <summary>Реозиторий с наполненными индексами.</summary>
    internal VelumTemplateTokenRepository Repository { get; }
  }
}
