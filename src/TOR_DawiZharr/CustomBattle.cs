// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Core;
using TOR_Core.BattleMechanics.AI;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Dawi-Zharr battle AI personality (Anders 2026-12-06: "build custom values for dawi-zharr"). TOR gives
    /// each culture weights for its formation AI (TORCultureBattleSettings.GetPersonality); an unknown culture gets
    /// the neutral default. Ours, against TOR's Dawi (charge 0.8, defend 1.2, skirmish 0.3, engage 1.2, retreat
    /// 2.0, stand and fight):
    /// - Firepower first: they hold and wait longer than the Dawi (engage 1.4), so the guns, Fireglaives and
    ///   artillery can work before the lines meet.
    /// - Then the slaves are driven in: unlike the Dawi they always keep some charge impulse (minimum 0.3), with
    ///   charge 1.0, since the overseers send the hobgoblins and orcs forward under the lash.
    /// - Hold the line: defend 1.3, stand and fight (do not chase), little skirmishing (0.3).
    /// - Retreat resistance 1.8: the Infernal Guard do not break, but the hobgoblins are cowards and lower it.
    /// </summary>
    [HarmonyPatch(typeof(TORCultureBattleSettings), nameof(TORCultureBattleSettings.GetPersonality))]
    internal static class DawiZharrBattlePersonality
    {
        private static void Postfix(string cultureId, ref TORCultureBattleSettings.BattlePersonality __result)
        {
            if (cultureId != CultureGaps.CultureId) return;
            __result = new TORCultureBattleSettings.BattlePersonality
            {
                ChargeWeightMultiplier = 1.0f,
                DefendWeightMultiplier = 1.3f,
                SkirmishWeightMultiplier = 0.3f,
                EngagementDistanceMultiplier = 1.4f,
                RetreatResistance = 1.8f,
                PreferStandAndFight = true,
                ChargeWeightMinimum = 0.3f,
            };
        }
    }

    /// <summary>
    /// The Dawi-Zharr in custom battle (Anders 2026-12-06). TOR replaces the game's custom battle lists with its own
    /// hardcoded ones (CustomBattlePatches: six cultures, a list of commanders, a default troop per culture), so we
    /// add ours after them. The commanders are custom battle copies of two of our lords (dz_custombattle.xml, loaded
    /// for custom games only, with their spells in dz_extendedunitproperties.xml). Troop picks need nothing more:
    /// TOR's filter takes any troop of the culture whose id starts with tor_.
    /// The targets are found by name, and each patch skips itself if the CustomBattle module is not loaded (TOR does
    /// not depend on it). If it is loaded and a target is still missing, that is an error in the log: until 2026-12-22 the
    /// names lacked the second ".CustomBattle", every patch skipped in silence, and we were never in custom battle.
    /// </summary>
    internal static class DawiZharrCustomBattle
    {
        public static readonly string[] Commanders = { "tor_cd_custombattle_sorcerer", "tor_cd_custombattle_overlord", AstragothWalker.Commander };
        public const string DefaultTroop = "tor_cd_hobgoblin_recruit";
        private const string Data = "TaleWorlds.MountAndBlade.CustomBattle.CustomBattle.CustomBattleData";
        private const string Helper = "TaleWorlds.MountAndBlade.CustomBattle.CustomBattle.CustomBattleHelper";

        private static MethodBase Getter(string type, string property)
        {
            var t = AccessTools.TypeByName(type);
            return t == null ? null : AccessTools.PropertyGetter(t, property);
        }

        /// <summary>True if the target exists. Missing although the module is loaded: say so in the log.</summary>
        private static bool Found(MethodBase target, string what)
        {
            if (target != null) return true;
            if (System.AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "TaleWorlds.MountAndBlade.CustomBattle"))
                ModLog.Error("custom battle: " + what + " not found in this game version; Dawi Zharr left out of it");
            return false;
        }

        [HarmonyPatch]
        internal static class Factions
        {
            private static bool Prepare() => Found(TargetMethod(), "the culture list");
            private static MethodBase TargetMethod() => Getter(Data, "Factions");

            private static void Postfix(ref IEnumerable<BasicCultureObject> __result)
            {
                var culture = Game.Current?.ObjectManager.GetObject<BasicCultureObject>(CultureGaps.CultureId);
                if (culture == null || __result == null || __result.Contains(culture)) return;
                // the culture's button asks for a brush by its name and gets null, a likely crash, if there is none
                if (!UiSprites.HasCultureButton())
                {
                    ModLog.Error("custom battle: no button for our culture, left out of the list");
                    return;
                }
                __result = __result.Concat(new[] { culture }).ToList();
            }
        }

        [HarmonyPatch]
        internal static class Characters
        {
            private static bool Prepare() => Found(TargetMethod(), "the commander list");
            private static MethodBase TargetMethod() => Getter(Data, "Characters");

            private static void Postfix(ref IEnumerable<BasicCharacterObject> __result)
            {
                if (__result == null || Game.Current == null) return;
                var list = __result.ToList();
                var added = Commanders.Select(id => Game.Current.ObjectManager.GetObject<BasicCharacterObject>(id))
                    .Where(c => c != null && !list.Contains(c)).ToList();
                if (added.Count > 0) __result = list.Concat(added).ToList();
                ModLog.Info("custom battle: " + added.Count + " commanders added: " + string.Join(", ", added.Select(c => c.StringId)));
            }
        }

        /// <summary>
        /// Who is no soldier stays out of the custom battle picks (systems review 2026-12-10): TOR's filter
        /// (CustomBattlePatches, a prefix on ArmyCompositionItemVM.IsValidUnitItem) offers every tor_ troop of the
        /// culture.
        /// </summary>
        [HarmonyPatch]
        internal static class HideNonSoldiers
        {
            // a slave by occupation, but a battle troop: loads the Dreadquake and Deathshrieker (GunSlaves.cs; Anders
            // 2026-12-17: the loader was missing from the picks)
            private static bool SlaveSoldier(string id) => id == GunLoaders.OgreId;

            private static bool Prepare() => Found(TargetMethod(), "the troop filter");

            private static MethodBase TargetMethod()
            {
                var t = AccessTools.TypeByName("ArmyCompositionItemVM");
                return t == null ? null : AccessTools.Method(t, "IsValidUnitItem");
            }

            private static void Postfix(BasicCharacterObject o, ref bool __result)
            {
                if (!__result || o == null || o.Culture?.StringId != CultureGaps.CultureId) return;
                // heroes (the commanders) and townsfolk, caravan masters and other non-soldiers
                if (SlaveSoldier(o.StringId)) return;
                // the Iron Daemon and the Daemon's Tongue are picked as cavalry, once their models are published
                if (IronDaemonMissionLogic.IsMachineTroop(o) && !IronDaemonMissionLogic.Published) { __result = false; return; }
                if (Commanders.Contains(o.StringId) || o.IsHero || Civilians.Value.Contains(o.StringId))
                    __result = false;
            }

            // Our characters who are no soldiers, from our own files: custom battle builds plain BasicCharacterObjects, which
            // have no occupation to ask (2026-12-22: the barber, the merchants and the beggar would all have been troops)
            private static readonly System.Lazy<HashSet<string>> Civilians = new(ReadCivilians);

            private static HashSet<string> ReadCivilians()
            {
                var ids = new HashSet<string>();
                foreach (var file in new[] { "dz_troops.xml", "dz_townspeople.xml" })
                {
                    try
                    {
                        var path = System.IO.Path.Combine(TaleWorlds.ModuleManager.ModuleHelper.GetModuleFullPath(SubModule.ModuleId), "ModuleData", file);
                        foreach (var c in System.Xml.Linq.XDocument.Load(path).Descendants("NPCCharacter"))
                        {
                            var occupation = (string)c.Attribute("occupation");
                            if (occupation != "Soldier" && occupation != "Mercenary") ids.Add((string)c.Attribute("id"));
                        }
                    }
                    catch (System.Exception e)
                    {
                        ModLog.Error("custom battle: " + file + " not read, its townsfolk may show as troops: " + e.Message);
                    }
                }
                return ids;
            }
        }

        /// <summary>
        /// The troop types ticked from the start (Anders 2026-12-22: his army was only recruits, archers and Wolf Raiders).
        /// The screen ticks one type for each of the four sliders and leaves the rest to the + button beside it; ours starts
        /// with a mix across the tiers instead, split evenly by the game. The + button still changes it.
        /// </summary>
        [HarmonyPatch]
        internal static class StartingTroops
        {
            // in the order of ArmyCompositionItemVM.CompositionType: melee infantry, ranged infantry, cavalry, horse archers
            private static readonly string[][] Mix =
            {
                new[] { "tor_cd_hobgoblin_cutthroat", "tor_cd_hobgoblin_veteran_cutthroat", "tor_cd_black_orc", "tor_cd_warrior",
                        "tor_cd_infernal_guard_initiate", "tor_cd_infernal_guard" },
                new[] { "tor_cd_hobgoblin_archer", "tor_cd_hobgoblin_marksman", "tor_cd_blunderbusser", "tor_cd_blunderbusser_veteran",
                        "tor_cd_infernal_guard_fireglaive" },
                new[] { "tor_cd_hobgoblin_wolf_lancer" },
                new[] { "tor_cd_hobgoblin_wolf_raider", "tor_cd_hobgoblin_wolf_ravager", "tor_cd_hobgoblin_khan_guard" },
            };

            private static bool Prepare() => Found(TargetMethod(), "the starting troops");

            private static MethodBase TargetMethod()
            {
                var t = AccessTools.TypeByName("ArmyCompositionItemVM");
                return t == null ? null : AccessTools.Method(t, "GetDefaultCharacters");
            }

            private static void Postfix(object __instance, BasicCultureObject ____culture, ref TaleWorlds.Library.MBReadOnlyList<BasicCharacterObject> __result)
            {
                // read by hand: the slider's type is an enum of a module we do not reference
                var field = AccessTools.Field(__instance.GetType(), "_type");
                int type = field == null ? -1 : System.Convert.ToInt32(field.GetValue(__instance));
                if (____culture?.StringId != CultureGaps.CultureId || type < 0 || type >= Mix.Length) return;
                var troops = Mix[type].Select(id => Game.Current?.ObjectManager.GetObject<BasicCharacterObject>(id)).Where(c => c != null).ToList();
                if (troops.Count > 0) __result = new TaleWorlds.Library.MBList<BasicCharacterObject>(troops);
            }
        }

        [HarmonyPatch]
        internal static class DefaultTroopFor
        {
            private static bool Prepare() => Found(TargetMethod(), "the default troop");

            private static MethodBase TargetMethod()
            {
                var t = AccessTools.TypeByName(Helper);
                return t == null ? null : AccessTools.Method(t, "GetDefaultTroopOfFormationForFaction");
            }

            private static void Postfix(ref BasicCharacterObject __result, BasicCultureObject culture)
            {
                if (culture?.StringId != CultureGaps.CultureId) return;
                __result = Game.Current?.ObjectManager.GetObject<BasicCharacterObject>(DefaultTroop) ?? __result;
            }
        }

        /// <summary>
        /// No more steam engines on a side than DzSettings.CustomBattleSteamEngines (Anders 2026-12-27: "yes add a cap"; 61 were fielded once, a
        /// whole cavalry share of a large army). In a campaign the places for war machines limit them at the Forge; a custom battle has no Forge,
        /// so the army is cut as it is put together: each side's machines are counted as they are added, and those past the cap are left out
        /// (the army is that much smaller). The player is told once a battle.
        /// </summary>
        [HarmonyPatch(typeof(TaleWorlds.MountAndBlade.CustomBattleCombatant), nameof(TaleWorlds.MountAndBlade.CustomBattleCombatant.AddCharacter))]
        internal static class MachineCap
        {
            private sealed class Count { public int Machines; public bool Told; }
            private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TaleWorlds.MountAndBlade.CustomBattleCombatant, Count> Counts = new();

            private static bool Prefix(TaleWorlds.MountAndBlade.CustomBattleCombatant __instance, BasicCharacterObject characterObject, ref int number)
            {
                try
                {
                    if (!IronDaemonMissionLogic.IsMachineTroop(characterObject) || number <= 0) return true;
                    var count = Counts.GetOrCreateValue(__instance);
                    int room = System.Math.Max(0, DzSettings.CustomBattleSteamEngines - count.Machines);
                    if (number > room)
                    {
                        ModLog.Info("custom battle: " + number + " " + characterObject.StringId + " asked for, " + room + " let in (at most " + DzSettings.CustomBattleSteamEngines + " steam engines a side)");
                        if (!count.Told)
                            TaleWorlds.Library.InformationManager.DisplayMessage(new TaleWorlds.Library.InformationMessage(
                                new TaleWorlds.Localization.TextObject("{=dz_custom_machine_cap}No more than {CAP} steam engines take the field on a side; the rest stay in the yards.")
                                    .SetTextVariable("CAP", DzSettings.CustomBattleSteamEngines).ToString()));
                        count.Told = true;
                        number = room;
                    }
                    count.Machines += number;
                    return number > 0;
                }
                catch (System.Exception e)
                {
                    ModLog.Error("custom battle, steam engine cap: " + e.Message);
                    return true;
                }
            }
        }
    }
}
