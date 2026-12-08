using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;

namespace BetterBandits
{
    // Randomized real-item loot source for the Bandit Battle Plunder system.
    //
    // Draws RANDOM, guaranteed-valid items live from the loaded item roster —
    // never a hardcoded StringId list (those drift between game versions and
    // silently resolve to null). Lightly biased toward the bandit culture's
    // kingdom gear. This is what fills the plunder cache after a win.
    public static class BanditLootRegistry
    {
        // Cached once: every "lootable" item in the game (weapons / armor /
        // shields, low-to-mid tier, sane value). Item defs are global and
        // never change mid-session, so a static cache is safe here.
        //
        // Split into two pools:
        //  - _masterGearCache: common pool, value <= RareValueFloor
        //  - _rareGearCache:   rare pool,   RareValueFloor < value <= 7000
        private static List<ItemObject> _masterGearCache;
        private static List<ItemObject> _rareGearCache;

        // Value above which an item is considered a "rare" drop.
        private const int RareValueFloor = 4000;

        // Chance (out of 100) that any single loot slot rolls into the rare
        // pool instead of the common pool.
        private const int RareRollPercent = 1;

        // Item categories that count as "gear" (weapons / armor / shields).
        private static bool IsGearType(ItemObject.ItemTypeEnum t)
        {
            switch (t)
            {
                case ItemObject.ItemTypeEnum.OneHandedWeapon:
                case ItemObject.ItemTypeEnum.TwoHandedWeapon:
                case ItemObject.ItemTypeEnum.Polearm:
                case ItemObject.ItemTypeEnum.Bow:
                case ItemObject.ItemTypeEnum.Crossbow:
                case ItemObject.ItemTypeEnum.Thrown:
                case ItemObject.ItemTypeEnum.Arrows:
                case ItemObject.ItemTypeEnum.Bolts:
                case ItemObject.ItemTypeEnum.Shield:
                case ItemObject.ItemTypeEnum.HeadArmor:
                case ItemObject.ItemTypeEnum.BodyArmor:
                case ItemObject.ItemTypeEnum.LegArmor:
                case ItemObject.ItemTypeEnum.HandArmor:
                case ItemObject.ItemTypeEnum.Cape:
                case ItemObject.ItemTypeEnum.HorseHarness:
                case ItemObject.ItemTypeEnum.Horse:
                case ItemObject.ItemTypeEnum.Goods:
                    return true;
                default:
                    return false; // horses, banners, goods, food, etc.
            }
        }

        private static bool IsLootableGear(ItemObject item)
        {
            if (item == null || item.Name == null) return false;
            if (!IsGearType(item.ItemType)) return false;
            if (item.Tierf > 4f) return false;
            if (item.Value < 10 || item.Value > 7000) return false;

            // them "Noble ..." (e.g. "Noble Mail", "Noble's Cape"). Catch those too.
            if (item.Name.ToString().IndexOf("Noble", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            return true;
        }

        // Builds both the common and rare caches in a single pass over the
        // item roster. Safe to call repeatedly; only builds once.
        private static void BuildGearCaches()
        {
            if (_masterGearCache != null) return;
            var common = new List<ItemObject>();
            var rare = new List<ItemObject>();
            var all = MBObjectManager.Instance?.GetObjectTypeList<ItemObject>();
            if (all != null)
                foreach (var item in all)
                {
                    if (!IsLootableGear(item)) continue;
                    if (item.Value > RareValueFloor) rare.Add(item);
                    else common.Add(item);
                }
            _masterGearCache = common;
            _rareGearCache = rare;
        }

        private static List<ItemObject> MasterGearPool()
        {
            BuildGearCaches();
            return _masterGearCache;
        }

        private static List<ItemObject> RareGearPool()
        {
            BuildGearCaches();
            return _rareGearCache;
        }

        // Vanilla bandit culture -> the kingdom culture whose gear best fits it,
        // so randomized loot still reads thematic. null = neutral mix.
        private static string ItemCultureFor(string banditCultureId)
        {
            switch (banditCultureId)
            {
                case "forest_bandits": return "battania";
                case "mountain_bandits":
                case "sea_raiders": return "sturgia";
                case "steppe_bandits": return "khuzait";
                case "desert_bandits": return "aserai";
                default: return null; // looters, etc.
            }
        }

        // Returns up to `count` RANDOM, valid, in-game items as bandit loot.
        // Each individual slot has a RareRollPercent% chance to be upgraded
        // to a rare item (value in (RareValueFloor, 7000]) instead of drawing
        // from the common (<= RareValueFloor) pool.
        // Never throws; returns an empty list if the item roster isn't ready.
        public static List<ItemObject> GetRandomGearPool(string cultureId, int count)
        {
            var result = new List<ItemObject>();
            if (count <= 0) return result;
            var master = MasterGearPool();
            var rare = RareGearPool();
            if (master.Count == 0) return result;

            // Culture-biased candidate set (kingdom gear + neutral items).
            // If that comes out too thin to draw from, use the whole pool.
            string want = ItemCultureFor(cultureId);
            List<ItemObject> candidates;
            if (want != null)
            {
                candidates = new List<ItemObject>();
                foreach (var item in master)
                {
                    string cid = item.Culture != null ? item.Culture.StringId : null;
                    if (cid == want || cid == null) candidates.Add(item);
                }
                if (candidates.Count < count * 3) candidates = master;
            }
            else
            {
                candidates = master;
            }

            // Partial Fisher-Yates over a copy: `count` distinct random draws
            // from the common pool, with each slot independently eligible for
            // a rare upgrade.
            var pool = new List<ItemObject>(candidates);
            int take = count < pool.Count ? count : pool.Count;
            for (int i = 0; i < take; i++)
            {
                // 1% chance (per slot) to upgrade this drop to the rare pool.
                if (rare.Count > 0 && MBRandom.RandomInt(100) < RareRollPercent)
                {
                    result.Add(rare[MBRandom.RandomInt(rare.Count)]);
                    continue;
                }

                int j = i + MBRandom.RandomInt(pool.Count - i);
                ItemObject tmp = pool[i]; pool[i] = pool[j]; pool[j] = tmp;
                result.Add(pool[i]);
            }
            return result;
        }

        // ─────────────── luck: better-tier gear (tier 1..6) ───────────────

        // Cached pool of all gear items grouped by tier (1..6) — used by the
        // "lucky find" upgrade, which can reach higher tiers than bandits wear.
        private static Dictionary<int, List<ItemObject>> _tierPools;

        private static int TierOf(ItemObject item)
        {
            string t = item.Tier.ToString();            // e.g. "Tier3"
            int n;
            if (t.StartsWith("Tier") && t.Length > 4 && int.TryParse(t.Substring(4), out n))
                return n;
            return 0;
        }

        private static Dictionary<int, List<ItemObject>> TierPools()
        {
            if (_tierPools != null) return _tierPools;
            var pools = new Dictionary<int, List<ItemObject>>();
            for (int t = 1; t <= 6; t++) pools[t] = new List<ItemObject>();
            var all = MBObjectManager.Instance?.GetObjectTypeList<ItemObject>();
            if (all != null)
                foreach (var item in all)
                {
                    if (item == null || item.Name == null || !IsGearType(item.ItemType)) continue;
                    if (item.Value < 10) continue;
                    int tier = TierOf(item);
                    if (tier >= 1 && tier <= 6) pools[tier].Add(item);
                }
            _tierPools = pools;
            return pools;
        }

        // A random real gear item of the given tier (1..6), or null if none.
        public static ItemObject GetRandomItemOfTier(int tier)
        {
            if (tier < 1 || tier > 6) return null;
            var list = TierPools()[tier];
            if (list.Count == 0) return null;
            return list[MBRandom.RandomInt(list.Count)];
        }
    }
}
