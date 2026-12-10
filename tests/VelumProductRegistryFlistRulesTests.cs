using Velum.UI.ProductRegistry;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты чистых правил зеркала FLIST: классификация по снимкам
  /// «файл есть/нет» и «состав расходится» → вид проблемы реестра.
  /// </summary>
  public class VelumProductRegistryFlistRulesTests
  {
    [Fact]
    public void Classify_NotSynced_ReturnsNull()
    {
      // null — зеркало не снято (старая запись): по недостоверному снимку не давим.
      Assert.Null(VelumProductRegistryFlistRules.Classify(null, null));
      Assert.Null(VelumProductRegistryFlistRules.Classify(null, true));
    }

    [Fact]
    public void Classify_FileMissing_ReturnsFlistFileMissing()
    {
      Assert.Equal(
          VelumProductRegistryProblemKind.FlistFileMissing,
          VelumProductRegistryFlistRules.Classify(false, null));
      // Для отсутствующего файла outdated бессмыслен, но даже с true важнее отсутствие.
      Assert.Equal(
          VelumProductRegistryProblemKind.FlistFileMissing,
          VelumProductRegistryFlistRules.Classify(false, true));
    }

    [Fact]
    public void Classify_FileExists_NotOutdated_ReturnsNull()
    {
      Assert.Null(VelumProductRegistryFlistRules.Classify(true, false));
      // Файл есть, состав не проверялся (null) — проблемы нет.
      Assert.Null(VelumProductRegistryFlistRules.Classify(true, null));
    }

    [Fact]
    public void Classify_FileExists_Outdated_ReturnsFlistOutdated()
    {
      Assert.Equal(
          VelumProductRegistryProblemKind.FlistOutdated,
          VelumProductRegistryFlistRules.Classify(true, true));
    }

    [Fact]
    public void Classify_NeedDrawingFalse_IgnoresProblem()
    {
      // Сборка с «Нужен чертеж = Нет» пакет чертежей не требует: любые зеркала → нет проблемы.
      Assert.Null(VelumProductRegistryFlistRules.Classify(false, true, false, null));
      Assert.Null(VelumProductRegistryFlistRules.Classify(false, true, false, true));
      Assert.Null(VelumProductRegistryFlistRules.Classify(false, true, true, true));
    }

    [Fact]
    public void Classify_BatchPrintFalse_IgnoresProblem()
    {
      // Сборка с «Пакетная печать = Нет» исключена из пакета: любые зеркала → нет проблемы.
      Assert.Null(VelumProductRegistryFlistRules.Classify(true, false, false, null));
      Assert.Null(VelumProductRegistryFlistRules.Classify(true, false, false, true));
      Assert.Null(VelumProductRegistryFlistRules.Classify(true, false, true, true));
    }

    [Fact]
    public void Classify_FlagsTrue_DelegatesToSnapshots()
    {
      // «Нужен чертеж = Да» и «Пакетная печать = Да» — поведение прежнее (по зеркалам).
      Assert.Equal(
          VelumProductRegistryProblemKind.FlistFileMissing,
          VelumProductRegistryFlistRules.Classify(true, true, false, null));
      Assert.Equal(
          VelumProductRegistryProblemKind.FlistOutdated,
          VelumProductRegistryFlistRules.Classify(true, true, true, true));
      Assert.Null(VelumProductRegistryFlistRules.Classify(true, true, true, false));
    }

    [Fact]
    public void BuildSnapshot_FileMissing_OutdatedIsNull()
    {
      (bool fileExists, bool? outdated) = VelumProductRegistryFlistRules.BuildSnapshot(false, diffIsEmpty: false);
      Assert.False(fileExists);
      Assert.Null(outdated);
    }

    [Fact]
    public void BuildSnapshot_FileExists_DiffEmpty_NotOutdated()
    {
      (bool fileExists, bool? outdated) = VelumProductRegistryFlistRules.BuildSnapshot(true, diffIsEmpty: true);
      Assert.True(fileExists);
      Assert.False(outdated);
    }

    [Fact]
    public void BuildSnapshot_FileExists_DiffNotEmpty_Outdated()
    {
      (bool fileExists, bool? outdated) = VelumProductRegistryFlistRules.BuildSnapshot(true, diffIsEmpty: false);
      Assert.True(fileExists);
      Assert.True(outdated);
    }

    [Fact]
    public void BuildDetail_ReturnsNonEmptyForFlistKinds()
    {
      Assert.False(string.IsNullOrWhiteSpace(
          VelumProductRegistryFlistRules.BuildDetail(VelumProductRegistryProblemKind.FlistFileMissing)));
      Assert.False(string.IsNullOrWhiteSpace(
          VelumProductRegistryFlistRules.BuildDetail(VelumProductRegistryProblemKind.FlistOutdated)));
    }

    [Fact]
    public void Priority_FileMissingBeforeOutdated()
    {
      int cmp = VelumProductRegistryProblemKindPriority.Compare(
          VelumProductRegistryProblemKind.FlistFileMissing,
          VelumProductRegistryProblemKind.FlistOutdated);
      Assert.True(cmp < 0, "Отсутствие файла должно быть важнее устаревания состава.");
    }
  }
}
