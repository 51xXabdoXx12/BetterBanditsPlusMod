using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace BetterBandits
{
    // Hard limits on active bandit parties: per hideout + global.
    // Removes the excess parties FARTHEST from the player first.
    public class BanditPartyCapBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
        }

        public override void SyncData(IDataStore dataStore) { }

        // Writes to Logs\betterbandits.log when "Enable Debug Logging" is ON in MCM
        private static void Log(string m) { BanditLog.Log("[PartyCap] " + m); }

        private static bool IsAmbusherParty(MobileParty p)
        {
            return p != null && p.StringId != null
                   && p.StringId.ToLower().StartsWith("ambusher_party_");
        }

        private const float SafeDistance = 200f;   // لا تحذف أي بارتي أقرب من هذه المسافة
        private const int MaxRemovalsPerDay = 3;  // حذف تدريجي بدل الدفعة الواحدة

        private static bool IsCappable(MobileParty p)
        {
            if (p == null || !p.IsActive || p == MobileParty.MainParty) return false;

            // Never select a Fourberie follower for party-cap removal.
            if (!CanRemoveWithFourberie(p)) return false;

            // Wanted parties must not be removed by the party cap.
            if (BanditBountyBehavior.IsWantedParty(p)) return false;

            if (IsAmbusherParty(p)) return false;
            if (p.MapFaction == null || !p.MapFaction.IsBanditFaction) return false;
            if (p.IsBanditBossParty || p.MapEvent != null || p.CurrentSettlement != null) return false;
            if (p.IsCurrentlyUsedByAQuest) return false;
            if (p.Army != null) return false;

            if (p.TargetParty == MobileParty.MainParty) return false;

            var main = MobileParty.MainParty;
            if (main != null && p.Position.DistanceSquared(main.Position) < SafeDistance * SafeDistance)
                return false;

            if (p.PrisonRoster != null && p.PrisonRoster.TotalManCount > 0) return false;

            return true;
        }

        private static string Describe(MobileParty p)
        {
            string leader = p.LeaderHero != null ? p.LeaderHero.Name.ToString() : "no leader";
            string home = p.HomeSettlement != null ? p.HomeSettlement.StringId : "no home";
            return p.StringId + " (" + leader + ", home=" + home + ", troops=" + p.MemberRoster.TotalManCount + ")";
        }


        private static bool IsLooterParty(MobileParty p)
        {
            if (p == null) return false;
            if (p.MapFaction != null && p.MapFaction.StringId != null
                && p.MapFaction.StringId.ToLower() == "looters")
                return true;
            return p.StringId != null && p.StringId.ToLower().StartsWith("looter");
        }

        internal static bool CanRemoveWithFourberie(MobileParty party)
        {
            if (party == null)
                return false;

            try
            {
                // Find Fourberie only if its assembly is already loaded.
                Type fourberieType = null;

                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    fourberieType = assembly.GetType(
                        "Fourberie.FourberieBehavior",
                        false);

                    if (fourberieType != null)
                        break;
                }

                // Fourberie is not loaded: keep the normal party cap behavior.
                if (fourberieType == null)
                    return true;

                var field = fourberieType.GetField(
                    "_banditsFollowers",
                    System.Reflection.BindingFlags.Static |
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic);

                // Fourberie was found, but its followers cannot be checked safely.
                // Do not delete the party.
                if (field == null)
                {
                    Log("Fourberie detected, but _banditsFollowers was not found. Party removal skipped.");
                    return false;
                }

                var followers = field.GetValue(null)
                    as System.Collections.IEnumerable;

                // The list may not be initialized yet.
                if (followers == null)
                {
                    Log("Fourberie followers are unavailable. Party removal skipped.");
                    return false;
                }

                foreach (object follower in followers)
                {
                    if (ReferenceEquals(follower, party))
                    {
                        Log("Fourberie follower protected: " + party.StringId);
                        return false;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                // If the compatibility check fails, do not risk deleting the party.
                Log("Fourberie compatibility check failed: " + ex.Message);
                return false;
            }
        }
        private void OnDailyTick()
        {
            if (MobileParty.MainParty == null) return;
            try
            {
                var settings = BetterBanditsSettings.Instance;
                if (settings == null || !settings.ModEnabled) { Log("tick: mod disabled"); return; }
                if (!settings.EnableBanditPartyCap) { Log("tick: bandit party cap is turned off in settings"); return; }
                if (MobileParty.MainParty == null) return;
                int looterLimit = Math.Max(0, settings.MaxLooterParties);
                int perHideout = Math.Max(1, settings.MaxBanditPartiesPerHideout); // default 3
                int global = Math.Max(1, settings.MaxBanditPartiesGlobal);         // default 60

                var all = MobileParty.All
                    .Where(p => p != null && p.IsActive && p.MapFaction != null && p.MapFaction.IsBanditFaction)
                    .ToList();

                var looters = all.Where(IsLooterParty).ToList();
                var others = all.Where(p => !IsLooterParty(p)).ToList();
                int noHome = all.Count(p => p.HomeSettlement == null);
                int ambushers = all.Count(IsAmbusherParty);
                Log("tick: bandit parties=" + all.Count + " (ambushers=" + ambushers + ", no home settlement=" + noHome
                    + ") | limits: perHideout=" + perHideout + ", global=" + global);

                var toRemove = new Dictionary<MobileParty, string>();
                var mainPos = MobileParty.MainParty.Position;

                // 1) Per-hideout cap (grouped by the hideout each party belongs to)
                foreach (var group in others.Where(p => p.HomeSettlement != null && !IsAmbusherParty(p)).GroupBy(p => p.HomeSettlement))
                {
                    int count = group.Count();
                    int excess = count - perHideout;
                    if (excess <= 0) continue;

                    var removable = group.Where(IsCappable)
                        .OrderByDescending(p => p.Position.DistanceSquared(mainPos))
                        .Take(excess)
                        .ToList();

                    Log("tick: hideout " + group.Key.StringId + " has " + count + " parties, excess=" + excess
                        + ", removable=" + removable.Count);

                    foreach (var p in removable) toRemove[p] = "hideout cap (" + group.Key.StringId + ")";
                }

                // 2) Global cap (counts parties that survived step 1)
                int remaining = all.Count - toRemove.Count;
                int globalExcess = remaining - global;
                if (globalExcess > 0)
                {
                    var removable = others.Where(p => !toRemove.ContainsKey(p) && IsCappable(p))
                        .OrderByDescending(p => p.Position.DistanceSquared(mainPos))
                        .Take(globalExcess)
                        .ToList();

                    Log("tick: global cap exceeded, remaining=" + remaining + ", excess=" + globalExcess
                        + ", removable=" + removable.Count);

                    foreach (var p in removable) toRemove[p] = "global cap";
                }

                int looterExcess = looters.Count - looterLimit;
                if (looterExcess > 0)
                {
                    var removable = looters.Where(IsCappable)
                        .OrderByDescending(p => p.Position.DistanceSquared(mainPos))
                        .Take(looterExcess).ToList();
                    foreach (var p in removable) toRemove[p] = "looter cap";
                }

                if (toRemove.Count == 0) { Log("tick: nothing to remove"); return; }

                int removed = 0;
                foreach (var kv in toRemove
                    .OrderByDescending(x => x.Key.Position.DistanceSquared(mainPos))
                    .Take(MaxRemovalsPerDay))
                {
                    var party = kv.Key;

                    // Recheck in case the party became a Fourberie follower.
                    if (!CanRemoveWithFourberie(party))
                    {
                        Log("skipped protected Fourberie party: " + party.StringId);
                        continue;
                    }

                    // Recheck in case the party became wanted after the removal list was built.
                    if (BanditBountyBehavior.IsWantedParty(party))
                    {
                        Log("skipped wanted party: " + party.StringId);
                        continue;
                    }
                    try
                    {
                        Log("removing " + Describe(party) + " | reason: " + kv.Value);

                        // Kill the leader FIRST, otherwise he survives and ends up inside a town
                        Hero leader = party.LeaderHero;
                        if (leader != null && leader.IsAlive && leader.Clan != null && leader.Clan.IsBanditFaction)
                        {
                            KillCharacterAction.ApplyByRemove(leader, false);
                            Log("  leader removed: " + leader.Name);
                        }

                        if (party.IsActive)
                            DestroyPartyAction.Apply(null, party);

                        removed++;
                    }
                    catch (Exception ex)
                    {
                        Log("  FAILED to remove " + party.StringId + ": " + ex);
                    }
                }

                Log("tick: removed " + removed + "/" + toRemove.Count + " bandit parties");
            }
            catch (Exception ex)
            {
                Log("OnDailyTick failed: " + ex);
            }
        }
    }
}
