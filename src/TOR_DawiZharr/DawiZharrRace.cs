// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The dawi_zharr race (Anders 2026-12-06: "build a seperate dawi_zharr race", for chaos dwarf faces with tusks and
    /// a more evil sneer). It is TOR's dwarf race copied (dz_skins.xml, tools/oneoff/gen_dawi_zharr_race.py) with
    /// wider sneer sliders, its own animation sets and monsters, and every Dawi-Zharr dwarf uses it. TOR decides who
    /// is a dwarf by comparing the race with "dwarf" (CharacterObjectExtensions.IsDwarf and HeroExtensions.IsDwarf:
    /// dwarf dialogue, no riding, dwarf stats, arena and tournament rules, the face editor); our race has to count:
    /// - The three IsDwarf methods get a postfix: a dawi_zharr character is a dwarf.
    /// - The JIT may copy such a small method into its callers, where the postfix never runs. So every TOR method
    ///   known to call IsDwarf (TOR 9df5442: DwarfCallers) is also rewritten to call ours instead (a transpiler on the
    ///   caller, which inlining cannot undo).
    /// - TOR lowers the portrait camera for the races named "dwarf" and "goblin"; ours get the same (Portrait).
    /// Not covered: TOR's greenskin career button compares races itself (a greenskin ability's targets) and treats
    /// our dwarfs as it does other non-dwarf races.
    /// </summary>
    internal static class DawiZharrRace
    {
        public const string Id = "dawi_zharr";
        private static int _index = -1;

        /// <summary>The race's index, or -1 when the engine did not load it (then GetRaceOrDefault gives human, 0).</summary>
        public static int Index
        {
            get
            {
                if (_index < 0)
                {
                    int i = FaceGen.GetRaceOrDefault(Id);
                    _index = i > 0 && FaceGen.GetRaceNames().ElementAtOrDefault(i) == Id ? i : int.MaxValue;
                }
                return _index == int.MaxValue ? -1 : _index;
            }
        }

        /// <summary>One of our dwarfs. Astragoth on his walker, a race of its own, still is one (AstragothWalker).</summary>
        public static bool Is(BasicCharacterObject character) =>
            character != null && Index > 0 && character.Race == Index || AstragothWalker.IsWalker(character);

        // TOR's IsDwarf, extended to our race; the transpiler points TOR's callers here.
        public static bool IsDwarf(BasicCharacterObject character) => CharacterObjectExtensions.IsDwarf(character) || Is(character);
        public static bool IsDwarf(CharacterObject character) => CharacterObjectExtensions.IsDwarf(character) || Is(character);
        public static bool IsDwarf(Hero hero) => HeroExtensions.IsDwarf(hero) || Is(hero?.CharacterObject);

        /// <summary>At each session start the faces no data can hold: ordinary beards for our heroes, the clan leaders' own.
        /// And Astragoth's sons, should he ever have any, are dwarfs.</summary>
        internal sealed class DwarfHeroesBehavior : CampaignBehaviorBase
        {
            public override void RegisterEvents()
            {
                CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => FixFaces());
                CampaignEvents.HeroCreated.AddNonSerializedListener(this, (hero, born) => AstragothWalker.MakeDwarf(hero)); // his sons
            }

            public override void SyncData(IDataStore dataStore) { }

            private static void FixFaces()
            {
                try
                {
                    if (Index <= 0) return;
                    BlazingBeards.FixHeroes();
                    LeaderFaces.Apply(); // the clan leaders' own beards, Zhatan's grey-white hair
                }
                catch (Exception e)
                {
                    ModLog.Error("dawi_zharr heroes' faces: " + e.Message);
                }
            }
        }

        /// <summary>
        /// Race-locked armour (Anders 2026-12-09: "the dawi armors don't have the flag/trait to allow dawi-zharr to wear
        /// them"). TOR's ExtendedItemObjectManager.CanCharacterUseItemBasedOnRace compares the character's race with
        /// the item's RaceLock by index (character.Race == FaceGen.GetRaceOrDefault(RaceLock)), so an item locked to
        /// "dwarf" (TOR's dwarf armour, our tor_cd_ copies, the Infernal Guard helms) refused our race in the inventory,
        /// and its tooltip line showed red. Our dwarfs may wear what TOR's may. At game start: the class has static fields
        /// read from TOR's paths, and patching runs its static constructor.
        /// </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TOR_Core.Items.ExtendedItemObjectManager), nameof(TOR_Core.Items.ExtendedItemObjectManager.CanCharacterUseItemBasedOnRace))]
        internal static class DwarfRaceLock
        {
            private static void Postfix(ItemObject item, BasicCharacterObject character, ref bool __result)
            {
                if (__result || item == null || !Is(character) || AstragothWalker.IsWalker(character)) return; // a dwarf's armour does not fit the walker
                try
                {
                    if (item.GetTorSpecificDataReadOnly()?.RaceLock == "dwarf") __result = true;
                }
                catch (Exception e)
                {
                    ModLog.Error("dawi_zharr race lock: " + e.Message);
                }
            }
        }

        /// <summary>
        /// TOR's CanCharacterUseItem refuses every mountable item to any dwarf ("Dwarfs cannot use mounts"), and our race is a dwarf there. The Iron
        /// Daemon and the Daemon's Tongue, items only their own troops have (Anders 2026-12-23), pass for dwarfs; every other mount stays forbidden
        /// to them. At game start, as above.
        /// </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TOR_Core.Items.ExtendedItemObjectManager), nameof(TOR_Core.Items.ExtendedItemObjectManager.CanCharacterUseItem))]
        internal static class MachinesForDwarfs
        {
            private static void Postfix(ItemObject item, ref bool __result)
            {
                if (!__result && IronDaemonMissionLogic.IsMachineItem(item)) __result = true;
            }
        }

        [HarmonyPatch]
        internal static class IsDwarfPostfix
        {
            private static IEnumerable<MethodBase> TargetMethods() => DwarfChecks.Keys;

            private static void Postfix(object __0, ref bool __result)
            {
                if (__result) return;
                __result = __0 is Hero hero ? Is(hero.CharacterObject) : Is(__0 as BasicCharacterObject);
            }
        }

        /// <summary>TOR's IsDwarf methods and ours with the same parameters.</summary>
        private static readonly Dictionary<MethodBase, MethodInfo> DwarfChecks = new()
        {
            [AccessTools.Method(typeof(CharacterObjectExtensions), nameof(CharacterObjectExtensions.IsDwarf), new[] { typeof(BasicCharacterObject) })]
                = AccessTools.Method(typeof(DawiZharrRace), nameof(IsDwarf), new[] { typeof(BasicCharacterObject) }),
            [AccessTools.Method(typeof(CharacterObjectExtensions), nameof(CharacterObjectExtensions.IsDwarf), new[] { typeof(CharacterObject) })]
                = AccessTools.Method(typeof(DawiZharrRace), nameof(IsDwarf), new[] { typeof(CharacterObject) }),
            [AccessTools.Method(typeof(HeroExtensions), nameof(HeroExtensions.IsDwarf), new[] { typeof(Hero) })]
                = AccessTools.Method(typeof(DawiZharrRace), nameof(IsDwarf), new[] { typeof(Hero) }),
        };

        // TOR's classes whose methods call IsDwarf. An offline scan of the installed v1.3.15 TOR_Core.dll (2026-12-06)
        // found 14 such methods in these classes (and IsDwarf(CharacterObject) itself, covered by the postfix); the
        // scan below patches only methods that really contain the call.
        private static readonly string[] DwarfCallers =
        {
            "TOR_Core.CampaignMechanics.CustomDialogs.ConversationTags.IsDwarfTag",
            "TOR_Core.CampaignMechanics.CustomDialogs.ConversationTags.PlayerIsDwarfTag",
            "TOR_Core.HarmonyPatches.ArenaPracticeFightMissionController_Patch", // file ArenaPracticePatch.cs
            "TOR_Core.HarmonyPatches.FaceGenPatches",
            "TOR_Core.HarmonyPatches.TournamentFightMissionController_Patch", // file TournamentPatches.cs
            "TOR_Core.Items.ExtendedItemObjectManager",
            "TOR_Core.Models.TORAgentApplyDamageModel",
            "TOR_Core.Models.TORAgentStatCalculateModel",
            "TOR_Core.Models.TORCharacterDevelopmentModel",
            "TOR_Core.Models.TORCharacterStatsModel",
            "TOR_Core.Models.TORTournamentModel",
        };

        [HarmonyPatch]
        internal static class Callers
        {
            private static List<MethodBase> _targets;

            private static bool Prepare() => Targets().Count > 0;

            private static IEnumerable<MethodBase> TargetMethods() => Targets();

            private static List<MethodBase> Targets()
            {
                if (_targets != null) return _targets;
                _targets = new List<MethodBase>();
                var assembly = typeof(CharacterObjectExtensions).Assembly;
                foreach (var name in DwarfCallers)
                {
                    var type = assembly.GetType(name);
                    if (type == null)
                    {
                        ModLog.Error("dawi_zharr race: TOR type " + name + " not found");
                        continue;
                    }
                    // the class and its nested ones (lambdas and iterators live there)
                    foreach (var t in new[] { type }.Concat(type.GetNestedTypes(AccessTools.all)))
                        foreach (var method in t.GetMethods(AccessTools.allDeclared).Cast<MethodBase>()
                                     .Concat(t.GetConstructors(AccessTools.allDeclared)))
                            if (!method.IsAbstract && CallsIsDwarf(method)) _targets.Add(method);
                }
                ModLog.Info("dawi_zharr race: " + _targets.Count + " TOR methods that ask IsDwarf now ask ours");
                return _targets;
            }

            private static bool CallsIsDwarf(MethodBase method)
            {
                try
                {
                    if (method.GetMethodBody() == null) return false;
                    return PatchProcessor.ReadMethodBody(method).Any(op => op.Value is MethodBase called && DwarfChecks.ContainsKey(called));
                }
                catch
                {
                    return false;
                }
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                foreach (var code in instructions)
                {
                    if ((code.opcode == OpCodes.Call || code.opcode == OpCodes.Callvirt) && code.operand is MethodBase called
                        && DwarfChecks.TryGetValue(called, out var ours))
                    {
                        code.opcode = OpCodes.Call;
                        code.operand = ours;
                    }
                    yield return code;
                }
            }
        }

        /// <summary>
        /// TOR lowers the troop portrait camera for the races named "dwarf" and "goblin" (TableauRenderPatches). Ours have names of
        /// their own: without this the recruitment panel showed only the hobgoblins' spears, the body below the picture (Anders's
        /// play test 2026-12-26). The game takes these pictures at scale 1 whatever the race's size (CharacterSpawner), so a hobgoblin
        /// is as tall as a goblin there and gets the goblin's figure. The ogre stands on the orc skeleton, which TOR leaves alone.
        /// A Bull Centaur's head is 0.25 m above a man's at scale 1 (2026-12-28, by his skeleton; not seen in game yet): his camera goes up.
        /// </summary>
        [HarmonyPatch]
        internal static class Portrait
        {
            private static MethodBase TargetMethod()
            {
                var type = AccessTools.TypeByName("TaleWorlds.MountAndBlade.View.Tableaus.Thumbnails.CharacterThumbnailCache");
                return type == null ? null : AccessTools.Method(type, "CreateCharacterBaseEntity");
            }

            private static bool _missing, _failed;

            private static bool Prepare()
            {
                if (TargetMethod() != null) return true;
                // Harmony skips the class without a word: say so, or the portraits show spears again and no log tells why
                if (!_missing) ModLog.Error("portraits: the game's CharacterThumbnailCache.CreateCharacterBaseEntity is gone, hobgoblins and dwarfs stand below their pictures");
                _missing = true;
                return false;
            }

            private static void Postfix(CharacterCode characterCode, ref Camera camera)
            {
                try
                {
                    if (camera == null || characterCode == null) return;
                    string race = FaceGen.GetRaceNames()?.ElementAtOrDefault(characterCode.Race);
                    float lower = race == Id ? 0.22f : race == "hobgoblin" ? 0.5f : race == BullCentaur.RaceId ? -0.25f : 0f;
                    if (lower == 0f) return;
                    var frame = camera.Frame;
                    frame.origin.z -= lower;
                    camera.Frame = frame;
                }
                catch (Exception e)
                {
                    if (!_failed) ModLog.Error("portraits: " + e.Message);
                    _failed = true;
                }
            }
        }
    }
}
