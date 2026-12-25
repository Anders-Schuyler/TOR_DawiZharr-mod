// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Localization;
using TOR_Core.Extensions;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Slaves take half a troop's room (Anders 2026-12-10: "slaves should count for 0.5 of a troop"). As TOR does for
    /// its UnitPartyWeight passives (TORPartySizeModel.AddUnitPartyWeightBonus), the party's size limit gains half a
    /// slot for every slave levy in it. The game recalculates the limit when the roster changes, so it follows at once.
    /// TOR itself gives half a slot back for every goblin in a party led by the player's clan (ApplyMonstrousUnitWeight),
    /// our goblin slaves among them: those get nothing more here (with both they took no room, design review 2026-12-24).
    /// Other lords' parties, and parties and garrisons without a leader, get no goblin weight from TOR.
    /// Patched at game start: TOR's models are not to be touched while modules load (SubModule.cs).
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TORPartySizeModel), nameof(TORPartySizeModel.GetPartyMemberSizeLimit))]
    internal static class SlaveWeight
    {
        public const float Weight = 0.5f;

        public static readonly string[] SlaveIds =
        {
            "tor_cd_goblin_thrall", "tor_cd_goblin_chain_slave", "tor_cd_goblin_pit_fighter",
            "tor_cd_orc_thrall", "tor_cd_orc_chain_slave", "tor_cd_orc_pit_fighter",
        };

        public static bool IsSlave(CharacterObject character) => character != null && SlaveIds.Contains(character.StringId);

        private static readonly TextObject Label = new("{=dz_slave_weight}Slaves (half a troop each)");

        private static void Postfix(PartyBase party, ref ExplainedNumber __result)
        {
            try
            {
                if (party?.MemberRoster == null) return;
                bool torCountsGoblins = party.LeaderHero?.Clan == Clan.PlayerClan; // TOR's own test
                int slaves = 0;
                foreach (var e in party.MemberRoster.GetTroopRoster())
                    if (IsSlave(e.Character) && !(torCountsGoblins && e.Character.IsGoblin())) slaves += e.Number;
                if (slaves > 0) __result.Add(slaves * (1f - Weight), Label);
            }
            catch (Exception e)
            {
                ModLog.Error("slave weight: " + e.Message);
            }
        }
    }
}
