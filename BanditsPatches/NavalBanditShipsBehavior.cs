using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;

namespace BetterBandits
{
    // War Sails (Naval DLC): gives pirate (sea raider) parties a fleet that depends on the bandit difficulty.
    //
    //   Default : nothing changes (vanilla fleet)
    //   Easy    : 2 light ships
    //   Medium  : 1 light + 2 medium ships
    //   Hard    : 2 medium + 1 heavy ship
    //
    // Only parties that ALREADY have ships (= pirates) are touched, so land bandits are never affected.
    // Without the DLC the hulls don't exist, so nothing happens.
    public class NavalBanditShipsBehavior : CampaignBehaviorBase
    {
        // Hull ids from War Sails (northern / nord hulls = pirate look). One is picked at random per slot.
        private static readonly string[] LightHulls = { "northern_light_ship", "central_light_ship" };
        private static readonly string[] MediumHulls = { "northern_medium_ship", "nord_mediumballista_ship" };
        private static readonly string[] HeavyHulls = { "nord_medium_ship", "sturgia_heavy_ship", "eastern_medium_ship" };

        // Newly created bandit parties wait here until their next hourly tick, when the vanilla fleet exists.
        private readonly HashSet<MobileParty> _pending = new HashSet<MobileParty>();

        private static void Log(string m) { BanditLog.Log("[NavalShips] " + m); }

        public override void RegisterEvents()
        {
            CampaignEvents.MobilePartyCreated.AddNonSerializedListener(this, OnPartyCreated);
            CampaignEvents.HourlyTickPartyEvent.AddNonSerializedListener(this, OnHourlyTickParty);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnPartyCreated(MobileParty party)
        {
            try
            {
                var s = BetterBanditsSettings.Instance;
                if (s == null || !s.ModEnabled) return;
                if (s.GetDifficulty() == BanditDifficulty.Default) return;   // default = don't change anything
                if (party == null || !party.IsBandit) return;

                _pending.Add(party);
            }
            catch (Exception ex)
            {
                Log("OnPartyCreated failed: " + ex);
            }
        }

        private void OnHourlyTickParty(MobileParty party)
        {
            if (_pending.Count == 0 || !_pending.Remove(party)) return;

            try
            {
                var s = BetterBanditsSettings.Instance;
                if (s == null || !s.ModEnabled) return;

                GiveFleet(party, s.GetDifficulty());
            }
            catch (Exception ex)
            {
                Log("OnHourlyTickParty failed: " + ex);
            }
        }

        private static void GiveFleet(MobileParty party, BanditDifficulty d)
        {
            if (d == BanditDifficulty.Default) return;
            if (party == null || !party.IsActive) return;
            if (party.IsBanditBossParty) return;
            if ((party.StringId ?? "").ToLower().StartsWith("ambusher_party_")) return;

            // Only pirates: they are the bandits that start with ships
            var oldShips = party.Ships.ToList();
            if (oldShips.Count == 0) return;

            // Never touch storyline / special ships
            foreach (var sh in oldShips)
            {
                string hid = (sh.ShipHull != null && sh.ShipHull.StringId != null) ? sh.ShipHull.StringId.ToLower() : "";
                if (hid.Contains("storyline") || hid.Contains("burning") || hid.Contains("fishing"))
                {
                    Log("skip " + party.StringId + " (special ship " + hid + ")");
                    return;
                }
            }

            // The fleet for this difficulty
            var plan = new List<string[]>();
            switch (d)
            {
                case BanditDifficulty.Easy:   // 2 light
                    plan.Add(LightHulls); plan.Add(LightHulls);
                    break;
                case BanditDifficulty.Medium: // 1 light + 2 medium
                    plan.Add(LightHulls); plan.Add(MediumHulls); plan.Add(MediumHulls);
                    break;
                case BanditDifficulty.Hard:   // 2 medium + 1 heavy
                    plan.Add(MediumHulls); plan.Add(MediumHulls); plan.Add(HeavyHulls);
                    break;
                default:
                    return;
            }

            // Build the new ships first. If one hull is missing (DLC off / id changed) change nothing.
            var newShips = new List<Ship>();
            foreach (var pool in plan)
            {
                ShipHull hull = PickHull(pool);
                if (hull == null)
                {
                    Log("ABORT " + party.StringId + ": hull from [" + string.Join(", ", pool) + "] not found (Naval DLC not loaded?)");
                    return;
                }
                newShips.Add(new Ship(hull));
            }

            // Add the new fleet first so the party is never without ships, then discard the old ones
            foreach (var ship in newShips)
                ChangeShipOwnerAction.ApplyByMobilePartyCreation(party.Party, ship);

            foreach (var ship in oldShips)
                DestroyShipAction.ApplyByDiscard(ship);

            Log(party.StringId + " (" + d + "): " + oldShips.Count + " old ship(s) replaced by "
                + string.Join(", ", newShips.Select(x => x.ShipHull.StringId)));
        }

        private static ShipHull PickHull(string[] ids)
        {
            // random start, then try the rest (in case an id doesn't exist)
            int start = MBRandom.RandomInt(ids.Length);
            for (int i = 0; i < ids.Length; i++)
            {
                var hull = MBObjectManager.Instance.GetObject<ShipHull>(ids[(start + i) % ids.Length]);
                if (hull != null) return hull;
            }
            return null;
        }
    }
}
