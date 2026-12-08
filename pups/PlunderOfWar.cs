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
        public static void AwardPlunder(MobileParty winner, List<DefeatedBandit> defeated)
        {
            try
            {
                if (winner == null) return;

                var report = new PlunderReport();

                var s = BetterBanditsSettings.Instance;
                bool plunderEligible = s != null && s.ModEnabled && s.EnablePlunderSystem
                    && s.GetDifficulty() != BanditDifficulty.Default
                    && defeated != null && defeated.Count > 0;

                int goldAwarded = 0, gearAwarded = 0;

                if (plunderEligible)
                {
                    int totalTroops = 0;
                    foreach (var d in defeated) totalTroops += d.TroopCount;

                    if (totalTroops > 0)
                    {
                        double strength = PartyStrength(totalTroops);

                        report.Flavor = VictoryFlavor(strength);

                        int bonusGold = PartyGold(totalTroops, strength, s.GetDifficulty());
                        if (bonusGold > 0 && Hero.MainHero != null)
                        {
                            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, bonusGold, false);
                            report.Gold += bonusGold;
                            goldAwarded += bonusGold;
                        }

                        double gearChance = GearChanceForDifficulty(s.GetDifficulty(), strength);
                        if (Rng.NextDouble() < gearChance)
                        {
                            int gearCount = GearCountForDifficulty(s.GetDifficulty(), strength);
                            var pool = BuildBattleGearPool(defeated);
                            pool = CapByDifficulty(pool, s.GetDifficulty());
                            for (int i = 0; i < gearCount && pool.Count > 0; i++)
                            {
                                int idx = Rng.Next(pool.Count);
                                ItemObject item = pool[idx];
                                pool.RemoveAt(idx);

                                ItemObject lucky = RollLuckyUpgrade(s.GetDifficulty(), strength);
                                if (lucky != null) item = lucky;

                                winner.ItemRoster?.AddToCounts(item, 1);
                                gearAwarded++;
                                report.Gear.Add(new Award
                                {
                                    Name = item.Name?.ToString() ?? BBText.S("bb_plunder_wargear", "War Gear"),
                                    Desc = DescribeItem(item),
                                    Category = CategoryOf(item.ItemType),
                                    Item = item
                                });
                            }
                        }
                    }
                }

                bool gotAnything = report.Gold > 0 || report.Gear.Count > 0;
                if (gotAnything && (s == null || s.ShowPlunderNotification))
                    ShowPlunderPopup(report);

                Debug.Print("[BetterBandits] BanditPlunder: awarded " + goldAwarded
                    + "g, " + gearAwarded + " gear");
            }
            catch (Exception ex)
            {
                Debug.Print("[BetterBandits] BanditPlunder.AwardPlunder fail: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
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
                var s = BetterBanditsSettings.Instance;
                if (s == null || !s.ModEnabled || !s.EnablePlunderSystem || defenderCount <= 0) return 0;
                if (s.GetDifficulty() == BanditDifficulty.Default) return 0; // Default = plunder off
                double strength = PartyStrength(defenderCount);
                return PartyGold(defenderCount, strength, s.GetDifficulty());
            }
            catch (Exception ex)
            {
                Debug.Print("[BetterBandits] EstimatePlunder fail: "
                    + ex.GetType().Name + ": " + ex.Message);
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