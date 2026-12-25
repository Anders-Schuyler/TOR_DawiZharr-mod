// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Forge: house_2 of the Dawi-Zharr towns, whose scene dz_settlements.xslt sets to TOR's dwarf engineers' hall
    /// (TOR_POI_dwarf_engineers_hall_001_atmo_w_night, as in TOR's dwarf holds). The Taskmaster (TaskmasterBehavior)
    /// works there, as TOR's Master Engineer works in Nuln's house_2 (MasterEngineerTownBehavior at 9df5442). The town
    /// menu option "Go to the Forge" (TaskmasterBehavior) leads in. The hall's spawn points: 2 sp_npc_merchant_working
    /// (tag sp_merchant), 5 sp_npc_idle (tag npc_idle: the Taskmaster), 1 sp_npc_examine_stall (npc_common,
    /// disable_at_night). The Daemonsmith (DaemonsmithTrainerBehavior) moved to house_1, TOR's dwarf runesmithy, on
    /// 2026-12-06 (as TOR's dwarf holds and spell trainers have it); Place serves both.
    /// </summary>
    internal static class ForgeHall
    {
        public const string LocationId = "house_2";

        public static Location Hall(Settlement settlement) => settlement?.LocationComplex?.GetLocationWithId(LocationId);

        /// <summary>
        /// Puts a hero at his workplace, as TOR's EnforceEngineerLocation and SpawnTrainerIfNeeded do. The settlement's
        /// characters are rebuilt on each visit and the game hands heroes out to locations as a scene's characters are
        /// about to spawn, so callers run this on GameMenuOpened, BeforeMissionOpened and
        /// LocationCharactersAreReadyToSpawn. A tag the scene lacks falls back to the engine's choice.
        /// </summary>
        private const string ActionSetSuffix = "_lord";

        public static void Place(Hero hero, Settlement settlement, Location work, string tag, string who, HashSet<string> logged)
        {
            try
            {
                if (hero == null || settlement == null || work == null) return;
                var complex = settlement.LocationComplex;
                // a town set (Anders 2026-12-19: "taskmaster is still yelling/ shouting animation loop"): moved from the
                // lord's hall he kept a battle set, as_human_warrior, which lacks the act_stand_1 his sp_npc_idle point
                // plays (rgl_log_19848: "as_human_warrior does not contain act_stand_1"), so he looped a fallback pose.
                // The race's _lord set (as_dawi_zharr_lord, on as_human_lord, as_human_villager) has it.
                var monster = FaceGen.GetBaseMonsterFromRace(hero.CharacterObject.Race);
                var set = ActionSetCode.GenerateActionSetNameWithSuffix(monster, hero.IsFemale, ActionSetSuffix);
                var character = work.GetLocationCharacter(hero);
                if (character != null && character.ActionSetCode != set)
                {
                    work.RemoveLocationCharacter(character);
                    character = null;
                }
                if (character == null)
                {
                    var current = complex.GetLocationOfCharacter(hero);
                    if (current != null)
                    {
                        current.RemoveLocationCharacter(complex.GetLocationCharacterOfHero(hero));
                        ModLog.Info(who + ": moved " + hero.Name + " from " + current.StringId + " to " + work.StringId + " (" + set + ")");
                    }
                    var agent = new AgentData(new SimpleAgentOrigin(hero.CharacterObject, -1, null, default(UniqueTroopDescriptor)))
                        .Monster(monster);
                    character = new LocationCharacter(agent,
                        SandBoxManager.Instance.AgentBehaviorManager.AddWandererBehaviors, tag, true,
                        LocationCharacter.CharacterRelations.Neutral, set, true, false, null, false, false, true);
                    work.AddCharacter(character);
                }
                if (character != null && character.SpecialTargetTag != tag)
                {
                    character.SpecialTargetTag = tag;
                    if (logged.Add(settlement.StringId))
                        ModLog.Info(who + ": " + hero.Name + " in " + settlement.Name + " (" + work.StringId + ", spawn tag " + tag + ")");
                }
            }
            catch (System.Exception e)
            {
                ModLog.Error(who + " placement: " + e.Message);
            }
        }
    }
}
