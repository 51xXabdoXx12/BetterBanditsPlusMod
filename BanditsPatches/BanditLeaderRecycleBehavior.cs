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
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
namespace BetterBandits
{
    public class BanditLeaderRecycleBehavior : CampaignBehaviorBase
    {
        public static BanditLeaderRecycleBehavior Current;

        // تعيّنها إضافة Contracts عند تشغيل الحملة.
        public static Func<Hero, bool> IsHeroReservedByContract;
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
        // Hero ID -> مدينة المجلس التي يقيم فيها.
        private Dictionary<string, string> _hallResidents =
            new Dictionary<string, string>();

        // عمليات بدأ تغيير حالة القائد فيها ولم تُؤكد نتيجتها.
        // محفوظة حتى لا تتكرر تلقائياً بعد تحميل الحفظ.
        private List<string> _hallTransferUncertain =
            new List<string>();

        private const int MaxHallResidents = 5;
        // أقل مدة بين وصول قائدين إلى مجالس اللاعب، بأيام اللعبة.
        private const double HallArrivalIntervalDays = 10.0;

        // محفوظان في السيف حتى لا يُعاد ضبط المؤقت بعد التحميل.
        private bool _hasHallArrivalTime;
        private double _lastHallArrivalHours;
        // Prevent our own release from being treated as an NPC-party escape.
        private string _systemReleaseHeroId;

        // Process only one operation per interval.
        private DateTime _nextWorkUtc = DateTime.MinValue;
        internal static bool IsProtectedByContract(Hero hero)
        {
            if (hero == null ||
                string.IsNullOrEmpty(hero.StringId) ||
                Campaign.Current == null)
            {
                return true;
            }

            try
            {
                if (IsHeroReservedByContract != null)
                    return IsHeroReservedByContract(hero);

                // إذا كانت الإضافة محمّلة ولكن لم تسجّل الفحص بعد،
                // لا نفترض أن القائد غير مرتبط بعقد.
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetType(
                            "BetterBanditsContracts.BanditContractsBehavior",
                            false) != null)
                    {
                        return true;
                    }
                }

                // الإضافة غير محملة، فلا يوجد فحص Contracts.
                return false;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Recycle] Contract protection check failed: " + ex);

                // عند الشك لا نغيّر القائد.
                return true;
            }
        }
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
            dataStore.SyncData(
            "BBP_Hall_Residents",
            ref _hallResidents);

            dataStore.SyncData(
                "BBP_Hall_TransferUncertain",
                ref _hallTransferUncertain);
            dataStore.SyncData(
            "BBP_Hall_HasArrivalTime",
            ref _hasHallArrivalTime);

            dataStore.SyncData(
                "BBP_Hall_LastArrivalHours",
                ref _lastHallArrivalHours);
            if (_knownLeaderIds == null)
                _knownLeaderIds = new List<string>();
            if (_hallResidents == null)
                _hallResidents = new Dictionary<string, string>();

            if (_hallTransferUncertain == null)
                _hallTransferUncertain = new List<string>();
            if (_prisonStart == null)
                _prisonStart = new Dictionary<string, double>();

            if (_lastAttempt == null)
                _lastAttempt = new Dictionary<string, double>();

            if (_pendingEscapes == null)
                _pendingEscapes = new List<string>();
        }
        private bool IsHallArrivalDue()
        {
            // السيفات القديمة وأول وصول في الحملة.
            if (!_hasHallArrivalTime)
                return true;

            double elapsedHours = NowHours - _lastHallArrivalHours;
            double requiredHours = HallArrivalIntervalDays * HoursPerDay;

            return elapsedHours >= requiredHours;
        }
        private bool IsProtectedFromAutomaticLeaderChanges(Hero hero)
        {
            if (hero == null ||
                string.IsNullOrEmpty(hero.StringId))
            {
                return true;
            }

            return _hallTransferUncertain.Contains(hero.StringId) ||
                   IsProtectedByContract(hero);
        }
        private int GetHallResidentCount()
        {
            // الحالات غير المؤكدة تحجز مكاناً احتياطياً أيضاً،
            // حتى لا نتجاوز الحد بعد خطأ جزئي.
            return _hallResidents.Keys
                .Union(_hallTransferUncertain)
                .Distinct()
                .Count();
        }

        private static Settlement FindPlayerHallTown(
            Settlement origin)
        {
            if (Clan.PlayerClan == null)
                return null;

            IEnumerable<Settlement> towns =
                Settlement.All.Where(
                    town =>
                        town != null &&
                        town.IsTown &&
                        town.OwnerClan == Clan.PlayerClan &&
                        !town.IsUnderSiege &&
                        town.LocationComplex != null &&
                        town.LocationComplex.GetLocationWithId(
                            "lordshall") != null);

            if (origin != null)
            {
                return towns
                    .OrderBy(
                        town => town.Position.DistanceSquared(
                            origin.Position))
                    .FirstOrDefault();
            }

            return towns.FirstOrDefault();
        }

        private bool CanMovePrisonerToHall(Hero hero)
        {
            if (hero == null ||
                string.IsNullOrEmpty(hero.StringId) ||
                !IsKnownLeader(hero) ||
                !hero.IsAlive ||
                !hero.IsPrisoner ||
                hero.CharacterObject == null ||
                !IsNpcDungeon(hero.PartyBelongedToAsPrisoner))
            {
                return false;
            }

            if (Clan.PlayerClan == null ||
                BanditLeaderBehavior.Current == null ||
                BanditBountyBehavior.Current == null)
            {
                return false;
            }

            if (IsProtectedFromAutomaticLeaderChanges(hero) ||
                BanditBountyBehavior.IsWantedLeader(hero))
            {
                return false;
            }

            // نفس القيود الأساسية المستخدمة في حوار المجلس.
            if (hero.Clan == null ||
                hero.Clan == Clan.PlayerClan ||
                !hero.Clan.IsBanditFaction ||
                hero.CompanionOf != null ||
                hero.IsClanLeader ||
                hero.IsFactionLeader ||
                hero.GovernorOf != null ||
                hero.Issue != null ||
                hero.Occupation != Occupation.Lord)
            {
                return false;
            }

            if (_hallResidents.ContainsKey(hero.StringId) ||
                GetHallResidentCount() >= MaxHallResidents)
            {
                return false;
            }

            Settlement dungeon =
                hero.PartyBelongedToAsPrisoner.Settlement;

            return dungeon != null &&
                   !dungeon.IsUnderSiege;
        }

        private bool TryMovePrisonerToHall(Hero hero)
        {
            if (!CanMovePrisonerToHall(hero) ||
                !IsHallArrivalDue())
                        {
                            return false;
                        }

            Settlement dungeon =
                hero.PartyBelongedToAsPrisoner.Settlement;

            Settlement destination =
                FindPlayerHallTown(dungeon);

            if (destination == null)
                return false;

            // إعادة الفحص قبل تغيير حالة الأسير.
            if (!CanMovePrisonerToHall(hero) ||
                IsProtectedFromAutomaticLeaderChanges(hero) ||
                destination.OwnerClan != Clan.PlayerClan ||
                destination.IsUnderSiege)
            {
                return false;
            }

            string id = hero.StringId;
            string stage = "release";

            // نسجل الحالة قبل استدعاء أكشن اللعبة.
            _hallTransferUncertain.Add(id);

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

                if (!hero.IsAlive ||
                    hero.IsPrisoner ||
                    hero.PartyBelongedToAsPrisoner != null)
                {
                    throw new InvalidOperationException(
                        "Release was not confirmed.");
                }

                // لا ننقل إذا تغيرت الملكية أو ظهرت حماية بعد الإطلاق.
                stage = "revalidation";

                if (destination.OwnerClan != Clan.PlayerClan ||
                    destination.IsUnderSiege ||
                    IsProtectedByContract(hero) ||
                    BanditBountyBehavior.IsWantedLeader(hero))
                {
                    throw new InvalidOperationException(
                        "Destination or protection changed after release.");
                }

                stage = "teleport";

                TeleportHeroAction.ApplyImmediateTeleportToSettlement(
                    hero,
                    destination);

                if (!hero.IsAlive ||
                    hero.IsPrisoner ||
                    hero.PartyBelongedTo != null ||
                    hero.CurrentSettlement != destination)
                {
                    throw new InvalidOperationException(
                        "Hall settlement transfer was not confirmed.");
                }

                // تأكد النقل؛ يبدأ الآن انتظار عشرة أيام للقائد التالي.
                _lastHallArrivalHours = NowHours;
                _hasHallArrivalTime = true;

                stage = "register resident";

                _hallResidents[id] = destination.StringId;

                // يبقى معروفاً كقائد BBP حتى يعمل حوار المجلس الحالي.
                BanditLeaderBehavior.Current._banditLeaders.Add(hero);

                _pendingEscapes.Remove(id);
                RemoveFromPrisonQueue(id);

                _hallTransferUncertain.Remove(id);

                BanditLog.Log(
                    "[HallResidence] Leader moved: hero=" + id +
                    " town=" + destination.StringId);

                return true;
            }
            catch (Exception ex)
            {
                _systemReleaseHeroId = null;

                // إذا بدأ النقل فقد تكون اللعبة نقلت القائد قبل الاستثناء.
                // نحجز الفترة احتياطياً حتى لا يصل قائد آخر مباشرة.
                if (stage == "teleport" ||
                    stage == "register resident")
                {
                    _lastHallArrivalHours = NowHours;
                    _hasHallArrivalTime = true;
                }

                // تبقى الحالة غير مؤكدة ومحفوظة؛ لا نكرر النقل أو الحذف.
                BanditLog.Log(
                    "[HallResidence] Transfer uncertain: hero=" + id +
                    " stage=" + stage +
                    " exception=" + ex);

                return true;
            }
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

        public bool IsKnownLeader(Hero hero)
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
            foreach (string id in _hallResidents.Keys.ToList())
            {
                Hero resident = FindLivingHero(id);

                if (resident == null ||
                    !resident.IsAlive ||
                    resident.IsPrisoner ||
                    _hallTransferUncertain.Contains(id) ||
                    BanditLeaderBehavior.Current == null)
                {
                    continue;
                }

                BanditLeaderBehavior.Current._banditLeaders.Add(resident);
            }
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
            starter.AddDialogLine(
                "bb_hall_recruit_start",
                "start",
                "bb_hall_recruit_options",
                "{=bb_hall_recruit_offer}I have left my band behind. " +
                "Pay me {BB_HALL_PRICE} denars, and I will join you.",
                HallRecruitConversationCondition,
                null,
                2100);

            starter.AddDialogLine(
                "bb_hall_recruit_pretalk",
                "lord_pretalk",
                "bb_hall_recruit_options",
                "{=bb_hall_recruit_offer}I have left my band behind. " +
                "Pay me {BB_HALL_PRICE} denars, and I will join you.",
                HallRecruitConversationCondition,
                null,
                2100);

            starter.AddPlayerLine(
                "bb_hall_recruit_accept",
                "bb_hall_recruit_options",
                "bb_hall_recruit_accepted",
                "{=bb_hall_recruit_accept}Agreed. I will pay {BB_HALL_PRICE} denars.",
                HallCanOfferPayment,
                QueueHallRecruitment,
                2100);

            starter.AddPlayerLine(
                "bb_hall_recruit_cannot_pay",
                "bb_hall_recruit_options",
                "bb_hall_recruit_cannot_pay_reply",
                "{=bb_hall_recruit_cannot_pay}I cannot hire you right now.",
                HallCannotOfferPayment,
                null,
                2100);

            starter.AddDialogLine(
                "bb_hall_recruit_cannot_pay_reply",
                "bb_hall_recruit_cannot_pay_reply",
                "close_window",
                "{=bb_hall_recruit_cannot_pay_reply}I understand. " +
                "Let me know when you are ready.",
                null,
                null,
                2100);

            starter.AddPlayerLine(
                "bb_hall_recruit_leave",
                "bb_hall_recruit_options",
                "close_window",
                "{=bb_hall_recruit_leave}Not now. Farewell.",
                null,
                null,
                2100);

            starter.AddDialogLine(
                "bb_hall_recruit_accepted",
                "bb_hall_recruit_accepted",
                "close_window",
                "{=bb_hall_recruit_accepted}Very well. Let us make the arrangements.",
                null,
                null,
                2100);

            // حوار آمن إذا لم يكن تجنيد قائد BBP متاحاً.
            // أولوية حوار التجنيد العادي هي 2100؛ هذا الحوار أقل منها.
            starter.AddDialogLine(
                "bb_hall_safe_start",
                "start",
                "close_window",
                "{=bb_hall_safe_unavailable}We cannot discuss that right now. Farewell.",
                HallSafeFallbackCondition,
                null,
                2000);

            starter.AddDialogLine(
                "bb_hall_safe_pretalk",
                "lord_pretalk",
                "close_window",
                "{=bb_hall_safe_unavailable}We cannot discuss that right now. Farewell.",
                HallSafeFallbackCondition,
                null,
                2000);
        }
        private bool HallSafeFallbackCondition()
        {
            try
            {
                Hero hero = Hero.OneToOneConversationHero;
                Settlement settlement = Settlement.CurrentSettlement;
                BanditLeaderBehavior leaders = BanditLeaderBehavior.Current;

                if (hero == null ||
                    settlement == null ||
                    Clan.PlayerClan == null ||
                    leaders == null ||
                    string.IsNullOrEmpty(hero.StringId))
                {
                    return false;
                }

                // الحماية محصورة في المدن المملوكة لعشيرة اللاعب.
                if (!settlement.IsTown ||
                    settlement.OwnerClan != Clan.PlayerClan ||
                    hero.CurrentSettlement != settlement)
                {
                    return false;
                }

                // لا نعترض حوار الأسرى أو المرافقين أو قادة الفرق.
                if (!hero.IsAlive ||
                    hero.IsPrisoner ||
                    hero.PartyBelongedToAsPrisoner != null ||
                    hero.PartyBelongedTo != null ||
                    hero.CompanionOf != null ||
                    hero == Hero.MainHero)
                {
                    return false;
                }

                // لا نعترض الشخصيات التي لها أدوار خاصة.
                if (hero.Clan == null ||
                    hero.Clan == Clan.PlayerClan ||
                    !hero.Clan.IsBanditFaction ||
                    hero.IsClanLeader ||
                    hero.IsFactionLeader ||
                    hero.GovernorOf != null ||
                    hero.Issue != null ||
                    hero.Occupation != Occupation.Lord)
                {
                    return false;
                }

                // لا نحكم على الشخصية من شكلها أو اسمها فقط.
                if (!IsKnownLeader(hero) &&
                    !leaders.IsTrackedLeader(hero))
                {
                    return false;
                }

                // إذا كان حوار التجنيد متاحاً، نتركه يعمل كالمعتاد.
                if (HallRecruitConversationCondition())
                    return false;

                return true;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[HallRecruit] Safe fallback condition failed: " + ex);

                return false;
            }
        }
        // سعر مؤقت للاختبار، وليس قيمة نهائية للميزة.

        // هذه الحالة مؤقتة ولا تُحفظ.
        // لذلك لا تحفظ اللعبة أثناء اختبار هذه النسخة.
        private Hero _hallPendingHero;
        private Settlement _hallPendingSettlement;
        // السعر الذي وافق عليه اللاعب وينتظر التنفيذ.
        private int _hallPendingPrice;

        // عرض مؤقت مرتبط بالقائد والمدينة خلال المحادثة.
        private Hero _hallQuotedHero;
        private Settlement _hallQuotedSettlement;
        private int _hallQuotedPrice;

        // يمنع إعادة محاولة عملية تغيرت جزئياً خلال الجلسة الحالية.
        private readonly HashSet<string> _hallUncertainIds =
            new HashSet<string>();

        private void SetHallRecruitPriceText()
        {
            MBTextManager.SetTextVariable(
                "BB_HALL_PRICE",
                _hallQuotedPrice);
        }

        private void ClearHallRecruitQuote()
        {
            _hallQuotedHero = null;
            _hallQuotedSettlement = null;
            _hallQuotedPrice = 0;
        }

        private bool IsHallRecruitCandidate(
            Hero hero,
            Settlement settlement,
            bool requireHallLocation)
        {
            if (hero == null ||
                settlement == null ||
                Clan.PlayerClan == null ||
                MobileParty.MainParty == null ||
                BanditLeaderBehavior.Current == null ||
                BanditBountyBehavior.Current == null)
            {
                return false;
            }

            if (!settlement.IsTown ||
    settlement.OwnerClan != Clan.PlayerClan ||
    !hero.IsAlive ||
                hero.IsPrisoner ||
                hero.PartyBelongedToAsPrisoner != null ||
                hero.PartyBelongedTo != null ||
                hero.CurrentSettlement != settlement ||
                hero.CharacterObject == null ||
                string.IsNullOrEmpty(hero.StringId))
            {
                return false;
            }

            if (_hallUncertainIds.Contains(hero.StringId))
                return false;
            if (IsProtectedFromAutomaticLeaderChanges(hero))
                return false;
            if (!BanditLeaderBehavior.Current.IsTrackedLeader(hero) ||
                !IsKnownLeader(hero))
            {
                return false;
            }

            // لا نغيّر قادة العشائر أو الشخصيات ذات الأدوار الخاصة.
            if (hero.Clan == null ||
                hero.Clan == Clan.PlayerClan ||
                !hero.Clan.IsBanditFaction ||
                hero.CompanionOf != null ||
                hero.IsClanLeader ||
                hero.IsFactionLeader ||
                hero.GovernorOf != null ||
                hero.Issue != null)
            {
                return false;
            }

            if (hero.Occupation != Occupation.Lord)
                return false;

            // حماية مكافآت BBP فقط.
            // هذا لا يفحص عقود إضافة Contracts.
            if (BanditBountyBehavior.IsWantedLeader(hero))
                return false;

            if (requireHallLocation)
            {
                LocationComplex complex = LocationComplex.Current;

                if (complex == null)
                    return false;

                Location location = complex.GetLocationOfCharacter(hero);

                if (location == null ||
                    location.StringId != "lordshall")
                {
                    return false;
                }
            }

            return true;
        }

        private bool HallRecruitConversationCondition()
        {
            try
            {
                if (_hallPendingHero != null)
                    return false;

                Hero hero = Hero.OneToOneConversationHero;
                Settlement settlement = Settlement.CurrentSettlement;

                if (!IsHallRecruitCandidate(hero, settlement, true))
                    return false;

                // نحسب السعر مرة واحدة لهذا العرض، حتى يبقى السعر
                // المعروض هو نفسه الذي يوافق عليه اللاعب.
                if (_hallQuotedHero != hero ||
                    _hallQuotedSettlement != settlement ||
                    _hallQuotedPrice <= 0)
                {
                    _hallQuotedHero = hero;
                    _hallQuotedSettlement = settlement;
                    _hallQuotedPrice = CalculateHallLeaderRecruitPrice(hero);

                    BanditLog.Log(
                        "[HallRecruit] Quote hero=" + hero.StringId +
                        " level=" + hero.Level +
                        " price=" + _hallQuotedPrice);
                }

                SetHallRecruitPriceText();
                return true;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[HallRecruit] Conversation condition failed: " + ex);

                return false;
            }
        }
        private bool HallHasRoomAndMoney(int price)
        {
            return price > 0 &&
                   Clan.PlayerClan != null &&
                   MobileParty.MainParty != null &&
                   Hero.MainHero != null &&
                   Clan.PlayerClan.Companions.Count <
                       Clan.PlayerClan.CompanionLimit &&
                   Hero.MainHero.Gold >= price;
        }

        private bool HallCanOfferPayment()
        {
            try
            {
                return HallRecruitConversationCondition() &&
                       HallHasRoomAndMoney(_hallQuotedPrice);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[HallRecruit] Payment check failed: " + ex);

                return false;
            }
        }

        private bool HallCannotOfferPayment()
        {
            try
            {
                return HallRecruitConversationCondition() &&
                       !HallHasRoomAndMoney(_hallQuotedPrice);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[HallRecruit] Unavailable check failed: " + ex);

                return false;
            }
        }

        private void QueueHallRecruitment()
        {
            try
            {
                Hero hero = Hero.OneToOneConversationHero;
                Settlement settlement = Settlement.CurrentSettlement;

                if (_hallPendingHero != null ||
                    hero != _hallQuotedHero ||
                    settlement != _hallQuotedSettlement ||
                    _hallQuotedPrice <= 0 ||
                    !IsHallRecruitCandidate(hero, settlement, true) ||
                    !HallHasRoomAndMoney(_hallQuotedPrice))
                {
                    HallRecruitMessage(
                        "{=bb_hall_recruit_unavailable}" +
                        "Recruitment is no longer available.");

                    return;
                }

                // نحتفظ بنفس السعر الذي ظهر للاعب.
                // لا نغيّر الشخصية أثناء المحادثة.
                _hallPendingHero = hero;
                _hallPendingSettlement = settlement;
                _hallPendingPrice = _hallQuotedPrice;

                BanditLog.Log(
                    "[HallRecruit] Queued hero=" + hero.StringId +
                    " settlement=" + settlement.StringId +
                    " price=" + _hallPendingPrice);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[HallRecruit] Queue failed: " + ex);

                HallRecruitMessage(
                    "{=bb_hall_recruit_unavailable}" +
                    "Recruitment is no longer available.");
            }
        }
        private static void HallRecruitMessage(string text)
        {
            InformationManager.DisplayMessage(
                new InformationMessage(
                    new TextObject(text).ToString()));
        }

        // يستدعى من SubModule.OnApplicationTick.
        // لا يشترط MapState ولا يغلق المشهد أو القائمة.
        public void TickHallRecruitment()
        {
            TryRefreshHallRecruitMenu();

            if (Campaign.Current == null ||
                Campaign.Current.ConversationManager == null ||
                Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                return;
            }

            // انتهت المحادثة؛ العرض القادم سيُحسب من جديد.
            // السعر المقبول محفوظ بشكل منفصل في _hallPendingPrice.
            ClearHallRecruitQuote();

            if (_hallPendingHero == null)
                return;

            Hero hero = _hallPendingHero;
            Settlement settlement = _hallPendingSettlement;
            int price = _hallPendingPrice;

            // إزالة الطلب قبل التنفيذ تمنع تكراره تلقائياً.
            _hallPendingHero = null;
            _hallPendingSettlement = null;
            _hallPendingPrice = 0;

            bool mutationStarted = false;
            string stage = "validation";

            try
            {
                // فحص مجدداً بعد انتهاء الحوار.
                // لا نعتمد على LocationComplex.Current هنا، لأنه قد يتغير
                // عندما تكون المحادثة قد بدأت من قائمة المدينة.
                if (!IsHallRecruitCandidate(hero, settlement, false) ||
                    Settlement.CurrentSettlement != settlement ||
                    !HallHasRoomAndMoney(price) ||
                    MobileParty.MainParty.MapEvent != null)
                {
                    BanditLog.Log(
                        "[HallRecruit] Cancelled before conversion: " +
                        (hero != null ? hero.StringId : "null"));

                    HallRecruitMessage(
                        "{=bb_hall_recruit_unavailable}" +
                        "Recruitment is no longer available.");

                    return;
                }

                string heroId = hero.StringId;
                int playerGoldBefore = Hero.MainHero.Gold;

                BanditLog.Log(
                    "[HallRecruit] Starting hero=" + heroId +
                    " clan=" + hero.Clan.StringId +
                    " occupation=" + hero.Occupation +
                    " price=" + price +
                    " playerGold=" + playerGoldBefore);

                mutationStarted = true;

                // إزالة ارتباط العشيرة القديم من خلال خاصية اللعبة،
                // وليس بمجرد تغيير CompanionOf.
                stage = "remove old clan";
                hero.Clan = null;

                stage = "change occupation";
                hero.SetNewOccupation(Occupation.Wanderer);

                stage = "add companion";
                AddCompanionAction.Apply(Clan.PlayerClan, hero);

                stage = "add to player party";
                AddHeroToPartyAction.Apply(
                    hero,
                    MobileParty.MainParty,
                    false);

                if (hero.CompanionOf != Clan.PlayerClan ||
                    hero.PartyBelongedTo != MobileParty.MainParty ||
                    hero.Occupation != Occupation.Wanderer)
                {
                    throw new InvalidOperationException(
                        "Companion state was not confirmed.");
                }

                // لا نكرر الخصم إذا أطلق أحد المستمعين استثناءً.
                if (Hero.MainHero.Gold < price)
                {
                    throw new InvalidOperationException(
                        "Player gold changed before payment.");
                }

                stage = "payment";
                GiveGoldAction.ApplyBetweenCharacters(
                    Hero.MainHero,
                    hero,
                    price);

                if (Hero.MainHero.Gold !=
                    playerGoldBefore - price)
                {
                    throw new InvalidOperationException(
                        "Payment amount could not be confirmed.");
                }

                stage = "remove BBP tracking";

                // لم يعد القائد مرشحاً لأنظمة القادة وإعادة التدوير.
                BanditLeaderBehavior.Current._banditLeaders.Remove(hero);

                _knownLeaderIds.Remove(heroId);
                _pendingEscapes.Remove(heroId);
                RemoveFromPrisonQueue(heroId);
                _hallResidents.Remove(heroId);
                HallRecruitMarkerRegistry.Register(hero);
                // تحديث القائمة لاحقاً عندما تصبح ظاهرة.
                // لا نغادر المجلس ولا نغيّر القائمة الحالية.
                _hallMenuRefreshSettlement = settlement;
                BanditLog.Log(
                    "[HallRecruit] SUCCESS hero=" + heroId +
                    " companionOf=" + hero.CompanionOf.StringId +
                    " party=" + hero.PartyBelongedTo.StringId +
                    " occupation=" + hero.Occupation +
                    " playerGold=" + Hero.MainHero.Gold);

                HallRecruitMessage(
                    "{=bb_hall_recruit_success}" +
                    "The bandit leader has joined your party.");
            }
            catch (Exception ex)
            {
                string heroId =
                    hero != null ? hero.StringId : "null";

                if (mutationStarted && !string.IsNullOrEmpty(heroId))
                    _hallUncertainIds.Add(heroId);

                BanditLog.Log(
                    "[HallRecruit] FAILED hero=" + heroId +
                    " stage=" + stage +
                    " mutationStarted=" + mutationStarted +
                    " exception=" + ex);

                if (hero != null)
                {
                    BanditLog.Log(
                        "[HallRecruit] State after failure: " +
                        "alive=" + hero.IsAlive +
                        " occupation=" + hero.Occupation +
                        " clan=" +
                            (hero.Clan != null
                                ? hero.Clan.StringId
                                : "null") +
                        " companionOf=" +
                            (hero.CompanionOf != null
                                ? hero.CompanionOf.StringId
                                : "null") +
                        " party=" +
                            (hero.PartyBelongedTo != null
                                ? hero.PartyBelongedTo.StringId
                                : "null") +
                        " playerGold=" +
                            (Hero.MainHero != null
                                ? Hero.MainHero.Gold.ToString()
                                : "null"));
                }

                HallRecruitMessage(
                    "{=bb_hall_recruit_uncertain}" +
                    "Recruitment could not be confirmed. " +
                    "Do not save; check the mod log.");
            }
        }
        private bool MaintainHallResidents()
        {
            if (Campaign.Current == null ||
                Clan.PlayerClan == null ||
                _hallResidents == null ||
                _hallTransferUncertain == null)
            {
                return false;
            }

            foreach (var entry in _hallResidents.ToList())
            {
                string id = entry.Key;

                if (string.IsNullOrEmpty(id))
                    continue;

                // حتى لو أصبح Hero ميتاً، قد يكون أكشن الحذف رمى
                // استثناءً قبل إكمال بقية تنظيف اللعبة.
                if (_hallTransferUncertain.Contains(id) ||
                    _hallUncertainIds.Contains(id))
                {
                    continue;
                }

                // FindLivingHero يبحث في قائمة الأحياء فقط.
                Hero hero = FindLivingHero(id);

                if (hero == null)
                {
                    // لا نفترض أن الشخصية ماتت لمجرد عدم العثور عليها.
                    // نحرر المكان فقط إذا وجدناها ميتة صراحةً.
                    Hero deadHero = Hero.DeadOrDisabledHeroes
                        .FirstOrDefault(
                            h => h != null &&
                                 h.StringId == id &&
                                 h.IsDead);

                    if (deadHero != null)
                    {
                        _hallResidents.Remove(id);
                        _hallTransferUncertain.Remove(id);

                        BanditLog.Log(
                            "[HallResidence] Removed dead resident: " + id);

                        return true;
                    }

                    // الحالة غير معروفة؛ نحتفظ بالتسجيل.
                    continue;
                }


                // إذا أُسر أو انضم لفرقة أو أصبح مرافقاً، نزيل تسجيل
                // المجلس فقط. لا نغيّر الأسر أو الفرقة أو الشخصية.
                if (hero.IsPrisoner ||
                    hero.PartyBelongedToAsPrisoner != null ||
                    hero.PartyBelongedTo != null ||
                    hero.CompanionOf != null)
                {
                    _hallResidents.Remove(id);

                    BanditLog.Log(
                        "[HallResidence] Removed non-resident registration: " +
                        id);

                    return true;
                }

                Settlement current = hero.CurrentSettlement;

                if (current == null)
                {
                    // قد تكون اللعبة تنقله حالياً؛ لا نخمن أثناء السفر.
                    if (hero.IsTraveling)
                        continue;

                    _hallResidents.Remove(id);

                    BanditLog.Log(
                        "[HallResidence] Leader is no longer in a settlement: " +
                        id);

                    return true;
                }

                if (current.OwnerClan == null)
                {
                    // الملكية غير معروفة، فلا نغير الشخصية.
                    continue;
                }

                // ما زال في مدينة مملوكة لعشيرة اللاعب.
                if (current.IsTown &&
                    current.OwnerClan == Clan.PlayerClan)
                {
                    // إذا نقلته اللعبة إلى مدينة أخرى من مدن اللاعب،
                    // صحّح التسجيل دون تغيير الشخصية.
                    if (entry.Value != current.StringId)
                    {
                        _hallResidents[id] = current.StringId;

                        BanditLog.Log(
                            "[HallResidence] Updated resident town: " +
                            id + " -> " + current.StringId);

                        return true;
                    }

                    continue;
                }

                // لا ننقل قائداً محمياً أو ذا دور خاص.
                if (!IsKnownLeader(hero) ||
                    IsProtectedByContract(hero) ||
                    BanditBountyBehavior.Current == null ||
                    BanditBountyBehavior.IsWantedLeader(hero) ||
                    hero == Hero.MainHero ||
                    hero.Clan == null ||
                    hero.Clan == Clan.PlayerClan ||
                    !hero.Clan.IsBanditFaction ||
                    hero.IsClanLeader ||
                    hero.IsFactionLeader ||
                    hero.GovernorOf != null ||
                    hero.Issue != null ||
                    hero.Occupation != Occupation.Lord)
                {
                    continue;
                }
                // هذا الفرع يخص المدن التي لم تعد تابعة لعشيرة اللاعب.
                if (!current.IsTown ||
                    current.OwnerClan == Clan.PlayerClan)
                {
                    continue;
                }

                if (TryRemoveLeaderFromHallTown(hero))
                    return true;

                continue;
            }

            return false;
        }
        // إذا توجد مدينة للاعب ولكنها محاصرة أو تعذر
        // التحقق من 
        private static int CalculateHallLeaderRecruitPrice(Hero hero)
        {
            if (hero == null)
                throw new ArgumentNullException(nameof(hero));

            const long basePrice = 10000L;
            const long maxPrice = 2000000L;

            long price = basePrice;

            // مستوى القائد.
            int level = Math.Max(0, Math.Min(hero.Level, 100));
            price += level * 500L;

            // جميع المهارات المسجلة، بما فيها المهارات غير القتالية.
            var skills = MBObjectManager.Instance.GetObjectTypeList<SkillObject>();

            if (skills == null)
                throw new InvalidOperationException("Skill list is unavailable.");

            foreach (SkillObject skill in skills)
            {
                if (skill == null)
                    continue;

                int value = Math.Max(0, Math.Min(hero.GetSkillValue(skill), 1000));

                // المهارات المرتفعة تزيد السعر أكثر من المهارات المنخفضة.
                price += value * 20L;
                price += ((long)value * value) / 10L;
            }

            // القيمة الكاملة للمعدات القتالية التي يحملها القائد.
            price += GetHallLeaderBattleEquipmentValue(hero);

            // تقريب السعر إلى أعلى 100 دينار.
            price = ((price + 99L) / 100L) * 100L;

            return (int)Math.Min(price, maxPrice);
        }

        private static long GetHallLeaderBattleEquipmentValue(Hero hero)
        {
            Equipment equipment = hero.BattleEquipment;

            if (equipment == null)
                return 0L;

            long total = 0L;

            for (int i = 0; i < Equipment.EquipmentSlotLength; i++)
            {
                EquipmentElement element = equipment[i];

                if (element.Item == null)
                    continue;

                // ItemValue تأخذ جودة القطعة وتعديلها بالحسبان.
                int itemValue = element.ItemValue;

                if (itemValue > 0)
                    total += itemValue;
            }

            return total;
        }

        private void TryRefreshHallRecruitMenu()
        {
            Settlement settlement = _hallMenuRefreshSettlement;

            if (settlement == null)
                return;

            try
            {
                if (Campaign.Current == null ||
                    Game.Current == null ||
                    Game.Current.GameStateManager == null ||
                    Campaign.Current.ConversationManager == null)
                {
                    return;
                }

                if (Campaign.Current.ConversationManager
                    .IsConversationInProgress)
                {
                    return;
                }

                // إذا غادر اللاعب المدينة قبل التحديث، لا نحدّث
                // قائمة مستوطنة أخرى.
                if (Settlement.CurrentSettlement != settlement)
                {
                    _hallMenuRefreshSettlement = null;

                    BanditLog.Log(
                        "[HallRecruit] Menu refresh cancelled: " +
                        "settlement changed.");

                    return;
                }

                // أثناء الوجود داخل مشهد المجلس ننتظر؛ لا نغلقه.
                MapState mapState =
                    Game.Current.GameStateManager.ActiveState as MapState;

                if (mapState == null || mapState.MapConversationActive)
                    return;

                var menuContext = mapState.MenuContext;

                if (menuContext == null ||
                    menuContext != Campaign.Current.CurrentMenuContext ||
                    menuContext.GameMenu == null ||
                    menuContext.Handler == null)
                {
                    return;
                }

                var overlay = menuContext.GameMenu.OverlayType;

                if (overlay !=
                        TaleWorlds.CampaignSystem.GameMenus.GameMenu
                            .MenuOverlayType.SettlementWithCharacters &&
                    overlay !=
                        TaleWorlds.CampaignSystem.GameMenus.GameMenu
                            .MenuOverlayType.SettlementWithBoth)
                {
                    return;
                }

                string menuId = menuContext.GameMenu.StringId;

                // محاولة واحدة فقط، حتى لو حدث استثناء.
                _hallMenuRefreshSettlement = null;

                menuContext.Refresh();

                BanditLog.Log(
                    "[HallRecruit] Menu refresh requested: " + menuId);
            }
            catch (Exception ex)
            {
                _hallMenuRefreshSettlement = null;

                BanditLog.Log(
                    "[HallRecruit] Menu refresh failed: " + ex);
            }
        }
        private Settlement _hallMenuRefreshSettlement;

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
                // One operation at most per second.
                _nextWorkUtc = DateTime.UtcNow.AddSeconds(1);

                if (MaintainHallResidents())
                    return;

                if (MaintainLegacyHallPopulation())
                    return;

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
            if (hero != null &&
    IsProtectedFromAutomaticLeaderChanges(hero))
            {
                BanditLog.Log(
                    "[Recycle] Protected escape skipped: " + id);

                return true;
            }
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
            // لا نحذف قائداً مطلوباً أو ذا دور خاص.
            if (!IsKnownLeader(hero) ||
                BanditBountyBehavior.Current == null ||
                BanditBountyBehavior.IsWantedLeader(hero) ||
                hero == Hero.MainHero ||
                hero.CompanionOf != null ||
                hero.IsClanLeader ||
                hero.IsFactionLeader ||
                hero.GovernorOf != null ||
                hero.Issue != null)
            {
                BanditLog.Log(
                    "[Recycle] Escape removal skipped; leader is protected: " +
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
        private DateTime _nextHallAuditUtc = DateTime.MinValue;
        // هل نقدر نثبت أن هذا Hero قائد BBP حر داخل قاعة مدينة؟
        private bool IsTrackedHallLeader(Hero hero)
        {
            if (hero == null ||
                string.IsNullOrEmpty(hero.StringId) ||
                !hero.IsAlive ||
                hero.IsPrisoner ||
                hero.PartyBelongedToAsPrisoner != null ||
                hero.PartyBelongedTo != null ||
                hero.CompanionOf != null ||
                hero.CharacterObject == null ||
                hero.Clan == null ||
                !hero.Clan.IsBanditFaction)
            {
                return false;
            }

            if (hero.Occupation != Occupation.Lord &&
                hero.Occupation != Occupation.Bandit)
            {
                return false;
            }

            BanditLeaderBehavior leaders =
                BanditLeaderBehavior.Current;

            if (leaders == null ||
                (!IsKnownLeader(hero) &&
                 !leaders.IsTrackedLeader(hero)))
            {
                return false;
            }

            Settlement town = hero.CurrentSettlement;

            if (town == null ||
                !town.IsTown ||
                town.OwnerClan == null ||
                town.LocationComplex == null)
            {
                return false;
            }



            try
            {
                // إذا كانت اللعبة تملك موقعاً فعلياً، نعتمد عليه.
                Location actual =
                    town.LocationComplex.GetLocationOfCharacter(hero);

                if (actual != null)
                    return actual.StringId == "lordshall";

                // وإلا نسأل نموذج اللعبة عن الموقع المتوقع.
                var model = Campaign.Current?.Models?.HeroAgentLocationModel;

                if (model == null)
                    return false;

                TaleWorlds.CampaignSystem.ComponentInterfaces
                    .HeroAgentLocationModel.HeroLocationDetail detail;

                Location predicted = model.GetLocationForHero(
                    hero,
                    town,
                    out detail);

                return predicted != null &&
                       predicted.StringId == "lordshall";
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[HallCleanup] Could not determine location for " +
                    hero.StringId + ": " + ex);

                // إذا لم نتأكد، لا نغيّر الشخصية.
                return false;
            }
        }

        // الشخصيات المحمية تُحسب ضمن الموجودين، لكن لا ننقلها.
        private bool IsHallCleanupProtected(Hero hero)
        {
            if (hero == null ||
                string.IsNullOrEmpty(hero.StringId) ||
                BanditBountyBehavior.Current == null)
            {
                return true;
            }

            return hero == Hero.MainHero ||
                   hero.IsTraveling ||
                   hero.IsPrisoner ||
                   hero.PartyBelongedToAsPrisoner != null ||
                   hero.PartyBelongedTo != null ||
                   hero.CompanionOf != null ||
                   hero.IsClanLeader ||
                   hero.IsFactionLeader ||
                   hero.GovernorOf != null ||
                   hero.Issue != null ||
                   _hallUncertainIds.Contains(hero.StringId) ||
                   _hallTransferUncertain.Contains(hero.StringId) ||
                   IsProtectedByContract(hero) ||
                   BanditBountyBehavior.IsWantedLeader(hero);
        }

        private bool TryRemoveLeaderFromHallTown(Hero hero)
        {
            // لا ننفذ الحذف أثناء مشهد أو مواجهة اللاعب.
            if (!IsSafeProcessingTime() ||
                !IsTrackedHallLeader(hero) ||
                IsHallCleanupProtected(hero))
            {
                return false;
            }

            Settlement oldTown = hero.CurrentSettlement;
            string id = hero.StringId;

            if (oldTown == null ||
                !oldTown.IsTown ||
                oldTown.IsUnderSiege)
            {
                return false;
            }

            // إعادة الفحص قبل حذف الشخصية.
            if (!IsTrackedHallLeader(hero) ||
                IsHallCleanupProtected(hero) ||
                hero.CurrentSettlement != oldTown)
            {
                return false;
            }

            // نحفظ حالة غير مؤكدة قبل أكشن اللعبة.
            _hallTransferUncertain.Add(id);

            try
            {
                // false الأخيرة تعني عدم إجبار الموت إذا كان
                // نموذج اللعبة أو مود آخر يمنعه.
                KillCharacterAction.ApplyByRemove(
                    hero,
                    false,
                    false);

                if (!hero.IsDead)
                {
                    BanditLog.Log(
                        "[HallCleanup] Removal not confirmed: hero=" + id +
                        " town=" + oldTown.StringId);

                    // تبقى الحالة غير مؤكدة؛ لا نكرر الحذف تلقائياً.
                    return true;
                }

                _hallResidents.Remove(id);
                _knownLeaderIds.RemoveAll(value => value == id);
                _pendingEscapes.RemoveAll(value => value == id);
                RemoveFromPrisonQueue(id);

                if (BanditLeaderBehavior.Current != null)
                {
                    BanditLeaderBehavior.Current._banditLeaders.Remove(hero);
                }

                // لا نمسح الحماية إلا بعد تأكيد الموت وتنظيف التسجيلات.
                _hallTransferUncertain.Remove(id);

                BanditLog.Log(
                    "[HallCleanup] Leader removed: hero=" + id +
                    " town=" + oldTown.StringId);

                return true;
            }
            catch (Exception ex)
            {
                // قد يكون أكشن اللعبة غيّر الحالة جزئياً.
                // لا نحاول الحذف مرة ثانية تلقائياً.
                BanditLog.Log(
                    "[HallCleanup] Removal uncertain: hero=" + id +
                    " town=" + oldTown.StringId +
                    " exception=" + ex);

                return true;
            }
        }
        private bool MaintainLegacyHallPopulation()
        {
            if (Campaign.Current == null ||
                Clan.PlayerClan == null ||
                BanditLeaderBehavior.Current == null ||
                _hallResidents == null ||
                _hallTransferUncertain == null)
            {
                return false;
            }

            if (DateTime.UtcNow < _nextHallAuditUtc)
                return false;

            // عند انتهاء الفحص ننتظر قبل تكرار البحث.
            _nextHallAuditUtc = DateTime.UtcNow.AddSeconds(10);

            List<Hero> hallLeaders = Hero.AllAliveHeroes
                .Where(IsTrackedHallLeader)
                .OrderBy(h => h.StringId, StringComparer.Ordinal)
                .ToList();

            // أولاً: إخراج قادة BBP غير المحميين من مدن NPC.
            foreach (Hero hero in hallLeaders)
            {
                Settlement town = hero.CurrentSettlement;

                if (town == null ||
                    town.OwnerClan == null ||
                    town.OwnerClan == Clan.PlayerClan ||
                    IsHallCleanupProtected(hero))
                {
                    continue;
                }

                if (TryRemoveLeaderFromHallTown(hero))
                {
                    // يوجد عمل آخر محتمل؛ افحص مجدداً في الـTick القادم.
                    _nextHallAuditUtc = DateTime.MinValue;
                    return true;
                }
            }

            List<Hero> playerLeaders = hallLeaders
                .Where(
                    h => h.CurrentSettlement != null &&
                         h.CurrentSettlement.OwnerClan == Clan.PlayerClan)
                .ToList();

            var playerLeaderIds = new HashSet<string>(
                playerLeaders.Select(h => h.StringId));

            // الحالات غير المؤكدة أو التسجيلات التي لم نستطع
            // التحقق منها تحجز أماكن احتياطياً.
            var keepIds = new HashSet<string>(
                _hallTransferUncertain);

            foreach (string id in _hallResidents.Keys)
            {
                if (!playerLeaderIds.Contains(id))
                    keepIds.Add(id);
            }

            // لا نزيح قائداً محمياً حتى لو تجاوز العدد خمسة.
            foreach (Hero hero in playerLeaders)
            {
                if (IsHallCleanupProtected(hero))
                    keepIds.Add(hero.StringId);
            }

            // نحتفظ بالموجودين في سجل المجلس أولاً، ثم القدامى،
            // بترتيب ثابت حتى لا يتغير الاختيار كل Tick.
            foreach (Hero hero in playerLeaders
                .OrderBy(h => _hallResidents.ContainsKey(h.StringId) ? 0 : 1)
                .ThenBy(h => h.StringId, StringComparer.Ordinal))
            {
                if (keepIds.Contains(hero.StringId))
                    continue;

                if (keepIds.Count >= MaxHallResidents)
                    break;

                keepIds.Add(hero.StringId);
            }

            // سجّل القادة القدامى الذين تقرر إبقاؤهم، حتى يُحسبوا
            // ضمن الحد وتُحفظ هويتهم في السيف بعد الحفظ.
            foreach (Hero hero in playerLeaders)
            {
                if (!keepIds.Contains(hero.StringId) ||
                    _hallResidents.ContainsKey(hero.StringId) ||
                    IsHallCleanupProtected(hero))
                {
                    continue;
                }

                Settlement town = hero.CurrentSettlement;

                if (town == null ||
                    town.OwnerClan != Clan.PlayerClan ||
                    !IsTrackedHallLeader(hero))
                {
                    continue;
                }

                RegisterLeader(hero);
                BanditLeaderBehavior.Current._banditLeaders.Add(hero);
                _hallResidents[hero.StringId] = town.StringId;

                BanditLog.Log(
                    "[HallCleanup] Registered existing resident: hero=" +
                    hero.StringId + " town=" + town.StringId);

                _nextHallAuditUtc = DateTime.MinValue;
                return true;
            }
            // لا نحذف من مدن اللاعب إذا كان هناك تسجيل لا نعرف
            // هل ما زال يشغل مكاناً أم لا.
            if (_hallTransferUncertain.Count > 0 ||
                _hallUncertainIds.Count > 0 ||
                _hallResidents.Keys.Any(
                    id => !playerLeaderIds.Contains(id)))
            {
                return false;
            }
            // أخرج القادة الزائدين غير المحميين من مدن اللاعب.
            foreach (Hero hero in playerLeaders)
            {
                if (keepIds.Contains(hero.StringId) ||
                    IsHallCleanupProtected(hero))
                {
                    continue;
                }

                if (TryRemoveLeaderFromHallTown(hero))
                {
                    _nextHallAuditUtc = DateTime.MinValue;
                    return true;
                }
            }

            return false;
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
                // لا نعالج حالة نقل غير مؤكدة أو هدف عقد.
                if (IsProtectedFromAutomaticLeaderChanges(hero))
                    continue;

                // لا نجعل مطلوباً في BBP يوقف معالجة بقية الأسرى.
                if (BanditBountyBehavior.Current == null ||
                    BanditBountyBehavior.IsWantedLeader(hero))
                {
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

                // بعد يومين، نجرب المجلس أولاً.
                // إذا لم توجد مدينة أو كان الحد ممتلئاً، يستمر الـRecycle الطبيعي.
                if (daysHeld >= 2.0 &&
                    TryMovePrisonerToHall(hero))
                {
                    return;
                }

                TryRecycleLeader(hero);
                return;
            }
        }

        private void RemoveExpiredPrisoner(Hero hero)
        {
            if (!IsKnownLeader(hero) ||
                !hero.IsAlive ||
                !hero.IsPrisoner ||
                IsProtectedFromAutomaticLeaderChanges(hero) ||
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
                IsProtectedFromAutomaticLeaderChanges(hero) ||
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
            // نفحص الشروط قبل أن نطلب من اللعبة تحرير الأسير.
            if (!hero.IsPrisoner ||
                IsProtectedFromAutomaticLeaderChanges(hero) ||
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