using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace BetterBandits
{
    // Plunder of War: the reward the player earns after beating bandits in battle
    // (scaled gold + randomized gear). This is the partial part of BanditPlunder
    // that handles the award math and gear selection. The bounty logic, shared
    // descriptions and the popup live in fixLoot.cs.
    public static partial class BanditPlunder
    {
        // Awards the regular plunder roll (gold + gear) for a won battle.
        public static void AwardPlunder(
            MobileParty winner,
            List<DefeatedBandit> defeated)
        {
            try
            {
                var settings = BetterBanditsSettings.Instance;

                if (winner == null ||
                    settings == null ||
                    !settings.ModEnabled ||
                    !settings.EnablePlunderSystem ||
                    settings.GetDifficulty() == BanditDifficulty.Default ||
                    defeated == null ||
                    defeated.Count == 0)
                {
                    return;
                }

                int totalTroops = 0;

                foreach (var bandit in defeated)
                {
                    if (bandit.TroopCount > 0)
                        totalTroops += bandit.TroopCount;
                }

                if (totalTroops <= 0)
                    return;

                BanditDifficulty difficulty = settings.GetDifficulty();
                double strength = PartyStrength(totalTroops);

                var report = new PlunderReport
                {
                    Flavor = VictoryFlavor(strength)
                };

                int goldAwarded = 0;
                int gearAwarded = 0;

                // Apply the existing MCM coin multiplier.
                int bonusGold = CalculatePlunderGold(
                    totalTroops,
                    strength,
                    difficulty,
                    settings.CoinDropMultiplier);

                if (bonusGold > 0 && Hero.MainHero != null)
                {
                    GiveGoldAction.ApplyBetweenCharacters(
                        null,
                        Hero.MainHero,
                        bonusGold,
                        false);

                    report.Gold = bonusGold;
                    goldAwarded = bonusGold;
                }

                int maxGear;
                int maxTier;
                int maxValue;
                double gearChance;
                double rareChance;

                GetPlunderDifficultyRules(
                    difficulty,
                    out maxGear,
                    out maxTier,
                    out maxValue,
                    out gearChance,
                    out rareChance);

                // A small group should not produce a huge equipment reward.
                // At most one equipment item per two bandits, rounded up.
                int countBasedLimit = (totalTroops / 2) + (totalTroops % 2);

                maxGear = Math.Min(maxGear, countBasedLimit);

                // Hard safety limit for this regular plunder award.
                maxGear = Math.Min(maxGear, 15);

                if (maxGear > 0 &&
                    winner.ItemRoster != null &&
                    Rng.NextDouble() < gearChance)
                {
                    List<ItemObject> sourcePool =
                        BuildBattleGearPool(defeated);

                    var commonPool = new List<ItemObject>();
                    var rarePool = new List<ItemObject>();

                    if (sourcePool != null)
                    {
                        foreach (ItemObject item in sourcePool)
                        {
                            if (!IsValidPlunderEquipment(
                                    item,
                                    maxTier,
                                    maxValue))
                            {
                                continue;
                            }

                            // The upper tier for this difficulty is rare.
                            bool rare = item.Tierf >= maxTier - 1f;

                            List<ItemObject> target =
                                rare ? rarePool : commonPool;

                            if (!target.Contains(item))
                                target.Add(item);
                        }
                    }

                    int desiredCount = Rng.Next(1, maxGear + 1);

                    for (int i = 0;
                         i < desiredCount && gearAwarded < 15;
                         i++)
                    {
                        bool rollRare = Rng.NextDouble() < rareChance;

                        List<ItemObject> selectedPool;

                        if (rollRare && rarePool.Count > 0)
                        {
                            selectedPool = rarePool;
                        }
                        else if (commonPool.Count > 0)
                        {
                            selectedPool = commonPool;
                        }
                        else
                        {
                            // Do not award a rare item on a failed rare roll.
                            // An empty eligible pool can therefore give fewer items.
                            continue;
                        }

                        int index = Rng.Next(selectedPool.Count);
                        ItemObject item = selectedPool[index];

                        // No duplicate item from this pool in the same report.
                        selectedPool.RemoveAt(index);

                        winner.ItemRoster.AddToCounts(item, 1);
                        gearAwarded++;

                        report.Gear.Add(new Award
                        {
                            Name = item.Name != null
                                ? item.Name.ToString()
                                : BBText.S(
                                    "bb_plunder_wargear",
                                    "War Gear"),

                            Desc = DescribeItem(item),
                            Category = CategoryOf(item.ItemType),
                            Item = item
                        });
                    }
                }

                bool gotAnything =
                    report.Gold > 0 ||
                    report.Gear.Count > 0;

                if (gotAnything && settings.ShowPlunderNotification)
                    ShowPlunderPopup(report);

                BanditLog.Log(
                    "[Plunder] difficulty=" + difficulty +
                    ", troops=" + totalTroops +
                    ", gold=" + goldAwarded +
                    ", gear=" + gearAwarded +
                    ", maxGear=" + maxGear);

                Debug.Print(
                    "[BetterBandits] BanditPlunder: awarded " +
                    goldAwarded + "g, " +
                    gearAwarded + " gear");
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Plunder] AwardPlunder failed: " + ex);

                Debug.Print(
                    "[BetterBandits] BanditPlunder.AwardPlunder fail: " +
                    ex.GetType().Name + ": " + ex.Message);
            }
        }
        private static void GetPlunderDifficultyRules(
            BanditDifficulty difficulty,
            out int maxGear,
            out int maxTier,
            out int maxValue,
            out double gearChance,
            out double rareChance)
        {
            switch (difficulty)
            {
                case BanditDifficulty.Easy:
                    maxGear = 4;
                    maxTier = 2;
                    maxValue = 5000;
                    gearChance = 0.50;
                    rareChance = 0.04;
                    break;

                case BanditDifficulty.Medium:
                    maxGear = 8;
                    maxTier = 3;
                    maxValue = 12000;
                    gearChance = 0.65;
                    rareChance = 0.09;
                    break;

                case BanditDifficulty.Hard:
                    maxGear = 15;
                    maxTier = 4;
                    maxValue = 20000;
                    gearChance = 0.80;
                    rareChance = 0.14;
                    break;

                default:
                    maxGear = 0;
                    maxTier = 0;
                    maxValue = 0;
                    gearChance = 0.0;
                    rareChance = 0.0;
                    break;
            }

            var settings = BetterBanditsSettings.Instance;

            if (settings != null)
            {
                // The MCM percentages scale the difficulty's base chances.
                double gearMultiplier =
                    Math.Max(0, settings.PlunderGearChancePercent) / 100.0;

                double rareMultiplier =
                    Math.Max(0, settings.PlunderRareChancePercent) / 100.0;

                gearChance = Clamp01(gearChance * gearMultiplier);
                rareChance = Clamp01(rareChance * rareMultiplier);

                int userLimit = Math.Max(
                    0,
                    Math.Min(15, settings.PlunderMaxEquipment));

                // The user can lower the limit, but not exceed either
                // the difficulty limit or the absolute limit of 15.
                maxGear = Math.Min(maxGear, userLimit);
            }

            maxGear = Math.Max(0, Math.Min(15, maxGear));
        }

        private static bool IsValidPlunderEquipment(
            ItemObject item,
            int maxTier,
            int maxValue)
        {
            if (item == null ||
                item.Name == null ||
                item.Value <= 0 ||
                item.Value > maxValue ||
                item.Tierf > maxTier ||
                !IsLootableItem(item))
            {
                return false;
            }

            switch (item.ItemType)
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
                case ItemObject.ItemTypeEnum.Horse:
                case ItemObject.ItemTypeEnum.HorseHarness:
                    return true;

                default:
                    return false;
            }
        }

        private static int CalculatePlunderGold(
            int troopCount,
            double strength,
            BanditDifficulty difficulty,
            float multiplier)
        {
            if (troopCount <= 0 ||
                float.IsNaN(multiplier) ||
                float.IsInfinity(multiplier) ||
                multiplier <= 0f)
            {
                return 0;
            }

            int baseGold = PartyGold(
                troopCount,
                strength,
                difficulty);

            double result = baseGold * (double)multiplier;

            if (double.IsNaN(result) ||
                double.IsInfinity(result) ||
                result <= 0.0)
            {
                return 0;
            }

            if (result >= int.MaxValue)
                return int.MaxValue;

            return (int)Math.Round(result);
        }
        // Builds the loot pool from the ACTUAL gear the defeated bandit troops
        // were wearing this battle. Falls back to randomized real items only if
        // no real gear could be read.
        private static List<ItemObject> BuildBattleGearPool(List<DefeatedBandit> defeated)
        {
            var pool = new List<ItemObject>();

            foreach (var d in defeated)
            {
                CollectTroopGear(d.RepresentativeTroop, pool);

                var roster = d.SourceParty?.MemberRoster;
                if (roster != null)
                    for (int i = 0; i < roster.Count; i++)
                    {
                        var c = roster.GetCharacterAtIndex(i);
                        if (c != null && !c.IsHero) CollectTroopGear(c, pool);
                    }
            }

            if (pool.Count > 0) return pool;

            // Last resort: no real gear could be read.
            foreach (var d in defeated)
                foreach (var item in BanditLootRegistry.GetRandomGearPool(d.CultureId, 12))
                    if (!pool.Contains(item)) pool.Add(item);
            return pool;
        }

        // Adds the weapon/armor/mount items from a troop's real battle equipment
        // to the pool (deduplicated).
        private static void CollectTroopGear(CharacterObject troop, List<ItemObject> pool)
        {
            if (troop == null) return;
            try
            {
                Equipment eq = troop.FirstBattleEquipment;
                if (eq == null) return;
                foreach (ItemObject item in ExtractItems(eq))
                    if (!pool.Contains(item)) pool.Add(item);
            }
            catch { /* skip this troop's gear */ }
        }

        // Weapon, armor and mount slots. Mounts are included for the MOUNTS section.
        private static readonly EquipmentIndex[] GearSlots =
        {
            EquipmentIndex.Weapon0, EquipmentIndex.Weapon1, EquipmentIndex.Weapon2, EquipmentIndex.Weapon3,
            EquipmentIndex.Head, EquipmentIndex.Body, EquipmentIndex.Leg, EquipmentIndex.Gloves, EquipmentIndex.Cape,
            EquipmentIndex.Horse
        };

        private static List<ItemObject> ExtractItems(Equipment eq)
        {
            var items = new List<ItemObject>();
            foreach (var slot in GearSlots)
            {
                var element = eq[slot];
                if (element.Item != null) items.Add(element.Item);
            }
            return items;
        }

        // Pre-battle estimate of the coin reward. Same formula as AwardPlunder,
        // but awards nothing.
        public static int EstimatePlunder(int defenderCount)
        {
            try
            {
                var settings = BetterBanditsSettings.Instance;

                if (settings == null ||
                    !settings.ModEnabled ||
                    !settings.EnablePlunderSystem ||
                    defenderCount <= 0 ||
                    settings.GetDifficulty() == BanditDifficulty.Default)
                {
                    return 0;
                }

                double strength = PartyStrength(defenderCount);

                return CalculatePlunderGold(
                    defenderCount,
                    strength,
                    settings.GetDifficulty(),
                    settings.CoinDropMultiplier);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[Plunder] EstimatePlunder failed: " + ex);

                return 0;
            }
        }
        // Party strength on a 0.5 .. 2.5 scale: grows with the bandit age factor
        // and with the number of troops defeated.
        private static double PartyStrength(int totalTroops)
        {
            double ageFactor = BanditPowerBehavior.PowerFactor();
            double partyFactor = Clamp01(totalTroops / 80.0);
            return 0.5 + ageFactor * 0.5 + partyFactor * 1.0;
        }

        // Base gold comes from party size and strength. The difficulty adds a
        // percentage bonus on top.
        private static int PartyGold(int totalTroops, double strength, BanditDifficulty d)
        {
            double baseGold = totalTroops * 15.0 * strength;
            return (int)Math.Round(baseGold * (1.0 + DifficultyGoldBonus(d)));
        }

        // Percentage bonus added on top of the party-based gold.
        //   Default 0%   Easy 0%   Medium +25%   Hard +50%
        private static double DifficultyGoldBonus(BanditDifficulty d)
        {
            switch (d)
            {
                case BanditDifficulty.Hard: return 0.80;
                case BanditDifficulty.Medium: return 0.45;
                case BanditDifficulty.Easy: return 0.20;
                default: return 0.0;
            }
        }

        private static double Clamp01(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);

        // Number of gear items to drop, scaled by difficulty (+1 for strong fights).
        //   Default / Easy : 1-2 (Easy 1-4)   Medium : 2-6   Hard : 2-8
        private static int GearCountForDifficulty(BanditDifficulty d, double strength)
        {
            int min, max;
            switch (d)
            {
                case BanditDifficulty.Hard: min = 2; max = 8; break;
                case BanditDifficulty.Medium: min = 2; max = 6; break;
                case BanditDifficulty.Easy: min = 1; max = 4; break;
                default: min = 1; max = 2; break; // Default
            }
            if (strength >= 1.3) max += 1;
            return min + Rng.Next(max - min + 1);
        }

        // Chance that ANY gear drops, scaled by difficulty and strength.
        private static double GearChanceForDifficulty(BanditDifficulty d, double strength)
        {
            double chance;
            switch (d)
            {
                case BanditDifficulty.Hard: chance = 0.80; break;
                case BanditDifficulty.Medium: chance = 0.60; break;
                case BanditDifficulty.Easy: chance = 0.50; break;
                default: chance = 0.70; break; // Default
            }
            return Clamp01(chance + (strength - 1.0) * 0.10);
        }

        // Chance that a single gear drop is upgraded to a better-tier item.
        private static double LuckChance(BanditDifficulty d, double strength)
        {
            double luck;
            switch (d)
            {
                case BanditDifficulty.Hard: luck = 0.30; break;
                case BanditDifficulty.Medium: luck = 0.20; break;
                case BanditDifficulty.Easy: luck = 0.12; break;
                default: luck = 0.00; break; // Default (plunder is off anyway)
            }
            return Clamp01(luck + (strength - 1.0) * 0.10);
        }

        // Value/tier ceiling for gear drops. Never starves the drop: if every
        // item is over the cap, the original pool is returned unchanged.
        private static List<ItemObject> CapByDifficulty(List<ItemObject> pool, BanditDifficulty d)
        {
            int cap;
            switch (d)
            {
                case BanditDifficulty.Hard: cap = 7000; break;
                case BanditDifficulty.Medium: cap = 4000; break;
                default: cap = 2000; break; // Easy (Default = plunder off)
            }
            int maxTier = MaxTierForDifficulty(d);
            var result = new List<ItemObject>();
            foreach (var item in pool)
            {
                if (item == null) continue;
                bool overCap = item.Value > cap || item.Tierf > maxTier;
                if (!overCap) { result.Add(item); continue; }
                if (d == BanditDifficulty.Hard && Rng.NextDouble() < 0.25) result.Add(item); // lucky rich find
            }
            return result.Count > 0 ? result : pool;
        }

        // Highest gear tier allowed: Easy 4 / Medium 5 / Hard 6.
        private static int MaxTierForDifficulty(BanditDifficulty d)
        {
            switch (d)
            {
                case BanditDifficulty.Hard: return 6;
                case BanditDifficulty.Medium: return 5;
                case BanditDifficulty.Easy: return 4;
                default: return 3;
            }
        }

        // On a lucky roll, returns a better-tier item (tier 3..6, weighted low);
        // otherwise null (keep the bandit's real gear).
        private static ItemObject RollLuckyUpgrade(BanditDifficulty d, double strength)
        {
            if (Rng.NextDouble() >= LuckChance(d, strength)) return null;
            double r = Rng.NextDouble();
            int tier = r < 0.45 ? 3 : (r < 0.75 ? 4 : (r < 0.92 ? 5 : 6));
            int maxTier = MaxTierForDifficulty(d);
            if (tier > maxTier) tier = maxTier;
            return BanditLootRegistry.GetRandomItemOfTier(tier);
        }

        // One-line flavor sized to how hard the battle was.
        private static string VictoryFlavor(double strength)
        {
            if (strength >= 1.8) return BBText.S("bb_flavor_crushing", "A crushing victory over a fearsome host.");
            if (strength >= 1.2) return BBText.S("bb_flavor_hard", "A hard-won battle against a real threat.");
            if (strength >= 0.8) return BBText.S("bb_flavor_clean", "A clean sweep of the outlaws.");
            return BBText.S("bb_flavor_brief", "A brief skirmish, quickly settled.");
        }
    }
}