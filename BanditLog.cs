using System;
using System.IO;
using System.Reflection;
using TaleWorlds.Library;

namespace BetterBandits
{
    // Lightweight opt-in logger. Writes a plain-text betterbandits.log INTO THE
    // MOD'S OWN FOLDER in the game's Modules directory (…\Modules\BetterBanditsPlus\
    // Logs\ for a Nexus install, or …\<workshopId>\Logs\ for Steam Workshop), so
    // the log sits right next to the mod. Silent no-op unless the MCM "Enable
    // Debug Logging" toggle is on. Never throws — logging must never break the game.
    public static class BanditLog
    {
        private static string _path;
        private static bool _resolved;

        // Resolve the log file path once, from the running DLL's location.
        private static string ResolvePath()
        {
            if (_resolved) return _path;
            _resolved = true;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string dllDir = Path.GetDirectoryName(asm.Location);
                // …\Modules\<mod>\bin\Win64_Shipping_Client -> …\Modules\<mod>
                DirectoryInfo modRoot = new DirectoryInfo(dllDir).Parent.Parent;
                _path = Path.Combine(modRoot.FullName, "Logs", "betterbandits.log");
            }
            catch { _path = null; }
            return _path;
        }

        public static void Log(string message)
        {
            try
            {
                var s = BetterBanditsSettings.Instance;
                if (s == null || !s.DebugLog) return;

                string path = ResolvePath();
                if (path == null) return;

                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
            }
            catch { /* logging must never crash the game */ }
        }
    }
}
