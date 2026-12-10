using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
namespace BetterBandits
{
    /// <summary>
    /// Experimental first stage:
    /// - Select tracked neutral bandit parties.
    /// - Save the selected party IDs.
    /// - Order them to escort the player outside an army.
    ///
    /// This does not implement attack, raids, loot, or influence cost.
    /// </summary>
    public sealed class BanditFollowerTrialBehavior : CampaignBehaviorBase
    {
        private void ClearCurrentOrder()
        {
            ReleaseAllMissionAiPins();

            _currentOrder = 0;
            _orderTargetId = "";
            _attackBattleObserved = false;
        }

        private bool HasFollowersForOrder()
        {
            CleanupFollowerIds();

            if (_followerPartyIds.Count > 0)
                return true;

            Message(
                "bb_followers_no_followers",
                "You have no bandit followers to order.");

            return false;
        }

        private void OpenAttackTargetMenu()
        {
            if (!CanUseSystem() || !HasFollowersForOrder())
                return;

            var playerFaction = MobileParty.MainParty.MapFaction;

            if (playerFaction == null)
                return;

            // Show up to 20 nearest enemy parties.
            // Army members are represented by their army leader.
            List<MobileParty> targets = MobileParty.All
                .Where(p => p != null && p.IsActive)
                .Select(p =>
                    p.Army != null && p.Army.LeaderParty != null
                        ? p.Army.LeaderParty
                        : p)
                .Where(p =>
                    p != null &&
                    p.IsActive &&
                    p != MobileParty.MainParty &&
                    !string.IsNullOrEmpty(p.StringId) &&
                    p.MapFaction != null &&
                    p.MapEvent == null &&
                    p.CurrentSettlement == null &&
                    !p.IsCurrentlyAtSea &&
                    FactionManager.IsAtWarAgainstFaction(
                        playerFaction,
                        p.MapFaction))
                .Distinct()
                .OrderBy(p =>
                    MobileParty.MainParty.Position.DistanceSquared(
                        p.Position))
                .Take(20)
                .ToList();

            if (targets.Count == 0)
            {
                Message(
                    "bb_followers_no_enemy_parties",
                    "No available enemy parties were found.");

                return;
            }

            var elements = new List<InquiryElement>();

            foreach (MobileParty target in targets)
            {
                string label = target.Name.ToString();

                if (target.Army != null &&
                    target.Army.LeaderParty == target)
                {
                    label += " (Army)";
                }

                elements.Add(
                    new InquiryElement(
                        target.StringId,
                        label,
                        null,
                        true,
                        ""));
            }

            MBInformationManager.ShowMultiSelectionInquiry(
                new MultiSelectionInquiryData(
                    BBText.S(
                        "bb_followers_attack_title",
                        "Attack Enemy"),
                    BBText.S(
                        "bb_followers_attack_description",
                        "Select an enemy party or army. Followers can attack only if their faction is also at war with the target."),
                    elements,
                    true,
                    1,
                    1,
                    BBText.S(
                        "bb_followers_select",
                        "Select"),
                    BBText.S(
                        "bb_followers_cancel",
                        "Cancel"),
                    OnAttackTargetSelected,
                    null));
        }

        private void OnAttackTargetSelected(List<InquiryElement> selected)
        {
            if (!CanUseSystem() ||
                !HasFollowersForOrder() ||
                selected == null ||
                selected.Count == 0 ||
                selected[0] == null)
            {
                return;
            }

            string id = selected[0].Identifier as string;
            MobileParty target = FindParty(id);

            if (target == null ||
                !target.IsActive ||
                target.MapFaction == null ||
                MobileParty.MainParty.MapFaction == null ||
                target.MapEvent != null ||
                target.CurrentSettlement != null ||
                target.IsCurrentlyAtSea ||
                !FactionManager.IsAtWarAgainstFaction(
                    MobileParty.MainParty.MapFaction,
                    target.MapFaction))
            {
                Message(
                    "bb_followers_target_unavailable",
                    "That target is no longer available.");

                return;
            }

            _currentOrder = 1;
            _orderTargetId = target.StringId;
            _attackBattleObserved = false;

            UpdateCurrentOrder();

            Message(
                "bb_followers_attack_ordered",
                "Attack order issued to eligible followers. Some may be unable to attack this faction.");
        }

        private void OpenRaidTargetMenu()
        {
            if (!CanUseSystem() || !HasFollowersForOrder())
                return;

            var playerFaction = MobileParty.MainParty.MapFaction;

            if (playerFaction == null)
                return;

            // Show up to 20 nearest enemy villages.
            List<Settlement> targets = Settlement.All
                .Where(s =>
                    s != null &&
                    s.IsVillage &&
                    s.Village != null &&
                    !string.IsNullOrEmpty(s.StringId) &&
                    s.MapFaction != null &&
                    !s.IsUnderRaid &&
                    !s.IsRaided &&
                    FactionManager.IsAtWarAgainstFaction(
                        playerFaction,
                        s.MapFaction))
                .OrderBy(s =>
                    MobileParty.MainParty.Position.DistanceSquared(
                        s.GatePosition))
                .Take(20)
                .ToList();

            if (targets.Count == 0)
            {
                Message(
                    "bb_followers_no_enemy_villages",
                    "No available enemy villages were found.");

                return;
            }

            var elements = new List<InquiryElement>();

            foreach (Settlement target in targets)
            {
                elements.Add(
                    new InquiryElement(
                        target.StringId,
                        target.Name.ToString(),
                        null,
                        true,
                        ""));
            }

            MBInformationManager.ShowMultiSelectionInquiry(
                new MultiSelectionInquiryData(
                    BBText.S(
                        "bb_followers_raid_title",
                        "Raid Village"),
                    BBText.S(
                        "bb_followers_raid_description",
                        "Select an enemy village. Followers can raid only if their faction is also at war with its faction."),
                    elements,
                    true,
                    1,
                    1,
                    BBText.S(
                        "bb_followers_select",
                        "Select"),
                    BBText.S(
                        "bb_followers_cancel",
                        "Cancel"),
                    OnRaidTargetSelected,
                    null));
        }

        private void OnRaidTargetSelected(List<InquiryElement> selected)
        {
            if (!CanUseSystem() ||
                !HasFollowersForOrder() ||
                selected == null ||
                selected.Count == 0 ||
                selected[0] == null)
            {
                return;
            }

            string id = selected[0].Identifier as string;

            Settlement target = Settlement.All.FirstOrDefault(
                s => s != null && s.StringId == id);

            if (target == null ||
                !target.IsVillage ||
                target.Village == null ||
                target.MapFaction == null ||
                MobileParty.MainParty.MapFaction == null ||
                target.IsUnderRaid ||
                target.IsRaided ||
                !FactionManager.IsAtWarAgainstFaction(
                    MobileParty.MainParty.MapFaction,
                    target.MapFaction))
            {
                Message(
                    "bb_followers_target_unavailable",
                    "That target is no longer available.");

                return;
            }

            _currentOrder = 2;
            _orderTargetId = target.StringId;
            _attackBattleObserved = false;

            UpdateCurrentOrder();

            Message(
                "bb_followers_raid_ordered",
                "Raid order issued to eligible followers. Some may be unable to raid this faction.");
        }

        private void UpdateCurrentOrder()
        {
            if (!CanUseSystemSilently())
                return;

            if (_followerPartyIds.Count == 0)
            {
                ClearCurrentOrder();
                return;
            }

            if (_currentOrder == 0)
            {
                OrderAllToFollow();
                return;
            }

            HashSet<MobileParty> fourberieFollowers;

            if (!TryGetFourberieFollowers(out fourberieFollowers))
                return;

            if (_currentOrder == 1)
            {
                UpdateAttackOrder(fourberieFollowers);
            }
            else if (_currentOrder == 2)
            {
                UpdateRaidOrder(fourberieFollowers);
            }
            else
            {
                ClearCurrentOrder();
                OrderAllToFollow();
            }
        }

        private void UpdateAttackOrder(
            HashSet<MobileParty> fourberieFollowers)
        {
            MobileParty target = FindParty(_orderTargetId);

            if (target == null ||
                !target.IsActive ||
                target.MapFaction == null ||
                MobileParty.MainParty == null ||
                MobileParty.MainParty.MapFaction == null ||
                !FactionManager.IsAtWarAgainstFaction(
                    MobileParty.MainParty.MapFaction,
                    target.MapFaction))
            {
                FinishCurrentOrder();
                return;
            }

            // If the target joined an army, use that army's leader.
            if (target.Army != null &&
                target.Army.LeaderParty != null &&
                target.Army.LeaderParty != target)
            {
                target = target.Army.LeaderParty;
                _orderTargetId = target.StringId;
            }

            // Observe the battle without replacing any active battle order.
            if (target.MapEvent != null)
            {
                foreach (string id in _followerPartyIds.ToList())
                {
                    MobileParty follower = FindParty(id);

                    if (follower != null &&
                        follower.MapEvent == target.MapEvent)
                    {
                        _attackBattleObserved = true;
                        break;
                    }
                }

                return;
            }

            if (_attackBattleObserved)
            {
                FinishCurrentOrder();
                return;
            }

            // Wait if the target is temporarily unavailable.
            // Keep the saved mission, but do not pin followers while
            // they cannot receive this land attack order.
            if (target.CurrentSettlement != null ||
                target.IsCurrentlyAtSea)
            {
                ReleaseAllMissionAiPins();
                return;
            }

            foreach (string id in _followerPartyIds.ToList())
            {
                MobileParty follower = FindParty(id);

                if (!IsValidTrackedFollower(
                        follower,
                        fourberieFollowers))
                {
                    ReleaseMissionAiPin(id);
                    continue;
                }

                if (follower.MapEvent != null ||
                    follower.SiegeEvent != null ||
                    follower.Army != null ||
                    follower.CurrentSettlement != null)
                {
                    continue;
                }

                if (follower.IsCurrentlyAtSea ||
                    follower.MapFaction == null ||
                    target.MapFaction == null ||
                    !FactionManager.IsAtWarAgainstFaction(
                        follower.MapFaction,
                        target.MapFaction))
                {
                    ReleaseMissionAiPin(id);
                    continue;
                }

                try
                {
                    if (!CanControlMissionAi(follower))
                    {
                        BanditLog.Log(
                            "[BanditFollowers] Attack skipped; " +
                            "AI decisions already locked by another system: " +
                            id);

                        continue;
                    }

                    bool alreadyOrdered =
                        follower.DefaultBehavior == AiBehavior.EngageParty &&
                        follower.TargetParty == target;

                    // Issue only if the expected order is not already active.
                    if (!alreadyOrdered &&
                        !TryIssueAttackOrder(follower, target))
                    {
                        continue;
                    }

                    PinMissionAi(follower);
                }
                catch (Exception ex)
                {
                    BanditLog.Log(
                        "[BanditFollowers] Attack order failed for " +
                        id + ": " + ex);
                }
            }
        }
        private void UpdateRaidOrder(
            HashSet<MobileParty> fourberieFollowers)
        {
            Settlement target = Settlement.All.FirstOrDefault(
                s => s != null && s.StringId == _orderTargetId);

            if (target == null ||
                !target.IsVillage ||
                target.Village == null ||
                target.MapFaction == null ||
                MobileParty.MainParty.MapFaction == null ||
                !FactionManager.IsAtWarAgainstFaction(
                    MobileParty.MainParty.MapFaction,
                    target.MapFaction))
            {
                FinishCurrentOrder();
                return;
            }

            // Let the game's raid event continue normally.
            if (target.IsUnderRaid)
                return;

            if (target.IsRaided)
            {
                FinishCurrentOrder();
                return;
            }

            foreach (string id in _followerPartyIds.ToList())
            {
                MobileParty follower = FindParty(id);

                if (!IsValidTrackedFollower(
                        follower,
                        fourberieFollowers))
                {
                    ReleaseMissionAiPin(id);
                    continue;
                }

                // Do not interrupt a battle, raid event, siege, or army.
                if (follower.MapEvent != null ||
                    follower.SiegeEvent != null ||
                    follower.Army != null ||
                    follower.CurrentSettlement != null)
                {
                    continue;
                }

                // The village must also be an enemy of this follower.
                if (follower.MapFaction == null ||
                    target.MapFaction == null ||
                    !FactionManager.IsAtWarAgainstFaction(
                        follower.MapFaction,
                        target.MapFaction))
                {
                    ReleaseMissionAiPin(id);
                    continue;
                }

                try
                {
                    if (!CanControlMissionAi(follower))
                    {
                        BanditLog.Log(
                            "[BanditFollowers] Raid skipped; " +
                            "AI decisions already locked by another system: " +
                            id);

                        continue;
                    }

                    bool alreadyOrdered =
                        follower.DefaultBehavior == AiBehavior.RaidSettlement &&
                        follower.TargetSettlement == target;

                    if (!alreadyOrdered &&
                        !TryIssueRaidOrder(follower, target))
                    {
                        continue;
                    }

                    PinMissionAi(follower);
                }
                catch (Exception ex)
                {
                    BanditLog.Log(
                        "[BanditFollowers] Raid order failed for " +
                        id + ": " + ex);
                }
            }
        }

        private void FinishCurrentOrder()
        {
            ClearCurrentOrder();
            OrderAllToFollow();
        }
        private const int AbsoluteMaximum = 5;

        // Temporary test price per bandit party.
        private const int BanditSummonInfluenceCost = 10;
        private static bool TryIssueAttackOrder(
    MobileParty follower,
    MobileParty target)
        {
            if (follower == null ||
                target == null ||
                MobileParty.MainParty == null)
            {
                return false;
            }

            // If the selected party belongs to an army,
            // target that army's leader.
            if (target.Army != null &&
                target.Army.LeaderParty != null)
            {
                target = target.Army.LeaderParty;
            }

            if (!follower.IsActive ||
                !target.IsActive ||
                follower == target ||
                target == MobileParty.MainParty ||
                follower.MapEvent != null ||
                follower.SiegeEvent != null ||
                follower.Army != null ||
                follower.CurrentSettlement != null ||
                target.MapEvent != null ||
                target.CurrentSettlement != null ||
                follower.MapFaction == null ||
                target.MapFaction == null ||
                MobileParty.MainParty.MapFaction == null)
            {
                return false;
            }

            // This first test is land-only.
            if (follower.IsCurrentlyAtSea ||
                target.IsCurrentlyAtSea)
            {
                return false;
            }

            // The target must be an enemy of both the player
            // and this particular bandit faction.
            if (!FactionManager.IsAtWarAgainstFaction(
                    MobileParty.MainParty.MapFaction,
                    target.MapFaction) ||
                !FactionManager.IsAtWarAgainstFaction(
                    follower.MapFaction,
                    target.MapFaction))
            {
                return false;
            }

            SetPartyAiAction.GetActionForEngagingParty(
                follower,
                target,
                MobileParty.NavigationType.Default,
                false);

            return true;
        }

        private static bool TryIssueRaidOrder(
            MobileParty follower,
            Settlement village)
        {
            if (follower == null ||
                village == null ||
                MobileParty.MainParty == null)
            {
                return false;
            }

            if (!follower.IsActive ||
                follower.MapEvent != null ||
                follower.SiegeEvent != null ||
                follower.Army != null ||
                follower.CurrentSettlement != null ||
                follower.MapFaction == null ||
                MobileParty.MainParty.MapFaction == null ||
                !village.IsVillage ||
                village.Village == null ||
                village.MapFaction == null ||
                village.IsUnderRaid ||
                village.IsRaided)
            {
                return false;
            }

            // This first test is land-only.
            if (follower.IsCurrentlyAtSea)
                return false;

            // The village must belong to an enemy of both sides.
            if (!FactionManager.IsAtWarAgainstFaction(
                    MobileParty.MainParty.MapFaction,
                    village.MapFaction) ||
                !FactionManager.IsAtWarAgainstFaction(
                    follower.MapFaction,
                    village.MapFaction))
            {
                return false;
            }

            SetPartyAiAction.GetActionForRaidingSettlement(
                follower,
                village,
                MobileParty.NavigationType.Default,
                false,
                false);

            return true;
        }
        // Party IDs belonging to this system only.
        // Fourberie's own follower list is not modified.
        private List<string> _followerPartyIds = new List<string>();
        // Shared order for the followers in this system.
        // 0 = follow, 1 = attack, 2 = raid.
        private int _currentOrder = 0;
        private string _orderTargetId = "";
        private bool _attackBattleObserved = false;
        // Parties whose AI decision flag was set by this system.
        // The list is saved so the flag can be released after loading.
        private List<string> _missionAiPins = new List<string>();

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent
                .AddNonSerializedListener(this, OnHourlyTick);
        }
        private bool CanControlMissionAi(MobileParty party)
        {
            if (party == null ||
                party.Ai == null ||
                string.IsNullOrEmpty(party.StringId))
            {
                return false;
            }

            if (_missionAiPins == null)
                _missionAiPins = new List<string>();

            // We already own this pin.
            if (_missionAiPins.Contains(party.StringId))
                return true;

            // Another system has already set the flag.
            // Do not take ownership or clear it later.
            return !party.Ai.DoNotMakeNewDecisions;
        }

        private void PinMissionAi(MobileParty party)
        {
            if (party == null ||
                party.Ai == null ||
                string.IsNullOrEmpty(party.StringId))
            {
                return;
            }

            if (_missionAiPins == null)
                _missionAiPins = new List<string>();

            string id = party.StringId;

            if (_missionAiPins.Contains(id))
            {
                // Another game behavior may have cleared the flag.
                // Restore it while this mission is still active.
                if (!party.Ai.DoNotMakeNewDecisions)
                    party.Ai.SetDoNotMakeNewDecisions(true);

                return;
            }

            // Do not claim a flag that was already set by someone else.
            if (party.Ai.DoNotMakeNewDecisions)
                return;

            // Record ownership before setting the flag so cleanup can
            // still attempt to release it if setting it throws.
            _missionAiPins.Add(id);

            try
            {
                party.Ai.SetDoNotMakeNewDecisions(true);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[BanditFollowers] Could not pin AI for " +
                    id + ": " + ex);

                ReleaseMissionAiPin(id);
            }
        }

        private void ReleaseMissionAiPin(string id)
        {
            if (_missionAiPins == null ||
                string.IsNullOrEmpty(id) ||
                !_missionAiPins.Contains(id))
            {
                return;
            }

            try
            {
                MobileParty party = FindParty(id);

                // The party no longer exists.
                if (party == null)
                {
                    _missionAiPins.Remove(id);
                    return;
                }

                // Keep the ID for a later cleanup attempt if AI is unavailable.
                if (party.Ai == null)
                    return;

                if (party.Ai.DoNotMakeNewDecisions)
                    party.Ai.SetDoNotMakeNewDecisions(false);

                _missionAiPins.Remove(id);
            }
            catch (Exception ex)
            {
                // Keep the ID so the hourly cleanup can retry.
                BanditLog.Log(
                    "[BanditFollowers] Could not release AI for " +
                    id + ": " + ex);
            }
        }

        private void ReleaseAllMissionAiPins()
        {
            if (_missionAiPins == null)
            {
                _missionAiPins = new List<string>();
                return;
            }

            foreach (string id in _missionAiPins.ToList())
            {
                ReleaseMissionAiPin(id);
            }
        }

        private void CleanupMissionAiPins(
            HashSet<MobileParty> fourberieFollowers)
        {
            if (_missionAiPins == null)
            {
                _missionAiPins = new List<string>();
                return;
            }

            foreach (string id in _missionAiPins.ToList())
            {
                MobileParty party = FindParty(id);

                if (!_followerPartyIds.Contains(id) ||
                    !IsValidTrackedFollower(
                        party,
                        fourberieFollowers))
                {
                    ReleaseMissionAiPin(id);
                }
            }
        }
        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData(
                "BBP_TrialFollowerPartyIds",
                ref _followerPartyIds);
            dataStore.SyncData(
    "BBP_TrialFollowerOrder",
    ref _currentOrder);
            dataStore.SyncData(
    "BBP_TrialMissionAiPins",
    ref _missionAiPins);

            if (_missionAiPins == null)
                _missionAiPins = new List<string>();
            dataStore.SyncData(
                "BBP_TrialFollowerTarget",
                ref _orderTargetId);

            dataStore.SyncData(
                "BBP_TrialAttackBattleObserved",
                ref _attackBattleObserved);
            if (_followerPartyIds == null)
                _followerPartyIds = new List<string>();
        }

        public void OpenMenu()
        {
            if (!CanUseSystem())
                return;

            CleanupFollowerIds();

            int limit;

            if (!IndependentArmyMapBarMixin.TryGetBanditPartyLimit(
                    out limit))
            {
                Message(
                    "bb_followers_relations_unavailable",
                    "Fourberie relations could not be read.");
                return;
            }

            limit = Math.Max(0, Math.Min(AbsoluteMaximum, limit));
            string description = BBText.S(
                "bb_followers_menu_description",
                "Current followers: {COUNT}. Current limit: {LIMIT}.",
                ("COUNT", _followerPartyIds.Count.ToString()),
                ("LIMIT", limit.ToString()));

            var elements = new List<InquiryElement>
            {
                new InquiryElement(
                    "summon",
                    BBText.S(
                        "bb_followers_summon",
                        "Summon bandit parties"),
                    null,
                    true,
                    ""),

                new InquiryElement(
                    "follow",
                    BBText.S(
                        "bb_followers_follow",
                        "Order followers to follow me"),
                    null,
                    true,
                    ""),
                new InquiryElement(
                "attack",
                BBText.S(
                    "bb_followers_attack",
                    "Attack enemy"),
                null,
                true,
                ""),

                new InquiryElement(
                    "release",
                    BBText.S(
                        "bb_followers_release",
                        "Release all followers"),
                    null,
                    true,
                    "")
            };

            MBInformationManager.ShowMultiSelectionInquiry(
                new MultiSelectionInquiryData(
                    BBText.S(
                        "bb_followers_menu_title",
                        "Bandit Followers"),
                    description,
                    elements,
                    true,
                    1,
                    1,
                    BBText.S(
                        "bb_followers_select",
                        "Select"),
                    BBText.S(
                        "bb_followers_cancel",
                        "Cancel"),
                    OnMenuSelected,
                    null));
        }
        private static int CalculateSummonCost(MobileParty party)
        {
            if (party == null || MobileParty.MainParty == null)
                return 0;

            // المسافة المستقيمة من اللاعب إلى الفرقة.
            float distance = (float)System.Math.Sqrt(
                party.Position.DistanceSquared(MobileParty.MainParty.Position));

            int weightedTroops = 0;

            foreach (var troop in party.MemberRoster.GetTroopRoster())
            {
                if (troop.Character == null || troop.Character.IsHero)
                    continue;

                int tier = System.Math.Max(1, troop.Character.Tier);

                weightedTroops += troop.Number * tier;
            }

            int distanceCost = (int)System.Math.Ceiling(distance / 10f);
            int strengthCost = (int)System.Math.Ceiling(weightedTroops / 20f);

            return 5 + distanceCost + strengthCost;
        }
        private void OnMenuSelected(List<InquiryElement> selected)
        {
            if (!CanUseSystem() ||
                selected == null ||
                selected.Count == 0 ||
                selected[0] == null)
            {
                return;
            }

            string action = selected[0].Identifier as string;

            if (action == "summon")
            {
                OpenSummonMenu();
            }
            else if (action == "follow")
            {
                ClearCurrentOrder();
                OrderAllToFollow();

                Message(
                    "bb_followers_follow_ordered",
                    "Available bandit followers have been ordered to follow you.");
            }
            else if (action == "attack")
            {
                OpenAttackTargetMenu();
            }
            else if (action == "raid")
            {
                OpenRaidTargetMenu();
            }
            else if (action == "release")
            {
                ConfirmReleaseAll();
            }
        }

        private void OpenSummonMenu()
        {
            if (!CanUseSystem())
                return;

            CleanupFollowerIds();

            Clan playerClan = Clan.PlayerClan;

            if (playerClan == null)
            {
                Message(
                    "bb_bfp_no_player_clan",
                    "Your clan is not available.");
                return;
            }

            int limit;

            if (!IndependentArmyMapBarMixin.TryGetBanditPartyLimit(out limit))
            {
                Message(
                    "bb_followers_relations_unavailable",
                    "Fourberie relations could not be read.");
                return;
            }

            limit = Math.Max(0, Math.Min(AbsoluteMaximum, limit));

            int availableSlots = Math.Max(
                0,
                limit - _followerPartyIds.Count);

            if (availableSlots == 0)
            {
                Message(
                    "bb_followers_limit_reached",
                    "You have reached your current bandit follower limit.");
                return;
            }

            HashSet<MobileParty> fourberieFollowers;

            if (!TryGetFourberieFollowers(out fourberieFollowers))
            {
                Message(
                    "bb_followers_fourberie_list_unavailable",
                    "Fourberie's follower list could not be read.");
                return;
            }

            List<MobileParty> candidates = MobileParty.All
                .Where(p => IsEligibleNewFollower(p, fourberieFollowers))
                .OrderBy(p =>
                    MobileParty.MainParty.Position.DistanceSquared(p.Position))
                .ToList();

            if (candidates.Count == 0)
            {
                Message(
                    "bb_followers_none_available",
                    "No eligible neutral bandit leader parties are available.");
                return;
            }

            var elements = new List<InquiryElement>();

            // نحفظ السعر المعروض لكل فرقة لمقارنته عند التأكيد.
            var displayedCosts = new Dictionary<string, int>();

            foreach (MobileParty party in candidates)
            {
                double distance = Math.Sqrt(
                    MobileParty.MainParty.Position.DistanceSquared(
                        party.Position));

                int cost = CalculateSummonCost(party);
                displayedCosts[party.StringId] = cost;

                string leaderName = party.LeaderHero != null
                    ? party.LeaderHero.Name.ToString()
                    : party.Name.ToString();

                string label = BBText.S(
                    "bb_bfp_summon_candidate",
                    "{NAME} - Distance: {DISTANCE} - Cost: {COST} influence",
                    ("NAME", leaderName),
                    ("DISTANCE", distance.ToString("0.0")),
                    ("COST", cost.ToString()));

                elements.Add(
                    new InquiryElement(
                        party.StringId,
                        label,
                        null,
                        true,
                        ""));
            }

            int maxSelection = Math.Min(availableSlots, elements.Count);

            string description = BBText.S(
                "bb_bfp_summon_variable_description",
                "Select up to {COUNT} parties. Current influence: {INFLUENCE}. Each party's cost is shown beside its name.",
                ("COUNT", maxSelection.ToString()),
                ("INFLUENCE", playerClan.Influence.ToString("0.0")));

            MBInformationManager.ShowMultiSelectionInquiry(
                new MultiSelectionInquiryData(
                    BBText.S(
                        "bb_followers_summon_title",
                        "Summon Bandits"),
                    description,
                    elements,
                    true,
                    1,
                    maxSelection,
                    BBText.S(
                        "bb_followers_summon_confirm",
                        "Summon"),
                    BBText.S(
                        "bb_followers_cancel",
                        "Cancel"),
                    selected => OnSummonSelected(selected, displayedCosts),
                    null));
        }
        private void OnSummonSelected(
            List<InquiryElement> selected,
            Dictionary<string, int> displayedCosts)
        {
            if (!CanUseSystem() ||
                selected == null ||
                selected.Count == 0 ||
                displayedCosts == null)
            {
                return;
            }

            CleanupFollowerIds();

            Clan playerClan = Clan.PlayerClan;

            if (playerClan == null)
            {
                Message(
                    "bb_bfp_no_player_clan",
                    "Your clan is not available.");
                return;
            }

            int limit;

            if (!IndependentArmyMapBarMixin.TryGetBanditPartyLimit(out limit))
            {
                Message(
                    "bb_followers_relations_unavailable",
                    "Fourberie relations could not be read.");
                return;
            }

            limit = Math.Max(0, Math.Min(AbsoluteMaximum, limit));

            HashSet<MobileParty> fourberieFollowers;

            if (!TryGetFourberieFollowers(out fourberieFollowers))
            {
                Message(
                    "bb_followers_fourberie_list_unavailable",
                    "Fourberie's follower list could not be read.");
                return;
            }

            var partiesToSummon = new List<MobileParty>();
            var selectedIds = new HashSet<string>();
            int totalCost = 0;

            // نتحقق من كل الخيارات والأسعار قبل إضافة أي تابع أو خصم النفوذ.
            foreach (InquiryElement element in selected)
            {
                if (element == null)
                    continue;

                string id = element.Identifier as string;

                if (string.IsNullOrEmpty(id) || !selectedIds.Add(id))
                    continue;

                int displayedCost;

                if (!displayedCosts.TryGetValue(id, out displayedCost))
                {
                    Message(
                        "bb_bfp_selection_changed",
                        "The selection is no longer valid. Open the summon menu again.");
                    return;
                }

                MobileParty party = FindParty(id);

                if (!IsEligibleNewFollower(party, fourberieFollowers))
                {
                    Message(
                        "bb_bfp_selection_changed",
                        "The selection is no longer valid. Open the summon menu again.");
                    return;
                }

                int currentCost = CalculateSummonCost(party);

                if (currentCost != displayedCost)
                {
                    Message(
                        "bb_bfp_price_changed",
                        "A party's cost changed. Open the summon menu again to see the new price.");
                    return;
                }

                partiesToSummon.Add(party);
                totalCost += displayedCost;
            }

            if (partiesToSummon.Count == 0)
                return;

            if (_followerPartyIds.Count + partiesToSummon.Count > limit)
            {
                Message(
                    "bb_followers_limit_reached",
                    "You have reached your current bandit follower limit.");
                return;
            }

            if (playerClan.Influence < totalCost)
            {
                string notEnough = BBText.S(
                    "bb_bfp_total_cost_unaffordable",
                    "Not enough influence. Total required: {COST}.",
                    ("COST", totalCost.ToString()));

                InformationManager.DisplayMessage(
                    new InformationMessage(notEnough));

                return;
            }

            int added = 0;
            bool influenceError = false;

            foreach (MobileParty party in partiesToSummon)
            {
                string id = party.StringId;
                int cost = displayedCosts[id];

                // إعادة فحص الرصيد قبل خصم تكلفة كل فرقة.
                if (playerClan.Influence < cost)
                    break;

                try
                {
                    party.SetMoveEscortParty(
                        MobileParty.MainParty,
                        party.NavigationCapability,
                        false);

                    _followerPartyIds.Add(id);
                    added++;
                }
                catch (Exception ex)
                {
                    BanditLog.Log(
                        "[BanditFollowers] Could not add follower " +
                        id + ": " + ex);
                    continue;
                }

                try
                {
                    ChangeClanInfluenceAction.Apply(playerClan, -cost);
                }
                catch (Exception ex)
                {
                    BanditLog.Log(
                        "[BanditFollowers] Influence charge uncertain for " +
                        id + ": " + ex);

                    influenceError = true;
                    break;
                }
            }

            if (added > 0 && (_currentOrder == 1 || _currentOrder == 2))
                UpdateCurrentOrder();

            if (influenceError)
            {
                Message(
                    "bb_bfp_influence_charge_uncertain",
                    "An influence charge could not be confirmed. Check your influence and followers before continuing.");
                return;
            }

            string message = BBText.S(
                "bb_bfp_summoned_paid_count",
                "Bandit parties summoned and charged: {COUNT}.",
                ("COUNT", added.ToString()));

            InformationManager.DisplayMessage(
                new InformationMessage(message));
        }
        private void OnHourlyTick()
        {
            try
            {
                // If the system is temporarily unavailable, release the
                // AI flags we own, but keep the saved mission and target.
                if (!CanUseSystemSilently())
                {
                    ReleaseAllMissionAiPins();
                    return;
                }

                CleanupFollowerIds();

                // There is nobody left to receive the order.
                if (_followerPartyIds.Count == 0)
                {
                    ClearCurrentOrder();
                    return;
                }

                // Follow is only applied when the current order is Follow.
                if (_currentOrder == 0)
                {
                    ReleaseAllMissionAiPins();
                    OrderAllToFollow();
                    return;
                }

                HashSet<MobileParty> fourberieFollowers;

                if (!TryGetFourberieFollowers(out fourberieFollowers))
                {
                    // Do not replace the mission with Follow if the list
                    // cannot be read. Release our flags and retry later.
                    ReleaseAllMissionAiPins();
                    return;
                }

                CleanupMissionAiPins(fourberieFollowers);

                if (_currentOrder == 1)
                {
                    // Attack mission stays active until it finishes,
                    // the target becomes invalid, or the player changes it.
                    UpdateAttackOrder(fourberieFollowers);
                    return;
                }

                if (_currentOrder == 2)
                {
                    // Raid mission stays active until it finishes,
                    // the target becomes invalid, or the player changes it.
                    UpdateRaidOrder(fourberieFollowers);
                    return;
                }

                // Unknown saved order: release our flags.
                ClearCurrentOrder();
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[BanditFollowers] Hourly update failed: " + ex);
            }
        }
        private void OrderAllToFollow()
        {
            if (!CanUseSystemSilently())
                return;

            CleanupFollowerIds();

            HashSet<MobileParty> fourberieFollowers;

            if (!TryGetFourberieFollowers(out fourberieFollowers))
                return;

            foreach (string id in _followerPartyIds.ToList())
            {
                MobileParty party = FindParty(id);

                if (!IsValidTrackedFollower(
                        party,
                        fourberieFollowers))
                {
                    continue;
                }

                // Do not interrupt an active battle or siege.
                if (party.MapEvent != null ||
                    party.SiegeEvent != null ||
                    party.Army != null)
                {
                    continue;
                }

                try
                {
                    party.SetMoveEscortParty(
    MobileParty.MainParty,
    party.NavigationCapability,
    false);
                }
                catch (Exception ex)
                {
                    BanditLog.Log(
                        "[BanditFollowers] Follow order failed for " +
                        id + ": " + ex);
                }
            }
        }

        private void ConfirmReleaseAll()
        {
            if (!CanUseSystem())
                return;

            InformationManager.ShowInquiry(
                new InquiryData(
                    BBText.S(
                        "bb_followers_release_title",
                        "Release Followers"),
                    BBText.S(
                        "bb_followers_release_confirm",
                        "Release all bandit parties from your orders?"),
                    true,
                    true,
                    BBText.S(
                        "bb_followers_release_yes",
                        "Release"),
                    BBText.S(
                        "bb_followers_cancel",
                        "Cancel"),
                    ReleaseAll,
                    null));
        }

        private void ReleaseAll()
        {
            if (!CanUseSystem())
                return;

            foreach (string id in _followerPartyIds.ToList())
            {
                MobileParty party = FindParty(id);

                if (party == null ||
                    !party.IsActive ||
                    party.MapEvent != null ||
                    party.SiegeEvent != null ||
                    party.Army != null)
                {
                    continue;
                }

                try
                {
                    // Stop the current escort order. Normal AI may choose
                    // another behavior afterwards.
                    party.SetMoveModeHold();
                }
                catch (Exception ex)
                {
                    BanditLog.Log(
                        "[BanditFollowers] Release order failed for " +
                        id + ": " + ex);
                }
            }

            _followerPartyIds.Clear();
            ClearCurrentOrder();
            Message(
                "bb_followers_released",
                "Bandit followers have been released.");
        }

        private void CleanupFollowerIds()
        {
            if (_followerPartyIds == null)
            {
                _followerPartyIds = new List<string>();
                return;
            }

            // Remove duplicates and parties that no longer exist.
            _followerPartyIds = _followerPartyIds
                .Where(id => !string.IsNullOrEmpty(id))
                .Distinct()
                .Where(id =>
                {
                    MobileParty party = FindParty(id);

                    return party != null &&
                           party.IsActive &&
                           party.LeaderHero != null &&
                           party.LeaderHero.IsAlive &&
                           !party.LeaderHero.IsPrisoner;
                })
                .ToList();
        }

        private bool IsEligibleNewFollower(
            MobileParty party,
            HashSet<MobileParty> fourberieFollowers)
        {
            if (party == null ||
                string.IsNullOrEmpty(party.StringId) ||
                _followerPartyIds.Contains(party.StringId))
            {
                return false;
            }

            if (!IsValidTrackedFollower(
                    party,
                    fourberieFollowers))
            {
                return false;
            }

            return party.Army == null &&
                   party.MapEvent == null &&
                   party.SiegeEvent == null &&
                   !party.IsDisbanding;
        }

        private static bool IsValidTrackedFollower(
            MobileParty party,
            HashSet<MobileParty> fourberieFollowers)
        {
            if (party == null ||
                party == MobileParty.MainParty ||
                !party.IsActive ||
                !party.IsBandit ||
                party.Ai == null ||
                party.LeaderHero == null ||
                !party.LeaderHero.IsAlive ||
                party.LeaderHero.IsPrisoner ||
                party.MapFaction == null ||
                MobileParty.MainParty == null ||
                MobileParty.MainParty.MapFaction == null)
            {
                return false;
            }

            if (fourberieFollowers == null ||
                fourberieFollowers.Contains(party))
            {
                return false;
            }

            BanditLeaderBehavior leaders =
                BanditLeaderBehavior.Current;

            if (leaders == null ||
                leaders._banditLeaders == null ||
                !leaders._banditLeaders.Contains(party.LeaderHero))
            {
                return false;
            }

            try
            {
                return MobileParty.MainParty.MapFaction
                    .GetStanceWith(party.MapFaction)
                    .IsNeutral;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[BanditFollowers] Neutrality check failed: " + ex);
                return false;
            }
        }

        private static bool TryGetFourberieFollowers(
            out HashSet<MobileParty> followers)
        {
            followers = null;

            try
            {
                Type behaviorType = AppDomain.CurrentDomain
                    .GetAssemblies()
                    .Select(a => a.GetType(
                        "Fourberie.FourberieBehavior",
                        false))
                    .FirstOrDefault(t => t != null);

                if (behaviorType == null)
                    return false;

                FieldInfo field = behaviorType.GetField(
                    "_banditsFollowers",
                    BindingFlags.Static |
                    BindingFlags.Public |
                    BindingFlags.NonPublic);

                if (field == null)
                    return false;

                var list = field.GetValue(null)
                    as IEnumerable<MobileParty>;

                if (list == null)
                    return false;

                followers = new HashSet<MobileParty>(
                    list.Where(p => p != null));

                return true;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[BanditFollowers] Fourberie list read failed: " + ex);
                return false;
            }
        }

        private static MobileParty FindParty(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            return MobileParty.All.FirstOrDefault(
                p => p != null && p.StringId == id);
        }

        private static bool CanUseSystemSilently()
        {
            var settings = BetterBanditsSettings.Instance;

            return settings != null &&
                   settings.ModEnabled &&
                   Campaign.Current != null &&
                   MobileParty.MainParty != null &&
                   Hero.MainHero != null &&
                   !Hero.MainHero.IsPrisoner &&
                   IndependentArmyMapBarMixin.IsFourberieActive();
        }

        private static bool CanUseSystem()
        {
            if (!CanUseSystemSilently())
            {
                Message(
                    "bb_followers_unavailable",
                    "Bandit followers are unavailable right now.");
                return false;
            }

            if (!(GameStateManager.Current?.ActiveState is MapState))
            {
                Message(
                    "bb_followers_map_only",
                    "Bandit follower orders are available on the campaign map.");
                return false;
            }

            return true;
        }

        private static void Message(string id, string fallback)
        {
            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(id, fallback)));
        }
    }
}