using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;
using Bannerlord.UIExtenderEx.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.ViewModelCollection.Map.MapBar;
using TaleWorlds.Core;
using TaleWorlds.Library;
using System.Reflection;
namespace BetterBandits
{
    // Add a separate button beside the vanilla gather-army button.
    // This does not replace or modify the original button.

    [PrefabExtension(
        "MapBar",
        "descendant::MapInfoBarWidget[@Id='InfoBarWidget']/Children/ButtonWidget[@Id='ExtendButtonWidget']")]
    public sealed class BanditFollowersButtonPrefab : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionText]
        public string Content => @"
<ButtonWidget
    Id='BBPBanditFollowersButton'
    DataSource='{..}'
    IsVisible='@BBPButtonsVisible'
    WidthSizePolicy='Fixed'
    HeightSizePolicy='Fixed'
    SuggestedWidth='48'
    SuggestedHeight='20'
    HorizontalAlignment='Right'
    VerticalAlignment='Top'
    PositionXOffset='-125'
    PositionYOffset='0'
    Brush='MapBar.GatherArmy.Button'
    Command.Click='ExecuteBBPBanditFollowers'
    DoNotPassEventsToChildren='true'
    UpdateChildrenStates='true'>
  <Children>
    <BrushWidget
        WidthSizePolicy='Fixed'
        HeightSizePolicy='Fixed'
        SuggestedWidth='20'
        SuggestedHeight='16'
        HorizontalAlignment='Center'
        VerticalAlignment='Center'
        Brush='MapBar.GatherArmy.Icon' />
  </Children>
</ButtonWidget>";
    }

    [PrefabExtension(
        "MapBar",
        "descendant::MapInfoBarWidget[@Id='InfoBarWidget']/Children/ButtonWidget[@Id='ExtendButtonWidget']")]
    public sealed class IndependentArmyButtonPrefab : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionText]
        public string Content => @"
<ButtonWidget
    Id='BBPIndependentArmyButton'
    DataSource='{..}'
    IsVisible='@BBPIndependentArmyVisible'
    WidthSizePolicy='Fixed'
    HeightSizePolicy='Fixed'
    SuggestedWidth='48'
    SuggestedHeight='20'
    HorizontalAlignment='Right'
    VerticalAlignment='Top'
    PositionXOffset='-72'
    PositionYOffset='0'
    Brush='MapBar.GatherArmy.Button'
    Command.Click='ExecuteBBPIndependentArmy'
    DoNotPassEventsToChildren='true'
    UpdateChildrenStates='true'>
  <Children>
    <BrushWidget
        WidthSizePolicy='Fixed'
        HeightSizePolicy='Fixed'
        SuggestedWidth='20'
        SuggestedHeight='16'
        HorizontalAlignment='Center'
        VerticalAlignment='Center'
        Brush='MapBar.GatherArmy.Icon' />
  </Children>
</ButtonWidget>";
    }
    [ViewModelMixin]
    public sealed class IndependentArmyMapBarMixin
        : BaseViewModelMixin<MapBarVM>
    {
        [DataSourceProperty]
        public bool BBPButtonsVisible
        {
            get
            {
                return IsFourberieActive();
            }
        }
        [DataSourceProperty]
        public bool BBPIndependentArmyVisible
        {
            get
            {
                var settings = BetterBanditsSettings.Instance;

                return settings != null &&
                       settings.ModEnabled &&
                       Campaign.Current != null;
            }
        }
        public override void OnRefresh()
        {
            base.OnRefresh();

            if (_mapBar != null)
            {
                _mapBar.OnPropertyChanged(nameof(BBPButtonsVisible));
                _mapBar.OnPropertyChanged(nameof(BBPIndependentArmyVisible));
            }
        }
        [DataSourceMethod]
        public void ExecuteBBPBanditFollowers()
        {
            try
            {
                var settings = BetterBanditsSettings.Instance;

                if (settings == null || !settings.ModEnabled)
                {
                    ShowMessage(
                        "bb_army_mod_disabled",
                        "Better Bandits is disabled.");
                    return;
                }

                if (!IsFourberieActive())
                {
                    ShowMessage(
                        "bb_army_fourberie_required",
                        "Fourberie must be active in this campaign.");
                    return;
                }

                if (Campaign.Current == null ||
                    MobileParty.MainParty == null ||
                    Hero.MainHero == null)
                {
                    return;
                }

                BanditFollowerTrialBehavior behavior =
                    Campaign.Current.GetCampaignBehavior<BanditFollowerTrialBehavior>();

                if (behavior == null)
                {
                    ShowMessage(
                        "bb_followers_behavior_missing",
                        "Bandit follower behavior is not registered.");
                    return;
                }

                behavior.OpenMenu();
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[BanditFollowers] Button error: " + ex);

                ShowMessage(
                    "bb_followers_error",
                    "Bandit follower operation failed. Check the debug log.");
            }
        }
        private readonly MapBarVM _mapBar;
        internal static bool IsFourberieActive()
        {
            if (Campaign.Current == null)
                return false;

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

                MethodInfo getBehavior = typeof(Campaign)
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m =>
                        m.Name == "GetCampaignBehavior" &&
                        m.IsGenericMethodDefinition &&
                        m.GetGenericArguments().Length == 1 &&
                        m.GetParameters().Length == 0);

                if (getBehavior == null)
                    return false;

                object behavior = getBehavior
                    .MakeGenericMethod(behaviorType)
                    .Invoke(Campaign.Current, null);

                return behavior != null;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[IndependentArmy] Fourberie detection failed: " + ex);

                return false;
            }
        }
        public IndependentArmyMapBarMixin(MapBarVM vm) : base(vm)
        {
            _mapBar = vm;
        }

        [DataSourceMethod]
        public void ExecuteBBPIndependentArmy()
        {
            try
            {
                var settings = BetterBanditsSettings.Instance;

                if (settings == null || !settings.ModEnabled)
                {
                    ShowMessage(
                        "bb_army_mod_disabled",
                        "Better Bandits is disabled.");
                    return;
                }


                if (Campaign.Current == null ||
                    MobileParty.MainParty == null ||
                    Hero.MainHero == null ||
                    Clan.PlayerClan == null)
                {
                    return;
                }

                MobileParty mainParty = MobileParty.MainParty;

                // Leave management of an existing army to the game's UI.
                if (mainParty.Army != null)
                {
                    _mapBar.ExecuteArmyManagement();
                    return;
                }

                if (Hero.MainHero.IsPrisoner ||
                    mainParty.MapEvent != null ||
                    mainParty.SiegeEvent != null)
                {
                    ShowMessage(
                        "bb_army_unavailable",
                        "You cannot create an army right now.");
                    return;
                }

                List<MobileParty> candidates = GetCandidates();

                if (candidates.Count == 0)
                {
                    ShowMessage(
                        "bb_army_no_parties",
                        "No eligible parties are available.");
                    return;
                }

                var elements = new List<InquiryElement>();
                string description = BBText.S(
                    "bb_army_select_description",
                    "Select the parties to invite.");
                foreach (MobileParty party in candidates)
                {
                    elements.Add(new InquiryElement(
                        party,
                        party.Name.ToString(),
                        null,
                        true,
                        ""));
                }

                MBInformationManager.ShowMultiSelectionInquiry(
                    new MultiSelectionInquiryData(
                        BBText.S(
                            "bb_army_select_title",
                            "Create Army"),
                        description,
                        elements,
                        true,
                        1,
                        elements.Count,
                        BBText.S("bb_army_create", "Create"),
                        BBText.S("bb_army_cancel", "Cancel"),
                        OnPartiesSelected,
                        null));
            }
            catch (Exception ex)
            {
                BanditLog.Log("[IndependentArmy] Button error: " + ex);

                ShowMessage(
                    "bb_army_error",
                    "Army operation failed. Check the debug log.");
            }
        }

        private static List<MobileParty> GetCandidates()
        {
            var result = new List<MobileParty>();

            if (MobileParty.MainParty == null || Clan.PlayerClan == null)
                return result;

            foreach (MobileParty party in MobileParty.All)
            {
                if (party == null ||
                    party == MobileParty.MainParty ||
                    !party.IsActive ||
                    party.IsDisbanding ||
                    party.Army != null ||
                    party.MapEvent != null ||
                    party.SiegeEvent != null ||
                    party.IsCaravan ||
                    !party.IsLordParty)
                {
                    continue;
                }

                Hero leader = party.LeaderHero;

                if (leader == null ||
                    !leader.IsAlive ||
                    leader.IsPrisoner ||
                    leader.Clan != Clan.PlayerClan)
                {
                    continue;
                }

                // المرافق يجب أن يقود فرقة مستقلة بالفعل.
                if (!Clan.PlayerClan.Companions.Contains(leader))
                    continue;

                result.Add(party);
            }

            return result;
        }
        private const int BanditInfluenceCost = 10;

        private static bool IsPlayerClanArmyParty(MobileParty party)
        {
            return party != null &&
                   party.IsLordParty &&
                   party.LeaderHero != null &&
                   party.LeaderHero.Clan == Clan.PlayerClan;
        }

        private static bool IsChargeableBanditParty(MobileParty party)
        {
            return party != null &&
                   party.IsBandit &&
                   !IsPlayerClanArmyParty(party);
        }

        // Returns false if Fourberie's relation dictionary cannot be read.
        internal static bool TryGetBanditPartyLimit(out int limit)
        {
            limit = 0;

            if (MobileParty.MainParty == null ||
                MobileParty.MainParty.MapFaction == null)
            {
                return false;
            }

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
                    "_stringIntDico",
                    BindingFlags.Static |
                    BindingFlags.Public |
                    BindingFlags.NonPublic);

                if (field == null)
                    return false;

                var relations = field.GetValue(null)
                    as IDictionary<string, int>;

                if (relations == null)
                    return false;

                IFaction playerFaction = MobileParty.MainParty.MapFaction;
                int highestRelation = 0;

                foreach (Clan banditClan in Clan.BanditFactions)
                {
                    if (banditClan == null ||
                        banditClan.Culture == null ||
                        banditClan.MapFaction == null)
                    {
                        continue;
                    }

                    IFaction banditFaction = banditClan.MapFaction;

                    if (!playerFaction.GetStanceWith(banditFaction).IsNeutral)
                        continue;

                    int relation;
                    if (relations.TryGetValue(
                            banditClan.Culture.StringId,
                            out relation))
                    {
                        highestRelation = Math.Max(highestRelation, relation);
                    }
                }

                highestRelation = Math.Max(0, Math.Min(100, highestRelation));

                // Relation 0–24: 1, 25–49: 2, 50–74: 3,
                // 75–99: 4, 100: 5.
                limit = Math.Min(5, 1 + highestRelation / 25);
                return true;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[IndependentArmy] Could not read Fourberie relations: " + ex);

                return false;
            }
        }
        private static void OnPartiesSelected(
            List<InquiryElement> selectedElements)
        {
            var settings = BetterBanditsSettings.Instance;

            if (settings == null || !settings.ModEnabled)
            {
                ShowMessage(
                    "bb_army_mod_disabled",
                    "Better Bandits is disabled.");
                return;
            }
            try
            {
                if (Campaign.Current == null ||
                    MobileParty.MainParty == null ||
                    Hero.MainHero == null ||
                    Clan.PlayerClan == null ||
                    MobileParty.MainParty.Army != null ||
                    Hero.MainHero.IsPrisoner ||
                    MobileParty.MainParty.MapEvent != null ||
                    MobileParty.MainParty.SiegeEvent != null)
                {
                    ShowMessage(
                        "bb_army_unavailable",
                        "You cannot create an army right now.");
                    return;
                }

                if (selectedElements == null ||
                    selectedElements.Count == 0)
                {
                    return;
                }

                // Recheck availability after the selection window closes.
                var available = new HashSet<MobileParty>(GetCandidates());

                List<MobileParty> selected = selectedElements
                    .Where(e => e != null && e.Identifier is MobileParty)
                    .Select(e => (MobileParty)e.Identifier)
                    .Where(available.Contains)
                    .Distinct()
                    .ToList();

                if (selected.Count == 0)
                {
                    ShowMessage(
                        "bb_army_no_parties",
                        "No eligible parties are available.");
                    return;
                }
                int selectedBandits = selected.Count(IsChargeableBanditParty);

                if (selectedBandits > 0)
                {
                    int banditLimit;

                    if (!TryGetBanditPartyLimit(out banditLimit))
                    {
                        ShowMessage(
                            "bb_army_fourberie_unavailable",
                            "Fourberie relations could not be read. Only clan parties can be invited.");
                        return;
                    }

                    if (selectedBandits > banditLimit)
                    {
                        string message = BBText.S(
                            "bb_army_bandit_limit",
                            "Too many bandit parties selected. Current limit: {LIMIT}.")
                            .Replace("{LIMIT}", banditLimit.ToString());

                        InformationManager.DisplayMessage(new InformationMessage(message));
                        return;
                    }

                    int totalCost = selectedBandits * BanditInfluenceCost;

                    if (Clan.PlayerClan.Influence < totalCost)
                    {
                        string message = BBText.S(
                            "bb_army_not_enough_influence",
                            "Not enough influence. Required: {COST}.")
                            .Replace("{COST}", totalCost.ToString());

                        InformationManager.DisplayMessage(new InformationMessage(message));
                        return;
                    }
                }
                MobileParty mainParty = MobileParty.MainParty;
                Army army;

                if (Clan.PlayerClan.Kingdom != null)
                {
                    // Use the normal kingdom creation path when possible.
                    Clan.PlayerClan.Kingdom.CreateArmy(
                        Hero.MainHero,
                        Hero.MainHero.HomeSettlement,
                        Army.ArmyTypes.Defender,
                        null);

                    army = mainParty.Army;
                }
                else
                {
                    // Experimental: the army has no kingdom.
                    army = new Army(
                        null,
                        mainParty,
                        Army.ArmyTypes.Defender);

                    army.Gather(null, null);

                    CampaignEventDispatcher.Instance.OnArmyCreated(army);

                    MapState mapState = Game.Current.GameStateManager
                        .GameStates
                        .OfType<MapState>()
                        .FirstOrDefault();

                    if (mapState != null)
                        mapState.OnArmyCreated(mainParty);
                }

                if (army == null || mainParty.Army != army)
                {
                    ShowMessage(
                        "bb_army_create_failed",
                        "The army could not be created.");
                    return;
                }

                foreach (MobileParty party in selected)
                {
                    if (party == null ||
                        !party.IsActive ||
                        party.Army != null ||
                        party.MapEvent != null)
                    {
                        continue;
                    }

                    bool chargeInfluence = IsChargeableBanditParty(party);

                    // Recheck in case another action changed the balance.
                    if (chargeInfluence &&
                        Clan.PlayerClan.Influence < BanditInfluenceCost)
                    {
                        continue;
                    }

                    try
                    {
                        party.Army = army;
                    }
                    finally
                    {
                        // The setter may have attached the party even if an event throws.
                        if (chargeInfluence && party.Army == army)
                        {
                            ChangeClanInfluenceAction.Apply(
                                Clan.PlayerClan,
                                -BanditInfluenceCost);
                        }
                    }
                }

                CampaignEventDispatcher.Instance.OnArmyOverlaySetDirty();
            }
            catch (Exception ex)
            {
                BanditLog.Log("[IndependentArmy] Creation error: " + ex);

                ShowMessage(
                    "bb_army_creation_error",
                    "Army creation failed. Exit without saving and check the debug log.");
            }
        }

        private static void ShowMessage(string id, string fallback)
        {
            InformationManager.DisplayMessage(
                new InformationMessage(BBText.S(id, fallback)));
        }
    }
}