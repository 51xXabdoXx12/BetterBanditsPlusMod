using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;

namespace BetterBandits
{
    // يركّب الـpatch يدوياً فقط إذا كانت دالة Perfect Executioner موجودة.
    // لا تضع HarmonyPatch على هذا الكلاس.
    internal static class PerfectExecutionerCompat
    {
        private static bool _installed;

        internal static void Install(Harmony harmony)
        {
            if (_installed || harmony == null)
                return;

            try
            {
                Type executionerType = null;

                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    executionerType = assembly.GetType(
                        "PerfectExecutioner.ExecutionerKillCharacterAction",
                        false);

                    if (executionerType != null)
                        break;
                }

                if (executionerType == null)
                {
                    BanditLog.Log(
                        "[PerfectExecutionerCompat] Type not found; patch not installed.");
                    return;
                }

                MethodInfo target = executionerType.GetMethod(
                    "AIEvaluateExecution",
                    BindingFlags.Static |
                    BindingFlags.Public |
                    BindingFlags.NonPublic,
                    null,
                    new[] { typeof(PartyBase), typeof(Hero) },
                    null);

                MethodInfo prefix = typeof(PerfectExecutionerCompat).GetMethod(
                    nameof(BeforeAIEvaluateExecution),
                    BindingFlags.Static | BindingFlags.NonPublic);

                if (target == null || prefix == null)
                {
                    BanditLog.Log(
                        "[PerfectExecutionerCompat] Method signature not found; patch not installed.");
                    return;
                }

                harmony.Patch(
                    target,
                    prefix: new HarmonyMethod(prefix));

                _installed = true;

                BanditLog.Log(
                    "[PerfectExecutionerCompat] AI execution guard installed.");
            }
            catch (Exception e)
            {
                BanditLog.Log(
                    "[PerfectExecutionerCompat] Installation failed: " + e);
            }
        }

        // __0 و __1 هما أول وثاني معاملات الدالة الأصلية.
        private static bool BeforeAIEvaluateExecution(
            PartyBase __0,
            Hero __1)
        {
            try
            {
                PartyBase captor = __0;
                Hero prisoner = __1;

                if (captor == null || prisoner == null)
                    return true;

                // لا نغيّر تعامل المود الآخر مع اللاعب أو عشيرته.
                Clan playerClan = Clan.PlayerClan;

                if (prisoner == Hero.MainHero ||
                    captor == PartyBase.MainParty)
                {
                    return true;
                }

                if (playerClan != null)
                {
                    if (prisoner.Clan == playerClan ||
                        captor.Owner?.Clan == playerClan ||
                        captor.MobileParty?.ActualClan == playerClan ||
                        captor.Settlement?.OwnerClan == playerClan)
                    {
                        return true;
                    }
                }

                BanditLeaderBehavior leaders = BanditLeaderBehavior.Current;

                if (leaders == null ||
                    leaders._banditLeaders == null ||
                    !leaders._banditLeaders.Contains(prisoner))
                {
                    return true;
                }

                BanditLog.Log(
                    "[PerfectExecutionerCompat] Skipped AI evaluation for tracked leader: " +
                    prisoner.StringId);

                // لا تنفذ AIEvaluateExecution لهذا القائد.
                return false;
            }
            catch (Exception e)
            {
                BanditLog.Log(
                    "[PerfectExecutionerCompat] Guard failed: " + e);

                // إذا تعذر التحقق، اترك المود الآخر يعمل كالمعتاد.
                return true;
            }
        }
    }
}