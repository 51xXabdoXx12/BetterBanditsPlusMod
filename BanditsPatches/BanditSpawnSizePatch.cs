using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Party;

namespace BetterBandits
{
    [HarmonyPatch]
    public static class BanditSpawnSizePatch
    {
        private static IEnumerable<MethodBase> FindTargets()
        {
            return AccessTools.GetDeclaredMethods(typeof(MobileParty))
                .Where(m => !m.IsStatic &&
                    (m.Name == "InitializeMobilePartyAtPosition" ||
                     m.Name == "InitializeMobilePartyAroundPosition"))
                .Cast<MethodBase>();
        }

        // لو ما وُجدت الدوال في نسختك، يُتخطى الباتش بدل ما يكرّش اللعبة
        public static bool Prepare()
        {
            bool found = FindTargets().Any();
            if (!found) BanditLog.Log("[PartySizeCap] Spawn patch targets not found - spawn sizing disabled.");
            return found;
        }

        public static IEnumerable<MethodBase> TargetMethods()
        {
            return FindTargets();
        }

        public static void Postfix(MobileParty __instance)
        {
            try { BanditPartyCap.OnPartyInitialized(__instance); }
            catch { }
        }
    }
}