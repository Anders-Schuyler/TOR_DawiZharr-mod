// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The hand bombs burn only in flight. Until 2026-12-25 the items had the Burning flag, as the Fireglaives did, and those two
    /// were what glared (Anders 2026-12-23, 2026-12-24: the Fireglaives in battle, a green ball at Zhatan's hip where the bombs
    /// hang). They were the only carried things with both a glowing mesh and that flag; TOR and the game give it to shots only.
    /// So the items lost it. The bombs need it when they land: Mission.MissileHitCallback makes a burning missile vanish at its
    /// hit (BecomeInvisible), which is what sets off the blast (Artillery.cs), and any other bounce off. The flag is given back
    /// there, where the game asks the damage model for the missile's flags: TOR's model in a campaign, the game's own in a custom battle.
    /// </summary>
    internal static class BurningInFlight
    {
        private static bool IsBomb(string id) => id != null
            && (id.StartsWith(DawiZharrShellMissionLogic.NapthaBombId, StringComparison.Ordinal)
                || id.StartsWith(DawiZharrShellMissionLogic.BlazingBombId, StringComparison.Ordinal));

        private static void Light(in MissionWeapon missile, ref WeaponFlags flags)
        {
            if (IsBomb(missile.Item?.StringId)) flags |= WeaponFlags.Burning;
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORAgentApplyDamageModel), nameof(TORAgentApplyDamageModel.DecideMissileWeaponFlags))]
        internal static class InCampaign
        {
            private static void Postfix(MissionWeapon __1, ref WeaponFlags __2) => Light(in __1, ref __2);
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(CustomAgentApplyDamageModel), nameof(CustomAgentApplyDamageModel.DecideMissileWeaponFlags))]
        internal static class InCustomBattle
        {
            private static void Postfix(MissionWeapon __1, ref WeaponFlags __2) => Light(in __1, ref __2);
        }
    }
}
