// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The practice arena's kit for our dwarfs (backlog item 10, 2026-12-15). TOR's tournament model hands practice
    /// fighters gear by race, and our race passes its dwarf check (DawiZharrRace), so they fought in TOR's Dawi
    /// recruit armour with TOR's Dawi practice weapons. For our race: the weapons of one of our Pit-Games kits
    /// (tor_cd_tournament_template_*, dz_townspeople.xml) and the commoners' armour (tor_cd_commoner_template).
    /// Tournaments already use our Pit-Games kits through the culture. A missing kit leaves TOR's choice.
    /// </summary>
    internal static class PracticeArenaKits
    {
        private static readonly string[] PitGames =
        {
            "tor_cd_tournament_template_one_participant_set_v1",
            "tor_cd_tournament_template_one_participant_set_v2",
            "tor_cd_tournament_template_two_participant_set_v1",
            "tor_cd_tournament_template_two_participant_set_v2",
            "tor_cd_tournament_template_two_participant_set_v3",
            "tor_cd_tournament_template_four_participant_set_v1",
        };
        private const string Armour = "tor_cd_commoner_template";
        private static bool _loggedWeapons, _loggedArmour, _loggedError;

        [HarmonyPatch(typeof(TORTournamentModel), nameof(TORTournamentModel.GetParticipantWeapons))]
        [PatchAtGameStart]
        internal static class WeaponsPatch
        {
            private static void Postfix(CharacterObject participant, ref Equipment __result)
            {
                try
                {
                    if (!DawiZharrRace.Is(participant)) return;
                    var kit = MBObjectManager.Instance.GetObject<CharacterObject>(PitGames[MBRandom.RandomInt(PitGames.Length)]);
                    var source = kit?.FirstBattleEquipment;
                    if (source == null) return;
                    var weapons = new Equipment();
                    for (int i = 0; i <= 4; i++)
                        weapons[(EquipmentIndex)i] = source[(EquipmentIndex)i];
                    __result = weapons;
                    if (!_loggedWeapons)
                    {
                        _loggedWeapons = true;
                        ModLog.Info("practice arena: our dwarfs fight with the Pit-Games kit " + kit.StringId);
                    }
                }
                catch (Exception e) { LogOnce(e); }
            }
        }

        [HarmonyPatch(typeof(TORTournamentModel), nameof(TORTournamentModel.GetParticipantArmor))]
        [PatchAtGameStart]
        internal static class ArmourPatch
        {
            private static void Postfix(CharacterObject participant, ref Equipment __result)
            {
                try
                {
                    // TOR's own test for the practice arena: a campaign mission that is not a tournament, in a settlement
                    if (!DawiZharrRace.Is(participant) || CampaignMission.Current == null
                        || CampaignMission.Current.Mode == MissionMode.Tournament || Settlement.CurrentSettlement == null) return;
                    if (AstragothWalker.IsWalker(participant)) // the walker is his body: no other armour fits it
                    {
                        if (participant.FirstBattleEquipment != null) __result = participant.FirstBattleEquipment.Clone();
                        return;
                    }
                    var roster = MBObjectManager.Instance.GetObject<MBEquipmentRoster>(Armour);
                    if (roster == null || roster.AllEquipments.Count == 0) return;
                    __result = roster.AllEquipments[MBRandom.RandomInt(roster.AllEquipments.Count)].Clone();
                    if (!_loggedArmour)
                    {
                        _loggedArmour = true;
                        ModLog.Info("practice arena: our dwarfs wear " + Armour);
                    }
                }
                catch (Exception e) { LogOnce(e); }
            }
        }

        private static void LogOnce(Exception e)
        {
            if (_loggedError) return;
            _loggedError = true;
            ModLog.Error("practice arena: " + e.Message);
        }
    }
}
