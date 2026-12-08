using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace BetterBandits
{
    // Fires once per battle: after the player wins against bandits, builds
    // the DefeatedBandit list from the losing side and hands it to
    // BanditPlunder.Award (see fixLoot.cs).
    //
    // Captured here (while the party still exists, right at MapEventEnded)
    // for each defeated bandit party: its culture id, healthy troop count,
    // the MobileParty reference itself, and a "representative" troop drawn
    // from its roster. BanditPlunder uses the party+troop pair to call
    // BanditEquipmentBehavior.RandomizeEquipment(...) — the same equipping
    // logic used before battle — so gear spoils match what that bandit type
    // actually wears, instead of a static list.
    public class BanditPlunderBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnMapEventEnded(MapEvent mapEvent)
        {
            try
            {
                if (mapEvent == null) return;
                if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;
                if (!BetterBanditsSettings.Instance.EnablePlunderSystem) return;

                // Win detection via WinningSide + PlayerSide — the proven pattern
                // from the author's main mod. (The old DefeatedSide check could
                // read None on legitimate victories, silently skipping the reward.)
                BattleSideEnum winnerSide = mapEvent.WinningSide;
                if (winnerSide == BattleSideEnum.None) return;
                if (mapEvent.PlayerSide == BattleSideEnum.None || mapEvent.PlayerSide != winnerSide) return;
                BattleSideEnum loserSide = winnerSide == BattleSideEnum.Attacker
                    ? BattleSideEnum.Defender : BattleSideEnum.Attacker;
                MapEventSide losingSide = mapEvent.GetMapEventSide(loserSide);
                if (losingSide == null) return;
                if (Hero.MainHero != null && Hero.MainHero.IsPrisoner) return;

                var defeated = new List<DefeatedBandit>();
                foreach (MapEventParty ep in losingSide.Parties)
                {
                    MobileParty mp = ep?.Party?.MobileParty;
                    if (mp == null) continue;

                    // Detect bandits against BanditUpgradeTargetsPatch.BanditTroopIds —
                    // the mod's authoritative bandit-troop whitelist (from bandits.xml).
                    // IsBanditFaction is a survivor fallback: a fully-defeated party's
                    // roster can be emptied by the battle (the same reason we read
                    // HealthyManCountAtStart below), so the troop check alone would miss
                    // wiped parties and pay no loot for them.
                    bool isBandit = PartyHasBanditTroop(mp)
                        || (mp.MapFaction != null && mp.MapFaction.IsBanditFaction);
                    if (!isBandit) continue;

                    string cultureId = mp.MapFaction?.Culture?.StringId ?? mp.Party?.Culture?.StringId;
                    int count = ep.HealthyManCountAtStart; // survives post-battle
                    if (count <= 0 || string.IsNullOrEmpty(cultureId)) continue;

                    defeated.Add(new DefeatedBandit
                    {
                        CultureId = cultureId,
                        TroopCount = count,
                        SourceParty = mp,
                        RepresentativeTroop = PickRepresentativeTroop(mp)
                    });
                }

                if (defeated.Count == 0) return;
                BanditPlunder.AwardPlunder(MobileParty.MainParty, defeated);
            }
            catch (System.Exception ex)
            {
                Debug.Print("[BetterBandits] BanditPlunderBehavior error: " + ex.Message);
            }
        }

        // True if any troop still in the party's roster is a known bandit troop
        // (BanditUpgradeTargetsPatch.BanditTroopIds — the same whitelist the
        // upgrade-target patch trusts, sourced from bandits.xml).
        private static bool PartyHasBanditTroop(MobileParty party)
        {
            var roster = party?.MemberRoster;
            if (roster == null) return false;
            for (int i = 0; i < roster.Count; i++)
            {
                var c = roster.GetCharacterAtIndex(i);
                if (c != null && !c.IsHero
                    && BanditUpgradeTargetsPatch.BanditTroopIds.Contains(c.StringId))
                    return true;
            }
            return false;
        }

        // Highest-tier non-hero troop still in the party's roster — gives the
        // gear-sampling logic in BanditPlunder the best available sense of
        // "what this party was actually fielding," leaning toward its
        // strongest troop type rather than its weakest.
        private static CharacterObject PickRepresentativeTroop(MobileParty party)
        {
            var roster = party?.MemberRoster;
            if (roster == null) return null;

            CharacterObject best = null;
            for (int i = 0; i < roster.Count; i++)
            {
                var c = roster.GetCharacterAtIndex(i);
                if (c == null || c.IsHero) continue;
                if (roster.GetElementNumber(i) <= 0) continue;
                if (best == null || c.Tier > best.Tier) best = c;
            }

            // Roster already emptied by the battle (all killed/routed) —
            // fall back to the leader's character if there is one.
            if (best == null)
                best = party.LeaderHero?.CharacterObject;

            return best;
        }
    }
}