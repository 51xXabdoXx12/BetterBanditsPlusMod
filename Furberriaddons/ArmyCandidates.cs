using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;

namespace BetterBandits
{
    public static class ArmyCandidates
    {
        public static List<MobileParty> GetTrackedBanditParties()
        {
            var result = new List<MobileParty>();
            var seen = new HashSet<MobileParty>();

            var behavior = BanditLeaderBehavior.Current;
            if (behavior == null || behavior._banditLeaders == null)
                return result;

            foreach (Hero hero in behavior._banditLeaders)
            {
                if (hero == null || !hero.IsAlive || hero.IsPrisoner)
                    continue;

                MobileParty party = hero.PartyBelongedTo;

                if (party == null ||
                    !party.IsActive ||
                    !party.IsBandit ||
                    party.LeaderHero != hero ||
                    party.Army != null ||
                    party.MapEvent != null)
                {
                    continue;
                }

                if (seen.Add(party))
                    result.Add(party);
            }

            return result;
        }
    }
}