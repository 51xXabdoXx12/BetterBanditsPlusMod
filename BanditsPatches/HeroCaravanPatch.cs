using HarmonyLib;
using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace BetterBandits
{


    [HarmonyPatch(typeof(Clan), nameof(Clan.CompanionLimit), MethodType.Getter)]
    public static class PlayerCompanionLimitPatch
    {
        public static void Postfix(Clan __instance, ref int __result)
        {
            if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;
            if (!BetterBanditsSettings.Instance.EnableCompanionCapBoost) return;
            if (__instance != Clan.PlayerClan) return;

            __result += BetterBanditsSettings.Instance.CompanionCapBonus;
        }
    }


    [HarmonyPatch(typeof(Clan), nameof(Clan.WarPartyLimit), MethodType.Getter)]
    public static class PlayerClanPartyLimitPatch
    {
        public static void Postfix(Clan __instance, ref int __result)
        {
            if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;
            if (!BetterBanditsSettings.Instance.EnableClanPartyBoost) return;
            if (__instance != Clan.PlayerClan) return;

            __result += BetterBanditsSettings.Instance.ClanPartyBonus;
        }
    }


    }

    
