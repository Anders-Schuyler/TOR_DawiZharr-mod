// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using TaleWorlds.ModuleManager;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The settings file (design review 2026-12-24, 4.5, "as TOR has"; Anders 2026-12-27: "Start with the settings file for the balance
    /// numbers"): the balance numbers a player or Anders may want to tune without a new build.
    /// Each field below is one setting: its value here is the default, the attribute gives its group, the lowest and highest value taken
    /// and the words written beside it in the file. The classes that use a number read it from here through a property of the old
    /// constant's name (e.g. TaskmasterBehavior.BlackOrcPrice).
    /// Read once, the first time any number is asked for (static constructor), from two files, the second winning:
    ///   1. ModuleData/dz_custom_xmls/dz_config.xml in the module: every setting at its default. A Workshop update writes it anew.
    ///   2. Documents/Mount and Blade II Bannerlord/Configs/TOR_DawiZharr_settings.xml: the player's own, any number of the settings,
    ///      untouched by updates. Not there unless the player makes it (a copy of the first, or a few lines of it).
    /// A value that cannot be read keeps its default; one outside its range is set to the nearest end; both are logged, and so is every
    /// number that differs from its default (a bug report then shows a changed game).
    /// tools/settings_file.py writes file 1 from this class and validate.py checks that they agree: after a change here run it with --write.
    /// Keep to plain literals and one field a line: the tool reads this file as text.
    /// Texts in the game and the guide name some defaults (a price in a dialogue line): they do not follow a changed setting.
    /// </summary>
    internal static class DzSettings
    {
        [AttributeUsage(AttributeTargets.Field)]
        internal sealed class SettingAttribute : Attribute
        {
            public readonly string Group, About;
            public readonly double Min, Max;
            public SettingAttribute(string group, double min, double max, string about) { Group = group; Min = min; Max = max; About = about; }
        }

        // ---------- Blackshard
        [Setting("Blackshard", 20, 1000, "Denars one Blackshard is worth wherever denars or goods are turned into it: the Daemonsmiths' spell prices, the Blackshard asked for the Forge's arms and armour, and the furnaces' yield for gear (four times this in gear's worth for one Blackshard).")]
        public static int BlackshardDenars = 100;
        [Setting("Blackshard", 0.5, 5, "The furnaces' yield for an orc prisoner, times this (rounded up).")]
        public static float PrisonerOrcFactor = 1.25f;
        [Setting("Blackshard", 0.5, 5, "The furnaces' yield for a prisoner of the western Dawi, times this (rounded up).")]
        public static float PrisonerDawiFactor = 1.5f;
        [Setting("Blackshard", 0, 1000, "Blackshard every Dawi Zharr lord's clan earns a week for its promotions, guns and machines.")]
        public static int LordClanWeeklyBlackshard = 40;
        [Setting("Blackshard", 100, 5000, "The most Blackshard a lord's clan can hold.")]
        public static int LordClanBlackshardCap = 2000;
        [Setting("Blackshard", 0, 100, "Blackshard the furnaces give for one prisoner, by troop tier: eight numbers, tier 0 to tier 7 and above.")]
        public static int[] PrisonerBlackshardByTier = { 1, 1, 2, 3, 5, 7, 10, 13 };

        // ---------- The Forge Muster
        [Setting("The Forge Muster", 0, 1000, "Blackshard for one Black Orc at the Forge Muster.")]
        public static int BlackOrcBlackshard = 25;
        [Setting("The Forge Muster", 0, 1000, "Blackshard for one engineer at the Forge Muster.")]
        public static int EngineerBlackshard = 10;
        [Setting("The Forge Muster", 0, 5000, "Blackshard for one K'daai Fireborn at the Forge Muster.")]
        public static int KdaaiBlackshard = 100;
        [Setting("The Forge Muster", 0, 5000, "Blackshard for one Bull Centaur at the Forge Muster.")]
        public static int BullCentaurBlackshard = 75;
        [Setting("The Forge Muster", 0.05, 3, "A goblin thrall's price in denars, as a share of what the culture's basic recruit costs you.")]
        public static float GoblinThrallGoldShare = 0.4f;
        [Setting("The Forge Muster", 0.05, 3, "An orc thrall's price in denars, as a share of what the culture's basic recruit costs you.")]
        public static float OrcThrallGoldShare = 0.6f;
        [Setting("The Forge Muster", 0, 200, "Black Orcs a town's Forge Muster has each week: at least.")]
        public static int BlackOrcStockMin = 5;
        [Setting("The Forge Muster", 0, 200, "Black Orcs a town's Forge Muster has each week: at most.")]
        public static int BlackOrcStockMax = 15;
        [Setting("The Forge Muster", 0, 200, "Engineers a week: at least.")]
        public static int EngineerStockMin = 2;
        [Setting("The Forge Muster", 0, 200, "Engineers a week: at most.")]
        public static int EngineerStockMax = 4;
        [Setting("The Forge Muster", 0, 200, "Bull Centaurs a week: at least.")]
        public static int BullCentaurStockMin = 5;
        [Setting("The Forge Muster", 0, 200, "Bull Centaurs a week: at most.")]
        public static int BullCentaurStockMax = 15;
        [Setting("The Forge Muster", 0, 200, "Goblin thralls a week: at least.")]
        public static int GoblinThrallStockMin = 10;
        [Setting("The Forge Muster", 0, 200, "Goblin thralls a week: at most.")]
        public static int GoblinThrallStockMax = 25;
        [Setting("The Forge Muster", 0, 200, "Orc thralls a week: at least.")]
        public static int OrcThrallStockMin = 5;
        [Setting("The Forge Muster", 0, 200, "Orc thralls a week: at most.")]
        public static int OrcThrallStockMax = 12;
        [Setting("The Forge Muster", 0, 200, "Ogre Loaders a week: at least.")]
        public static int OgreStockMin = 2;
        [Setting("The Forge Muster", 0, 200, "Ogre Loaders a week: at most.")]
        public static int OgreStockMax = 4;

        // ---------- The great guns
        [Setting("The great guns", 0, 5000, "Blackshard for a Magma Cannon.")]
        public static int MagmaCannonBlackshard = 120;
        [Setting("The great guns", 0, 2000000, "Denars for a Magma Cannon.")]
        public static int MagmaCannonDenars = 25000;
        [Setting("The great guns", 0, 5000, "Blackshard for a Deathshrieker Rocket Launcher.")]
        public static int DeathshriekerBlackshard = 140;
        [Setting("The great guns", 0, 2000000, "Denars for a Deathshrieker Rocket Launcher.")]
        public static int DeathshriekerDenars = 40000;
        [Setting("The great guns", 0, 5000, "Blackshard for a Dreadquake Mortar.")]
        public static int DreadquakeBlackshard = 160;
        [Setting("The great guns", 0, 2000000, "Denars for a Dreadquake Mortar.")]
        public static int DreadquakeDenars = 50000;

        // ---------- The machines
        [Setting("The machines", 0, 5000, "Blackshard for an Iron Daemon or a Daemon's Tongue.")]
        public static int MachineBlackshard = 300;
        [Setting("The machines", 0, 2000000, "Denars for an Iron Daemon or a Daemon's Tongue.")]
        public static int MachineDenars = 150000;
        [Setting("The machines", 0, 2000000, "Denars to have a machine made Hellbound.")]
        public static int HellboundDenars = 50000;
        [Setting("The machines", -100, 0, "Party morale while a machine's daily Blackshard cannot be paid.")]
        public static float UnpaidMachineMorale = -20f;
        [Setting("The machines", 0, 100, "The most steam engines on one side of a custom battle; the rest of those chosen are left out.")]
        public static int CustomBattleSteamEngines = 4;
        [Setting("The machines", 0, 2000, "A machine's wage in denars a day.")]
        public static int MachineWage = 100;
        [Setting("The machines", 0, 2000, "A Hellbound machine's wage in denars a day.")]
        public static int HellboundMachineWage = 120;

        // ---------- Dwarf troops
        [Setting("Dwarf troops", 0.5, 5, "Wage, recruitment and upgrade denars of Dawi Zharr dwarf troops, against other troops of their tier.")]
        public static float DwarfTroopCostFactor = 1.5f;

        // ---------- Hashut's altar
        [Setting("Hashut's altar", 0, 100, "The most devotion to Hashut that burning captives brings in one week.")]
        public static int SacrificeWeeklyDevotion = 10;
        [Setting("Hashut's altar", 1, 10000, "Worth of an offering (the Blackshard the Forge would have paid) that brings a blessing of 7 days.")]
        public static int SacrificeWorthForBlessing = 50;
        [Setting("Hashut's altar", 1, 10000, "Worth of an offering for a blessing of 14 days.")]
        public static int SacrificeWorthForLongerBlessing = 100;
        [Setting("Hashut's altar", 1, 10000, "Worth of an offering for a blessing of 21 days.")]
        public static int SacrificeWorthForLongestBlessing = 200;
        [Setting("Hashut's altar", 1, 5, "Hashut's Hunger: the furnaces' yield for prisoners, times this.")]
        public static float HashutsHungerYieldFactor = 1.25f;
        [Setting("Hashut's altar", 0.1, 1, "The Bull's Bargain: the Forge's Blackshard prices, times this.")]
        public static float BullsBargainPriceFactor = 0.8f;
        [Setting("Hashut's altar", 0, 10, "Fire in the Veins: added to your Winds of Magic regeneration.")]
        public static float FireInTheVeinsWinds = 1f;

        // ---------- Edicts and the Tower
        [Setting("Edicts and the Tower", 7, 400, "Days from one Edict of the Tower to the next.")]
        public static int EdictDaysBetween = 42;
        [Setting("Edicts and the Tower", 3, 400, "Days to meet an Edict.")]
        public static int EdictDaysToMeet = 30;
        [Setting("Edicts and the Tower", 3, 400, "Days to meet an Edict that asks for a fortress.")]
        public static int EdictDaysToConquer = 60;
        [Setting("Edicts and the Tower", 0, 5000, "The Tower's Gift after three Edicts met in a row, when it is Blackshard.")]
        public static int TowerGiftBlackshard = 300;

        // ---------- Slaves
        [Setting("Slaves", 0, 100, "Below this party morale, slaves and Black Orcs who are not held may run in the night.")]
        public static float EscapeMoraleThreshold = 30f;
        [Setting("Slaves", 0, 1, "Each one's chance a day to run at morale 0 (0.08 is 8%); it falls to nothing at the threshold.")]
        public static float EscapeMaxDailyChance = 0.08f;
        [Setting("Slaves", 0, 50, "Slaves one hobgoblin of tier 4 or above holds in your party (a Black Orc counts as three slaves).")]
        public static int SlavesHeldPerHobgoblin = 3;
        [Setting("Slaves", 0, 50, "Slaves of a town's labour that one garrison soldier holds.")]
        public static int TownSlavesHeldPerSoldier = 2;
        [Setting("Slaves", 0, 50, "Slaves that one garrison hobgoblin of tier 4 or above holds.")]
        public static int TownSlavesHeldPerOverseer = 5;
        [Setting("Slaves", 0, 1, "The highest weekly chance of a slave rising in a town (0.3 is 30%).")]
        public static float TownRisingMaxChance = 0.30f;

        // ---------- K'daai
        [Setting("K'daai", 0.5, 3, "The K'daai's running speed in battle, times this (1 is a man's).")]
        public static float KdaaiSpeedFactor = 1.5f;
        [Setting("K'daai", 0, 1000, "How strongly the K'daai's burning body glows in battle, in percent. The game's own light for the hour and the weather is reckoned in, so a number looks the same at noon and at night.")]
        public static float KdaaiGlow = 100f;
        [Setting("Glow", 0, 1000, "How strongly molten helmets, burning blades, runes, glowing beards and Astragoth's walker glow in battle, in percent. The light of the hour and the weather is reckoned in.")]
        public static float GearGlow = 100f;
        [Setting("K'daai", 0, 100, "The force a K'daai's swing needs to break through a raised shield. His blows have about 28 on average and 44 at most; other men need 70.")]
        public static float KdaaiShieldForce = 28f;
        [Setting("K'daai", 0, 50, "The most K'daai a lord's party takes from the shrine.")]
        public static int KdaaiPerLordParty = 3;
        [Setting("K'daai", 0, 50, "The most K'daai a party of Drazhoath's clan takes from the shrine.")]
        public static int KdaaiPerLegionParty = 6;

        [Setting("Bull Centaurs", 0, 1000, "Hit points a Bull Centaur has beyond a man of his level: he is rider and horse in one.")]
        public static int BullCentaurHitPoints = 150;
        [Setting("Bull Centaurs", 0.5, 3, "A Bull Centaur's running speed in battle, times this (1 is a man's; at 1.9 he keeps up with cavalry).")]
        public static float BullCentaurSpeedFactor = 1.9f;
        [Setting("Bull Centaurs", 0, 300, "How hard a Bull Centaur at a gallop hits the men he runs down, as a horse's charge damage (horses 10 to 30, demigryphs 70). 0 stops it.")]
        public static float BullCentaurCharge = 60f;
        [Setting("Bull Centaurs", 0, 50, "Bull Centaurs a lord of the Disciples of Hashut fills his party up to at a Forge.")]
        public static int BullCentaurPerDisciplesParty = 5;

        // ---------- the reading

        public const string ModuleFile = "dz_config.xml";
        public const string UserFile = "TOR_DawiZharr_settings.xml";
        private const string Root = "DawiZharrSettings";

        static DzSettings()
        {
            try
            {
                Load();
            }
            catch (Exception e)
            {
                // a static constructor that throws leaves the class unusable for the whole session: nothing may leave this block
                try { ModLog.Error("settings: " + e.GetType().Name + ": " + e.Message + " (numbers not read stay at their defaults)"); }
                catch (Exception) { }
            }
        }

        /// <summary>Does nothing: asking for it reads the files, if they have not been read.</summary>
        public static void Touch() { }

        internal static IEnumerable<FieldInfo> Fields() =>
            typeof(DzSettings).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.GetCustomAttribute<SettingAttribute>() != null);

        private static void Load()
        {
            var fields = Fields().ToDictionary(f => f.Name, StringComparer.Ordinal);
            var defaults = fields.ToDictionary(f => f.Key, f => Text(f.Value.GetValue(null)));
            var problems = new List<string>();
            string modulePath = TorDataMerge.CustomXmlPath(ModuleFile);
            string userPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mount and Blade II Bannerlord", "Configs", UserFile);
            int fromModule = File.Exists(modulePath) ? Read(modulePath, ModuleFile, fields, problems) : -1;
            int fromUser = File.Exists(userPath) ? Read(userPath, "your " + UserFile, fields, problems) : -1;
            if (fromModule < 0) problems.Add("missing " + modulePath);
            Order(fields, problems);
            // every one of them as a line of its own: ModLog.Error falls silent after five of a kind (review 2026-12-27)
            foreach (var problem in problems) ModLog.Info("[error] settings: " + problem);
            if (problems.Count > 0) ModLog.Error("settings: " + problems.Count + " fault(s) in the settings, the first: " + problems[0]);
            var changed = fields.Where(f => Text(f.Value.GetValue(null)) != defaults[f.Key])
                .Select(f => f.Key + " = " + Text(f.Value.GetValue(null)) + " (default " + defaults[f.Key] + ")").ToList();
            ModLog.Info("settings: " + fields.Count + " numbers; " + (fromUser < 0 ? "no file of your own in Configs" : fromUser + " from your " + UserFile)
                        + "; " + (changed.Count == 0 ? "all at their defaults" : "changed: " + string.Join(", ", changed)));
        }

        /// <summary>A pair named ...Min and ...Max is a range the game draws from: a least above the most would break the draw.</summary>
        internal static void Order(Dictionary<string, FieldInfo> fields, List<string> problems)
        {
            foreach (var least in fields.Where(f => f.Key.EndsWith("Min", StringComparison.Ordinal) && f.Value.FieldType == typeof(int)))
            {
                if (!fields.TryGetValue(least.Key.Substring(0, least.Key.Length - 3) + "Max", out var most) || most.FieldType != typeof(int)) continue;
                int low = (int)least.Value.GetValue(null), high = (int)most.GetValue(null);
                if (low <= high) continue;
                most.SetValue(null, low);
                problems.Add(least.Key + " (" + low + ") is above " + most.Name + " (" + high + "): " + most.Name + " set to " + low);
            }
            // the three steps of a blessing: a longer one never for less (review 2026-12-27)
            string[] steps = { nameof(SacrificeWorthForBlessing), nameof(SacrificeWorthForLongerBlessing), nameof(SacrificeWorthForLongestBlessing) };
            for (int i = 1; i < steps.Length; i++)
            {
                if (!fields.TryGetValue(steps[i - 1], out var shorter) || !fields.TryGetValue(steps[i], out var longer)) continue;
                int low = (int)shorter.GetValue(null), high = (int)longer.GetValue(null);
                if (low <= high) continue;
                longer.SetValue(null, low);
                problems.Add(steps[i - 1] + " (" + low + ") is above " + steps[i] + " (" + high + "): " + steps[i] + " set to " + low);
            }
        }

        /// <summary>Takes one file's settings. Returns how many it set; what was wrong goes to problems.</summary>
        internal static int Read(string path, string name, Dictionary<string, FieldInfo> fields, List<string> problems)
        {
            var doc = new XmlDocument();
            try
            {
                doc.Load(path);
            }
            catch (Exception e)
            {
                problems.Add(name + " cannot be read (" + e.Message + "): not used");
                return 0;
            }
            int set = 0;
            var nodes = doc.SelectNodes("/" + Root + "/Setting");
            if (nodes == null) return 0;
            foreach (XmlNode node in nodes)
            {
                string key = node.Attributes?["name"]?.Value, raw = node.Attributes?["value"]?.Value;
                if (string.IsNullOrEmpty(key) || raw == null) { problems.Add(name + ": a Setting without name or value"); continue; }
                if (!fields.TryGetValue(key, out var field)) { problems.Add(name + ": no setting is called '" + key + "'"); continue; }
                var about = field.GetCustomAttribute<SettingAttribute>();
                var was = field.GetValue(null);
                if (!TryParse(raw, field.FieldType, was, about, out object value, out string fault))
                {
                    problems.Add(name + ": " + key + " = \"" + raw + "\" " + fault + ": it keeps " + Text(was));
                    continue;
                }
                if (fault != null) problems.Add(name + ": " + key + " = \"" + raw + "\" " + fault + ": set to " + Text(value));
                field.SetValue(null, value);
                set++;
            }
            return set;
        }

        /// <summary>One value, or a list of as many as the default has, separated by commas. Outside the range: the nearest end, with a note in fault.</summary>
        internal static bool TryParse(string raw, Type type, object was, SettingAttribute about, out object value, out string fault)
        {
            value = null;
            fault = null;
            bool list = type.IsArray, whole = (list ? type.GetElementType() : type) == typeof(int);
            var parts = list ? raw.Split(',') : new[] { raw };
            if (list && parts.Length != ((Array)was).Length)
            {
                fault = "must be " + ((Array)was).Length + " numbers";
                return false;
            }
            var numbers = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || double.IsNaN(number) || double.IsInfinity(number))
                {
                    fault = "is not a number (write 0.25, with a point)";
                    return false;
                }
                if (whole && Math.Abs(number - Math.Round(number)) > 1e-6)
                {
                    fault = "must be a whole number";
                    return false;
                }
                if (number < about.Min || number > about.Max)
                {
                    fault = "is outside " + about.Min.ToString(CultureInfo.InvariantCulture) + " to " + about.Max.ToString(CultureInfo.InvariantCulture);
                    number = Math.Min(about.Max, Math.Max(about.Min, number));
                }
                numbers[i] = number;
            }
            if (!list) value = whole ? (object)(int)Math.Round(numbers[0]) : (float)numbers[0];
            else if (whole) value = numbers.Select(n => (int)Math.Round(n)).ToArray();
            else value = numbers.Select(n => (float)n).ToArray();
            return true;
        }

        internal static string Text(object value)
        {
            switch (value)
            {
                case int whole: return whole.ToString(CultureInfo.InvariantCulture);
                case float number: return number.ToString("0.####", CultureInfo.InvariantCulture);
                case int[] wholes: return string.Join(", ", wholes.Select(w => w.ToString(CultureInfo.InvariantCulture)));
                case float[] numbers: return string.Join(", ", numbers.Select(n => n.ToString("0.####", CultureInfo.InvariantCulture)));
                default: return value?.ToString() ?? "";
            }
        }
    }
}
