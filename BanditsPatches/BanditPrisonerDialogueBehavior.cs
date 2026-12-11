using BetterBandits;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Conversation.Persuasion;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

public class BanditPrisonerDialogueBehavior : CampaignBehaviorBase
{
    private const int DialoguePriority = 1000;

    // StringIds of leaders whose persuasion attempt has been used.
    private List<string> _attemptedLeaderIds = new List<string>();

    // Actions waiting until the player returns to the map.
    private List<string> _pendingRecruitIds = new List<string>();
    private List<string> _pendingReleaseIds = new List<string>();
    // These flags are temporary and are not saved.
    private bool _returnToMapAfterRecruitment;
    private bool _autoExitAttempted;

    // Current conversation state.
    private PersuasionOptionArgs[] _banditPersuasionOptions;
    private string _banditPersuasionHeroId;
    private bool _banditPersuasionRunning;

    // 0 to 3 are the four argument rounds.
    // 4 means all rounds have been used.
    private int _banditPersuasionStage;

    private static string _lastPrisonerStartDiag;

    // Used only to identify this mod's persuasion options
    // in the scoped Harmony patch below.
    internal static readonly HashSet<PersuasionOptionArgs>
        ActiveBanditPersuasionOptions =
            new HashSet<PersuasionOptionArgs>();

    internal static bool ActiveBanditPersuasionIsWanted;

    // One generated chance per option, stable for the current session.
    internal static readonly Dictionary<PersuasionOptionArgs, float>
        ActiveBanditPersuasionChances =
            new Dictionary<PersuasionOptionArgs, float>();

    private static readonly string[] BanditArgumentTexts =
    {
        // Round 1
        "{=bb_persuasion_argument_1}" +
        "You have a chance to earn an honest name.",

        "{=bb_persuasion_argument_2}" +
        "I know how people survive on the roads. Your skills need not go to waste.",

        "{=bb_persuasion_argument_3}" +
        "Stand with me and you will have allies instead of enemies.",

        "{=bb_persuasion_argument_4}" +
        "You know where this road ends. There is more to gain by joining me.",

        // Round 2
        "{=bb_persuasion_argument_5}" +
        "You deserve more than a life spent looking over your shoulder.",

        "{=bb_persuasion_argument_6}" +
        "You know these roads. That knowledge could be valuable to me.",

        "{=bb_persuasion_argument_7}" +
        "Fight beside us, and your courage will be remembered.",

        "{=bb_persuasion_argument_8}" +
        "There is better coin to be made with me than against me.",

        // Round 3
        "{=bb_persuasion_argument_9}" +
        "Everyone deserves a chance to choose a different path.",

        "{=bb_persuasion_argument_10}" +
        "A skilled leader knows when it is time to change sides.",

        "{=bb_persuasion_argument_11}" +
        "My companions will judge you by what you do from now on.",

        "{=bb_persuasion_argument_12}" +
        "Stay my enemy and you gain nothing. Join me and you may prosper.",

        // Round 4
        "{=bb_persuasion_argument_13}" +
        "Come with me. Your past need not decide your future.",

        "{=bb_persuasion_argument_14}" +
        "You have survived this long by knowing which chances to take.",

        "{=bb_persuasion_argument_15}" +
        "Give me your word, and I will give you a place among us.",

        "{=bb_persuasion_argument_16}" +
        "This is your opportunity to turn a defeat into a new beginning."
    };

    public override void RegisterEvents()
    {
        CampaignEvents.OnSessionLaunchedEvent
            .AddNonSerializedListener(this, OnSessionLaunched);

        CampaignEvents.TickEvent
            .AddNonSerializedListener(this, OnTick);
    }

    public override void SyncData(IDataStore dataStore)
    {
        dataStore.SyncData(
            "BetterBandits_RecruitAttempts",
            ref _attemptedLeaderIds);

        dataStore.SyncData(
            "BetterBandits_PendingRecruitments",
            ref _pendingRecruitIds);

        dataStore.SyncData(
            "BetterBandits_PendingReleases",
            ref _pendingReleaseIds);

        if (_attemptedLeaderIds == null)
            _attemptedLeaderIds = new List<string>();

        if (_pendingRecruitIds == null)
            _pendingRecruitIds = new List<string>();

        if (_pendingReleaseIds == null)
            _pendingReleaseIds = new List<string>();
    }

    private static bool CheckPrisonerStart()
    {
        try
        {
            Hero hero = Hero.OneToOneConversationHero;
            BanditLeaderBehavior behavior = BanditLeaderBehavior.Current;

            bool alive = hero != null && hero.IsAlive;
            bool prisoner = hero != null && hero.IsPrisoner;

            bool heldByPlayer =
                hero != null &&
                hero.PartyBelongedToAsPrisoner == PartyBase.MainParty;

            bool tracked =
                hero != null &&
                behavior != null &&
                behavior.IsTrackedLeader(hero);

            bool result =
                alive &&
                prisoner &&
                heldByPlayer &&
                tracked;

            string diag =
                "hero=" + (hero != null ? hero.StringId : "null") +
                ", context=" +
                    (Campaign.Current != null
                        ? Campaign.Current.CurrentConversationContext.ToString()
                        : "null") +
                ", alive=" + alive +
                ", prisoner=" + prisoner +
                ", heldByPlayer=" + heldByPlayer +
                ", behavior=" + (behavior != null) +
                ", tracked=" + tracked +
                ", result=" + result;

            // Avoid writing the same condition repeatedly.
            if (_lastPrisonerStartDiag != diag)
            {
                _lastPrisonerStartDiag = diag;
                BanditLog.Log("[PrisonerStart] " + diag);
            }

            return result;
        }
        catch (Exception e)
        {
            BanditLog.Log("[PrisonerStart] Condition failed: " + e);
            return false;
        }
    }

    private void StartBanditPersuasion()
    {
        Hero hero = Hero.OneToOneConversationHero;

        if (!CanAttempt(hero) ||
            Campaign.Current == null ||
            Campaign.Current.ConversationManager == null)
        {
            return;
        }

        // This implementation patches DefaultPersuasionModel specifically.
        // Avoid silently showing wrong probabilities with a replacement model.
        if (Campaign.Current.Models.PersuasionModel == null ||
            Campaign.Current.Models.PersuasionModel.GetType() !=
                typeof(DefaultPersuasionModel))
        {
            BanditLog.Log(
                "[BanditPersuasion] Unsupported persuasion model.");

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                        "bb_persuasion_model_unavailable",
                        "Bandit persuasion is unavailable with the current persuasion model."),
                    Color.FromUint(0xFF8800FF)));

            return;
        }

        if (ConversationManager.GetPersuasionIsActive())
        {
            BanditLog.Log(
                "[BanditPersuasion] Another persuasion is already active.");
            return;
        }

        bool wanted = BanditBountyBehavior.IsWantedLeader(hero);

        if (wanted)
        {
            int gold;
            string townId;

            if (BanditBountyBehavior.Current == null ||
                !BanditBountyBehavior.Current.TryGetRecruitBounty(
                    hero,
                    out gold,
                    out townId))
            {
                return;
            }
        }

        try
        {
            _banditPersuasionStage = 0;

            _banditPersuasionOptions =
                new PersuasionOptionArgs[BanditArgumentTexts.Length];

            for (int i = 0; i < BanditArgumentTexts.Length; i++)
            {
                int position = i % 4;

                if (position == 0)
                {
                    _banditPersuasionOptions[i] =
                        new PersuasionOptionArgs(
                            DefaultSkills.Charm,
                            DefaultTraits.Mercy,
                            TraitEffect.Positive,
                            PersuasionArgumentStrength.Normal,
                            true,
                            new TextObject(BanditArgumentTexts[i]));
                }
                else if (position == 1)
                {
                    _banditPersuasionOptions[i] =
                        new PersuasionOptionArgs(
                            DefaultSkills.Roguery,
                            DefaultTraits.Calculating,
                            TraitEffect.Positive,
                            PersuasionArgumentStrength.Normal,
                            true,
                            new TextObject(BanditArgumentTexts[i]));
                }
                else if (position == 2)
                {
                    _banditPersuasionOptions[i] =
                        new PersuasionOptionArgs(
                            DefaultSkills.Charm,
                            DefaultTraits.Honor,
                            TraitEffect.Positive,
                            PersuasionArgumentStrength.Normal,
                            true,
                            new TextObject(BanditArgumentTexts[i]));
                }
                else
                {
                    _banditPersuasionOptions[i] =
                        new PersuasionOptionArgs(
                            DefaultSkills.Roguery,
                            DefaultTraits.Calculating,
                            TraitEffect.Positive,
                            PersuasionArgumentStrength.Normal,
                            true,
                            new TextObject(BanditArgumentTexts[i]));
                }
            }

            ActiveBanditPersuasionOptions.Clear();
            ActiveBanditPersuasionChances.Clear();

            Hero player = Hero.MainHero;

            if (player == null)
            {
                throw new InvalidOperationException(
                    "The player hero is unavailable.");
            }

            int charm = Math.Max(
                0,
                Math.Min(
                    300,
                    player.GetSkillValue(DefaultSkills.Charm)));

            int roguery = Math.Max(
                0,
                Math.Min(
                    300,
                    player.GetSkillValue(DefaultSkills.Roguery)));

            float baseChance = wanted ? 0.08f : 0.03f;
            float maxChance = wanted ? 0.67f : 0.61f;

            for (int i = 0; i < _banditPersuasionOptions.Length; i++)
            {
                PersuasionOptionArgs option =
                    _banditPersuasionOptions[i];

                // Positions 0 and 2 use Charm.
                // Positions 1 and 3 use Roguery.
                int position = i % 4;
                bool charmOption = position == 0 || position == 2;

                float skillBonus = charmOption
                    ? charm * 0.0012f + roguery * 0.0008f
                    : roguery * 0.0012f + charm * 0.0008f;

                // An additional random 0–10 percentage points per argument.
                float randomBonus = MBRandom.RandomFloat * 0.10f;

                float chance = baseChance + skillBonus + randomBonus;

                chance = Math.Max(
                    baseChance,
                    Math.Min(maxChance, chance));

                ActiveBanditPersuasionOptions.Add(option);
                ActiveBanditPersuasionChances.Add(option, chance);

                BanditLog.Log(
                    "[BanditPersuasion] hero=" + hero.StringId +
                    " option=" + (i + 1) +
                    " chance=" + chance.ToString("0.000"));
            }

            ActiveBanditPersuasionIsWanted = wanted;
            _banditPersuasionHeroId = hero.StringId;

            // Three progress points.
            // Normal success = 1, critical success = 2.
            ConversationManager.StartPersuasion(
                3f,
                1f,
                0f,
                2f,
                1f,
                0f,
                PersuasionDifficulty.Medium);

            _banditPersuasionRunning = true;

            // The attempt is not recorded here.
            // It is recorded when the player chooses an argument.

            // Clean up if the conversation is closed unexpectedly.
            Campaign.Current.ConversationManager.ConversationEndOneShot +=
                EndBanditPersuasion;

            BanditLog.Log(
                "[BanditPersuasion] Started for " +
                hero.StringId +
                ", wanted=" + wanted);
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[BanditPersuasion] Start failed: " + e);

            EndBanditPersuasion();
        }
    }

    private void MarkBanditPersuasionAttempt()
    {
        if (!_banditPersuasionRunning ||
            string.IsNullOrEmpty(_banditPersuasionHeroId))
        {
            return;
        }

        if (!_attemptedLeaderIds.Contains(_banditPersuasionHeroId))
        {
            _attemptedLeaderIds.Add(_banditPersuasionHeroId);

            BanditLog.Log(
                "[BanditPersuasion] Attempt recorded for " +
                _banditPersuasionHeroId);
        }
    }

    private void AdvanceBanditPersuasionStage()
    {
        if (_banditPersuasionRunning &&
            _banditPersuasionStage < 4)
        {
            _banditPersuasionStage++;
        }
    }

    private bool BanditOptionExists(int index)
    {
        return _banditPersuasionRunning &&
               _banditPersuasionOptions != null &&
               index >= 0 &&
               index < _banditPersuasionOptions.Length &&
               _banditPersuasionOptions[index] != null;
    }

    private bool BanditOptionClickable(
        int index,
        out TextObject hint)
    {
        hint = null;

        if (!BanditOptionExists(index))
            return false;

        if (_banditPersuasionOptions[index].IsBlocked)
        {
            hint = new TextObject(
                "{=bb_persuasion_used}" +
                "This argument has already been used.");

            return false;
        }

        return true;
    }

    private bool SetBanditPersuasionReaction()
    {
        if (!_banditPersuasionRunning ||
            !ConversationManager.GetPersuasionIsActive())
        {
            return false;
        }

        var last = ConversationManager
            .GetPersuasionChosenOptions()
            .LastOrDefault();

        if (last == null)
            return false;

        string reaction;

        switch (last.Item2)
        {
            case PersuasionOptionResult.CriticalSuccess:
                reaction =
                    "{=bb_persuasion_react_critical_success}" +
                    "I cannot argue with that.";
                break;

            case PersuasionOptionResult.Success:
                reaction =
                    "{=bb_persuasion_react_success}" +
                    "Perhaps there is truth in what you say.";
                break;

            case PersuasionOptionResult.CriticalFailure:
                reaction =
                    "{=bb_persuasion_react_critical_failure}" +
                    "No. I have heard enough.";
                break;

            default:
                reaction =
                    "{=bb_persuasion_react_failure}" +
                    "I am not convinced.";
                break;
        }

        MBTextManager.SetTextVariable(
            "BB_PERSUASION_REACTION",
            new TextObject(reaction),
            false);

        return true;
    }

    private bool BanditPersuasionSucceeded()
    {
        return _banditPersuasionRunning &&
               ConversationManager.GetPersuasionIsActive() &&
               ConversationManager.GetPersuasionProgressSatisfied();
    }

    private bool BanditPersuasionFailed()
    {
        if (!_banditPersuasionRunning ||
            !ConversationManager.GetPersuasionIsActive() ||
            BanditPersuasionSucceeded())
        {
            return false;
        }

        var last = ConversationManager
            .GetPersuasionChosenOptions()
            .LastOrDefault();

        if (last != null &&
            last.Item2 == PersuasionOptionResult.CriticalFailure)
        {
            return true;
        }

        // Four arguments were chosen without reaching the target.
        return _banditPersuasionStage >= 4;
    }

    private bool BanditPersuasionCanContinue()
    {
        return _banditPersuasionRunning &&
               ConversationManager.GetPersuasionIsActive() &&
               !BanditPersuasionSucceeded() &&
               !BanditPersuasionFailed();
    }

    private void FinishSuccessfulBanditPersuasion()
    {
        string id = _banditPersuasionHeroId;
        Hero hero = Hero.OneToOneConversationHero;

        if (!string.IsNullOrEmpty(id) &&
            hero != null &&
            hero.StringId == id &&
            IsHeldTrackedLeader(hero))
        {
            if (!_pendingRecruitIds.Contains(id))
                _pendingRecruitIds.Add(id);

            // Once the conversation finishes, ask the party screen
            // to close through its normal Done action.
            _returnToMapAfterRecruitment = true;
            _autoExitAttempted = false;

            BanditLog.Log(
                "[BanditPersuasion] Success; recruitment queued: " + id);
        }
        else
        {
            BanditLog.Log(
                "[BanditPersuasion] Success, but prisoner is no longer valid.");
        }

        EndBanditPersuasion();
    }


    // Called from SubModule.OnApplicationTick.
    // It does not require campaign time to advance.
    public void TickPendingRecruitmentsOnFrame()
    {
        if (_pendingRecruitIds == null ||
            _pendingRecruitIds.Count == 0)
        {
            _returnToMapAfterRecruitment = false;
            _autoExitAttempted = false;
            return;
        }

        if (Campaign.Current == null ||
            Campaign.Current.ConversationManager == null ||
            Campaign.Current.ConversationManager.IsConversationInProgress)
        {
            return;
        }

        object topScreen = GetTopScreenForRecruitment();

        if (topScreen == null)
            return;

        // Never convert while an encounter or battle is still active.
        if (PlayerEncounter.Current != null ||
            MobileParty.MainParty?.MapEvent != null)
        {
            return;
        }

        // Convert only once the map state AND map screen are active.
        if (GameStateManager.Current?.ActiveState is MapState)
        {
            if (!HasTypeName(topScreen.GetType(), "MapScreen"))
                return;

            _returnToMapAfterRecruitment = false;
            _autoExitAttempted = false;

            ProcessPendingRecruits();
            return;
        }

        // Auto-close only for the successful conversation in this session.
        if (!_returnToMapAfterRecruitment ||
            _autoExitAttempted)
        {
            return;
        }

        PartyState partyState =
            GameStateManager.Current?.ActiveState as PartyState;

        if (partyState == null)
            return;

        // Wait until the party screen is actually visible again.
        if (!HasTypeName(topScreen.GetType(), "GauntletPartyScreen"))
            return;

        // Do not repeatedly invoke Done if it opens a confirmation
        // or if the screen refuses to close.
        _autoExitAttempted = true;

        try
        {
            PartyScreenLogic logic = partyState.PartyScreenLogic;

            // Restrict automatic closing to the player's normal party screen.
            // Other party/transfer screens are left alone.
            if (logic == null ||
                logic.RightOwnerParty != PartyBase.MainParty ||
                logic.LeftOwnerParty != null ||
                !logic.IsDoneActive())
            {
                NotifyRecruitAutoExitFailed(
                    "The party screen cannot be closed automatically.");
                return;
            }

            var dataSourceField = AccessTools.Field(
                topScreen.GetType(),
                "_dataSource");

            object dataSource = dataSourceField != null
                ? dataSourceField.GetValue(topScreen)
                : null;

            if (dataSource == null)
            {
                NotifyRecruitAutoExitFailed(
                    "The party screen data source was not found.");
                return;
            }

            var executeDone = AccessTools.Method(
                dataSource.GetType(),
                "ExecuteDone",
                Type.EmptyTypes);

            if (executeDone == null)
            {
                NotifyRecruitAutoExitFailed(
                    "The party screen Done action was not found.");
                return;
            }

            BanditLog.Log(
                "[Recruit] Requesting normal party screen closure.");

            // Use the screen's normal Done action. It may display a
            // confirmation or refuse to close; we do not force it.
            executeDone.Invoke(dataSource, null);
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[Recruit] Automatic party screen closure failed: " + e);

            NotifyRecruitAutoExitFailed(
                "Automatic party screen closure failed.");
        }
    }

    private static object GetTopScreenForRecruitment()
    {
        try
        {
            Type screenManagerType = AccessTools.TypeByName(
                "TaleWorlds.ScreenSystem.ScreenManager");

            if (screenManagerType == null)
                return null;

            var property = AccessTools.Property(
                screenManagerType,
                "TopScreen");

            return property != null
                ? property.GetValue(null, null)
                : null;
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[Recruit] Could not read the top screen: " + e);

            return null;
        }
    }

    private static bool HasTypeName(Type type, string name)
    {
        while (type != null)
        {
            if (type.Name == name)
                return true;

            type = type.BaseType;
        }

        return false;
    }

    private static void NotifyRecruitAutoExitFailed(string reason)
    {
        BanditLog.Log("[Recruit] " + reason);

        InformationManager.DisplayMessage(
            new InformationMessage(
                "Could not close the party screen automatically. " +
                "Close it normally to complete recruitment.",
                Color.FromUint(0xFF8800FF)));
    }
    private void EndBanditPersuasion()
    {
        if (_banditPersuasionRunning)
        {
            if (ConversationManager.GetPersuasionIsActive())
                ConversationManager.EndPersuasion();
        }

        _banditPersuasionRunning = false;
        _banditPersuasionHeroId = null;
        _banditPersuasionOptions = null;
        _banditPersuasionStage = 0;

        ActiveBanditPersuasionOptions.Clear();
        ActiveBanditPersuasionChances.Clear();
        ActiveBanditPersuasionIsWanted = false;
    }

    private void RegisterBanditPersuasionLines(
        CampaignGameStarter starter)
    {
        // Normal bandit leader.
        starter.AddPlayerLine(
            "bb_persuade_recruit_normal",
            "bb_prisoner_choices",
            "bb_persuasion_begin",
            "{=bb_persuade_recruit_normal}" +
            "You could leave this life behind and ride with me.",
            CanOfferNormalRecruitment,
            StartBanditPersuasion,
            DialoguePriority);

        // Wanted bandit leader.
        starter.AddPlayerLine(
            "bb_persuade_recruit_wanted",
            "bb_prisoner_choices",
            "bb_persuasion_begin",
            "{=bb_persuade_recruit_wanted}" +
            "Join me. I will pay your bounty and help you leave your crimes behind.",
            CanOfferWantedRecruitment,
            StartBanditPersuasion,
            DialoguePriority);

        // If starting persuasion failed, return safely to the menu.
        starter.AddDialogLine(
            "bb_persuasion_begin_unavailable",
            "bb_persuasion_begin",
            "bb_prisoner_choices",
            "{=bb_persuasion_begin_unavailable}" +
            "We cannot discuss that right now.",
            () => !_banditPersuasionRunning,
            null,
            DialoguePriority);

        // First NPC response.
        starter.AddDialogLine(
            "bb_persuasion_begin_normal",
            "bb_persuasion_begin",
            "bb_persuasion_options",
            "{=bb_persuasion_begin_normal}" +
            "Why should I trust you? Give me a reason to follow you.",
            () => _banditPersuasionRunning &&
                  !ActiveBanditPersuasionIsWanted,
            null,
            DialoguePriority);

        starter.AddDialogLine(
            "bb_persuasion_begin_wanted",
            "bb_persuasion_begin",
            "bb_persuasion_options",
            "{=bb_persuasion_begin_wanted}" +
            "There is a price on my head. Why would you take that burden upon yourself?",
            () => _banditPersuasionRunning &&
                  ActiveBanditPersuasionIsWanted,
            null,
            DialoguePriority);

        // Register all sixteen arguments.
        // Only the four arguments for the current round are visible.
        for (int i = 0; i < BanditArgumentTexts.Length; i++)
        {
            int optionIndex = i;
            int optionStage = i / 4;

            starter.AddPlayerLine(
                "bb_persuasion_argument_" + (i + 1),
                "bb_persuasion_options",
                "bb_persuasion_reaction",
                BanditArgumentTexts[i],
                () =>
                    _banditPersuasionStage == optionStage &&
                    BanditOptionExists(optionIndex),
                MarkBanditPersuasionAttempt,
                DialoguePriority,
                (out TextObject hint) =>
                    BanditOptionClickable(optionIndex, out hint),
                () => _banditPersuasionOptions[optionIndex]);
        }

        // Leaving consumes the attempt only if an argument was selected.
        starter.AddPlayerLine(
            "bb_persuasion_give_up",
            "bb_persuasion_options",
            "bb_persuasion_give_up_answer",
            "{=bb_persuasion_give_up}I have nothing more to say.",
            null,
            EndBanditPersuasion,
            DialoguePriority);

        starter.AddDialogLine(
            "bb_persuasion_give_up_answer",
            "bb_persuasion_give_up_answer",
            "bb_prisoner_choices",
            "{=bb_persuasion_give_up_answer}Then we are done.",
            null,
            null,
            DialoguePriority);

        // NPC reacts to the last native persuasion roll.
        // After the reaction, move to the next round.
        starter.AddDialogLine(
            "bb_persuasion_reaction",
            "bb_persuasion_reaction",
            "bb_persuasion_check",
            "{=!}{BB_PERSUASION_REACTION}",
            SetBanditPersuasionReaction,
            AdvanceBanditPersuasionStage,
            DialoguePriority);

        // Success takes priority over failure.
        starter.AddDialogLine(
            "bb_persuasion_success",
            "bb_persuasion_check",
            "close_window",
            "{=bb_persuasion_success}" +
            "Very well. I will leave that life behind and ride with you.",
            BanditPersuasionSucceeded,
            FinishSuccessfulBanditPersuasion,
            DialoguePriority);

        starter.AddDialogLine(
            "bb_persuasion_failed",
            "bb_persuasion_check",
            "bb_prisoner_choices",
            "{=bb_persuasion_failed}" +
            "No. You have not convinced me.",
            BanditPersuasionFailed,
            EndBanditPersuasion,
            DialoguePriority);

        starter.AddDialogLine(
            "bb_persuasion_continue",
            "bb_persuasion_check",
            "bb_persuasion_options",
            "{=bb_persuasion_continue}" +
            "I am listening. What else do you have to say?",
            BanditPersuasionCanContinue,
            null,
            DialoguePriority);
    }

    private void OnSessionLaunched(CampaignGameStarter starter)
    {
        starter.AddDialogLine(
            "bb_prisoner_start",
            "start",
            "bb_prisoner_choices",
            "{=bb_prisoner_start}What do you want from me? " +
            "You've already taken my freedom.",
            CheckPrisonerStart,
            null,
            DialoguePriority);

        BanditLog.Log("[PrisonerStart] Dialogue line registered.");

        starter.AddDialogLine(
            "bb_prisoner_intro",
            "lord_pretalk",
            "bb_prisoner_choices",
            "{=bb_prisoner_intro}What do you want from me? " +
            "You've already taken my freedom.",
            IsPlayerHeldTrackedLeader,
            null,
            DialoguePriority);

        starter.AddPlayerLine(
            "bb_prisoner_ask_band",
            "bb_prisoner_choices",
            "bb_prisoner_band_answer",
            "{=bb_prisoner_ask_band}Who did you and your band work for?",
            null,
            null,
            DialoguePriority);

        starter.AddDialogLine(
            "bb_prisoner_band_answer",
            "bb_prisoner_band_answer",
            "bb_prisoner_choices",
            "{=bb_prisoner_band_answer}No lord paid us. " +
            "We followed the coin and answered to ourselves.",
            null,
            null,
            DialoguePriority);

        starter.AddPlayerLine(
            "bb_prisoner_ask_future",
            "bb_prisoner_choices",
            "bb_prisoner_future_answer",
            "{=bb_prisoner_ask_future}What will you do now?",
            null,
            null,
            DialoguePriority);

        starter.AddDialogLine(
            "bb_prisoner_future_answer",
            "bb_prisoner_future_answer",
            "bb_prisoner_choices",
            "{=bb_prisoner_future_answer}For now? " +
            "I'll wait and see what you decide to do with me.",
            null,
            null,
            DialoguePriority);

        RegisterBanditPersuasionLines(starter);

        starter.AddPlayerLine(
            "bb_prisoner_release",
            "bb_prisoner_choices",
            "close_window",
            "{=bb_prisoner_release}You are free to go. " +
            "Leave this life behind.",
            CanQueueRelease,
            QueueRelease,
            DialoguePriority);

        starter.AddPlayerLine(
            "bb_prisoner_leave",
            "bb_prisoner_choices",
            "close_window",
            "{=bb_prisoner_leave}That's all. Back to the prisoners.",
            null,
            null,
            DialoguePriority);
    }

    private static bool IsHeldTrackedLeader(Hero hero)
    {
        if (hero == null ||
            !hero.IsAlive ||
            !hero.IsPrisoner ||
            hero.PartyBelongedToAsPrisoner != PartyBase.MainParty)
        {
            return false;
        }

        BanditLeaderBehavior behavior = BanditLeaderBehavior.Current;

        return behavior != null &&
               behavior.IsTrackedLeader(hero);
    }

    private static bool IsPlayerHeldTrackedLeader()
    {
        try
        {
            return IsHeldTrackedLeader(
                Hero.OneToOneConversationHero);
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[PrisonerDialogue] Condition failed: " + e);
            return false;
        }
    }

    private bool HasCompanionSlot()
    {
        return Clan.PlayerClan != null &&
               MobileParty.MainParty != null &&
               Clan.PlayerClan.Companions.Count <
                   Clan.PlayerClan.CompanionLimit;
    }

    private bool CanAttempt(Hero hero)
    {
        if (!IsHeldTrackedLeader(hero) ||
            string.IsNullOrEmpty(hero.StringId) ||
            BanditBountyBehavior.Current == null)
        {
            return false;
        }

        if (_attemptedLeaderIds.Contains(hero.StringId) ||
            _pendingRecruitIds.Contains(hero.StringId) ||
            _pendingReleaseIds.Contains(hero.StringId))
        {
            return false;
        }

        return HasCompanionSlot();
    }

    private bool CanOfferNormalRecruitment()
    {
        Hero hero = Hero.OneToOneConversationHero;

        return CanAttempt(hero) &&
               !BanditBountyBehavior.IsWantedLeader(hero);
    }

    private bool CanOfferWantedRecruitment()
    {
        Hero hero = Hero.OneToOneConversationHero;

        if (!CanAttempt(hero) ||
            !BanditBountyBehavior.IsWantedLeader(hero))
        {
            return false;
        }

        int gold;
        string townId;

        return BanditBountyBehavior.Current.TryGetRecruitBounty(
            hero,
            out gold,
            out townId);
    }

    private bool CanQueueRelease()
    {
        Hero hero = Hero.OneToOneConversationHero;

        return IsHeldTrackedLeader(hero) &&
               !string.IsNullOrEmpty(hero.StringId) &&
               !_pendingRecruitIds.Contains(hero.StringId) &&
               !_pendingReleaseIds.Contains(hero.StringId);
    }

    private void QueueRelease()
    {
        Hero hero = Hero.OneToOneConversationHero;

        if (!CanQueueRelease())
            return;

        BanditLeaderBehavior leaders = BanditLeaderBehavior.Current;
        BanditBountyBehavior bounty = BanditBountyBehavior.Current;

        if (hero == null || leaders == null || bounty == null)
            return;

        string id = hero.StringId;
        bool wasWanted = BanditBountyBehavior.IsWantedLeader(hero);

        // Remove an old queued action, if one exists.
        _pendingReleaseIds.Remove(id);

        try
        {
            BanditLog.Log(
                "[Release] Starting release for " + id);

            EndCaptivityAction.ApplyByReleasedByChoice(
                hero,
                Hero.MainHero);
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[Release] Release action threw for " + id + ": " + e);
        }

        // Check the result even if an event listener threw an exception.
        if (hero.IsPrisoner)
        {
            BanditLog.Log(
                "[Release] Still a prisoner after release action: " + id);

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                        "bb_prisoner_release_failed",
                        "The prisoner could not be released."),
                    Color.FromUint(0xFF8800FF)));

            return;
        }

        // Do not let the mod's stray-leader cleanup delete this hero.
        leaders._banditLeaders.Remove(hero);

        if (wasWanted)
        {
            try
            {
                bounty.CancelClaimAfterRelease(hero);
            }
            catch (Exception e)
            {
                BanditLog.Log(
                    "[Release] Bounty cleanup failed for " + id + ": " + e);
            }
        }

        BanditLog.Log(
            "[Release] Released " + id +
            ", stillPrisoner=" + hero.IsPrisoner);

        InformationManager.DisplayMessage(
            new InformationMessage(
                BBText.S(
                    "bb_prisoner_release_success",
                    "The bandit leader has been released."),
                Color.FromUint(0xFF66CC66)));
    }

    private void OnTick(float dt)
    {
        if (_pendingReleaseIds == null ||
            _pendingReleaseIds.Count == 0)
        {
            return;
        }

        if (Campaign.Current == null ||
            Campaign.Current.ConversationManager == null ||
            Campaign.Current.ConversationManager.IsConversationInProgress)
        {
            return;
        }

        if (!(GameStateManager.Current?.ActiveState is MapState))
            return;

        if (PlayerEncounter.Current != null ||
            MobileParty.MainParty?.MapEvent != null)
        {
            return;
        }

        ProcessPendingReleases();
    }

    private void ProcessPendingRecruits()
    {
        foreach (string id in _pendingRecruitIds.ToList())
        {
            // Never automatically repeat a partially completed conversion.
            _pendingRecruitIds.Remove(id);

            Hero hero = Hero.FindFirst(
                h => h != null && h.StringId == id);

            if (!IsHeldTrackedLeader(hero))
            {
                BanditLog.Log(
                    "[Recruit] Pending prisoner no longer valid: " + id);
                continue;
            }

            if (!HasCompanionSlot())
            {
                InformationManager.DisplayMessage(
                    new InformationMessage(
                        BBText.S(
                            "bb_recruit_slot_lost",
                            "Recruitment could not be completed because your companion limit is full."),
                        Color.FromUint(0xFF8800FF)));

                continue;
            }

            BanditLeaderBehavior behavior = BanditLeaderBehavior.Current;

            if (behavior == null ||
                !behavior.TryRecruitPrisonerAsCompanion(hero))
            {
                InformationManager.DisplayMessage(
                    new InformationMessage(
                        BBText.S(
                            "bb_recruit_technical_failure",
                            "Recruitment could not be completed. Check the mod log."),
                        Color.FromUint(0xFF8800FF)));
            }
        }
    }

    private void ProcessPendingReleases()
    {
        foreach (string id in _pendingReleaseIds.ToList())
        {
            _pendingReleaseIds.Remove(id);

            Hero hero = Hero.FindFirst(
                h => h != null && h.StringId == id);

            if (!IsHeldTrackedLeader(hero))
                continue;

            BanditLeaderBehavior leaders = BanditLeaderBehavior.Current;
            BanditBountyBehavior bounty = BanditBountyBehavior.Current;

            if (leaders == null || bounty == null)
                continue;

            bool wanted = BanditBountyBehavior.IsWantedLeader(hero);

            try
            {
                EndCaptivityAction.ApplyByReleasedByChoice(
                    hero,
                    Hero.MainHero);

                if (hero.IsPrisoner)
                {
                    BanditLog.Log(
                        "[Release] Release not confirmed: " + id);
                    continue;
                }

                // Prevent this behavior's normal stray-leader cleanup
                // from immediately removing the released hero.
                leaders._banditLeaders.Remove(hero);

                if (wanted)
                    bounty.CancelClaimAfterRelease(hero);

                BanditLog.Log(
                    "[Release] Released leader: " + id);
            }
            catch (Exception e)
            {
                BanditLog.Log(
                    "[Release] Failed for " + id + ": " + e);
            }
        }
    }
}

[HarmonyPatch(
    typeof(DefaultPersuasionModel),
    nameof(DefaultPersuasionModel.GetChances))]
public static class BanditPersuasionChancePatch
{
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(
        PersuasionOptionArgs optionArgs,
        ref float successChance,
        ref float critSuccessChance,
        ref float critFailChance,
        ref float failChance)
    {
        if (optionArgs == null)
            return;

        float totalSuccess;

        if (!BanditPrisonerDialogueBehavior
                .ActiveBanditPersuasionChances
                .TryGetValue(optionArgs, out totalSuccess))
        {
            // Do not change other persuasion conversations.
            return;
        }

        Hero player = Hero.MainHero;

        if (player == null)
            return;

        int charm = Math.Max(
            0,
            Math.Min(
                300,
                player.GetSkillValue(DefaultSkills.Charm)));

        int roguery = Math.Max(
            0,
            Math.Min(
                300,
                player.GetSkillValue(DefaultSkills.Roguery)));

        // 0 when both skills are zero;
        // 1 when both skills are 300 or higher.
        float skillFactor = (charm + roguery) / 600f;

        // Desired critical failure: 100% down to 0%.
        float desiredCriticalFailure = 1f - skillFactor;

        // Keep the generated success chance.
        critSuccessChance = totalSuccess * 0.20f;
        successChance = totalSuccess - critSuccessChance;

        float remaining = 1f - totalSuccess;

        // Success and critical failure cannot add up to over 100%.
        critFailChance = Math.Max(
            0f,
            Math.Min(remaining, desiredCriticalFailure));

        failChance = remaining - critFailChance;
    }
}