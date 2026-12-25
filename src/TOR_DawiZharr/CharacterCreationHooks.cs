// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterCreationContent;
using TaleWorlds.Core;
using TaleWorlds.ModuleManager;
using TaleWorlds.ObjectSystem;
using TOR_Core.CampaignMechanics.CharacterCreation;
using TOR_Core.CampaignMechanics.Religion;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Phase 3: Dawi-Zharr as a playable culture in TOR's character creation (TORCharacterCreationContentHandler,
    /// checked against TOR_Core's development branch for v1.3.15). TOR hard-codes its culture list, its race per
    /// culture and its stage 2 effects, and reads its creation options only from TOR_Core's folder, so each needs a
    /// hook. Start location (culture start point: The Thousand Woes) needs none; the career
    /// is given in Careers.cs.
    /// </summary>
    internal static class CharacterCreationHooks
    {
        private const string OptionsFile = "dz_cc_options.xml";
        private const string AltarOptionId = "option_2_dz_altar";
        private const string HashutReligionId = "cult_of_hashut";
        private const int BaseHashutDevotion = 20;   // every Dawi-Zharr character
        private const int AthleticsBonus = 10;       // every Dawi Zharr character (Anders 2026-12-19)
        private const int AltarHashutDevotion = 40;  // extra for "Bled on Hashut's Altar"
        private const int AcolyteHashutDevotion = 30; // extra for the Acolyte of Hashut (systems review 2026-12-10)
        private const string AcolyteOptionId = "option_3_dz_acolyte";

        // TOR's own default dwarf face (TORCharacterCreationContentHandler.OnCultureSelected, default_dwarf).
        private const string DwarfBodyProperties =
            "<BodyProperties version='4' age='25' weight='0.4182' build='0.1898' key='0005000F00000280F77664884754DCBAFF9E566095F09F1F74414A49893F81FE0F77760307A7B7A536000000000000000000000000000007000000003CFC0000'/>";

        private static bool IsOurCulture(CultureObject culture) => culture?.StringId == CultureGaps.CultureId;

        // null if TOR no longer has it: that part is left out, the others go on
        private static readonly AccessTools.FieldRef<TORCharacterCreationContentHandler, List<CharacterCreationOption>> OptionsRef =
            Lookup.Find("character creation", () => AccessTools.FieldRefAccess<TORCharacterCreationContentHandler, List<CharacterCreationOption>>("_options"));

        private static readonly AccessTools.FieldRef<TORCharacterCreationContentHandler, string> Stage2Ref =
            Lookup.Find("character creation", () => AccessTools.FieldRefAccess<TORCharacterCreationContentHandler, string>("_selectedStage2OptionId"));

        private static readonly AccessTools.FieldRef<TORCharacterCreationContentHandler, string> ProfessionRef =
            Lookup.Find("character creation", () => AccessTools.FieldRefAccess<TORCharacterCreationContentHandler, string>("_selectedProfessionId"));

        // the stage 2 choice, kept from creation's finalize until the party exists (OnCharacterCreationIsOver)
        private static string _stage2;

        /// <summary>
        /// Appends our options to the list TOR read from tor_cc_options.xml, just before InitializeContent builds the
        /// menus from it. Not on the constructor: it uses exception filters (catch ... when), which Harmony cannot
        /// rebuild (InvalidOperationException in ILGenerator.EndExceptionBlock, seen 2026-12-01).
        /// </summary>
        [HarmonyPatch(typeof(TORCharacterCreationContentHandler), nameof(TORCharacterCreationContentHandler.InitializeContent))]
        internal static class AddOptions
        {
            private static void Prefix(TORCharacterCreationContentHandler __instance)
            {
                try
                {
                    var path = ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + "ModuleData/dz_custom_xmls/" + OptionsFile;
                    try
                    {
                        var options = OptionsRef == null ? null : OptionsRef(__instance);
                        if (options == null || !File.Exists(path))
                        {
                            ModLog.Error("character creation options not added: " + (options == null ? "TOR's list is missing" : "missing " + path));
                            return;
                        }
                        List<CharacterCreationOption> ours;
                        using (var stream = File.OpenRead(path))
                            ours = new XmlSerializer(typeof(List<CharacterCreationOption>)).Deserialize(stream) as List<CharacterCreationOption>;
                        if (ours == null) return;
                        var known = new HashSet<string>(options.Select(o => o.Id));
                        options.AddRange(ours.Where(o => known.Add(o.Id)));
                        ModLog.Info("added " + ours.Count + " character creation options from " + path);
                    }
                    catch (Exception e)
                    {
                        ModLog.Error("could not load " + OptionsFile + ": " + e.Message);
                    }
                }
                catch (Exception e)
                {
                    ModLog.Error("creation: prefix: " + e.Message);
                }
            }
        }

        /// <summary>TOR offers only the cultures in TORConstants.Cultures.All; add ours to the selection.</summary>
        [HarmonyPatch(typeof(TORCharacterCreationContentHandler), nameof(TORCharacterCreationContentHandler.InitializeContent))]
        internal static class AddCulture
        {
            private static void Postfix(CharacterCreationManager manager)
            {
                try
                {
                    var culture = MBObjectManager.Instance.GetObject<CultureObject>(CultureGaps.CultureId);
                    if (culture != null) manager.CharacterCreationContent.AddCharacterCreationCulture(culture, 1, 10);
                }
                catch (Exception e)
                {
                    ModLog.Error("creation: manager: " + e.Message);
                }
            }
        }

        /// <summary>TOR makes any culture it does not know human with an Empire face; ours are dwarfs, of the dawi_zharr
        /// race since 2026-12-06 (DawiZharrRace; TOR's dwarf if the race did not load).</summary>
        [HarmonyPatch(typeof(TORCharacterCreationContentHandler), "OnCultureSelected")]
        internal static class DwarfRace
        {
            private static void Postfix()
            {
                try
                {
                    var player = CharacterObject.PlayerCharacter;
                    if (!IsOurCulture(player?.Culture)) return;
                    player.Race = DawiZharrRace.Index > 0 ? DawiZharrRace.Index : FaceGen.GetRaceOrDefault("dwarf");
                    if (BodyProperties.FromString(DwarfBodyProperties, out var body))
                        player.UpdatePlayerCharacterBodyProperties(body, player.Race, player.IsFemale);
                }
                catch (Exception e)
                {
                    ModLog.Error("creation: postfix: " + e.Message);
                }
            }
        }

        /// <summary>Stage 2 effects, applied like TOR's own (Wood Elf gods, Dwarf grudges): devotion to Hashut.</summary>
        [HarmonyPatch(typeof(TORCharacterCreationContentHandler), nameof(TORCharacterCreationContentHandler.OnCharacterCreationFinalize))]
        internal static class HashutDevotion
        {
            private static void Postfix(TORCharacterCreationContentHandler __instance)
            {
                try
                {
                    var hero = Hero.MainHero;
                    if (!IsOurCulture(hero?.Culture)) return;
                    // every Dawi Zharr hero starts with 10 more Athletics (Anders 2026-12-19), on top of the menus
                    hero.HeroDeveloper.SetInitialSkillLevel(DefaultSkills.Athletics, hero.GetSkillValue(DefaultSkills.Athletics) + AthleticsBonus);
                    _stage2 = Stage2Ref == null ? null : Stage2Ref(__instance);
                    var religion = ReligionObject.All?.FirstOrDefault(r => r.StringId == HashutReligionId);
                    if (religion == null) return;
                    var amount = BaseHashutDevotion + (_stage2 == AltarOptionId ? AltarHashutDevotion : 0)
                        + (ProfessionRef != null && ProfessionRef(__instance) == AcolyteOptionId ? AcolyteHashutDevotion : 0);
                    hero.AddReligiousInfluence(religion, amount, false);
                }
                catch (Exception e)
                {
                    ModLog.Error("creation: handler: " + e.Message);
                }
            }
        }

        /// <summary>
        /// Stage 2 rewards (systems review 2026-12-10: one per youth option), given once the player's party exists:
        /// First Slaves 3 goblin slaves, Great Furnace 6 iron and 10 Blackshard, Rival 500 denars, Ash Wastes 2 hobgoblin
        /// Wolf Raiders (Anders 2026-12-10: a wolf item was useless to the player);
        /// the Altar's reward is its devotion (above).
        /// </summary>
        public static void GiveStage2Reward()
        {
            var stage2 = _stage2;
            _stage2 = null;
            try
            {
                var hero = Hero.MainHero;
                var party = TaleWorlds.CampaignSystem.Party.MobileParty.MainParty;
                if (stage2 == null || hero == null || party == null || !IsOurCulture(hero.Culture)) return;
                switch (stage2)
                {
                    case "option_2_dz_raid":
                        var slave = MBObjectManager.Instance.GetObject<CharacterObject>("tor_cd_goblin_thrall");
                        if (slave != null) party.MemberRoster.AddToCounts(slave, 3);
                        break;
                    case "option_2_dz_furnace":
                        var iron = MBObjectManager.Instance.GetObject<ItemObject>("iron");
                        if (iron != null) party.ItemRoster.AddToCounts(iron, 6);
                        Blackshard.Add(hero, 10, LedgerBehavior.FromStart);
                        break;
                    case "option_2_dz_rival":
                        TaleWorlds.CampaignSystem.Actions.GiveGoldAction.ApplyBetweenCharacters(null, hero, 500, true);
                        break;
                    case "option_2_dz_ash_wastes":
                        var raider = MBObjectManager.Instance.GetObject<CharacterObject>("tor_cd_hobgoblin_wolf_raider");
                        if (raider != null) party.MemberRoster.AddToCounts(raider, 2);
                        break;
                    default:
                        return;
                }
                ModLog.Info("character creation: stage 2 reward for " + stage2);
            }
            catch (Exception e)
            {
                ModLog.Error("character creation stage 2 reward: " + e.Message);
            }
        }
    }
}
