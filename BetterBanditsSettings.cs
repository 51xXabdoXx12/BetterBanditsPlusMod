using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using MCM.Common;
using TaleWorlds.Library;

namespace BetterBandits
{
    public enum BanditDifficulty
    {
        Default,
        Easy,
        Medium,
        Hard
    }

    public class BetterBanditsSettings : AttributeGlobalSettings<BetterBanditsSettings>
    {
        // Safe lookup: if localization is not ready yet (settings are created very early),
        // fall back to the English text instead of throwing.
        private static string L(string id, string fallback)
        {
            try { return BBText.S(id, fallback); }
            catch { return fallback; }
        }

        public override string Id => "BetterBandits_Settings";
        public override string DisplayName => L("bb_set_title", "Better Bandits Plus");
        public override string FolderName => "BetterBanditsPlus";
        public override string FormatType => "json";

        // =================================================
        // GROUP 0 — General
        // =================================================
        [SettingPropertyBool(
            "{=bb_opt_modenabled}Enable Better Bandits Plus",
            Order = 0, RequireRestart = false,
            HintText = "{=bb_opt_modenabled_h}Master switch. Disable to turn off all mod effects without unsubscribing.")]
        [SettingPropertyGroup("{=bb_grp_general}General", GroupOrder = 0)]
        public bool ModEnabled { get; set; } = true;

        [SettingPropertyDropdown(
            "{=bb_opt_difficulty}Bandit Difficulty",
            Order = 1, RequireRestart = false,
            HintText = "{=bb_opt_difficulty_h}Change bandit difficulty. Requires restart to apply.")]
        [SettingPropertyGroup("{=bb_grp_general}General", GroupOrder = 0)]
        public Dropdown<string> DifficultyLevel { get; set; } = new Dropdown<string>(
            new[]
            {
                L("bb_diff_default", "Default"),
                L("bb_diff_easy", "Easy"),
                L("bb_diff_medium", "Medium"),
                L("bb_diff_hard", "Hard")
            },
            selectedIndex: 0
        );

        [SettingPropertyBool(
            "{=bb_opt_debuglog}Enable Debug Logging",
            Order = 2, RequireRestart = false,
            HintText = "{=bb_opt_debuglog_h}Write a betterbandits.log to the mod's own Logs folder (Modules\\BetterBanditsPlus\\Logs) for troubleshooting. Off by default.")]
        [SettingPropertyGroup("{=bb_grp_general}General", GroupOrder = 0)]
        public bool DebugLog { get; set; } = false;

        [SettingPropertyBool(
            "{=bb_opt_ambushers}Enable Ambusher Bandits",
            Order = 3, RequireRestart = false,
            HintText = "{=bb_opt_ambushers_h}Allow Ambusher Bandits troops and hideout squads. Turning this off removes existing Ambushers parties and troops from the campaign and disable it but will stay in wiki.")]
        [SettingPropertyGroup("{=bb_grp_general}General", GroupOrder = 0)]
        public bool EnableAmbushers { get; set; } = true;

        [SettingPropertyBool("{=bb_opt_popups}Enable Popups",
        HintText = "{=bb_opt_popups_h}On: show popup windows. Off: show a colored message in the log instead.",
        Order = 4, RequireRestart = false)]
        [SettingPropertyGroup("{=bb_grp_general}General", GroupOrder = 0)]
        public bool EnableBanditPopups { get; set; } = true;

        // =================================================
        // GROUP 2 — Combat & Equipment
        // =================================================
        [SettingPropertyFloatingInteger(
            "{=bb_opt_skillmult}Bandit Skill Multiplier",
            1.0f, 5.0f,
            "#0.0",
            Order = 0, RequireRestart = false,
            HintText = "{=bb_opt_skillmult_h}Increase the bandits' skills.")]
        [SettingPropertyGroup("{=bb_grp_combat}Combat & Equipment", GroupOrder = 2)]
        public float BanditSkillMultiplier
        {
            get => _banditSkillMultiplier;
            set
            {
                _banditSkillMultiplier = value;
                OnPropertyChanged(nameof(BanditSkillMultiplier));
            }
        }
        private float _banditSkillMultiplier = 1.0f;

        [SettingPropertyFloatingInteger(
            "{=bb_opt_tiermult}Bandit Tier Multiplier", 1f, 3f, "0.0",
            Order = 1, RequireRestart = false,
            HintText = "{=bb_opt_tiermult_h}Multiplies bandit troop tier. 1 = default, 2 = doubles tier (T1→T2, T2→T4), 3 = triples. Capped at tier 6.")]
        [SettingPropertyGroup("{=bb_grp_combat}Combat & Equipment", GroupOrder = 2)]
        public float BanditTierMultiplier { get; set; } = 1f;

        [SettingPropertyFloatingInteger(
            "{=bb_opt_speedmult}Bandit Speed Multiplier",
            0.5f, 3.0f,
            "#0.0",
            Order = 2, RequireRestart = false,
            HintText = "{=bb_opt_speedmult_h}Multiply bandit party map speed (e.g. 1.5 = 50% faster, 0.5 = half speed). Default is 1.0.")]
        [SettingPropertyGroup("{=bb_grp_combat}Combat & Equipment", GroupOrder = 2)]
        public float BanditSpeedMultiplier
        {
            get => _banditSpeedMultiplier;
            set
            {
                _banditSpeedMultiplier = value;
                OnPropertyChanged(nameof(BanditSpeedMultiplier));
            }
        }
        private float _banditSpeedMultiplier = 1.0f;

        [SettingPropertyBool(
            "{=bb_opt_equiprand}Enable Randomized Bandit Equipment",
            Order = 4, RequireRestart = false,
            HintText = "{=bb_opt_equiprand_h}Randomize bandit gear based on difficulty. Disable to keep vanilla bandit equipment.")]
        [SettingPropertyGroup("{=bb_grp_combat}Combat & Equipment", GroupOrder = 2)]
        public bool EnableEquipmentRandomization { get; set; } = true;

        // =================================================
        // GROUP 3 — Bandit Party Limits
        // =================================================
        [SettingPropertyBool(
            "{=bb_opt_partycap}Enable Bandit Party Cap",
            Order = 0, RequireRestart = false,
            HintText = "{=bb_opt_partycap_h}Turn the party limits below on or off. When off, bandit parties are never removed by this mod.")]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public bool EnableBanditPartyCap { get; set; } = true;

        [SettingPropertyInteger("{=bb_opt_maxlooters}Max Looter Parties", 0, 500, "0",
            Order = 1, RequireRestart = false,
            HintText = "{=bb_opt_maxlooters_h}Separate limit for looter parties. 0 = remove all looters. Vanilla is about 100.")]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public int MaxLooterParties { get; set; } = 100;

        [SettingPropertyInteger("{=bb_opt_maxhideout}Max Bandit Parties Per Hideout", 4, 10, Order = 2, RequireRestart = false,
            HintText = "{=bb_opt_maxhideout_h}Hard limit of active bandit parties belonging to one hideout.")]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public int MaxBanditPartiesPerHideout { get; set; } = 4;

        [SettingPropertyInteger("{=bb_opt_maxglobal}Max Bandit Parties (Global)", 10, 400, Order = 3, RequireRestart = false,
            HintText = "{=bb_opt_maxglobal_h}Hard limit of active bandit parties in the whole world.")]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public int MaxBanditPartiesGlobal { get; set; } = 60;

        [SettingPropertyBool("{=bb_opt_troopcap}Enable Bandit Party Troops Cap",
            HintText = "{=bb_opt_troopcap_h}Turn on to manage minimum and maximum bandit party size.",
            Order = 4, RequireRestart = false)]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public bool EnableBanditCap { get; set; } = false;

        [SettingPropertyInteger("{=bb_opt_capmin}Minimum Party Troops", 1, 599, "0",
            HintText = "{=bb_opt_capmin_h}Smallest size a bandit party can spawn with or be trimmed down to.",
            Order = 5, RequireRestart = false)]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public int BanditCapMin { get; set; } = 1;

        [SettingPropertyInteger("{=bb_opt_capmax}Maximum Party Troops", 1, 600, "0",
            HintText = "{=bb_opt_capmax_h}Bandit parties spawn with a random size between the minimum and maximum. Parties that grow above the maximum are trimmed back down.",
            Order = 6, RequireRestart = false)]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public int BanditCapMax { get; set; } = 20;


        [SettingPropertyBool(
            "{=bb_opt_power}Enable Power System",
            Order = 7, RequireRestart = false,
            HintText = "{=bb_opt_power_h}Bandit and looter parties grow stronger over the campaign instead of staying static, and use smarter battle tactics")]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public bool EnableBanditPower { get; set; } = true;

        [SettingPropertyInteger(
            "{=bb_opt_powerramp}Power Ramp (years)",
            1, 10,
            Order = 8, RequireRestart = false,
            HintText = "{=bb_opt_powerramp_h}In-game years for the bandit power factor to ramp from 0 to full strength.")]
        [SettingPropertyGroup("{=bb_grp_limits}Bandit Party Limits", GroupOrder = 3)]
        public int BanditPowerRampYears { get; set; } = 6;
        [SettingPropertyBool(
        "{=bb_regional_security}Enable Regional Bandit Security",
        Order = 9,
        RequireRestart = false,
        HintText = "{=bb_regional_security_h}Track bandit and villager losses separately around each town.")]
                [SettingPropertyGroup(
        "{=bb_grp_limits}Bandit Party Limits",
        GroupOrder = 3)]
        public bool EnableRegionalSecurity { get; set; } = true;





        // =================================================
        // GROUP 4 — Bounty System
        // =================================================
        [SettingPropertyBool(
            "{=bb_opt_bounty}Enable Bandit Bounty System",
            Order = 0, RequireRestart = false,
            HintText = "{=bb_opt_bounty_h}Bandit parties that capture 10+ heroes will have a bounty on them.")]
        [SettingPropertyGroup("{=bb_grp_bounty}Bounty System", GroupOrder = 4)]
        public bool EnableBountySystem { get; set; } = true;

        [SettingPropertyFloatingInteger(
            "{=bb_opt_bountythreshold}Bounty Danger Threshold",
            50f, 500f,
            "#0",
            Order = 1, RequireRestart = false,
            HintText = "{=bb_opt_bountythreshold_h}How dangerous a bandit party (troop count × average tier) must be before it's marked wanted. Boss parties are always flagged regardless of this value.")]
        [SettingPropertyGroup("{=bb_grp_bounty}Bounty System", GroupOrder = 4)]
        public float BountyDangerThreshold { get; set; } = 120f;

        // =================================================
        // GROUP 5 — Player Boosts (Hero / Caravan / Clan / Companions)
        // =================================================
        [SettingPropertyBool(
            "{=bb_opt_companioncap}Enable Companion Cap Boost",
            Order = 4, RequireRestart = false,
            HintText = "{=bb_opt_companioncap_h}Increase the max number of companions you can have.")]
        [SettingPropertyGroup("{=bb_grp_boosts}Player Boosts", GroupOrder = 5)]
        public bool EnableCompanionCapBoost { get; set; } = false;

        [SettingPropertyInteger(
            "{=bb_opt_companionbonus}Companion Cap Bonus",
            0, 50,
            Order = 5, RequireRestart = false,
            HintText = "{=bb_opt_companionbonus_h}How many extra companions you can recruit (added on top of base limit).")]
        [SettingPropertyGroup("{=bb_grp_boosts}Player Boosts", GroupOrder = 5)]
        public int CompanionCapBonus { get; set; } = 5;

        [SettingPropertyBool(
            "{=bb_opt_clanparty}Enable Player Clan Parties Limit Boost",
            Order = 6, RequireRestart = false,
            HintText = "{=bb_opt_clanparty_h}Increase the number of parties your clan can create.")]
        [SettingPropertyGroup("{=bb_grp_boosts}Player Boosts", GroupOrder = 5)]
        public bool EnableClanPartyBoost { get; set; } = false;

        [SettingPropertyInteger(
            "{=bb_opt_clanpartybonus}Player Clan Parties Limit Bonus",
            0, 20,
            Order = 7, RequireRestart = false,
            HintText = "{=bb_opt_clanpartybonus_h}How many extra parties your clan can field on top of the base limit.")]
        [SettingPropertyGroup("{=bb_grp_boosts}Player Boosts", GroupOrder = 5)]
        public int ClanPartyBonus { get; set; } = 2;

        // =================================================
        // GROUP 6 — Plunder of War
        // =================================================
        [SettingPropertyBool(
            "{=bb_opt_plunder}Enable Plunder of War",
            Order = 0, RequireRestart = false,
            HintText = "{=bb_opt_plunder_h}Award bonus denars/keepsakes/gear after winning battles against bandits.")]
        [SettingPropertyGroup("{=bb_grp_plunder}Plunder of War", GroupOrder = 6)]
        public bool EnablePlunderSystem { get; set; } = true;

        [SettingPropertyFloatingInteger(
            "{=bb_opt_coinmult}Coin Drop Multiplier",
            0.0f, 3.0f,
            "#0.00",
            Order = 1, RequireRestart = false,
            HintText = "{=bb_opt_coinmult_h}Multiplies bonus denars awarded from defeated bandits.")]
        [SettingPropertyGroup("{=bb_grp_plunder}Plunder of War", GroupOrder = 6)]
        public float CoinDropMultiplier { get; set; } = 1.0f;

        [SettingPropertyInteger(
    "{=bb_opt_plundergear}Equipment Drop Chance Multiplier (%)",
    0, 200, "0",
    Order = 2, RequireRestart = false,
    HintText = "{=bb_opt_plundergear_h}Scales the equipment drop chance for the selected difficulty. 100% uses the default chance.")]
        [SettingPropertyGroup("{=bb_grp_plunder}Plunder of War", GroupOrder = 6)]
        public int PlunderGearChancePercent { get; set; } = 100;


        [SettingPropertyInteger(
            "{=bb_opt_plunderrare}Rare Equipment Chance Multiplier (%)",
            0, 200, "0",
            Order = 3, RequireRestart = false,
            HintText = "{=bb_opt_plunderrare_h}Scales the rare equipment chance for the selected difficulty. 100% uses the default chance.")]
        [SettingPropertyGroup("{=bb_grp_plunder}Plunder of War", GroupOrder = 6)]
        public int PlunderRareChancePercent { get; set; } = 100;


        [SettingPropertyInteger(
            "{=bb_opt_plundermax}Maximum Bonus Equipment",
            0, 15, "0",
            Order = 4, RequireRestart = false,
            HintText = "{=bb_opt_plundermax_h}Maximum bonus equipment per plunder award. Difficulty can impose a lower limit. Does not affect vanilla loot or separate bounty rewards.")]
        [SettingPropertyGroup("{=bb_grp_plunder}Plunder of War", GroupOrder = 6)]
        public int PlunderMaxEquipment { get; set; } = 15;

        [SettingPropertyBool(
            "{=bb_opt_plundernotif}Show Plunder Notification",
            Order = 5, RequireRestart = false,
            HintText = "{=bb_opt_plundernotif_h}Show a popup summarizing plunder after winning a battle against bandits.")]
        [SettingPropertyGroup("{=bb_grp_plunder}Plunder of War", GroupOrder = 6)]
        public bool ShowPlunderNotification { get; set; } = true;

        // -----------------------------------------------
        // Helpers
        // -----------------------------------------------
        public bool IsModEnabled()
        {
            return ModEnabled;
        }

        public BanditDifficulty GetDifficulty()
        {
            int index = DifficultyLevel.SelectedIndex;
            if (index == 1) return BanditDifficulty.Easy;
            if (index == 2) return BanditDifficulty.Medium;
            if (index == 3) return BanditDifficulty.Hard;
            return BanditDifficulty.Default;
        }

        public float GetEffectiveSkillMultiplier()
        {
            return BetterBanditsSettings.Instance.BanditSkillMultiplier;
        }

        public float GetEffectiveLevelMultiplier()
        {
            return BetterBanditsSettings.Instance.BanditTierMultiplier;
        }

    }
}
