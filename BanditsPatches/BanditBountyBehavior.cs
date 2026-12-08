using BetterBandits;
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
    // true = إذا القائد مات بالمعركة (ما نقدر نأسره) تندفع الجائزة مباشرة. false = لا جائزة.
    private const bool PayDirectIfNoPrisoner = true;
    // القوائم اللي تظهر فيها خيار البيع (town = المدن)
    private static readonly string[] SellMenus = { "town" };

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
        if (_wantedLeaderByParty == null) _wantedLeaderByParty = new Dictionary<string, string>();
        if (_saleGold == null) _saleGold = new Dictionary<string, int>();
        if (_saleItems == null) _saleItems = new Dictionary<string, string>();
        dataStore.SyncData("BetterBandits_BountyTownByParty", ref _bountyTownByParty);
        dataStore.SyncData("BetterBandits_SaleTownByHero", ref _saleTownByHero);
        if (_bountyTownByParty == null) _bountyTownByParty = new Dictionary<string, string>();
        if (_saleTownByHero == null) _saleTownByHero = new Dictionary<string, string>();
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
    private void OnMobilePartyDestroyed(MobileParty party, PartyBase destroyer)
    {
        if (party == null || party.StringId == null) return;
        string id = party.StringId;
        if (!_partyBounties.ContainsKey(id)) return;

        // إذا اللاعب هو اللي دمّرها، خلّي البونتي لـ OnMapEventEnded حتى تندفع المكافأة
        if (destroyer?.MapEvent?.IsPlayerMapEvent == true) return;

        ReleaseMarkers(id);
        _bountyTownByParty.Remove(id);
        _dangerSnapshot.Remove(id);
        _partyBounties.Remove(id);
        _wantedLeaderByParty.Remove(id);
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
    private static void TrackSettlement(Settlement s)
    {
        try
        {
            var vtm = Campaign.Current.VisualTrackerManager;
            if (s != null && !vtm.CheckTracked(s)) vtm.RegisterObject(s);
        }
        catch (System.Exception ex) { BanditLog.Log("[Bounty] track failed: " + ex.Message); }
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
        return false;
    }

    // يزيل علامتي الحزب (القريبة + المدينة) إلا إذا ما زالت مطلوبة لشيء آخر
    private void ReleaseMarkers(string partyId)
    {
        try
        {
            var vtm = Campaign.Current.VisualTrackerManager;
            Settlement near = null, town = null;
            _bountyTrackedSettlements.TryGetValue(partyId, out near);
            if (_bountyTownByParty.TryGetValue(partyId, out string tid))
                town = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<Settlement>(tid);

            _bountyTrackedSettlements.Remove(partyId);
            foreach (var st in new[] { near, town })
                if (st != null && !IsSettlementNeeded(st, partyId) && vtm.CheckTracked(st))
                    vtm.RemoveTrackedObject(st);
        }
        catch (System.Exception ex) { BanditLog.Log("[Bounty] release failed: " + ex.Message); }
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

    private const float RewardReferenceDanger = 1.0f;  // قوة تعطي مضاعف 1.0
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
            foreach (var pb in mapEvent.InvolvedParties)
                SnapshotDanger(pb?.MobileParty);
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
        if (!BetterBanditsSettings.Instance?.EnableBountySystem ?? true) return;

        // كل حزب مطلوب يحمل وسم "[WANTED] " واحد فقط
        foreach (var party in MobileParty.All)
        {
            if (party == null || !party.IsBandit || !party.IsActive) continue;
            if (!_partyBounties.ContainsKey(party.StringId)) continue;

            SnapshotDanger(party);
            string original = party.Name != null ? party.Name.ToString() : "";
            string wantedTag = BBText.S("bb_wanted_tag", "[WANTED]") + " ";
            string baseName = System.Text.RegularExpressions.Regex.Replace(
                original, @"^(\[[^\]\r\n]{1,30}\]\s*)+", "");

            string wantedName = wantedTag + baseName;
            if (wantedName != original)
                party.Party.SetCustomName(
                    new TaleWorlds.Localization.TextObject("{=!}" + wantedName));
        }

        // أسير مطلوب ما عاد أسيراً عندنا (هرب/انباع/مات): نحذف استحقاقه
        foreach (var hid in _saleGold.Keys.ToList())
        {
            Hero h = Hero.AllAliveHeroes.FirstOrDefault(x => x != null && x.StringId == hid);
            if (h == null || !h.IsPrisoner)
            {
                _saleGold.Remove(hid);
                _saleItems.Remove(hid);

                if (_saleTownByHero.TryGetValue(hid, out string lostTownId))
                {
                    _saleTownByHero.Remove(hid);
                    bool stillNeeded = _saleTownByHero.Values.Any(v => v == lostTownId);
                    if (!stillNeeded)
                    {
                        Settlement lostTown = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<Settlement>(lostTownId);
                        if (lostTown != null)
                            Campaign.Current.VisualTrackerManager.RemoveTrackedObject(lostTown);
                    }
                }
            }
        }

        // مو وقت فحص باونتي جديد
        if (_nextBountyCheckTime.IsFuture) return;

        // احذف الباونتي اللي حزبها ما عاد موجود
        var alive = new HashSet<string>(MobileParty.All.Where(p => p != null && p.IsActive).Select(p => p.StringId));
        foreach (var id in _partyBounties.Keys.ToList())
        {
            if (alive.Contains(id)) continue;
            ReleaseMarkers(id);
            _bountyTownByParty.Remove(id);
            _partyBounties.Remove(id);
            _wantedLeaderByParty.Remove(id);
        }
        if (_partyBounties.Count >= MaxActiveBounties) return;

        var mainParty = MobileParty.MainParty;
        if (mainParty == null) return;

        var pool = new List<(MobileParty party, Hero hero)>();
        int nBandit = 0, nNear = 0, biggestNear = 0;

        var tracked = BanditLeaderBehavior.Current != null
            ? BanditLeaderBehavior.Current.GetTrackedLeaderParties()
            : new List<(MobileParty party, Hero hero)>();

        foreach (var entry in tracked)
        {
            MobileParty party = entry.party;
            if (party.MapEvent != null) continue;
            if (_partyBounties.ContainsKey(party.StringId)) continue;
            nBandit++;

            if (mainParty.Position.Distance(party.Position) > NearbyRangeMax) continue;
            nNear++;

            int troops = party.MemberRoster.TotalManCount;
            if (troops > biggestNear) biggestNear = troops;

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

        BanditLog.Log("[Wanted] scan: tracked=" + tracked.Count + " bandits=" + nBandit
            + " near=" + nNear + " biggestNear=" + biggestNear
            + " best=" + (best != null ? best.StringId : "none"));

        if (best == null) return;



        string partyName = BBText.S("bb_wanted_party_name", "{LEADER}'s",
                                    ("LEADER", face.Name != null ? face.Name.ToString() : "?"));
        string tagPrefix = BBText.S("bb_wanted_tag", "[WANTED]") + " ";
        if (best.Party != null)
            best.Party.SetCustomName(new TaleWorlds.Localization.TextObject("{=!}" + tagPrefix + partyName));

        _partyBounties[best.StringId] = true;
        Settlement targetTown = FindNearestTown(best);
        if (targetTown != null)
            _bountyTownByParty[best.StringId] = targetTown.StringId;
        _wantedLeaderByParty[best.StringId] = face.StringId;
        _nextBountyCheckTime = CampaignTime.DaysFromNow(MBRandom.RandomInt(1,10));

        Settlement nearest = FindNearestSettlement(best);
        if (nearest != null)
        {
            TrackSettlement(nearest);
            _bountyTrackedSettlements[best.StringId] = nearest;
        }
        TrackSettlement(targetTown);   // مدينة التسليم تظهر مع أقرب نقطة من أول لحظة

        string locText = null;
        if (nearest != null && targetTown != null && nearest != targetTown)
            locText = BBText.S("bb_party_location_both",
                "Last seen near {NEAR}. Hand over the bounty in {TOWN}.",
                ("NEAR", nearest.Name.ToString()), ("TOWN", targetTown.Name.ToString()));
        else if (targetTown != null)
            locText = BBText.S("bb_party_location_town",
                "Last seen near {TOWN}. Hand over the bounty there.",
                ("TOWN", targetTown.Name.ToString()));
        else if (nearest != null)
            locText = BBText.S("bb_party_location", "Last seen near {TOWN}", ("TOWN", nearest.Name.ToString()));

        WantedPopupScreen.Show(
            BBText.S("bb_party_title", "Bandit Party Wanted"),
            BBText.S("bb_party_flavor", "{PARTY} has grown too dangerous to ignore and is now marked for bounty.", ("PARTY", partyName)),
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

    private void OnMapEventEnded(MapEvent mapEvent)
    {
        try
        {
            if (mapEvent == null) return;
            if (!BetterBanditsSettings.Instance?.EnableBountySystem ?? true) return;

            BattleSideEnum winnerSide = mapEvent.WinningSide;
            if (winnerSide == BattleSideEnum.None) return;
            if (mapEvent.PlayerSide == BattleSideEnum.None || mapEvent.PlayerSide != winnerSide) return;

            BattleSideEnum loserSide = winnerSide == BattleSideEnum.Attacker
                ? BattleSideEnum.Defender : BattleSideEnum.Attacker;
            MapEventSide losingSide = mapEvent.GetMapEventSide(loserSide);
            if (losingSide == null) return;

            int totalGold = 0;
            int playerStartCount = 0;
            foreach (MapEventParty wp in mapEvent.GetMapEventSide(winnerSide).Parties)
                playerStartCount += wp.HealthyManCountAtStart;
            var bonusItems = new List<ItemObject>();
            var capturedNames = new List<string>();
            string bountyLocation = null;
            Settlement reliefSettlement = null;
            int reliefTroops = 0;

            foreach (MapEventParty ep in losingSide.Parties)
            {
                if (ep?.Party?.MobileParty == null) continue;
                if (!ep.Party.MobileParty.IsBandit) continue;

                string pid = ep.Party.MobileParty.StringId;
                if (!_partyBounties.ContainsKey(pid)) continue;

                // العلاقة تروح للمدينة المطلوب فيها (مدينة التسليم)، وإذا ما وُجدت نرجع لأقرب مدينة/قرية
                if (reliefSettlement == null)
                {
                    if (_bountyTownByParty.TryGetValue(pid, out string wantedTownId))
                        reliefSettlement = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<Settlement>(wantedTownId);
                    if (reliefSettlement == null)
                        reliefSettlement = FindNearestNotableSettlement(ep.Party.MobileParty)
                                           ?? FindNearestNotableSettlement(MobileParty.MainParty);
                }
                reliefTroops += ep.HealthyManCountAtStart;

                if (_bountyTrackedSettlements.TryGetValue(pid, out Settlement tracked))
                {
                    if (bountyLocation == null)
                        bountyLocation = tracked?.Name?.ToString();
                }

                float multiplier = GetStrengthBonusMultiplier(ep.HealthyManCountAtStart, playerStartCount);
                float danger = _dangerSnapshot.TryGetValue(pid, out float snap)
                    ? snap
                    : System.Math.Max(GetDangerScore(ep.Party.MobileParty), ep.HealthyManCountAtStart * 3f);
                float strengthFactor = RewardStrengthFactor(danger);
                int reward = (int)(RollBountyGold() * multiplier * strengthFactor);
                BanditLog.Log("[Bounty] reward danger=" + (int)danger + " strengthFactor=" + strengthFactor.ToString("0.00")
                    + " sizeMult=" + multiplier.ToString("0.00") + " => " + reward);

                var rolledItems = new List<ItemObject>();
                if (MBRandom.RandomFloat <= GetBountyItemChance())
                {
                    ItemObject item = BanditPlunder.RollBountyGearItem(ep.Party.MobileParty);
                    if (item != null) rolledItems.Add(item);
                }

                // القائد المطلوب يصير أسيراً عند اللاعب، والجائزة تنتظر تسليمه بالمدينة
                Hero wantedHero = TryCaptureWantedLeader(pid);
                if (wantedHero != null)
                {
                    _saleGold[wantedHero.StringId] = reward;
                    _saleItems[wantedHero.StringId] = string.Join(",", rolledItems.Select(i => i.StringId));
                    capturedNames.Add(wantedHero.Name != null ? wantedHero.Name.ToString() : "?");
                    if (_bountyTownByParty.TryGetValue(pid, out string townId))
                    {
                        _saleTownByHero[wantedHero.StringId] = townId;

                        Settlement saleTown = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<Settlement>(townId);
                        if (saleTown != null)
                        {
                            TrackSettlement(saleTown);
                            BanditLog.Log("[Sale] marker on " + saleTown.Name);
                        }
                    }
                }
                else if (PayDirectIfNoPrisoner)
                {
                    totalGold += reward;
                    bonusItems.AddRange(rolledItems);
                }

                _wantedLeaderByParty.Remove(pid);
                _partyBounties.Remove(pid);
                _dangerSnapshot.Remove(pid);
                ReleaseMarkers(pid);          // يزيل علامة الحزب، ويبقي مدينة التسليم إذا في أسير ينتظر
                _bountyTownByParty.Remove(pid);
            }

            if (totalGold > 0)
                BanditPlunder.QueueBountyReward(totalGold, null);

            var itemsToQueue = new List<ItemObject>();
            foreach (ItemObject item in bonusItems)
                itemsToQueue.Add(item);
            if (itemsToQueue.Count > 0)
                BanditPlunder.QueueBountyReward(0, itemsToQueue);

            string reliefLine = ApplyRelief(reliefSettlement, reliefTroops);

            if (capturedNames.Count > 0)
            {
                // نافذة الأسر: بدون صورة الشخصية، وفيها سطر العلاقة مع المدينة
                CapturedPopupScreen.Show(
                    BBText.S("bb_captured_title", "Bandit Leader Captured"),
                    BBText.S("bb_captured_flavor",
                        "{HERO} is now your prisoner. Hand him over in a town to claim the bounty.",
                        ("HERO", string.Join(", ", capturedNames))),
                    reliefLine);
            }
            else if (reliefLine != null)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    reliefLine, Color.FromUint(0xFF66CC66)));
            }
            BanditPlunder.AwardPendingBounty(bountyLocation);
        }
        catch (System.Exception ex) { BanditLog.Log("[Bounty] OnMapEventEnded: " + ex); }
    }

    // القرى والمدن فقط (القلاع ما فيها أعيان)
    private static Settlement FindNearestNotableSettlement(MobileParty party)
    {
        try
        {
            if (party == null) return null;
            Settlement nearest = null;
            float best = float.MaxValue;
            foreach (var s in Settlement.All)
            {
                if (s == null) continue;
                if (!s.IsTown && !s.IsVillage) continue;
                float d = s.Position.DistanceSquared(party.Position);
                if (d < best) { best = d; nearest = s; }
            }
            return nearest;
        }
        catch { return null; }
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

    // يضمن أن قائد الحزب المطلوب أسير عند اللاعب. يرجع null إذا مات أو تعذر أسره.
    private Hero TryCaptureWantedLeader(string partyId)
    {
        try
        {
            string heroId;
            if (!_wantedLeaderByParty.TryGetValue(partyId, out heroId)) return null;

            Hero hero = Hero.AllAliveHeroes.FirstOrDefault(h => h != null && h.StringId == heroId);
            if (hero == null || !hero.IsAlive) return null;

            if (hero.IsPrisoner)
            {
                if (hero.PartyBelongedToAsPrisoner == PartyBase.MainParty) return hero;
                TransferPrisonerAction.Apply(hero.CharacterObject, hero.PartyBelongedToAsPrisoner, PartyBase.MainParty);
                return hero.PartyBelongedToAsPrisoner == PartyBase.MainParty ? hero : null;
            }

            TakePrisonerAction.Apply(PartyBase.MainParty, hero);
            return (hero.IsPrisoner && hero.PartyBelongedToAsPrisoner == PartyBase.MainParty) ? hero : null;
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Bounty] capture failed: " + e.Message);
            return null;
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
            if (!_saleGold.ContainsKey(h.StringId)) continue;
            if (_saleTownByHero.TryGetValue(h.StringId, out string tid) && tid == here.StringId)
                return h;
        }
        return null;
    }

    private void OnSessionLaunched(CampaignGameStarter starter)
    {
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
        }
    }

    private void SellWantedPrisoner(Hero hero)
    {
        if (hero == null) return;
        try
        {
            string hid = hero.StringId;
            int gold;
            if (!_saleGold.TryGetValue(hid, out gold)) return;

            var items = new List<ItemObject>();
            string csv;
            if (_saleItems.TryGetValue(hid, out csv) && !string.IsNullOrEmpty(csv))
                foreach (string itemId in csv.Split(','))
                {
                    ItemObject it = Game.Current.ObjectManager.GetObject<ItemObject>(itemId);
                    if (it != null) items.Add(it);
                }

            _saleGold.Remove(hid);
            _saleItems.Remove(hid);

            Settlement soldIn = Settlement.CurrentSettlement;
            if (_saleTownByHero.TryGetValue(hid, out string soldTownId))
            {
                _saleTownByHero.Remove(hid);

                // أزل العلامة فقط إذا لم يبق أسير آخر ينتظر البيع في نفس المدينة
                bool stillNeeded = _saleTownByHero.Values.Any(v => v == soldTownId);
                if (!stillNeeded && soldIn != null)
                    Campaign.Current.VisualTrackerManager.RemoveTrackedObject(soldIn);
            }

            BanditPlunder.QueueBountyReward(gold, null);
            if (items.Count > 0) BanditPlunder.QueueBountyReward(0, items);
            BanditPlunder.AwardPendingBounty(Settlement.CurrentSettlement != null
                ? Settlement.CurrentSettlement.Name.ToString() : null, true);

            if (hero.IsPrisoner) EndCaptivityAction.ApplyByEscape(hero, null);
            if (hero.IsAlive) KillCharacterAction.ApplyByRemove(hero, false);
        }
        catch (System.Exception e)
        {
            BanditLog.Log("[Bounty] sell failed: " + e);
        }
    }

    public bool IsWanted(MobileParty party)
    {
        return party != null && party.StringId != null && _partyBounties.ContainsKey(party.StringId);
    }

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