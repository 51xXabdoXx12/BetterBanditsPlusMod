using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
namespace BetterBandits
{
    [HarmonyPatch(typeof(CharacterObject), "UpgradeTargets", MethodType.Getter)]
    public static class BanditUpgradeTargetsPatch
    {
        // Exact ids confirmed from bandits.xml — every bandit-type NPCCharacter in the file.
        // Public so the loot system (BanditSpoilsBehavior) can share the same whitelist.
        public static readonly List<string> BanditTroopIds = new List<string>
        {
            "bandit_ambusher", "bandit_ambusher_Arch", "bandit_ambusher_Prof",
            "looter", "deserter",
            "sea_raiders_bandit", "sea_raiders_raider", "sea_raiders_chief", "sea_raiders_boss",
            "mountain_bandits_bandit", "mountain_bandits_raider", "mountain_bandits_chief", "mountain_bandits_boss",
            "forest_bandits_bandit", "forest_bandits_raider", "forest_bandits_chief", "forest_bandits_boss",
            "desert_bandits_bandit", "desert_bandits_raider", "desert_bandits_chief", "desert_bandits_boss",
            "steppe_bandits_bandit", "steppe_bandits_raider", "steppe_bandits_chief", "steppe_bandits_boss",
            "mounted_pillager", "mounted_ransacker","southern_pirates_bandit","southern_pirates_raider","southern_pirates_chief"
            ,"sea_hounds_pups","naval_storyline_alley_fight_enemy","sea_hounds","sea_hounds_marksman","sea_hound_captivity","looter_trained_1","looter_trained_2","looter_trained_3"
            ,"looter_archer_1","looter_archer_2","looter_archer_3"
            ,
        };


        // مرتزقة مسموح أن تتطور إليهم قوات الـ bandits (مأخوذة من upgrade_target في bandits.xml)
        public static readonly HashSet<string> AllowedMercenaryTargets = new HashSet<string>
            {
                "wolfskins_tier_1", "wolfskins_tier_2", "wolfskins_tier_3",
                "brotherhood_of_woods_tier_1","brotherhood_of_woods_tier_2","brotherhood_of_woods_tier_3",
                "legion_of_the_betrayed_tier_1","legion_of_the_betrayed_tier_2","legion_of_the_betrayed_tier_3",
                "lakepike_tier_1", "lakepike_tier_2", "lakepike_tier_3",
                "skolderbrotva_tier_1", "skolderbrotva_tier_2", "skolderbrotva_tier_3",
                "beni_zilal_tier_1", "beni_zilal_tier_2", "beni_zilal_tier_3",
                "karakhuzaits_tier_1", "karakhuzaits_tier_2", "karakhuzaits_tier_3",
            };

        private static bool IsAllowedTarget(CharacterObject t)
        {
            if (t == null) return false;
            if (t.StringId != null && AllowedMercenaryTargets.Contains(t.StringId)) return true;
            return IsBanditTroop(t);
        }

        private static readonly HashSet<string> _banditSet = new HashSet<string>(BanditTroopIds);
        private static readonly HashSet<string> _loggedSources = new HashSet<string>();

        public static bool IsBanditTroop(CharacterObject c)
        {
            if (c == null) return false;
            if (c.StringId != null && _banditSet.Contains(c.StringId)) return true;
            return c.Culture != null && c.Culture.IsBandit;
        }

        // يعيد نفس المصفوفة إن لم يكن هناك شيء يُحذف
        public static CharacterObject[] FilterTargets(CharacterObject source, CharacterObject[] targets)
        {
            if (targets == null || targets.Length == 0) return targets;

            bool anyForeign = false;
            foreach (var t in targets)
                if (t != null && !IsAllowedTarget(t)) { anyForeign = true; break; }
            if (!anyForeign) return targets;

            var kept = targets.Where(IsAllowedTarget).ToArray();  // مصفوفة فارغة إن لم يبقَ شيء، وليست null

            if (source != null && source.StringId != null && _loggedSources.Add(source.StringId))
                BanditLog.Log("[UpgradeFilter] " + source.StringId + ": removed "
                    + (targets.Length - kept.Length) + " non-bandit upgrade target(s)");
            return kept;
        }

        public static void Postfix(CharacterObject __instance, ref CharacterObject[] __result)
        {
            try
            {
                if (__result == null || __result.Length == 0) return;

                var s = BetterBanditsSettings.Instance;
                if (s == null || !s.ModEnabled) return;

                if (!IsBanditTroop(__instance)) return;       // قوات المماليك لا تتأثر
                __result = FilterTargets(__instance, __result);

            }

            catch { /* لا تُخرج استثناء من Harmony patch */ }
        }
    }

    // احتياطي: Harmony قد لا يلتقط getter بسيط إن كان الـ JIT قد دمجه (inlining).
    // عند بدء الجلسة نصفّي مصفوفات القوات نفسها مباشرة.
    public class BanditUpgradeFilterBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            try
            {
                var s = BetterBanditsSettings.Instance;
                if (s == null || !s.ModEnabled) return;

                var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                PropertyInfo prop = typeof(CharacterObject).GetProperty("UpgradeTargets", flags);
                MethodInfo setter = prop != null ? prop.GetSetMethod(true) : null;
                FieldInfo backing = typeof(CharacterObject).GetField("<UpgradeTargets>k__BackingField", flags);

                int changed = 0, failed = 0;
                foreach (var c in Game.Current.ObjectManager.GetObjectTypeList<CharacterObject>().ToList())
                {
                    if (c == null || !BanditUpgradeTargetsPatch.IsBanditTroop(c)) continue;

                    var current = c.UpgradeTargets;
                    var filtered = BanditUpgradeTargetsPatch.FilterTargets(c, current);
                    if (ReferenceEquals(current, filtered)) continue;   // لا شيء للحذف (أو الـ patch فعل ذلك)

                    if (setter != null) setter.Invoke(c, new object[] { filtered });
                    else if (backing != null) backing.SetValue(c, filtered);
                    else { failed++; continue; }
                    changed++;
                }

                BanditLog.Log("[UpgradeFilter] session launched: filtered " + changed
                    + " troop(s), could not set " + failed);
            }
            catch (Exception ex)
            {
                BanditLog.Log("[UpgradeFilter] session filter failed: " + ex.Message);
            }
        }
    }
}
    
