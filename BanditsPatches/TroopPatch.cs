using System.Collections.Generic;
using TaleWorlds.Core;

namespace BetterBandits
{
    // Hand-curated "signature" equipment sets for the bandit_ambusher family
    // (forest-bandit elites). Originally these were applied directly and
    // exclusively via SetBanditEquipment; that path is now dead — see the note
    // in BanditEquipmentBehavior.cs. Instead, GetCuratedEquipmentSets() hands
    // all 3 hand-built variants for a troop type to BanditEquipmentBehavior,
    // which seeds them into that troop's random equipment pool alongside the
    // procedurally generated sets. So a bandit_ambusher can now roll either one
    // of these curated looks or a fully randomized outfit — never both mixed.
    internal static class TroopsPatch
    {
        private static readonly List<Equipment> EmptySets = new List<Equipment>();

        // Returns every curated Equipment variant for the given troop StringId,
        // or an empty list for troop types with no curated sets defined.
        public static List<Equipment> GetCuratedEquipmentSets(string troopStringId)
        {
            switch (troopStringId)
            {
                case "bandit_ambusher": return BuildAmbusherSets();
                case "bandit_ambusher_Arch": return BuildAmbusherArchSets();
                case "bandit_ambusher_Prof": return BuildAmbusherProfSets();
                default: return EmptySets;
            }
        }

        private static List<Equipment> BuildAmbusherSets()
        {
            var list = new List<Equipment>();

            // Set 1: Spear + Targe + Sword, tall helmet
            var e1 = NewEquipment();
            SetArmorSlot(e1, EquipmentIndex.Body, "battania_woodland_outfit");
            SetArmorSlot(e1, EquipmentIndex.Head, "tall_helmet");
            SetArmorSlot(e1, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e1, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e1, EquipmentIndex.Gloves, "highland_gloves");
            SetArmorSlot(e1, EquipmentIndex.Weapon0, "western_spear_3_t3");
            SetArmorSlot(e1, EquipmentIndex.Weapon1, "battania_targe_b");
            SetArmorSlot(e1, EquipmentIndex.Weapon2, "battania_sword_2_t3");
            list.Add(e1);

            // Set 2: Spear + Targe + Sword, fur helmet, no cape
            var e2 = NewEquipment();
            SetArmorSlot(e2, EquipmentIndex.Body, "battania_woodland_outfit");
            SetArmorSlot(e2, EquipmentIndex.Head, "battania_fur_helmet");
            SetArmorSlot(e2, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e2, EquipmentIndex.Gloves, "highland_gloves");
            SetArmorSlot(e2, EquipmentIndex.Weapon0, "western_spear_3_t3");
            SetArmorSlot(e2, EquipmentIndex.Weapon1, "battania_targe_b");
            SetArmorSlot(e2, EquipmentIndex.Weapon2, "battania_sword_3_t3");
            list.Add(e2);

            // Set 3: Axe + Targe + Sword + Throwing daggers, leather helm
            var e3 = NewEquipment();
            SetArmorSlot(e3, EquipmentIndex.Body, "battania_light_armor_b");
            SetArmorSlot(e3, EquipmentIndex.Head, "leather_studdedhelm");
            SetArmorSlot(e3, EquipmentIndex.Cape, "battania_civil_cloak");
            SetArmorSlot(e3, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e3, EquipmentIndex.Gloves, "roughtied_leather_bracers");
            SetArmorSlot(e3, EquipmentIndex.Weapon0, "battania_axe_1_t2");
            SetArmorSlot(e3, EquipmentIndex.Weapon1, "battania_targe_b");
            SetArmorSlot(e3, EquipmentIndex.Weapon2, "battania_sword_1_t2");
            SetArmorSlot(e3, EquipmentIndex.Weapon3, "celtic_throwing_dagger");
            list.Add(e3);


            var e4 = NewEquipment();
            SetArmorSlot(e4, EquipmentIndex.Body, "battania_light_armor_b");
            SetArmorSlot(e4, EquipmentIndex.Head, "leather_studdedhelm");
            SetArmorSlot(e4, EquipmentIndex.Cape, "battania_civil_cloak");
            SetArmorSlot(e4, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e4, EquipmentIndex.Gloves, "roughtied_leather_bracers");
            SetArmorSlot(e4, EquipmentIndex.Weapon0, "battania_axe_1_t2");
            SetArmorSlot(e4, EquipmentIndex.Weapon1, "battania_targe_b");
            SetArmorSlot(e4, EquipmentIndex.Weapon2, "battania_sword_1_t2");
            SetArmorSlot(e4, EquipmentIndex.Weapon3, "celtic_throwing_dagger");
            list.Add(e4);

            var e5 = NewEquipment();
            SetArmorSlot(e5, EquipmentIndex.Body, "battania_light_armor_b");
            SetArmorSlot(e5, EquipmentIndex.Head, "leather_studdedhelm");
            SetArmorSlot(e5, EquipmentIndex.Cape, "battania_civil_cloak");
            SetArmorSlot(e5, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e5, EquipmentIndex.Gloves, "roughtied_leather_bracers");
            SetArmorSlot(e5, EquipmentIndex.Weapon0, "battania_axe_1_t2");
            SetArmorSlot(e5, EquipmentIndex.Weapon1, "battania_targe_b");
            SetArmorSlot(e5, EquipmentIndex.Weapon2, "battania_sword_1_t2");
            SetArmorSlot(e5, EquipmentIndex.Weapon3, "celtic_throwing_dagger");
            list.Add(e5);

            var e6 = NewEquipment();
            SetArmorSlot(e6, EquipmentIndex.Body, "battania_light_armor_b");
            SetArmorSlot(e6, EquipmentIndex.Head, "leather_studdedhelm");
            SetArmorSlot(e6, EquipmentIndex.Cape, "battania_civil_cloak");
            SetArmorSlot(e6, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e6, EquipmentIndex.Gloves, "roughtied_leather_bracers");
            SetArmorSlot(e6, EquipmentIndex.Weapon0, "battania_axe_1_t2");
            SetArmorSlot(e6, EquipmentIndex.Weapon1, "battania_targe_b");
            SetArmorSlot(e6, EquipmentIndex.Weapon2, "battania_sword_1_t2");
            SetArmorSlot(e6, EquipmentIndex.Weapon3, "celtic_throwing_dagger");
            list.Add(e6);

            return list;
        }

        private static List<Equipment> BuildAmbusherArchSets()
        {
            var list = new List<Equipment>();

            // Set 1: Longbow + barbed arrows + 2h sword, fur helmet
            var e1 = NewEquipment();
            SetArmorSlot(e1, EquipmentIndex.Body, "fur_armor_with_strap");
            SetArmorSlot(e1, EquipmentIndex.Head, "battania_fur_helmet");
            SetArmorSlot(e1, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e1, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e1, EquipmentIndex.Gloves, "leather_gloves");
            SetArmorSlot(e1, EquipmentIndex.Weapon0, "lowland_longbow");
            SetArmorSlot(e1, EquipmentIndex.Weapon1, "barbed_arrows");
            SetArmorSlot(e1, EquipmentIndex.Weapon2, "barbed_arrows");
            SetArmorSlot(e1, EquipmentIndex.Weapon3, "battania_2hsword_2_t3");
            list.Add(e1);

            // Set 2: Battania bow + bodkin arrows + sword, leather helm
            var e2 = NewEquipment();
            SetArmorSlot(e2, EquipmentIndex.Body, "battania_light_armor_b");
            SetArmorSlot(e2, EquipmentIndex.Head, "leather_studdedhelm");
            SetArmorSlot(e2, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e2, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e2, EquipmentIndex.Gloves, "leather_gloves");
            SetArmorSlot(e2, EquipmentIndex.Weapon0, "battania_bow_2_t3");
            SetArmorSlot(e2, EquipmentIndex.Weapon1, "bodkin_arrows");
            SetArmorSlot(e2, EquipmentIndex.Weapon2, "bodkin_arrows");
            SetArmorSlot(e2, EquipmentIndex.Weapon3, "battania_sword_2_t3");
            list.Add(e2);

            // Set 3: Highland ranger bow + barbed arrows + 2h axe, thinhide coif
            var e3 = NewEquipment();
            SetArmorSlot(e3, EquipmentIndex.Body, "fur_armor_with_strap");
            SetArmorSlot(e3, EquipmentIndex.Head, "thinhide_coif");
            SetArmorSlot(e3, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e3, EquipmentIndex.Gloves, "leather_gloves");
            SetArmorSlot(e3, EquipmentIndex.Weapon0, "highland_ranger_bow");
            SetArmorSlot(e3, EquipmentIndex.Weapon1, "barbed_arrows");
            SetArmorSlot(e3, EquipmentIndex.Weapon2, "barbed_arrows");
            SetArmorSlot(e3, EquipmentIndex.Weapon3, "battania_2haxe_1_t2");
            list.Add(e3);

            var e4 = NewEquipment();
            SetArmorSlot(e4, EquipmentIndex.Body, "fur_armor_with_strap");
            SetArmorSlot(e4, EquipmentIndex.Head, "thinhide_coif");
            SetArmorSlot(e4, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e4, EquipmentIndex.Gloves, "leather_gloves");
            SetArmorSlot(e4, EquipmentIndex.Weapon0, "highland_ranger_bow");
            SetArmorSlot(e4, EquipmentIndex.Weapon1, "barbed_arrows");
            SetArmorSlot(e4, EquipmentIndex.Weapon2, "barbed_arrows");
            SetArmorSlot(e4, EquipmentIndex.Weapon3, "battania_2haxe_1_t2");
            list.Add(e4);

            var e5 = NewEquipment();
            SetArmorSlot(e5, EquipmentIndex.Body, "fur_armor_with_strap");
            SetArmorSlot(e5, EquipmentIndex.Head, "thinhide_coif");
            SetArmorSlot(e5, EquipmentIndex.Leg, "battania_leather_boots");
            SetArmorSlot(e5, EquipmentIndex.Gloves, "leather_gloves");
            SetArmorSlot(e5, EquipmentIndex.Weapon0, "highland_ranger_bow");
            SetArmorSlot(e5, EquipmentIndex.Weapon1, "barbed_arrows");
            SetArmorSlot(e5, EquipmentIndex.Weapon2, "barbed_arrows");
            SetArmorSlot(e5, EquipmentIndex.Weapon3, "battania_2haxe_1_t2");
            list.Add(e5);

            return list;
        }

        private static List<Equipment> BuildAmbusherProfSets()
        {
            var list = new List<Equipment>();

            // Set 1: Spear + large shield + axe + throwing axe, ridged helm
            var e1 = NewEquipment();
            SetArmorSlot(e1, EquipmentIndex.Body, "battania_mercenary_armor");
            SetArmorSlot(e1, EquipmentIndex.Head, "ridged_northernhelm");
            SetArmorSlot(e1, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e1, EquipmentIndex.Leg, "battania_warlord_boots");
            SetArmorSlot(e1, EquipmentIndex.Gloves, "battania_noble_bracers");
            SetArmorSlot(e1, EquipmentIndex.Weapon0, "highland_spear_4_t4");
            SetArmorSlot(e1, EquipmentIndex.Weapon1, "battania_large_shield_a");
            SetArmorSlot(e1, EquipmentIndex.Weapon2, "battania_axe_2_t4");
            SetArmorSlot(e1, EquipmentIndex.Weapon3, "woodland_throwing_axe_1_t1");
            list.Add(e1);

            // Set 2: Spear + large shield + 2h sword + throwing axe, fur helmet
            var e2 = NewEquipment();
            SetArmorSlot(e2, EquipmentIndex.Body, "battania_mercenary_armor");
            SetArmorSlot(e2, EquipmentIndex.Head, "battania_fur_helmet");
            SetArmorSlot(e2, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e2, EquipmentIndex.Leg, "battania_warlord_boots");
            SetArmorSlot(e2, EquipmentIndex.Gloves, "battania_noble_bracers");
            SetArmorSlot(e2, EquipmentIndex.Weapon0, "highland_spear_3_t3");
            SetArmorSlot(e2, EquipmentIndex.Weapon1, "battania_large_shield_b");
            SetArmorSlot(e2, EquipmentIndex.Weapon2, "battania_2hsword_2_t3");
            SetArmorSlot(e2, EquipmentIndex.Weapon3, "woodland_throwing_axe_1_t1");
            list.Add(e2);

            // Set 3: Spear + targe + axe + throwing axe, roughscale helmet
            var e3 = NewEquipment();
            SetArmorSlot(e3, EquipmentIndex.Body, "battania_mercenary_armor");
            SetArmorSlot(e3, EquipmentIndex.Head, "roughscale_helmet");
            SetArmorSlot(e3, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e3, EquipmentIndex.Leg, "battania_warlord_boots");
            SetArmorSlot(e3, EquipmentIndex.Gloves, "battania_noble_bracers");
            SetArmorSlot(e3, EquipmentIndex.Weapon0, "highland_spear_4_t4");
            SetArmorSlot(e3, EquipmentIndex.Weapon1, "battania_shield_targe_a");
            SetArmorSlot(e3, EquipmentIndex.Weapon2, "battania_axe_2_t4");
            SetArmorSlot(e3, EquipmentIndex.Weapon3, "highland_throwing_axe_1_t2");
            list.Add(e3);


            var e4 = NewEquipment();
            SetArmorSlot(e4, EquipmentIndex.Body, "battania_mercenary_armor");
            SetArmorSlot(e4, EquipmentIndex.Head, "roughscale_helmet");
            SetArmorSlot(e4, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e4, EquipmentIndex.Leg, "battania_warlord_boots");
            SetArmorSlot(e4, EquipmentIndex.Gloves, "battania_noble_bracers");
            SetArmorSlot(e4, EquipmentIndex.Weapon0, "highland_spear_4_t4");
            SetArmorSlot(e4, EquipmentIndex.Weapon1, "battania_shield_targe_a");
            SetArmorSlot(e4, EquipmentIndex.Weapon2, "battania_axe_2_t4");
            SetArmorSlot(e4, EquipmentIndex.Weapon3, "highland_throwing_axe_1_t2");
            list.Add(e4);

            var e5 = NewEquipment();
            SetArmorSlot(e5, EquipmentIndex.Body, "battania_mercenary_armor");
            SetArmorSlot(e5, EquipmentIndex.Head, "roughscale_helmet");
            SetArmorSlot(e5, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e5, EquipmentIndex.Leg, "battania_warlord_boots");
            SetArmorSlot(e5, EquipmentIndex.Gloves, "battania_noble_bracers");
            SetArmorSlot(e5, EquipmentIndex.Weapon0, "highland_spear_4_t4");
            SetArmorSlot(e5, EquipmentIndex.Weapon1, "battania_shield_targe_a");
            SetArmorSlot(e5, EquipmentIndex.Weapon2, "battania_axe_2_t4");
            SetArmorSlot(e5, EquipmentIndex.Weapon3, "highland_throwing_axe_1_t2");
            list.Add(e5);

            var e6 = NewEquipment();
            SetArmorSlot(e6, EquipmentIndex.Body, "battania_mercenary_armor");
            SetArmorSlot(e6, EquipmentIndex.Head, "roughscale_helmet");
            SetArmorSlot(e6, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e6, EquipmentIndex.Leg, "battania_warlord_boots");
            SetArmorSlot(e6, EquipmentIndex.Gloves, "battania_noble_bracers");
            SetArmorSlot(e6, EquipmentIndex.Weapon0, "highland_spear_4_t4");
            SetArmorSlot(e6, EquipmentIndex.Weapon1, "battania_shield_targe_a");
            SetArmorSlot(e6, EquipmentIndex.Weapon2, "battania_axe_2_t4");
            SetArmorSlot(e6, EquipmentIndex.Weapon3, "highland_throwing_axe_1_t2");
            list.Add(e6);

            var e7 = NewEquipment();
            SetArmorSlot(e7, EquipmentIndex.Body, "battania_mercenary_armor");
            SetArmorSlot(e7, EquipmentIndex.Head, "roughscale_helmet");
            SetArmorSlot(e7, EquipmentIndex.Cape, "battania_shoulder_furr");
            SetArmorSlot(e7, EquipmentIndex.Leg, "battania_warlord_boots");
            SetArmorSlot(e7, EquipmentIndex.Gloves, "battania_noble_bracers");
            SetArmorSlot(e7, EquipmentIndex.Weapon0, "highland_spear_4_t4");
            SetArmorSlot(e7, EquipmentIndex.Weapon1, "battania_shield_targe_a");
            SetArmorSlot(e7, EquipmentIndex.Weapon2, "battania_axe_2_t4");
            SetArmorSlot(e7, EquipmentIndex.Weapon3, "highland_throwing_axe_1_t2");
            list.Add(e7);

            return list;
        }

        private static Equipment NewEquipment()
        {
            return new Equipment(Equipment.EquipmentType.Battle);
        }

        private static void SetArmorSlot(Equipment battleEquip, EquipmentIndex slot, string itemId)
        {
            ItemObject item = Game.Current.ObjectManager.GetObject<ItemObject>(itemId);
            if (item != null)
                battleEquip[slot] = new EquipmentElement(item);
        }
    }
}
