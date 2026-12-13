using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace BetterBandits
{
    public class BanditLeaderRecycleBehavior : CampaignBehaviorBase
    {
        public static BanditLeaderRecycleBehavior Current;

        // Only identities explicitly registered by BBP are processed.
        private List<string> _knownLeaderIds = new List<string>();

        // Hero ID -> time at which an NPC dungeon was first observed.
        private Dictionary<string, double> _prisonStart =
            new Dictionary<string, double>();

        // Hero ID -> time of the last recycling attempt.
        private Dictionary<string, double> _lastAttempt =
            new Dictionary<string, double>();

        // Leaders who escaped from a confirmed NPC mobile party.
        private List<string> _pendingEscapes = new List<string>();

        // Prevent our own release from being treated as an NPC-party escape.
        private string _systemReleaseHeroId;

        // Process only one operation per interval.
        private DateTime _nextWorkUtc = DateTime.MinValue;

        private static double HoursPerDay
        {
            get { return CampaignTime.Days(1f).ToHours; }
        }

        private static double NowHours
        {
            get { return CampaignTime.Now.ToHours; }
        }

        public override void RegisterEvents()
        {
            Current = this;

            CampaignEvents.HeroPrisonerTaken
                .AddNonSerializedListener(this, OnHeroPrisonerTaken);

            CampaignEvents.HeroPrisonerReleased
                .AddNonSerializedListener(this, OnHeroPrisonerReleased);

            CampaignEvents.PrisonersChangeInSettlement
                .AddNonSerializedListener(this, OnPrisonersChangeInSettlement);

            CampaignEvents.OnSessionLaunchedEvent
                .AddNonSerializedListener(this, OnSessionLaunched);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData(
                "BBP_Recycle_KnownLeaderIds",
                ref _knownLeaderIds);

            dataStore.SyncData(
                "BBP_Recycle_PrisonStart",
                ref _prisonStart);

            dataStore.SyncData(
                "BBP_Recycle_LastAttempt",
                ref _lastAttempt);

            dataStore.SyncData(
                "BBP_Recycle_PendingEscapes",
                ref _pendingEscapes);

            if (_knownLeaderIds == null)
                _knownLeaderIds = new List<string>();

            if (_prisonStart == null)
                _prisonStart = new Dictionary<string, double>();

            if (_lastAttempt == null)
                _lastAttempt = new Dictionary<string, double>();

            if (_pendingEscapes == null)
                _pendingEscapes = new List<string>();
        }

        public void RegisterLeader(Hero hero)
        {
            if (hero == null ||
                string.IsNullOrEmpty(hero.StringId))
            {
                return;
            }

            if (!_knownLeaderIds.Contains(hero.StringId))
            {
                _knownLeaderIds.Add(hero.StringId);

                BanditLog.Log(
                    "[Recycle] Registered leader: " +
                    hero.StringId);
            }
        }

        private bool IsKnownLeader(Hero hero)
        {
            return hero != null &&
                   !string.IsNullOrEmpty(hero.StringId) &&
                   _knownLeaderIds.Contains(hero.StringId);
        }

        private static Hero FindLivingHero(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            return Hero.AllAliveHeroes.FirstOrDefault(
                hero => hero != null && hero.StringId == id);
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            // Safely discover currently active BBP component leaders.
            // Already-imprisoned old leaders cannot be identified this way.
            foreach (MobileParty party in MobileParty.All.ToList())
            {
                if (party == null ||
                    !party.IsActive ||
                    !(party.PartyComponent is HeroBanditPartyComponent))
                {
                    continue;
                }

                if (party.LeaderHero != null)
                    RegisterLeader(party.LeaderHero);
            }

            ObserveKnownPrisoners();

            starter.AddDialogLine(
                "bb_npc_prisoner_start",
                "start",
                "bb_npc_prisoner_choices",
                "{=bb_npc_prisoner_start}What do you want? " +
                "These walls are punishment enough.",
                IsNpcDungeonConversation,
                null,
                1000);

            starter.AddDialogLine(
                "bb_npc_prisoner_pretalk",
                "lord_pretalk",
                "bb_npc_prisoner_choices",
                "{=bb_npc_prisoner_start}What do you want? " +
                "These walls are punishment enough.",
                IsNpcDungeonConversation,
                null,
                1000);

            starter.AddPlayerLine(
                "bb_npc_prisoner_leave",
                "bb_npc_prisoner_choices",
                "close_window",
                "{=bb_npc_prisoner_leave}Nothing. Farewell.",
                null,
                null,
                1000);
        }

        private string _lastNpcDialogueDiagnostic;

        private bool IsNpcDungeonConversation()
        {
            try
            {
                Hero hero = Hero.OneToOneConversationHero;
                PartyBase captor = hero?.PartyBelongedToAsPrisoner;

                bool known =
                hero != null &&
                (
                    IsKnownLeader(hero) ||
                    (
                        BanditLeaderBehavior.Current != null &&
                        BanditLeaderBehavior.Current.IsTrackedLeader(hero)
                    )
                );
                bool alive = hero != null && hero.IsAlive;
                bool prisoner = hero != null && hero.IsPrisoner;
                bool npcDungeon = IsNpcDungeon(captor);

                bool result =
                    known &&
                    alive &&
                    prisoner &&
                    npcDungeon;

                string diagnostic =
                    "[NpcDialogueCheck] hero=" +
                    (hero?.StringId ?? "null") +
                    " character=" +
                    (hero?.CharacterObject?.StringId ?? "null") +
                    " known=" + known +
                    " alive=" + alive +
                    " prisoner=" + prisoner +
                    " captorSettlement=" +
                    (captor?.Settlement?.StringId ?? "null") +
                    " npcDungeon=" + npcDungeon +
                    " result=" + result;

                // لا يكرر السطر نفسه باستمرار.
                if (_lastNpcDialogueDiagnostic != diagnostic)
                {
                    _lastNpcDialogueDiagnostic = diagnostic;
                    BanditLog.Log(diagnostic);
                }

                return result;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Recycle] Dungeon dialogue condition failed: " + ex);

                return false;
            }
        }

        private static bool IsNpcDungeon(PartyBase party)
        {
            if (party == null ||
                !party.IsSettlement ||
                Clan.PlayerClan == null)
            {
                return false;
            }

            Settlement settlement = party.Settlement;

            if (settlement == null ||
                (!settlement.IsTown && !settlement.IsCastle) ||
                settlement.OwnerClan == null)
            {
                return false;
            }

            return settlement.OwnerClan != Clan.PlayerClan;
        }

        private static bool IsConfirmedNpcMobileParty(PartyBase party)
        {
            if (party == null ||
                !party.IsMobile ||
                Clan.PlayerClan == null)
            {
                return false;
            }

            MobileParty mobile = party.MobileParty;

            if (mobile == null ||
                mobile == MobileParty.MainParty ||
                mobile.ActualClan == null ||
                mobile.ActualClan == Clan.PlayerClan)
            {
                return false;
            }

            if (party.Owner != null &&
                (party.Owner == Hero.MainHero ||
                 party.Owner.Clan == Clan.PlayerClan))
            {
                return false;
            }

            if (mobile.CurrentSettlement != null &&
                mobile.CurrentSettlement.OwnerClan == Clan.PlayerClan)
            {
                return false;
            }

            return IsNotFourberieFollower(mobile);
        }

        private static bool IsNotFourberieFollower(MobileParty party)
        {
            try
            {
                Type behaviorType = null;

                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    behaviorType = assembly.GetType(
                        "Fourberie.FourberieBehavior",
                        false);

                    if (behaviorType != null)
                        break;
                }

                // Fourberie is not loaded.
                if (behaviorType == null)
                    return true;

                FieldInfo field = behaviorType.GetField(
                    "_banditsFollowers",
                    BindingFlags.Static |
                    BindingFlags.Public |
                    BindingFlags.NonPublic);

                // If Fourberie is present but cannot be checked,
                // do not treat the party as a safe NPC party.
                if (field == null)
                    return false;

                IEnumerable followers =
                    field.GetValue(null) as IEnumerable;

                if (followers == null)
                    return false;

                foreach (object follower in followers)
                {
                    if (ReferenceEquals(follower, party))
                        return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Recycle] Fourberie check failed: " + ex);

                return false;
            }
        }

        private void OnHeroPrisonerTaken(PartyBase captor, Hero prisoner)
        {
            try
            {
                if (!IsKnownLeader(prisoner))
                    return;

                // A recaptured hero must not be removed as an old escape.
                _pendingEscapes.Remove(prisoner.StringId);

                ObservePrisoner(prisoner);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Recycle] Prisoner-taken handler failed: " + ex);
            }
        }

        private void OnPrisonersChangeInSettlement(
            Settlement settlement,
            TaleWorlds.CampaignSystem.Roster.FlattenedTroopRoster roster,
            Hero prisoner,
            bool takenFromDungeon)
        {
            try
            {
                if (prisoner == null || !IsKnownLeader(prisoner))
                    return;

                // Recheck the actual captor instead of trusting the event alone.
                ObservePrisoner(prisoner);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Recycle] Settlement prisoner handler failed: " + ex);
            }
        }

        private void OnHeroPrisonerReleased(
            Hero prisoner,
            PartyBase previousCaptor,
            IFaction captorFaction,
            EndCaptivityDetail detail,
            bool showNotification)
        {
            try
            {
                if (!IsKnownLeader(prisoner))
                    return;

                string id = prisoner.StringId;

                if (id == _systemReleaseHeroId)
                    return;

                RemoveFromPrisonQueue(id);

                if (detail != EndCaptivityDetail.ReleasedAfterEscape)
                    return;

                // Unknown captor and player-owned parties are never processed.
                if (!IsConfirmedNpcMobileParty(previousCaptor))
                    return;

                if (!_pendingEscapes.Contains(id))
                {
                    _pendingEscapes.Add(id);

                    BanditLog.Log(
                        "[Recycle] NPC mobile-party escape queued: " + id);
                }
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Recycle] Prisoner-release handler failed: " + ex);
            }
        }

        private void ObserveKnownPrisoners()
        {
            foreach (string id in _knownLeaderIds.ToList())
            {
                Hero hero = FindLivingHero(id);

                if (hero != null)
                    ObservePrisoner(hero);
            }
        }

        private void ObservePrisoner(Hero hero)
        {
            if (!IsKnownLeader(hero))
                return;

            string id = hero.StringId;

            if (!hero.IsAlive || !hero.IsPrisoner)
            {
                RemoveFromPrisonQueue(id);
                return;
            }

            PartyBase captor = hero.PartyBelongedToAsPrisoner;

            if (!IsNpcDungeon(captor))
            {
                // Includes the player party, player settlements,
                // mobile NPC parties and unknown captors.
                RemoveFromPrisonQueue(id);
                return;
            }

            if (!_prisonStart.ContainsKey(id))
            {
                _prisonStart[id] = NowHours;
                _lastAttempt.Remove(id);

                BanditLog.Log(
                    "[Recycle] Entered NPC dungeon queue: " + id);
            }
        }

        private void RemoveFromPrisonQueue(string id)
        {
            if (string.IsNullOrEmpty(id))
                return;

            _prisonStart.Remove(id);
            _lastAttempt.Remove(id);
        }

        public bool HasDuePrisoners()
        {
            try
            {
                double now = NowHours;
                double day = HoursPerDay;

                foreach (var entry in _prisonStart)
                {
                    if (now - entry.Value < day)
                        continue;

                    double last;

                    if (!_lastAttempt.TryGetValue(entry.Key, out last) ||
                        now - last >= day)
                    {
                        Hero hero = FindLivingHero(entry.Key);

                        if (hero != null &&
                            hero.IsPrisoner &&
                            IsNpcDungeon(hero.PartyBelongedToAsPrisoner))
                        {
                            return true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Recycle] Due-prisoner check failed: " + ex);
            }

            return false;
        }

        private static bool IsSafeProcessingTime()
        {
            if (Campaign.Current == null ||
                Campaign.Current.ConversationManager == null ||
                Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                return false;
            }

            if (!(GameStateManager.Current?.ActiveState is MapState))
                return false;

            if (PlayerEncounter.Current != null)
                return false;

            if (MobileParty.MainParty == null ||
                MobileParty.MainParty.MapEvent != null)
            {
                return false;
            }

            return true;
        }

        // Called from SubModule.OnApplicationTick.
        public void Tick()
        {
            try
            {
                var settings = BetterBanditsSettings.Instance;

                if (settings == null || !settings.ModEnabled)
                    return;

                if (!IsSafeProcessingTime())
                    return;

                if (DateTime.UtcNow < _nextWorkUtc)
                    return;

                // One operation at most per second.
                _nextWorkUtc = DateTime.UtcNow.AddSeconds(1);

                ObserveKnownPrisoners();

                if (ProcessOneEscape())
                    return;

                ProcessOneDungeonPrisoner();
            }
            catch (Exception ex)
            {
                BanditLog.Log("[Recycle] Tick failed: " + ex);
            }
        }

        private bool ProcessOneEscape()
        {
            if (_pendingEscapes.Count == 0)
                return false;

            string id = _pendingEscapes[0];
            _pendingEscapes.RemoveAt(0);

            Hero hero = FindLivingHero(id);

            if (hero == null ||
                !hero.IsAlive ||
                hero.IsPrisoner ||
                hero.PartyBelongedTo != null)
            {
                return true;
            }

            // Do not touch a hero currently inside any settlement.
            // In particular, never infer that a player settlement is safe.
            if (hero.CurrentSettlement != null)
            {
                BanditLog.Log(
                    "[Recycle] Escape removal skipped; hero is in settlement: " +
                    id);

                return true;
            }

            try
            {
                KillCharacterAction.ApplyByRemove(hero, false);

                if (hero.IsDead)
                {
                    _knownLeaderIds.Remove(id);
                    RemoveFromPrisonQueue(id);

                    BanditLog.Log(
                        "[Recycle] Escaped NPC-party prisoner removed: " + id);
                }
                else
                {
                    BanditLog.Log(
                        "[Recycle] Escape removal not confirmed: " + id);
                }
            }
            catch (Exception ex)
            {
                // Do not automatically repeat a possibly partial removal.
                BanditLog.Log(
                    "[Recycle] Escape removal failed: " + ex);
            }

            return true;
        }

        private void ProcessOneDungeonPrisoner()
        {
            double now = NowHours;
            double day = HoursPerDay;

            foreach (var entry in _prisonStart
                .OrderBy(pair => pair.Value)
                .ToList())
            {
                string id = entry.Key;
                Hero hero = FindLivingHero(id);

                if (hero == null || !hero.IsAlive)
                {
                    RemoveFromPrisonQueue(id);
                    continue;
                }

                if (!hero.IsPrisoner ||
                    !IsNpcDungeon(hero.PartyBelongedToAsPrisoner))
                {
                    RemoveFromPrisonQueue(id);
                    continue;
                }

                Settlement dungeon =
                    hero.PartyBelongedToAsPrisoner.Settlement;

                // Avoid acting during a siege.
                if (dungeon == null || dungeon.IsUnderSiege)
                    continue;

                double daysHeld = (now - entry.Value) / day;

                if (daysHeld >= 5.0)
                {
                    RemoveExpiredPrisoner(hero);
                    return;
                }

                if (daysHeld < 1.0)
                    continue;

                double last;

                if (_lastAttempt.TryGetValue(id, out last) &&
                    now - last < day)
                {
                    continue;
                }

                // Record before trying, so a failure does not cause
                // repeated attempts during the same day.
                _lastAttempt[id] = now;

                TryRecycleLeader(hero);
                return;
            }
        }

        private void RemoveExpiredPrisoner(Hero hero)
        {
            if (!IsKnownLeader(hero) ||
                !hero.IsAlive ||
                !hero.IsPrisoner ||
                !IsNpcDungeon(hero.PartyBelongedToAsPrisoner))
            {
                return;
            }

            // Keep wanted leaders out of automatic removal until bounty
            // state cleanup is explicitly implemented.
            if (BanditBountyBehavior.IsWantedLeader(hero))
            {
                BanditLog.Log(
                    "[Recycle] Expired wanted leader skipped: " +
                    hero.StringId);

                return;
            }

            string id = hero.StringId;

            try
            {
                KillCharacterAction.ApplyByRemove(hero, false);

                if (hero.IsDead)
                {
                    RemoveFromPrisonQueue(id);
                    _knownLeaderIds.Remove(id);

                    BanditLog.Log(
                        "[Recycle] Expired NPC prisoner removed: " + id);
                }
                else
                {
                    BanditLog.Log(
                        "[Recycle] Expired prisoner removal not confirmed: " +
                        id);
                }
            }
            catch (Exception ex)
            {
                // Remove from automatic processing after an exception:
                // the game's action may have changed state partially.
                RemoveFromPrisonQueue(id);

                BanditLog.Log(
                    "[Recycle] Expired prisoner removal failed: " + ex);
            }
        }

        private void TryRecycleLeader(Hero hero)
        {
            if (!IsKnownLeader(hero) ||
                !hero.IsAlive ||
                !hero.IsPrisoner ||
                !IsNpcDungeon(hero.PartyBelongedToAsPrisoner))
            {
                return;
            }

            if (BanditBountyBehavior.IsWantedLeader(hero))
            {
                BanditLog.Log(
                    "[Recycle] Wanted leader skipped: " + hero.StringId);

                return;
            }

            BanditLeaderBehavior leaders = BanditLeaderBehavior.Current;
            var settings = BetterBanditsSettings.Instance;

            if (leaders == null || settings == null)
                return;

            BanditDifficulty difficulty = settings.GetDifficulty();

            if (!leaders.HasLeaderSlot(difficulty))
            {
                BanditLog.Log(
                    "[Recycle] No leader slot available for " +
                    hero.StringId);

                return;
            }

            MobileParty target = FindTargetParty(hero);

            if (target == null)
            {
                BanditLog.Log(
                    "[Recycle] No suitable leaderless party for " +
                    hero.StringId);

                return;
            }

            // Prepare the component BEFORE releasing the prisoner.
            if (!HeroBanditPartyInstaller.TryInstall(target))
            {
                BanditLog.Log(
                    "[Recycle] Party component unavailable: " +
                    target.StringId);

                return;
            }

            // Recheck everything after preparing the component.
            if (!hero.IsPrisoner ||
                !IsNpcDungeon(hero.PartyBelongedToAsPrisoner) ||
                !leaders.HasLeaderSlot(difficulty) ||
                !IsSuitableTarget(target, hero))
            {
                return;
            }

            string id = hero.StringId;

            try
            {
                _systemReleaseHeroId = id;

                try
                {
                    EndCaptivityAction.ApplyByEscape(
                        hero,
                        null,
                        false);
                }
                finally
                {
                    _systemReleaseHeroId = null;
                }

                if (!hero.IsAlive || hero.IsPrisoner)
                {
                    BanditLog.Log(
                        "[Recycle] Release not confirmed: " + id);

                    return;
                }

                // Do not attach if the party became unsafe after release.
                if (!IsSuitableTarget(target, hero))
                {
                    RemoveFromPrisonQueue(id);

                    BanditLog.Log(
                        "[Recycle] Target changed after release; " +
                        "leader left untouched: " + id);

                    return;
                }

                hero.ChangeState(Hero.CharacterStates.Active);

                AddHeroToPartyAction.Apply(
                    hero,
                    target,
                    false);

                target.ChangePartyLeader(hero);

                if (hero.PartyBelongedTo == target &&
                    target.LeaderHero == hero)
                {
                    RemoveFromPrisonQueue(id);

                    BanditLog.Log(
                        "[Recycle] Leader returned: " +
                        id + " -> " + target.StringId);
                }
                else
                {
                    // Do not retry a partial attachment automatically.
                    RemoveFromPrisonQueue(id);

                    BanditLog.Log(
                        "[Recycle] Attachment not confirmed: " +
                        id + " -> " + target.StringId);
                }
            }
            catch (Exception ex)
            {
                _systemReleaseHeroId = null;

                // Do not automatically repeat after a partial game action.
                RemoveFromPrisonQueue(id);

                BanditLog.Log(
                    "[Recycle] Recycling failed for " + id + ": " + ex);
            }
        }

        private static MobileParty FindTargetParty(Hero hero)
        {
            return MobileParty.All.FirstOrDefault(
                party => IsSuitableTarget(party, hero));
        }

        private static bool IsSuitableTarget(
            MobileParty party,
            Hero hero)
        {
            if (party == null ||
                hero == null ||
                !party.IsActive ||
                !party.IsBandit ||
                party == MobileParty.MainParty ||
                party.LeaderHero != null ||
                party.MapEvent != null ||
                party.CurrentSettlement != null ||
                party.IsCurrentlyUsedByAQuest ||
                party.IsBanditBossParty ||
                party.Army != null ||
                party.MemberRoster == null ||
                party.MemberRoster.TotalManCount <= 0)
            {
                return false;
            }

            // Keep the leader with a party belonging to the same clan.
            if (hero.Clan == null ||
                party.ActualClan == null ||
                party.ActualClan != hero.Clan ||
                party.ActualClan == Clan.PlayerClan)
            {
                return false;
            }

            if (BanditBountyBehavior.IsWantedParty(party))
                return false;

            return IsNotFourberieFollower(party);
        }
    }
}