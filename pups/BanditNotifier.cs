using TaleWorlds.Core;
using TaleWorlds.Library;

namespace BetterBandits
{
    // Colored one-line messages used instead of popup windows when
    // EnableBanditPopups is off. Messages don't pause the game.
    public static class BanditNotifier
    {
        public const uint PlunderColor = 0x7CFC00FF;   // green
        public const uint WantedColor = 0xFF6347FF;   // red
        public const uint ReleaseColor = 0xDA70D6FF;   // purple
        public const uint CapturedColor = 0xFFA500FF;   // برتقالي

        public const uint ExecutionColor = 0xFFD700FF; // gold
        public static bool PopupsEnabled
        {
            get
            {
                var s = BetterBanditsSettings.Instance;
                return s == null || s.EnableBanditPopups;
            }
        }

        public static void Message(string text, uint argb)
        {
            if (string.IsNullOrEmpty(text)) return;
            InformationManager.DisplayMessage(
                new InformationMessage(text, Color.FromUint(argb)));
        }
    }
}