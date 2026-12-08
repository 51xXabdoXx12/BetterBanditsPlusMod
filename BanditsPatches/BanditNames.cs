using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace BetterBandits
{
    /// <summary>
    /// قائمة الأسماء المشتركة بين قادة الباندت والامبوشر.
    /// الأسماء تنختار من القائمة القديمة (حسب الجنس) أو تنولد من أجزاء.
    /// لإضافة أسماء جديدة: ضيفها بأي مصفوفة تحت. التوليد وحده يعطي أكثر من 100 ألف اسم لكل جنس.
    /// </summary>
    public static class BanditNames
    {
        // نسبة استخدام القائمة القديمة (LegacyMale للذكور، LegacyFemale للإناث). الباقي يتولد.
        private const float LegacyChance = 0.4f;

        /// <summary>اسم غير مأخوذ حسب الدالة isTaken. مضمون الفرادة (يضيف رقم بالنهاية إذا لزم).</summary>
        public static string Pick(bool female, Func<string, bool> isTaken)
        {
            string[] legacy = female ? LegacyFemale : LegacyMale;
            for (int i = 0; i < 30; i++)
            {
                string n = MBRandom.RandomFloat < LegacyChance
                    ? legacy[MBRandom.RandomInt(0, legacy.Length)]
                    : Generate(female);
                if (!isTaken(n)) return n;
            }

            string baseName = Generate(female);
            for (int k = 2; ; k++)
            {
                string candidate = baseName + " " + k;
                if (!isTaken(candidate)) return candidate;
            }
        }

        /// <summary>اسم غير مستخدم عند أي هيرو حي. (للاستخدام لما ما يكون عندك BanditLeaderBehavior)</summary>
        public static string PickAmongLiving(bool female)
        {
            var used = new HashSet<string>(
                Hero.AllAliveHeroes.Where(h => h != null).Select(h => h.Name?.ToString() ?? ""),
                StringComparer.OrdinalIgnoreCase);
            return Pick(female, n => used.Contains(n));
        }

        /// <summary>يولد اسم جديد حسب الجنس.</summary>
        public static string Generate(bool female)
        {
            string[] first = female ? FemaleFirst : MaleFirst;
            string f = first[MBRandom.RandomInt(0, first.Length)];

            float r = MBRandom.RandomFloat;
            if (r < 0.40f)   // "Torin the Hollow"
                return f + " " + Epithets[MBRandom.RandomInt(0, Epithets.Length)];
            if (r < 0.75f)   // "Torin Iron-Gut"
                return f + " " + Prefixes[MBRandom.RandomInt(0, Prefixes.Length)] + "-" + Suffixes[MBRandom.RandomInt(0, Suffixes.Length)];
            // "Torin of the Black Marsh"
            return f + " of " + Places[MBRandom.RandomInt(0, Places.Length)];
        }

        // ------------------------------------------------------------------
        // الأجزاء (ضيف أسماء جديدة هنا)
        // ------------------------------------------------------------------
        private static readonly string[] MaleFirst = new[]
        {
            "Marcellus", "Cassius", "Lucan", "Severus", "Decimus", "Corvin",
            "Aurelian", "Tiberion", "Maximin", "Flavian", "Rufus", "Gallus",
            "Godric", "Baldric", "Hubert", "Guerin", "Thibault", "Aubrey",
            "Lambert", "Raoul", "Everard", "Gaultier", "Odo", "Fulk",
            "Borislav", "Radomir", "Svyatogor", "Dobrynya", "Mstislav", "Yaropolk",
            "Vsevolod", "Zbyslav", "Ratibor", "Stanimir", "Gorazd", "Miroslav",
            "Cormac", "Fergus", "Eoghan", "Brannoc", "Cathal", "Diarmid",
            "Lorcan", "Niall", "Tadhg", "Ruarc", "Anluan", "Cadoc",
            "Batu", "Bolad", "Chagan", "Dorjin", "Ganbold", "Khasar",
            "Mergen", "Nergui", "Tolui", "Ulzii", "Yesugei", "Zorigt",
            "Harith", "Mansur", "Rashad", "Tamim", "Wahb", "Zayd",
            "Qasim", "Nabil", "Ghalib", "Hamza", "Idris", "Jabir",
        };

        private static readonly string[] FemaleFirst = new[]
        {
            "Livia", "Aemilia", "Corvina", "Sabina", "Valeria", "Hortensia",
            "Cornelia", "Lucilla", "Marcia", "Drusilla", "Tullia", "Octavia",
            "Isabeau", "Mathilde", "Ysolde", "Eleanor", "Aveline", "Beatrix",
            "Clemence", "Genevieve", "Hawise", "Maud", "Rosamund", "Sybille",
            "Milena", "Ludmila", "Zlata", "Vesna", "Rada", "Darina",
            "Bogdana", "Yaroslava", "Lyubava", "Svetlana", "Dragomira", "Zorya",
            "Aoife", "Brigid", "Deirdre", "Eithne", "Fionnuala", "Grainne",
            "Maeve", "Niamh", "Orla", "Sorcha", "Tegan", "Una",
            "Borte", "Enkhe", "Khulan", "Mandukhai", "Naran", "Oyun",
            "Sarnai", "Tuya", "Yesui", "Altan", "Checheg", "Solongo",
            "Ghada", "Hind", "Jamila", "Khadija", "Maysa", "Nawal",
            "Rabia", "Salma", "Thurayya", "Zaynab", "Dalia", "Samira",
        };

        private static readonly string[] Epithets = new[]
        {
            "the Hollow", "the Grim", "the Gaunt", "the Pale",
            "the Unforgiven", "the Wretched", "the Ravenous", "the Scarred",
            "the Crooked", "the Tall", "the Lame", "the Quiet",
            "the Restless", "the Hungry", "the Merciless", "the Brazen",
            "the Cutthroat", "the Reaver", "the Butcher", "the Ruthless",
            "the Bloody", "the Red", "the Black", "the Grey",
            "the Broken", "the Forsaken", "the Exile", "the Outcast",
            "the Hunted", "the Hanged", "the Drowned", "the Burned",
            "the Frozen", "the Unlucky", "the Lucky", "the Greedy",
            "the Sly", "the Fox", "the Wolf", "the Crow",
            "the Jackal", "the Viper", "the Hawk", "the Boar",
            "the Bear", "the Pike", "the Gallows-Born", "the Road-Warden",
            "the Toll-Taker", "the Ferryman", "the Gravedigger", "the Cinder-King",
            "the Salt-Eater", "the Hedge-Knight", "the Oathless", "the Nameless",
            "the Faceless", "the Unburied", "the Ever-Hungry", "the Slow",
            "the Swift", "the Patient", "the Laughing", "the Weeping",
            "the Sleepless", "the Stubborn", "the Thrice-Hanged", "the Whisperer",
            "the Lantern-Thief", "the Wolf-Fed", "the Crow-Fed", "the Bitter",
            "the Hardened", "the Burnt-Hand", "the Mad", "the Cold",
            "the Drunk", "the Pious", "the Heretic", "the Black-Hearted",
            "the Iron-Willed", "the Blood-Debtor", "the Rope-Walker", "the Shadow",
            "the Scourge", "the Scavenger",
        };

        private static readonly string[] Prefixes = new[]
        {
            "Iron", "Blood", "Bone", "Skull", "Grave", "Storm", "Night", "Ash",
            "Rust", "Black", "Red", "Grey", "Wolf", "Crow", "Raven", "Thorn",
            "Cinder", "Frost", "Salt", "Mud", "Flint", "Stone", "Gall", "Pitch",
            "Tar", "Soot", "Gore", "Rot", "Briar", "Bramble", "Dusk", "Dawn",
            "Ember", "Gloom", "Hollow", "Marrow", "Sinew", "Venom", "Viper", "Hawk",
            "Boar", "Bear", "Pike", "Hound", "Crag",
        };

        private static readonly string[] Suffixes = new[]
        {
            "Fist", "Hand", "Gut", "Eye", "Tooth", "Jaw", "Heart", "Blade",
            "Axe", "Cleaver", "Breaker", "Render", "Stalker", "Walker", "Bane", "Fang",
            "Claw", "Maw", "Skin", "Back", "Foot", "Spine", "Brow", "Beard",
            "Shield", "Spear", "Bow", "Cloak", "Hide", "Fury", "Born", "Bringer",
            "Sworn", "Taker", "Seeker", "Hunter", "Slayer", "Hammer", "Knife", "Rider",
            "Caller", "Keeper", "Drinker",
        };

        private static readonly string[] Places = new[]
        {
            "the Black Marsh", "the Hollow Hills", "the Ash Road",
            "the Broken Bridge", "the Salt Flats", "the Pale Coast",
            "the Wolf Wood", "the Iron Pass", "the Burnt Village",
            "the Gallows Hill", "the Drowned Ford", "the Red Dunes",
            "the Frozen Fen", "the Dead Steppe", "the Crow Fields",
            "the Thorn Marches", "the Grey Mountains", "the Last Hearth",
            "the Lost Road", "the Cinder Hills", "the Rotten Docks",
            "the Silent Vale", "the Forsaken Keep", "the Bone Quarry",
            "the Stone Ford",
        };

        // ------------------------------------------------------------------
        // القوائم القديمة، مفروزة حسب الجنس (الأسماء بدون اسم أول، مثل "Void-Walker"، بقيت مع الذكور)
        // ------------------------------------------------------------------
        public static readonly string[] LegacyMale = new[]
        {
            "Gorak the Cruel", "Varn Bloodhand", "Skar the Merciless", "Duren Ironjaw",
            "Aldric Blackblade", "Roth the Scarred", "Brom Skullcleaver", "Krog Iron-Gut",
            "Varrick the Brutal", "Torsten Blood-Axe", "Hrolf Skull-Cracker", "Grendel the Maw",
            "Borin Grave-Stalker", "Durgon Bone-Breaker", "Marek Flesh-Render", "Thokk the Mangler",
            "Rurik War-Bringer", "Vargus Storm-Eye", "Kaelen Stone-Fist", "Ulgor the Savage",
            "Brenn Battle-Scar", "Jormun Doom-Caller", "Hauk Red-Hand", "Voltar the Vile",
            "Daggan Dread-Blade", "Brak the Butcher", "Rolf Iron-Hide", "Thorne the Ruiner",
            "Skulur Black-Heart", "Gruff the Gnarled", "Valen Vengeance", "Hrothgar Hell-Bent",
            "Morn Dark-Striker", "Draken Fear-Monger", "Gorr the Ravager", "Ulfric Wild-Blood",
            "Bram Bone-Grinder", "Torak the Terrible", "Vane Skull-Splitter", "Kruk the Killer",
            "Stark Blood-Spiller", "Jarlon the Maw", "Grimm Vicious-Gaze", "Davor Doom-Bringer",
            "Harek Iron-Soul", "Vorn Ravage-Maker", "Skar the Scourge", "Silas the Viper",
            "Caelum Quick-Silver", "Kael Whisper-Death", "Jax Silk-Throat", "Riven Sly-Foot",
            "Corvus Black-Eye", "Thorne Silent-Step", "Merrick Coin-Stealer", "Fenn Dark-Whisper",
            "Kade Shadow-Dagger", "Raze the Ghost", "Vex Mind-Twister", "Paxon Cold-Smile",
            "Dace the Weasel", "Krell the Stalker", "Vance Hidden-Blade", "Zane the Serpent",
            "Aris the Faceless", "Jace Veil-Walker", "Valo the Shifty", "Skeen Razor-Tongue",
            "Drax the Lurker", "Kian the Traitor", "Sylas Cinder-Eye", "Rune the Unseen",
            "Vane Silent-Grip", "Kade Dusk-Stalker", "Bael the Sly", "Jax Raven-Soul",
            "Galten the Exile", "Brond Wild-Eye", "Harken Dust-Walker", "Torin Grey-Wolf",
            "Kord the Outcast", "Varek Mud-Stalker", "Rulf the Nomad", "Brenn Bear-Carcass",
            "Kaelen North-Wind", "Dagan Dry-River", "Hektor the Wanderer", "Thorne Bramble-Heart",
            "Volf Pine-Shadow", "Skald the Forgotten", "Gorn Rock-Biter", "Arin Frost-Bitten",
            "Tane Deep-Woods", "Krell the Drifter", "Rahn Mud-Slinger", "Hauk Grey-Beard",
            "Jarl the Hermit", "Sorn Thorn-Back", "Keldon Hard-Ground", "Daelen Sun-Scorched",
            "Vex the Rover", "Koda Pine-Needle", "Rone Bitter-Root", "Thorne Iron-Lung",
            "Gorn Sky-Watcher", "Alaric Fallen-Lord", "Cedric Blood-Coin", "Julian the Usurper",
            "Valerius the Damned", "Lucius Broken-Oath", "Cassian Gold-Stained", "Marcus the Betrayer",
            "Valen Exiled-Prince", "Gaius the Rogue", "Titus the Turncoat", "Silas the Defector",
            "Arthur Iron-Heart", "Dante the Cast-Out", "Julian Black-Banner", "Roman Exile-King",
            "Kaelen Blood-Noble", "Cedric Void-Crown", "Lucius the Deserter", "Zultan the Reaver",
            "Kharim Sand-Storm", "Barut Sun-Burned", "Kaelen Fire-Eyes", "Oru the Marauder",
            "Balthazar the Cruel", "Harken Blade-Dancer", "Torak Gold-Tooth", "Sarn Red-Turban",
            "Dagan Scorch-Mark", "Rurik Blood-Sand", "Kaelen Scythe-Hand", "Jorah the Exiled",
            "Taron Sun-Struck", "Krell Wind-Walker", "Rahn the Hunter", "Hauk Dust-Storm",
            "Davor Gold-Raider", "Blind Executioner", "Old Man Gallows", "Weeping Bandit",
            "Seven-Finger Silas", "Iron-Masked King", "Widow Maker", "Crimson Hood",
            "Bone-Collector", "Silent General", "Plague-Bearer", "Hollow Man",
            "Butcher of the Bridge", "Midnight Scourge", "Father Famine", "Broken Saint",
            "Iron-Tooth Jack", "The Nameless One", "Smoke-Walker", "Last Deserter",
            "King of the Dirt", "Bjorn Iron-Lung", "Einar Salt-Beard", "Halfdan Storm-Caller",
            "Gunnar Ravn-Eye", "Hakon Cold-Heart", "Leif Long-Ship", "Vidar Wolf-Son",
            "Torstein Frost-Bite", "Erik Blood-Axe", "Magnus Maelstrom", "Jorgen Jarl-Killer",
            "Olaf Orca-Tooth", "Ulfric Under-Ice", "Harald Hard-Luck", "Caelan Crag-Walker",
            "Finnian Fern-Stalker", "Torin Timber-Fall", "Rowan Ridge-Runner", "Bryn Bramble-King",
            "Soren Stone-Mason", "Ewan Echo-Caller", "Kaelen Cliff-Edge", "Taran Thistle-Back",
            "Gareth Grey-Peak", "Conall Cloud-Runner", "Doran Dark-Dale", "Lachlan Lone-Wolf",
            "Kadir Khan-Slayer", "Rashid Red-Dune", "Malik Mirage-Walk", "Tariq Twin-Scimitar",
            "Omar Oasis-Ghost", "Jamil Jade-Blade", "Badr Burning-Hoof", "Zaid Zephyr-Stalk",
            "Karim Kite-Hunter", "Yusuf Yew-Bow", "Vax the Butcher", "Krix Coin-Snatcher",
            "Jace Grave-Robber", "Durn Debt-Collector", "Mick Man-Hunter", "Rix Razor-Wire",
            "Kaelen Kill-Streak", "Bram Blood-Coin", "Gus Gallows-Bird", "Renn Rough-Cut",
            "Val Vile-Tongue", "Kane King-Slayer", "Zane Zero-Mercy", "Lock Low-Life",
            "Ash Ash-Maker", "Cole Cruel-Hand", "One-Eyed Harl", "Silent Sedge",
            "Broken-Neck Bill", "Twitchy Tom", "Grinning Grendel", "Black-Tooth Barret",
            "Stinking Saul", "Copper-Eye Cal", "Whispering Wes", "Left-Handed Leo",
            "Rusted-Blade Rex", "Three-Fingered Ted", "Scab-Face Stan", "Greedy Greg",
            "Hungry Hans", "Cold-Blooded Carl", "Drunkard Dave", "Heavy-Handed Hank",
            "Light-Finger Lou", "Alaric the Unbound", "Baldwin Black-Banner", "Cedric the Cursed",
            "Dimitri Dark-Oath", "Edric Exile", "Ferdinand Foe-Bane", "Godfrey Grave-Walk",
            "Hugo Heart-Stoppa", "Ivan Iron-Hide", "Julian Just-Gone", "Kasper Keen-Blade",
            "Lucian Last-Stand", "Mordecai Malice", "Norbert Night-Fall", "Osmund Outcast",
            "Percival Pillage", "Quentin Quiet-Death", "Roland Renegade", "Stephen Shadow-Step",
            "Theobald Thief", "Void-Walker", "Soul-Stealer", "Death-Whisper",
            "Blood-Moon", "Night-Terror", "Grave-King", "Skull-Keeper",
            "Shadow-Born", "Doom-Harbinger", "Hell-Bound", "Pain-Bearer",
            "Rot-King", "Famine-Bringer", "Witch-Hunter", "Demon-Spawn",
            "Cinder-Heart", "Frost-Wraith", "Storm-Bringer", "Night-Crawler",
            "Blood-Letter", "Old Scars", "Grey-Wolf", "Battle-Hardened",
            "War-Weary", "Iron-Jaw", "Veteran-Vance", "Captain-Crush",
            "Sergeant-Savage", "Commander-Cruel", "Warlord-Wicked", "Veteran-Vick",
            "Chief-Chop", "Boss-Bane", "Master-Mangler", "Lord-Looter",
            "Ringleader-Rax", "Outlaw-Odin", "Bandit-Brak", "Raider-Rook",
            "King-Kross", "Bear-Claw", "Wolf-Fang", "Owl-Eye",
            "Snake-Strike", "Fox-Tail", "Hawks-Swoop", "Deer-Stalker",
            "Boar-Tusk", "Eagle-Claw", "Spider-Venom", "Badger-Bite",
            "Lynx-Leap", "Crow-Call", "Adder-Tongue", "Vulture-Gaze",
            "Shark-Tooth", "Tiger-Stripes", "Lion-Roar", "Falcon-Strike",
            "Crimson-Cloak", "Iron-Vein", "Blood-Storm", "Night-Watch",
            "Grave-Digger", "Bone-Crusher", "Skull-Crush", "Death-Dealer",
            "Storm-Rider", "Frost-Bite", "Stone-Heart", "War-Mage",
            "Varkas the Bold", "Bram of the Hill", "Torin Iron-Will", "Sael Black-Blade",
            "Kaelen the Swift", "Gorn Red-Hand", "Doran Steel-Eye", "Jarek Grave-Walker",
            "Fenn Silent-Foot", "Hakon War-Forged", "Bryn Stone-Heart", "Rulf the Exile",
            "Caelum Sky-Eye", "Vane Shadow-Step", "Zane Gold-Seeker", "Aris Faceless",
            "Valo Shifty-Eyes", "Skeen Razor-Soul", "Drax Lurker-in-Mist", "Kian Oath-Breaker",
            "Sylas Cinder-Soul", "Rune Unseen", "Bael the Wily", "Jax Raven-Wing",
            "Galten Lost-Lord", "Brond Wild-Gaze", "Harken Dust-Stranger", "Kord Outcast-King",
            "Rulf Nomad-Soul", "Brenn Bear-Skin", "Hektor Wanderer", "Thorne Bramble-Soul",
            "Skald Forgotten-One", "Arin Frost-Bite", "Krell Drifter", "Jarl Hermit",
            "Vex Rover", "Julian Usurper", "Valerius Damned", "Marcus Betrayer",
            "Gaius Rogue", "Titus Turncoat", "Silas Defector", "Arthur Iron-Soul",
            "Dante Cast-Out", "Lucius Deserter", "Zultan Reaver", "Gorak Bone-Cracker",
            "Varn Flesh-Render", "Skar Skull-Cleaver", "Duren Maw-Ripper", "Aldric Death-Dealer",
            "Roth Scar-Face", "Brom Blood-Spiller", "Varrick Brutal-Force", "Hrolf Hell-Bent",
            "Grendel Ravager", "Borin Bone-Grinder", "Durgon Dread-Blade", "Marek War-Bringer",
            "Thokk Mangler", "Rurik Storm-Eye", "Vargus Stone-Fist", "Kaelen Savage",
            "Ulgor Battle-Scar", "Brenn Doom-Caller", "Jormun Red-Hand", "Hauk Vile-Heart",
            "Voltar Dread-King", "Daggan Butcher", "Brak Iron-Hide", "Rolf Ruiner",
            "Thorne Black-Heart", "Skulur Gnarled", "Gruff Vengeance", "Valen Hell-Bent",
            "Hrothgar Dark-Striker", "Morn Fear-Monger", "Draken Ravager", "Gorr Wild-Blood",
            "Ulfric Bone-Grinder", "Bram Terrible", "Torak Skull-Splitter", "Vane Killer",
            "Kruk Blood-Spiller", "Stark Maw-Ripper", "Jarlon Vicious-Gaze", "Grimm Doom-Bringer",
            "Davor Iron-Soul", "Harek Ravage-Maker", "Vorn Scourge", "Skar Viper",
            "Silas Shadow-Walker", "Caelum Night-Blade", "Kael Silk-Throat", "Jax Sly-Foot",
            "Riven Black-Eye", "Corvus Silent-Step", "Thorne Coin-Stealer", "Merrick Spider",
            "Fenn Shadow-Dagger", "Kade Blood-Lust", "Raze Mind-Twister", "Vex Cold-Smile",
            "Paxon Weasel", "Dace Shadow-Cloak", "Krell Hidden-Blade", "Vance Night-Fall",
            "Zane Void-Touch", "Aris Veil-Walker", "Jace Dark-Hand", "Valo Razor-Tongue",
            "Skeen Lurker", "Drax Mist-Walker", "Kian Cinder-Eye", "Sylas Unseen",
            "Rune Silent-Grip", "Vane Dusk-Stalker", "Kade Sly", "Bael Raven-Soul",
            "Jax Shroud", "Galten Wild-Eye", "Brond Dust-Walker", "Harken Scavenger",
            "Torin Iron-Bough", "Kord Mud-Stalker", "Varek Long-Road", "Rulf Bear-Carcass",
            "Brenn Ice-Vein", "Dagan Iron-Grip", "Hektor Shield-Maiden", "Thorne Ravn-Song",
            "Volf Deep-Sea", "Skald Wolf-Son", "Gorn Skull-Crag", "Arin Blood-Snow",
            "Tane Fog-Bearer", "Krell Jarl-Killer", "Rahn Orca-Tooth", "Hauk Runes-Carver",
            "Jarl Under-Ice", "Sorn Crag-Walker", "Keldon Deep-Root", "Daelen Mist-Weaver",
            "Vex Timber-Fall", "Koda Ridge-Runner", "Rone Stone-Mason", "Blind Butcher",
            "Butcher of Bridge", "Nameless One", "King of Dirt", "Dusty Dan",
            "Iron-Jaw Joe", "Slippery Pete", "Rat-Face Ray", "No-Ear Ned",
            "Alaric Unbound", "Cedric Cursed", "Thunder-Foot", "Flame-Tongue",
            "Storm-King", "Iron-Will", "Black-Reign", "Gore-Master",
            "Void-Stalker", "Soul-Eater", "Grave-Ward", "Marrow-Drinker",
            "Shadow-Stalker", "Blood-Feast", "Wicked-Hand", "Dark-Herald",
            "Skull-Cracker", "Flesh-Ripper", "Bone-Shatter", "Venom-Spit",
            "Dread-Lord", "Chaos-Bringer", "Night-Stalker", "Iron-Clad",
            "Steel-Fang", "Wolf-King", "Bear-Heart", "Storm-Caller",
            "Frost-Born", "Sun-Slayer", "Moon-Dancer", "Star-Killer",
            "Wind-Walker", "Earth-Shaker", "Void-Touched", "Hell-Walker",
        };

        public static readonly string[] LegacyFemale = new[]
        {
            "Mora the Vicious", "Kira Deathwhisper", "Nyx Shadow-Walker", "Vesper Night-Blade",
            "Lyss the Spider", "Sybil Blood-Lust", "Sola Shadow-Cloak", "Rylee Night-Fall",
            "Kora Void-Touch", "Nyra Dark-Hand", "Miren Mist-Walker", "Crys the Shroud",
            "Nyx Void-Walker", "Mura the Scavenger", "Sela Iron-Bough", "Jora Long-Road",
            "Mara Steel-Skin", "Kora River-Witch", "Veda Mountain-Crag", "Brea Iron-Roots",
            "Mura the Lost", "Zera Salt-Skin", "Hestia Wild-Song", "Jora Dust-Devil",
            "Elara Disgraced", "Seraphina Red-Cloak", "Octavia the Renegade", "Helena Crownless",
            "Aurelia Steel-Rose", "Lyra Broken-Blade", "Beatrice Grave-Born", "Vesperia Night-Noble",
            "Isolde Vengeance-Seeker", "Clara the Merciless", "Elara the Fallen", "Seraphina War-Queen",
            "Jada the Scimitar", "Zana Wind-Dancer", "Mira Oasis-Raider", "Vanya Silk-Blade",
            "Kora Desert-Ghost", "Elin Iron-Palm", "Zora Dune-Stalker", "Bera the Fierce",
            "Vesper the Nomad", "Mara Sand-Viper", "Zene Burning-Sun", "Sora Blade-Storm",
            "Sigrid Shield-Breaker", "Thora Wave-Crusher", "Astrid Axe-Hand", "Solveig Sea-Witch",
            "Freya Fog-Walker", "Runa Runes-Carver", "Dara Deep-Root", "Morna Mist-Weaver",
            "Mara Mountain-Cat", "Isolde Ivy-Strangler", "Brenna Boulder-Crush", "Nia Night-Moss",
            "Fiona Fir-Shadow", "Zahra Sand-Viper", "Amira Amber-Eye", "Farah Fire-Silk",
            "Soraya Sun-Stung", "Layla Lost-Nomad", "Yasmin Yellow-Wind", "Nadia Night-Star",
            "Samira Salt-Wind", "Hala Horizon-Eyes", "Rania Rough-Rider", "Sera Steel-Soul",
            "Nyx Night-Knife", "Tess Trap-Setter", "Fay Fate-Sealer", "Muddy Marge",
            "Mura the Unbound", "Kora Void-Blade", "Nyx Night-Veil", "Miren Fog-Walker",
            "Crys Shroud-Master", "Mara Steel-Hide", "Mura Lost-Soul", "Octavia Renegade",
            "Isolde Vengeance", "Clara Merciless", "Elara Fallen", "Jada Scimitar",
            "Mora Vicious-Eye", "Kira Grave-Stalker", "Nyx Quick-Silver", "Vesper Whisper-Death",
            "Lyss Dark-Whisper", "Sybil Ghost", "Sola Stalker", "Rylee Serpent",
            "Kora Faceless", "Nyra Shifty", "Miren Traitor", "Crys Void-Walker",
            "Nyx Exile", "Mura Grey-Wolf", "Sela Outcast", "Jora Nomad",
            "Mara Wolf-Tooth", "Kora Sea-Witch", "Veda Maelstrom", "Brea Hard-Luck",
            "Mura Fern-Stalker", "Zera Bramble-King", "Hestia Echo-Caller",
        };

        // للتوافق مع أي كود قديم يقرأ BanditNames.Legacy (لازم تبقى بعد المصفوفتين)
        public static readonly string[] Legacy = LegacyMale.Concat(LegacyFemale).ToArray();
    }
}
