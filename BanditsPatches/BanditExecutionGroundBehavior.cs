using BetterBandits;
using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.SceneInformationPopupTypes;
using TaleWorlds.Core;
using TaleWorlds.Library;

public class BanditExecutionGroundBehavior : CampaignBehaviorBase
{
    // Influence remains based on the leader's level.
    private const float InfluenceBase = 2f;
    private const float InfluencePerLevel = 0.15f;

    // Leader StringId -> party strength recorded before battle.
    private Dictionary<string, float> _leaderPartyStrength =
        new Dictionary<string, float>();

    // Reward reports waiting for the execution scene to close.
    private List<string> _executionReports = new List<string>();

    // Runtime UI state; the report stays in the list until acknowledged.
    private bool _executionReportShowing;

    public override void RegisterEvents()
    {
        CampaignEvents.OnSessionLaunchedEvent
            .AddNonSerializedListener(this, OnSessionLaunched);

        CampaignEvents.MapEventStarted
            .AddNonSerializedListener(this, OnMapEventStarted);
    }

    public override void SyncData(IDataStore dataStore)
    {
        dataStore.SyncData(
            "BetterBandits_ExecutionLeaderPartyStrength",
            ref _leaderPartyStrength);

        if (_leaderPartyStrength == null)
            _leaderPartyStrength = new Dictionary<string, float>();

        dataStore.SyncData(
    "BetterBandits_ExecutionReports",
    ref _executionReports);

        if (_executionReports == null)
            _executionReports = new List<string>();
    }

    private void OnSessionLaunched(CampaignGameStarter starter)
    {
        starter.AddGameMenuOption(
            "town",
            "bb_execution_ground",
            "{=bb_exec_ground}Public execution ground",
            args =>
            {
                if (FindCandidates().Count == 0)
                    return false;

                args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                return true;
            },
            args => ShowPicker(),
            false,
            5);
    }

    // Record the strength while the leader is still with their party.
    private void OnMapEventStarted(
        MapEvent mapEvent,
        PartyBase attacker,
        PartyBase defender)
    {
        try
        {
            if (mapEvent == null)
                return;

            foreach (PartyBase party in mapEvent.InvolvedParties)
            {
                MobileParty mobileParty = party?.MobileParty;
                Hero leader = mobileParty?.LeaderHero;

                if (mobileParty == null || !mobileParty.IsBandit)
                    continue;

                if (!IsBanditLeaderHero(leader))
                    continue;

                float strength = party.EstimatedStrength;

                if (float.IsNaN(strength) ||
                    float.IsInfinity(strength) ||
                    strength <= 0f)
                {
                    continue;
                }

                _leaderPartyStrength[leader.StringId] = strength;

                BanditLog.Log(
                    "[Execution] Recorded party strength for " +
                    leader.StringId + ": " + strength);
            }
        }
        catch (Exception e)
        {
            BanditLog.Log("[Execution] strength snapshot failed: " + e);
        }
    }

    private static bool IsBanditLeaderHero(Hero h)
    {
        return h != null &&
               h.Clan != null &&
               h.Clan.IsBanditFaction;
    }

    private static bool IsValidCandidate(Hero h)
    {
        if (h == null || !h.IsAlive)
            return false;

        if (!h.IsPrisoner ||
            h.PartyBelongedToAsPrisoner != PartyBase.MainParty)
        {
            return false;
        }

        if (!IsBanditLeaderHero(h))
            return false;

        // Wanted leaders are handed over through the bounty system.
        if (BanditBountyBehavior.IsWantedLeader(h))
            return false;

        return true;
    }

    private static List<Hero> FindCandidates()
    {
        var result = new List<Hero>();
        var roster = MobileParty.MainParty?.PrisonRoster;

        if (roster == null)
            return result;

        foreach (var el in roster.GetTroopRoster())
        {
            Hero hero = el.Character?.HeroObject;

            if (!IsValidCandidate(hero))
                continue;

            result.Add(hero);
        }

        return result;
    }

    private static int GetInfluenceReward(Hero hero)
    {
        int level = Math.Max(1, hero.Level);

        return (int)Math.Round(
            InfluenceBase + level * InfluencePerLevel);
    }

    private int RollRenownReward(Hero hero)
    {
        float strength;

        if (hero == null ||
            !_leaderPartyStrength.TryGetValue(hero.StringId, out strength) ||
            strength <= 0f ||
            float.IsNaN(strength) ||
            float.IsInfinity(strength))
        {
            // Fallback for old prisoners or missed snapshots: 2–4 renown.
            return MBRandom.RandomInt(2, 5);
        }

        // Stronger parties provide a higher base reward.
        double baseReward = 2.0 + Math.Sqrt(strength) * 0.8;

        // Random multiplier between 0.75 and 1.25.
        double randomMultiplier = 0.75 + MBRandom.RandomFloat * 0.5;

        int reward = (int)Math.Round(baseReward * randomMultiplier);

        // Keep the reward within a reasonable range.
        return Math.Max(1, Math.Min(30, reward));
    }

    private void ShowPicker()
    {
        var list = FindCandidates();

        if (list.Count == 0)
            return;

        var elements = list.Select(hero =>
        {
            int influence = GetInfluenceReward(hero);
            string name = hero.Name != null
                ? hero.Name.ToString()
                : "?";

            // Renown is intentionally hidden until after execution.
            return new InquiryElement(
                hero,
                name,
                null,
                true,
                BBText.S(
                "bb_exec_picker_hint",
                "Execute {HERO} before the townsfolk.",
                ("HERO", name)));
        }).ToList();

        MBInformationManager.ShowMultiSelectionInquiry(
            new MultiSelectionInquiryData(
                BBText.S("bb_exec_title", "Public Execution"),
                BBText.S(
                    "bb_exec_picker_description",
                    "Choose the bandit leader to execute before the townsfolk."),
                elements,
                true,
                1,
                1,
                BBText.S("bb_exec_execute", "Execute"),
                BBText.S("bb_exec_cancel", "Cancel"),
                selected =>
                {
                    Hero hero = selected != null
                        ? selected.FirstOrDefault()?.Identifier as Hero
                        : null;

                    GameMenu.SwitchToMenu("town");

                    if (hero != null)
                        ShowExecutionScene(hero);
                },
                cancelled => { }));
    }

    private void ShowExecutionScene(Hero hero)
    {
        try
        {
            if (!IsValidCandidate(hero))
                return;

            MBInformationManager.ShowSceneNotification(
                HeroExecutionSceneNotificationData.CreateForPlayerExecutingHero(
                    hero,
                    () => ExecuteAfterConfirmation(hero)));
        }
        catch (Exception e)
        {
            // Do not execute silently if the scene fails to open.
            BanditLog.Log("[Execution] scene failed: " + e);

            InformationManager.DisplayMessage(new InformationMessage(
                BBText.S(
                "bb_exec_scene_failed",
                "The execution scene could not be opened."),
                Color.FromUint(0xFFFF0000)));
        }
    }
    public void TickExecutionReports()
    {
        if (_executionReports == null ||
            _executionReports.Count == 0 ||
            _executionReportShowing)
        {
            return;
        }

        // Wait until the execution scene has closed.
        bool? sceneActive =
            MBInformationManager.GetIsAnySceneNotificationActive();

        if (sceneActive != false)
            return;

        string report = _executionReports[0];

        // When popups are disabled, show a colored one-line message instead.
        if (!BanditNotifier.PopupsEnabled)
        {
            string oneLine = report
                .Replace("\r", "")
                .Replace("\n", " ");

            BanditNotifier.Message(
                BBText.S(
                "bb_exec_notification",
                "Public Execution: {REPORT}",
                ("REPORT", oneLine)),
                BanditNotifier.ExecutionColor);

            _executionReports.RemoveAt(0);
            return;
        }

        // Do not overlap another inquiry.
        if (InformationManager.IsAnyInquiryActive())
            return;

        _executionReportShowing = true;

        try
        {
            InformationManager.ShowInquiry(new InquiryData(
                BBText.S("bb_exec_title", "Public Execution"),
                report,
                true,
                false,
                BBText.S("bb_exec_continue", "Continue"),
                "",
                () =>
                {
                    _executionReports.Remove(report);
                    _executionReportShowing = false;
                },
                null));
        }
        catch (Exception e)
        {
            _executionReportShowing = false;
            BanditLog.Log("[Execution] report popup failed: " + e);
        }
    }
    private void ExecuteAfterConfirmation(Hero hero)
    {
        try
        {
            // Recheck because the scene opens asynchronously.
            if (!IsValidCandidate(hero))
                return;

            string name = hero.Name != null
                ? hero.Name.ToString()
                : "?";

            int influence = GetInfluenceReward(hero);

            // The kill happens after the scene's action is confirmed.
            KillCharacterAction.ApplyByExecution(
                hero,
                Hero.MainHero,
                true);

            // Do not grant rewards if the execution did not kill the hero.
            if (!hero.IsDead)
            {
                BanditLog.Log(
                    "[Execution] no reward: hero is not dead: " +
                    hero.StringId);
                return;
            }

            int renown = RollRenownReward(hero);

            GainRenownAction.Apply(Hero.MainHero, renown, false);

            if (Clan.PlayerClan != null)
                ChangeClanInfluenceAction.Apply(Clan.PlayerClan, influence);

            _leaderPartyStrength.Remove(hero.StringId);

            string influenceText = Clan.PlayerClan != null
                ? BBText.S(
                    "bb_exec_influence_reward",
                    "+{INFLUENCE} Influence",
                    ("INFLUENCE", influence.ToString()))
                : BBText.S(
                    "bb_exec_no_clan",
                    "Influence was not awarded because you have no clan.");

            _executionReports.Add(
                BBText.S(
                    "bb_exec_report",
                    "{HERO} was executed before the townsfolk.\n\n" +
                    "Rewards:\n" +
                    "+{RENOWN} Renown\n" +
                    "{INFLUENCE}",
                    ("HERO", name),
                    ("RENOWN", renown.ToString()),
                    ("INFLUENCE", influenceText)));

            BanditLog.Log(
                "[Execution] " + name +
                " executed: +" + renown +
                " renown, +" + influence + " influence");
        }
        catch (Exception e)
        {
            BanditLog.Log("[Execution] failed: " + e);
        }
    }
}