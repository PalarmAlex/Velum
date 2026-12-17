using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Тесты маркера документа-реплея (ТЗ CadOps R14): заголовок <c>velum_replay_&lt;sessionId&gt;</c>,
  /// по которому хост записи отличает собственные реплеи агента от сессий оператора.
  /// </summary>
  public class CadReplayDocumentMarkerTests
  {
    [Fact]
    public void BuildTitle_AppendsSessionId()
    {
      Assert.Equal("velum_replay_s_20261217_001",
          CadReplayDocumentMarker.BuildTitle("s_20261217_001"));
    }

    [Fact]
    public void BuildTitle_EmptySession_KeepsPrefix()
    {
      Assert.Equal("velum_replay_", CadReplayDocumentMarker.BuildTitle(null));
      Assert.Equal("velum_replay_", CadReplayDocumentMarker.BuildTitle(string.Empty));
    }

    [Fact]
    public void IsReplayDocumentTitle_RecognizesPrefix()
    {
      Assert.True(CadReplayDocumentMarker.IsReplayDocumentTitle("velum_replay_s_001"));
      Assert.True(CadReplayDocumentMarker.IsReplayDocumentTitle("VELUM_REPLAY_s_001"));
      Assert.True(CadReplayDocumentMarker.IsReplayDocumentTitle("velum_replay_"));
    }

    [Fact]
    public void IsReplayDocumentTitle_RejectsOperatorSessions()
    {
      Assert.False(CadReplayDocumentMarker.IsReplayDocumentTitle(null));
      Assert.False(CadReplayDocumentMarker.IsReplayDocumentTitle(string.Empty));
      Assert.False(CadReplayDocumentMarker.IsReplayDocumentTitle("кубик-1.SLDPRT"));
      Assert.False(CadReplayDocumentMarker.IsReplayDocumentTitle("not_velum_replay_x"));
    }
  }
}