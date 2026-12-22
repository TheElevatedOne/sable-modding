using BepInEx.Logging;

namespace Picnic
{
    internal static class PicnicLog
    {
        private static ManualLogSource log;

        internal static void Init(ManualLogSource source) => log = source;

        internal static void Debug(object msg) => log?.LogDebug(msg);
        internal static void Info(object msg) => log?.LogInfo(msg);
        internal static void Warn(object msg) => log?.LogWarning(msg);
        internal static void Error(object msg) => log?.LogError(msg);
    }
}
