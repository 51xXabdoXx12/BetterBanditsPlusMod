using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace BetterBandits
{
    public class RegionalBanditSecurityBehavior : CampaignBehaviorBase
    {
        // Town StringId -> number of bandit parties destroyed.
        private Dictionary<string, int> _banditLosses =
            new Dictionary<string, int>();

        // Town StringId -> number of villager parties destroyed by bandits.
        private Dictionary<string, int> _villagerLosses =
            new Dictionary<string, int>();

        public override void RegisterEvents()
        {
            CampaignEvents.MobilePartyDestroyed
                .AddNonSerializedListener(this, OnMobilePartyDestroyed);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData(
                "BBP_RegionalBanditLosses",
                ref _banditLosses);

            dataStore.SyncData(
                "BBP_RegionalVillagerLosses",
                ref _villagerLosses);

            if (_banditLosses == null)
                _banditLosses = new Dictionary<string, int>();

            if (_villagerLosses == null)
                _villagerLosses = new Dictionary<string, int>();

            dataStore.SyncData(
            "BBP_RegionalCooldownUntilUtc",
            ref _cooldownUntilUtc);

            if (_cooldownUntilUtc == null)
                _cooldownUntilUtc = new Dictionary<string, long>();
        }

        private void OnMobilePartyDestroyed(
            MobileParty destroyedParty,
            PartyBase destroyerParty)
        {
            try
            {
                var settings = BetterBanditsSettings.Instance;

                if (settings == null ||
                    !settings.ModEnabled ||
                    !settings.EnableRegionalSecurity)
                {
                    return;
                }

                if (destroyedParty == null || destroyerParty == null)
                    return;

                // A party should not count as its own destroyer.
                if (destroyerParty == destroyedParty.Party)
                    return;

                Settlement town = FindNearestTown(destroyedParty);

                if (town == null ||
                    string.IsNullOrEmpty(town.StringId))
                {
                    return;
                }

                string townId = town.StringId;

                // Any confirmed destroyer may contribute to bandit losses:
                // the player, lords, patrols, or another NPC party.
                if (destroyedParty.IsBandit)
                {
                    int losses = Increment(_banditLosses, townId);
                    if (losses % 25 == 0)
                    {
                        StartOrExtendCooldown(townId, losses);
                    }
                    BanditLog.Log(
                        "[RegionalSecurity] town=" + townId +
                        " banditLosses=" + losses +
                        " proposedCooldownHours=" + (losses / 25));

                    return;
                }

                MobileParty destroyer = destroyerParty.MobileParty;

                // Villager losses count only when the destroying mobile
                // party is classified as a bandit party.
                if (destroyedParty.IsVillager &&
                    destroyer != null &&
                    destroyer.IsBandit)
                {
                    int losses = Increment(_villagerLosses, townId);

                    BanditLog.Log(
                        "[RegionalSecurity] town=" + townId +
                        " villagerLosses=" + losses +
                        " proposedDangerLevel=" + (losses / 25));
                }
            }
            catch (Exception ex)
            {
                // A diagnostic listener must not break party destruction.
                BanditLog.Log(
                    "[RegionalSecurity] destruction handler failed: " + ex);
            }
        }
        private void StartOrExtendCooldown(string townId, int banditLosses)
        {
            if (string.IsNullOrEmpty(townId))
                return;

            int hours = banditLosses / 25;

            if (hours <= 0)
                return;

            DateTime now = DateTime.UtcNow;

            // Prevent DateTime overflow for extremely large counters.
            double maxHours = (DateTime.MaxValue - now).TotalHours;
            double safeHours = Math.Min((double)hours, maxHours - 1.0);

            if (safeHours <= 0)
                return;

            long proposedUntil = now.AddHours(safeHours).Ticks;
            long existingUntil;

            if (!_cooldownUntilUtc.TryGetValue(townId, out existingUntil) ||
                proposedUntil > existingUntil)
            {
                _cooldownUntilUtc[townId] = proposedUntil;
            }

            BanditLog.Log(
                "[RegionalSecurity] cooldown town=" + townId +
                " banditLosses=" + banditLosses +
                " hours=" + hours);
        }
        public int GetVillagerLossesForParty(MobileParty party)
        {
            if (party == null)
                return 0;

            Settlement town = FindNearestTown(party);

            if (town == null || string.IsNullOrEmpty(town.StringId))
                return 0;

            return GetVillagerLosses(town.StringId);
        }
        // Called by the spawn patch after vanilla chooses the actual position.
        public bool IsSpawnBlockedAt(CampaignVec2 position)
        {
            try
            {
                var settings = BetterBanditsSettings.Instance;

                if (settings == null ||
                    !settings.ModEnabled ||
                    !settings.EnableRegionalSecurity)
                {
                    return false;
                }

                Settlement closest = null;
                float closestDistance = float.MaxValue;

                foreach (Settlement settlement in Settlement.All)
                {
                    if (settlement == null || !settlement.IsTown)
                        continue;

                    float distance =
                        settlement.Position.DistanceSquared(position);

                    if (distance < closestDistance)
                    {
                        closestDistance = distance;
                        closest = settlement;
                    }
                }

                if (closest == null || string.IsNullOrEmpty(closest.StringId))
                    return false;

                long until;

                if (!_cooldownUntilUtc.TryGetValue(closest.StringId, out until))
                    return false;

                return DateTime.UtcNow.Ticks < until;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[RegionalSecurity] spawn check failed: " + ex);

                // If the check fails, do not break vanilla spawning.
                return false;
            }
        }
        private static int Increment(
            Dictionary<string, int> counts,
            string townId)
        {
            int value;

            if (!counts.TryGetValue(townId, out value))
                value = 0;

            if (value < int.MaxValue)
                value++;

            counts[townId] = value;
            return value;
        }

        private static Settlement FindNearestTown(MobileParty party)
        {
            if (party == null)
                return null;

            Settlement closest = null;
            float closestDistance = float.MaxValue;

            foreach (Settlement settlement in Settlement.All)
            {
                if (settlement == null || !settlement.IsTown)
                    continue;

                float distance =
                    settlement.Position.DistanceSquared(party.Position);

                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = settlement;
                }
            }

            return closest;
        }

        public int GetBanditLosses(string townId)
        {
            if (string.IsNullOrEmpty(townId))
                return 0;

            int value;

            return _banditLosses.TryGetValue(townId, out value)
                ? value
                : 0;
        }
        // Town StringId -> UTC expiration time, expressed as .NET ticks.
        private Dictionary<string, long> _cooldownUntilUtc =
            new Dictionary<string, long>();
        public int GetVillagerLosses(string townId)
        {
            if (string.IsNullOrEmpty(townId))
                return 0;

            int value;

            return _villagerLosses.TryGetValue(townId, out value)
                ? value
                : 0;
        }
    }
}