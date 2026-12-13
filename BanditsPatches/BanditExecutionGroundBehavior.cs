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
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core.ImageIdentifiers;
public class BanditExecutionGroundBehavior : CampaignBehaviorBase
{
    // Influence remains based on the leader's level.
    private const float InfluenceBase = 2f;
    private const float InfluencePerLevel = 0.15f;
    private const string PartyExecutionReportPrefix =
    "\u001FBBP_PARTY_EXECUTION\u001F";
    // Leader StringId -> party strength recorded before battle.
    private Dictionary<string, float> _leaderPartyStrength =
        new Dictionary<string, float>();
    private int _executionReportGeneration;
    private DateTime _executionReportMissingSinceUtc = DateTime.MinValue;
    // Reward reports waiting for the execution scene to close.
    private List<string> _executionReports = new List<string>();

    // Runtime UI state; the report stays in the list until acknowledged.
    private bool _executionReportShowing;
    private bool _executionMenuRefreshPending;
    private string _lastExecutionReportState;
    private string _lastExecutionUiState;
    private static ImageIdentifier BuildExecutionPortrait(Hero hero)
    {
        try
        {
            if (hero?.CharacterObject == null)
                return null;

            Equipment source = hero.CharacterObject.Equipment;

            if (source == null)
            {
                return new CharacterImageIdentifier(
                    CharacterCode.CreateFrom(hero.CharacterObject));
            }

            // نسخة للصورة فقط؛ لا نغيّر معدات الشخصية الفعلية.
            Equipment portraitEquipment = new Equipment(source);

            // إزالة الخوذة من الصورة حتى يظهر الوجه.
            portraitEquipment[EquipmentIndex.Head] =
                EquipmentElement.Invalid;

            CharacterCode code = CharacterCode.CreateFrom(
                hero.CharacterObject,
                portraitEquipment);

            return new CharacterImageIdentifier(code);
        }
        catch (Exception ex)
        {
            BanditLog.Log(
                "[Execution] Portrait creation failed: " + ex);

            // إن تعذر إنشاء الصورة، تبقى قائمة الاختيار متاحة.
            return null;
        }
    }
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
                BuildExecutionPortrait(hero),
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
    public void ShowPartyExecutionConfirmation(Hero hero, Action onExecuted)
    {
        try
        {
            // Includes the existing wanted-leader exclusion.
            if (!IsValidCandidate(hero))
            {
                InformationManager.DisplayMessage(
                    new InformationMessage(
                        BBText.S("bb_exec_party_invalid", "This prisoner cannot be executed through this option."),
                        Color.FromUint(0xFFFF0000)));

                return;
            }

            string name = hero.Name != null
                ? hero.Name.ToString()
                : "?";

            InformationManager.ShowInquiry(
                new InquiryData(
                    BBText.S("bb_exec_party_title", "Execute Bandit Leader"),
                    BBText.S(
                    "bb_exec_party_confirm",
                    "Execute {HERO} with your party?",
                    ("HERO", name)),
                    true,
                    true,
                    BBText.S("bb_exec_execute", "Execute"),
                    BBText.S("bb_exec_cancel", "Cancel"),
                    () =>
                    {
                        try
                        {
                            // Recheck after the confirmation window.
                            if (!IsValidCandidate(hero))
                                return;

                            // Protect this particular scene callback from
                            // accidentally executing twice.
                            bool callbackUsed = false;

                            MBInformationManager.ShowSceneNotification(
                                HeroExecutionSceneNotificationData
                                    .CreateForPlayerExecutingHero(
                                        hero,
                                        () =>
                                        {
                                            if (callbackUsed)
                                                return;

                                            callbackUsed = true;

                                            // The existing method rechecks the
                                            // prisoner and awards the party reward.
                                            ExecuteAfterConfirmation(hero, true);
                                            if (hero.IsDead && onExecuted != null)
                                                onExecuted();
                                        }));
                        }
                        catch (Exception e)
                        {
                            BanditLog.Log(
                                "[PartyExecution] scene failed: " + e);

                            InformationManager.DisplayMessage(
                                new InformationMessage(
                                    BBText.S("bb_exec_scene_failed", "The execution scene could not be opened."),
                                    Color.FromUint(0xFFFF0000)));
                        }
                    },
                    () => { }));
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[PartyExecution] confirmation failed: " + e);

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S("bb_exec_confirmation_failed", "The execution confirmation could not be opened."),
                    Color.FromUint(0xFFFF0000)));
        }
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
        bool hasReports =
            _executionReports != null &&
            _executionReports.Count > 0;

        if (!hasReports &&
            !_executionMenuRefreshPending &&
            !_executionReportShowing)
        {
            return;
        }

        // Wait until the execution scene is closed.
        bool? sceneActive =
            MBInformationManager.GetIsAnySceneNotificationActive();

        if (sceneActive != false)
            return;

        bool inquiryActive = InformationManager.IsAnyInquiryActive();

        // Keep the existing town-menu refresh behavior.
        if (_executionMenuRefreshPending && !inquiryActive)
        {
            try
            {
                var campaign = Campaign.Current;
                var context = campaign != null
                    ? campaign.CurrentMenuContext
                    : null;

                if (context != null &&
                    context.GameMenu != null &&
                    context.GameMenu.StringId == "town")
                {
                    var handlerProperty = context.GetType().GetProperty(
                        "Handler",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.Public |
                        System.Reflection.BindingFlags.NonPublic);

                    object handler = handlerProperty != null
                        ? handlerProperty.GetValue(context, null)
                        : null;

                    if (handler != null)
                    {
                        campaign.GameMenuManager.RefreshMenuOptions(context);
                        _executionMenuRefreshPending = false;

                        BanditLog.Log(
                            "[ExecutionDiag] town menu refreshed; candidates=" +
                            FindCandidates().Count);
                    }
                }
            }
            catch (Exception e)
            {
                BanditLog.Log(
                    "[ExecutionDiag] menu refresh failed: " + e);

                _executionMenuRefreshPending = false;
            }
        }

        // A report popup is already open.
        if (_executionReportShowing)
        {
            if (inquiryActive)
            {
                _executionReportMissingSinceUtc = DateTime.MinValue;
                return;
            }

            // If the inquiry was closed externally without its callback,
            // release our popup slot and keep the report for another attempt.
            if (_executionReportMissingSinceUtc == DateTime.MinValue)
            {
                _executionReportMissingSinceUtc = DateTime.UtcNow;
                return;
            }

            if ((DateTime.UtcNow - _executionReportMissingSinceUtc)
                .TotalSeconds < 3.0)
            {
                return;
            }

            _executionReportShowing = false;
            _executionReportMissingSinceUtc = DateTime.MinValue;
            _executionReportGeneration++;

            PopupQueue.Done();

            BanditLog.Log(
                "[ExecutionDiag] Report inquiry disappeared; " +
                "the report remains queued.");

            return;
        }

        if (_executionReports == null ||
            _executionReports.Count == 0)
        {
            return;
        }

        string storedReport = _executionReports[0];

        bool isPartyReport = storedReport.StartsWith(
            PartyExecutionReportPrefix,
            StringComparison.Ordinal);

        string report = isPartyReport
            ? storedReport.Substring(PartyExecutionReportPrefix.Length)
            : storedReport;

        string title = isPartyReport
            ? BBText.S("bb_exec_party_report_title", "Party Execution")
            : BBText.S("bb_exec_title", "Public Execution");

        // Popups disabled: use the existing colored message.
        if (!BanditNotifier.PopupsEnabled)
        {
            string oneLine = report
                .Replace("\r", "")
                .Replace("\n", " ");

            InformationManager.DisplayMessage(
                new InformationMessage(
                    title + ": " + oneLine,
                    Color.FromUint(BanditNotifier.ExecutionColor)));

            _executionReports.RemoveAt(0);

            BanditLog.Log(
                "[ExecutionDiag] report shown as message.");

            return;
        }

        // Do not cover another inquiry or another BBP popup.
        if (inquiryActive || !PopupQueue.TryBegin())
            return;

        _executionReportShowing = true;
        _executionReportMissingSinceUtc = DateTime.MinValue;

        int generation = ++_executionReportGeneration;

        try
        {
            InformationManager.ShowInquiry(
                new InquiryData(
                    title,
                    report,
                    true,
                    false,
                    BBText.S("bb_exec_great", "Great!"),
                    null,
                    () =>
                    {
                        // Ignore a callback from an old or abandoned inquiry.
                        if (!_executionReportShowing ||
                            generation != _executionReportGeneration)
                        {
                            return;
                        }

                        // Remove only the report that was displayed.
                        if (_executionReports != null)
                            _executionReports.Remove(storedReport);

                        _executionReportShowing = false;
                        _executionReportMissingSinceUtc = DateTime.MinValue;
                        _executionReportGeneration++;

                        PopupQueue.Done();

                        BanditLog.Log(
                            "[ExecutionDiag] report popup acknowledged.");
                    },
                    null),
                true);

            BanditLog.Log(
                "[ExecutionDiag] report popup requested.");
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[ExecutionDiag] report popup failed: " + e);

            // If showing the popup fails, display the report as a message
            // rather than losing the reward notification.
            if (_executionReportShowing &&
                generation == _executionReportGeneration)
            {
                _executionReportShowing = false;
                _executionReportMissingSinceUtc = DateTime.MinValue;
                _executionReportGeneration++;

                PopupQueue.Done();

                string oneLine = report
                    .Replace("\r", "")
                    .Replace("\n", " ");

                InformationManager.DisplayMessage(
                    new InformationMessage(
                        title + ": " + oneLine,
                        Color.FromUint(BanditNotifier.ExecutionColor)));

                if (_executionReports != null)
                    _executionReports.Remove(storedReport);
            }
        }
    }
    private static int GetPartyExecutionReward(int cityReward)
    {
        return Math.Max(0, cityReward / 4);
    }
    private void ExecuteAfterConfirmation(Hero hero, bool fromParty = false)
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
            if (fromParty)
                influence = GetPartyExecutionReward(influence);
            // The kill happens after the scene's action is confirmed.
            // Party-screen executions must go through the party screen's
            // own command so it can update its lists and initial snapshot.
            if (fromParty)
            {
                PartyState partyState =
                    GameStateManager.Current?.ActiveState as PartyState;

                PartyScreenLogic logic = partyState?.PartyScreenLogic;

                var character = hero.CharacterObject;

                if (logic == null ||
                    character == null ||
                    logic.RightOwnerParty != PartyBase.MainParty)
                {
                    BanditLog.Log(
                        "[PartyExecution] Party screen is no longer available.");
                    return;
                }

                var side = PartyScreenLogic.PartyRosterSide.Right;
                var type = PartyScreenLogic.TroopType.Prisoner;

                var screenRoster = logic.GetRoster(side, type);
                var mainRoster = MobileParty.MainParty?.PrisonRoster;

                // Only continue when the screen is using the player's real
                // prisoner roster, not a separate or temporary roster.
                if (screenRoster == null ||
                    mainRoster == null ||
                    !ReferenceEquals(screenRoster, mainRoster) ||
                    logic.CurrentData == null ||
                    !ReferenceEquals(
                        logic.CurrentData.RightPrisonerRoster,
                        screenRoster) ||
                    screenRoster.GetTroopCount(character) != 1)
                {
                    BanditLog.Log(
                        "[PartyExecution] Prisoner roster is not in the expected state.");
                    return;
                }

                // Check that the screen's initial snapshot contains this prisoner.
                // The game's execution command is expected to update this snapshot.
                var initialField = HarmonyLib.AccessTools.Field(
                    typeof(PartyScreenLogic),
                    "_initialData");

                var initialData = initialField != null
                    ? initialField.GetValue(logic) as PartyScreenData
                    : null;

                if (initialData == null ||
                    initialData.RightPrisonerRoster == null ||
                    ReferenceEquals(initialData.RightPrisonerRoster, screenRoster) ||
                    initialData.RightPrisonerRoster.GetTroopCount(character) != 1)
                {
                    BanditLog.Log(
                        "[PartyExecution] Initial prisoner snapshot is not valid.");
                    return;
                }

                var command = new PartyScreenLogic.PartyCommand();

                command.FillForExecuteTroop(side, type, character);

                if (!logic.ValidateCommand(command))
                {
                    BanditLog.Log(
                        "[PartyExecution] Game rejected the execution command.");
                    return;
                }

                // This command performs the execution itself.
                // Do not call KillCharacterAction again for this hero.
                if (!BanditPartyBloodFeudGuard.IsInstalled())
                {
                    BanditLog.Log(
                        "[PartyExecution] Execution cancelled: " +
                        "blood feud guard is not installed.");

                    InformationManager.DisplayMessage(
                        new InformationMessage(
                            "Execution could not proceed safely. Check the mod log.",
                            Color.FromUint(0xFFFF0000)));

                    return;
                }

                Hero previousVictim = BanditPartyBloodFeudGuard.CurrentVictim;
                BanditPartyBloodFeudGuard.CurrentVictim = hero;

                try
                {
                    // The game's command performs the execution and should
                    // update the party screen.
                    logic.AddCommand(command);
                }
                finally
                {
                    BanditPartyBloodFeudGuard.CurrentVictim = previousVictim;
                }
            }
            else
            {
                // Use the same scoped protection as party executions.
                if (!BanditPartyBloodFeudGuard.IsInstalled())
                {
                    BanditLog.Log(
                        "[Execution] Town execution cancelled: " +
                        "blood feud guard is not installed.");

                    InformationManager.DisplayMessage(
                        new InformationMessage(
                            "Execution could not proceed safely. Check the mod log.",
                            Color.FromUint(0xFFFF0000)));

                    return;
                }

                Hero previousVictim = BanditPartyBloodFeudGuard.CurrentVictim;
                BanditPartyBloodFeudGuard.CurrentVictim = hero;

                try
                {
                    KillCharacterAction.ApplyByExecution(
                        hero,
                        Hero.MainHero,
                        true);
                }
                finally
                {
                    BanditPartyBloodFeudGuard.CurrentVictim = previousVictim;
                }
            }

            // Do not grant rewards if the execution did not kill the hero.
            if (!hero.IsDead)
            {
                BanditLog.Log(
                    "[Execution] no reward: hero is not dead: " +
                    hero.StringId);
                return;
            }
            if (!fromParty)
                _executionMenuRefreshPending = true;
            BanditLog.Log("[Execution] confirmed dead: " + hero.StringId);
            int renown = RollRenownReward(hero);
            if (fromParty)
                renown = GetPartyExecutionReward(renown);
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

            if (fromParty)
            {
                _executionReports.Add(
                PartyExecutionReportPrefix + BBText.S(
                        "bb_exec_party_report",
                        "{HERO} was executed by your party.\n\n" +
                        "Rewards:\n" +
                        "+{RENOWN} Renown\n" +
                        "{INFLUENCE}",
                        ("HERO", name),
                        ("RENOWN", renown.ToString()),
                        ("INFLUENCE", influenceText)));
            }
            else
            {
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
            }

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