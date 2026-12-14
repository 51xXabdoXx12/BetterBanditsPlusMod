using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.MountAndBlade;

namespace BetterBandits
{
    // يحتفظ بمراجع الشخصيات المجندة في الجلسة الحالية فقط.
    public static class HallRecruitMarkerRegistry
    {
        private static readonly HashSet<Hero> RecruitedHeroes =
            new HashSet<Hero>();

        public static void Register(Hero hero)
        {
            if (hero != null)
                RecruitedHeroes.Add(hero);
        }

        public static bool Contains(Hero hero)
        {
            return hero != null && RecruitedHeroes.Contains(hero);
        }

        public static bool HasHeroes
        {
            get { return RecruitedHeroes.Count > 0; }
        }

        public static void Clear()
        {
            RecruitedHeroes.Clear();
        }
    }

    [HarmonyPatch]
    public static class HallRecruitMarkerPatch
    {
        private static Type _markerType;

        private static PropertyInfo _targetsProperty;
        private static PropertyInfo _targetProperty;
        private static PropertyInfo _iconTypeProperty;
        private static PropertyInfo _nameTypeProperty;
        private static PropertyInfo _isEnemyProperty;
        private static PropertyInfo _isFriendlyProperty;

        private static bool _disabledAfterError;

        private static readonly HashSet<Hero> LoggedHeroes =
            new HashSet<Hero>();

        private static bool Prepare()
        {
            Type vmType = AccessTools.TypeByName(
                "SandBox.ViewModelCollection.Missions.NameMarker." +
                "MissionNameMarkerVM");

            _markerType = AccessTools.TypeByName(
                "SandBox.ViewModelCollection.Missions.NameMarker." +
                "Targets.MissionAgentMarkerTargetVM");

            if (vmType == null || _markerType == null)
            {
                BanditLog.Log(
                    "[HallMarker] Marker types not found; patch skipped.");

                return false;
            }

            _targetsProperty = AccessTools.Property(vmType, "Targets");
            _targetProperty = AccessTools.Property(_markerType, "Target");
            _iconTypeProperty = AccessTools.Property(_markerType, "IconType");
            _nameTypeProperty = AccessTools.Property(_markerType, "NameType");
            _isEnemyProperty = AccessTools.Property(_markerType, "IsEnemy");
            _isFriendlyProperty = AccessTools.Property(_markerType, "IsFriendly");

            bool ready =
                AccessTools.Method(
                    vmType,
                    "Tick",
                    new[] { typeof(float) }) != null &&
                _targetsProperty != null &&
                _targetProperty != null &&
                _iconTypeProperty != null &&
                _nameTypeProperty != null &&
                _isEnemyProperty != null &&
                _isFriendlyProperty != null;

            if (!ready)
            {
                BanditLog.Log(
                    "[HallMarker] Required marker members not found; " +
                    "patch skipped.");
            }

            return ready;
        }

        private static MethodBase TargetMethod()
        {
            Type vmType = AccessTools.TypeByName(
                "SandBox.ViewModelCollection.Missions.NameMarker." +
                "MissionNameMarkerVM");

            return AccessTools.Method(
                vmType,
                "Tick",
                new[] { typeof(float) });
        }

        private static void Postfix(object __instance)
        {
            if (_disabledAfterError ||
                !HallRecruitMarkerRegistry.HasHeroes ||
                __instance == null)
            {
                return;
            }

            try
            {
                IEnumerable targets =
                    _targetsProperty.GetValue(__instance, null)
                    as IEnumerable;

                if (targets == null)
                    return;

                foreach (object marker in targets)
                {
                    if (marker == null ||
                        !_markerType.IsInstanceOfType(marker))
                    {
                        continue;
                    }

                    Agent agent =
                        _targetProperty.GetValue(marker, null)
                        as Agent;

                    if (agent == null || !agent.IsActive())
                        continue;

                    CharacterObject character =
                        agent.Character as CharacterObject;

                    Hero hero = character != null
                        ? character.HeroObject
                        : null;

                    if (!HallRecruitMarkerRegistry.Contains(hero))
                        continue;

                    // لا نعرضه كصديق إلا بعد تحقق التجنيد الفعلي.
                    if (!hero.IsAlive ||
                        hero.CompanionOf != Clan.PlayerClan ||
                        hero.PartyBelongedTo != MobileParty.MainParty)
                    {
                        continue;
                    }

                    // مفاتيح تنسيق داخل واجهة اللعبة، وليست نصوص حوار.
                    _iconTypeProperty.SetValue(
                        marker, "character", null);

                    _nameTypeProperty.SetValue(
                        marker, "Friendly", null);

                    _isEnemyProperty.SetValue(
                        marker, false, null);

                    _isFriendlyProperty.SetValue(
                        marker, true, null);

                    if (LoggedHeroes.Add(hero))
                    {
                        BanditLog.Log(
                            "[HallMarker] Friendly marker updated: " +
                            hero.StringId);
                    }
                }
            }
            catch (Exception ex)
            {
                // لا نكرر الاستثناء كل إطار.
                _disabledAfterError = true;

                BanditLog.Log(
                    "[HallMarker] Update failed; patch disabled: " + ex);
            }
        }
    }
}