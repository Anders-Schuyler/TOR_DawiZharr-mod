// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ModuleManager;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Keeps the Blazing Beards' glowing beards on the Blazing Beards (Anders 2026-12-09: "bannerlord beards tags can
    /// designate which beards a troop uses"). The three glowing beards (dz_blazing_..., build_blazing_beards.py) are
    /// in the race's beard list with only the style tag BlazingBeard, and the regiment's troops ask for it. A
    /// character with no beard tags at all (most lords, notables, wanderers, five soldiers) picks from every beard,
    /// glowing ones included. So when the game makes a random Dawi-Zharr man with no beard tags, he gets the tag
    /// every ordinary beard of the race carries (DawiZharrBeard, gen_dawi_zharr_race.py --blazing) instead.
    /// The patch is on the engine-facing face generator (TaleWorlds.MountAndBlade.FaceGen, reached through the
    /// IFaceGen interface, so it cannot be inlined into its callers). It stays off until dz_skins.xml carries the
    /// tag: a tag no beard has would leave the game nothing to pick. Children (under 14) are left alone: their skins
    /// have no beards. Existing faces keep their beard; the face editor still lists every beard.
    /// </summary>
    internal static class BlazingBeards
    {
        public const string OrdinaryTag = "DawiZharrBeard";
        // the notables' own beards (Anders 2026-12-18): TOR's beards 003, 004, 006 with tusks, tagged only this, which
        // the low-tier notables ask for (gen_dawi_zharr_race.py --notable); kept wherever found, like ordinary ones
        public const string NotableTag = "DawiZharrNotableBeard";
        // the beard tiers (Anders 2026-12-20, gen_dawi_zharr_race.py --tiers, beard_tiers.py): troops, notables and
        // lords ask for their tier; a man who asks for nothing draws from the two lower tiers, which carry this tag,
        // so no random townsman wears a leader's beard. Without it in dz_skins.xml, every ordinary beard as before.
        public const string CommonTag = "DawiZharrCommonBeard";
        private static bool _hasCommon;
        private static string RandomTag => _hasCommon ? CommonTag : OrdinaryTag;
        private const float MinAge = 14f;
        private static bool? _active;

        private static bool Active
        {
            get
            {
                if (_active == null)
                {
                    try
                    {
                        var path = Path.Combine(ModuleHelper.GetModuleFullPath(SubModule.ModuleId), "ModuleData", "dz_skins.xml");
                        var text = File.Exists(path) ? File.ReadAllText(path) : "";
                        _active = text.Contains("\"" + OrdinaryTag + "\"");
                        _hasCommon = text.Contains("\"" + CommonTag + "\"");
                        ModLog.Info("blazing beards: ordinary-beard guard " + (_active.Value ? "on" : "off (no " + OrdinaryTag + " tag in dz_skins.xml)")
                            + "; men without beard tags draw " + RandomTag);
                    }
                    catch (Exception e)
                    {
                        _active = false;
                        ModLog.Error("blazing beards: " + e.Message);
                    }
                }
                return _active.Value;
            }
        }

        [HarmonyPatch(typeof(TaleWorlds.MountAndBlade.FaceGen), nameof(TaleWorlds.MountAndBlade.FaceGen.GetRandomBodyProperties))]
        internal static class OrdinaryBeardsOnly
        {
            private static void Prefix(int race, bool isFemale, BodyProperties bodyPropertiesMin, ref string beardTags,
                out bool __state)
            {
                __state = beardTags != null && beardTags.Contains(BlazingTag);   // asked for a glowing beard
                if (isFemale || !string.IsNullOrEmpty(beardTags)) return;
                if (race <= 0 || race != DawiZharrRace.Index || bodyPropertiesMin.Age < MinAge || !Active) return;
                beardTags = RandomTag;
            }

            // The safety net (Anders 2026-12-10, screenshot: a Blunderbusser, no beard tags, with a glowing beard while
            // the guard above was on): whatever the engine picked, a Dawi-Zharr man who did not ask for BlazingBeard
            // never keeps a glowing beard.
            private static void Postfix(int race, bool isFemale, int seed, bool __state, ref BodyProperties __result)
            {
                if (isFemale || __state || race <= 0 || race != DawiZharrRace.Index || !Active) return;
                __result = Ordinary(__result, race, seed);
            }
        }

        public const string BlazingTag = "BlazingBeard";

        /// <summary>
        /// The glowing beards are the Blazing Beards' own, not the player's (Anders 2026-12-18: "the blazing beards
        /// should not be an option for the player"). The face editor (character creation and the barber) lists every
        /// beard of the race; this takes the BlazingBeard-tagged ones out of its list for a Dawi Zharr man. The
        /// editor finds a beard by its number (FacegenListItemVM.Index), not its place in the list, so the others
        /// keep working. A glowing beard already worn stays listed, so the editor still shows what he has.
        /// </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TaleWorlds.MountAndBlade.ViewModelCollection.FaceGenerator.FaceGenVM), "UpdateRaceAndGenderBasedResources")]
        internal static class NotInFaceEditor
        {
            private static readonly AccessTools.FieldRef<TaleWorlds.MountAndBlade.ViewModelCollection.FaceGenerator.FaceGenVM, int> SelectedRace =
                AccessTools.FieldRefAccess<TaleWorlds.MountAndBlade.ViewModelCollection.FaceGenerator.FaceGenVM, int>("_selectedRace");
            private static bool _logged;

            private static void Postfix(TaleWorlds.MountAndBlade.ViewModelCollection.FaceGenerator.FaceGenVM __instance)
            {
                try
                {
                    int race = DawiZharrRace.Index;
                    if (race <= 0 || SelectedRace(__instance) != race || __instance.SelectedGender != 0) return;
                    var blazing = TaleWorlds.MountAndBlade.MBBodyProperties.GetFacialIndicesByTag(race, 0, 30f, BlazingTag);
                    if (blazing == null || blazing.Length == 0) return;
                    var list = __instance.BeardTypes;
                    var drop = list.Where(i => !i.IsSelected && blazing.Contains(i.Index)).ToList();
                    foreach (var item in drop) list.Remove(item);
                    if (!_logged && drop.Count > 0)
                    {
                        _logged = true;
                        ModLog.Info("blazing beards: " + drop.Count + " glowing beards left out of the face editor");
                    }
                }
                catch (Exception e)
                {
                    ModLog.Error("blazing beards: face editor: " + e.Message);
                }
            }
        }
        private static int _fixedFaces;
        private static bool _listLogged;

        /// <summary>
        /// The last net, where a battle's agents are made (Anders 2026-12-10/11: Blunderbussers still showed glowing
        /// beards with the guard on, and it never logged a swap). Every Dawi-Zharr man who spawns without asking for
        /// BlazingBeard is checked; a glowing beard is swapped for an ordinary one on the agent itself, and the first
        /// few are logged with the troop, so the next log shows where they came from.
        /// </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TaleWorlds.MountAndBlade.Mission), nameof(TaleWorlds.MountAndBlade.Mission.SpawnAgent))]
        internal static class NoGlowOnSpawn
        {
            private static int _seen, _caught;

            private static void Postfix(TaleWorlds.MountAndBlade.AgentBuildData agentBuildData, TaleWorlds.MountAndBlade.Agent __result)
            {
                try
                {
                    var agent = __result;
                    if (agent == null || !agent.IsHuman || agent.IsFemale || !Active) return;
                    var character = agent.Character;
                    int race = DawiZharrRace.Index;
                    if (character == null || race <= 0 || character.Race != race) return;
                    // the player's own face is his to choose (as FixHeroes; review 2026-12-12)
                    if (character is TaleWorlds.CampaignSystem.CharacterObject co && co.HeroObject != null
                        && co.HeroObject == TaleWorlds.CampaignSystem.Hero.MainHero) return;
                    var tags = character.BodyPropertyRange?.BeardTags;
                    if (tags != null && tags.Contains(BlazingTag)) return;
                    _seen++;
                    var face = agent.BodyPropertiesValue;
                    var made = Ordinary(face, race, agent.BodyPropertiesSeed);
                    if (made.StaticProperties.Equals(face.StaticProperties)) return;
                    agent.UpdateBodyProperties(made);
                    agent.UpdateSpawnEquipmentAndRefreshVisuals(agent.SpawnEquipment);
                    if (_caught++ < 5)
                        ModLog.Info("blazing beards: caught a glowing beard at spawn on " + character.StringId
                            + " (face " + (agentBuildData != null && agentBuildData.BodyPropertiesOverriden ? "given by the caller" : "made from the troop")
                            + ", beard tags '" + (tags ?? "") + "'); " + _caught + " of " + _seen + " Dawi Zharr men so far");
                }
                catch (Exception e)
                {
                    ModLog.Error("blazing beards: spawn check: " + e.Message);
                }
            }
        }

        /// <summary>The face with a glowing beard, or with none, swapped for an ordinary one (picked by seed); others
        /// unchanged. No beard (Anders 2026-12-12: "hell-forger wanderer is beardless! this should not be"): the race
        /// has no empty beard, so a beardless man has a beard number past the race's list (a face made for another
        /// race's longer list); every Dawi-Zharr man should wear one of the ordinary beards.</summary>
        private static BodyProperties Ordinary(BodyProperties face, int race, int seed)
        {
            if (face.Age < MinAge) return face;
            try
            {
                var blazing = TaleWorlds.MountAndBlade.MBBodyProperties.GetFacialIndicesByTag(race, 0, face.Age, BlazingTag);
                if (!_listLogged)
                {
                    _listLogged = true;
                    var ordinaryList = TaleWorlds.MountAndBlade.MBBodyProperties.GetFacialIndicesByTag(race, 0, face.Age, OrdinaryTag);
                    ModLog.Info("blazing beards: glowing beards are [" + string.Join(",", blazing ?? new int[0]) + "], "
                        + (ordinaryList?.Length ?? 0) + " ordinary beards");
                }
                if (blazing == null || blazing.Length == 0) return face;
                var p = TaleWorlds.MountAndBlade.FaceGenerationParams.Create();
                p.CurrentRace = race;
                p.CurrentGender = 0;
                p.CurrentAge = face.Age;
                TaleWorlds.MountAndBlade.MBBodyProperties.GetParamsFromKey(ref p, face, false, false);
                var ordinary = Drawn(TaleWorlds.MountAndBlade.MBBodyProperties.GetFacialIndicesByTag(race, 0, face.Age, OrdinaryTag));
                if (ordinary == null || ordinary.Length == 0) return face;
                if (Array.IndexOf(ordinary, p.CurrentBeard) >= 0) return face;
                var notable = TaleWorlds.MountAndBlade.MBBodyProperties.GetFacialIndicesByTag(race, 0, face.Age, NotableTag);
                if (notable != null && Array.IndexOf(notable, p.CurrentBeard) >= 0 && p.CurrentBeard != 0) return face;
                int was = p.CurrentBeard;
                var pool = _hasCommon ? Drawn(TaleWorlds.MountAndBlade.MBBodyProperties.GetFacialIndicesByTag(race, 0, face.Age, CommonTag)) : null;
                if (pool == null || pool.Length == 0) pool = ordinary;
                p.CurrentBeard = pool[(seed & int.MaxValue) % pool.Length];
                var made = face;
                TaleWorlds.MountAndBlade.MBBodyProperties.ProduceNumericKeyWithParams(p, false, false, ref made);
                if (_fixedFaces++ < 3)
                    ModLog.Info("blazing beards: " + (Array.IndexOf(blazing, was) >= 0 ? "glowing" : "missing or unknown") + " beard "
                                + was + " swapped for ordinary beard " + p.CurrentBeard);
                return new BodyProperties(face.DynamicProperties, made.StaticProperties);
            }
            catch (Exception e)
            {
                ModLog.Error("blazing beards: " + e.Message);
                return face;
            }
        }

        /// <summary>
        /// Expert Charge Defence (Warhammer III's Blazing Beards, BACKLOG): the regiment's three troops are harder to
        /// knock down (+0.30) and back (+0.20). A troop's own knockdown values in its XML are read only in multiplayer;
        /// in the campaign TOR's agent stat model decides, so its answer is raised here (game start: TOR's model).
        /// </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TOR_Core.Models.TORAgentStatCalculateModel), "GetKnockDownResistance")]
        internal static class ChargeDefenceDown
        {
            private static void Postfix(TaleWorlds.MountAndBlade.Agent agent, ref float __result)
            {
                if (IsRegiment(agent) && __result < 1e30f) __result += 0.30f;
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch]
        internal static class ChargeDefenceBack
        {
            // TOR does not override it: the game's sandbox model's method, found through TOR's model.
            private static System.Reflection.MethodBase TargetMethod() =>
                AccessTools.Method(typeof(TOR_Core.Models.TORAgentStatCalculateModel), "GetKnockBackResistance");

            private static void Postfix(TaleWorlds.MountAndBlade.Agent agent, ref float __result)
            {
                if (IsRegiment(agent) && __result < 1e30f) __result += 0.20f;
            }
        }

        private static bool IsRegiment(TaleWorlds.MountAndBlade.Agent agent)
        {
            var id = agent?.Character?.StringId;
            return id != null && id.StartsWith("tor_cd_ror_blazing_beard_", StringComparison.Ordinal);
        }

        private static int _wanderersLogged;

        /// <summary>The ordinary beards without slot 0. The base game's and TOR's dwarf beard lists keep slot 0 empty
        /// (clean-shaven); ours has a beard there, and a face with beard 0 shows none in game (Anders 2026-12-12, Urgran
        /// the Hellforger: beard 0, "still no beard"). So slot 0 counts as no beard and such faces get another.</summary>
        private static int[] Drawn(int[] beards) => beards?.Where(b => b != 0).ToArray();

        /// <summary>A wanderer's face as the game reads it (Anders 2026-12-12: the Hellforger shows no beard though the
        /// fix found his beard number among the ordinary ones): beard, hair, age, race, and the key's beard by both
        /// readings, to see whether the number or the mesh is at fault.</summary>
        private static void LogFace(TaleWorlds.CampaignSystem.Hero hero, BodyProperties face, int race)
        {
            try
            {
                var p = TaleWorlds.MountAndBlade.FaceGenerationParams.Create();
                p.CurrentRace = race;
                p.CurrentGender = 0;
                p.CurrentAge = face.Age;
                TaleWorlds.MountAndBlade.MBBodyProperties.GetParamsFromKey(ref p, face, false, false);
                var ordinary = Drawn(TaleWorlds.MountAndBlade.MBBodyProperties.GetFacialIndicesByTag(race, 0, face.Age, OrdinaryTag));
                ModLog.Info("blazing beards: wanderer " + hero.Name + " (" + hero.Template.StringId + ", race "
                    + hero.CharacterObject.Race + ", age " + face.Age.ToString("0") + "): beard " + p.CurrentBeard
                    + (ordinary != null && Array.IndexOf(ordinary, p.CurrentBeard) >= 0 ? " (ordinary)" : " (not ordinary)")
                    + ", hair " + p.CurrentHair + ", template beard tags '" + (hero.Template.BodyPropertyRange?.BeardTags ?? "")
                    + "', key " + face.StaticProperties.KeyPart2.ToString("X16") + " " + face.StaticProperties.KeyPart3.ToString("X16"));
            }
            catch (Exception e)
            {
                ModLog.Error("blazing beards: face log: " + e.Message);
            }
        }

        /// <summary>Dawi-Zharr men already in the campaign with a glowing beard, or with none (beard number 0), get
        /// an ordinary one. Runs at session start (DawiZharrRace.DwarfHeroesBehavior).</summary>
        public static void FixHeroes()
        {
            int race = DawiZharrRace.Index;
            if (race <= 0 || !Active) return;
            int fixedHeroes = 0;
            foreach (var hero in TaleWorlds.CampaignSystem.Hero.AllAliveHeroes.Concat(TaleWorlds.CampaignSystem.Hero.DeadOrDisabledHeroes))
            {
                var character = hero.CharacterObject;
                // the player's own face is theirs to choose
                if (character == null || hero.IsFemale || character.Race != race || hero == TaleWorlds.CampaignSystem.Hero.MainHero) continue;
                var face = hero.BodyProperties;
                if (hero.Template?.StringId?.StartsWith("tor_cd_wanderer_", StringComparison.Ordinal) == true && _wanderersLogged++ < 12)
                    LogFace(hero, face, race);
                var made = Ordinary(face, race, hero.StringId.GetDeterministicHashCode());
                if (made.StaticProperties.Equals(face.StaticProperties)) continue;
                hero.StaticBodyProperties = made.StaticProperties;
                fixedHeroes++;
            }
            if (fixedHeroes > 0) ModLog.Info("blazing beards: " + fixedHeroes + " heroes' glowing or missing beards made ordinary");
        }
    }
}
