using ISIDA.Common;
using Velum.Configuration;
using Velum.SolidHomeostasis;

namespace Velum.Isida
{
  /// <summary>
  /// Синхронизация флагов среды выполнения ISIDA с <see cref="VelumAppConfig"/> (после загрузки движка или сохранения XML).
  /// Авторитарная запись сенсорных каналов задаётся только флажком на пульте агента, не из этого метода.
  /// </summary>
  internal static class VelumAgentRuntimePreferences
  {
    internal static void ApplyFromVelumConfig()
    {
      AppGlobalState.ObservationMode = VelumAppConfig.ObservationMode;
      // Флажок «авторитарная запись» (ТЗ CadOps R4) живёт на панели задач пульта
      // (_chkVerbalAuthoritative → ApplyAuthoritativeModesFromPanel): он задаёт
      // AppGlobalState.TeachingSwitch и запись CAD-сессий. Из конфига не перезаписывается —
      // иначе перезагрузка движка сбрасывала бы флажок пульта.
      VelumSolidCommandBuffer.SyncRecordingFromConfig();
    }
  }
}
