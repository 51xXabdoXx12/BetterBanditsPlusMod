using HarmonyLib;
using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;

namespace BetterBandits
{
    internal static class BanditSpeakerPatch
    {
        private const string HelperType = "TaleWorlds.CampaignSystem.Conversation.ConversationHelper";
        private const string TargetName = "GetConversationCharacterPartyLeader";

        private static readonly HashSet<string> _spoke = new HashSet<string>();

        public static void Apply(Harmony harmony)
        {
            var type = AccessTools.TypeByName(HelperType);
            var target = type != null ? AccessTools.Method(type, TargetName) : null;
            if (target == null) { BanditLog.Log("[Speaker] target not found, patch skipped"); return; }
            try
            {
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(BanditSpeakerPatch), nameof(Postfix)));
                BanditLog.Log("[Speaker] patched " + target.DeclaringType.FullName + "." + target.Name);
            }
            catch (Exception e) { BanditLog.Log("[Speaker] patch failed: " + e.Message); }
        }

        // إن كان الطرف الآخر باندت، يتحدث قائده بدل أول جندي
        public static void Postfix(PartyBase party, ref CharacterObject __result)
        {
            try
            {
                MobileParty mp = party != null ? party.MobileParty : null;
                if (mp == null || !mp.IsBandit) return;

                Hero leader = mp.LeaderHero;
                if (leader == null || leader.CharacterObject == null) return;

                if (!ReferenceEquals(__result, leader.CharacterObject))
                {
                    __result = leader.CharacterObject;
                    if (_spoke.Add(mp.StringId)) BanditLog.Log("[Speaker] leader chosen to speak in " + mp.StringId);
                }
            }
            catch (Exception e)
            {
                BanditLog.Log("[Speaker] postfix failed: " + e.Message);
            }
        }
    }
}