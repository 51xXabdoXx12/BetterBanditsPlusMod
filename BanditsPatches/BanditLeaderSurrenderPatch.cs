using HarmonyLib;
using System;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;

namespace BetterBandits
{

    [HarmonyPatch]
    public static class BanditLeaderSurrenderPatch
    {
        [HarmonyTargetMethod]
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(MapEventSide), "Surrender");

        [HarmonyPrefix]
        private static void Prefix(MapEventSide __instance)
        {
            try
            {
                MapEvent mapEvent = __instance?.MapEvent;
                if (mapEvent == null || __instance.MissionSide == mapEvent.PlayerSide) return;

                foreach (MapEventParty mep in __instance.Parties)
                {
                    TroopRoster roster = mep?.Party?.MemberRoster;
                    if (roster == null) continue;

                    for (int i = 0; i < roster.Count; i++)
                    {
                        Hero hero = roster.GetCharacterAtIndex(i)?.HeroObject;
                        if (hero == null || hero == Hero.MainHero) continue;
                        if (hero.Clan == null || !hero.Clan.IsBanditFaction) continue;
                        if (!hero.IsAlive || hero.IsPrisoner || hero.IsWounded) continue;

                        hero.MakeWounded(null, KillCharacterAction.KillCharacterActionDetail.WoundedInBattle);
                        BanditLog.Log("[Surrender] bandit leader wounded for capture: " + hero.Name);
                    }
                }
            }
            catch (Exception e)
            {
                BanditLog.Log("[Surrender] prefix failed: " + e.Message);
            }
        }
    }
}