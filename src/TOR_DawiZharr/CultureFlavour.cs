// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation.Tags;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TOR_Core.BattleMechanics.Banners;
using TOR_Core.CampaignMechanics.RegimentsOfRenown;
using TOR_Core.Extensions;
using TOR_Core.Models;
using TOR_Core.Utilities;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Look and feel where TOR keys on culture ids (TOR scan items 11 to 17, Anders 2026-12-06: "then work on 11-17").
    /// Not done: music (11). TOR has campaign themes only for elves, vampires, Bretonnia and the Empire
    /// (TORCampaignMusicHandler); the Dawi and greenskins get the Empire theme as we do, and a theme of our own needs
    /// a soundtrack we do not have. Townsfolk (14) are data: dz_townspeople.xml.
    /// </summary>
    internal static class CultureFlavour
    {
        /// <summary>
        /// Hobgoblin gangs in Dawi-Zharr alleys (13): TOR gives the Dawi, greenskins and elves their own thugs and
        /// everyone else the game's human gangsters. Ours are the hobgoblin knife-men: cutthroats, sneaky gits and a
        /// cutthroat boss. TOR picks by the culture of the town the player is in.
        /// </summary>
        internal static class AlleyThugs
        {
            private static void Swap(ref CharacterObject result, string troopId)
            {
                if (Campaign.Current?.MainParty?.CurrentSettlement?.Culture?.StringId != CultureGaps.CultureId) return;
                result = MBObjectManager.Instance.GetObject<CharacterObject>(troopId) ?? result;
            }

            [HarmonyPatch(typeof(TORAlleyModel), "_thug", MethodType.Getter)]
            internal static class Thug
            {
                private static void Postfix(ref CharacterObject __result) => Swap(ref __result, "tor_cd_hobgoblin_cutthroat");
            }

            [HarmonyPatch(typeof(TORAlleyModel), "_expertThug", MethodType.Getter)]
            internal static class Expert
            {
                private static void Postfix(ref CharacterObject __result) => Swap(ref __result, "tor_cd_hobgoblin_sneaky_git");
            }

            [HarmonyPatch(typeof(TORAlleyModel), "_masterThug", MethodType.Getter)]
            internal static class Master
            {
                private static void Postfix(ref CharacterObject __result) => Swap(ref __result, "tor_cd_hobgoblin_cutthroat_boss");
            }
        }

        /// <summary>
        /// Menu pictures (12). Our culture file gives the town, village and castle pictures (TOR's Dawi ones). TOR also
        /// switches a few menus in code by culture; of those only captivity is ours to fill: a Dawi-Zharr player in
        /// captivity gets TOR's dwarf captive picture instead of the game's human one. Looted villages and the arena
        /// already use TOR's generic pictures, as for the Dawi.
        /// </summary>
        [HarmonyPatch(typeof(TORGameMenuBackgroundSwitcher), "wait_menu_ui_prisoner_wait_on_init_tow")]
        internal static class CaptivePicture
        {
            private static void Postfix(MenuCallbackArgs args)
            {
                if (Hero.MainHero?.Culture?.StringId == CultureGaps.CultureId)
                    args.MenuContext.SetBackgroundMeshName("dwarf_prisoner");
            }
        }

        /// <summary>
        /// Shield patterns and back banners (15). TOR paints troops' shields with their culture's patterns and gives
        /// some of them a banner on the back (CustomBannerMissionLogic, patterns from tor_factionbanneroverrides.xml);
        /// a culture without patterns gets neither. Ours are the three clans' banners (dz_clans.xml; the Disciples'
        /// is also the kingdom's), so a Dawi-Zharr host carries its clans' emblems. The player's own troops keep the
        /// player's banner, as in TOR.
        /// </summary>
        internal static class ShieldPatterns
        {
            public static readonly string[] BannerCodes =
            {
                "11.336.336.1528.1528.764.764.1.0.0.17661.256.256.483.483.764.764.0.0.0", // Legion of Azgorh
                "11.408.408.1528.1528.764.764.1.0.0.17662.304.304.483.483.764.764.0.0.0", // Warhost of Zharr
                "11.263.263.1528.1528.764.764.1.0.0.17663.256.256.483.483.764.764.0.0.0.17664.312.312.483.483.764.764.0.0.0", // Disciples of Hashut
            };

            public static void Register()
            {
                try
                {
                    var table = (Dictionary<string, FactionBannerOverride>)AccessTools.Field(typeof(CustomBannerManager), "_overrides").GetValue(null);
                    if (table.ContainsKey(CultureGaps.CultureId)) return;
                    var entry = new FactionBannerOverride { CultureOrFactionId = CultureGaps.CultureId };
                    foreach (var code in BannerCodes)
                    {
                        entry.BannerCodes.Add(code);
                        entry.Banners.Add(new Banner(code));
                    }
                    table.Add(CultureGaps.CultureId, entry);
                    ModLog.Info("shield patterns: " + BannerCodes.Length + " Dawi Zharr banners added");
                }
                catch (Exception e)
                {
                    ModLog.Error("shield patterns: " + e.Message);
                }
            }
        }

        /// <summary>
        /// A Regiment of Renown (17). TOR's regiments are notables in a named settlement who offer a special troop
        /// as their recruits (TORVolunteerModel, tor_ror_settlement_templates.xml, read only from TOR's folder). Ours:
        /// the hobgoblin wolf riders of the Red Eye wolf farm (village_RE2_2, the Kennels of Woe), whose notables offer Hobgoblin
        /// Wolf Raiders. Not a gated troop (docs/UNLOCKS.md), so it opens no back door to the Forge's units.
        /// </summary>
        internal static class Regiment
        {
            public static readonly RORSettlementTemplate WolfRiders = new RORSettlementTemplate
            {
                SettlementId = "village_RE2_2",
                // Oglah Khan's Wolfboyz since 2026-12-11 (Anders: "Yes, upgrade them"; tools/oneoff/add_wolfboyz.py)
                BaseTroopId = "tor_cd_ror_wolfboy",
                MenuHeaderText = "{=str_dz_ror_text_wolfboyz}Oglah Khan keeps his packs in the pens here. His Wolfboyz shoot fire into the enemy's ranks and wear the Pelt of Wulfag, whose hex unnerves all who come near.",
                MenuBackgroundImageId = "invalid",
                RegimentName = "{=str_dz_ror_name_wolfboyz}Oglah Khan's Wolfboyz",
                RegimentHQName = "{=str_dz_ror_hq_wolf_riders}The Kennels",
            };

            /// <summary> The Blazing Beards of Bazherak (Anders 2026-12-09, after Warhammer III's regiment of Chaos Dwarf
            /// Warriors): flaming axes and grenades, immune to psychology; Warrior -> Veteran Warrior -> Taskmaster
            /// (dz_troops.xml, tools/oneoff/add_blazing_beards.py). At Grimgor's Pyre (village_RE1_2), for its name.</summary>
            public static readonly RORSettlementTemplate BlazingBeards = new RORSettlementTemplate
            {
                SettlementId = "village_RE1_2",
                BaseTroopId = "tor_cd_ror_blazing_beard_warrior",
                MenuHeaderText = "{=str_dz_ror_text_blazing_beards}The pyre never goes out. Around it sit warriors whose beards smoulder and glow like the coals, sworn to Bazherak's fire, and some of them will march for the Dawi Zharr as a regiment of renown.",
                MenuBackgroundImageId = "invalid",
                RegimentName = "{=str_dz_ror_name_blazing_beards}The Blazing Beards of Bazherak",
                RegimentHQName = "{=str_dz_ror_hq_blazing_beards}Grimgor's Pyre",
            };

            /// <summary> The Granite Guard (Anders 2026-12-11, after Warhammer III's regiment of Chaos Dwarf
            /// Blunderbusses): armour piercing, Suppressed! and Dig in! (Regiments.cs); Granite Guard -> Veteran ->
            /// Granite Warden. At the Iron Throat (village_RE1_1), the mine shafts. </summary>
            public static readonly RORSettlementTemplate GraniteGuard = new RORSettlementTemplate
            {
                SettlementId = "village_RE1_1",
                BaseTroopId = "tor_cd_ror_granite_guard",
                MenuHeaderText = "{=str_dz_ror_text_granite_guard}Gunners keep the mouths of the shafts here, and they have held them against everything the deep has sent up. Some of them will march for the Dawi Zharr as a regiment of renown, and where they stand, they do not move.",
                MenuBackgroundImageId = "invalid",
                RegimentName = "{=str_dz_ror_name_granite_guard}The Granite Guard",
                RegimentHQName = "{=str_dz_ror_hq_granite_guard}The Iron Throat",
            };

            /// <summary> The Immortals (Anders 2026-12-11, after Warhammer III's regiment of Infernal Ironsworn):
            /// great weapons, anti-infantry and Undying Will (Regiments.cs); Immortal Initiate -> Immortal -> Immortal Champion.
            /// At the Charcoal Wood (village_RE2_1), among the kilns. </summary>
            public static readonly RORSettlementTemplate Immortals = new RORSettlementTemplate
            {
                SettlementId = "village_RE2_1",
                BaseTroopId = "tor_cd_ror_immortal",
                MenuHeaderText = "{=str_dz_ror_text_immortals}Among the kilns keep Ironsworn who have walked out of fires and wounds that should have killed them. Some of them will march for the Dawi Zharr as a regiment of renown; it takes more than one blow to end an Immortal.",
                MenuBackgroundImageId = "invalid",
                RegimentName = "{=str_dz_ror_name_immortals}The Immortals",
                RegimentHQName = "{=str_dz_ror_hq_immortals}The Charcoal Wood",
            };

            private static readonly RORSettlementTemplate[] All = { WolfRiders, BlazingBeards, GraniteGuard, Immortals };

            public static RORSettlementTemplate For(string settlementId) => All.FirstOrDefault(r => r.SettlementId == settlementId);

            public static void Register()
            {
                try
                {
                    var table = (Dictionary<string, RORSettlementTemplate>)AccessTools.Field(typeof(RORManager), "_rorSettlementTemplates").GetValue(null);
                    foreach (var regiment in All)
                    {
                        if (table.ContainsKey(regiment.SettlementId))
                        {
                            ModLog.Info("regiment of renown: " + regiment.SettlementId + " already has one in TOR; ours not added");
                            continue;
                        }
                        table.Add(regiment.SettlementId, regiment);
                        ModLog.Info("regiment of renown: " + regiment.RegimentName + " at " + regiment.SettlementId);
                    }
                }
                catch (Exception e)
                {
                    ModLog.Error("regiment of renown: " + e.Message);
                }
            }
        }

        /// <summary>
        /// Only one or two notables of a regiment's village offer its troop (Anders 2026-12-10: "fewer RoR per village
        /// only 1-2 notables"); TOR's TORVolunteerModel lets every capable notable offer it (undead regiments aside).
        /// The first one or two capable notables in the village's list keep it (which of the two counts is fixed per
        /// village); the others offer what any notable of the village would: the culture's basic troop, or its elite
        /// one in a castle's village.
        /// </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TOR_Core.Models.TORVolunteerModel), nameof(TOR_Core.Models.TORVolunteerModel.GetBasicVolunteer))]
        internal static class RegimentNotables
        {
            private static void Postfix(Hero sellerHero, ref CharacterObject __result)
            {
                try
                {
                    var settlement = sellerHero?.CurrentSettlement;
                    if (settlement == null || __result == null) return;
                    var regiment = Regiment.For(settlement.StringId);
                    if (regiment == null || __result.StringId != regiment.BaseTroopId) return;
                    int allowed = 1 + settlement.StringId.Sum(c => c) % 2; // 1 or 2, the same every session
                    int rank = 0;
                    foreach (var notable in settlement.Notables)
                    {
                        if (!Capable(notable)) continue;
                        rank++;
                        if (notable == sellerHero) break;
                    }
                    if (rank <= allowed) return;
                    var culture = settlement.Culture;
                    var village = settlement.Village;
                    __result = village?.Bound != null && village.Bound.IsCastle ? culture.EliteBasicTroop : culture.BasicTroop;
                }
                catch (Exception e)
                {
                    ModLog.Error("regiment notables: " + e.Message);
                }
            }

            // as TOR's TORVolunteerModel.IsHeroRoRCapable
            private static bool Capable(Hero hero) =>
                hero.Occupation == Occupation.Artisan || hero.Occupation == Occupation.Merchant ||
                hero.Occupation == Occupation.Headman || hero.Occupation == Occupation.RuralNotable;
        }
    }

    /// <summary>
    /// Dialogue tags for the Dawi-Zharr (16). TOR gives every dwarf, by race, its dwarf lines (IsDwarfTag,
    /// PlayerIsDwarfTag); some of them call on the Dawi's gods and ancestors. dz_dialogue_overrides.xml has our
    /// versions of those, tagged with TOR's tag and one of these, so they outweigh TOR's for a Dawi-Zharr speaker.
    /// The game finds ConversationTag classes in the loaded modules by itself.
    /// </summary>
    public class IsDawiZharrTag : ConversationTag
    {
        public const string Id = "IsDawiZharrTag";
        public override string StringId => Id;

        public override bool IsApplicableTo(CharacterObject character) =>
            character?.Culture?.StringId == CultureGaps.CultureId && DawiZharrRace.IsDwarf(character);
    }

    public class PlayerIsDawiZharrTag : ConversationTag
    {
        public const string Id = "PlayerIsDawiZharrTag";
        public override string StringId => Id;

        public override bool IsApplicableTo(CharacterObject character) =>
            Hero.MainHero?.Culture?.StringId == CultureGaps.CultureId && DawiZharrRace.IsDwarf(Hero.MainHero.CharacterObject);
    }
}
