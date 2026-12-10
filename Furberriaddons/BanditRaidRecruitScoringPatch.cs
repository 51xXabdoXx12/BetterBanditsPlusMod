using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace BetterBandits
{
    /// <summary>
    /// Reduces AI recruitment scoring for villages currently
    /// under raid. Does not block battles or village defence.
    /// </summary>
    internal static class BanditRaidRecruitScoringPatch
    {
        private static bool _applied;
        private static bool _loggedPostfixError;

        public static void Apply(Harmony harmony)
        {
            if (_applied || harmony == null)
                return;

            try
            {
                Type behaviorType = typeof(Campaign).Assembly.GetType(
                    "TaleWorlds.CampaignSystem.CampaignBehaviors.AiBehaviors.AiVisitSettlementBehavior",
                    false);

                if (behaviorType == null)
                {
                    BanditLog.Log(
                        "[RaidRecruitScoring] AI behavior type not found. Patch skipped.");

                    return;
                }

                MethodInfo original = behaviorType.GetMethod(
                    "GetApproximateVolunteersCanBeRecruitedDataFromSettlement",
                    BindingFlags.Instance |
                    BindingFlags.Static |
                    BindingFlags.Public |
                    BindingFlags.NonPublic,
                    null,
                    new Type[]
                    {
                        typeof(Hero),
                        typeof(Settlement)
                    },
                    null);

                if (original == null ||
                    original.ReturnType != typeof(ValueTuple<int, float>))
                {
                    BanditLog.Log(
                        "[RaidRecruitScoring] Expected method signature not found. Patch skipped.");

                    return;
                }

                MethodInfo postfix = typeof(BanditRaidRecruitScoringPatch)
                    .GetMethod(
                        nameof(VolunteerEstimatePostfix),
                        BindingFlags.Static |
                        BindingFlags.NonPublic);

                harmony.Patch(
                    original,
                    postfix: new HarmonyMethod(postfix));

                _applied = true;

                BanditLog.Log(
                    "[RaidRecruitScoring] Recruitment scoring patch applied.");
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[RaidRecruitScoring] Patch failed: " + ex);
            }
        }

        private static void VolunteerEstimatePostfix(
            Settlement __1,
            ref ValueTuple<int, float> __result)
        {
            try
            {
                Settlement settlement = __1;

                if (settlement == null ||
                    !settlement.IsVillage ||
                    !settlement.IsUnderRaid)
                {
                    return;
                }

                var settings = BetterBanditsSettings.Instance;

                if (settings == null ||
                    !settings.ModEnabled ||
                    Campaign.Current == null ||
                    !IndependentArmyMapBarMixin.IsFourberieActive())
                {
                    return;
                }

                // Tell the AI's recruitment estimate that this
                // village currently has no available recruits.
                __result = new ValueTuple<int, float>(0, 0f);
            }
            catch (Exception ex)
            {
                // Keep the original game result if our check fails.
                if (!_loggedPostfixError)
                {
                    _loggedPostfixError = true;

                    BanditLog.Log(
                        "[RaidRecruitScoring] Postfix failed: " + ex);
                }
            }
        }
    }
}