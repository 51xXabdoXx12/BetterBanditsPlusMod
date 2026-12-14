
using Bannerlord.UIExtenderEx;
using HarmonyLib;
using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using static BanditMergeBehavior;

namespace BetterBandits
{
    public class SubModule : MBSubModuleBase
    {
        private static readonly Harmony HarmonyInstance =
            new Harmony("mod.BetterBanditsPlus");
        private static readonly UIExtender ArmyUIExtender =
    UIExtender.Create("BetterBanditsPlus.IndependentArmy");
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            ArmyUIExtender.Register(typeof(SubModule).Assembly);
            ArmyUIExtender.Enable();
            HarmonyInstance.PatchAll(typeof(SubModule).Assembly); BanditRaidRecruitScoringPatch.Apply(HarmonyInstance);
            BanditEncounterDialoguePatch.Apply(HarmonyInstance);
            BanditLog.Log("=== BetterBanditsPlus loaded; Harmony patches applied. ===");
            // Must run before the game reads ModuleData, which happens before the main menu.
            var s = BetterBanditsSettings.Instance;
            XmlLoader.ApplyDifficulty(s != null ? s.GetDifficulty() : BanditDifficulty.Medium);


        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();

            BanditDifficulty d = BanditDifficulty.Default;
            if (BetterBanditsSettings.Instance != null)
                d = BetterBanditsSettings.Instance.GetDifficulty();

            InformationManager.DisplayMessage(new InformationMessage(
                BBText.S("bb_msg_difficulty", "[BetterBandits] Difficulty: {DIFF}", ("DIFF", BBText.Difficulty(d))),
                TaleWorlds.Library.Color.FromUint(0x00FF88FF)));

            BanditLog.Log("Main menu ready. Difficulty=" + d.ToString()
                + " | RBM AI active=" + BanditTacticsCompat.RbmAiActive);
        }


        protected override void OnGameStart(Game game, IGameStarter gameStarter)
        {
            base.OnGameStart(game, gameStarter);




            if (gameStarter is CampaignGameStarter campaignStarter)
            {
                HallRecruitMarkerRegistry.Clear();
                PerfectExecutionerCompat.Install(HarmonyInstance);
                campaignStarter.AddBehavior(new BanditMergeBehavior());
                campaignStarter.AddBehavior(new BanditLeaderBehavior());
                campaignStarter.AddBehavior(new BanditEquipmentBehavior());
                campaignStarter.AddBehavior(new BanditBountyBehavior());
                campaignStarter.AddBehavior(new BanditPowerBehavior());
                campaignStarter.AddBehavior(new BanditPlunderBehavior());
                campaignStarter.AddBehavior(new BanditPartyCapBehavior());
                campaignStarter.AddBehavior(new AmbusherSpawnBehavior()); 
                campaignStarter.AddBehavior(new BanditUpgradeFilterBehavior());
                campaignStarter.AddBehavior(new BanditExecutionGroundBehavior());
                campaignStarter.AddBehavior(new BanditPrisonerDialogueBehavior());
                campaignStarter.AddBehavior(new BanditFollowerTrialBehavior());
                campaignStarter.AddBehavior(new BanditLeaderRecycleBehavior());
                campaignStarter.AddBehavior(new RegionalBanditSecurityBehavior());
                // campaignStarter.AddBehavior(new BanditHallTestBehavior());
                if (XmlLoader.IsModuleEnabled("NavalDLC"))
                {
                    campaignStarter.AddBehavior(new NavalBanditShipsBehavior());
                }
            }
        }
        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            Campaign.Current?
    .GetCampaignBehavior<BanditLeaderRecycleBehavior>()?
    .TickHallRecruitment();
            Campaign.Current?
    .GetCampaignBehavior<BanditLeaderRecycleBehavior>()?
    .Tick();
            Campaign.Current?
                .GetCampaignBehavior<BanditPrisonerDialogueBehavior>()?
                .TickPendingRecruitmentsOnFrame(); if (WantedPopupScreen.Tick(dt)) return;
            if (CapturedPopupScreen.Tick(dt)) return;
            if (BanditReleasePopup.Tick(dt)) return;
            PlunderPopupScreen.Tick(dt);
            Campaign.Current?
            .GetCampaignBehavior<BanditExecutionGroundBehavior>()?
            .TickExecutionReports();
        }
        // Attach the bandit battle-tactics behavior to every mission. It self-
        // gates to field/hideout battles with a bandit team (see the class), so
        // adding it unconditionally here is safe. The formation-weight half is a
        // Harmony patch (TacticBehaviorWeightPatch), applied at OnSubModuleLoad.


        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);
            mission.AddMissionBehavior(new BanditBattleTacticsBehavior());
        }





    }
}