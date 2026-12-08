using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.ModuleManager;
using TaleWorlds.MountAndBlade;

namespace BetterBandits
{
    // Detects Realistic Battle Mod's AI OVERHAUL so we never fight it.
    //
    // RBM ships as separate modules (confirmed from Fellow93/RealisticBattleProject):
    //   * RealisticBattleAiModule (RBMAI.dll) — REPLACES the whole tactic/behaviour
    //     system (its own RbmTactics/ + RbmBehaviors/, and Harmony patches on the
    //     vanilla TacticFullScaleAttack / TacticDefensiveLine / TacticDefensiveEngagement
    //     — the very tactics we hand out). If this is loaded, RBM owns bandit
    //     battle AI: BOTH our halves (weight patch AND tactic options) step aside.
    //   * RealisticBattleCombatModule — damage/armour realism only; does NOT touch
    //     formation AI, so we deliberately do NOT trigger on it (bandits still get
    //     our brains when only Combat is installed).
    //   * Steam bundles the AI under module Id "RBM" (RBM.dll).
    //
    // Cached once — the loaded-module set never changes at runtime.
    internal static class BanditTacticsCompat
    {
        private static int _rbm = -1; // -1 unknown, 0 no, 1 yes

        // True when RBM's AI overhaul is loaded (AI module or the bundled "RBM").
        public static bool RbmAiActive
        {
            get
            {
                if (_rbm < 0)
                {
                    bool found = false;
                    try
                    {
                        // Assemblies are only loaded for ENABLED modules
                        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            string n = asm.GetName().Name ?? "";
                            if (n.StartsWith("RBMAI", StringComparison.OrdinalIgnoreCase)
                                || n.StartsWith("RealisticBattleAi", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(n, "RBM", StringComparison.OrdinalIgnoreCase))
                            {
                                found = true;
                                BanditLog.Log("[Tactics] RBM AI assembly detected: " + n + " (bandit tactics step aside)");
                                break;
                            }
                        }
                    }
                    catch { }
                    _rbm = found ? 1 : 0;
                }
                return _rbm == 1;
            }
        }

        // Makes bandit formations fight smart instead of blind-charging — ported
        // from the main "BandIt Plus" mod and given per-role, context-aware brains.
        // The partner half (extra tactic OPTIONS) lives in BanditBattleTacticsBehavior;
        // this half fixes the behaviour WEIGHTS the chosen tactic hands each formation.
        //
        // Hook: TacticComponent.SetDefaultBehaviorWeights(Formation) is the ONE
        // method where formation behaviour weights are authoritative. Setting them
        // from a mission tick doesn't stick — the tactic re-runs and resets them;
        // patching the method itself means our weights are the last word.
        //
        // Postfix: for a bandit-team formation, knock BehaviorCharge down and lift a
        // ROLE- and CONTEXT-appropriate behaviour, read from the game's own
        // FormationQuerySystem (the same tactical data vanilla tactics use):
        //   * Infantry  -> Advance, or CautiousAdvance (shields up) while under fire
        //   * Foot bows -> SkirmishLine (hold a firing line, reposition)
        //   * Cavalry   -> Flank the enemy line (mass charges come from the tactic)
        //   * HorseArch -> MountedSkirmish (kite)
        // The vanilla FindBestBehavior then picks ours because it is now the heaviest.
        // Public API only — no custom tactic/behaviour classes.
        //
        // Auto-attached by Harmony.PatchAll() in SubModule.OnSubModuleLoad. Gated
        // behind MCM ModEnabled + EnableBanditPower, and steps aside entirely when
        // RBM (or another RealisticBattle module) owns the battle AI.
        [HarmonyPatch(typeof(TacticComponent), "SetDefaultBehaviorWeights")]
        public static class TacticBehaviorWeightPatch
        {
            private static readonly MethodInfo _setBehaviorWeight =
                typeof(FormationAI).GetMethod("SetBehaviorWeight");
            private static readonly Assembly _mbAsm = typeof(Mission).Assembly;

            // Cached generic SetBehaviorWeight<T> per behaviour name, and per-team
            // bandit determination (weak key — entries vanish with the mission).
            private static readonly Dictionary<string, MethodInfo> _setWeightCache =
                new Dictionary<string, MethodInfo>();
            private static readonly ConditionalWeakTable<Team, object> _banditTeamCache =
                new ConditionalWeakTable<Team, object>();
            // Cache the per-mission flee decision so the ratio computation runs once
            // per battle, not per formation per tick.
            private static readonly ConditionalWeakTable<Mission, object> _missionFleeCache =
                new ConditionalWeakTable<Mission, object>();

            // Bandits break and run only when massively outnumbered: player-side
            // strength (incl. allied parties in the MapEvent) must be > 1/0.30 ≈
            // 3.3x bandit strength before they retreat.
            private const float FleeRatioThreshold = 0.30f;
            // Fraction of a formation under ranged fire before infantry switches from
            // a normal advance to a cautious, shields-up advance.
            private const float UnderFireThreshold = 0.35f;

            private static void Postfix(Formation f)
            {
                try
                {
                    if (f == null || f.Team == null) return;

                    var s = BetterBanditsSettings.Instance;
                    if (s == null || !s.ModEnabled || !s.EnableBanditPower) return;

                    // Defer the whole weight half to RBM's AI overhaul when present.
                    if (BanditTacticsCompat.RbmAiActive) return;

                    if (!IsBanditTeam(f.Team)) return;

                    // If the bandit side is massively outnumbered, OVERRIDE the
                    // class-appropriate behaviour with retreat. The vanilla AI never
                    // strategically pre-flees in a Mission, so this is the only way
                    // to make them visibly back off. Skipped for hideout assaults —
                    // defenders have nowhere to run and fight to the death at home.
                    if (ShouldFleeMode())
                    {
                        SetWeight(f, "BehaviorCharge", 0.0f);
                        SetWeight(f, "BehaviorAdvance", 0.0f);
                        SetWeight(f, "BehaviorCautiousAdvance", 0.0f);
                        SetWeight(f, "BehaviorFlank", 0.0f);
                        SetWeight(f, "BehaviorSkirmish", 0.0f);
                        SetWeight(f, "BehaviorSkirmishLine", 0.0f);
                        SetWeight(f, "BehaviorHorseArcherSkirmish", 0.0f);
                        SetWeight(f, "BehaviorMountedSkirmish", 0.0f);
                        SetWeight(f, "BehaviorPullBack", 1.0f);
                        SetWeight(f, "BehaviorRetreat", 2.0f);
                        return;
                    }

                    // Knock the mindless charge down...
                    SetWeight(f, "BehaviorCharge", 0.2f);

                    // ...and lift the role/context-appropriate behaviour above everything.
                    string beh = BehaviorForFormation(f);
                    if (beh != null) SetWeight(f, beh, 1.5f);
                }
                catch { /* never throw out of a Harmony patch */ }
            }

            // Cached per-mission. True when the bandit side's combined strength is
            // < FleeRatioThreshold * playerSide. Hideout assaults are exempt.
            private static bool ShouldFleeMode()
            {
                var mission = Mission.Current;
                if (mission == null) return false;

                object cached;
                if (_missionFleeCache.TryGetValue(mission, out cached))
                    return (bool)cached;

                bool flee = ComputeShouldFlee();
                _missionFleeCache.Add(mission, flee);
                return flee;
            }

            private static bool ComputeShouldFlee()
            {
                try
                {
                    var mapEvent = MobileParty.MainParty?.MapEvent;
                    if (mapEvent == null || mapEvent.IsHideoutBattle) return false;

                    BattleSideEnum playerSide = mapEvent.PlayerSide;
                    if (playerSide == BattleSideEnum.None) return false;
                    BattleSideEnum banditSide = playerSide == BattleSideEnum.Attacker
                        ? BattleSideEnum.Defender : BattleSideEnum.Attacker;

                    var playerSideObj = mapEvent.GetMapEventSide(playerSide);
                    var banditSideObj = mapEvent.GetMapEventSide(banditSide);
                    if (playerSideObj == null || banditSideObj == null) return false;

                    // Wanted (bounty) parties and boss parties always fight
                    var bounty = Campaign.Current.GetCampaignBehavior<BanditBountyBehavior>();
                    foreach (var p in banditSideObj.Parties)
                    {
                        var mp = p?.Party?.MobileParty;
                        if (mp == null) continue;
                        if (mp.IsBanditBossParty) return false;
                        if (bounty != null && bounty.IsWanted(mp)) return false;
                    }

                    float playerForce = SideStrength(playerSideObj);
                    float banditForce = SideStrength(banditSideObj);
                    if (playerForce <= 0f || banditForce <= 0f) return false;

                    return banditForce / playerForce < FleeRatioThreshold;
                }
                catch { return false; }
            }

            // Tier-weighted strength of the healthy troops: 10 tier-4 men are worth more than 10 recruits
            private static float SideStrength(MapEventSide side)
            {
                float total = 0f;
                foreach (var p in side.Parties)
                {
                    var roster = p?.Party?.MemberRoster;
                    if (roster == null) continue;
                    foreach (var el in roster.GetTroopRoster())
                    {
                        if (el.Character == null) continue;
                        int healthy = el.Number - el.WoundedNumber;
                        if (healthy > 0) total += healthy * (el.Character.Tier + 1);
                    }
                }
                return total;
            }

            // A team is bandit when most of a sample of its human agents have the
            // Bandit occupation. Cached per team (only once agents actually exist).
            private static bool IsBanditTeam(Team team)
            {
                object cached;
                if (_banditTeamCache.TryGetValue(team, out cached))
                    return (bool)cached;

                // 1) Campaign battle: ask the MapEvent which side is bandit.
                //    Works for ambushers, hero leaders and any custom troop, whatever its Occupation says.
                bool? byParty = IsBanditSideByMapEvent(team);
                if (byParty.HasValue)
                {
                    _banditTeamCache.Add(team, byParty.Value);
                    return byParty.Value;
                }

                // 2) Fallback: sample the agents' occupation, but only cache once enough agents exist
                int bandit = 0, total = 0;
                foreach (var agent in team.ActiveAgents)
                {
                    if (agent == null || !agent.IsHuman) continue;
                    total++;
                    if (agent.Character is CharacterObject co && co.Occupation == Occupation.Bandit)
                        bandit++;
                    if (total >= 25) break;
                }
                if (total == 0) return false;
                bool result = bandit * 2 >= total;
                if (total >= 5) _banditTeamCache.Add(team, result);
                return result;
            }

            private static bool? IsBanditSideByMapEvent(Team team)
            {
                try
                {
                    var mapEvent = MobileParty.MainParty?.MapEvent;
                    if (mapEvent == null) return null;
                    var side = mapEvent.GetMapEventSide(team.Side);
                    if (side == null) return null;

                    int bandit = 0, total = 0;
                    foreach (var p in side.Parties)
                    {
                        var party = p?.Party;
                        if (party == null) continue;
                        int n = party.NumberOfHealthyMembers;
                        total += n;
                        if (party.MapFaction != null && party.MapFaction.IsBanditFaction) bandit += n;
                    }
                    if (total <= 0) return null;
                    return bandit * 2 >= total;
                }
                catch { return null; }
            }

            // Role- and context-aware behaviour for a bandit formation, driven by the
            // game's own FormationQuerySystem signals. Returns null when the formation
            // is ambiguous (leave it on default weights).
            private static string BehaviorForFormation(Formation f)
            {
                var q = f.QuerySystem;
                if (q == null) return null;

                // Horse archers: kite — circle and shoot, never commit to melee.
                if (q.IsRangedCavalryFormation) return "BehaviorMountedSkirmish";

                // Foot archers / crossbows: hold a proper firing line and reposition
                // (rather than a loose generic skirmish).
                if (q.IsRangedFormation) return "BehaviorSkirmishLine";

                // Cavalry: flank and sweep the enemy line rather than blob-charging
                // head-on. Dedicated mass charges come from the team-level
                // TacticFrontalCavalryCharge option when the band is cavalry-heavy.
                if (q.IsCavalryFormation) return "BehaviorFlank";

                // Infantry (the frontline): advance as a body — but advance CAUTIOUSLY
                // (shields up, tighter, slower) while taking heavy ranged fire.
                if (q.IsInfantryFormation)
                {
                    if (q.UnderRangedAttackRatio > UnderFireThreshold) return "BehaviorCautiousAdvance";
                    return "BehaviorAdvance";
                }

                return null;
            }

            // formation.AI.SetBehaviorWeight<TBehavior>(weight) via reflection.
            private static void SetWeight(Formation f, string behaviorName, float weight)
            {
                try
                {
                    var ai = f.AI;
                    if (ai == null || _setBehaviorWeight == null) return;

                    MethodInfo m;
                    if (!_setWeightCache.TryGetValue(behaviorName, out m))
                    {
                        var bt = _mbAsm.GetType("TaleWorlds.MountAndBlade." + behaviorName);
                        m = bt != null ? _setBehaviorWeight.MakeGenericMethod(bt) : null;
                        _setWeightCache[behaviorName] = m;
                    }
                    if (m != null) m.Invoke(ai, new object[] { weight });
                }
                catch { }
            }
        }
    }
}
