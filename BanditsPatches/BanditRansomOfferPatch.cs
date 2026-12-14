using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;

namespace BetterBandits
{
    // يمنع إنشاء عرض فدية تلقائي لقائد BBP
    // عندما يكون أسيراً لدى اللاعب أو في إحدى مستوطنات عشيرته.
    [HarmonyPatch(
        typeof(RansomOfferCampaignBehavior),
        "ConsiderRansomPrisoner")]
    internal static class BanditRansomOfferPatch
    {
        private static bool Prefix(Hero hero)
        {
            var settings = BetterBanditsSettings.Instance;

            if (settings == null || !settings.ModEnabled)
                return true;

            if (hero == null || !hero.IsAlive || !hero.IsPrisoner)
                return true;

            // لا نمنع عروض فدية رفاق وعائلة اللاعب.
            if (hero.Clan == Clan.PlayerClan)
                return true;

            bool tracked =
                BanditLeaderBehavior.Current != null &&
                BanditLeaderBehavior.Current.IsTrackedLeader(hero);

            bool registered =
                BanditLeaderRecycleBehavior.Current != null &&
                BanditLeaderRecycleBehavior.Current.IsKnownLeader(hero);

            // لا نتدخل بشخصيات المودات الأخرى أو اللعبة.
            if (!tracked && !registered)
                return true;

            PartyBase captor = hero.PartyBelongedToAsPrisoner;

            if (captor == PartyBase.MainParty)
                return false;

            if (captor != null &&
                captor.IsSettlement &&
                captor.Settlement != null &&
                captor.Settlement.OwnerClan == Clan.PlayerClan)
            {
                return false;
            }

            return true;
        }
    }
}