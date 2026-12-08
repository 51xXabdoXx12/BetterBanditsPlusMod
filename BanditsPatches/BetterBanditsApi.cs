using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;

namespace BetterBandits
{
    /// <summary>
    /// واجهة عامة ثابتة للمودات الأخرى (مثل Serve as Bandit).
    /// المودات الخارجية تستدعي هذا الكلاس فقط، فتقدر تغير الداخلي بدون ما تكسرهم.
    /// </summary>
    public static class BetterBanditsApi
    {
        public static int ApiVersion { get { return 1; } }

        /// <summary>المود شغال من إعدادات MCM؟</summary>
        public static bool IsEnabled
        {
            get
            {
                var s = BetterBanditsSettings.Instance;
                return s != null && s.ModEnabled;
            }
        }

        /// <summary>اسم الصعوبة الحالية (Default / Easy / Medium / Hard).</summary>
        public static string DifficultyName
        {
            get
            {
                var s = BetterBanditsSettings.Instance;
                return s != null ? s.GetDifficulty().ToString() : "Default";
            }
        }

        /// <summary>
        /// قائد الحزب من قادة المود نفسه (المتتبَّعين بـ BanditLeaderBehavior)، مو أي LeaderHero.
        /// يرجع null إذا الحزب ما عنده قائد من صنع المود.
        /// </summary>
        public static Hero GetLeader(MobileParty party)
        {
            if (party == null) return null;
            var b = BanditLeaderBehavior.Current;
            if (b == null) return null;

            foreach (var entry in b.GetTrackedLeaderParties())
                if (entry.party == party) return entry.hero;
            return null;
        }

        /// <summary>هل هذا الهيرو قائد باندت من صنع المود؟</summary>
        public static bool IsModLeader(Hero hero)
        {
            if (hero == null) return false;
            var b = BanditLeaderBehavior.Current;
            if (b == null) return false;

            foreach (var entry in b.GetTrackedLeaderParties())
                if (entry.hero == hero) return true;
            return false;
        }

        /// <summary>كل أحزاب الباندت اللي لها قائد من المود.</summary>
        public static IList<MobileParty> GetLeaderParties()
        {
            var result = new List<MobileParty>();
            var b = BanditLeaderBehavior.Current;
            if (b == null) return result;

            foreach (var entry in b.GetTrackedLeaderParties())
                if (entry.party != null) result.Add(entry.party);
            return result;
        }

        /// <summary>
        /// يولّد طقم عتاد لجندي باندت بنفس نظام المود الأساسي (ثقافة الباندت، سقف التير، الصعوبة).
        /// يرجع null إذا المود الأساسي مطفي.
        /// </summary>

        /// <summary>اسم قائد فريد من قائمة أسماء المود الأساسي (بدون تكرار مع الهيروز الأحياء).</summary>

    }
}
