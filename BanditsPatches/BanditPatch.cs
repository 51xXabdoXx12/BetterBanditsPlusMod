using BetterBandits;
using HarmonyLib;
using MCM.Abstractions;
using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Conversation.Tags;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameComponents; // Often where LootManager lives
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using static TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultPerks;

namespace BetterBandits
{
    // -------------------------------------------------------
    // PATCH 1 — Skill multiplier
    // -------------------------------------------------------
    [HarmonyPatch(typeof(CharacterObject), nameof(CharacterObject.GetSkillValue))]
    public static class BanditSkillReadPatch
    {
        public static void Postfix(CharacterObject __instance, SkillObject skill, ref int __result)
        {
            if (__instance == null) return;
            if (__instance.Occupation != Occupation.Bandit) return;
            if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;

            float multiplier = BetterBanditsSettings.Instance.GetEffectiveSkillMultiplier();
            if (multiplier <= 1.0f) return;

            __result = (int)(__result * multiplier);
        }
    }

    [HarmonyPatch(typeof(DefaultPartySpeedCalculatingModel), "CalculateBaseSpeed")]
    public static class BanditSpeedPatch
    {
        public static void Postfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            if (mobileParty == null || !mobileParty.IsBandit) return;
            if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;

            float multiplier = BetterBanditsSettings.Instance.BanditSpeedMultiplier;
            if (Math.Abs(multiplier - 1.0f) < 0.01f) return;

            __result.AddFactor(multiplier - 1.0f, new TextObject("{=bb_factor_speed}Bandit Speed Modifier")
);
        }
    }
    // -------------------------------------------------------
    // PATCH 2 — Level multiplier
    // -------------------------------------------------------
    [HarmonyPatch(typeof(CharacterObject), "Tier", MethodType.Getter)]
    public static class BanditTierPatch
    {
        public static void Postfix(CharacterObject __instance, ref int __result)
        {
            if (__instance == null || __instance.Occupation != Occupation.Bandit || BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled)
                return;

            float multiplier = BetterBanditsSettings.Instance.BanditTierMultiplier;
            if (multiplier == 1f) return;

            int newTier = (int)System.Math.Round(__result * multiplier);
            __result = System.Math.Min(6, System.Math.Max(0, newTier));
        }
    }

    // NOTE: the old BanditPartySizeBehavior (min/max party size override +
    // looter-mix) was removed - party sizing is now handled entirely by
    // BanditPowerBehavior's power-mode cap (CurrentPartySizeCap).

}





// -------------------------------------------------------
// BANDIT LEADER BEHAVIOR
// -------------------------------------------------------
public class BanditLeaderBehavior : CampaignBehaviorBase
{
    public HashSet<Hero> _banditLeaders = new HashSet<Hero>();
    private List<Hero> _pendingDefeatedLeaders = new List<Hero>();

    private HashSet<string> _wandererNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public static BanditLeaderBehavior Current;
    public override void RegisterEvents()
    {
        Current = this;
        CampaignEvents.MobilePartyCreated.AddNonSerializedListener(this, OnMobilePartyCreated);
        CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
        CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        CampaignEvents.OnGameLoadedEvent.AddNonSerializedListener(this, OnGameLoaded);
        CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
        CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunchedMenus);
        CampaignEvents.HeroPrisonerTaken
    .AddNonSerializedListener(this, OnDefeatedLeaderTakenPrisoner);
    }

    public bool TryRecruitPrisonerAsCompanion(Hero original)
    {
        Hero companion = null;
        bool bountyMoved = false;

        BanditBountyBehavior bounty = BanditBountyBehavior.Current;

        try
        {
            if (original == null ||
                !original.IsAlive ||
                !original.IsPrisoner ||
                original.PartyBelongedToAsPrisoner != PartyBase.MainParty ||
                !_banditLeaders.Contains(original))
            {
                BanditLog.Log("[Recruit] Original prisoner is no longer valid.");
                return false;
            }

            if (Clan.PlayerClan == null ||
                MobileParty.MainParty == null ||
                Clan.PlayerClan.Companions.Count >= Clan.PlayerClan.CompanionLimit)
            {
                BanditLog.Log("[Recruit] No companion slot is available.");
                return false;
            }

            if (bounty == null)
            {
                BanditLog.Log("[Recruit] Bounty behavior unavailable.");
                return false;
            }

            bool wanted = BanditBountyBehavior.IsWantedLeader(original);

            if (wanted)
            {
                int gold;
                string townId;

                if (!bounty.TryGetRecruitBounty(original, out gold, out townId))
                {
                    BanditLog.Log("[Recruit] Wanted bounty is not ready.");
                    return false;
                }
            }

            WandererSnapshot snap = TakeSnapshot(original);

            var templates = Game.Current.ObjectManager
                .GetObjectTypeList<CharacterObject>()
                .Where(c =>
                    c != null &&
                    c.Occupation == Occupation.Wanderer &&
                    c.HeroObject == null &&
                    c.IsFemale == snap.Female)
                .ToList();

            if (templates.Count == 0)
            {
                BanditLog.Log("[Recruit] No matching wanderer template.");
                return false;
            }

            var sameCulture = templates
                .Where(c => c.Culture == snap.Culture)
                .ToList();

            var pool = sameCulture.Count > 0 ? sameCulture : templates;

            CharacterObject template =
                pool[MBRandom.RandomInt(0, pool.Count)];

            companion = HeroCreator.CreateSpecialHero(
                template,
                null,
                null,
                null,
                snap.Age);

            if (companion == null)
            {
                BanditLog.Log("[Recruit] CreateSpecialHero returned null.");
                return false;
            }

            string name = snap.Name;

            companion.SetName(
                new TextObject("{=!}" + name),
                new TextObject("{=!}" + name));

            companion.Weight = snap.Weight;
            companion.Build = snap.Build;

            foreach (var skill in snap.Skills)
            {
                companion.HeroDeveloper.SetInitialSkillLevel(
                    skill.Key,
                    skill.Value);
            }

            ApplyGear(companion, snap.Gear);
            BanditLeaderBuilder.ApplyCivilianEquipment(
                companion,
                snap.Culture);

            ApplyFace(companion, snap);
            MarkKnownToPlayer(companion);

            companion.ChangeState(Hero.CharacterStates.Active);

            AddCompanionAction.Apply(Clan.PlayerClan, companion);
            AddHeroToPartyAction.Apply(
                companion,
                MobileParty.MainParty,
                false);

            if (companion.CompanionOf != Clan.PlayerClan ||
                companion.PartyBelongedTo != MobileParty.MainParty)
            {
                throw new InvalidOperationException(
                    "Companion was not added to the player's clan and party.");
            }

            if (wanted)
            {
                if (!bounty.TryMoveClaimToRecruitFine(
                        original,
                        companion))
                {
                    throw new InvalidOperationException(
                        "Could not move bounty to companion fine.");
                }

                bountyMoved = true;
            }

            // KillCharacterAction handles the captive's removal.
            // The bounty claim has already been moved before this call.
            KillCharacterAction.ApplyByRemove(original, false);

            if (!original.IsDead)
            {
                throw new InvalidOperationException(
                    "Original leader removal was not confirmed.");
            }

            _banditLeaders.Remove(original);
            _pendingDefeatedLeaders.Remove(original);

            if (wanted)
                bounty.CompleteRecruitFine(original);

            BanditLog.Log(
                "[Recruit] " + original.StringId +
                " became companion " + companion.StringId);

            InformationManager.DisplayMessage(
                new InformationMessage(
                    wanted
                        ? BBText.S(
                            "bb_recruit_wanted_success",
                            "{NAME} joined your party. Pay the bounty in the assigned town to clear the charges.",
                            ("NAME", companion.Name.ToString()))
                        : BBText.S(
                            "bb_recruit_success",
                            "{NAME} joined your party.",
                            ("NAME", companion.Name.ToString())),
                    TaleWorlds.Library.Color.FromUint(0xFF66CC66)));

            return true;
        }
        catch (Exception e)
        {
            BanditLog.Log("[Recruit] Failed: " + e);

            // If removal already succeeded, do not roll back into a dead prisoner.
            if (original != null && original.IsDead)
            {
                _banditLeaders.Remove(original);
                _pendingDefeatedLeaders.Remove(original);

                if (bountyMoved && bounty != null)
                    bounty.CompleteRecruitFine(original);

                BanditLog.Log(
                    "[Recruit] Original is dead after an error. " +
                    "Check the companion and bounty state.");

                return companion != null &&
                       companion.CompanionOf == Clan.PlayerClan &&
                       companion.PartyBelongedTo == MobileParty.MainParty;
            }

            if (bountyMoved && bounty != null)
            {
                try
                {
                    bounty.RollBackRecruitFine(original, companion);
                }
                catch (Exception rollbackError)
                {
                    BanditLog.Log(
                        "[Recruit] Bounty rollback failed: " + rollbackError);
                }
            }

            if (companion != null && companion.IsAlive)
            {
                try
                {
                    if (companion.CompanionOf == Clan.PlayerClan)
                    {
                        RemoveCompanionAction.ApplyAfterQuest(
                            Clan.PlayerClan,
                            companion);
                    }

                    if (companion.IsAlive)
                        KillCharacterAction.ApplyByRemove(companion, false);
                }
                catch (Exception cleanupError)
                {
                    BanditLog.Log(
                        "[Recruit] Companion cleanup failed: " + cleanupError);
                }
            }

            return false;
        }
    }
    private void ProcessPendingDefeatedLeaders()
    {
        if (_pendingDefeatedLeaders == null ||
            _pendingDefeatedLeaders.Count == 0)
        {
            return;
        }

        // Do not convert while the player encounter or battle is active.
        if (PlayerEncounter.Current != null)
            return;

        if (MobileParty.MainParty != null &&
            MobileParty.MainParty.MapEvent != null)
        {
            return;
        }

        var settings = BetterBanditsSettings.Instance;

        if (settings == null || !settings.ModEnabled)
            return;

        float chance = GetWandererChance(settings.GetDifficulty());

        foreach (Hero leader in _pendingDefeatedLeaders.ToList())
        {
            if (leader == null || !leader.IsAlive)
            {
                _pendingDefeatedLeaders.Remove(leader);
                continue;
            }

            // If the hero is still participating in a battle, wait.
            if (leader.PartyBelongedTo != null &&
                leader.PartyBelongedTo.MapEvent != null)
            {
                continue;
            }

            // Remove before rolling so this candidate is processed once.
            _pendingDefeatedLeaders.Remove(leader);

            if (!_banditLeaders.Contains(leader))
                continue;

            if (leader.IsPrisoner ||
                leader.PartyBelongedToAsPrisoner != null)
            {
                BanditLog.Log(
                    "[Wanderer] conversion skipped: prisoner " +
                    leader.StringId);
                continue;
            }

            if (BanditBountyBehavior.IsWantedLeader(leader))
                continue;
            if (leader.PartyBelongedTo != null &&
                leader.PartyBelongedTo.IsActive)
            {
                BanditLog.Log(
                    "[Wanderer] conversion skipped: leader belongs to an active party.");

                continue;
            }
            float roll = MBRandom.RandomFloat;

            if (roll >= chance)
            {
                BanditLog.Log(
                    "[Wanderer] " + leader.Name +
                    " not converted (roll " +
                    roll.ToString("0.000") + " >= " +
                    chance.ToString("0.000") + ")");
                continue;
            }

            BanditLog.Log(
                "[Wanderer] conversion selected for " +
                leader.Name + " (roll " +
                roll.ToString("0.000") + ")");

            DetachFromOwnParty(leader);
            ConvertDefeatedLeader(leader, false);
        }

        // Create queued wanderers immediately after processing.
        ProcessPendingWanderers();
    }
    private void OnDefeatedLeaderTakenPrisoner(
    PartyBase captor,
    Hero prisoner)
    {
        if (prisoner == null || _pendingDefeatedLeaders == null)
            return;

        if (_pendingDefeatedLeaders.Remove(prisoner))
        {
            BanditLog.Log(
                "[Wanderer] pending conversion cancelled: " +
                prisoner.StringId +
                " was captured by " +
                (captor != null ? captor.Name.ToString() : "unknown"));
        }
    }
    private List<Hero> GetWantedPrisoners()
    {
        var res = new List<Hero>();
        var roster = MobileParty.MainParty?.PrisonRoster;
        if (roster == null) return res;

        foreach (var el in roster.GetTroopRoster())
        {
            Hero h = el.Character != null ? el.Character.HeroObject : null;
            if (h != null && _wantedPrisonerIds.Contains(h.StringId)) res.Add(h);
        }
        return res;
    }
    private HashSet<string> _wantedPrisonerIds = new HashSet<string>();

    // يفصل القائد عن قائمة حزبه (جنود ومصابين) قبل تحويله
    private static void DetachFromOwnParty(Hero hero)
    {
        if (hero == null || hero.CharacterObject == null) return;
        try
        {
            MobileParty src = hero.PartyBelongedTo;
            if (src == null) return;

            TroopRoster roster = src.MemberRoster;
            int total = 0;
            int wounded = 0;

            for (int i = 0; i < roster.Count; i++)
            {
                if (ReferenceEquals(roster.GetCharacterAtIndex(i), hero.CharacterObject))
                {
                    total += roster.GetElementNumber(i);
                    wounded += roster.GetElementWoundedNumber(i);
                }
            }

            if (total > 0)
                roster.AddToCounts(hero.CharacterObject, -total, false, -wounded);

            BanditLog.Log("[Wanderer] detached " + hero.Name + " from " + src.StringId);
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Wanderer] detach failed: " + e.Message);
        }
    }

    // يزيل القائد من أي قائمة أسرى (حزب أو مدينة)
    private static void RemoveFromAnyPrisonRoster(Hero hero)
    {
        if (hero == null || hero.CharacterObject == null) return;
        try
        {
            foreach (MobileParty party in MobileParty.All.ToList())
            {
                TroopRoster roster = party?.PrisonRoster;
                if (roster == null) continue;
                int count = roster.GetTroopCount(hero.CharacterObject);
                if (count > 0) roster.AddToCounts(hero.CharacterObject, -count);
            }
            foreach (Settlement settlement in Settlement.All.ToList())
            {
                TroopRoster roster = settlement?.Party?.PrisonRoster;
                if (roster == null) continue;
                int count = roster.GetTroopCount(hero.CharacterObject);
                if (count > 0) roster.AddToCounts(hero.CharacterObject, -count);
            }
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Prison] remove failed: " + e.Message);
        }
    }
    private void OnSessionLaunchedMenus(CampaignGameStarter starter)
    {
        starter.AddGameMenuOption("town_tavern", "bb_sell_wanted",
    "{=bb_menu_sell}Sell the captured wanted bandit for the bounty",
    args =>
    {
        args.optionLeaveType = GameMenuOption.LeaveType.Trade;
        return GetWantedPrisoners().Count > 0;
    },
    args => SellWantedPrisoners(),
    false, 5);
    }

    private void SellWantedPrisoners()
    {
        var list = GetWantedPrisoners();
        int total = 0;

        foreach (Hero h in list)
        {
            try
            {
                total += BanditBountyBehavior.RollBountyGold();
                _wantedPrisonerIds.Remove(h.StringId);
                EndCaptivityAction.ApplyByEscape(h, null);   // يزيله من الأسرى أولاً
                if (h.IsAlive) KillCharacterAction.ApplyByRemove(h, false);
            }
            catch (System.Exception e) { BanditLog.Log("[Sell] failed: " + e.Message); }
        }

        if (total > 0)
        {
            Hero.MainHero.ChangeHeroGold(total);
            InformationManager.DisplayMessage(new InformationMessage(
                BBText.S("bb_msg_bounty", "Bounty received: +{GOLD} denars.", ("GOLD", total.ToString())),
                TaleWorlds.Library.Color.FromUint(0xFFD700FF)));
        }
    }


    private void OnHourlyTick()
    {
        // Old automatic wanderer conversion is disabled.
        BackfillLeaders(3);
    }



    // أقرب مدينة (فيها حانة) للاعب، وتفضّل غير المعادية لأنك ما تقدر تدخل حانة مدينة عدو
    private static Settlement FindNearestTavernTown()
    {
        var from = MobileParty.MainParty;
        if (from == null) return null;

        var myFaction = Hero.MainHero.MapFaction;
        Settlement bestSafe = null, bestAny = null;
        float safeD = float.MaxValue, anyD = float.MaxValue;

        foreach (var s in Settlement.All)
        {
            if (s == null || !s.IsTown) continue;

            float d = s.Position.DistanceSquared(from.Position);
            if (d < anyD) { anyD = d; bestAny = s; }

            bool hostile = s.MapFaction != null && myFaction != null &&
                           FactionManager.IsAtWarAgainstFaction(myFaction, s.MapFaction);
            if (!hostile && d < safeD) { safeD = d; bestSafe = s; }
        }
        return bestSafe ?? bestAny;
    }

    private void OnMapEventEnded(MapEvent mapEvent)
    {
        if (mapEvent == null) return;

        // 1) جديد: قائد مهزوم ومصاب قد يصير wanderer


        // 2) تنظيف قديم: القادة الأسرى عند أطراف غير اللاعب يُحذفون (بلا قرعة تحويل)
        var allParties = mapEvent.AttackerSide.Parties
            .Concat(mapEvent.DefenderSide.Parties)
            .ToList();

        foreach (MapEventParty ep in allParties)
        {
            if (ep?.Party == null) continue;
            // لا نلمس الأسرى اللي أخذهم اللاعب
            if (ep.Party == MobileParty.MainParty?.Party) continue;
            var prisonersToKill = new List<Hero>();
            foreach (TroopRosterElement element in ep.Party.PrisonRoster.GetTroopRoster())
            {
                if (element.Character == null || !element.Character.IsHero) continue;
                Hero prisonerHero = element.Character.HeroObject;
                if (prisonerHero == null || !_banditLeaders.Contains(prisonerHero)) continue;
                if (BanditBountyBehavior.IsWantedLeader(prisonerHero)) continue;

                prisonersToKill.Add(prisonerHero);
            }

            foreach (Hero hero in prisonersToKill)
            {
                try
                {
                    // Recheck the actual captor before removing the hero.
                    if (hero == null ||
                        !hero.IsAlive ||
                        !hero.IsPrisoner ||
                        hero.PartyBelongedToAsPrisoner != ep.Party ||
                        ep.Party == PartyBase.MainParty ||
                        BanditBountyBehavior.IsWantedLeader(hero))
                    {
                        continue;
                    }

                    KillCharacterAction.ApplyByRemove(hero, false);

                    if (hero.IsDead)
                    {
                        _banditLeaders.Remove(hero);

                        BanditLog.Log(
                            "[Leader] non-player prisoner removed: " +
                            hero.StringId);
                    }
                    else
                    {
                        BanditLog.Log(
                            "[Leader] removal not confirmed: " +
                            hero.StringId);
                    }
                }
                catch (Exception e)
                {
                    BanditLog.Log(
                        "[Leader] non-player prisoner removal failed: " + e);
                }
            }
        }

    }

    private void TryWanderersFromDefeatedLeaders(MapEvent mapEvent)
    {
        var settings = BetterBanditsSettings.Instance;

        if (mapEvent == null ||
            settings == null ||
            !settings.ModEnabled)
        {
            return;
        }

        BattleSideEnum winner = mapEvent.WinningSide;

        // The player must have participated and won.
        if (winner == BattleSideEnum.None ||
            !mapEvent.IsPlayerMapEvent ||
            mapEvent.PlayerSide != winner)
        {
            return;
        }

        BattleSideEnum loserSide =
            winner == BattleSideEnum.Attacker
                ? BattleSideEnum.Defender
                : BattleSideEnum.Attacker;

        MapEventSide losing = mapEvent.GetMapEventSide(loserSide);

        if (losing == null)
            return;

        if (_pendingDefeatedLeaders == null)
            _pendingDefeatedLeaders = new List<Hero>();

        foreach (MapEventParty ep in losing.Parties.ToList())
        {
            if (ep?.Party == null)
                continue;
            MobileParty defeatedParty = ep.Party.MobileParty;

            // Do not queue a leader while the defeated party is still active.
            // If the party cannot be checked, skip it for safety.
            if (defeatedParty == null || defeatedParty.IsActive)
            {
                BanditLog.Log(
                    "[Wanderer] skipped: defeated party is still active or unavailable.");
                continue;
            }

            var candidates = new HashSet<Hero>(WoundedTrackedLeaders(ep));

            Hero partyLeader = ep.Party.MobileParty?.LeaderHero;

            if (partyLeader != null && _banditLeaders.Contains(partyLeader))
                candidates.Add(partyLeader);

            foreach (Hero leader in candidates)
            {
                if (leader == null || !leader.IsAlive)
                    continue;

                if (BanditBountyBehavior.IsWantedLeader(leader))
                    continue;

                if (leader.IsPrisoner ||
                    leader.PartyBelongedToAsPrisoner != null)
                {
                    BanditLog.Log(
                        "[Wanderer] not queued: prisoner " +
                        leader.StringId);
                    continue;
                }

                if (!_pendingDefeatedLeaders.Contains(leader))
                {
                    _pendingDefeatedLeaders.Add(leader);

                    BanditLog.Log(
                        "[Wanderer] pending outcome: " +
                        leader.StringId);
                }
            }
        }
    }
    // القادة المتتبَّعون الذين سقطوا مصابين (لا ميتين) في هذه المعركة
    private List<Hero> WoundedTrackedLeaders(MapEventParty ep)
    {
        var result = new List<Hero>();
        try
        {
            var wounded = ep.WoundedInBattle;   // TroopRoster: من سقطوا مصابين
            if (wounded == null) return result;

            int heroes = 0;
            foreach (TroopRosterElement el in wounded.GetTroopRoster())
            {
                Hero h = el.Character != null ? el.Character.HeroObject : null;
                if (h == null) continue;
                heroes++;
                if (_banditLeaders.Contains(h)) result.Add(h);
            }
            BanditLog.Log("[Wanderer] wounded roster of " + ep.Party.Name + ": heroes=" + heroes + ", tracked leaders=" + result.Count);
        }
        catch (System.Exception e) { BanditLog.Log("[Wanderer] wounded lookup failed: " + e.Message); }
        return result;
    }
    public const bool CopyToCivilianToo = true;   // الحانة تعرض نفس شكل المعركة

    private static void CopyAllSlots(Equipment from, Equipment to)
    {
        if (from == null || to == null) return;
        for (int k = 0; k < (int)EquipmentIndex.NumEquipmentSetSlots; k++)
        {
            var idx = (EquipmentIndex)k;
            to[idx] = from[idx];   // يشمل الأسلحة والدروع والحصان، ويمسح بقايا القالب
        }
    }

    private static void ApplyGear(Hero w, Equipment gear)
    {
        if (w == null || gear == null) return;
        try
        {
            CopyAllSlots(gear, w.BattleEquipment);

            if (CopyToCivilianToo)
                CopyAllSlots(gear, w.CivilianEquipment);

            BanditLog.Log("[Wanderer] full gear copied to " + w.Name
                + " (head=" + w.BattleEquipment[EquipmentIndex.Head].Item?.Name
                + ", weapon0=" + w.BattleEquipment[EquipmentIndex.Weapon0].Item?.Name + ")");
        }
        catch (System.Exception e) { BanditLog.Log("[Wanderer] ApplyGear failed: " + e.Message); }
    }
    private void ConvertDefeatedLeader(Hero leader, bool wanted)
    {
        if (leader == null ||
        !leader.IsAlive ||
        leader.IsPrisoner ||
        leader.PartyBelongedToAsPrisoner != null)
        {
            BanditLog.Log("[Wanderer] conversion skipped: leader is not free.");
            return;
        }
        var snap = TakeSnapshot(leader);
        snap.Wanted = wanted;
        _pendingWanderers.Add(snap);
        BanditLog.Log("[Wanderer] queued " + leader.Name + " wanted=" + wanted);

        try
        {
            if (leader.IsPrisoner) EndCaptivityAction.ApplyByEscape(leader, null);
            RemoveFromAnyPrisonRoster(leader);
            _banditLeaders.Remove(leader);
            if (leader.IsAlive) KillCharacterAction.ApplyByRemove(leader, false);
        }
        catch (System.Exception e) { BanditLog.Log("[Wanderer] old leader removal: " + e.Message); }
    }

    private void OnGameLoaded(CampaignGameStarter starter)
    {
        try
        {
            // Re-discover all bandit heroes from old saves
            foreach (Hero hero in Hero.AllAliveHeroes.ToList())
            {
                if (hero == null) continue;
                if (hero.Occupation == Occupation.Bandit && hero.IsActive)
                    _banditLeaders.Add(hero);
            }

            // Kill any bandit leaders that are already prisoners of non-player parties
            foreach (Hero hero in _banditLeaders.ToList())
            {
                if (hero == null || !hero.IsAlive) continue;
                if (!hero.IsPrisoner) continue;
                if (BanditBountyBehavior.IsWantedLeader(hero)) continue;

                PartyBase captorParty = hero.PartyBelongedToAsPrisoner;
                if (captorParty == MobileParty.MainParty?.Party) continue;
                try
                {
                    // Never remove a prisoner held by the player.
                    if (hero.IsPrisoner &&
                        hero.PartyBelongedToAsPrisoner != null &&
                        hero.PartyBelongedToAsPrisoner != PartyBase.MainParty &&
                        !BanditBountyBehavior.IsWantedLeader(hero))
                    {
                        KillCharacterAction.ApplyByRemove(hero, false);

                        if (hero.IsDead)
                        {
                            _banditLeaders.Remove(hero);

                            BanditLog.Log(
                                "[Leader] loaded non-player prisoner removed: " +
                                hero.StringId);
                        }
                    }
                }
                catch (Exception e)
                {
                    BanditLog.Log(
                        "[Leader] loaded prisoner removal failed: " + e);
                }

            }
            CleanupBanditLeaders();
            RemoveStrayBanditHeroes();
            RepairOrphanedPrisoners();
            CleanupEmptyBanditParties();
        }
        catch { }
    }

    private void CleanupEmptyBanditParties()
    {
        var partiesToDestroy = new List<MobileParty>();
        foreach (var party in MobileParty.All.ToList())
        {
            if (party == null || !party.IsBandit || !party.IsActive) continue;
            if (party.MapEvent != null) continue;          // لا تلمس حزب داخل معركة
            if (party.LeaderHero != null &&
    _pendingDefeatedLeaders != null &&
    _pendingDefeatedLeaders.Contains(party.LeaderHero))
                continue;
            ReleaseHeroPrisoners(party);
            int nonHeroCount = 0;
            foreach (var element in party.MemberRoster.GetTroopRoster())
                if (element.Character != null && !element.Character.IsHero)
                    nonHeroCount += element.Number;

            if (nonHeroCount <= 1)
                partiesToDestroy.Add(party);
        }

        foreach (var party in partiesToDestroy)
        {
            try
            {
                if (party.MapEvent != null) continue;

                // Kill the leader FIRST, otherwise he survives and gets teleported into a town
                Hero leader = party.LeaderHero;
                if (leader != null && leader.IsAlive && leader.Clan != null && leader.Clan.IsBanditFaction)
                {
                    _banditLeaders.Remove(leader);
                    KillCharacterAction.ApplyByRemove(leader, false);
                }

                if (party.IsActive)
                    DestroyPartyAction.Apply(null, party);
            }
            catch (System.Exception e) { BanditLog.Log("[Leader] cleanup failed: " + e.Message); }
        }
    }
    // Never delete a bandit party that still holds lords/companions as prisoners.
    private static void ReleaseHeroPrisoners(MobileParty party)
    {
        try
        {
            var heroes = new List<Hero>();
            foreach (var el in party.PrisonRoster.GetTroopRoster())
                if (el.Character != null && el.Character.IsHero && el.Character.HeroObject != null)
                    heroes.Add(el.Character.HeroObject);

            foreach (Hero h in heroes)
            {
                if (h == Hero.MainHero) continue;
                if (h.IsPrisoner) EndCaptivityAction.ApplyByEscape(h, null);
            }
        }
        catch (System.Exception e) { BanditLog.Log("[Leader] release prisoners failed: " + e.Message); }
    }

    private static bool IsOrphanedPrisoner(Hero h)
    {
        if (h == null || h == Hero.MainHero || !h.IsAlive || !h.IsPrisoner) return false;
        PartyBase captor = h.PartyBelongedToAsPrisoner;
        if (captor == null) return true;
        if (captor.IsSettlement) return false;
        MobileParty mp = captor.MobileParty;
        return mp == null || !mp.IsActive;
    }

    private void RepairOrphanedPrisoners()
    {
        try
        {
            foreach (Hero h in Hero.AllAliveHeroes.ToList())
            {
                if (!IsOrphanedPrisoner(h)) continue;
                try
                {
                    EndCaptivityAction.ApplyByEscape(h, null);
                    BanditLog.Log("[Repair] freed orphaned prisoner " + h.Name);
                }
                catch (System.Exception e) { BanditLog.Log("[Repair] failed for " + h.Name + ": " + e.Message); }
            }
        }
        catch (System.Exception e) { BanditLog.Log("[Repair] failed: " + e.Message); }
    }
    private void CleanupBanditLeaders()
    {
        var toRemove = new List<Hero>();
        foreach (Hero leader in _banditLeaders.ToList())
        {
            if (leader == null || !leader.IsAlive) { toRemove.Add(leader); continue; }
            if (_pendingDefeatedLeaders != null &&
    _pendingDefeatedLeaders.Contains(leader))
                continue;
            if (BanditBountyBehavior.IsWantedLeader(leader)) continue;
            bool shouldRemove = false;

            // Orphaned: no party and not a prisoner (this is what ends up inside towns)
            if (leader.PartyBelongedTo == null && !leader.IsPrisoner) shouldRemove = true;

            // Stuck in a settlement WITHOUT a party (a party resting in a hideout is fine)
            if (leader.PartyBelongedTo == null && leader.CurrentSettlement != null && !leader.IsPrisoner) shouldRemove = true;

            // Prisoner anywhere (your original rule)
            if (leader.IsPrisoner && leader.PartyBelongedToAsPrisoner != MobileParty.MainParty?.Party)
                shouldRemove = true;
            // Party is no longer a bandit party
            if (leader.PartyBelongedTo != null && !leader.PartyBelongedTo.IsBandit) shouldRemove = true;

            if (shouldRemove)
            {
                try { KillCharacterAction.ApplyByRemove(leader, false); }
                catch { }
                toRemove.Add(leader);
            }
        }
        foreach (Hero h in toRemove) _banditLeaders.Remove(h);
    }

    private void RemoveStrayBanditHeroes()
    {
        foreach (Hero h in _banditLeaders.ToList())
        {
            if (h == null || !h.IsAlive)
            {
                _banditLeaders.Remove(h);
                continue;
            }

            // لا تحذف القائد المنتظر نتيجة فرصة التحول.
            if (_pendingDefeatedLeaders != null &&
                _pendingDefeatedLeaders.Contains(h))
            {
                continue;
            }

            if (h.PartyBelongedTo != null)
                continue; // لا يزال في حزب.

            if (h.IsPrisoner)
                continue; // أسير؛ لا تحذفه.

            try
            {
                _banditLeaders.Remove(h);
                KillCharacterAction.ApplyByRemove(h, false);
            }
            catch (System.Exception e)
            {
                BanditLog.Log("[Leader] stray remove failed: " + e.Message);
            }
        }
    }

    public override void SyncData(IDataStore dataStore)
    {
        try
        {
            List<Hero> banditLeaderList = _banditLeaders.ToList();
            dataStore.SyncData("BetterBandits_LeaderList", ref banditLeaderList);
            if (banditLeaderList != null)
                _banditLeaders = new HashSet<Hero>(banditLeaderList.Where(h => h != null));
            List<string> savedNames = _wandererNames.ToList();
            dataStore.SyncData("BetterBandits_WandererNames", ref savedNames);
            if (savedNames != null)
                _wandererNames = new HashSet<string>(savedNames, StringComparer.OrdinalIgnoreCase);

            List<string> wantedIds = _wantedPrisonerIds.ToList();
            dataStore.SyncData("BetterBandits_WantedPrisoners", ref wantedIds);
            if (wantedIds != null)
                _wantedPrisonerIds = new HashSet<string>(wantedIds);
            dataStore.SyncData(
    "BetterBandits_PendingDefeatedLeaders",
    ref _pendingDefeatedLeaders);

            if (_pendingDefeatedLeaders == null)
                _pendingDefeatedLeaders = new List<Hero>();
        }
        catch { }
    }



    private void OnDailyTick()
    {
        BanditLeaderBuilder.ResetCaches();
        RebuildUsedNames();
        CleanupBanditLeaders();
        RemoveStrayBanditHeroes();

        foreach (var party in MobileParty.All.ToList())
        {
            if (party != null && party.IsBandit && party.IsActive)
                GiveFoodToBanditParty(party);
        }


        RepairOrphanedPrisoners();
        CleanupEmptyBanditParties();
        BackfillLeaders(20);
    }

    private void GiveFoodToBanditParty(MobileParty party)
    {
        // Skip feeding if they already have 20+ grain
        int currentGrain = 0;
        ItemObject grain = Game.Current.ObjectManager.GetObject<ItemObject>("grain");
        if (grain != null)
            currentGrain = party.ItemRoster.GetItemNumber(grain);

        if (currentGrain >= 20) return;

        int memberCount = party.MemberRoster.TotalManCount;
        int grainAmount = memberCount < 150 ? 15 : 20;

        if (grain != null)
            party.ItemRoster.AddToCounts(grain, grainAmount);
    }

    public void TrackLeader(Hero hero)
    {
        if (hero != null && !_banditLeaders.Contains(hero))
            _banditLeaders.Add(hero);
    }
    public bool IsTrackedLeader(Hero hero)
    {
        return hero != null && _banditLeaders.Contains(hero);
    }
    // true إذا النص يذكر اسم قائد من قادة المود
    public bool MentionsTrackedLeader(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (Hero h in _banditLeaders.ToList())
        {
            if (h == null || h.Name == null) continue;
            string n = h.Name.ToString();
            if (!string.IsNullOrEmpty(n) && text.Contains(n)) return true;
        }
        return false;
    }
    private static readonly string[] LooterMixTypes =
    {
    "looter_trained_1", "looter_trained_2", "looter_trained_3",
    "looter_archer_1",  "looter_archer_2",  "looter_archer_3"
};

    private void OnMobilePartyCreated(MobileParty party)
    {
        if (party == null) return;
        if (!party.IsBandit) return;
        if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;

        BanditDifficulty d = BetterBanditsSettings.Instance.GetDifficulty();
        if (d == BanditDifficulty.Default) return;
        // Ambusher squads get their leader from AmbusherSpawnBehavior, after their troops are set
        if (party.StringId != null && party.StringId.StartsWith("ambusher_party_")) return;

        // ===== LOOTER MIX =====
        if (party.StringId != null && party.StringId.Contains("looter"))
        {
            int triggerChance = 0, maxMixTypes = 0, maxMixCount = 0;
            switch (d)
            {
                case BanditDifficulty.Easy: triggerChance = 20; maxMixTypes = 1; maxMixCount = 2; break;
                case BanditDifficulty.Medium: triggerChance = 34; maxMixTypes = 2; maxMixCount = 4; break;
                case BanditDifficulty.Hard: triggerChance = 50; maxMixTypes = 3; maxMixCount = 6; break;
            }

            if (MBRandom.RandomInt(0, 100) < triggerChance)
            {
                int typesToAdd = MBRandom.RandomInt(1, maxMixTypes + 1);
                for (int i = 0; i < typesToAdd; i++)
                {
                    string randomType = LooterMixTypes[MBRandom.RandomInt(0, LooterMixTypes.Length)];
                    CharacterObject bandit = Game.Current.ObjectManager.GetObject<CharacterObject>(randomType);
                    if (bandit == null) continue;
                    try { party.MemberRoster.AddToCounts(bandit, MBRandom.RandomInt(1, maxMixCount + 1)); }
                    catch (System.Exception ex) { BanditLog.Log("[LooterMix] " + randomType + " failed: " + ex.Message); }
                }
            }
        }
        AssignLeader(party, d);
    }

    private const bool PlayerInvolvedOnly = true;   // true = فقط إن كان جانب اللاعب هو الفائز
    private static float GetWandererChance(BanditDifficulty d)
    {
        switch (d)
        {
            case BanditDifficulty.Hard: return 0.14f;
            case BanditDifficulty.Medium: return 0.07f;
            case BanditDifficulty.Easy: return 0.05f;
            default: return 0f;
        }
    }


    private sealed class WandererSnapshot
    {
        public bool Wanted;
        public Equipment Gear;
        public CultureObject Culture;
        public Hero Old;
        public object FullBody;   // BodyProperties كاملة (ثابتة + ديناميكية)
        public string Name;
        public int Age;
        public bool Female;
        public float Weight, Build;
        public StaticBodyProperties Body;
        public Dictionary<SkillObject, int> Skills = new Dictionary<SkillObject, int>();
    }
    private readonly List<WandererSnapshot> _pendingWanderers = new List<WandererSnapshot>();

    private static WandererSnapshot TakeSnapshot(Hero h)
    {
        var snap = new WandererSnapshot
        {
            Old = h,
            Culture = h.CharacterObject != null ? h.CharacterObject.Culture : null,
            Name = h.Name.ToString(),
            Age = (int)h.Age,
            Female = h.IsFemale,
            Weight = h.Weight,
            Build = h.Build,
            Body = h.StaticBodyProperties,
        };
        snap.FullBody = ReadBodyProperties(h);

        // آخر معدات لبسها القائد (نسخة مستقلة)
        Equipment src = h.BattleEquipment;
        if (src == null || src[EquipmentIndex.Body].IsEmpty)
            src = h.CharacterObject?.Equipment ?? src;
        snap.Gear = src != null ? new Equipment(src) : null;

        if (snap.Gear != null)
            BanditLog.Log("[Wanderer] gear snapshot: head=" + snap.Gear[EquipmentIndex.Head].Item?.Name
                + " body=" + snap.Gear[EquipmentIndex.Body].Item?.Name
                + " leg=" + snap.Gear[EquipmentIndex.Leg].Item?.Name);
        foreach (SkillObject sk in Game.Current.ObjectManager.GetObjectTypeList<SkillObject>())
            snap.Skills[sk] = h.GetSkillValue(sk);


        return snap;
    }
    private static object ReadBodyProperties(Hero h)
    {
        try
        {
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            PropertyInfo p = typeof(Hero).GetProperty("BodyProperties", flags);
            object v = p != null ? p.GetValue(h, null) : null;
            BanditLog.Log("[Face] read full BodyProperties from " + h.Name + ": " + (v != null ? "ok" : "null"));
            return v;
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Face] read failed: " + e.Message);
            return null;
        }
    }

    private static void ApplyFace(Hero w, WandererSnapshot snap)
    {
        try
        {
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            if (snap.FullBody != null)
            {
                PropertyInfo p = typeof(Hero).GetProperty("BodyProperties", flags);
                if (p != null && p.CanWrite)
                {
                    p.SetValue(w, snap.FullBody, null);
                    BanditLog.Log("[Face] full body applied to " + w.Name + ": " + snap.FullBody);
                    return;
                }
                BanditLog.Log("[Face] BodyProperties not writable, using static fallback");
            }

            w.StaticBodyProperties = snap.Body;
            BanditLog.Log("[Face] static body applied to " + w.Name + ": " + snap.Body);
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Face] apply failed: " + e.Message);
        }
    }
    private const bool CopyWeaponsToo = false;        // true = ينسخ الأسلحة أيضاً

    

    private void ProcessPendingWanderers()
    {
        if (_pendingWanderers.Count == 0) return;

        var list = _pendingWanderers.ToList();
        _pendingWanderers.Clear();

        foreach (var snap in list)
        {
            try { CreateWandererFromSnapshot(snap); }
            catch (System.Exception e) { BanditLog.Log("[Wanderer] create failed: " + e); }
        }
    }

    private void CreateWandererFromSnapshot(WandererSnapshot snap)
    {
        var templates = Game.Current.ObjectManager.GetObjectTypeList<CharacterObject>()
            .Where(c => c != null && c.Occupation == Occupation.Wanderer && c.HeroObject == null
                        && c.IsFemale == snap.Female)
            .ToList();
        if (templates.Count == 0) { BanditLog.Log("[Wanderer] no wanderer templates found"); return; }


        var sameCulture = templates.Where(c => c.Culture == snap.Culture).ToList();
        CharacterObject template = (sameCulture.Count > 0 ? sameCulture : templates)[MBRandom.RandomInt(0, sameCulture.Count > 0 ? sameCulture.Count : templates.Count)];
        Hero w = HeroCreator.CreateSpecialHero(template, null, null, null, snap.Age);
        if (w == null) { BanditLog.Log("[Wanderer] CreateSpecialHero returned null"); return; }

        string wName = snap.Name;
        for (int n = 2; _wandererNames.Contains(wName); n++)
            wName = snap.Name + " " + n;
        _wandererNames.Add(wName);
        w.SetName(new TextObject("{=!}" + wName), new TextObject("{=!}" + wName));

        try { w.Weight = snap.Weight; w.Build = snap.Build; }
        catch (System.Exception e) { BanditLog.Log("[Look] copy: " + e.Message); }

        foreach (var kv in snap.Skills)
            w.HeroDeveloper.SetInitialSkillLevel(kv.Key, kv.Value);
        Settlement town = FindNearestTavernTown();
        if (town == null) { BanditLog.Log("[Wanderer] no towns"); return; }

        ApplyGear(w, snap.Gear);
        BanditLeaderBuilder.ApplyCivilianEquipment(w, snap.Culture);
        w.ChangeState(Hero.CharacterStates.Active);
        if (snap.Wanted)
        {
            TakePrisonerAction.Apply(MobileParty.MainParty.Party, w);
            _wantedPrisonerIds.Add(w.StringId);
            BanditLog.Log("[Wanted] " + w.Name + " captured and added to prisoners");

            WantedPopupScreen.Show(
                BBText.S("bb_cap_title", "WANTED BANDIT CAPTURED"),
                BBText.S("bb_cap_text", "{NAME} is now in your prisoners.", ("NAME", w.Name.ToString())),
                BBText.S("bb_cap_location", "Sell him at any tavern for the bounty."), w);
        }
        else
        {
            EnterSettlementAction.ApplyForCharacterOnly(w, town);
        }
        ApplyFace(w, snap);   // ← بعد كل خطوات التهيئة

        MarkKnownToPlayer(w);   // ← ليظهر في الموسوعة
        BanditReleasePopup.Enqueue(w, town);
        BanditLog.Log("[Wanderer] created '" + wName + "' in " + town.Name);
        InformationManager.DisplayMessage(new InformationMessage(
            BBText.S("bb_msg_wanderer", "Bandit leader {NAME} has become a wanderer and now waits in the tavern of {TOWN}.",
                ("NAME", snap.Name), ("TOWN", town.Name.ToString())),
            TaleWorlds.Library.Color.FromUint(0xFFD700FF)));

        // القائد القديم صار ويندرر: نحذفه الآن (خارج حدث الإفراج)
        try
        {
            if (snap.Old != null && snap.Old.IsAlive && !snap.Old.IsPrisoner)
            {
                _banditLeaders.Remove(snap.Old);
                KillCharacterAction.ApplyByRemove(snap.Old, false);
            }
        }
        catch { }
    }

    // أسماء الأعضاء تختلف بين النسخ، لذلك نجرّبها بالـ reflection ونسجّل ما وُجد
    private static void MarkKnownToPlayer(Hero h)
    {
        try
        {
            var t = typeof(Hero);
            var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                      | System.Reflection.BindingFlags.Instance;

            var m = t.GetMethod("SetHasMet", flags, null, System.Type.EmptyTypes, null);
            if (m != null) { m.Invoke(h, null); BanditLog.Log("[Wanderer] SetHasMet() called"); }

            foreach (string pn in new[] { "HasMet", "IsKnownToPlayer" })
            {
                var p = t.GetProperty(pn, flags);
                if (p != null && p.CanWrite && p.PropertyType == typeof(bool))
                {
                    p.SetValue(h, true, null);
                    BanditLog.Log("[Wanderer] " + pn + " = true");
                }
            }
        }
        catch (System.Exception e) { BanditLog.Log("[Wanderer] MarkKnown failed: " + e.Message); }
    }



    private readonly HashSet<string> _usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private void RebuildUsedNames()
    {
        _usedNames.Clear();
        foreach (Hero h in Hero.AllAliveHeroes)
            if (h != null && h.Name != null) _usedNames.Add(h.Name.ToString());
        foreach (string n in _wandererNames) _usedNames.Add(n);
    }

    public string PickLeaderName(bool female)
    {
        string name = BanditNames.Pick(female, n => _usedNames.Contains(n));
        _usedNames.Add(name);
        return name;
    }


    // نسبة القادة من عدد أحزاب الباندت على الخريطة، حسب الصعوبة
    // نسبة القادة من عدد أحزاب الباندت على الخريطة، حسب الصعوبة (الأعلى 35%)
    private static float GetLeaderRatio(BanditDifficulty d)
    {
        switch (d)
        {
            case BanditDifficulty.Easy: return 0.16f;    // 15%
            case BanditDifficulty.Medium: return 0.25f;  // 25%
            case BanditDifficulty.Hard: return 0.35f;    // 35%
            default: return 0f;
        }
    }

    // عدد أحزاب الباندت النشطة على الخريطة الآن
    private static int CountBanditParties()
    {
        int n = 0;
        foreach (MobileParty p in MobileParty.All)
        {
            if (p != null && p.IsActive && p.IsBandit) n++;
        }
        return n;
    }

    // الحد الأقصى للقادة = عدد أحزاب الباندت × نسبة الصعوبة
    private static int GetMaxLeaders(BanditDifficulty d)
    {
        float ratio = GetLeaderRatio(d);
        if (ratio <= 0f) return 0;
        return (int)System.Math.Ceiling(CountBanditParties() * ratio);
    }

    private int CountActiveLeaders()
    {
        int n = 0;
        foreach (Hero h in _banditLeaders)
            if (h != null && h.IsAlive && h.PartyBelongedTo != null && h.PartyBelongedTo.IsActive)
                n++;
        return n;
    }
    private void BackfillLeaders(int maxPerCall)
    {
        var s = BetterBanditsSettings.Instance;
        if (s == null || !s.ModEnabled) return;
        BanditDifficulty d = s.GetDifficulty();
        if (d == BanditDifficulty.Default) return;

        int free = GetMaxLeaders(d) - CountActiveLeaders();
        if (free <= 0) return;

        var candidates = MobileParty.All
            .Where(p => p != null && p.IsActive && p.IsBandit && p.LeaderHero == null
                        && p.MapEvent == null && p.MemberRoster.TotalManCount > 0)
            .OrderBy(_ => MBRandom.RandomInt())
            .Take(System.Math.Min(free, maxPerCall))
            .ToList();

        foreach (var p in candidates) AssignLeader(p, d);
    }

    // 1) BanditPatch.cs (داخل BanditLeaderBehavior)

    // أضف هذه الدالة: يستعملها الأمبوشر للتحقق من حد القادة
    public bool HasLeaderSlot(BanditDifficulty d)
    {
        return CountActiveLeaders() < GetMaxLeaders(d);
    }

    // استبدل RandomizeLeaderBody وأضف الدالة التي تحتها


    // وجه أنثوي عشوائي من كل شخصيات اللعبة الأنثوية (قرى، مدن، مرافقات، جنود...) وليس الباندت فقط.
    // الجنس والثقافة والمهنة تبقى من قالب الباندت، والوجه فقط هو الذي يتغيّر.


    // 1) BanditPatch_1.cs: استبدل AssignLeader كاملة (سطر 601 إلى 688) بهذه النسخة المشتركة

    private const bool UseFacePool = false;   // false = وجه البطل كما أنشأته اللعبة (للعزل)

    private static bool IsHeroValid(Hero h, out string why)
    {
        why = null;
        if (h == null) { why = "null hero"; return false; }
        if (h.CharacterObject == null) { why = "no CharacterObject"; return false; }
        if (h.Culture == null) { why = "no culture"; return false; }
        if (h.Clan == null) { why = "no clan"; return false; }
        if (h.BattleEquipment == null) { why = "no battle equipment"; return false; }
        if (h.CivilianEquipment == null) { why = "no civilian equipment"; return false; }
        return true;
    }

    public void AssignLeader(MobileParty party, BanditDifficulty d, int maxTierCap = 5, bool ignoreCap = false)
    {
        if (party == null || party.LeaderHero != null) return;
        if (party.MemberRoster.Count == 0) return;
        if (party.MapEvent != null) return;

        if (!ignoreCap && CountActiveLeaders() >= GetMaxLeaders(d))
        {
            BanditLog.Log("[Leader] cap reached (" + GetMaxLeaders(d) + "), party stays leaderless: " + party.StringId);
            return;
        }

        Hero leader = null;
        bool addedToRoster = false;

        try
        {
            CharacterObject template = BanditLeaderBuilder.PickTemplate(party);   // جندي اللصوص: جنس + مهارات + معدات
            if (template == null) { BanditLog.Log("[Leader] no template troop in " + party.StringId); return; }

            CharacterObject wTemplate = PickWandererTemplate(template.IsFemale);
            if (wTemplate == null) { BanditLog.Log("[Leader] no non-bandit wanderer template"); return; }
            Settlement born = Settlement.All
                .Where(s => s != null && (s.IsVillage || s.IsTown))
                .OrderBy(s => s.Position.DistanceSquared(party.Position))
                .FirstOrDefault();
            Clan clan = party.ActualClan ?? Clan.BanditFactions.FirstOrDefault();

            leader = HeroCreator.CreateSpecialHero(wTemplate, born, clan, null, MBRandom.RandomInt(18, 45));

            string why;
            if (!IsHeroValid(leader, out why))
            {
                BanditLog.Log("[Leader] invalid hero (" + why + ") for " + party.StringId + ", discarded");
                DiscardLeader(leader, party, false);
                return;
            }
            // Diagnostic test: classify newly created bandit leaders as lords.
            leader.SetNewOccupation(Occupation.Lord);


            string leaderName = PickLeaderName(template.IsFemale);
            var nameText = new TaleWorlds.Localization.TextObject("{=!}" + leaderName);
            leader.SetName(nameText, nameText);

            BanditLog.Log("[Leader] ids bandit=" + template.StringId + " wanderer=" + wTemplate.StringId
                + " hero=" + leader.CharacterObject.StringId + " culture=" + leader.Culture.StringId
                + " clan=" + leader.Clan.StringId + " born=" + (born != null ? born.StringId : "null"));

            // الشكل: الوزن والبنية فقط، والوجه الأصلي يبقى (UseFacePool = false)
            try
            {
                leader.Weight = MBRandom.RandomFloat;
                leader.Build = MBRandom.RandomFloat;
                if (UseFacePool) BanditLeaderBuilder.ApplyAppearance(leader, template.IsFemale);
            }
            catch (System.Exception e) { BanditLog.Log("[Leader] appearance: " + e.Message); }

            try { BanditLeaderBuilder.ApplySkills(leader, template, d, party.MemberRoster.TotalManCount); }
            catch (System.Exception e) { BanditLog.Log("[Leader] skills: " + e.Message); }

            try
            {
                var (culture, minTier, maxTier) = BanditEquipmentBehavior.GetCultureAndTier(party, template, d);
                maxTier = System.Math.Min(maxTier + 1, maxTierCap);
                minTier = System.Math.Max(maxTier - 1, 1);

                Equipment gear = BanditEquipmentBehavior.RandomizeEquipment(template, culture, minTier, maxTier, d);
                BanditLeaderBuilder.ApplyEquipment(leader, gear);

                var hc = leader.CharacterObject;
                if (!ReferenceEquals(hc, template) && !ReferenceEquals(hc, wTemplate))
                    BanditEquipmentBehavior.FillAllBattleSets(hc, () => gear);

                BanditLeaderBuilder.ApplyCivilianEquipment(leader, leader.Culture ?? template.Culture);
            }
            catch (System.Exception e) { BanditLog.Log("[Leader] gear: " + e.Message); }

            // إضافته للحزب بالطريقة الرسمية
            AddHeroToPartyAction.Apply(leader, party, false);
            addedToRoster = true;
            _banditLeaders.Add(leader);

            if (!BetterBandits.HeroBanditPartyInstaller.TryInstall(party))
            {
                BanditLog.Log(
                    "[Leader] component installation failed: " + party.StringId);

                DiscardLeader(leader, party, addedToRoster);
                return;
            }

            party.ChangePartyLeader(leader);

            BanditLog.Log(
                "[LeaderCheck] party=" + party.StringId +
                ", expected=" + leader.StringId +
                ", actual=" + (party.LeaderHero != null
                    ? party.LeaderHero.StringId
                    : "null") +
                ", heroIsPartyLeader=" + leader.IsPartyLeader +
                ", sameParty=" + (leader.PartyBelongedTo == party) +
                ", isBandit=" + party.IsBandit);
            party.Ai.SetDoNotMakeNewDecisions(false);
            party.Aggressiveness = d == BanditDifficulty.Hard ? 0.7f :
                                   d == BanditDifficulty.Medium ? 0.5f : 0.3f;

            if (party.Party != null)
                party.Party.SetCustomName(new TaleWorlds.Localization.TextObject("{=!}" + leaderName));
        }
        catch (System.Exception ex)
        {
            BanditLog.Log("[Leader] AssignLeader failed: " + ex);
            DiscardLeader(leader, party, addedToRoster);
        }
    }
    // ثقافات اللصوص المستثناة (من ids القوالب في السجل؛ أضف أي id آخر عندك)
    private static readonly HashSet<string> BanditCultureIds = new HashSet<string>
{
    "looters", "sea_raiders", "mountain_bandits", "forest_bandits",
    "desert_bandits", "steppe_bandits"
};

    private static CharacterObject PickWandererTemplate(bool female)
    {
        var all = Game.Current.ObjectManager.GetObjectTypeList<CharacterObject>()
            .Where(c => c != null
                        && c.Occupation == Occupation.Wanderer
                        && c.HeroObject == null
                        && c.IsFemale == female
                        && c.Culture != null
                        && !BanditCultureIds.Contains(c.Culture.StringId))
            .ToList();
        if (all.Count == 0) return null;

        // نختار ثقافة عشوائية أولاً حتى تتوزع الثقافات بالتساوي، ثم قالباً منها
        var cultures = all.Select(c => c.Culture).Distinct().ToList();
        var culture = cultures[MBRandom.RandomInt(cultures.Count)];
        var pool = all.Where(c => c.Culture == culture).ToList();
        return pool[MBRandom.RandomInt(pool.Count)];
    }
    // الأحزاب اللي يقودها قادة المود المسجّلين في _banditLeaders (مع القائد نفسه)
    public List<(MobileParty party, Hero hero)> GetTrackedLeaderParties()
    {
        var res = new List<(MobileParty party, Hero hero)>();
        foreach (Hero h in _banditLeaders.ToList())
        {
            if (h == null || !h.IsAlive) continue;
            MobileParty p = h.PartyBelongedTo;
            if (p == null || !p.IsActive || !p.IsBandit) continue;
            if (res.Any(r => r.party == p)) continue;
            res.Add((p, h));
        }
        return res;
    }
    private void DiscardLeader(Hero leader, MobileParty party, bool addedToRoster)
    {
        if (leader == null) return;

        try
        {
            // نزيل جندي القائد من الـ roster فقط إذا كنا أضفناه فعلاً،
            // حتى لا نحذف جندياً عادياً من القالب المشترك
            if (addedToRoster && party != null)
                party.MemberRoster.AddToCounts(leader.CharacterObject, -1);
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Leader] discard roster failed: " + e.Message);
        }

        try
        {
            _banditLeaders.Remove(leader);
            if (leader.IsAlive) KillCharacterAction.ApplyByRemove(leader, false);
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Leader] discard kill failed: " + e.Message);
        }
    }
    private static void ApplyDialogueName(CharacterObject character, TaleWorlds.Localization.TextObject name)
    {
        if (character == null || name == null) return;

        try
        {
            var flags = System.Reflection.BindingFlags.Instance
                      | System.Reflection.BindingFlags.Public
                      | System.Reflection.BindingFlags.NonPublic;

            var method = typeof(TaleWorlds.Core.BasicCharacterObject).GetMethod(
                "SetName", flags, null,
                new[] { typeof(TaleWorlds.Localization.TextObject) }, null);

            if (method == null)
            {
                BanditLog.Log("[Name] SetName(TextObject) not found on BasicCharacterObject");
                return;
            }

            method.Invoke(character, new object[] { name });
            BanditLog.Log("[Name] dialogue name set on " + character.StringId);
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Name] failed: " + e.Message);
        }
    }
    private static void EnsureLeaderFirst(MobileParty party, Hero leader)
    {
        if (party == null || leader == null || leader.CharacterObject == null) return;
        if (party.MapEvent != null) return;

        var roster = party.MemberRoster;
        CharacterObject lc = leader.CharacterObject;

        if (roster.Count > 0 && ReferenceEquals(roster.GetCharacterAtIndex(0), lc))
            return;

        int total = roster.GetTroopCount(lc);

        // أكثر من 1 يعني أن القالب مشترك مع جنود آخرين: لا نعبث بترتيبه
        if (total > 1)
        {
            BanditLog.Log("[Speaker] skipped reorder, template shared with troops in " + party.StringId);
            return;
        }

        if (total == 1)
            roster.AddToCounts(lc, -1);

        roster.AddToCounts(lc, 1, true);
        BanditLog.Log("[Speaker] leader moved to front in " + party.StringId);
    }


}
    public class BanditMergeBehavior : CampaignBehaviorBase
{
    private int _dayCounter = 0;
    public override void RegisterEvents() { CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick); }
    public override void SyncData(IDataStore dataStore) { dataStore.SyncData("_dayCounter", ref _dayCounter); }

    private void OnDailyTick()
    {
        if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;
        BanditDifficulty d = BetterBanditsSettings.Instance.GetDifficulty();
        if (d == BanditDifficulty.Default || d == BanditDifficulty.Easy) return;

        _dayCounter++;
        if (_dayCounter < 3) return;
        _dayCounter = 0;
    }






    public float GetBanditSpeedMultiplier()
    {
        return BetterBanditsSettings.Instance.BanditSpeedMultiplier;
    }
    
}


namespace BetterBandits
{
    using System;
    using System.Reflection;
    using TaleWorlds.CampaignSystem;
    using TaleWorlds.CampaignSystem.Party;
    using TaleWorlds.CampaignSystem.Party.PartyComponents;
    using TaleWorlds.CampaignSystem.Settlements;
    using TaleWorlds.SaveSystem;

    // A bandit component that stores a real party leader.
    public class HeroBanditPartyComponent : BanditPartyComponent
    {
        // Must not collide with inherited saveable members.
        [SaveableField(100)]
        private Hero _leader;

        public HeroBanditPartyComponent(
            Hideout hideout,
            bool isBossParty)
            : base(hideout, isBossParty, null)
        {
        }

        public HeroBanditPartyComponent(Settlement relatedSettlement)
            : base(relatedSettlement, null)
        {
        }

        public override Hero Leader
        {
            get { return _leader; }
        }

        protected override void OnChangePartyLeader(Hero newLeader)
        {
            _leader = newLeader;
        }
    }

    // Registers the custom component with the game's save system.
    public class BetterBanditsPartySaveDefiner : SaveableTypeDefiner
    {
        // Proposed ID. Check for conflicts with your other mods.
        public BetterBanditsPartySaveDefiner() : base(812230000)
        {
        }

        protected override void DefineClassTypes()
        {
            base.DefineClassTypes();
            AddClassDefinition(typeof(HeroBanditPartyComponent), 1);
        }
    }

    internal static class HeroBanditPartyInstaller
    {
        private const BindingFlags InstanceFlags =
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        public static bool TryInstall(MobileParty party)
        {
            if (party == null || !party.IsActive || !party.IsBandit)
                return false;

            if (party.MapEvent != null || party.ActualClan == null)
                return false;

            // Already converted.
            if (party.PartyComponent is HeroBanditPartyComponent)
                return true;

            var oldComponent = party.BanditPartyComponent;

            // Do not replace a component supplied by another mod.
            if (oldComponent == null ||
                oldComponent.GetType() != typeof(BanditPartyComponent))
            {
                BanditLog.Log(
                    "[LeaderComponent] unsupported component in " +
                    party.StringId);
                return false;
            }

            try
            {
                var banditType = typeof(BanditPartyComponent);

                var initField = banditType.GetField(
                    "_initializationArgs",
                    InstanceFlags);

                var relatedSettlementField = banditType.GetField(
                    "_relatedSettlement",
                    InstanceFlags);

                var setComponent = typeof(MobileParty).GetMethod(
                    "SetPartyComponent",
                    InstanceFlags,
                    null,
                    new[] { typeof(PartyComponent), typeof(bool) },
                    null);

                if (initField == null ||
                    relatedSettlementField == null ||
                    setComponent == null)
                {
                    BanditLog.Log(
                        "[LeaderComponent] required game members not found");
                    return false;
                }

                // Do not replace a component while its creation is pending.
                if (initField.GetValue(oldComponent) != null)
                {
                    BanditLog.Log(
                        "[LeaderComponent] party is still initializing: " +
                        party.StringId);
                    return false;
                }

                var relatedSettlement =
                    relatedSettlementField.GetValue(oldComponent) as Settlement;

                HeroBanditPartyComponent newComponent;

                if (oldComponent.Hideout != null || oldComponent.IsBossParty)
                {
                    newComponent = new HeroBanditPartyComponent(
                        oldComponent.Hideout,
                        oldComponent.IsBossParty);
                }
                else
                {
                    newComponent = new HeroBanditPartyComponent(
                        relatedSettlement);
                }

                // The game's own conversion methods use true here.
                setComponent.Invoke(
                    party,
                    new object[] { newComponent, true });

                bool installed =
                    ReferenceEquals(party.PartyComponent, newComponent) &&
                    party.IsBandit;

                BanditLog.Log(
                    "[LeaderComponent] party=" + party.StringId +
                    ", installed=" + installed +
                    ", isBandit=" + party.IsBandit);

                return installed;
            }
            catch (Exception e)
            {
                BanditLog.Log(
                    "[LeaderComponent] install failed for " +
                    party.StringId + ": " + e);

                return false;
            }

        }

    }

}


namespace BetterBandits
{
    [HarmonyPatch(typeof(InformationManager), nameof(InformationManager.DisplayMessage))]
    public static class BanditPrisonerNoticePatch
    {
        public static bool Prefix(InformationMessage message)
        {
            try
            {
                string text = ReadText(message);
                if (!string.IsNullOrEmpty(text) && text.Contains("taken prisoner")
                    && BanditLeaderBehavior.Current != null
                    && BanditLeaderBehavior.Current.MentionsTrackedLeader(text))
                    return false;
            }
            catch { }
            return true;
        }

        // يقرأ النص من الرسالة بالانعكاس، لأن اسم الخاصية يختلف بين النسخ
        private static string ReadText(object msg)
        {
            if (msg == null) return null;
            var t = msg.GetType();
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (string name in new[] { "Information", "Text", "Message" })
            {
                var p = t.GetProperty(name, flags);
                if (p != null && p.PropertyType == typeof(string))
                    return p.GetValue(msg, null) as string;

                var f = t.GetField(name, flags);
                if (f != null && f.FieldType == typeof(string))
                    return f.GetValue(msg) as string;
            }
            return null;
        }
    }
}

namespace BetterBandits
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using HarmonyLib;
    using TaleWorlds.CampaignSystem;
    using TaleWorlds.CampaignSystem.Conversation;
    using TaleWorlds.CampaignSystem.Party;

    internal static class BanditEncounterDialoguePatch
    {
        private static FieldInfo _sentencesField;
        private static FieldInfo _stateMapField;
        private static bool _loggedBlock;

        private static string _lastDialogueDiag;
        public static void Apply(Harmony harmony)
        {
            try
            {
                Type managerType = typeof(ConversationManager);

                MethodInfo target = managerType.GetMethod(
                    "GetSentenceMatch",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(int), typeof(bool) },
                    null);

                _sentencesField = managerType.GetField(
                    "_sentences",
                    BindingFlags.Instance | BindingFlags.NonPublic);

                _stateMapField = managerType.GetField(
                    "stateMap",
                    BindingFlags.Instance | BindingFlags.NonPublic);

                if (target == null ||
                    target.ReturnType != typeof(bool) ||
                    _sentencesField == null ||
                    _sentencesField.FieldType != typeof(List<ConversationSentence>) ||
                    _stateMapField == null ||
                    _stateMapField.FieldType != typeof(Dictionary<string, int>))
                {
                    BanditLog.Log(
                        "[BanditDialogue] Game API differs; patch skipped.");
                    return;
                }

                MethodInfo prefix = typeof(BanditEncounterDialoguePatch)
                    .GetMethod(
                        nameof(Prefix),
                        BindingFlags.Static | BindingFlags.NonPublic);

                harmony.Patch(
                    target,
                    prefix: new HarmonyMethod(prefix));

                BanditLog.Log(
                    "[BanditDialogue] GetSentenceMatch patched.");
            }
            catch (Exception e)
            {
                BanditLog.Log(
                    "[BanditDialogue] Patch failed: " + e);
            }
        }

        private static bool Prefix(
            ConversationManager __instance,
            int __0,
            ref bool __result)
        {
            try
            {

                if (Campaign.Current == null ||
                    Campaign.Current.CurrentConversationContext !=
                        ConversationContext.PartyEncounter)
                {
                    return true;
                }


                MobileParty party = MobileParty.ConversationParty;
                Hero hero = Hero.OneToOneConversationHero;

                // فقط الهيرو الموجود في _banditLeaders
                if (hero == null ||
                    hero.IsPrisoner ||
                    BanditLeaderBehavior.Current == null ||
                    !BanditLeaderBehavior.Current.IsTrackedLeader(hero))
                {
                    return true;
                }

                var sentences = _sentencesField.GetValue(__instance)
                    as List<ConversationSentence>;

                var states = _stateMapField.GetValue(__instance)
                    as Dictionary<string, int>;

                if (sentences == null || states == null ||
                    __0 < 0 || __0 >= sentences.Count)
                {
                    return true;
                }

                ConversationSentence sentence = sentences[__0];

                if (sentence == null)
                    return true;

                foreach (KeyValuePair<string, int> state in states)
                {
                    string name = state.Key;

                    if (name == null || name == "lord_pretalk")
                        continue;

                    bool isLordState =
                        name.Contains("lord_") ||
                        name.Contains("_lord");

                    if (!isLordState)
                        continue;

                    if (sentence.InputToken == state.Value ||
                        sentence.OutputToken == state.Value)
                    {
                        if (!_loggedBlock)
                        {
                            _loggedBlock = true;
                            BanditLog.Log(
                                "[BanditDialogue] blocked lord state=" +
                                name + ", party=" + party.StringId);
                        }

                        __result = false;
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                BanditLog.Log(
                    "[BanditDialogue] Filter failed: " + e);
            }

            // Let the game evaluate all other dialogue normally.
            return true;
        }
    }
}