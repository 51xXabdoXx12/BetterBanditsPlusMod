using BetterBandits;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

public class BanditBountyBehavior : CampaignBehaviorBase
{
    // party StringId -> has bounty
    private Dictionary<string, bool> _partyBounties = new Dictionary<string, bool>();
    private CampaignTime _nextBountyCheckTime = CampaignTime.Zero;
    private const float NearbyRangeMax = 80f;
    // Companion StringId -> gold needed to clear the bounty.
    private Dictionary<string, int> _recruitFineGold =
        new Dictionary<string, int>();

    // Companion StringId -> assigned bounty town StringId.
    private Dictionary<string, string> _recruitFineTown =
        new Dictionary<string, string>();
    private const int MinWantedTroops = 10;          // الحد الأدنى لحجم الباونتي (ثابت لكل الكلانات)
    private const int MaxWantedTroops = 9999;         // الحد الأقصى الأساسي (بدون تير)
    private const int ReferenceBanditTroops = 9999;  // عدد الجنود المرجعي لحساب الكثافة
    private const int MaxActiveBounties = 2;         // عدد الباونتي المطلوبة بنفس الوقت
    public static BanditBountyBehavior Current;

    // الحد الأقصى الفعلي = سقف ثابت × مضاعف كثافة الجنود على الخريطة (بدون أي اعتماد على التير)
    private static int GetMaxTroops()
    {
        return DynamicMaxWanted(BanditTroopTotal());
    }

    public static bool IsWantedParty(MobileParty party)
    {
        return Current != null && party != null && Current.IsWanted(party);
    }

    public override void RegisterEvents()
    {
        Current = this;
        CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnMapEventStartedSnapshot);
        CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
        CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, OnMobilePartyDestroyed);
        CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
    }

    private readonly HashSet<string> _wantedPrisonerIds = new HashSet<string>();

    // ===== نظام الأسر والبيع بالمدينة =====
    // الجائزة لا تُدفع أبداً فور المعركة: تُستلم من المدينة (أسير أو قتيل).
    // القوائم اللي تظهر فيها خيار البيع (town = المدن)
    private static readonly string[] SellMenus =
{
    "bb_bounty_office"
};

    // party StringId -> hero StringId (قائد الحزب المطلوب، محمي من التنظيف)
    private Dictionary<string, string> _wantedLeaderByParty = new Dictionary<string, string>();
    // hero StringId -> الذهب المستحق عند التسليم بالمدينة
    private Dictionary<string, int> _saleGold = new Dictionary<string, int>();
    // hero StringId -> ايديات القطع المكافأة (مفصولة بفاصلة)
    private Dictionary<string, string> _saleItems = new Dictionary<string, string>();
    // party StringId -> town StringId (المدينة اللي لازم يُسلَّم لها الأسير)
    private Dictionary<string, string> _bountyTownByParty = new Dictionary<string, string>();
    // hero StringId -> town StringId (تأكيد المدينة بعد الأسر)
    private Dictionary<string, string> _saleTownByHero = new Dictionary<string, string>();
    // hero StringId -> عدد جنود الحزب (لحساب العلاقة عند التسليم)
    private Dictionary<string, int> _saleRelief = new Dictionary<string, int>();
    // Party ID -> reward data waiting for the post-battle outcome.

    // غير محفوظة: أحزاب مطلوبة شاركت بمعركة اللاعب (القرار النهائي عند نهاية المعركة)
    private readonly Dictionary<MapEvent, HashSet<string>> _wantedInEvent = new Dictionary<MapEvent, HashSet<string>>();
    // Party IDs recovered from events that were in progress when saving.
    private readonly HashSet<string> _restoredWantedEventIds =
        new HashSet<string>();
    // غير محفوظة: أحزاب مطلوبة دُمّرت أثناء معركة للاعب، تُحسم بعد نهايتها
    private readonly HashSet<string> _deferredDestroyed = new HashSet<string>();
    // محمّل من الحفظ: party StringId -> settlement StringId (يُحوَّل لكائنات عند بدء الجلسة)
    private Dictionary<string, string> _loadedTrackedIds = new Dictionary<string, string>();

    // يستدعيه BanditLeaderBehavior: القائد المطلوب (حي أو أسير ينتظر البيع) لا يُقتل بالتنظيف
    public static bool IsWantedLeader(Hero h)
    {
        if (Current == null || h == null || h.StringId == null) return false;
        return Current._saleGold.ContainsKey(h.StringId)
               || Current._wantedLeaderByParty.ContainsValue(h.StringId);
    }

    public override void SyncData(IDataStore dataStore)
    {
        dataStore.SyncData("BetterBandits_Bounties", ref _partyBounties);
        dataStore.SyncData("BetterBandits_NextBountyCheck", ref _nextBountyCheckTime);
        dataStore.SyncData("BetterBandits_WantedLeaderByParty", ref _wantedLeaderByParty);
        dataStore.SyncData("BetterBandits_SaleGold", ref _saleGold);
        dataStore.SyncData("BetterBandits_SaleItems", ref _saleItems);
        dataStore.SyncData(
        "BetterBandits_RecruitFineGold",
        ref _recruitFineGold);

            dataStore.SyncData(
                "BetterBandits_RecruitFineTown",
                ref _recruitFineTown);

        if (_recruitFineGold == null)
            _recruitFineGold = new Dictionary<string, int>();

        if (_recruitFineTown == null)
            _recruitFineTown = new Dictionary<string, string>();
        if (_wantedLeaderByParty == null) _wantedLeaderByParty = new Dictionary<string, string>();
        if (_saleGold == null) _saleGold = new Dictionary<string, int>();
        if (_saleItems == null) _saleItems = new Dictionary<string, string>();
        dataStore.SyncData("BetterBandits_BountyTownByParty", ref _bountyTownByParty);
        dataStore.SyncData("BetterBandits_SaleTownByHero", ref _saleTownByHero);
        if (_bountyTownByParty == null) _bountyTownByParty = new Dictionary<string, string>();
        if (_saleTownByHero == null) _saleTownByHero = new Dictionary<string, string>();

        dataStore.SyncData("BetterBandits_SaleRelief", ref _saleRelief);
        if (_saleRelief == null) _saleRelief = new Dictionary<string, int>();

        // أقرب نقطة مراقَبة لكل حزب: تُحفظ حتى لا تبقى علامات يتيمة بعد التحميل
        var trackedIds = new Dictionary<string, string>();
        if (dataStore.IsSaving)
        {
            foreach (var kv in _bountyTrackedSettlements)
                if (kv.Value != null) trackedIds[kv.Key] = kv.Value.StringId;
        }
        dataStore.SyncData("BetterBandits_BountyTrackedIds", ref trackedIds);
        if (dataStore.IsLoading)
            _loadedTrackedIds = trackedIds ?? new Dictionary<string, string>();



        // Save deferred destroyed party IDs as a list.
        List<string> deferredIds = dataStore.IsSaving
            ? _deferredDestroyed.ToList()
            : new List<string>();

        dataStore.SyncData(
            "BetterBandits_DeferredDestroyedPartyIds",
            ref deferredIds);

        // Save party IDs from active event records, not MapEvent objects.
        List<string> eventPartyIds = new List<string>();

        if (dataStore.IsSaving)
        {
            var ids = new HashSet<string>(_restoredWantedEventIds);

            foreach (var partyIds in _wantedInEvent.Values)
            {
                foreach (string id in partyIds)
                {
                    if (!string.IsNullOrEmpty(id))
                        ids.Add(id);
                }
            }

            eventPartyIds = ids.ToList();
        }

        dataStore.SyncData(
            "BetterBandits_UnresolvedEventPartyIds",
            ref eventPartyIds);

        if (dataStore.IsLoading)
        {
            _deferredDestroyed.Clear();

            if (deferredIds != null)
            {
                foreach (string id in deferredIds)
                {
                    if (!string.IsNullOrEmpty(id))
                        _deferredDestroyed.Add(id);
                }
            }

            _restoredWantedEventIds.Clear();

            if (eventPartyIds != null)
            {
                foreach (string id in eventPartyIds)
                {
                    if (!string.IsNullOrEmpty(id))
                        _restoredWantedEventIds.Add(id);
                }
            }
        }
        dataStore.SyncData(
        "BetterBandits_OwnedBountyMarkerIds_v1",
        ref _ownedBountyMarkerIds);

            if (_ownedBountyMarkerIds == null)
                _ownedBountyMarkerIds = new List<string>();

            dataStore.SyncData(
        "BetterBandits_UncertainBountyDeliveries_v1",
        ref _uncertainBountyDeliveries);

            if (_uncertainBountyDeliveries == null)
                _uncertainBountyDeliveries = new List<string>();
    }

    private static Settlement FindNearestTown(MobileParty party)
    {
        Settlement nearest = null;
        float best = float.MaxValue;
        foreach (var s in Settlement.All)
        {
            if (s == null || !s.IsTown) continue;
            float d = s.Position.DistanceSquared(party.Position);
            if (d < best) { best = d; nearest = s; }
        }
        return nearest;
    }

    // ===================== إلغاء المطلوب =====================
    private enum BountyEnd { Destroyed, Escaped, Defeated, Unresolved }
    // يزيل كل بيانات المطلوب، وعلامتي القرية والمدينة، ويعرض إشعاراً بالسبب
    private void CancelBounty(string id, BountyEnd reason)
    {
        string leaderName = null;

        _deferredDestroyed.Remove(id);
        _restoredWantedEventIds.Remove(id);
        try
        {
            string hid;
            if (_wantedLeaderByParty.TryGetValue(id, out hid))
            {
                Hero h = Hero.AllAliveHeroes.FirstOrDefault(x => x != null && x.StringId == hid);
                if (h != null && h.Name != null) leaderName = h.Name.ToString();
            }
        }
        catch { }

        ReleaseMarkers(id);                 // قبل حذف _bountyTownByParty
        _bountyTownByParty.Remove(id);
        _dangerSnapshot.Remove(id);
        _partyBounties.Remove(id);
        _wantedLeaderByParty.Remove(id);

        string msg;
        switch (reason)
        {
            case BountyEnd.Escaped:
                msg = leaderName != null
                    ? BBText.S(
                        "bb_bounty_escaped_named",
                        "{LEADER} got away. The bounty is cancelled.",
                        ("LEADER", leaderName))
                    : BBText.S(
                        "bb_bounty_escaped",
                        "The wanted bandit leader got away. The bounty is cancelled.");
                break;

            case BountyEnd.Defeated:
                msg = leaderName != null
                    ? BBText.S(
                        "bb_bounty_defeated_named",
                        "{LEADER}'s band defeated you. The bounty is cancelled.",
                        ("LEADER", leaderName))
                    : BBText.S(
                        "bb_bounty_defeated",
                        "The wanted bandits defeated you. The bounty is cancelled.");
                break;

            case BountyEnd.Unresolved:
                msg = BBText.S(
                    "bb_bounty_unresolved",
                    "The bounty could not be resolved because its leader or delivery town was unavailable.");
                break;

            default:
                msg = leaderName != null
                    ? BBText.S(
                        "bb_bounty_destroyed_named",
                        "The wanted party of {LEADER} has been destroyed. The bounty is cancelled.",
                        ("LEADER", leaderName))
                    : BBText.S(
                        "bb_bounty_destroyed",
                        "A wanted bandit party has been destroyed. The bounty is cancelled.");
                break;
        }

        InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFF8800FF)));
        BanditLog.Log("[Bounty] cancelled (" + reason + "): " + id + (leaderName != null ? " (" + leaderName + ")" : ""));
    }

    private void OnMobilePartyDestroyed(
        MobileParty party,
        PartyBase destroyer)
    {
        if (party == null ||
            string.IsNullOrEmpty(party.StringId))
        {
            return;
        }

        string id = party.StringId;

        if (!_partyBounties.ContainsKey(id))
            return;

        bool playerInvolved =
            party.MapEvent?.IsPlayerMapEvent == true ||
            destroyer?.MapEvent?.IsPlayerMapEvent == true ||
            _wantedInEvent.Values.Any(set => set.Contains(id)) ||
            _restoredWantedEventIds.Contains(id);

        if (playerInvolved)
        {
            _deferredDestroyed.Add(id);
            return;
        }

        CancelBounty(id, BountyEnd.Destroyed);
    }

    // danger score = troop count weighted by average troop tier
    private static float GetDangerScore(MobileParty party)
    {
        try
        {
            var roster = party?.MemberRoster;
            if (roster == null || roster.TotalManCount <= 0) return 0f;

            int weightedTier = 0, total = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                var c = roster.GetCharacterAtIndex(i);
                int count = roster.GetElementNumber(i);
                if (c == null || count <= 0) continue;
                weightedTier += (int)c.Tier * count;
                total += count;
            }
            if (total <= 0) return 0f;

            float avgTier = (float)weightedTier / total;
            return total * avgTier;
        }
        catch { return 0f; }
    }

    private Dictionary<string, Settlement> _bountyTrackedSettlements = new Dictionary<string, Settlement>();

    // ---- علامات الخريطة: أقرب نقطة للحزب + مدينة التسليم ----
    private void TrackSettlement(Settlement settlement)
    {
        if (settlement == null ||
            string.IsNullOrEmpty(settlement.StringId) ||
            Campaign.Current == null)
        {
            return;
        }

        try
        {
            if (_ownedBountyMarkerIds == null)
                _ownedBountyMarkerIds = new List<string>();

            var tracker = Campaign.Current.VisualTrackerManager;
            string id = settlement.StringId;

            if (_ownedBountyMarkerIds.Contains(id))
            {
                // إذا أزيلت العلامة خارج النظام، أعد مرجعنا.
                if (!tracker.CheckTracked(settlement))
                    tracker.RegisterObject(settlement);

                return;
            }

            // نسجل مرجعنا حتى إن كانت هناك علامة لمهمة أخرى.
            tracker.RegisterObject(settlement);
            _ownedBountyMarkerIds.Add(id);
        }
        catch (Exception ex)
        {
            BanditLog.Log(
                "[Bounty] track failed: " + ex);
        }
    }
    private void ReleaseSettlementIfUnused(
    Settlement settlement,
    string exceptPartyId = null)
    {
        if (settlement == null ||
            string.IsNullOrEmpty(settlement.StringId) ||
            Campaign.Current == null ||
            _ownedBountyMarkerIds == null)
        {
            return;
        }

        try
        {
            string id = settlement.StringId;

            // مطلوب آخر أو مكافأة أو غرامة ما زالت تحتاج الموقع.
            if (IsSettlementNeeded(settlement, exceptPartyId))
                return;

            // لا نزيل علامة لم نسجلها نحن.
            if (!_ownedBountyMarkerIds.Contains(id))
                return;

            var tracker = Campaign.Current.VisualTrackerManager;

            if (tracker.CheckTracked(settlement))
                tracker.RemoveTrackedObject(settlement);

            _ownedBountyMarkerIds.Remove(id);
        }
        catch (Exception ex)
        {
            BanditLog.Log(
                "[Bounty] marker release failed: " + ex);
        }
    }

    private bool IsSettlementNeeded(Settlement s, string exceptPartyId)
    {
        if (s == null) return false;
        string sid = s.StringId;
        foreach (var kv in _bountyTrackedSettlements)
            if (kv.Key != exceptPartyId && kv.Value == s) return true;
        foreach (var kv in _bountyTownByParty)
            if (kv.Key != exceptPartyId && kv.Value == sid) return true;
        foreach (var v in _saleTownByHero.Values)
            if (v == sid) return true;
        foreach (var v in _recruitFineTown.Values)
            if (v == sid) return true;
        return false;
    }

    // يزيل علامتي الحزب (القريبة + المدينة) إلا إذا ما زالت مطلوبة لشيء آخر
    private void ReleaseMarkers(string partyId)
    {
        if (string.IsNullOrEmpty(partyId))
            return;

        try
        {
            Settlement near = null;
            Settlement town = null;

            _bountyTrackedSettlements.TryGetValue(
                partyId,
                out near);

            if (_bountyTownByParty.TryGetValue(
                    partyId,
                    out string townId))
            {
                town = TaleWorlds.ObjectSystem.MBObjectManager.Instance
                    .GetObject<Settlement>(townId);
            }

            _bountyTrackedSettlements.Remove(partyId);

            // قد تكون أقرب نقطة هي مدينة التسليم نفسها.
            foreach (Settlement settlement in
                     new[] { near, town }.Where(s => s != null).Distinct())
            {
                ReleaseSettlementIfUnused(
                    settlement,
                    partyId);
            }
        }
        catch (Exception ex)
        {
            BanditLog.Log(
                "[Bounty] release markers failed: " + ex);
        }
    }
    private void RestoreBountyMarkerOwnership()
    {
        try
        {
            var neededIds = new HashSet<string>();

            foreach (Settlement settlement in
                     _bountyTrackedSettlements.Values)
            {
                if (settlement != null &&
                    !string.IsNullOrEmpty(settlement.StringId))
                {
                    neededIds.Add(settlement.StringId);
                }
            }

            foreach (string id in _bountyTownByParty.Values)
                if (!string.IsNullOrEmpty(id))
                    neededIds.Add(id);

            foreach (string id in _saleTownByHero.Values)
                if (!string.IsNullOrEmpty(id))
                    neededIds.Add(id);

            foreach (string id in _recruitFineTown.Values)
                if (!string.IsNullOrEmpty(id))
                    neededIds.Add(id);

            foreach (string id in neededIds)
            {
                Settlement settlement =
                    TaleWorlds.ObjectSystem.MBObjectManager.Instance
                        .GetObject<Settlement>(id);

                if (settlement != null)
                    TrackSettlement(settlement);
            }

            // تنظيف المراجع التي حفظها النظام الجديد ولم تعد مطلوبة.
            foreach (string id in _ownedBountyMarkerIds.ToList())
            {
                if (neededIds.Contains(id))
                    continue;

                Settlement settlement =
                    TaleWorlds.ObjectSystem.MBObjectManager.Instance
                        .GetObject<Settlement>(id);

                if (settlement != null)
                    ReleaseSettlementIfUnused(settlement);
            }
        }
        catch (Exception ex)
        {
            BanditLog.Log(
                "[Bounty] marker restore failed: " + ex);
        }
    }
    // أقرب مدينة/قلعة/قرية لحزب الباندت (للنص "آخر مشاهدة قرب" والعلامة على الخريطة)
    private static Settlement FindNearestSettlement(MobileParty party)
    {
        try
        {
            Settlement nearest = null;
            float best = float.MaxValue;
            foreach (var s in Settlement.All)
            {
                if (s == null) continue;
                if (!s.IsTown && !s.IsCastle && !s.IsVillage) continue;
                float d = s.Position.DistanceSquared(party.Position);
                if (d < best) { best = d; nearest = s; }
            }
            return nearest;
        }
        catch { return null; }
    }

    // قوة الحزب (جنود × متوسط التير) لحظة المعركة، لأن الحزب يخسر جنوده أثناءها
    private readonly Dictionary<string, float> _dangerSnapshot = new Dictionary<string, float>();

    private const float RewardReferenceDanger = 2.0f;  // قوة تعطي مضاعف 1.0
    private const float RewardMinFactor = 0.6f;
    private const float RewardMaxFactor = 3.0f;

    // كلما زادت قوة الحزب زادت المكافأة (جذر تربيعي حتى ما تنفجر الأرقام)
    private static float RewardStrengthFactor(float danger)
    {
        if (danger <= 0f) return 1f;
        float f = (float)System.Math.Sqrt(danger / RewardReferenceDanger);
        return System.Math.Max(RewardMinFactor, System.Math.Min(RewardMaxFactor, f));
    }

    private void SnapshotDanger(MobileParty p)
    {
        if (p == null || p.StringId == null || !_partyBounties.ContainsKey(p.StringId)) return;
        float d = GetDangerScore(p);
        if (d > 0f) _dangerSnapshot[p.StringId] = d;
    }

    private void OnMapEventStartedSnapshot(MapEvent mapEvent, PartyBase attacker, PartyBase defender)
    {
        try
        {
            if (mapEvent == null) return;
            HashSet<string> wanted = null;
            foreach (var pb in mapEvent.InvolvedParties)
            {
                MobileParty mp = pb?.MobileParty;
                SnapshotDanger(mp);
                if (mp != null && mp.StringId != null && _partyBounties.ContainsKey(mp.StringId))
                {
                    if (wanted == null) wanted = new HashSet<string>();
                    wanted.Add(mp.StringId);
                }
            }
            if (wanted != null && mapEvent.IsPlayerMapEvent)
                _wantedInEvent[mapEvent] = wanted;
        }
        catch (System.Exception ex) { BanditLog.Log("[Bounty] snapshot failed: " + ex.Message); }
    }

    private static float GetStrengthBonusMultiplier(int banditCount, int playerCount)
    {
        if (playerCount <= 0 || banditCount <= playerCount) return 1f;
        float ratio = (float)banditCount / playerCount;
        int steps = (int)((ratio - 1f) / 0.5f);
        return System.Math.Min(1f + steps * 0.25f, 2.0f);
    }

    private static (int min, int max) GetBountyGoldRange()
    {
        switch (BetterBanditsSettings.Instance.GetDifficulty())
        {
            case BanditDifficulty.Easy: return (800, 1500);
            case BanditDifficulty.Medium: return (1300, 2800);
            case BanditDifficulty.Hard: return (2000, 4000);
            default: return (800, 1500);
        }
    }

    public static int RollBountyGold()
    {
        var (min, max) = GetBountyGoldRange();
        float tierScale = 1f + 0.15f;
        return (int)(MBRandom.RandomInt(min, max + 1) * tierScale);
    }

    private void OnDailyTick()
    {
        if (!BetterBanditsSettings.Instance?.EnableBountySystem ?? true)
            return;

        // كل حزب مطلوب يحمل وسم "[WANTED] " واحد فقط.
        foreach (var party in MobileParty.All)
        {
            if (party == null ||
                !party.IsBandit ||
                !party.IsActive)
            {
                continue;
            }

            if (!_partyBounties.ContainsKey(party.StringId))
                continue;

            SnapshotDanger(party);

            string original = party.Name != null
                ? party.Name.ToString()
                : "";

            string wantedTag =
                BBText.S("bb_wanted_tag", "[WANTED]") + " ";

            // لا نحذف وسوم المودات الأخرى مثل [ELITE].
            string wantedName = original.StartsWith(
                wantedTag,
                StringComparison.Ordinal)
                    ? original
                    : wantedTag + original;

            if (wantedName != original)
            {
                party.Party.SetCustomName(
                    new TextObject("{=!}" + wantedName));
            }
        }

        // فحص مطالبات المطلوبين الأسرى.
        foreach (string hid in _saleGold.Keys.ToList())
        {
            if (_uncertainBountyDeliveries.Contains(hid))
                continue;
            // مكافأة القائد المقتول لا تتطلب وجود أسير.
            if (hid.StartsWith("dead_"))
                continue;

            Hero hero = Hero.FindFirst(
                h => h != null && h.StringId == hid);

            if (hero == null)
            {
                // عدم العثور على القائد لا يثبت موته أو هربه.
                BanditLog.Log(
                    "[Bounty] sale leader not found; claim kept: " +
                    hid);

                continue;
            }

            if (hero.IsDead)
            {
                string deadKey = "dead_hero_" + hid;

                if (_saleGold.ContainsKey(deadKey))
                {
                    BanditLog.Log(
                        "[Bounty] dead claim key already exists: " +
                        deadKey);

                    continue;
                }

                // نقل المكافأة الموجودة إلى مطالبة قائد مقتول.
                _saleGold[deadKey] = _saleGold[hid];

                if (_saleItems.TryGetValue(hid, out string items))
                    _saleItems[deadKey] = items;

                if (_saleRelief.TryGetValue(hid, out int troops))
                    _saleRelief[deadKey] = troops;

                if (_saleTownByHero.TryGetValue(
                        hid,
                        out string townId))
                {
                    _saleTownByHero[deadKey] = townId;
                }

                _saleGold.Remove(hid);
                _saleItems.Remove(hid);
                _saleRelief.Remove(hid);
                _saleTownByHero.Remove(hid);

                // تبقى علامة مدينة التسليم لأن مطالبة القتيل ما زالت موجودة.
                BanditLog.Log(
                    "[Bounty] prisoner died; claim kept for delivery: " +
                    hid);

                InformationManager.DisplayMessage(
                    new InformationMessage(
                        BBText.S(
                            "bb_bounty_prisoner_died",
                            "The wanted bandit leader has died. You can still claim the bounty in the assigned town."),
                        Color.FromUint(0xFFD700FF)));

                continue;
            }

            if (!hero.IsAlive)
            {
                BanditLog.Log(
                    "[Bounty] sale leader state unresolved: " +
                    hid);

                continue;
            }

            bool heldByPlayer =
                hero.IsPrisoner &&
                hero.PartyBelongedToAsPrisoner == PartyBase.MainParty;

            if (heldByPlayer)
                continue;

            // القائد لم يعد أسيراً لدى اللاعب.
            _saleGold.Remove(hid);
            _saleItems.Remove(hid);
            _saleRelief.Remove(hid);

            if (_saleTownByHero.TryGetValue(
                    hid,
                    out string lostTownId))
            {
                _saleTownByHero.Remove(hid);

                Settlement lostTown =
                    TaleWorlds.ObjectSystem.MBObjectManager.Instance
                        .GetObject<Settlement>(lostTownId);

                // إزالة مرجع BBP فقط إن لم يعد هناك ما يحتاج الموقع.
                ReleaseSettlementIfUnused(lostTown);
            }

            BanditLog.Log(
                "[Bounty] prisoner no longer held by player; claim removed: " +
                hid);
        }

        // لم يحن وقت البحث عن مطلوب جديد.
        if (_nextBountyCheckTime.IsFuture)
            return;

        // حذف المطلوبين الذين لم تعد فرقهم موجودة.
        var alive = new HashSet<string>(
            MobileParty.All
                .Where(p => p != null && p.IsActive)
                .Select(p => p.StringId));

        foreach (string id in _partyBounties.Keys.ToList())
        {
            if (_restoredWantedEventIds.Contains(id))
                continue;

            if (alive.Contains(id))
                continue;

            if (_deferredDestroyed.Contains(id))
                continue;

            if (_wantedInEvent.Values.Any(set => set.Contains(id)))
                continue;

            ReleaseMarkers(id);

            _bountyTownByParty.Remove(id);
            _partyBounties.Remove(id);
            _wantedLeaderByParty.Remove(id);
        }

        if (_partyBounties.Count >= MaxActiveBounties)
            return;

        var mainParty = MobileParty.MainParty;

        if (mainParty == null)
            return;

        // لا نختار مطلوباً أثناء معركة أو مواجهة للاعب.
        if (mainParty.MapEvent != null ||
            TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.Current != null)
        {
            return;
        }

        var pool = new List<(MobileParty party, Hero hero)>();

        int nBandit = 0;
        int nNear = 0;
        int biggestNear = 0;

        var tracked = BanditLeaderBehavior.Current != null
            ? BanditLeaderBehavior.Current.GetTrackedLeaderParties()
            : new List<(MobileParty party, Hero hero)>();

        foreach (var entry in tracked)
        {
            MobileParty party = entry.party;

            if (party == null ||
                !party.IsActive ||
                party.CurrentSettlement != null ||
                party.MapEvent != null ||
                party.MapEventSide != null)
            {
                continue;
            }

            if (_partyBounties.ContainsKey(party.StringId))
                continue;

            // لا يختر الأساسي فرقة محجوزة لعقد الإضافة.
            try
            {
                var reservationCheck = IsPartyReservedByContract;

                if (reservationCheck != null &&
                    reservationCheck(party))
                {
                    continue;
                }
            }
            catch (Exception ex)
            {
                // عند تعذر التحقق لا نخاطر باختيار هذه الفرقة.
                BanditLog.Log(
                    "[Bounty] Contract reservation check failed: " + ex);

                continue;
            }

            nBandit++;

            if (mainParty.Position.Distance(party.Position) > NearbyRangeMax)
                continue;

            nNear++;

            int troops = party.MemberRoster.TotalManCount;

            if (troops > biggestNear)
                biggestNear = troops;

            pool.Add(entry);
        }

        MobileParty best = null;
        Hero face = null;

        if (pool.Count > 0)
        {
            var pick = pool[MBRandom.RandomInt(0, pool.Count)];

            best = pick.party;
            face = pick.hero;
        }

        BanditLog.Log(
            "[Wanted] scan: tracked=" + tracked.Count +
            " bandits=" + nBandit +
            " near=" + nNear +
            " biggestNear=" + biggestNear +
            " best=" + (best != null ? best.StringId : "none"));

        if (best == null ||
            face == null ||
            string.IsNullOrEmpty(best.StringId) ||
            string.IsNullOrEmpty(face.StringId))
                {
                    BanditLog.Log(
                        "[Wanted] selected party or leader is invalid.");

                    return;
                }

        string partyName = BBText.S(
            "bb_wanted_party_name",
            "{LEADER}'s",
            ("LEADER", face.Name != null
                ? face.Name.ToString()
                : "?"));

        string tagPrefix =
            BBText.S("bb_wanted_tag", "[WANTED]") + " ";

        if (best.Party != null)
        {
            // نحتفظ باسم الفرقة الحالي وما يحتويه من وسوم.
            string currentPartyName = best.Name != null
                ? best.Name.ToString()
                : partyName;

            if (!currentPartyName.StartsWith(
                tagPrefix,
                StringComparison.Ordinal))
            {
                best.Party.SetCustomName(
                    new TextObject(
                        "{=!}" + tagPrefix + currentPartyName));
            }
        }

        // وضع وسم المطلوب على اسم القائد.
        if (face != null && face.Name != null)
        {
            string fullName = face.Name.ToString();

            string firstName = face.FirstName != null
                ? face.FirstName.ToString()
                : fullName;

            if (!fullName.StartsWith(tagPrefix))
                fullName = tagPrefix + fullName;

            if (!firstName.StartsWith(tagPrefix))
                firstName = tagPrefix + firstName;

            face.SetName(
                new TextObject("{=!}" + fullName),
                new TextObject("{=!}" + firstName));

            BanditLog.Log(
                "[WantedDiag] tagged leader name: " +
                face.StringId);
        }

        _partyBounties[best.StringId] = true;

        Settlement targetTown = FindNearestTown(best);

        if (targetTown != null)
        {
            _bountyTownByParty[best.StringId] =
                targetTown.StringId;
        }

        _wantedLeaderByParty[best.StringId] =
            face.StringId;

        _nextBountyCheckTime =
            CampaignTime.DaysFromNow(
                MBRandom.RandomInt(1, 10));

        Settlement nearest = FindNearestSettlement(best);

        if (nearest != null)
        {
            TrackSettlement(nearest);

            _bountyTrackedSettlements[best.StringId] =
                nearest;
        }

        // مدينة التسليم تظهر منذ اختيار المطلوب.
        TrackSettlement(targetTown);

        string locText = null;

        if (nearest != null &&
            targetTown != null &&
            nearest != targetTown)
        {
            locText = BBText.S(
                "bb_party_location_both",
                "Last seen near {NEAR}. Hand over the bounty in {TOWN}.",
                ("NEAR", nearest.Name.ToString()),
                ("TOWN", targetTown.Name.ToString()));
        }
        else if (targetTown != null)
        {
            locText = BBText.S(
                "bb_party_location_town",
                "Last seen near {TOWN}. Hand over the bounty there.",
                ("TOWN", targetTown.Name.ToString()));
        }
        else if (nearest != null)
        {
            locText = BBText.S(
                "bb_party_location",
                "Last seen near {TOWN}",
                ("TOWN", nearest.Name.ToString()));
        }

        WantedPopupScreen.Show(
            BBText.S(
                "bb_party_title",
                "Bandit Party Wanted"),
            BBText.S(
                "bb_party_flavor",
                "{PARTY} has grown too dangerous to ignore and is now marked for bounty.",
                ("PARTY", partyName)),
            locText,
            face);
    }

    // مجموع جنود أحزاب الباندت النشطة على الخريطة (بدون القادة والبوس)
    private static int BanditTroopTotal()
    {
        int total = 0;
        foreach (var p in MobileParty.All)
        {
            if (p == null || !p.IsActive || !p.IsBandit || p.IsBanditBossParty) continue;
            total += p.MemberRoster.TotalManCount - p.MemberRoster.TotalHeroes;
        }
        return total;
    }

    // الحد الأقصى يتقلص كلما زاد عدد جنود الباندت على الخريطة
    private static int DynamicMaxWanted(int banditTroops)
    {
        float density = banditTroops <= 0 ? 1f
            : Math.Max(0.25f, Math.Min(1f, (float)ReferenceBanditTroops / banditTroops));
        return Math.Max(MinWantedTroops, (int)Math.Round(MaxWantedTroops * density));
    }

    // كل الأحزاب المطلوبة التي شاركت بالمعركة (المسجلة عند البداية + الموجودة على الجانبين الآن)
    private List<string> CollectWantedIds(MapEvent mapEvent)
    {
        var ids = new HashSet<string>();
        HashSet<string> recorded;
        if (_wantedInEvent.TryGetValue(mapEvent, out recorded))
            foreach (var id in recorded) ids.Add(id);

        foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
        {
            MapEventSide s = mapEvent.GetMapEventSide(side);
            if (s == null) continue;
            foreach (MapEventParty ep in s.Parties)
            {
                string pid = ep?.Party?.MobileParty?.StringId;
                if (pid != null && _partyBounties.ContainsKey(pid)) ids.Add(pid);
            }
        }
        ids.RemoveWhere(id => !_partyBounties.ContainsKey(id));
        return ids.ToList();
    }

    private void OnMapEventEnded(MapEvent mapEvent)
    {
        bool completed = false;

        try
        {
            OnMapEventEndedCore(mapEvent);
            completed = true;
        }
        catch (Exception ex)
        {
            BanditLog.Log("[Bounty] OnMapEventEnded failed: " + ex);
        }
        finally
        {
            try
            {
                if (completed && mapEvent != null)
                    _wantedInEvent.Remove(mapEvent);

                // Remove IDs that have already been resolved or cancelled.
                foreach (string id in _deferredDestroyed.ToList())
                {
                    if (!_partyBounties.ContainsKey(id))
                        _deferredDestroyed.Remove(id);
                }
            }
            catch (Exception ex)
            {
                BanditLog.Log("[Bounty] post-event cleanup failed: " + ex);
            }
        }
    }
    private void OnMapEventEndedCore(MapEvent mapEvent)
    {
        if (mapEvent == null) return;
        if (!BetterBanditsSettings.Instance?.EnableBountySystem ?? true) return;

        BattleSideEnum playerSide = mapEvent.PlayerSide;
        if (playerSide == BattleSideEnum.None) return;

        BattleSideEnum winnerSide = mapEvent.WinningSide;

        // The player did not win: cancel the bounties from this battle.
        if (winnerSide != playerSide)
        {
            foreach (string id in CollectWantedIds(mapEvent))
            {
                CancelBounty(
                    id,
                    winnerSide == BattleSideEnum.None
                        ? BountyEnd.Escaped
                        : BountyEnd.Defeated);
            }

            return;
        }

        BattleSideEnum loserSide =
            winnerSide == BattleSideEnum.Attacker
                ? BattleSideEnum.Defender
                : BattleSideEnum.Attacker;

        MapEventSide winningSide = mapEvent.GetMapEventSide(winnerSide);
        MapEventSide losingSide = mapEvent.GetMapEventSide(loserSide);

        if (winningSide == null || losingSide == null)
            return;

        int playerStartCount = 0;

        foreach (MapEventParty wp in winningSide.Parties)
            playerStartCount += wp.HealthyManCountAtStart;

        var capturedNames = new List<string>();
        var processed = new HashSet<string>();

        foreach (MapEventParty ep in losingSide.Parties)
        {
            MobileParty party = ep?.Party?.MobileParty;

            if (party == null || !party.IsBandit)
                continue;

            string pid = party.StringId;

            if (string.IsNullOrEmpty(pid) ||
                !_partyBounties.ContainsKey(pid))
            {
                continue;
            }

            processed.Add(pid);

            if (!_wantedLeaderByParty.TryGetValue(pid, out string heroId) ||
                string.IsNullOrEmpty(heroId))
            {
                BanditLog.Log("[Bounty] leader ID missing: " + pid);
                CancelBounty(pid, BountyEnd.Unresolved);
                continue;
            }

            Hero leader = Hero.FindFirst(
                h => h != null && h.StringId == heroId);

            if (leader == null)
            {
                // A missing hero is not proof of death or escape.
                BanditLog.Log("[Bounty] leader not found: " + heroId);
                CancelBounty(pid, BountyEnd.Unresolved);
                continue;
            }

            bool capturedByPlayer =
                leader.IsPrisoner &&
                leader.PartyBelongedToAsPrisoner == PartyBase.MainParty;

            bool isDead = leader.IsDead;

            if (!capturedByPlayer && !isDead)
            {
                if (!leader.IsAlive)
                {
                    BanditLog.Log("[Bounty] leader state unresolved: " + heroId);
                    CancelBounty(pid, BountyEnd.Unresolved);
                    continue;
                }

                // Alive but not the player's prisoner.
                BanditLog.Log("[Bounty] leader escaped or was captured by another party: " + heroId);
                CancelBounty(pid, BountyEnd.Escaped);
                continue;
            }

            if (!_bountyTownByParty.TryGetValue(pid, out string townId) ||
                string.IsNullOrEmpty(townId))
            {
                BanditLog.Log("[Bounty] delivery town ID missing: " + pid);
                CancelBounty(pid, BountyEnd.Unresolved);
                continue;
            }

            Settlement town =
                TaleWorlds.ObjectSystem.MBObjectManager.Instance
                    .GetObject<Settlement>(townId);

            if (town == null || !town.IsTown)
            {
                BanditLog.Log("[Bounty] delivery town not found: " + townId);
                CancelBounty(pid, BountyEnd.Unresolved);
                continue;
            }

            string claimKey = capturedByPlayer ? heroId : "dead_" + pid;

            // Do not overwrite an existing delivery claim.
            if (_saleGold.ContainsKey(claimKey))
            {
                BanditLog.Log("[Bounty] claim already exists: " + claimKey);

                _wantedLeaderByParty.Remove(pid);
                _partyBounties.Remove(pid);
                _dangerSnapshot.Remove(pid);
                _deferredDestroyed.Remove(pid);
                _restoredWantedEventIds.Remove(pid);

                ReleaseMarkers(pid);
                _bountyTownByParty.Remove(pid);
                continue;
            }

            float multiplier = GetStrengthBonusMultiplier(
                ep.HealthyManCountAtStart,
                playerStartCount);

            float danger = _dangerSnapshot.TryGetValue(pid, out float snap)
                ? snap
                : System.Math.Max(
                    GetDangerScore(party),
                    ep.HealthyManCountAtStart * 3f);

            float strengthFactor = RewardStrengthFactor(danger);

            int reward = (int)(
                RollBountyGold() * multiplier * strengthFactor);

            var rolledItems = new List<ItemObject>();

            if (MBRandom.RandomFloat <= GetBountyItemChance())
            {
                ItemObject item = BanditPlunder.RollBountyGearItem(party);
                if (item != null)
                    rolledItems.Add(item);
            }

            _saleGold[claimKey] = reward;
            _saleItems[claimKey] =
                string.Join(",", rolledItems.Select(i => i.StringId));
            _saleRelief[claimKey] = ep.HealthyManCountAtStart;
            _saleTownByHero[claimKey] = townId;

            TrackSettlement(town);

            // The delivery claim now exists; remove the active party bounty.
            _wantedLeaderByParty.Remove(pid);
            _partyBounties.Remove(pid);
            _dangerSnapshot.Remove(pid);
            _deferredDestroyed.Remove(pid);
            _restoredWantedEventIds.Remove(pid);

            // The sale-town entry keeps the delivery marker needed.
            ReleaseMarkers(pid);
            _bountyTownByParty.Remove(pid);

            BanditLog.Log(
                "[Bounty] resolved " + pid +
                ": " + (capturedByPlayer ? "captured" : "dead") +
                ", reward=" + reward +
                ", delivery town=" + townId);

            if (capturedByPlayer)
            {
                capturedNames.Add(
                    leader.Name != null
                        ? leader.Name.ToString()
                        : BBText.S("bb_bounty_leader_fallback", "The bandit leader"));
            }
            else
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    BBText.S(
                        "bb_bounty_dead_claim_town",
                        "The wanted bandit leader is dead. Claim the bounty in {TOWN}.",
                        ("TOWN", town.Name.ToString())),
                    Color.FromUint(0xFFD700FF)));
            }
        }

        // Wanted parties recorded at the start but not processed as losers.
        if (_wantedInEvent.TryGetValue(mapEvent, out HashSet<string> recorded))
        {
            foreach (string id in recorded.ToList())
            {
                if (processed.Contains(id) || !_partyBounties.ContainsKey(id))
                    continue;

                CancelBounty(id, BountyEnd.Escaped);
            }
        }

        if (capturedNames.Count > 0)
        {
            CapturedPopupScreen.Show(
                BBText.S("bb_captured_title", "Bandit Leader Captured"),
                BBText.S(
                    "bb_captured_flavor",
                    "{HERO} is now your prisoner. Hand him over in the assigned town to claim the bounty.",
                    ("HERO", string.Join(", ", capturedNames))),
                null);
        }
    }



    private static string ApplyRelief(Settlement settlement, int troops)
    {
        try
        {
            if (settlement == null || troops <= 0) return null;

            int gain = troops < 20 ? 1 : (troops < 50 ? 2 : 3);

            // أعيان المدينة (أو القرية إن كانت هي المرجع)
            int changed = ApplyRelationToNotables(settlement, gain);

            // القرى التابعة للمدينة: +1 فقط
            int villagesChanged = 0;
            if (settlement.IsTown)
            {
                foreach (var v in settlement.BoundVillages.ToList())
                {
                    if (v == null || v.Settlement == null) continue;
                    villagesChanged += ApplyRelationToNotables(v.Settlement, 1);
                }
            }

            if (changed == 0 && villagesChanged == 0) return null;

            BanditLog.Log("[Relief] +" + gain + " with " + changed + " notables of " + settlement.StringId
                + ", +1 with " + villagesChanged + " notables of bound villages");

            string line = BBText.S("bb_msg_relief",
                "The people of {TOWN} are grateful that you stopped a wanted bandit (+{GAIN} relation).",
                ("TOWN", settlement.Name.ToString()), ("GAIN", gain.ToString()));

            if (villagesChanged > 0)
                line += " " + BBText.S("bb_msg_relief_villages",
                    "The villages bound to it are grateful too (+1 relation).");

            return line;
        }
        catch (System.Exception ex)
        {
            BanditLog.Log("[Relief] failed: " + ex.Message);
        }
        return null;
    }

    // يغيّر علاقة اللاعب مع أعيان المكان ويرجع عدد من ارتفعت علاقته فعلاً
    private static int ApplyRelationToNotables(Settlement s, int gain)
    {
        int changed = 0;
        if (s == null) return 0;

        foreach (Hero notable in s.Notables.ToList())
        {
            if (notable == null || !notable.IsAlive) continue;

            int before = Hero.MainHero.GetRelation(notable);
            if (before >= 100) continue;

            ChangeRelationAction.ApplyPlayerRelation(notable, gain, false, false);
            int after = Hero.MainHero.GetRelation(notable);

            if (after == before)
            {
                // الأكشن لم يغيّر شيئاً: نكتب القيمة مباشرة
                notable.SetPersonalRelation(Hero.MainHero, System.Math.Min(100, before + gain));
                after = Hero.MainHero.GetRelation(notable);
            }

            BanditLog.Log("[Relief] " + notable.Name + " (" + s.StringId + "): " + before + " -> " + after);
            if (after > before) changed++;
        }
        return changed;
    }

    // حالة قائد الحزب المطلوب بعد المعركة (بدون أي أسر إجباري)
    private enum LeaderOutcome { Captured, Dead, Escaped }

    private LeaderOutcome GetLeaderOutcome(string partyId, out Hero hero)
    {
        hero = null;
        try
        {
            string heroId;
            if (!_wantedLeaderByParty.TryGetValue(partyId, out heroId))
                return LeaderOutcome.Dead;

            hero = Hero.AllAliveHeroes.FirstOrDefault(h => h != null && h.StringId == heroId);
            if (hero == null || !hero.IsAlive)
                return LeaderOutcome.Dead;            // مات: الجائزة تندفع مباشرة

            if (hero.IsPrisoner && hero.PartyBelongedToAsPrisoner == PartyBase.MainParty)
                return LeaderOutcome.Captured;        // أسرته بنفسك

            return LeaderOutcome.Escaped;             // حي وليس أسيرك: هرب (أو أسره غيرك)
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Bounty] outcome check failed: " + e);
            return LeaderOutcome.Dead;
        }
    }

    // أول أسير مطلوب عند اللاعب له جائزة مستحقة
    private Hero FindSellablePrisoner()
    {
        Settlement here = Settlement.CurrentSettlement;
        if (here == null) return null;

        var roster = MobileParty.MainParty != null ? MobileParty.MainParty.PrisonRoster : null;
        if (roster == null) return null;

        foreach (var el in roster.GetTroopRoster())
        {
            Hero h = el.Character != null ? el.Character.HeroObject : null;
            if (h == null || h.StringId == null) continue;
            if (_uncertainBountyDeliveries.Contains(h.StringId))
                continue;
            if (!_saleGold.ContainsKey(h.StringId)) continue;
            if (_saleTownByHero.TryGetValue(h.StringId, out string tid) && tid == here.StringId)
                return h;
        }
        return null;
    }

    private void OnSessionLaunched(CampaignGameStarter starter)
    {
        // استرجاع علامات أقرب النقاط من الحفظ
        try
        {
            if (_loadedTrackedIds != null)
            {
                foreach (var kv in _loadedTrackedIds)
                {
                    var st = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<Settlement>(kv.Value);
                    if (st != null && !_bountyTrackedSettlements.ContainsKey(kv.Key))
                        _bountyTrackedSettlements[kv.Key] = st;
                }
                _loadedTrackedIds.Clear();
            }
        }
        catch (System.Exception ex) { BanditLog.Log("[Bounty] restore tracked failed: " + ex.Message); }
        RestoreBountyMarkerOwnership();
        starter.AddGameMenu(
        "bb_bounty_office",
        "{=bb_bounty_office_description}The local authorities handle wanted bandit bounties here.",
        args => { });

        starter.AddGameMenuOption(
            "town_backstreet",
            "bb_open_bounty_office",
            "{=bb_open_bounty_office}Visit the bounty office",
            args =>
            {
                Settlement here = Settlement.CurrentSettlement;

                if (here == null || !here.IsTown)
                    return false;

                args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                return true;
            },
            args => GameMenu.SwitchToMenu("bb_bounty_office"),
            false,
            4);

        starter.AddGameMenuOption(
            "bb_bounty_office",
            "bb_leave_bounty_office",
            "{=bb_leave_bounty_office}Return to the tavern district",
            args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                return true;
            },
            args => GameMenu.SwitchToMenu("town_backstreet"),
            true);
        foreach (string menuId in SellMenus)
        {
            string id = menuId;
            starter.AddGameMenuOption(id, "bb_sell_wanted",
                "{=bb_sell_wanted}Hand over {BB_HERO} for the bounty ({BB_GOLD}{GOLD_ICON})",
                args =>
                {
                    if (!(BetterBanditsSettings.Instance?.EnableBountySystem ?? false)) return false;
                    Hero h = FindSellablePrisoner();
                    if (h == null) return false;
                    args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                    MBTextManager.SetTextVariable("BB_HERO", h.Name != null ? h.Name.ToString() : "?");
                    MBTextManager.SetTextVariable("BB_GOLD", _saleGold[h.StringId]);
                    return true;
                },
                args =>
                {
                    SellWantedPrisoner(FindSellablePrisoner());
                    GameMenu.SwitchToMenu(id);
                },
                false, 3);

            starter.AddGameMenuOption(id, "bb_claim_dead",
                "{=bb_claim_dead_text}Claim the bounty for the slain bandit leader ({BB_GOLD}{GOLD_ICON})",
                args =>
                {
                    if (!(BetterBanditsSettings.Instance?.EnableBountySystem ?? false)) return false;
                    string key = FindClaimableDeadKey();
                    if (key == null) return false;
                    args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                    MBTextManager.SetTextVariable("BB_GOLD", _saleGold[key]);
                    return true;
                },
                args =>
                {
                    ClaimDeadBounty(FindClaimableDeadKey());
                    GameMenu.SwitchToMenu(id);
                },
                false, 4);
            starter.AddGameMenuOption(
    id,
    "bb_pay_recruit_fine",
    "{=bb_pay_recruit_fine}Pay {BB_GOLD}{GOLD_ICON} to clear {BB_HERO}'s bounty",
    args =>
    {
        string heroId = FindRecruitFineHere();

        if (heroId == null)
            return false;

        Hero companion = Hero.FindFirst(
            h => h != null && h.StringId == heroId);

        if (companion == null)
            return false;

        args.optionLeaveType = GameMenuOption.LeaveType.Trade;

        MBTextManager.SetTextVariable(
            "BB_HERO",
            companion.Name != null
                ? companion.Name.ToString()
                : "Companion");

        MBTextManager.SetTextVariable(
            "BB_GOLD",
            _recruitFineGold[heroId]);

        return true;
    },
    args =>
    {
        string heroId = FindRecruitFineHere();
        PayRecruitFine(heroId);

        GameMenu.SwitchToMenu(id);
    },
    false,
    5);
        }
    }
    // تضع الإضافة هنا فحص الفرق المحجوزة للعقود.
    // يبقى null إذا كانت الإضافة غير محملة.
    public static Func<MobileParty, bool>
        IsPartyReservedByContract;
    private string FindClaimableDeadKey()
    {
        Settlement here = Settlement.CurrentSettlement;
        if (here == null) return null;

        foreach (var key in _saleGold.Keys)
        {
            if (!key.StartsWith("dead_")) continue;
            if (_uncertainBountyDeliveries.Contains(key))
                continue;
            string tid;
            if (_saleTownByHero.TryGetValue(key, out tid) && tid == here.StringId) return key;
        }
        return null;
    }
    // المواقع التي يملك BBP مرجع تتبع خاصاً بها.
    private List<string> _ownedBountyMarkerIds =
        new List<string>();
    private void ClaimDeadBounty(string key)
    {
        if (string.IsNullOrEmpty(key))
            return;

        if (_uncertainBountyDeliveries == null)
            _uncertainBountyDeliveries = new List<string>();

        // لا نكرر دفعاً قد يكون نُفذ جزئياً.
        if (_uncertainBountyDeliveries.Contains(key))
            return;

        Settlement here = Settlement.CurrentSettlement;

        if (here == null ||
            !here.IsTown ||
            Hero.MainHero == null ||
            MobileParty.MainParty == null ||
            MobileParty.MainParty.ItemRoster == null ||
            Game.Current == null ||
            Game.Current.ObjectManager == null)
        {
            return;
        }

        if (!_saleGold.TryGetValue(key, out int gold) ||
            gold < 0)
        {
            return;
        }

        if (!_saleTownByHero.TryGetValue(
                key,
                out string townId) ||
            townId != here.StringId)
        {
            return;
        }

        int reliefTroops;
        _saleRelief.TryGetValue(key, out reliefTroops);

        var items = new List<ItemObject>();

        try
        {
            if (_saleItems.TryGetValue(key, out string csv) &&
                !string.IsNullOrEmpty(csv))
            {
                foreach (string rawId in csv.Split(','))
                {
                    string itemId = rawId.Trim();

                    if (string.IsNullOrEmpty(itemId))
                        continue;

                    ItemObject item =
                        Game.Current.ObjectManager
                            .GetObject<ItemObject>(itemId);

                    if (item == null)
                    {
                        // لا نحذف المطالبة إذا تعذر العثور على القطعة.
                        throw new InvalidOperationException(
                            "Bounty reward item not found: " + itemId);
                    }

                    if (BanditPlunder.IsLootableItem(item))
                        items.Add(item);
                }
            }
        }
        catch (Exception ex)
        {
            BanditLog.Log(
                "[Bounty] Dead reward preparation failed: " + ex);

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                        "bb_dead_bounty_prepare_failed",
                        "The bounty reward could not be prepared. The claim was kept."),
                    Color.FromUint(0xFF8800FF)));

            return;
        }

        // بعد هذه النقطة قد يكون جزء من المكافأة قد دُفع.
        _uncertainBountyDeliveries.Add(key);

        try
        {
            if (gold > 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(
                    null,
                    Hero.MainHero,
                    gold,
                    false);
            }

            foreach (ItemObject item in items)
            {
                MobileParty.MainParty.ItemRoster.AddToCounts(
                    item,
                    1);
            }

            // لا تُحذف المطالبة إلا بعد اكتمال استدعاءات الدفع.
            _saleGold.Remove(key);
            _saleItems.Remove(key);
            _saleRelief.Remove(key);
            _saleTownByHero.Remove(key);

            _uncertainBountyDeliveries.Remove(key);
        }
        catch (Exception ex)
        {
            // قد يكون الذهب أو بعض القطع قد دُفع بالفعل.
            // لذلك لا نعيد العملية تلقائياً.
            BanditLog.Log(
                "[Bounty] Dead bounty payment uncertain for " +
                key + ": " + ex);

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                        "bb_dead_bounty_payment_uncertain",
                        "The bounty payment could not be confirmed. Do not retry; check the mod log."),
                    Color.FromUint(0xFF8800FF)));

            return;
        }

        // إذا فشل التنظيف، لا نعتبر الدفع نفسه فاشلاً.
        try
        {
            ReleaseSettlementIfUnused(here);

            string reliefLine = ApplyRelief(here, reliefTroops);

            if (reliefLine != null)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage(
                        reliefLine,
                        Color.FromUint(0xFF66CC66)));
            }
        }
        catch (Exception ex)
        {
            BanditLog.Log(
                "[Bounty] Dead bounty post-payment cleanup failed: " +
                ex);
        }

        InformationManager.DisplayMessage(
            new InformationMessage(
                BBText.S(
                    "bb_dead_bounty_paid",
                    "The bounty for the slain bandit leader has been paid."),
                Color.FromUint(0xFF66CC66)));
    }
    private void SellWantedPrisoner(Hero hero)
    {
        if (hero == null ||
            string.IsNullOrEmpty(hero.StringId) ||
            hero.CharacterObject == null)
        {
            return;
        }

        string heroId = hero.StringId;

        if (_uncertainBountyDeliveries == null)
            _uncertainBountyDeliveries = new List<string>();

        // لا نكرر عملية غير مؤكدة.
        if (_uncertainBountyDeliveries.Contains(heroId))
            return;

        Settlement town = Settlement.CurrentSettlement;
        PartyBase source = PartyBase.MainParty;

        if (town == null ||
            !town.IsTown ||
            town.Party == null ||
            source == null ||
            source.PrisonRoster == null ||
            town.Party.PrisonRoster == null ||
            MobileParty.MainParty == null ||
            MobileParty.MainParty.ItemRoster == null ||
            Hero.MainHero == null)
        {
            return;
        }

        if (!_saleGold.TryGetValue(heroId, out int gold) ||
            gold < 0 ||
            !_saleTownByHero.TryGetValue(
                heroId,
                out string assignedTownId) ||
            assignedTownId != town.StringId)
        {
            return;
        }

        if (!hero.IsAlive ||
            !hero.IsPrisoner ||
            hero.PartyBelongedToAsPrisoner != source ||
            !source.PrisonRoster.Contains(hero.CharacterObject) ||
            town.Party.PrisonRoster.Contains(hero.CharacterObject))
        {
            return;
        }

        int reliefTroops;
        _saleRelief.TryGetValue(heroId, out reliefTroops);

        // نحضّر القطع قبل نقل الأسير.
        var items = new List<ItemObject>();

        if (_saleItems.TryGetValue(heroId, out string csv) &&
            !string.IsNullOrEmpty(csv))
        {
            foreach (string itemId in csv.Split(','))
            {
                ItemObject item =
                    Game.Current.ObjectManager.GetObject<ItemObject>(itemId);

                if (item != null &&
                    BanditPlunder.IsLootableItem(item))
                {
                    items.Add(item);
                }
            }
        }

        // تُسجل قبل النقل والدفع لمنع إعادة المحاولة تلقائياً
        // إذا حدث استثناء بعد تنفيذ جزء من العملية.
        _uncertainBountyDeliveries.Add(heroId);

        try
        {
            TransferPrisonerAction.Apply(
                hero.CharacterObject,
                source,
                town.Party);

            bool transferConfirmed =
                hero.IsAlive &&
                hero.IsPrisoner &&
                hero.PartyBelongedToAsPrisoner == town.Party &&
                town.Party.PrisonRoster.Contains(hero.CharacterObject) &&
                !source.PrisonRoster.Contains(hero.CharacterObject);

            if (!transferConfirmed)
            {
                BanditLog.Log(
                    "[Bounty] Delivery not confirmed for " +
                    heroId + " in " + town.StringId);

                InformationManager.DisplayMessage(
                    new InformationMessage(
                        BBText.S(
                            "bb_bounty_delivery_uncertain",
                            "The bounty handover could not be confirmed. Do not retry; check the mod log."),
                        Color.FromUint(0xFF8800FF)));

                return;
            }
            // إزالة الوسم بعد التأكد من نجاح النقل إلى سجن المدينة.
            // لا نسمح لخطأ تغيير الاسم بإيقاف دفع المكافأة.
            try
            {
                RemoveWantedTag(hero);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Bounty] Failed to remove wanted tag for " +
                    heroId + ": " + ex);
            }
            // الدفع يبدأ فقط بعد تأكيد وجود القائد حياً في سجن المدينة.
            if (gold > 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(
                    null,
                    Hero.MainHero,
                    gold,
                    false);
            }

            foreach (ItemObject item in items)
                MobileParty.MainParty.ItemRoster.AddToCounts(item, 1);

            // تُزال المطالبة بعد اكتمال النقل والدفع.
            _saleGold.Remove(heroId);
            _saleItems.Remove(heroId);
            _saleRelief.Remove(heroId);
            _saleTownByHero.Remove(heroId);

            _uncertainBountyDeliveries.Remove(heroId);

            ReleaseSettlementIfUnused(town);

            string reliefLine = ApplyRelief(town, reliefTroops);

            if (reliefLine != null)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage(
                        reliefLine,
                        Color.FromUint(0xFF66CC66)));
            }

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                        "bb_bounty_delivered_alive",
                        "The wanted leader was delivered alive to {TOWN}. Bounty paid: {GOLD} denars.",
                        ("TOWN", town.Name.ToString()),
                        ("GOLD", gold.ToString())),
                    Color.FromUint(0xFF66CC66)));

            BanditLog.Log(
                "[Bounty] Delivered alive: " +
                heroId +
                ", town=" + town.StringId +
                ", gold=" + gold);
        }
        catch (Exception ex)
        {
            // قد يكون النقل أو جزء من الدفع قد تم بالفعل.
            // تبقى العملية معلّقة ولا تُعاد تلقائياً.
            BanditLog.Log(
                "[Bounty] Delivery uncertain for " +
                heroId + ": " + ex);

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                        "bb_bounty_delivery_uncertain",
                        "The bounty handover could not be confirmed. Do not retry; check the mod log."),
                    Color.FromUint(0xFF8800FF)));
        }
    }
    public bool IsWanted(MobileParty party)
    {
        return party != null && party.StringId != null && _partyBounties.ContainsKey(party.StringId);
    }
    public bool TryGetRecruitBounty(
        Hero leader,
        out int gold,
        out string townId)
    {
        gold = 0;
        townId = null;

        if (leader == null ||
            string.IsNullOrEmpty(leader.StringId))
        {
            return false;
        }

        string id = leader.StringId;

        if (!_saleGold.TryGetValue(id, out int amount) ||
            amount < 0)
        {
            return false;
        }

        if (!_saleTownByHero.TryGetValue(id, out string assignedTown) ||
            string.IsNullOrEmpty(assignedTown))
        {
            return false;
        }

        Settlement town =
            TaleWorlds.ObjectSystem.MBObjectManager.Instance
                .GetObject<Settlement>(assignedTown);

        if (town == null || !town.IsTown)
            return false;

        gold = amount;
        townId = assignedTown;
        return true;
    }

    public bool TryMoveClaimToRecruitFine(
        Hero original,
        Hero companion)
    {
        if (original == null ||
            companion == null ||
            string.IsNullOrEmpty(companion.StringId))
        {
            return false;
        }

        if (!TryGetRecruitBounty(
                original,
                out int gold,
                out string townId))
        {
            return false;
        }

        string newId = companion.StringId;

        if (_recruitFineGold.ContainsKey(newId) ||
            _recruitFineTown.ContainsKey(newId))
        {
            return false;
        }

        // The old sale gold is removed before the original is deleted,
        // so the daily bounty check cannot turn it into a death claim.
        _recruitFineGold[newId] = gold;
        _recruitFineTown[newId] = townId;
        _saleGold.Remove(original.StringId);

        return true;
    }

    public void RollBackRecruitFine(
        Hero original,
        Hero companion)
    {
        if (original == null ||
            companion == null ||
            string.IsNullOrEmpty(original.StringId) ||
            string.IsNullOrEmpty(companion.StringId))
        {
            return;
        }

        string newId = companion.StringId;

        if (_recruitFineGold.TryGetValue(newId, out int gold))
        {
            // Do not overwrite an existing claim.
            if (!_saleGold.ContainsKey(original.StringId))
                _saleGold[original.StringId] = gold;
        }

        _recruitFineGold.Remove(newId);
        _recruitFineTown.Remove(newId);
    }

    public void CompleteRecruitFine(Hero original)
    {
        if (original == null ||
            string.IsNullOrEmpty(original.StringId))
        {
            return;
        }

        string id = original.StringId;

        // No bounty items, relief, or gold are awarded for recruitment.
        _saleGold.Remove(id);
        _saleItems.Remove(id);
        _saleRelief.Remove(id);
        _saleTownByHero.Remove(id);
    }

    public void CancelClaimAfterRelease(Hero leader)
    {
        if (leader == null ||
            string.IsNullOrEmpty(leader.StringId))
        {
            return;
        }

        string id = leader.StringId;

        _saleGold.Remove(id);
        _saleItems.Remove(id);
        _saleRelief.Remove(id);

        string townId;
        _saleTownByHero.TryGetValue(id, out townId);
        _saleTownByHero.Remove(id);

        if (!string.IsNullOrEmpty(townId))
        {
            Settlement town =
                TaleWorlds.ObjectSystem.MBObjectManager.Instance
                    .GetObject<Settlement>(townId);

            // إزالة مرجع BBP فقط إذا لم يعد الموقع مطلوباً.
            ReleaseSettlementIfUnused(town);
        }

        var activePartyIds = _wantedLeaderByParty
            .Where(x => x.Value == id)
            .Select(x => x.Key)
            .ToList();

        foreach (string partyId in activePartyIds)
        {
            CancelBounty(
                partyId,
                BountyEnd.Escaped);
        }
    }
    private string FindRecruitFineHere()
    {
        Settlement here = Settlement.CurrentSettlement;

        if (here == null || !here.IsTown)
            return null;

        foreach (var entry in _recruitFineTown)
        {
            if (entry.Value != here.StringId)
                continue;

            if (!_recruitFineGold.ContainsKey(entry.Key))
                continue;

            return entry.Key;
        }

        return null;
    }

    private void PayRecruitFine(string heroId)
    {
        if (string.IsNullOrEmpty(heroId))
            return;

        Settlement here = Settlement.CurrentSettlement;

        if (here == null ||
            !here.IsTown ||
            !_recruitFineTown.TryGetValue(heroId, out string townId) ||
            townId != here.StringId ||
            !_recruitFineGold.TryGetValue(heroId, out int gold) ||
            gold < 0 ||
            Hero.MainHero == null)
        {
            return;
        }

        if (Hero.MainHero.Gold < gold)
        {
            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                        "bb_recruit_fine_not_enough",
                        "You do not have enough gold to pay this bounty."),
                    Color.FromUint(0xFF8800FF)));

            return;
        }

        Hero companion = Hero.FindFirst(
            h => h != null && h.StringId == heroId);

        if (companion == null)
        {
            BanditLog.Log(
                "[RecruitFine] Companion not found: " +
                heroId);

            return;
        }

        Hero.MainHero.ChangeHeroGold(-gold);

        _recruitFineGold.Remove(heroId);
        _recruitFineTown.Remove(heroId);

        RemoveWantedTag(companion);

        // تبقى العلامة إذا كان مطلوب آخر أو غرامة أخرى تحتاج المدينة.
        ReleaseSettlementIfUnused(here);

        InformationManager.DisplayMessage(
            new InformationMessage(
                BBText.S(
                    "bb_recruit_fine_paid",
                    "The bounty on {NAME} has been cleared for {GOLD} denars.",
                    ("NAME", companion.Name.ToString()),
                    ("GOLD", gold.ToString())),
                Color.FromUint(0xFF66CC66)));
    }
    private static void RemoveWantedTag(Hero hero)
    {
        if (hero == null || hero.Name == null)
            return;

        string prefix = BBText.S("bb_wanted_tag", "[WANTED]") + " ";

        string fullName = hero.Name.ToString();

        string firstName = hero.FirstName != null
            ? hero.FirstName.ToString()
            : fullName;

        if (fullName.StartsWith(prefix, StringComparison.Ordinal))
            fullName = fullName.Substring(prefix.Length);

        if (firstName.StartsWith(prefix, StringComparison.Ordinal))
            firstName = firstName.Substring(prefix.Length);

        hero.SetName(
            new TextObject("{=!}" + fullName),
            new TextObject("{=!}" + firstName));
    }
    // عمليات تسليم حصل فيها خطأ أو لم يُؤكد اكتمالها.
    // لا تُعاد آلياً لأن النقل أو جزءاً من المكافأة قد يكون تم.
    private List<string> _uncertainBountyDeliveries =
        new List<string>();
    private static float GetBountyItemChance()
    {
        switch (BetterBanditsSettings.Instance.GetDifficulty())
        {
            case BanditDifficulty.Easy: return 0.60f;
            case BanditDifficulty.Medium: return 0.80f;
            case BanditDifficulty.Hard: return 1.00f;
            default: return 0.50f;
        }
    }
}
