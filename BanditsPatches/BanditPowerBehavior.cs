using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
namespace BetterBandits
{
    // "Bandit Power" — bandit/looter parties grow stronger over the campaign
    // instead of staying static cannon-fodder.
    //
    // Progression model: a 0..1 "power factor" ramps from campaign start over
    // the "Power Ramp (years)" setting. It drives the rate / quality of troop
    // gain; the party-size cap is a flat setting that acts as the ceiling.
    // Four ways parties gain troops:
    //   - passive growth   — daily chance to recruit a few men (OnDailyTickParty)
    //   - village recruit  — extra men when entering a village (OnSettlementEntered)
    //   - hideout hire     — bigger top-up when reaching a hideout
    //   - absorb defeated  — winners of a battle fold in extra men (OnMapEventEnded)
    // Plus tier upgrades: as the factor rises, roster troops upgrade along their
    // upgrade trees, so late-game bandits are veteran-heavy, not just numerous.
    //
    // AI improvements — bandit parties also get bolder on the map
    // (Aggressiveness scaled by the power factor) and grow as a combined-arms
    // force (archers + cavalry, not an infantry blob) so the vanilla battle AI
    // can actually maneuver them. No TeamAI modding — the vanilla general AI is
    // competent; it just needs a real force to command.
    //
    // Everything is gated behind BetterBanditsSettings.ModEnabled + EnableBanditPower.
    public class BanditPowerBehavior : CampaignBehaviorBase
    {
        // Singleton pointing at the ACTIVE campaign's behavior, so the static
        // PowerFactor() (called from the loot code) can reach this campaign's
        // anchor. A fresh behavior instance is created per campaign in
        // OnGameStart, so _instance is always re-pointed on load / new game.
        private static BanditPowerBehavior _instance;

        // Campaign time (in CampaignTime hours-since-epoch) at which this campaign
        // first ran with Bandit Power. The engine exposes no campaign-start-time
        // property, so we anchor the progression ramp ourselves and persist it.
        //
        // INSTANCE (not static) on purpose: a new behavior instance is built for
        // every campaign, so this can never inherit a stale anchor from a
        // different campaign loaded earlier in the same game session.
        private double _startHours = -1.0;

        // Vanilla Aggressiveness captured once per party (boxed float, weak key)
        // so the factor-scaled boost is scale-agnostic and never compounds.
        private static readonly ConditionalWeakTable<MobileParty, object> _aggroBase =
            new ConditionalWeakTable<MobileParty, object>();
        private static bool _aggroLogged;

        public override void RegisterEvents()
        {
            // Point the singleton at this campaign's behavior before any event
            // (or the loot code's static PowerFactor call) can fire.
            _instance = this;

            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.DailyTickPartyEvent.AddNonSerializedListener(this, OnDailyTickParty);
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("BanditPower_StartHours", ref _startHours);
        }

        private readonly Dictionary<string, double> _lastSettlementGrow = new Dictionary<string, double>();
        private const double SettlementGrowCooldownHours = 48.0;

        private bool SettlementGrowReady(MobileParty party)
        {
            double now = CampaignTime.Now.ToHours;

            if (_lastSettlementGrow.Count > 500)   // keep the table small
            {
                var old = new List<string>();
                foreach (var kv in _lastSettlementGrow)
                    if (now - kv.Value > SettlementGrowCooldownHours) old.Add(kv.Key);
                foreach (var k in old) _lastSettlementGrow.Remove(k);
            }

            double last;
            if (_lastSettlementGrow.TryGetValue(party.StringId, out last) && now - last < SettlementGrowCooldownHours)
                return false;
            _lastSettlementGrow[party.StringId] = now;
            return true;
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            // Fresh campaign, or first load of an existing save with this feature —
            // anchor the ramp to "now" so progression starts cleanly.
            if (_startHours < 0.0)
                _startHours = CampaignTime.Now.ToHours;
        }

        // ───────────────────────── progression ─────────────────────────

        // 0..1 ramp from campaign start over "Power Ramp (years)" in-game years.
        public static float PowerFactor()
        {
            try
            {
                BanditPowerBehavior self = _instance;
                if (self == null || Campaign.Current == null || self._startHours < 0.0) return 0f;
                double hoursPerYear = CampaignTime.Years(1f).ToHours;
                if (hoursPerYear <= 0.0) return 0f;
                double years = (CampaignTime.Now.ToHours - self._startHours) / hoursPerYear;
                double ramp = Math.Max(1, BetterBanditsSettings.Instance?.BanditPowerRampYears ?? 6);
                double f = years / ramp;
                return f <= 0 ? 0f : (f >= 1 ? 1f : (float)f);
            }
            catch { return 0f; }
        }

        // Effective party-size cap for a bandit party.
        // Read by GrowParty() (uses it as the headroom ceiling).
        // السقف الفعلي لطرف معين: من إعدادات BanditPartyCap إن كانت مفعلة،
        // وإلا الإعداد القديم BanditMaxPartySize
        // السقف من إعدادات اللاعب (BanditCapMax)، حتى لو كان نظام Cap مطفأ
        public static int CurrentPartySizeCap()
        {
            var s = BetterBanditsSettings.Instance.EnableBanditCap;
            var g = BetterBanditsSettings.Instance;
            if (s == false) return 120;   // احتياط فقط لو الإعدادات غير محمّلة
            else
            {
                int max = Math.Max(g.BanditCapMin, g.BanditCapMax);
                return max < 1 ? 1 : max;
            }
        }
        public static int PartyCapFor(MobileParty party)
        {
            int min, max;
            if (BanditPartyCap.TryGetRange(party, out min, out max))
                return max;

            return CurrentPartySizeCap();
        }
        // ───────────────────────── event handlers ──────────────────────

        private void OnDailyTickParty(MobileParty party)
        {
            if (!Enabled() || !IsBandit(party)) return;

            if (party.MapEvent != null) return;   // never touch rosters mid-battle
            float factor = PowerFactor();

            ApplyAggression(party, factor);

            // Hard-enforce the cap regardless of how the party grew (vanilla
            // recruitment, other mods, etc.) — actively trims if it's already
            // over, instead of just refusing to add more.
            // BanditPartyCap يقوم بالتقليص كل ساعة عند تفعيله، فلا نكرره هنا
            int capMin, capMax;
            if (!BanditPartyCap.TryGetRange(party, out capMin, out capMax))
                EnforcePartyCap(party);   // الحل القديم فقط عندما يكون نظام Cap مطفأ

            int dangerLevel = RegionalDangerLevel(party);

            // Original chance: 50%.
            // Add 5 percentage points per regional danger level.
            float growthChance = Math.Min(
                0.90f,
                0.50f + dangerLevel * 0.05f);

            if (MBRandom.RandomFloat < growthChance)
            {
                int originalGrowth =
                    MBRandom.RandomInt(1, 3 + (int)(factor * 4f));

                // Extra recruits in more dangerous regions.
                // GrowParty still respects the current party-size cap.
                int regionalBonus = dangerLevel;

                GrowParty(
                    party,
                    originalGrowth + regionalBonus,
                    "passive");
            }

            // Original chance: factor * 60%.
            // Add 4 percentage points per regional danger level.
            float upgradeChance = Math.Min(
                0.90f,
                factor * 0.60f + dangerLevel * 0.04f);

            if (MBRandom.RandomFloat < upgradeChance)
            {
                UpgradeTroops(
                    party,
                    MBRandom.RandomInt(1, 3));
            }
        }

        // Trims a bandit party back down to the cap if it's over, removing
        // lowest-tier troops first so it stays a strong-but-smaller force
        // rather than losing its best men to a random cut.
        private static void EnforcePartyCap(MobileParty party)
        {
            var roster = party?.MemberRoster;
            if (roster == null) return;

            int cap = CurrentPartySizeCap();
            int troopCount = roster.TotalManCount - roster.TotalHeroes;
            int excess = troopCount - cap;
            if (excess <= 0) return;
            int startTotal = roster.TotalManCount;

            var entries = new List<(CharacterObject troop, int count, int wounded)>();
            for (int i = 0; i < roster.Count; i++)
            {
                var c = roster.GetCharacterAtIndex(i);
                if (c == null || c.IsHero) continue;
                int n = roster.GetElementNumber(i);
                if (n > 0) entries.Add((c, n, roster.GetElementWoundedNumber(i)));
            }
            entries.Sort((a, b) => a.troop.Tier.CompareTo(b.troop.Tier)); // lowest tier first

            foreach (var (troop, count, wounded) in entries)
            {
                if (excess <= 0) break;
                int remove = Math.Min(count, excess);
                int woundedRemove = Math.Min(remove, wounded);          // wounded men leave first
                roster.AddToCounts(troop, -remove, false, -woundedRemove);
                excess -= remove;
            }

            if (roster.TotalManCount < startTotal)
                BanditLog.Log("[Power] cap-enforce trimmed " + party.StringId + " " + startTotal
                    + " -> " + roster.TotalManCount + "/" + cap);
        }

        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            if (!Enabled() || !IsBandit(party) || settlement == null) return;
            if (party.MapEvent != null) return;                     // not during a battle
            if (!(settlement.IsVillage || settlement.IsHideout)) return;
            if (!SettlementGrowReady(party)) return;                // once per 2 days per party

            float factor = PowerFactor();
            if (settlement.IsVillage)
                GrowParty(party, MBRandom.RandomInt(2, 5 + (int)(factor * 6f)), "village");
            else
                GrowParty(party, MBRandom.RandomInt(4, 9 + (int)(factor * 10f)), "hideout");
        }

        private void OnMapEventEnded(MapEvent mapEvent)
        {
            if (!Enabled() || mapEvent == null || !mapEvent.HasWinner) return;
            var winner = mapEvent.Winner;
            if (winner == null) return;
            float factor = PowerFactor();

            foreach (var mep in winner.Parties)
            {
                var mp = mep?.Party?.MobileParty;
                if (!IsBandit(mp)) continue;
                // Victors fold in stragglers / freed prisoners.
                GrowParty(mp, MBRandom.RandomInt(2, 6 + (int)(factor * 6f)), "absorb");
            }
        }

        // ───────────────────────── core helpers ────────────────────────

        private static bool Enabled()
        {
            var s = BetterBanditsSettings.Instance;
            return s != null && s.ModEnabled && s.EnableBanditPower;
        }

        private static bool IsBandit(MobileParty p)
        {
            try
            {
                if (p == null || !p.IsActive)
                    return false;

                if (p == MobileParty.MainParty)
                    return false;

                if (p.IsCurrentlyUsedByAQuest)
                    return false;

                Clan playerClan = Clan.PlayerClan;

                if (playerClan != null)
                {
                    if (p.ActualClan == playerClan)
                        return false;

                    if (p.LeaderHero != null &&
                        p.LeaderHero.Clan == playerClan)
                    {
                        return false;
                    }

                    if (p.Party != null &&
                        p.Party.Owner != null &&
                        p.Party.Owner.Clan == playerClan)
                    {
                        return false;
                    }
                }

                if (p.MapFaction == null ||
                    !p.MapFaction.IsBanditFaction)
                {
                    return false;
                }

                // Accept only the vanilla bandit component or BBP's own
                // leader component. Unknown mod components are left alone.
                if (p.PartyComponent == null)
                    return false;

                Type componentType = p.PartyComponent.GetType();

                if (componentType != typeof(BanditPartyComponent) &&
                    componentType != typeof(HeroBanditPartyComponent))
                {
                    return false;
                }

                // Reuse BBP's existing Fourberie follower protection.
                if (!BanditPartyCapBehavior.CanRemoveWithFourberie(p))
                    return false;

                return true;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Power] bandit eligibility check failed: " + ex);

                // If ownership or compatibility is unclear, do not modify it.
                return false;
            }
        }
        private static int RegionalDangerLevel(MobileParty party)
        {
            try
            {
                var settings = BetterBanditsSettings.Instance;

                if (settings == null ||
                    !settings.ModEnabled ||
                    !settings.EnableBanditPower ||
                    !settings.EnableRegionalSecurity)
                {
                    return 0;
                }

                if (party == null || Campaign.Current == null)
                    return 0;

                RegionalBanditSecurityBehavior regional =
                    Campaign.Current.GetCampaignBehavior<
                        RegionalBanditSecurityBehavior>();

                if (regional == null)
                    return 0;

                int villagerLosses =
                    regional.GetVillagerLossesForParty(party);

                if (villagerLosses <= 0)
                    return 0;

                // One level per 25 destroyed villager parties.
                int level = villagerLosses / 25;

                // Experimental balance ceiling.
                return Math.Min(level, 10);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Power] regional danger lookup failed: " + ex);

                // If regional data is unavailable, keep the original power behavior.
                return 0;
            }
        }
        // Adds `count` troops to a bandit party, clamped to its current cap.
        private static void GrowParty(MobileParty party, int count, string reason)
        {
            if (count <= 0) return;
            var roster = party?.MemberRoster;
            if (roster == null) return;

            int size = roster.TotalManCount - roster.TotalHeroes;
            int room = PartyCapFor(party) - size;
            if (room <= 0) return;
            if (count > room) count = room;

            var troop = PickCompositionTroop(party);
            if (troop == null) return;

            roster.AddToCounts(troop, count);
            LogOnce(reason, party, count, troop);
        }

        // ───────────────────────── map aggression ──────────────────────

        // Scale the party's engage/flee aggression by the power factor:
        // base × (1 + factor). The vanilla base is captured once (weak table)
        // so the boost is scale-agnostic and never compounds day to day.
        private static void ApplyAggression(MobileParty party, float factor)
        {
            try
            {
                if (!_aggroBase.TryGetValue(party, out var boxed))
                {
                    boxed = party.Aggressiveness;
                    _aggroBase.Add(party, boxed);
                }
                float baseAggro = (float)boxed;
                float target = baseAggro * (1f + factor);
                if (party.Aggressiveness < target)
                {
                    party.Aggressiveness = target;
                    if (!_aggroLogged)
                    {
                        _aggroLogged = true;
                        BanditLog.Log("[Power] aggression " + party.StringId + " base=" + baseAggro.ToString("0.00")
                            + " -> " + target.ToString("0.00") + " factor=" + factor.ToString("0.00"));
                    }
                }
            }
            catch { }
        }

        // ──────────────────────── composition ──────────────────────────

        // Class bucket: 0 = infantry, 1 = ranged, 2 = cavalry.
        private static int ClassOf(CharacterObject c)
        {
            if (c == null) return 0;
            if (c.IsRanged) return 1;
            if (c.IsMounted) return 2;
            return 0;
        }

        // Combined-arms troop pick. Builds the party's available troop pool
        // (roster troops + everything reachable through their upgrade trees),
        // buckets it by class, then returns the lowest-tier troop of the class
        // the party is most short of (target mix ≈ 55% inf / 30% ranged / 15%
        // cav). Self-limiting — a looter party has only infantry in its tree, so
        // it stays infantry; a forest-bandit tree branches into archers, giving
        // the vanilla battle AI a real combined-arms force to maneuver.
        private static CharacterObject PickCompositionTroop(MobileParty party)
        {
            var roster = party.MemberRoster;
            if (roster == null) return null;

            var pool = new List<CharacterObject>[3];
            for (int k = 0; k < 3; k++) pool[k] = new List<CharacterObject>();
            int[] current = new int[3];

            // DFS over the upgrade graph — explicit stack + visited-set so a
            // troop reachable by two upgrade paths is bucketed only once.
            var seen = new HashSet<CharacterObject>();
            var stack = new Stack<CharacterObject>();
            for (int i = 0; i < roster.Count; i++)
            {
                var c = roster.GetCharacterAtIndex(i);
                if (c == null || c.IsHero) continue;
                current[ClassOf(c)] += roster.GetElementNumber(i);
                stack.Push(c);
            }
            while (stack.Count > 0)
            {
                var c = stack.Pop();
                if (c == null || c.IsHero || !seen.Add(c)) continue;
                pool[ClassOf(c)].Add(c);
                if (c.UpgradeTargets != null)
                    foreach (var u in c.UpgradeTargets)
                        if (u != null) stack.Push(u);
            }

            // Roster held only the leader — fall back to the culture basic troop.
            if (seen.Count == 0)
                return party.MapFaction?.Culture?.BasicTroop;

            float[] target = { 0.55f, 0.30f, 0.15f };
            int total = current[0] + current[1] + current[2];
            if (total < 1) total = 1;

            // Pick the class furthest below its target that the pool can supply.
            int bestClass = -1;
            float bestDeficit = float.MinValue;
            for (int k = 0; k < 3; k++)
            {
                if (pool[k].Count == 0) continue; // culture lacks this class
                float deficit = target[k] - (float)current[k] / total;
                if (deficit > bestDeficit) { bestDeficit = deficit; bestClass = k; }
            }
            if (bestClass < 0) return null;

            // Lowest tier of that class — raw material for later upgrades.
            CharacterObject pick = null;
            foreach (var c in pool[bestClass])
                if (pick == null || c.Tier < pick.Tier) pick = c;
            return pick;
        }

        // Upgrades a few roster troops one step along their upgrade tree.
        private static void UpgradeTroops(MobileParty party, int batches)
        {
            var roster = party?.MemberRoster;
            if (roster == null) return;

            for (int done = 0; done < batches; done++)
            {
                // every troop type that can upgrade and has healthy men to upgrade
                var candidates = new List<(CharacterObject from, int healthy)>();
                for (int i = 0; i < roster.Count; i++)
                {
                    var c = roster.GetCharacterAtIndex(i);
                    if (c == null || c.IsHero) continue;
                    if (c.UpgradeTargets == null || c.UpgradeTargets.Length == 0) continue;
                    int healthy = roster.GetElementNumber(i) - roster.GetElementWoundedNumber(i);
                    if (healthy > 0) candidates.Add((c, healthy));
                }
                if (candidates.Count == 0) return;   // nothing left that can upgrade

                var pick = candidates[MBRandom.RandomInt(candidates.Count)];   // random type, not always the first
                var to = pick.from.UpgradeTargets[MBRandom.RandomInt(pick.from.UpgradeTargets.Length)];
                if (to == null) continue;

                int up = Math.Min(pick.healthy, MBRandom.RandomInt(1, 4));
                roster.AddToCounts(pick.from, -up);
                roster.AddToCounts(to, up);
                LogOnce("upgrade", party, up, to);
            }
        }

        // ───────────────────────── diagnostics ─────────────────────────

        // First occurrence of each mechanism logs once — enough to verify the
        // system fires without flooding the log every game-day.
        private static readonly HashSet<string> _loggedReasons = new HashSet<string>();

        private static void LogOnce(string reason, MobileParty party, int count, CharacterObject troop)
        {
            if (!_loggedReasons.Add(reason)) return;
            BanditLog.Log("[Power] [" + reason + "] +" + count + " " + (troop?.Name?.ToString() ?? "?")
                + " -> " + party.StringId + " (size=" + party.MemberRoster.TotalManCount
                + " cap=" + PartyCapFor(party) + " factor=" + PowerFactor().ToString("0.00") + ")");
        }
    }
}
