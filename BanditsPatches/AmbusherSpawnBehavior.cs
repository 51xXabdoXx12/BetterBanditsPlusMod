using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace BetterBandits
{
    // Spawns ambusher-only squads from forest hideouts as their own map parties.
    public class AmbusherSpawnBehavior : CampaignBehaviorBase
    {
        private const int MaxAmbusherParties = 60;     // world-wide limit
        private const float DailySpawnChance = 1.00f; // per day

        private const float HideoutAmbushChance = 0.6f;   // chance an ambusher squad is waiting inside
        private readonly System.Collections.Generic.HashSet<string> _rolledToday = new System.Collections.Generic.HashSet<string>();

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
            CampaignEvents.GameMenuOpened.AddNonSerializedListener(this, OnGameMenuOpened);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        private static readonly string[] AmbusherTroopIds =
{
    "bandit_ambusher",
    "bandit_ambusher_Arch",
    "bandit_ambusher_Prof"
};

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            var settings = BetterBanditsSettings.Instance;

            if (settings != null && !settings.EnableAmbushers)
                RemoveDisabledAmbushers();
        }

        private static void RemoveDisabledAmbushers()
        {
            // Remove dedicated ambusher parties from the save.
            foreach (MobileParty party in MobileParty.All.Where(IsAmbusherParty).ToList())
            {
                Hero leader = party.LeaderHero;

                if (leader != null && leader.IsAlive &&
                    leader.Clan != null && leader.Clan.IsBanditFaction)
                {
                    KillCharacterAction.ApplyByRemove(leader, false);
                }

                if (party.IsActive)
                    DestroyPartyAction.Apply(null, party);
            }

            // Remove ambusher troops previously added to other parties.
            foreach (MobileParty party in MobileParty.All
                         .Where(p => p != null && p.IsActive)
                         .ToList())
            {
                var roster = party.MemberRoster;
                var removals = new List<(CharacterObject troop, int count, int wounded)>();

                for (int i = 0; i < roster.Count; i++)
                {
                    CharacterObject troop = roster.GetCharacterAtIndex(i);

                    if (troop == null || !AmbusherTroopIds.Contains(troop.StringId))
                        continue;

                    int count = roster.GetElementNumber(i);
                    int wounded = roster.GetElementWoundedNumber(i);

                    if (count > 0)
                        removals.Add((troop, count, wounded));
                }

                foreach (var removal in removals)
                {
                    roster.AddToCounts(
                        removal.troop,
                        -removal.count,
                        false,
                        -removal.wounded);
                }
            }
        }

        // ---- logging (writes to Logs\betterbandits.log when "Enable Debug Logging" is ON in MCM) ----
        private static void Log(string m) { BanditLog.Log("[Ambusher] " + m); }

        // TEST ONLY: set to true to spawn a squad on EVERY daily tick (ignores the 20% roll)
        private static readonly bool DebugForceSpawn = false;

        private static string HideoutInfo(Settlement x)
        {
            if (x == null) return "null";
            return x.StringId + " culture=" + (x.Culture != null ? x.Culture.StringId : "null")
                 + " ownerClan=" + (x.OwnerClan != null ? x.OwnerClan.StringId : "null");
        }

        // Culture "forest_bandits", or the owner clan id mentions "forest"
        private static bool IsForestHideout(Settlement x)
        {
            if (x == null || !x.IsHideout) return false;
            if (x.Culture != null && x.Culture.StringId == "forest_bandits") return true;
            return x.OwnerClan != null && x.OwnerClan.StringId != null
                   && x.OwnerClan.StringId.ToLower().Contains("forest");
        }

        private void OnGameMenuOpened(MenuCallbackArgs args)
        {
            try
            {
                string menuId = args?.MenuContext?.GameMenu?.StringId;
                if (menuId == null || !menuId.ToLower().Contains("hideout")) return;

                Log("hideout menu opened: " + menuId);
                if (menuId != "hideout_place") { Log("menu skipped (id is not hideout_place)"); return; }

                var s = BetterBanditsSettings.Instance;
                if (s == null || !s.ModEnabled || !s.EnableAmbushers)
                {
                    Log("hideout menu: ambushers disabled");
                    return;
                }

                Settlement hideout = PlayerEncounter.EncounterSettlement;
                if (hideout == null || !hideout.IsHideout) { Log("hideout menu: no hideout in PlayerEncounter.EncounterSettlement"); return; }
                if (!IsForestHideout(hideout)) { Log("hideout menu: not a forest hideout -> " + HideoutInfo(hideout)); return; }

                // Only roll once per hideout per day, and only if no ambushers are already inside
                if (!_rolledToday.Add(hideout.StringId)) { Log("hideout menu: already rolled today for " + hideout.StringId); return; }
                if (hideout.Parties.Any(IsAmbusherParty)) { Log("hideout menu: ambushers already inside " + hideout.StringId); return; }

                float roll = MBRandom.RandomFloat;
                if (!DebugForceSpawn && roll > HideoutAmbushChance)
                {
                    Log("hideout menu: ambush roll failed (" + roll.ToString("0.00") + " > " + HideoutAmbushChance + ") at " + hideout.StringId);
                    return;
                }

                Log("hideout menu: ambush roll passed, spawning squad inside " + hideout.StringId);
                SpawnSquad(hideout, true);
            }
            catch (Exception ex)
            {
                Log("OnGameMenuOpened failed: " + ex);
            }
        }

        public override void SyncData(IDataStore dataStore) { }

        private static bool IsAmbusherParty(MobileParty p)
            => p != null && p.IsActive && p.StringId != null
               && p.StringId.ToLower().StartsWith("ambusher_party_");

        private void OnDailyTick()
        {
            _rolledToday.Clear();
            var s = BetterBanditsSettings.Instance;
            if (s == null)
                return;

            if (!s.EnableAmbushers)
            {
                RemoveExistingAmbusherParties();
                return;
            }

            if (!s.ModEnabled)
                return;

            float roll = MBRandom.RandomFloat;
            if (!DebugForceSpawn && roll > DailySpawnChance)
            {
                Log("daily: no spawn today (roll " + roll.ToString("0.00") + " > " + DailySpawnChance + ")");
                return;
            }

            var existing = MobileParty.All.Where(IsAmbusherParty).ToList();
            if (existing.Count >= MaxAmbusherParties) { Log("daily: max ambusher squads reached (" + existing.Count + ")"); return; }

            var forestHideouts = Settlement.All.Where(IsForestHideout).ToList();
            var hideouts = forestHideouts.Where(x => !existing.Any(p => p.HomeSettlement == x)).ToList();
            Log("daily: forest hideouts=" + forestHideouts.Count + ", free (no squad)=" + hideouts.Count + ", existing squads=" + existing.Count);

            if (hideouts.Count == 0)
            {
                // Help find the real culture ids if nothing matched
                if (forestHideouts.Count == 0)
                {
                    int shown = 0;
                    foreach (var h in Settlement.All.Where(x => x.IsHideout))
                    {
                        Log("daily: hideout seen -> " + HideoutInfo(h));
                        if (++shown >= 5) break;
                    }
                }
                return;
            }

            Settlement hideout = hideouts[MBRandom.RandomInt(hideouts.Count)];
            Log("daily: chosen hideout " + HideoutInfo(hideout));
            SpawnSquad(hideout);
        }
        private static void RemoveExistingAmbusherParties()
        {
            foreach (MobileParty party in MobileParty.All.Where(IsAmbusherParty).ToList())
            {
                Hero leader = party.LeaderHero;

                if (leader != null && leader.IsAlive &&
                    leader.Clan != null && leader.Clan.IsBanditFaction)
                {
                    KillCharacterAction.ApplyByRemove(leader, false);
                }

                if (party.IsActive)
                    DestroyPartyAction.Apply(null, party);
            }
        }
        // 2) AmbusherSpawnBehavior.cs: استبدل AssignLeader كاملة (سطر 235 إلى 302)

        // ---- Banner: set from CODE (no clan XML needed) ----
        private static bool _bannerMembersLogged;
        private const string AmbusherBannerCode = "11.116.116.1942.1492.794.1069.1.0.90.503.142.142.381.393.779.874.0.1.0.427.116.116.597.461.887.931.0.1.70.503.116.116.250.289.540.797.0.1.-36.505.142.142.59.160.588.889.0.1.42.503.142.142.70.141.524.806.0.1.24.505.142.142.49.212.642.645.0.1.28.503.142.142.54.140.597.568.0.1.26.505.142.142.54.265.764.586.0.1.4.503.142.142.61.129.757.463.0.1.1.505.142.142.54.206.873.619.0.1.-9.503.142.142.63.123.887.529.0.1.-8.505.142.142.51.211.952.699.0.1.-17.503.142.142.54.112.986.590.0.1.-16.503.142.142.54.112.953.684.0.1.-16.503.142.142.62.123.875.596.0.1.-8.503.142.142.62.123.861.694.0.1.-8.503.142.142.66.129.766.602.0.1.1.503.142.142.56.140.670.696.0.1.26.503.142.142.56.140.633.634.0.1.26.503.142.142.70.141.623.915.0.1.38.503.142.142.70.141.660.895.0.1.-23.427.116.116.71.56.758.486.1.1.1.139.116.116.38.75.759.486.1.1.-103.139.116.116.38.75.794.513.1.1.-313.139.116.116.38.75.711.517.1.1.-86.139.116.116.31.126.883.563.1.1.-86.139.116.116.18.103.856.549.1.1.-134.139.116.116.97.153.646.803.1.1.-14.139.116.116.97.237.446.728.1.1.-346.139.116.116.65.124.566.783.1.1.-3.139.116.116.29.92.499.822.1.1.-169.139.116.116.68.160.664.1021.1.1.-142.139.116.116.78.202.644.1030.1.0.48.139.116.116.78.202.571.943.1.0.54.139.116.116.54.140.724.906.1.0.32.139.116.116.103.228.824.888.1.0.139.139.116.116.56.124.778.939.1.0.76.139.116.116.42.199.810.766.1.0.-111.139.116.116.27.54.753.677.1.1.-76.139.116.116.27.54.784.682.1.1.-286.139.116.116.35.69.838.681.1.1.-99.139.116.116.35.69.872.703.1.1.-309.139.116.116.35.69.660.732.1.1.-26.139.116.116.35.69.691.705.1.1.-236.139.116.116.35.69.934.749.1.1.-120.139.116.116.35.69.958.781.1.1.-330.139.116.116.32.63.998.641.1.1.71.139.116.116.32.63.970.617.1.1.-139.139.116.116.55.108.678.550.1.1.152.139.116.116.55.108.629.589.1.1.-58.139.116.116.37.73.748.668.1.1.-76.139.116.116.37.73.790.675.1.1.-286.139.116.116.33.65.714.595.1.1.-40.139.116.116.33.65.748.578.1.1.-250.139.116.116.24.49.771.582.1.1.-63.139.116.116.33.65.809.580.1.1.-273.139.116.116.54.107.634.687.1.1.-221.139.116.116.64.124.968.703.1.1.-115.139.116.116.40.79.904.653.1.1.83.139.116.116.40.79.864.629.1.1.-127.434.142.142.95.188.637.964.1.0.28.122.142.142.95.188.942.888.1.0.3.122.142.142.35.188.709.1055.1.1.356.122.142.142.35.188.720.1024.1.1.181.122.142.142.48.256.877.960.1.0.-177.122.142.142.48.256.891.1002.1.0.-2.122.142.142.27.145.619.982.1.0.-177.122.142.142.27.145.627.1006.1.0.-2.122.142.142.27.145.941.1038.1.0.-177.122.142.142.27.145.949.1062.1.0.-2.122.142.142.27.145.726.1096.1.0.-177.122.142.142.27.145.734.1120.1.0.-2.122.142.142.27.145.707.1205.1.0.-177.122.142.142.27.145.715.1229.1.0.-2.122.142.142.27.145.848.1003.1.0.-177.122.142.142.27.145.856.1027.1.0.-2.122.142.142.27.145.518.813.1.0.-177.122.142.142.27.145.526.837.1.0.-2.122.142.142.27.145.578.566.1.0.-177.122.142.142.27.145.585.589.1.0.-2.122.142.142.27.145.606.957.1.0.-177.122.142.142.27.145.614.981.1.0.-2.122.142.142.27.145.866.1026.1.0.-177.122.142.142.27.145.874.1049.1.0.-2.122.142.142.16.86.911.970.1.0.-177.122.142.142.16.86.915.984.1.0.-2.122.142.142.16.86.946.1176.1.0.-177.122.142.142.16.86.950.1191.1.0.-2.139.116.116.40.79.817.1068.1.1.106.139.116.116.40.79.771.1062.1.1.-104.139.116.116.40.79.613.854.1.1.61.139.116.116.40.79.585.818.1.1.-149.139.116.116.40.79.595.844.1.1.61.139.116.116.40.79.566.807.1.1.-149.122.142.142.93.97.591.551.1.1.153.122.142.142.82.86.741.541.1.0.-177.139.116.116.48.44.560.561.1.1.-200.139.116.116.48.74.625.517.1.1.-143.139.116.116.17.56.664.655.1.1.-168.139.116.116.17.56.737.400.1.1.-168.139.142.142.51.62.776.475.1.1.-322.139.142.142.51.62.869.522.1.1.-322.139.142.142.51.62.883.602.1.1.-51.139.142.142.51.62.764.764.1.1.-322.139.142.142.51.62.975.568.1.1.-51.139.142.142.51.62.949.660.1.1.-173.139.142.142.51.62.746.624.1.1.-173.139.116.116.-12.270.681.828.1.1.-118.139.116.116.-12.118.780.794.1.1.-94.122.142.142.32.173.849.1050.1.0.-177.122.142.142.32.173.859.1078.1.0.-2.122.142.142.19.103.903.983.1.0.-177.122.142.142.19.103.908.1000.1.0.-2.122.142.142.19.103.945.1230.1.0.-177.122.142.142.19.103.950.1248.1.0.-2.122.142.142.32.173.913.827.1.0.-177.122.142.142.32.173.922.854.1.0.-2.122.142.142.19.103.967.759.1.0.-177.122.142.142.50.270.855.974.1.0.-177.122.142.142.50.270.870.1017.1.0.-2.122.142.142.29.160.939.869.1.0.-177.122.142.142.32.174.690.1031.1.0.-177.122.142.142.32.174.699.1059.1.0.-2.122.142.142.19.103.744.964.1.0.-177.122.142.142.32.174.921.993.1.1.357.122.142.142.32.174.931.966.1.1.182.122.142.142.19.103.975.1061.1.1.357.122.116.116.187.1007.1053.1212.1.1.284.122.116.116.187.1007.1222.1217.1.1.109.122.116.116.111.597.776.1627.1.1.284.122.116.116.187.1007.975.1498.1.1.-1.122.116.116.187.1007.1023.1336.1.1.184.122.116.116.111.597.1306.1872.1.1.-1.154.142.142.55.162.616.938.1.1.357.154.142.142.55.162.606.952.1.1.29.503.142.142.9.260.678.1017.1.1.0.503.142.142.9.260.757.1139.1.1.0.503.142.142.9.260.771.1089.1.1.0.122.116.116.304.1637.973.1344.1.1.247.122.142.142.19.103.704.1232.1.1.357.503.142.142.30.53.747.1041.1.1.0.122.116.116.99.175.620.1059.1.1.190.122.116.116.58.147.620.1005.1.0.211.122.116.116.84.147.602.1041.1.0.192";

        private static void ApplyAmbusherBanner(MobileParty party)
        {
            try
            {
                if (party == null || string.IsNullOrEmpty(AmbusherBannerCode)) return;

                Banner banner = new Banner(AmbusherBannerCode);
                var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

                foreach (object target in new object[] { party, party.Party })
                {
                    if (target == null) continue;
                    Type t = target.GetType();

                    if (!_bannerMembersLogged)
                        foreach (var p in t.GetProperties(flags))
                            if (p.PropertyType == typeof(Banner))
                                Log("banner member: " + t.Name + "." + p.Name + " canWrite=" + p.CanWrite);

                    foreach (var name in new[] { "CustomBanner", "Banner" })
                    {
                        var prop = t.GetProperty(name, flags);
                        if (prop != null && prop.PropertyType == typeof(Banner) && prop.CanWrite)
                        { prop.SetValue(target, banner); Log("banner set via property " + name + " on " + party.StringId); return; }
                    }

                    var m = t.GetMethod("SetCustomBanner", flags, null, new[] { typeof(Banner) }, null);
                    if (m != null) { m.Invoke(target, new object[] { banner }); Log("banner set via SetCustomBanner on " + party.StringId); return; }

                    foreach (var f in t.GetFields(flags))
                        if (f.FieldType == typeof(Banner) && f.Name.ToLower().Contains("custom"))
                        { f.SetValue(target, banner); Log("banner set via field " + f.Name + " on " + party.StringId); return; }
                }

                _bannerMembersLogged = true;
                Log("banner: no settable banner member found on " + party.StringId);
            }
            catch (Exception ex)
            {
                Log("banner failed: " + ex);
            }
        }
        private static void SpawnSquad(Settlement hideout, bool insideHideout = false)
        {
            try
            {
                Log("SpawnSquad: start at " + HideoutInfo(hideout) + " inside=" + insideHideout);

                var basic = MBObjectManager.Instance.GetObject<CharacterObject>("bandit_ambusher");
                var arch = MBObjectManager.Instance.GetObject<CharacterObject>("bandit_ambusher_Arch");
                var prof = MBObjectManager.Instance.GetObject<CharacterObject>("bandit_ambusher_Prof");
                Log("SpawnSquad: troops found basic=" + (basic != null) + " arch=" + (arch != null) + " prof=" + (prof != null));
                if (basic == null) { Log("SpawnSquad: ABORT - bandit_ambusher troop not found (check XML id)"); return; }

                // Ambusher troop list (built in code)
                var members = TroopRoster.CreateDummyTroopRoster();
                members.AddToCounts(basic, MBRandom.RandomInt(6, 12));
                if (arch != null) members.AddToCounts(arch, MBRandom.RandomInt(3, 7));
                if (prof != null) members.AddToCounts(prof, MBRandom.RandomInt(1, 4));

                string id = (insideHideout ? "ambusher_party_in_" : "ambusher_party_map_")
                            + ((int)CampaignTime.Now.ToHours) + "_" + MBRandom.RandomInt(100000);

                // Clan: always the hideout's own bandit clan (no custom clan, no XML link)
                Clan clan = hideout.OwnerClan
                            ?? Clan.BanditFactions.FirstOrDefault(c => c.Culture == hideout.Culture)
                            ?? Clan.BanditFactions.FirstOrDefault();
                if (clan == null) { Log("SpawnSquad: ABORT - no bandit clan available"); return; }

                // Template: the clan's default one; its troops are replaced right below
                PartyTemplateObject template = clan.DefaultPartyTemplate;
                if (template == null) Log("SpawnSquad: clan " + clan.StringId + " has no DefaultPartyTemplate (CreateBanditParty may fail)");

                MobileParty party = BanditPartyComponent.CreateBanditParty(
                    id, clan, hideout.Hideout, false, template, hideout.GatePosition);
                if (party == null) { Log("SpawnSquad: ABORT - CreateBanditParty returned null"); return; }
                Log("SpawnSquad: party created " + id + " clan=" + clan.StringId);

                // Banner from code
                ApplyAmbusherBanner(party);

                // Troops from code: swap the template's troops for our ambushers
                party.MemberRoster.Clear();
                foreach (var e in members.GetTroopRoster())
                    party.MemberRoster.AddToCounts(e.Character, e.Number);
                Log("SpawnSquad: roster set, troops=" + party.MemberRoster.TotalManCount);

                // Randomize gear for these troops right away
                var equipBehavior = Campaign.Current.GetCampaignBehavior<BanditEquipmentBehavior>();
                if (equipBehavior == null) Log("SpawnSquad: BanditEquipmentBehavior is NOT registered (no random gear)");
                equipBehavior?.ApplyToParty(party);

                // Leader hero + random name
                var d = BetterBanditsSettings.Instance.GetDifficulty();
                var leaderBehavior = Campaign.Current.GetCampaignBehavior<BanditLeaderBehavior>();
                if (leaderBehavior == null) Log("SpawnSquad: BanditLeaderBehavior is NOT registered, squad stays leaderless");
                else leaderBehavior.AssignLeader(party, d, 5);   // 4 = 

                // Map squads: make sure they are OUT of the hideout and patrolling

                party.SetMovePatrolAroundSettlement(hideout, MobileParty.NavigationType.Default, false);
                Log("SpawnSquad: patrol set, currentSettlement=" + (party.CurrentSettlement?.StringId ?? "none (on map)"));

                Log("SpawnSquad: DONE " + id + " from " + hideout.Name + " | name='" + party.Name + "' | active=" + party.IsActive
                    + " | leader=" + (party.LeaderHero != null ? party.LeaderHero.Name.ToString() : "none"));
            }
            catch (Exception ex)
            {
                Log("SpawnSquad failed: " + ex);
            }
        }
    }
}