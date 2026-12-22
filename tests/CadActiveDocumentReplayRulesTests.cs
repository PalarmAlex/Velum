using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты выбора документа для исполнения слайса CadOps (случай 129 / E191):
  /// живой сдвиг стадии 3 исполняется в активном документе оператора, звено цепочки —
  /// в отдельном документе-реплее агента.
  /// </summary>
  public class CadActiveDocumentReplayRulesTests
  {
    [Fact]
    public void OperatorPart_NotChain_ReplaysInActiveDocument()
    {
      Assert.True(CadActiveDocumentReplayRules.ShouldReplayInActiveDocument(
          false, true, "Деталь1.SLDPRT"));
    }

    [Fact]
    public void ChainActive_ReplaysInAgentDocument()
    {
      Assert.False(CadActiveDocumentReplayRules.ShouldReplayInActiveDocument(
          true, true, "Деталь1.SLDPRT"));
    }

    [Fact]
    public void ActiveDocumentIsNotPart_ReplaysInAgentDocument()
    {
      Assert.False(CadActiveDocumentReplayRules.ShouldReplayInActiveDocument(
          false, false, "Сборка1.SLDASM"));
    }

    [Fact]
    public void ActiveDocumentIsReplayMarker_ReplaysInAgentDocument()
    {
      Assert.False(CadActiveDocumentReplayRules.ShouldReplayInActiveDocument(
          false, true, CadReplayDocumentMarker.BuildTitle("s_20261222_001")));
    }

    [Fact]
    public void NoActiveDocument_ReplaysInAgentDocument()
    {
      Assert.False(CadActiveDocumentReplayRules.ShouldReplayInActiveDocument(false, false, null));
      Assert.False(CadActiveDocumentReplayRules.ShouldReplayInActiveDocument(false, false, string.Empty));
    }
  }
}
