using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;

namespace BetterBandits
{
    // يبني أجزاء قائد الباندت: القالب، الشكل، المهارات، المعدات.
    // لا يحتفظ بأي حالة (الـ behavior يملك _banditLeaders وحد القادة).
    internal static class BanditLeaderBuilder
    {
        public const float FemaleLeaderChance = 0.25f;
        public const bool RandomizeMaleFaces = true;   // false = وجوه الذكور من القالب كما هي

        private static readonly Dictionary<string, List<CharacterObject>> _pools =
            new Dictionary<string, List<CharacterObject>>();

        public static void ResetCaches() { _pools.Clear(); _civilianItems.Clear(); }

        // قوائم مخزّنة: تُبنى مرة واحدة لكل جلسة بدل مسح كل الشخصيات لكل قائد
        private static List<CharacterObject> Pool(string key, Func<CharacterObject, bool> filter)
        {
            List<CharacterObject> list;
            if (_pools.TryGetValue(key, out list)) return list;

            list = Game.Current.ObjectManager.GetObjectTypeList<CharacterObject>()
                .Where(c => c != null && !c.IsHero && filter(c))
                .ToList();
            _pools[key] = list;
            return list;
        }

        // ---------------------------------------------------------------- القالب
        // أقوى جندي في الـ party (أي اختيار عند التعادل عشوائي). قد يُستبدل بقالب من الجنس المطلوب.
        public static CharacterObject PickTemplate(MobileParty party)
        {
            var roster = party.MemberRoster;
            CharacterObject best = null;
            for (int i = 0; i < roster.Count; i++)
            {
                var c = roster.GetCharacterAtIndex(i);
                if (c == null || c.IsHero || roster.GetElementNumber(i) <= 0) continue;
                if (best == null || (int)c.Tier > (int)best.Tier
                    || ((int)c.Tier == (int)best.Tier && MBRandom.RandomFloat < 0.5f))
                    best = c;
            }
            if (best == null) return null;

            bool wantFemale = MBRandom.RandomFloat < FemaleLeaderChance;
            if (best.IsFemale == wantFemale) return best;

            // نفس المهنة + الثقافة + العرق وبمستوى قريب، لكن بالجنس المطلوب
            var pool = Pool("t|" + (int)best.Occupation + "|" + wantFemale,
                            c => c.Occupation == best.Occupation && c.IsFemale == wantFemale);
            var match = pool.Where(c => c.Culture == best.Culture && c.Race == best.Race
                                        && Math.Abs((int)c.Tier - (int)best.Tier) <= 1).ToList();
            if (match.Count == 0)
                match = pool.Where(c => c.Culture == best.Culture && c.Race == best.Race).ToList();
            if (match.Count == 0) return best;   // لا يوجد قالب مناسب: يبقى الجنس الأصلي

            return match[MBRandom.RandomInt(match.Count)];
        }


        // ---------------------------------------------------------------- الدروع المدنية
        private static readonly Dictionary<string, List<ItemObject>> _civilianItems =
            new Dictionary<string, List<ItemObject>>();

        private static List<ItemObject> GetCivilianItems(ItemObject.ItemTypeEnum type, CultureObject culture)
        {
            string key = type + "|" + (culture != null ? culture.StringId : "*");
            List<ItemObject> list;
            if (_civilianItems.TryGetValue(key, out list)) return list;

            list = Game.Current.ObjectManager.GetObjectTypeList<ItemObject>()
                .Where(i => i != null
                            && i.ItemType == type
                            && i.ItemFlags.HasFlag(ItemFlags.Civilian)
                            && (culture == null || i.Culture == culture))
                .ToList();

            _civilianItems[key] = list;
            return list;
        }

        // يملأ الدروع المدنية (CivilianEquipment) بقطع مدنية عشوائية من ثقافة القائد
        public static void ApplyCivilianEquipment(Hero hero, CultureObject culture)
        {
            if (hero == null) return;

            var civ = hero.CivilianEquipment;

            if (civ == null)
            {
                var field = HarmonyLib.AccessTools.Field(typeof(Hero), "_civilianEquipment");
                if (field != null)
                {
                    field.SetValue(hero, new Equipment(Equipment.EquipmentType.Civilian));
                    civ = hero.CivilianEquipment;
                }

                if (civ == null)
                {
                    BanditLog.Log("[Civ] hero.CivilianEquipment is null for " + hero.Name);
                    return;
                }
            }

            EquipmentIndex[] slots =
            {
        EquipmentIndex.Head, EquipmentIndex.Body, EquipmentIndex.Leg,
        EquipmentIndex.Gloves, EquipmentIndex.Cape
    };
            ItemObject.ItemTypeEnum[] types =
            {
        ItemObject.ItemTypeEnum.HeadArmor, ItemObject.ItemTypeEnum.BodyArmor,
        ItemObject.ItemTypeEnum.LegArmor, ItemObject.ItemTypeEnum.HandArmor,
        ItemObject.ItemTypeEnum.Cape
    };

            for (int i = 0; i < slots.Length; i++)
            {
                // أولاً قطع مدنية من ثقافة القائد، ثم أي قطعة مدنية إن لم توجد
                List<ItemObject> items = GetCivilianItems(types[i], culture);
                if (items.Count == 0)
                    items = GetCivilianItems(types[i], null);

                if (items.Count == 0)
                {
                    BanditLog.Log("[Civ] slot " + slots[i] + ": no civilian items found, kept as is");
                    continue;
                }

                ItemObject picked = items[MBRandom.RandomInt(items.Count)];
                civ[slots[i]] = new EquipmentElement(picked);
                BanditLog.Log("[Civ] " + hero.Name + " slot " + slots[i] + " = " + picked.Name
                    + " (from " + items.Count + " civilian items)");
            }
        }
        // ---------------------------------------------------------------- الشكل
        public static void ApplyAppearance(Hero hero, bool female)
        {
            hero.Weight = MBRandom.RandomFloat;
            hero.Build = MBRandom.RandomFloat;

            if (!female && !RandomizeMaleFaces) return;

            int race = hero.CharacterObject.Race;
            var faces = Pool("f|" + race + "|" + female,
                             c => c.IsFemale == female && !c.IsChildTemplate && c.Race == race);
            if (faces.Count == 0) return;

            var src = faces[MBRandom.RandomInt(faces.Count)];
            BodyProperties bp = src.GetBodyProperties(hero.BattleEquipment, MBRandom.RandomInt());
            hero.StaticBodyProperties = bp.StaticProperties;
        }

        // ---------------------------------------------------------------- المهارات
        // مهارات القالب + مكافأة قائد (حسب الصعوبة وحجم الـ party). ثابتة وليست XP عشوائياً.
        public static void ApplySkills(Hero hero, CharacterObject template, BanditDifficulty d, int partySize)
        {
            float diffBonus = d == BanditDifficulty.Hard ? 45f : d == BanditDifficulty.Medium ? 30f : 15f;
            float sizeBonus = Math.Min(partySize, 60) / 60f * 20f;   // حتى +20 للـ parties الكبيرة

            SkillObject[] combat =
            {
                DefaultSkills.OneHanded, DefaultSkills.TwoHanded, DefaultSkills.Polearm,
                DefaultSkills.Bow, DefaultSkills.Crossbow, DefaultSkills.Throwing,
                DefaultSkills.Athletics, DefaultSkills.Riding
            };
            foreach (SkillObject sk in combat)
            {
                int tv = template.GetSkillValue(sk);
                if (tv <= 0) continue;   // لا نعطيه مهارة لا يستخدمها جنده
                int v = tv + (int)(diffBonus + sizeBonus + MBRandom.RandomFloatRanged(0f, 10f));
                hero.HeroDeveloper.SetInitialSkillLevel(sk, Math.Min(v, 260));
            }

            int lead = (int)(diffBonus + sizeBonus + MBRandom.RandomFloatRanged(10f, 40f));
            hero.HeroDeveloper.SetInitialSkillLevel(DefaultSkills.Leadership, Math.Min(lead, 200));
            hero.HeroDeveloper.SetInitialSkillLevel(DefaultSkills.Tactics, Math.Min(lead, 200));
        }

        // ---------------------------------------------------------------- المعدات
        private static readonly EquipmentIndex[] AllSlots =
        {
            EquipmentIndex.Weapon0, EquipmentIndex.Weapon1, EquipmentIndex.Weapon2, EquipmentIndex.Weapon3,
            EquipmentIndex.Head, EquipmentIndex.Body, EquipmentIndex.Leg, EquipmentIndex.Gloves,
            EquipmentIndex.Cape, EquipmentIndex.Horse, EquipmentIndex.HorseHarness
        };

        public static void ApplyEquipment(Hero hero, Equipment gear)
        {
            if (hero == null || gear == null) return;
            var battle = hero.BattleEquipment;
            if (battle == null) return;

            // إن كان في المجموعة الجديدة سلاح، نفرّغ الأسلحة والحصان القديمين حتى لا تختلط
            bool hasWeapon = false;
            for (var i = EquipmentIndex.Weapon0; i <= EquipmentIndex.Weapon3; i++)
                if (!gear[i].IsEmpty) { hasWeapon = true; break; }

            if (hasWeapon)
            {
                for (var i = EquipmentIndex.Weapon0; i <= EquipmentIndex.Weapon3; i++)
                    battle[i] = default(EquipmentElement);
                battle[EquipmentIndex.Horse] = default(EquipmentElement);
                battle[EquipmentIndex.HorseHarness] = default(EquipmentElement);
            }

            // الدروع: نستبدل فقط ما اختير، ونترك الباقي حتى لا يبقى القائد عارياً
            foreach (var idx in AllSlots)
                if (!gear[idx].IsEmpty) battle[idx] = gear[idx];
        }
    }
}