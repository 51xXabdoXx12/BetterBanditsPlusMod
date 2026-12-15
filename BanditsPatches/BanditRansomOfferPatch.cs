using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;

namespace BetterBandits
{
    [HarmonyPatch(
        typeof(RansomOfferCampaignBehavior),
        "ConsiderRansomPrisoner")]
    internal static class BanditRansomOfferPatch
    {
        private static bool Prefix(Hero hero)
        {
            var settings = BetterBanditsSettings.Instance;

            // إذا كان المود متوقفاً، لا نتدخل في الفدية.
            if (settings == null || !settings.ModEnabled)
                return true;

            if (hero == null || !hero.IsAlive || !hero.IsPrisoner)
                return true;

            // لا نتدخل بفدية عائلة اللاعب أو أفراد عشيرته.
            if (hero.Clan == Clan.PlayerClan)
                return true;

            BanditLeaderBehavior leaders =
                BanditLeaderBehavior.Current;

            BanditLeaderRecycleBehavior recycle =
                BanditLeaderRecycleBehavior.Current;

            bool tracked =
                leaders != null &&
                leaders.IsTrackedLeader(hero);

            bool registered =
                recycle != null &&
                recycle.IsKnownLeader(hero);

            // لا نتدخل بالشخصيات التي لم نتعرف عليها كقادة BBP.
            if (!tracked && !registered)
                return true;

            PartyBase captor = hero.PartyBelongedToAsPrisoner;

            // السلوك السابق: منع فدية قائد BBP لدى اللاعب.
            if (captor == PartyBase.MainParty)
                return false;

            if (captor != null &&
                captor.IsSettlement &&
                captor.Settlement != null &&
                captor.Settlement.OwnerClan == Clan.PlayerClan)
            {
                return false;
            }

            // الحماية الإضافية تقتصر على السجون التي يعالجها recycle.
            if (captor == null ||
                !captor.IsSettlement ||
                captor.Settlement == null ||
                Clan.PlayerClan == null)
            {
                return true;
            }

            var settlement = captor.Settlement;

            if ((!settlement.IsTown && !settlement.IsCastle) ||
                settlement.OwnerClan == null ||
                settlement.OwnerClan == Clan.PlayerClan)
            {
                return true;
            }

            // لا نمنع الفدية الجديدة إذا لم يكن نظام recycle متاحاً.
            if (recycle == null)
                return true;

            // لا نغيّر سلوك فدية الشخصيات ذات الأدوار الخاصة.
            if (hero.Clan == null ||
                !hero.Clan.IsBanditFaction ||
                hero.IsClanLeader ||
                hero.IsFactionLeader ||
                hero.CompanionOf != null ||
                hero.GovernorOf != null ||
                hero.Issue != null)
            {
                return true;
            }

            // إذا تعذر فحص المطلوبين، نترك الفدية كما كانت.
            if (BanditBountyBehavior.Current == null)
                return true;

            if (BanditBountyBehavior.IsWantedLeader(hero))
                return true;

            // تحمي هذه الدالة أهداف Contracts والحالات غير المؤكدة.
            if (BanditLeaderRecycleBehavior.IsProtectedByContract(hero))
                return true;

            // قائد BBP مؤهل في سجن NPC:
            // لا نمرره إلى نظام الفدية الأصلي.
            // يبقى تحت معالجة نظام recycle.
            return false;
        }
    }
}