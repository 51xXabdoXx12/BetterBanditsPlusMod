using HarmonyLib;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Objects.Usables;
namespace BetterBandits
{
    public class BanditEquipmentBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.MobilePartyCreated.AddNonSerializedListener(this, OnMobilePartyCreated);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.HourlyTickPartyEvent.AddNonSerializedListener(this, OnHourlyTickParty);
        }

        // CharacterObject.Equipment mutations from FillFrom() are RUNTIME-ONLY —
        // CharacterObject templates get rebuilt fresh from game data on every load,
        // wiping our randomized equipment. The HourlyTick difficulty-change check
        // won't catch this (difficulty didn't change, just the process reloaded),
        // so force a full reassignment here regardless of difficulty state.
        // OnSessionLaunchedEvent fires for both new games AND loaded saves, which
        // is fine — AssignFromPools is safe to re-run either way.
        // 1. Replace IsBanditTroop (line 31). It no longer depends on the culture id.
        private static bool IsBanditTroop(CharacterObject troop)
        {
            if (troop == null) return false;
            string id = troop.StringId ?? "";
            if (id.StartsWith("looter_trained_") || id.StartsWith("looter_archer_") || id.StartsWith("deserter")) return true;   // new lines
            return troop.Culture != null && troop.Culture.IsBandit;
        }
        private struct DiffProfile
        {
            public int Shift;          // إزاحة مركز التير عن تير الجندي
            public float UpFalloff;    // أقل = القطع الأقوى من المركز أندر
            public float DownFalloff;  // أقل = القطع الأضعف من المركز أندر
            public float JitterUp;     // احتمال الطقم كله يطلع أقوى بتير
            public float JitterDown;   // احتمال الطقم كله يطلع أضعف بتير
        }

        private static DiffProfile GetProfile(BanditDifficulty d)
        {
            switch (d)
            {
                case BanditDifficulty.Easy:
                    return new DiffProfile { Shift = -1, UpFalloff = 0.25f, DownFalloff = 0.55f, JitterUp = 0.05f, JitterDown = 0.25f };
                case BanditDifficulty.Medium:
                    return new DiffProfile { Shift = 0, UpFalloff = 0.40f, DownFalloff = 0.40f, JitterUp = 0.15f, JitterDown = 0.15f };
                case BanditDifficulty.Hard:
                    return new DiffProfile { Shift = 1, UpFalloff = 0.60f, DownFalloff = 0.30f, JitterUp = 0.30f, JitterDown = 0.05f };
                default:
                    return new DiffProfile { Shift = 0, UpFalloff = 0.5f, DownFalloff = 0.5f };
            }
        }

        private static int RollOutfitJitter(BanditDifficulty d)
        {
            var p = GetProfile(d);
            float r = MBRandom.RandomFloat;
            if (r < p.JitterUp) return 1;
            if (r < p.JitterUp + p.JitterDown) return -1;
            return 0;
        }

        private void OnSessionLaunched(CampaignGameStarter campaignGameStarter)
        {
            _itemQueryCache.Clear();
            _roleCache.Clear();
            _originalEquipmentCache.Clear();
            _randomizedTroops.Clear();
            _equipmentPools.Clear();
            _nearestCache.Clear();            // إذا أضفت كاش NearestActiveCulture
            _exclusiveCache.Clear();

            _existingCultureIds = null;
            _moddedCultures = null;
            _allMainCultures = null;
            _troopDerived = null;
            _families = null;
            _profiles = null;
            _activeCultures = null;

            BanditPartyCap.Reset();

            if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;
            if (!BetterBanditsSettings.Instance.EnableEquipmentRandomization) return;

            BanditDifficulty current = BetterBanditsSettings.Instance.GetDifficulty();
            if (current == BanditDifficulty.Default) return;

            AssignFromPools(current);
        }


        // 1. BanditEquipmentBehavior.cs: add `using System.Reflection;` and these members

        private static FieldInfo _rosterField, _listField;
        private static bool _layoutChecked;
        private static readonly Dictionary<string, bool> _exclusiveCache = new Dictionary<string, bool>();

        private static FieldInfo FindField(System.Type start, System.Func<FieldInfo, bool> match)
        {
            for (var t = start; t != null; t = t.BaseType)   // the roster field is private on a base class
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public
                                              | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (match(f)) return f;
            return null;
        }

        // Found by TYPE, not name, so engine renames don't break it
        private static bool EnsureLayout()
        {
            if (!_layoutChecked)
            {
                _layoutChecked = true;
                _rosterField = FindField(typeof(CharacterObject), f => f.FieldType == typeof(MBEquipmentRoster));
                _listField = FindField(typeof(MBEquipmentRoster), f => typeof(List<Equipment>).IsAssignableFrom(f.FieldType));
                if (_rosterField == null || _listField == null)
                    BanditLog.Log("[Equip] roster layout not found - set growth disabled");
            }
            return _rosterField != null && _listField != null;
        }

        // false if a non-bandit troop uses the same roster object (editing it would change that troop too)
        private static bool IsRosterExclusive(CharacterObject c, object roster)
        {
            bool cached;
            if (_exclusiveCache.TryGetValue(c.StringId, out cached)) return cached;

            bool exclusive = true;
            foreach (var other in Game.Current.ObjectManager.GetObjectTypeList<CharacterObject>())
            {
                if (other == null || ReferenceEquals(other, c) || IsBanditTroop(other)) continue;
                if (ReferenceEquals(_rosterField.GetValue(other), roster)) { exclusive = false; break; }
            }
            _exclusiveCache[c.StringId] = exclusive;
            if (!exclusive) BanditLog.Log("[Equip] " + c.StringId + " shares its roster with non-bandit troops - skipped");
            return exclusive;
        }


        private BanditDifficulty _lastKnownDifficulty = BanditDifficulty.Default;
        private int _lastKnownDifficultyInt = -1;

        // key = bandit-type id (e.g. "forest", "looter"), value = pool of pre-rolled equipment sets
        private Dictionary<string, List<Equipment>> _equipmentPools = new Dictionary<string, List<Equipment>>();

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_lastKnownDifficulty", ref _lastKnownDifficultyInt);
            if (_lastKnownDifficultyInt >= 0)
                _lastKnownDifficulty = (BanditDifficulty)_lastKnownDifficultyInt;
            // pools are intentionally NOT synced — cheap to regenerate, avoids save bloat/versioning issues
        }

        // ===== نظام الثقافات التلقائي =====
        private static readonly string[] VanillaMainCultures =
            { "empire", "sturgia", "aserai", "vlandia", "battania", "khuzait", "nord" };

        // ثقافات الباندت ترتبط بثقافة فانيلا "أم" ترث منها الثقافات الجديدة
        private static readonly Dictionary<string, string> BanditCultureParent = new Dictionary<string, string>
{
    { "forest_bandits", "battania" }, { "mountain_bandits", "battania" },
    { "desert_bandits", "aserai" },   { "steppe_bandits", "khuzait" },
    
};

        // كلمات تساعد كتعادل فقط (إضافة صغيرة فوق تشابه المعدات)
        private static readonly Dictionary<string, string[]> CultureKeywords = new Dictionary<string, string[]>
{
{ "sturgia",  new[] { "norse", "viking", "sturg", "ironborn", "greyjoy", "stark", "northmen", "mormont" } },
{ "battania", new[] { "celt", "gael", "highland", "batt", "wildling", "freefolk", "vale", "arryn" } },
{ "aserai",   new[] { "arab", "aser", "dorn", "martell", "qarth", "yunkai", "summer" } },
{ "khuzait",  new[] { "khuz", "steppe", "dothraki", "jogos", "lhazar" } },
{ "vlandia",  new[] { "vland", "lannister", "westerland", "tyrell", "reach", "baratheon", "storm", "tully", "frey", "river" } },
{ "empire",   new[] { "empire", "valyria", "targ", "volant", "pentos", "braavos", "lys", "myr", "tyrosh" } },
};

        private const int MinItemsForCulture = 5;

        private static Dictionary<string, List<string>> _families;   // ثقافة فانيلا -> ثقافات المود القريبة منها
        private static List<string> _moddedCultures;
        private static List<string> _allMainCultures;                // فانيلا موجودة + مود

        private static float Cosine(Dictionary<string, float> a, Dictionary<string, float> b)
        {
            float dot = 0, na = 0, nb = 0;
            foreach (var kv in a)
            {
                na += kv.Value * kv.Value;
                float v;
                if (b.TryGetValue(kv.Key, out v)) dot += kv.Value * v;
            }
            foreach (var kv in b) nb += kv.Value * kv.Value;
            return (na > 0 && nb > 0) ? dot / (float)System.Math.Sqrt(na * nb) : 0f;
        }

        private static float KeywordBonus(string moddedId, string vanillaId)
        {
            string[] words;
            if (!CultureKeywords.TryGetValue(vanillaId, out words)) return 0f;
            foreach (var w in words) if (moddedId.Contains(w)) return 0.3f;
            return 0f;
        }
        private static readonly string[] ExcludedCultureWords =
    { "walker", "wight", "others", "giant", "dragon", "undead", "white_" };

        // ===== فلتر الثقافات الفعّالة =====
        private static HashSet<string> _activeCultures;
        private static bool _activeFilterOn;
        private static Dictionary<string, Dictionary<string, float>> _profiles;   // تُملأ من EnsureCultureFamilies

        private static void EnsureActiveCultures()
        {
            if (_activeCultures != null) return;
            _activeCultures = new HashSet<string>();
            int real = 0;
            try
            {
                foreach (var k in Kingdom.All)
                    if (k != null && k.Culture != null) { _activeCultures.Add(k.Culture.StringId.ToLowerInvariant()); real++; }

                foreach (var c in Clan.All)
                    if (c != null && !c.IsBanditFaction && c.Culture != null) { _activeCultures.Add(c.Culture.StringId.ToLowerInvariant()); real++; }

                foreach (var s in Settlement.All)
                    if (s != null && s.Culture != null && (s.IsTown || s.IsCastle || s.IsVillage))
                    { _activeCultures.Add(s.Culture.StringId.ToLowerInvariant()); real++; }

                // ثقافات الباندت دائماً مسموحة
                foreach (var cul in Game.Current.ObjectManager.GetObjectTypeList<CultureObject>())
                    if (cul != null && cul.IsBandit) _activeCultures.Add(cul.StringId.ToLowerInvariant());


                BanditLog.Log("[Equip] active cultures: " + string.Join(", ", _activeCultures));
            }
            catch (System.Exception e) { BanditLog.Log("[Equip] active cultures failed: " + e.Message); real = 0; }

            _activeFilterOn = real > 0;   // إذا فشل الجمع، الفلتر يتعطل ويرجع السلوك القديم
        }

        private static bool IsActiveCulture(string cid)
        {
            EnsureActiveCultures();
            return !_activeFilterOn || _activeCultures.Contains(cid);
        }

        // أقرب ثقافة فعّالة بالبصمة (أو عشوائية إذا ما لها بصمة)
        private static string NearestActiveCulture(string cid)
        {
            EnsureCultureFamilies();
            if (_profiles == null) return cid;

            var candidates = _profiles.Keys
                .Where(k => k != "nord" && IsActiveCulture(k) && !ExcludedCultureWords.Any(w => k.Contains(w)))
                .ToList();
            if (candidates.Count == 0) return cid;

            Dictionary<string, float> p;
            if (!_profiles.TryGetValue(cid, out p))
                return candidates[MBRandom.RandomInt(0, candidates.Count)];

            string cached;
            if (_nearestCache.TryGetValue(cid, out cached)) return cached;
            cached = candidates.OrderByDescending(k => Cosine(p, _profiles[k]) + KeywordBonus(k, cid)).First();
            _nearestCache[cid] = cached;
            return cached;
        }
        private static void EnsureCultureFamilies()
        {
            if (_families != null) return;
            _families = new Dictionary<string, List<string>>();
            _moddedCultures = new List<string>();
            _allMainCultures = new List<string>();

            try
            {
                // 1) بصمة معدات لكل ثقافة: نسبة كل نوع/كلاس سلاح من قطعها
                var raw = new Dictionary<string, Dictionary<string, float>>();
                var counts = new Dictionary<string, int>();
                foreach (var item in Game.Current.ObjectManager.GetObjectTypeList<ItemObject>())
                {
                    if (item == null || item.NotMerchandise || item.Culture == null || item.Culture.IsBandit) continue;
                    string cid = item.Culture.StringId.ToLowerInvariant();
                    if (cid == "neutral_culture") continue;

                    string key = item.PrimaryWeapon != null
                        ? "W" + (int)item.PrimaryWeapon.WeaponClass
                        : "T" + (int)item.Type;

                    Dictionary<string, float> prof;
                    if (!raw.TryGetValue(cid, out prof)) { prof = new Dictionary<string, float>(); raw[cid] = prof; counts[cid] = 0; }
                    float cur; prof.TryGetValue(key, out cur); prof[key] = cur + 1f;
                    counts[cid]++;
                }

                var profiles = new Dictionary<string, Dictionary<string, float>>();
                foreach (var kv in raw)
                {
                    if (counts[kv.Key] < MinItemsForCulture) continue;
                    profiles[kv.Key] = kv.Value.ToDictionary(p => p.Key, p => p.Value / counts[kv.Key]);
                }
                _profiles = profiles;
                EnsureActiveCultures();
                var vanilla = profiles.Keys.Where(k => VanillaMainCultures.Contains(k) && IsActiveCulture(k)).ToList();
                var modded = profiles.Keys
                    .Where(k => !VanillaMainCultures.Contains(k) && !ExcludedCultureWords.Any(w => k.Contains(w)) && IsActiveCulture(k))
                    .ToList();
                foreach (var v in vanilla) _families[v] = new List<string>();

                // 2) كل ثقافة جديدة تروح لأقرب ثقافة فانيلا
                foreach (var m in modded)
                {
                    _moddedCultures.Add(m);                    // تُسجَّل دائماً حتى بدون ثقافات فانيلا
                    if (vanilla.Count == 0) continue;
                    string best = vanilla.OrderByDescending(v => Cosine(profiles[m], profiles[v]) + KeywordBonus(m, v)).First();
                    _families[best].Add(m);
                }

                _allMainCultures.AddRange(vanilla);
                _allMainCultures.AddRange(_moddedCultures);

                foreach (var kv in _families)
                    if (kv.Value.Count > 0)
                        BanditLog.Log("[Equip] culture family: " + kv.Key + " <- " + string.Join(", ", kv.Value));
                BanditLog.Log("[Equip] modded cultures found: " + _moddedCultures.Count);
            }
            catch (System.Exception e)
            {
                BanditLog.Log("[Equip] culture family build failed: " + e.Message);
            }
        }
        private static readonly Dictionary<string, string> _nearestCache = new Dictionary<string, string>();
        // يوزع الاحتمال بالتساوي بين الثقافة الأصلية والثقافات الجديدة القريبة منها
        // يوزع الاحتمال بالتساوي بين الثقافة الأصلية والثقافات الجديدة القريبة منها
        private static string ExpandToFamily(string cultureId)
        {
            EnsureCultureFamilies();

            string key;
            if (!BanditCultureParent.TryGetValue(cultureId, out key)) key = cultureId;

            List<string> relatives;
            if (!_families.TryGetValue(key, out relatives) || relatives.Count == 0)
            {
                // الأب غير فعّال (مثلاً battania بلا فصيل): خذ أقرب ثقافة فعّالة جزئياً
                if (key != cultureId && !_families.ContainsKey(key) && MBRandom.RandomFloat < 0.5f)
                    return NearestActiveCulture(key);
                return cultureId;
            }

            int n = MBRandom.RandomInt(0, relatives.Count + 1);
            return n == 0 ? cultureId : relatives[n - 1];
        }
        private void OnHourlyTick()
        {
            if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;
            if (!BetterBanditsSettings.Instance.EnableEquipmentRandomization) return;

            BanditDifficulty current = BetterBanditsSettings.Instance.GetDifficulty();
            if (current == _lastKnownDifficulty) return;

            _lastKnownDifficulty = current;
            _lastKnownDifficultyInt = (int)current;
            _randomizedTroops.Clear();
            _equipmentPools.Clear(); // force fresh pools on difficulty change

            XmlLoader.ApplyDifficulty(current);
            AssignFromPools(current);
        }


        // 1. Fixes "some bandit types not applied": run on every hourly party tick too,
        //    because the roster is empty when MobilePartyCreated fires.
        private void OnHourlyTickParty(MobileParty party)
        {
            if (party == null || !party.IsBandit) return;
            BanditPartyCap.OnHourly(party);

            var s = BetterBanditsSettings.Instance;
            if (s == null || !s.ModEnabled || !s.EnableEquipmentRandomization) return;
            BanditDifficulty d = s.GetDifficulty();
            if (d != BanditDifficulty.Default) ApplyToPartyTroops(party, d);
        }

        // 2. Replace ApplyToPartyTroops. The log line is temporary and shows exactly why a troop is skipped.
        private static readonly HashSet<string> _diag = new HashSet<string>();

        private void ApplyToPartyTroops(MobileParty party, BanditDifficulty d)
        {
            string banditType = GetBanditTypeKey(party);
            var roster = party.MemberRoster;

            for (int i = 0; i < roster.Count; i++)
            {
                CharacterObject troop = roster.GetCharacterAtIndex(i);
                if (troop == null || troop.IsHero) continue;

                if (troop.StringId.StartsWith("looter_") && _diag.Add(troop.StringId))
                    BanditLog.Log("[Equip] " + troop.StringId + " in " + party.StringId
                        + ": culture=" + (troop.Culture?.StringId ?? "NULL")
                        + " isBandit=" + IsBanditTroop(troop)
                        + " done=" + _randomizedTroops.Contains(troop.StringId));

                if (!IsBanditTroop(troop) || _randomizedTroops.Contains(troop.StringId)) continue;
                TryAssign(troop, party, banditType, d, false);
            }

            CharacterObject leader = party.LeaderHero?.CharacterObject;
            if (leader != null && !_randomizedTroops.Contains(leader.StringId))
                TryAssign(leader, party, banditType, d, true);
        }
        private void TryAssign(CharacterObject c, MobileParty p, string type, BanditDifficulty d, bool isLeader)
        {
            try { AssignFromPool(c, p, type, d, isLeader); }
            catch (System.Exception ex) { BanditLog.Log("[Equip] " + c.StringId + " (" + type + ") failed: " + ex); }
        }

        // In OnMobilePartyCreated and in the foreach inside AssignFromPools,
        // replace the troop loop + leader block with:

        private static readonly Dictionary<string, List<Equipment>> _originalAllSetsCache
    = new Dictionary<string, List<Equipment>>();
        /// <summary>
        /// Reloads all bandit behaviors when difficulty changes
        /// </summary>
        private static readonly Dictionary<string, List<ItemObject>> _itemQueryCache
    = new Dictionary<string, List<ItemObject>>();

        private static List<ItemObject> GetItems(
            ItemObject.ItemTypeEnum type, string culture, int minTier, int maxTier)
        {
            string key = (int)type + "|" + culture + "|" + minTier + "|" + maxTier;
            List<ItemObject> cached;
            if (_itemQueryCache.TryGetValue(key, out cached)) return cached;

            var result = GetItemsUncached(type, culture, minTier, maxTier);
            _itemQueryCache[key] = result;
            return result;
        }




        private static bool IsExcludedCulture(ItemObject i)
        {
            if (i.Culture == null) return false;
            string c = i.Culture.StringId.ToLowerInvariant();
            return ExcludedCultureWords.Any(w => c.Contains(w));
        }

        // قطعة مقبولة كفولباك: بلا ثقافة، أو محايدة، أو ثقافة فعّالة وغير مستبعدة
        private static bool IsUsableCulture(ItemObject i)
        {
            if (i.Culture == null) return true;
            if (IsExcludedCulture(i)) return false;
            string c = i.Culture.StringId.ToLowerInvariant();
            return c == "neutral_culture" || IsActiveCulture(c);
        }

        private static List<ItemObject> GetItemsUncached(
            ItemObject.ItemTypeEnum type, string culture, int minTier, int maxTier)
        {
            culture = culture != null ? culture.ToLowerInvariant() : "";
            maxTier = System.Math.Min(maxTier, MaxItemTier);          // السقف الصارم
            minTier = System.Math.Max(0, System.Math.Min(minTier, maxTier));

            // القطع ذات الثقافات الخيالية المستبعدة لا تدخل أبداً (حتى لو ثقافتها هي المختارة)
            var all = Game.Current.ObjectManager.GetObjectTypeList<ItemObject>()
                .Where(i => i != null && i.Type == type
                            && !i.NotMerchandise
                            && !IsExcludedFromBanditLoot(i)
                            && !IsExcludedCulture(i))
                .ToList();

            // 1) الثقافة + نافذة التير
            var result = all.Where(i => InTier(i, minTier, maxTier) &&
                (i.Culture == null
                 || i.Culture.StringId.ToLowerInvariant() == culture
                 || i.Culture.StringId.ToLowerInvariant() == "neutral_culture")).ToList();

            // 2) بدون ثقافة محددة، نفس نافذة التير (ثقافات فعّالة فقط)
            if (result.Count == 0)
                result = all.Where(i => InTier(i, minTier, maxTier) && IsUsableCulture(i)).ToList();

            // 3) وسّع للأسفل فقط، ولا تتجاوز maxTier أبداً
            for (int lo = minTier - 1; result.Count == 0 && lo >= 0; lo--)
            {
                int low = lo;
                result = all.Where(i => InTier(i, low, maxTier) && IsUsableCulture(i)).ToList();
                if (result.Count > 0)
                    BanditLog.Log("[Equip] " + type + " culture=" + culture + " [" + minTier + "-" + maxTier
                                  + "] widened down to " + low);
            }

            return result;   // فاضية؟ عادي، العتاد الأصلي للجندي يعبي الخانة (آخر سطور RandomizeEquipment)
        }
        private static readonly Dictionary<string, Equipment> _originalEquipmentCache = new Dictionary<string, Equipment>();

        private static Equipment GetOriginalEquipment(CharacterObject character)
        {
            if (_originalEquipmentCache.TryGetValue(character.StringId, out var cached))
                return cached;

            // First vanilla battle equipment set (Set 1) — captured before we ever overwrite it
            Equipment original = character.BattleEquipments != null && character.BattleEquipments.Any()
                ? character.BattleEquipments.First()
                : character.Equipment; // last-resort, may already be overwritten
            if (character.BattleEquipments != null)
                _originalAllSetsCache[character.StringId] = character.BattleEquipments
                    .Select(e => e != null ? new Equipment(e) : null)
                    .ToList();
            _originalEquipmentCache[character.StringId] = new Equipment(original);
            return original;
        }
        private static bool InTier(ItemObject i, int lo, int hi)
        {
            int t = (int)i.Tier;
            return t >= lo && t <= hi;
        }
        private void RestoreOriginalEquipment()
        {
            foreach (var kv in _originalAllSetsCache)
            {
                var ch = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>(kv.Key);
                if (ch == null || ch.BattleEquipments == null) continue;

                var sets = ch.BattleEquipments.ToList();
                for (int i = 0; i < sets.Count; i++)
                {
                    if (kv.Value.Count == 0) break;
                    var src = i < kv.Value.Count ? kv.Value[i] : kv.Value[0];
                    if (sets[i] != null && src != null) sets[i].FillFrom(src);
                }
            }
            _randomizedTroops.Clear();
        }
        public void ApplyToParty(MobileParty party) { OnMobilePartyCreated(party); }
        public static ItemObject PickRandomWeighted(List<ItemObject> list, int minTier, int maxTier, BanditDifficulty d, int troopTier = -1)
        {
            if (list == null || list.Count == 0) return null;

            var weighted = new List<(ItemObject item, float weight)>();
            float totalWeight = 0f;

            foreach (var item in list)
            {
                int tier = (int)item.Tier;
                // If we know the troop tier, weight peaks at that tier and falls off further away.
                // Otherwise fall back to the plain difficulty curve.
                float weight = (troopTier >= 0)
                    ? GetTierWeightForTroop(tier, troopTier, d)
                    : GetTierWeight(tier, d);
                if (weight <= 0f) continue;
                weighted.Add((item, weight));
                totalWeight += weight;
            }

            if (weighted.Count == 0) return null;

            float roll = MBRandom.RandomFloat * totalWeight;
            float cumulative = 0f;

            foreach (var (item, weight) in weighted)
            {
                cumulative += weight;
                if (roll <= cumulative)
                    return item;
            }

            return weighted[weighted.Count - 1].item;
        }

        private static float GetTierWeight(int tier, BanditDifficulty d)
        {
            switch (d)
            {
                case BanditDifficulty.Easy:
                    switch (tier)
                    {
                        case 0: return 80f;
                        case 1: return 80f;
                        case 2: return 60f;
                        case 3: return 15f;
                        case 4: return 4f;
                        case 5: return 0f;
                        case 6: return 0f;
                        default: return 0f;
                    }

                case BanditDifficulty.Medium:
                    switch (tier)
                    {
                        case 0: return 30f;
                        case 1: return 60f;
                        case 2: return 85f;
                        case 3: return 60f;
                        case 4: return 15f;
                        case 5: return 0f;
                        case 6: return 0f;
                        default: return 0f;
                    }

                case BanditDifficulty.Hard:
                    switch (tier)
                    {
                        case 0: return 5f;
                        case 1: return 10f;
                        case 2: return 30f;
                        case 3: return 75f;
                        case 4: return 80f;
                        case 5: return 0f;
                        case 6: return 0f;
                        default: return 0f;
                    }

                default:
                    return 0f;
            }
        }

        /// <summary>
        /// Weights an item tier relative to a troop's own tier.
        /// Peak weight is at troopTier; each tier away halves the weight.
        /// Difficulty shifts the peak slightly up or down.
        /// </summary>
        private static float GetTierWeightForTroop(int itemTier, int troopTier, BanditDifficulty d)
        {
            var p = GetProfile(d);
            int peak = System.Math.Max(0, System.Math.Min(MaxItemTier, troopTier + p.Shift));
            int dist = itemTier - peak;
            float falloff = dist > 0 ? p.UpFalloff : p.DownFalloff;
            return 100f * (float)System.Math.Pow(falloff, System.Math.Abs(dist));
        }

        private static void SetSlot(Equipment eq, EquipmentIndex slot, ItemObject item, Equipment fallback = null)
        {
            if (item != null)
            {
                eq[slot] = new EquipmentElement(item);
            }
            else if (fallback != null && !fallback[slot].IsEmpty)
            {
                eq[slot] = fallback[slot]; // keep the troop's original gear rather than leaving it empty
            }
        }

        public static (string culture, int minTier, int maxTier) GetCultureAndTier(
            MobileParty party, CharacterObject troop, BanditDifficulty d)
        {
            string id = party.StringId?.ToLower() ?? "";
            string troopId = troop.StringId?.ToLower() ?? "";

            // Base tier from the troop's actual tier (0-6)
            int troopTier = (int)troop.Tier;

            // Rank bonus: chiefs get one tier better access
            int rankBonus = 0;

            // Difficulty widens or shifts the tier window
            int diffBonus = GetProfile(d).Shift;
            // ← إلى هنا

            // Each troop tier maps to an item-tier window centered on itself.
            // Window half-width of 1 means a T2 troop can draw T1-T3 items.
            int baseMin, baseMax;
            int effectiveTier = troopTier + rankBonus;
            if (effectiveTier <= 1) { baseMin = 0; baseMax = 2; }
            else if (effectiveTier == 2) { baseMin = 1; baseMax = 3; }
            else if (effectiveTier == 3) { baseMin = 1; baseMax = 4; }
            else if (effectiveTier == 4) { baseMin = 2; baseMax = 4; }
            else { baseMin = 2; baseMax = MaxItemTier; }
            // Difficulty shifts the whole window: Easy -1, Medium 0, Hard +1
            int maxTier = System.Math.Min(MaxItemTier, System.Math.Min(4, baseMax + diffBonus));
            int minTier = System.Math.Min(maxTier, System.Math.Max(0, baseMin + diffBonus));

            // Culture per party type
            // الثقافة الأساسية لنوع الباندت (القادة يستخدمونها دائماً)
            string culture = GetCulturePair(id, party).primary;

            return (culture, minTier, maxTier);
        }
        private void AssignFromPools(BanditDifficulty current)
        {
            if (current == BanditDifficulty.Default) { RestoreOriginalEquipment(); return; }

            foreach (MobileParty party in MobileParty.All.Where(p => p != null && p.IsActive && (p.IsBandit || p.IsBanditBossParty)))
            {
                ApplyToPartyTroops(party, current);
            }
        }

        // احتمال أن الطقم الواحد يطلع بالثقافة الأساسية (الباقي للثانوية)
        private const float PrimaryCultureChance = 0.7f;

        // (أساسية, ثانوية) لكل نوع باندت. الترتيب مهم: "deserter" لازم قبل "desert".
        private static (string primary, string secondary) GetCulturePair(string id, MobileParty party)
        {
            if (id.Contains("southern_pirates")) return ("aserai", "aserai");      // Corsairs
            if (id.Contains("sea")) return ("sturgia", "nord");   // Sea Raiders
            if (id.Contains("forest") || id.Contains("ambusher")) return ("forest_bandits", "battania");
            if (id.Contains("mountain")) return ("mountain_bandits", "battania");
            if (id.Contains("deserter") || (id.Contains("looter") || id.Contains("pillager") || id.Contains("ransacker"))) return ("looters", "empire");      // الراندوم الفعلي بـ RollOutfitCulture
            if (id.Contains("desert")) return ("desert_bandits", "aserai");
            if (id.Contains("steppe")) return ("steppe_bandits", "khuzait");
            if (id.Contains("vlandian_fortune_seekers")) return ("vlandia", "vlandia");
            string clan = party.ActualClan?.Culture?.StringId?.ToLower() ?? "vlandia";
            return (clan, clan);
        }

        // ثقافة طقم واحد. الـ Deserters: مملكة عشوائية لكل طقم (الإمبراطورية أكثر).
        internal static string RollOutfitCulture(MobileParty party)
        {
            string id = party.StringId?.ToLower() ?? "";
            EnsureCultureFamilies();

            if (id.Contains("deserter") || id.Contains("looter") || id.Contains("pillager") || id.Contains("ransacker"))
            {
                // نص الأطقم looters، والنص الباقي من كل الثقافات (فانيلا + مود)
                if (_allMainCultures.Count == 0 || MBRandom.RandomFloat < 0.5f) return "looters";
                return _allMainCultures[MBRandom.RandomInt(0, _allMainCultures.Count)];
            }

            var pair = GetCulturePair(id, party);
            string pick = MBRandom.RandomFloat < PrimaryCultureChance ? pair.primary : pair.secondary;

            // الثقافة غير موجودة بالمود → ثقافات قطع جنود نفس النوع، وإلا أي ثقافة جديدة
            if (!CultureExists(pick))
            {
                EnsureTroopDerived();
                List<string> derived;
                if (_troopDerived.TryGetValue(GetBanditTypeKeyFromId(id), out derived) && derived.Count > 0)
                    return derived[MBRandom.RandomInt(0, derived.Count)];
                if (_moddedCultures.Count > 0)
                    return _moddedCultures[MBRandom.RandomInt(0, _moddedCultures.Count)];
            }

            // موجودة لكن لا فصيل يستخدمها (قطع متروكة) → أقرب ثقافة فعّالة
            if (!IsActiveCulture(pick))
                pick = NearestActiveCulture(pick);

            return ExpandToFamily(pick);
        }
        private void AssignFromPool(CharacterObject character, MobileParty party, string banditType, BanditDifficulty d, bool isLeader)
        {
            if (!IsBanditTroop(character)) return;   // <-- add this
            if (!_randomizedTroops.Add(character.StringId)) return;   // ← جديد: تمت تعشيته من قبل


            if (isLeader)
            {
                var (_, minTier, maxTier) = GetCultureAndTier(party, character, d);
                int leaderMax = System.Math.Min(maxTier + 1, MaxItemTier);
                int leaderMin = System.Math.Max(leaderMax - 1, 1);
                FillAllBattleSets(character, () => RandomizeEquipment(character, RollOutfitCulture(party), leaderMin, leaderMax, d));
                return;
            }
            string poolKey = banditType + "|" + character.StringId;

            if (!_equipmentPools.TryGetValue(poolKey, out var pool))
            {
                pool = new List<Equipment>();
                var (_, minTier, maxTier) = GetCultureAndTier(party, character, d);
                var rolled = new List<string>();
                for (int i = 0; i < 20; i++)
                {
                    string outfitCulture = RollOutfitCulture(party);   // ثقافة لكل طقم
                    rolled.Add(outfitCulture);
                    pool.Add(RandomizeEquipment(character, outfitCulture, minTier, maxTier, d));
                }
                BanditLog.Log("[Equip] pool " + poolKey + " cultures: "
                              + string.Join(", ", rolled.GroupBy(x => x).Select(g => g.Key + "x" + g.Count())));

                // Seed any hand-curated "signature" outfits for this troop type
                // (currently just the bandit_ambusher family — see TroopsPatch)
                // alongside the procedural rolls above, so these troops can draw
                // either a curated look or a fully randomized one.
                pool.AddRange(TroopsPatch.GetCuratedEquipmentSets(character.StringId).Where(WithinTierCap));
                _equipmentPools[poolKey] = pool;
            }



            // Every equipment SET the game would otherwise cycle through (Set 1/2/3…)
            // gets its own independent random draw from the pool — not the same
            // Equipment object copied into every slot, and not just the live/active
            // set. TroopsPatch's curated sets are seeded into this same pool above,
            // so this draw can land on either a curated or procedural outfit.
            FillAllBattleSets(character, () => pool[MBRandom.RandomInt(0, pool.Count)]);
        }

        // character.BattleEquipments is a live list of the character's own Equipment
        // instances (Set 1, Set 2, …) — FillFrom mutates each in place, same as the
        // original single-set FillFrom(picked) call, just applied to all of them.
        // BanditEquipmentBehavior.cs — change from private to internal (or public) static
        // 2. Replace FillAllBattleSets

        private static bool WithinTierCap(Equipment eq)
        {
            if (eq == null) return false;
            for (int i = 0; i < (int)EquipmentIndex.NumEquipmentSetSlots; i++)
            {
                EquipmentElement e = eq[(EquipmentIndex)i];
                if (!e.IsEmpty && e.Item != null && (int)e.Item.Tier > MaxItemTier)
                {
                    BanditLog.Log("[Equip] curated set rejected: " + e.Item.StringId
                                  + " tier=" + (int)e.Item.Tier + " > cap " + MaxItemTier);
                    return false;
                }
            }
            return true;
        }
        internal static void FillAllBattleSets(CharacterObject character, System.Func<Equipment> pick)
        {
            if (character == null || !IsBanditTroop(character)) return;

            if (!character.IsHero && EnsureLayout())
            {
                object roster = _rosterField.GetValue(character);
                if (roster != null && !IsRosterExclusive(character, roster)) return;
            }

            var sets = character.BattleEquipments;
            if (sets == null) { character.Equipment.FillFrom(pick()); return; }

            bool any = false;
            foreach (var set in sets)
            {
                if (set == null) continue;
                set.FillFrom(pick());          // every set gets its own independent draw
                any = true;
            }
            if (!any) character.Equipment.FillFrom(pick());
        }
        private static Dictionary<string, List<string>> _troopDerived;   // نوع الباندت -> ثقافات قطع جنوده

        private static string GetBanditTypeKey(MobileParty party)
        {
            string id = party.StringId?.ToLower() ?? "";
            if (id.Contains("forest")) return "forest";
            if (id.Contains("ambusher")) return "ambusher";
            if (id.Contains("mountain")) return "mountain";
            if (id.Contains("sea")) return "sea";
            if (id.Contains("deserter")) return "deserter";
            if (id.Contains("desert")) return "desert";
            if (id.Contains("steppe")) return "steppe";
            if (id.Contains("looter")) return "looter";
            if (id.Contains("pillager")) return "pillager";
            if (id.Contains("ransacker")) return "ransacker";
            if (id.Contains("southern_pirates")) return "corsair";
            if (id.Contains("vlandian_fortune_seekers")) return "vlandian Merchant";
            return "other_" + (party.ActualClan?.Culture?.StringId ?? "none");
        }
        private static HashSet<string> _existingCultureIds;

        private static bool CultureExists(string id)
        {
            if (_existingCultureIds == null)
                _existingCultureIds = new HashSet<string>(
                    Game.Current.ObjectManager.GetObjectTypeList<CultureObject>()
                        .Where(c => c != null)
                        .Select(c => c.StringId.ToLowerInvariant()));
            return _existingCultureIds.Contains((id ?? "").ToLowerInvariant());
        }
        private static void EnsureTroopDerived()
        {
            if (_troopDerived != null) return;
            _troopDerived = new Dictionary<string, List<string>>();
            try
            {
                var counts = new Dictionary<string, Dictionary<string, int>>();
                foreach (var c in Game.Current.ObjectManager.GetObjectTypeList<CharacterObject>())
                {
                    if (!IsBanditTroop(c)) continue;
                    string key = GetBanditTypeKeyFromId((c.StringId ?? "").ToLowerInvariant());
                    Dictionary<string, int> d;
                    if (!counts.TryGetValue(key, out d)) { d = new Dictionary<string, int>(); counts[key] = d; }
                    if (c.BattleEquipments == null) continue;
                    foreach (var eq in c.BattleEquipments)
                    {
                        if (eq == null) continue;
                        for (int i = 0; i < (int)EquipmentIndex.NumEquipmentSetSlots; i++)
                        {
                            var cul = eq[i].Item?.Culture;
                            if (cul == null) continue;
                            string cid = cul.StringId.ToLowerInvariant();
                            if (cid == "neutral_culture" || ExcludedCultureWords.Any(w => cid.Contains(w))) continue;
                            int n; d.TryGetValue(cid, out n); d[cid] = n + 1;
                        }
                    }
                }
                    foreach (var kv in counts) _troopDerived[kv.Key] = kv.Value.Keys.ToList();
                foreach (var kv in _troopDerived)
                    BanditLog.Log("[Equip] troop-derived cultures " + kv.Key + ": " + string.Join(", ", kv.Value));
            }
            catch (System.Exception e) { BanditLog.Log("[Equip] troop-derived failed: " + e.Message); }
        }
        private static string GetBanditTypeKeyFromId(string id)
        {
            if (id.Contains("southern_pirates")) return "corsairs";
            if (id.Contains("sea")) return "sea";
            if (id.Contains("forest") || id.Contains("ambusher")) return "forest";
            if (id.Contains("mountain")) return "mountain";
            if (id.Contains("deserter") || id.Contains("looter") || id.Contains("pillager") || id.Contains("ransacker")) return "looters";
            if (id.Contains("desert")) return "desert";
            if (id.Contains("steppe")) return "steppe";
            return "other";
        }

        private static ItemObject PickHorseHarness(string culture, int minTier, int maxTier, BanditDifficulty d, int troopTier)
        {
            var all = GetItems(ItemObject.ItemTypeEnum.HorseHarness, culture, minTier, maxTier);
            if (all == null || all.Count == 0) return null;

            // Split into unarmored (plain saddle/tack, negligible armor value) and
            // armored (real barding) pools, so cavalry doesn't always end up in
            // full horse armor.
            var unarmored = new List<ItemObject>();
            var armored = new List<ItemObject>();
            foreach (var item in all)
            {
                int bodyArmor = item?.ArmorComponent != null ? item.ArmorComponent.BodyArmor : 0;
                int armarmor2 = item?.ArmorComponent != null ? item.ArmorComponent.ArmArmor : 0;
                if (bodyArmor <= 10 && armarmor2 <= 10) unarmored.Add(item);
                else armored.Add(item);
            }

            // Pick which pool to draw from. If a difficulty/tier window only turned
            // up one kind, just use whatever's available instead of returning null.
            List<ItemObject> pool;
            if (unarmored.Count == 0) pool = armored;
            else if (armored.Count == 0) pool = unarmored;
            else pool = MBRandom.RandomFloat < 0.7f ? unarmored : armored;

            if (pool.Count == 0) return null;

            // Weighted pick within the chosen pool by the item's real tier — same
            // troop-tier-proximity convention every other equipment slot uses.
            var weighted = new List<(ItemObject item, float weight)>();
            float totalWeight = 0f;
            foreach (var item in pool)
            {
                int tier = (int)item.Tier;
                float weight = (troopTier >= 0)
                    ? GetTierWeightForTroop(tier, troopTier, d)
                    : GetTierWeight(tier, d);
                if (weight <= 0f) continue;
                weighted.Add((item, weight));
                totalWeight += weight;
            }
            if (weighted.Count == 0) return pool[MBRandom.RandomInt(pool.Count)];

            float roll = MBRandom.RandomFloat * totalWeight;
            float cumulative = 0f;
            foreach (var (item, weight) in weighted)
            {
                cumulative += weight;
                if (roll <= cumulative) return item;
            }
            return weighted[weighted.Count - 1].item;
        }

        private void OnMobilePartyCreated(MobileParty party)
        {
            if (party == null || !party.IsBandit) return;
            if (BetterBanditsSettings.Instance == null || !BetterBanditsSettings.Instance.ModEnabled) return;
            if (!BetterBanditsSettings.Instance.EnableEquipmentRandomization) return;

            BanditDifficulty d = BetterBanditsSettings.Instance.GetDifficulty();
            if (d == BanditDifficulty.Default) return;

            ApplyToPartyTroops(party, d);
        }
        private static bool HasWeaponSkill(CharacterObject character, ItemObject.ItemTypeEnum type)
        {
            SkillObject skill;
            switch (type)
            {
                case ItemObject.ItemTypeEnum.OneHandedWeapon: skill = DefaultSkills.OneHanded; break;
                case ItemObject.ItemTypeEnum.TwoHandedWeapon: skill = DefaultSkills.TwoHanded; break;
                case ItemObject.ItemTypeEnum.Polearm: skill = DefaultSkills.Polearm; break;
                case ItemObject.ItemTypeEnum.Bow: skill = DefaultSkills.Bow; break;
                case ItemObject.ItemTypeEnum.Crossbow: skill = DefaultSkills.Crossbow; break;
                case ItemObject.ItemTypeEnum.Thrown: skill = DefaultSkills.Throwing; break;
                default: return true;
            }
            return character.GetSkillValue(skill) >= 1;
        }


        /// <summary>
        /// Picks the troop's best melee style by comparing actual skill values.
        /// 0 = one-handed+shield, 1 = two-handed, 2 = polearm.
        /// </summary>
        private static int GetPreferredMeleeStyle(CharacterObject character)
        {
            int oneHanded = character.GetSkillValue(DefaultSkills.OneHanded);
            int twoHanded = character.GetSkillValue(DefaultSkills.TwoHanded);
            int polearm = character.GetSkillValue(DefaultSkills.Polearm);

            if (twoHanded >= oneHanded && twoHanded >= polearm) return 1;
            if (polearm >= oneHanded && polearm >= twoHanded) return 2;
            return 0;
        }


        private static readonly Dictionary<string, (bool isRanged, bool isCavalry, bool usesBow, bool usesCrossbow, bool usesThrown)> _roleCache
    = new Dictionary<string, (bool, bool, bool, bool, bool)>();

        private static (bool isRanged, bool isCavalry, bool usesBow, bool usesCrossbow, bool usesThrown) GetOrCacheRole(CharacterObject character)
        {
            string key = character.StringId;
            if (_roleCache.TryGetValue(key, out var cached))
                return cached;

            bool isRanged = false, isCavalry = false;
            bool usesBow = false, usesCrossbow = false, usesThrown = false;
            Equipment src = GetOriginalEquipment(character);
            for (int i = 0; i < 4; i++)
            {
                EquipmentElement slot = src[i];
                if (slot.IsEmpty) continue;
                if (slot.Item.Type == ItemObject.ItemTypeEnum.Bow) { isRanged = true; usesBow = true; }
                if (slot.Item.Type == ItemObject.ItemTypeEnum.Crossbow) { isRanged = true; usesCrossbow = true; }
                if (slot.Item.Type == ItemObject.ItemTypeEnum.Thrown) { isRanged = true; usesThrown = true; }
                if (slot.Item.Type == ItemObject.ItemTypeEnum.Horse) isCavalry = true;
            }
            if (!src[EquipmentIndex.Horse].IsEmpty) isCavalry = true;
            var result = (isRanged, isCavalry, usesBow, usesCrossbow, usesThrown);
            _roleCache[key] = result;
            return result;
        }
        private static readonly HashSet<string> _randomizedTroops = new HashSet<string>();
        private const int MaxItemTier = 4;   // أعلى تير للقطع على الباندت
        private static bool IsExcludedFromBanditLoot(ItemObject item)
        {
            string id = item.StringId?.ToLower() ?? "";
            // Lord/notable-only gear — thematically wrong on common bandits regardless of culture match
            return id.Contains("noble") || id.Contains("_lord_") || id.Contains("unique") || id.Contains("Camel") || id.Contains("camel");
        }
        private const bool VerboseEquipLog = false;
        public static Equipment RandomizeEquipment(CharacterObject character, string culture, int minTier, int maxTier, BanditDifficulty d)
        {
            var (isRanged, isCavalry, usesBow, usesCrossbow, usesThrown) = GetOrCacheRole(character);
            Equipment eq = new Equipment(Equipment.EquipmentType.Battle);
            Equipment original = GetOriginalEquipment(character);   // ADD THIS
            int troopTier = System.Math.Max(0, System.Math.Min(4, (int)character.Tier + RollOutfitJitter(d)));

            SetSlot(eq, EquipmentIndex.Body, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.BodyArmor, culture, minTier, maxTier), minTier, maxTier, d, troopTier));
            SetSlot(eq, EquipmentIndex.Head, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.HeadArmor, culture, minTier, maxTier), minTier, maxTier, d, troopTier));
            SetSlot(eq, EquipmentIndex.Leg, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.LegArmor, culture, minTier, maxTier), minTier, maxTier, d, troopTier));
            SetSlot(eq, EquipmentIndex.Gloves, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.HandArmor, culture, minTier, maxTier), minTier, maxTier, d, troopTier));
            SetSlot(eq, EquipmentIndex.Cape, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.Cape, culture, minTier, maxTier), minTier, maxTier, d, troopTier));



            if (isCavalry)
            {
                var oneHanded = HasWeaponSkill(character, ItemObject.ItemTypeEnum.OneHandedWeapon)
                    ? GetItems(ItemObject.ItemTypeEnum.OneHandedWeapon, culture, minTier, maxTier) : new List<ItemObject>();
                var polearm = HasWeaponSkill(character, ItemObject.ItemTypeEnum.Polearm)
                    ? GetItems(ItemObject.ItemTypeEnum.Polearm, culture, minTier, maxTier) : new List<ItemObject>();
                var shields = GetItems(ItemObject.ItemTypeEnum.Shield, culture, minTier, maxTier);
                var thrown = usesThrown && HasWeaponSkill(character, ItemObject.ItemTypeEnum.Thrown)
                    ? GetItems(ItemObject.ItemTypeEnum.Thrown, culture, minTier, maxTier) : new List<ItemObject>();
                var bows = usesBow && HasWeaponSkill(character, ItemObject.ItemTypeEnum.Bow)
                    ? GetItems(ItemObject.ItemTypeEnum.Bow, culture, minTier, maxTier) : new List<ItemObject>();
                var Canhorse = GetItems(ItemObject.ItemTypeEnum.Horse, culture, minTier, maxTier)
                    .Where(h => h.IsMountable).ToList();
                var Canhorseharn = HasWeaponSkill(character, ItemObject.ItemTypeEnum.HorseHarness)
                ? GetItems(ItemObject.ItemTypeEnum.HorseHarness, culture, minTier, maxTier) : new List<ItemObject>();
                var arrows = GetItems(ItemObject.ItemTypeEnum.Arrows, culture, minTier, maxTier);
                bool canPolearm = polearm.Count > 0;
                bool canOneHanded = oneHanded.Count > 0;
                bool canBow = bows.Count > 0;

                if (canBow)
                {
                    SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(bows, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(arrows, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(arrows, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon3, PickRandomWeighted(oneHanded, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Horse, PickRandomWeighted(Canhorse, minTier, maxTier, d, troopTier), original);
                    SetSlot(eq, EquipmentIndex.HorseHarness, PickHorseHarness(culture, minTier, maxTier, d, troopTier));
                    if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                }
                else if (canPolearm)
                {
                    SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(polearm, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(shields, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(oneHanded, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Horse, PickRandomWeighted(Canhorse, minTier, maxTier, d, troopTier), original);
                    SetSlot(eq, EquipmentIndex.HorseHarness, PickHorseHarness(culture, minTier, maxTier, d, troopTier));
                    if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                }
                else if (canOneHanded && usesThrown)
                {
                    SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(oneHanded, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(shields, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(polearm, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon3, PickRandomWeighted(thrown, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Horse, PickRandomWeighted(Canhorse, minTier, maxTier, d, troopTier), original);
                    SetSlot(eq, EquipmentIndex.HorseHarness, PickHorseHarness(culture, minTier, maxTier, d, troopTier));
                    if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                }
                else
                {
                    SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.OneHandedWeapon, culture, minTier, maxTier), minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.Shield, culture, minTier, maxTier), minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.OneHandedWeapon, culture, minTier, maxTier), minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Horse, PickRandomWeighted(Canhorse, minTier, maxTier, d, troopTier), original);
                    SetSlot(eq, EquipmentIndex.HorseHarness, PickHorseHarness(culture, minTier, maxTier, d, troopTier));
                    if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                }
            }

            else if (isRanged)
            {
                // Archers: guaranteed 1 bow + 2 arrow stacks + 1 melee weapon — no fallback to crossbow/thrown.
                var bows = usesBow && HasWeaponSkill(character, ItemObject.ItemTypeEnum.Bow)
                    ? GetItems(ItemObject.ItemTypeEnum.Bow, culture, minTier, maxTier) : new List<ItemObject>();
                var arrows = GetItems(ItemObject.ItemTypeEnum.Arrows, culture, minTier, maxTier);
                var melee = HasWeaponSkill(character, ItemObject.ItemTypeEnum.OneHandedWeapon)
                    ? GetItems(ItemObject.ItemTypeEnum.OneHandedWeapon, culture, minTier, maxTier) : new List<ItemObject>();
                var crossbows = usesCrossbow && HasWeaponSkill(character, ItemObject.ItemTypeEnum.Crossbow)
                    ? GetItems(ItemObject.ItemTypeEnum.Crossbow, culture, minTier, maxTier) : new List<ItemObject>();
                var thrown = usesThrown && HasWeaponSkill(character, ItemObject.ItemTypeEnum.Thrown)
                    ? GetItems(ItemObject.ItemTypeEnum.Thrown, culture, minTier, maxTier) : new List<ItemObject>();
                var bolts = GetItems(ItemObject.ItemTypeEnum.Bolts, culture, minTier, maxTier);

                bool canBow = bows.Count > 0;
                bool canCross = crossbows.Count > 0;
                bool canThrows = thrown.Count > 0;
                if (canBow)
                {
                    SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(bows, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(arrows, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(arrows, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon3, PickRandomWeighted(melee, minTier, maxTier, d, troopTier));
                    if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                }
                else if (canCross)
                {
                    SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(crossbows, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(bolts, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(bolts, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon3, PickRandomWeighted(melee, minTier, maxTier, d, troopTier));
                    if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                }

                else if (canThrows)
                {
                    SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(melee, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(GetItems(ItemObject.ItemTypeEnum.Shield, culture, minTier, maxTier), minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(thrown, minTier, maxTier, d, troopTier));
                    SetSlot(eq, EquipmentIndex.Weapon3, PickRandomWeighted(thrown, minTier, maxTier, d, troopTier));
                    if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                }
            }

            else
            {
                var oneHanded = HasWeaponSkill(character, ItemObject.ItemTypeEnum.OneHandedWeapon)
                    ? GetItems(ItemObject.ItemTypeEnum.OneHandedWeapon, culture, minTier, maxTier) : new List<ItemObject>();
                var twoHanded = HasWeaponSkill(character, ItemObject.ItemTypeEnum.TwoHandedWeapon)
                    ? GetItems(ItemObject.ItemTypeEnum.TwoHandedWeapon, culture, minTier, maxTier) : new List<ItemObject>();
                var polearm = HasWeaponSkill(character, ItemObject.ItemTypeEnum.Polearm)
                    ? GetItems(ItemObject.ItemTypeEnum.Polearm, culture, minTier, maxTier) : new List<ItemObject>();
                var shields = GetItems(ItemObject.ItemTypeEnum.Shield, culture, minTier, maxTier);

                int preferredStyle = GetPreferredMeleeStyle(character);
                var styles = new List<int>();
                if (preferredStyle == 0 && oneHanded.Count > 0) styles.Add(0);
                else if (preferredStyle == 1 && twoHanded.Count > 0) styles.Add(1);
                else if (preferredStyle == 2 && polearm.Count > 0) styles.Add(2);

                if (styles.Count == 0)
                {
                    if (oneHanded.Count > 0) styles.Add(0);
                    if (twoHanded.Count > 0) styles.Add(1);
                    if (polearm.Count > 0) styles.Add(2);
                }

                if (styles.Count > 0)
                {
                    int roll = styles[MBRandom.RandomInt(0, styles.Count)];
                    if (roll == 0)
                    {
                        SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(oneHanded, minTier, maxTier, d, troopTier));
                        SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(shields, minTier, maxTier, d, troopTier));
                        SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(oneHanded, minTier, maxTier, d, troopTier));
                        if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                    }
                    else if (roll == 1)
                    {
                        SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(twoHanded, minTier, maxTier, d, troopTier));
                        SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(oneHanded, minTier, maxTier, d, troopTier));
                        if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                    }
                    else
                    {
                        SetSlot(eq, EquipmentIndex.Weapon0, PickRandomWeighted(polearm, minTier, maxTier, d, troopTier));
                        SetSlot(eq, EquipmentIndex.Weapon1, PickRandomWeighted(oneHanded, minTier, maxTier, d, troopTier));
                        SetSlot(eq, EquipmentIndex.Weapon2, PickRandomWeighted(shields, minTier, maxTier, d, troopTier));
                        if (VerboseEquipLog) BanditLog.Log($"AssignFromPool:. {character.StringId} culture={culture} tier=[{minTier}-{maxTier}]");
                    }
                }
            }
            // خانات فارغة تأخذ معدات الجندي الأصلية
            foreach (var idx in new[] { EquipmentIndex.Head, EquipmentIndex.Body, EquipmentIndex.Leg, EquipmentIndex.Gloves })
                if (eq[idx].IsEmpty && !original[idx].IsEmpty) eq[idx] = original[idx];

            if (eq[EquipmentIndex.Weapon0].IsEmpty)
                for (var w = EquipmentIndex.Weapon0; w <= EquipmentIndex.Weapon3; w++)
                    eq[w] = original[w];
            return eq;
        }
    }
}