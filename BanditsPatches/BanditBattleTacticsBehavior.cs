using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace BetterBandits
{
    // Bandit battle tactics — ported from the main "BandIt Plus" mod.
    //
    // We do NOT rewrite the battle AI. Bannerlord's TeamAIGeneral is competent:
    // it scores a LIST of tactic options each tick (GetTacticWeight) and picks
    // the best. Bandit teams are handed a thin list — heavy on TacticCharge — so
    // they mindlessly charge. The fix: hand them the better options via the
    // public Team.AddTacticOption, then let the vanilla brain choose.
    //
    // Robust by design: public API only — no Harmony-patching of AI internals,
    // no custom TacticComponent subclasses. Tactic objects are built by
    // reflection so an internal class or a future rename degrades to "skip that
    // tactic" instead of a crash or build break.
    //
    // Added to every mission by SubModule.OnMissionBehaviorInitialize; does real
    // work only on field/hideout battles with a bandit team. Gated behind MCM
    // ModEnabled + EnableBanditPower. The formation-weight half of the system
    // lives in TacticBehaviorWeightPatch.
    public class BanditBattleTacticsBehavior : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private bool _applied;
        private float _elapsed;
        private float _arrangeTimer;

        // Last shape we ordered per formation (true = ShieldWall) so we only send
        // a new arrangement order when the situation actually crosses the fire
        // threshold — re-issuing the same order every pass would thrash the ranks.
        private static readonly ConditionalWeakTable<Formation, object> _lastArr =
            new ConditionalWeakTable<Formation, object>();

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            // Hideout-clear missions have no deployment phase, so
            // OnAfterDeploymentFinished never fires there — Apply() would never
            // run. Drive it from a short tick delay too, once agents/teams have
            // spawned. The _applied guard keeps this idempotent with the
            // deployment path (field battles still apply via that, earlier).
            if (!_applied)
            {
                _elapsed += dt;
                if (_elapsed >= 3f)
                {
                    try { Apply(); }
                    catch { /* never throw out of a mission tick */ }
                }
            }
            // Once the plan is set, keep bandit infantry's SHAPE reactive: shields
            // up (ShieldWall) under heavy arrow fire, mobile Line once it eases.
            // Skipped under RBM (its AI owns formations). Throttled + change-only.
            else if (!BanditTacticsCompat.RbmAiActive)
            {
                _arrangeTimer += dt;
                if (_arrangeTimer >= 2f)
                {
                    _arrangeTimer = 0f;
                    try { UpdateArrangements(); }
                    catch { }
                }
            }
        }

        // Fires once both sides have deployed — teams and their TeamAI exist.
        public override void OnAfterDeploymentFinished()
        {
            base.OnAfterDeploymentFinished();
            try { Apply(); }
            catch { }
        }

        private void Apply()
        {
            if (_applied) return;
            _applied = true;

            var s = BetterBanditsSettings.Instance;
            if (s == null || !s.ModEnabled || !s.EnableBanditPower) return;

            // RBM's AI module fully owns bandit battle AI (its own tactics &
            // behaviours, plus patches on the vanilla tactics we'd add). Don't
            // layer our options on top — let RBM drive entirely.
            if (BanditTacticsCompat.RbmAiActive)
            {
                BanditLog.Log("Tactics: RBM AI detected — standing aside.");
                return;
            }

            var mission = Mission;
            if (mission == null) return;

            bool hideout = IsHideoutBattle();
            if (!mission.IsFieldBattle && !hideout) return;

            int applied = 0;
            foreach (var team in mission.Teams)
            {
                if (team == null) continue;
                if (team == mission.PlayerTeam || team == mission.PlayerAllyTeam) continue;
                if (!IsBanditTeam(mission, team)) continue;
                SupplementTactics(team);
                applied++;
            }
            BanditLog.Log("Tactics applied to " + applied + " bandit team(s). field="
                + mission.IsFieldBattle + " hideout=" + hideout);
        }

        // True when the current battle is a hideout-clear assault. Mission has
        // no IsHideoutBattle flag; the main party's MapEvent carries it.
        private static bool IsHideoutBattle()
        {
            try
            {
                return MobileParty.MainParty?.MapEvent?.IsHideoutBattle == true;
            }
            catch { return false; }
        }

        // A team counts as bandit when most of a sample of its human troops have
        // the Bandit occupation.
        private static bool IsBanditTeam(Mission mission, Team team)
        {
            int bandit = 0, total = 0;
            foreach (var agent in mission.Agents)
            {
                if (agent == null || !agent.IsHuman || agent.Team != team) continue;
                total++;
                if (agent.Character is CharacterObject co && co.Occupation == Occupation.Bandit)
                    bandit++;
                if (total >= 25) break; // a sample is enough
            }
            return total > 0 && bandit * 2 >= total;
        }

        // Field-battle tactics worth handing a bandit team. TacticCharge (the
        // vanilla default) is intentionally NOT added — the point is to give the
        // AI smarter alternatives to score against it. The team AI's
        // GetTacticWeight scores each by the team's actual composition and the
        // terrain, so a cavalry-heavy band picks the horse charge, a foot band
        // picks a defensive line / ranged harassment, and an outnumbered band can
        // pick the ring or an orderly retreat — automatically. Purely additive:
        // options the composition can't support just score ~0 and are never
        // picked, so this half is safe to run even alongside RBM.
        private static readonly string[] _tactics =
        {
            "TacticFullScaleAttack",            // coordinated all-in assault
            "TacticRangedHarrassmentOffensive", // archers skirmish ahead of the line
            "TacticDefensiveLine",              // hold a line
            "TacticDefensiveEngagement",        // cautious defensive plan
            "TacticFrontalCavalryCharge",       // cavalry-heavy raiders: mass horse charge
            "TacticHoldChokePoint",             // hold terrain / chokes when defending
            "TacticDefensiveRing",              // outnumbered last stand (ring)
            "TacticCoordinatedRetreat",         // orderly withdrawal instead of a rout
        };

        // Reactive infantry SHAPE for bandit formations: raise shields (ShieldWall)
        // to weather an arrow storm, drop back to a mobile Line once it lets up.
        // Hysteresis (enter >0.35, exit <0.15) stops flip-flopping at the edge;
        // an order is issued only when the shape actually needs to change.
        private void UpdateArrangements()
        {
            var s = BetterBanditsSettings.Instance;
            if (s == null || !s.ModEnabled || !s.EnableBanditPower) return;

            var mission = Mission;
            if (mission == null) return;

            foreach (var team in mission.Teams)
            {
                if (team == null || team == mission.PlayerTeam || team == mission.PlayerAllyTeam) continue;
                if (!IsBanditTeam(mission, team)) continue;

                foreach (var f in team.FormationsIncludingEmpty)
                {
                    if (f == null || f.CountOfUnits <= 0) continue;
                    var q = f.QuerySystem;
                    if (q == null || !q.IsInfantryFormation) continue;

                    object prev;
                    bool had = _lastArr.TryGetValue(f, out prev);
                    bool prevShield = had && (bool)prev;
                    bool wantShield = prevShield ? q.UnderRangedAttackRatio > 0.15f
                                                 : q.UnderRangedAttackRatio > 0.35f;
                    if (had && prevShield == wantShield) continue; // shape unchanged

                    f.SetArrangementOrder(wantShield
                        ? ArrangementOrder.ArrangementOrderShieldWall
                        : ArrangementOrder.ArrangementOrderLine);
                    if (had) _lastArr.Remove(f);
                    _lastArr.Add(f, wantShield);
                }
            }
        }

        private void SupplementTactics(Team team)
        {
            foreach (var name in _tactics)
                AddTactic(team, name);

            // Re-evaluate now that the option list is wider.
            try { team.ResetTactic(); } catch { }
        }

        private static readonly Assembly _mbAsm = typeof(Mission).Assembly;

        // Build a TacticComponent subclass by name via its (Team) ctor.
        private static bool AddTactic(Team team, string typeName)
        {
            try
            {
                var t = _mbAsm.GetType("TaleWorlds.MountAndBlade." + typeName);
                if (t == null) return false;
                var ctor = t.GetConstructor(new[] { typeof(Team) });
                if (ctor == null) return false;
                if (!(ctor.Invoke(new object[] { team }) is TacticComponent tactic)) return false;
                team.AddTacticOption(tactic);
                return true;
            }
            catch { return false; }
        }
    }
}
