using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace BetterBandits
{
    // Shared BanditPlunder code: bounty rewards, item descriptions and the
    // "Plunder of War" popup. The Plunder of War award math lives in
    // PlunderOfWar.cs (same partial class).
    //
    // A defeated bandit party is described by a DefeatedBandit: its culture,
    // its troop count at battle start, the MobileParty and a representative troop.
    public struct DefeatedBandit
    {
        public string CultureId;
        public int TroopCount;
        public MobileParty SourceParty;
        public CharacterObject RepresentativeTroop;
    }

    public static partial class BanditPlunder
    {

        private static string DescribeItem(ItemObject item)
        {
            if (item == null) return null;
            var sb = new StringBuilder();
            sb.Append(FriendlyType(item.ItemType));
            string tier = TierLabel(item);
            if (!string.IsNullOrEmpty(tier)) sb.Append(", ").Append(tier);
            if (item.Value > 0)
                sb.Append(", ").Append(Loc.T("bb_worth", "worth {VALUE} denars", "VALUE", item.Value.ToString("N0")));
            return sb.ToString();
        }

        private static string TierLabel(ItemObject item)
        {
            string t = item.Tier.ToString();
            if (t.StartsWith("Tier") && t.Length > 4)
                return Loc.T("bb_tier", "Tier {N}", "N", t.Substring(4));
            return null;
        }

        private static string FriendlyType(ItemObject.ItemTypeEnum t)
        {
            switch (t)
            {
                case ItemObject.ItemTypeEnum.OneHandedWeapon: return Loc.T("bb_type_1h", "One-Handed Weapon");
                case ItemObject.ItemTypeEnum.TwoHandedWeapon: return Loc.T("bb_type_2h", "Two-Handed Weapon");
                case ItemObject.ItemTypeEnum.Polearm: return Loc.T("bb_type_polearm", "Polearm");
                case ItemObject.ItemTypeEnum.Bow: return Loc.T("bb_type_bow", "Bow");
                case ItemObject.ItemTypeEnum.Crossbow: return Loc.T("bb_type_crossbow", "Crossbow");
                case ItemObject.ItemTypeEnum.Thrown: return Loc.T("bb_type_thrown", "Thrown Weapon");
                case ItemObject.ItemTypeEnum.Arrows: return Loc.T("bb_type_arrows", "Arrows");
                case ItemObject.ItemTypeEnum.Bolts: return Loc.T("bb_type_bolts", "Bolts");
                case ItemObject.ItemTypeEnum.Shield: return Loc.T("bb_type_shield", "Shield");
                case ItemObject.ItemTypeEnum.HeadArmor: return Loc.T("bb_type_helmet", "Helmet");
                case ItemObject.ItemTypeEnum.BodyArmor: return Loc.T("bb_type_body", "Body Armor");
                case ItemObject.ItemTypeEnum.LegArmor: return Loc.T("bb_type_boots", "Boots");
                case ItemObject.ItemTypeEnum.HandArmor: return Loc.T("bb_type_gloves", "Gloves");
                case ItemObject.ItemTypeEnum.Cape: return Loc.T("bb_type_cape", "Cape");
                case ItemObject.ItemTypeEnum.Horse: return Loc.T("bb_type_mount", "Mount");
                case ItemObject.ItemTypeEnum.HorseHarness: return Loc.T("bb_type_harness", "Horse Harness");
                default: return Loc.T("bb_war_gear", "War Gear");
            }
        }
        private static readonly Random Rng = new Random();

        private static int _pendingBountyGold;
        private static readonly List<ItemObject> _pendingBountyItems = new List<ItemObject>();

        // Technical items from other mods (e.g. Dismemberment Plus "DP..." items) are never loot.
        // Items from other mods (e.g. Dismemberment Plus) are never loot.
        private const string ProblemModId = "DismembermentPlus";
        private static bool? _problemModActive;

        public static bool IsLootableItem(ItemObject item)
        {
            if (item == null) return false;

            if (_problemModActive == null)
                _problemModActive = XmlLoader.IsModuleEnabled(ProblemModId);

            if (_problemModActive == false) return true;

            // ملف DPhuman_body.xml (بدون dp في الـ id)
            if (item.ItemType == ItemObject.ItemTypeEnum.Invalid) return false;
            if (item.Weight <= 0f) return false;

            // باقي ملفات المود (فيها dp)
            string id = item.StringId ?? "";
            if (id.IndexOf("dp_", StringComparison.OrdinalIgnoreCase) >= 0) return false;

            return true;
        }

        public static void QueueBountyReward(int gold, IEnumerable<ItemObject> items)
        {
            _pendingBountyGold += gold;
            if (items == null) return;
            foreach (var it in items)
                if (IsLootableItem(it)) _pendingBountyItems.Add(it);
        }

        // A single awarded item with a short descriptor for the popup.
        private struct Award
        {
            public string Name;
            public string Desc;
            public string Category;
            public ItemObject Item;
        }

        // Everything won from one battle, for the popup.
        private sealed class PlunderReport
        {
            public int Gold;
            public int BountyGold;
            public bool IsBounty;
            public string Flavor;
            public readonly List<Award> Gear = new List<Award>();
        }

        // Pays out queued bounty gold/items immediately and independently.
        // Called directly by BanditBountyBehavior after QueueBountyReward.
        public static void AwardPendingBounty(string locationName = null, bool sold = false)
        {
            try
            {
                if (_pendingBountyGold <= 0 && _pendingBountyItems.Count == 0) return;
                if (Hero.MainHero == null) return;

                var report = new PlunderReport { IsBounty = true };

                if (_pendingBountyGold > 0)
                {
                    GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, _pendingBountyGold, false);
                    report.Gold += _pendingBountyGold;
                    report.BountyGold = _pendingBountyGold;
                }

                foreach (var item in _pendingBountyItems)
                {
                    MobileParty.MainParty?.ItemRoster?.AddToCounts(item, 1);
                    report.Gear.Add(new Award
                    {
                        Name = item.Name?.ToString() ?? Loc.T("bb_war_gear", "War Gear"),
                        Desc = DescribeItem(item),
                        Category = "BOUNTY REWARD",   // يبقى مفتاح داخلي، لا تترجمه هنا
                        Item = item
                    });
                }

                _pendingBountyGold = 0;
                _pendingBountyItems.Clear();
                report.Flavor = sold
                    ? Loc.T("bb_flavor_bounty_sold", "The bounty for the captured bandit leader has been paid in {LOCATION}.", "LOCATION", locationName ?? "town")
                    : (!string.IsNullOrEmpty(locationName)
                        ? Loc.T("bb_flavor_bounty_near", "The wanted party was run down near {LOCATION}.", "LOCATION", locationName)
                        : Loc.T("bb_flavor_bounty_done", "The wanted party has been dealt with."));


                var s = BetterBanditsSettings.Instance;


                Debug.Print("[BetterBandits] BanditPlunder: awarded bounty "
                    + report.BountyGold + "g, " + report.Gear.Count + " gear, near " + (locationName ?? "unknown"));
            }
            catch (Exception ex)
            {
                Debug.Print("[BetterBandits] BanditPlunder.AwardPendingBounty fail: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }


        private static string CategoryLabel(string cat)
        {
            switch (cat)
            {
                case "BOUNTY REWARD": return Loc.T("bb_cat_bounty", "BOUNTY REWARD");
                case "WEAPONS": return Loc.T("bb_cat_weapons", "WEAPONS");
                case "AMMUNITION": return Loc.T("bb_cat_ammo", "AMMUNITION");
                case "ARMOUR": return Loc.T("bb_cat_armour", "ARMOUR");
                case "MOUNTS": return Loc.T("bb_cat_mounts", "MOUNTS");
                default: return Loc.T("bb_cat_other", "OTHER");
            }
        }
        // Picks one gear item for a bounty target, using the same gear pool
        // as normal plunder (from what this party actually wore).
        public static ItemObject RollBountyGearItem(MobileParty banditParty)
        {
            try
            {
                if (banditParty == null) return null;

                string cultureId = banditParty.MapFaction?.Culture?.StringId ?? banditParty.Party?.Culture?.StringId;
                int count = banditParty.MemberRoster?.TotalManCount ?? 0;
                if (count <= 0 || string.IsNullOrEmpty(cultureId)) return null;

                // Strongest surviving troop, falling back to the leader.
                CharacterObject rep = null;
                var roster = banditParty.MemberRoster;
                for (int i = 0; i < roster.Count; i++)
                {
                    var c = roster.GetCharacterAtIndex(i);
                    if (c == null || c.IsHero) continue;
                    if (roster.GetElementNumber(i) <= 0) continue;
                    if (rep == null || c.Tier > rep.Tier) rep = c;
                }
                if (rep == null) rep = banditParty.LeaderHero?.CharacterObject;
                if (rep == null) return null;

                var defeated = new List<DefeatedBandit>
                {
                    new DefeatedBandit
                    {
                        CultureId = cultureId,
                        TroopCount = count,
                        SourceParty = banditParty,
                        RepresentativeTroop = rep
                    }
                };

                var s = BetterBanditsSettings.Instance;
                var diff = s?.GetDifficulty() ?? BanditDifficulty.Default;

                var pool = BuildBattleGearPool(defeated);
                pool = CapByDifficulty(pool, diff);
                if (pool == null || pool.Count == 0) return null;

                ItemObject item = pool[Rng.Next(pool.Count)];

                // Bounty targets count as dangerous: strong roll for the lucky upgrade.
                ItemObject lucky = RollLuckyUpgrade(diff, 1.0);
                if (lucky != null) item = lucky;
                if (!IsLootableItem(item)) return null;

                return item;
            }
            catch (Exception ex)
            {
                Debug.Print("[BetterBandits] BanditPlunder.RollBountyGearItem fail: "
                    + ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        // The popup section an item belongs to.
        private static string CategoryOf(ItemObject.ItemTypeEnum t)
        {
            switch (t)
            {
                case ItemObject.ItemTypeEnum.OneHandedWeapon:
                case ItemObject.ItemTypeEnum.TwoHandedWeapon:
                case ItemObject.ItemTypeEnum.Polearm:
                case ItemObject.ItemTypeEnum.Bow:
                case ItemObject.ItemTypeEnum.Crossbow:
                case ItemObject.ItemTypeEnum.Thrown:
                    return "WEAPONS";
                case ItemObject.ItemTypeEnum.Arrows:
                case ItemObject.ItemTypeEnum.Bolts:
                    return "AMMUNITION";
                case ItemObject.ItemTypeEnum.Shield:
                case ItemObject.ItemTypeEnum.HeadArmor:
                case ItemObject.ItemTypeEnum.BodyArmor:
                case ItemObject.ItemTypeEnum.LegArmor:
                case ItemObject.ItemTypeEnum.HandArmor:
                case ItemObject.ItemTypeEnum.Cape:
                    return "ARMOUR";
                case ItemObject.ItemTypeEnum.Horse:
                case ItemObject.ItemTypeEnum.HorseHarness:
                    return "MOUNTS";
                default:
                    return "OTHER";
            }
        }



        // ─────────────────────── descriptions ───────────────────────

        // Type, tier and coin value line shown under each gear name.

        // "Tier3" enum name -> "Tier 3"; null if not a named tier.


        // ─────────────────────── popup ───────────────────────

        // Fixed display order for the gear sections.
        private static readonly string[] CategoryOrder =
        { "BOUNTY REWARD", "WEAPONS", "AMMUNITION", "ARMOUR", "MOUNTS", "OTHER" };

        // Shows the Gauntlet popup. Falls back to the text popup on failure.
        private static void ShowPlunderPopup(PlunderReport r)
        {
            try
            {
                var sections = BuildSections(r);
                string gold = r.Gold > 0
                    ? Loc.T("bb_gold_plus", "+{GOLD} denars", "GOLD", r.Gold.ToString("N0")) : "";

                int itemCount = r.Gear.Count;
                string total = Loc.T("bb_total", "Total haul:  {GOLD} denars", "GOLD", r.Gold.ToString("N0"));
                if (itemCount > 0)
                    total += " " + (itemCount == 1
                        ? Loc.T("bb_and_item", "and {COUNT} item", "COUNT", itemCount.ToString())
                        : Loc.T("bb_and_items", "and {COUNT} items", "COUNT", itemCount.ToString()));

                PlunderPopupScreen.Show(
                     Loc.T("bb_title_plunder", "Plunder of War"),
                    r.Flavor ?? "", gold, total, sections);
            }
            catch (Exception ex)
            {
                Debug.Print("[BetterBandits] Gauntlet popup failed, text fallback: " + ex.Message);
                ShowPlunderPopupText(r);
            }
        }

        // Groups the haul into sections, each sorted best-first by value.
        private static MBBindingList<PlunderSectionVM> BuildSections(PlunderReport r)
        {
            var sections = new MBBindingList<PlunderSectionVM>();
            foreach (var cat in CategoryOrder)
            {
                var items = r.Gear.FindAll(a => a.Category == cat);
                if (items.Count == 0) continue;
                items.Sort((a, b) =>
                    (b.Item != null ? b.Item.Value : 0).CompareTo(a.Item != null ? a.Item.Value : 0));
                var sec = new PlunderSectionVM(CategoryLabel(cat) + "  (" + items.Count + ")");
                foreach (var a in items)
                    sec.Items.Add(new PlunderItemVM(a.Item, a.Name, a.Desc));
                sections.Add(sec);
            }
            return sections;
        }

        // Plain-text fallback popup (InquiryData). Non-pausing.
        private static void ShowPlunderPopupText(PlunderReport r)
        {
            try
            {
                const string rule = "--------------------------------";
                var sb = new StringBuilder();

                if (!string.IsNullOrEmpty(r.Flavor))
                    sb.Append(r.Flavor).Append("\n");

                sb.Append(rule).Append("\n");

                if (r.Gold > 0)
                {
                    sb.Append("\n").Append(Loc.T("bb_coin", "COIN")).Append("\n");
                    sb.Append("   ").Append(Loc.T("bb_coin_line", "+{GOLD} denars from their purses", "GOLD", r.Gold.ToString("N0"))).Append("\n");
                }

                foreach (var cat in CategoryOrder)
                {
                    var items = r.Gear.FindAll(a => a.Category == cat);
                    if (items.Count == 0) continue;
                    sb.Append("\n").Append(CategoryLabel(cat)).Append("  (").Append(items.Count).Append(")\n");
                    AppendAwards(sb, items);
                }

                sb.Append("\n").Append(rule).Append("\n");
                sb.Append(Loc.T("bb_total", "Total haul:  {GOLD} denars", "GOLD", r.Gold.ToString("N0")));
                if (r.Gear.Count > 0)
                {
                    string count = r.Gear.Count.ToString();

                    sb.Append(" ").Append(
                        r.Gear.Count == 1
                            ? Loc.T("bb_and_item", "and {COUNT} item", "COUNT", count)
                            : Loc.T("bb_and_items", "and {COUNT} items", "COUNT", count));
                }

                InformationManager.ShowInquiry(new InquiryData(
                    titleText: Loc.T("bb_title_plunder", "Plunder of War"),
                    text: sb.ToString(),
                    isAffirmativeOptionShown: true,
                    isNegativeOptionShown: false,
                    affirmativeText: Loc.T("bb_claim", "Claim"),
                    negativeText: null,
                    affirmativeAction: null,
                    negativeAction: null,
                    soundEventPath: ""),
                    pauseGameActiveState: false);
            }
            catch (Exception ex)
            {
                Debug.Print("[BetterBandits] BanditPlunder.ShowPlunderPopup fail: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // "   - Name\n       description" per award.
        private static void AppendAwards(StringBuilder sb, List<Award> awards)
        {
            foreach (var a in awards)
            {
                sb.Append("   - ").Append(a.Name).Append("\n");
                if (!string.IsNullOrEmpty(a.Desc))
                    sb.Append("       ").Append(a.Desc).Append("\n");
            }
        }
    }
}