// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Linq;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.Firearms;
using TOR_Core.Extensions;
using TOR_Core.Items;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Darkflare pistols fire like grenade launchers (Anders 2026-12-24): TOR's own launcher thump (grenadelauncher_muzzle_1 to
    /// _5, which TOR plays for its trollhammer) in place of the musket bang TOR gives every other gun, with the usual muzzle flash.
    /// The shell's low speed is in the items (missile_speed), its burst on contact in Artillery.cs (DawiZharrShellMissionLogic).
    /// Only with Darkflare Shells loaded: a bullet from one of these pistols is left to TOR, and so is a scatter shot (a perk's
    /// trait), as in FireglaiveShot. Checked against the installed TOR_Core.dll (2026-12-24).
    /// </summary>
    [HarmonyPatch(typeof(FirearmsMissionLogic), nameof(FirearmsMissionLogic.OnAgentShootMissile))]
    internal static class DarkflareShot
    {
        private const string ItemPrefix = "tor_cd_weapon_gun_darkflare";
        private static readonly Random Rng = new();
        private static int[] _soundIds;
        private static bool _logged;

        private static bool Prefix(Agent shooterAgent, Vec3 position, Mat3 orientation)
        {
            try
            {
                if (shooterAgent == null) return true;
                var weapon = shooterAgent.WieldedWeapon;
                var item = weapon.Item;
                if (item == null || !item.StringId.StartsWith(ItemPrefix, StringComparison.Ordinal)) return true;
                if (!DawiZharrShellMissionLogic.IsDarkflareShell(weapon.AmmoWeapon.Item?.StringId)) return true;
                var traits = item.GetTraits(shooterAgent);
                if (traits != null && traits.Any(t => t.StatsTuple?.StatType == ItemTraitStatType.ScatterShot)) return true;
                var id = SoundId();
                if (id < 0) return true; // no thump to play: TOR's bang is better than silence
                Mission.Current?.MakeSound(id, position, false, false, -1, -1);
                FireglaiveShot.Flash(FireglaiveShot.Muzzle(shooterAgent, position, orientation.f), orientation);
                return false;
            }
            catch (Exception e)
            {
                if (!_logged) ModLog.Error("darkflare shot: " + e.Message);
                _logged = true;
                return true;
            }
        }

        private static int SoundId()
        {
            _soundIds ??= Enumerable.Range(1, 5).Select(i => SoundEvent.GetEventIdFromString("grenadelauncher_muzzle_" + i)).Where(i => i >= 0).ToArray();
            return _soundIds.Length == 0 ? -1 : _soundIds[Rng.Next(_soundIds.Length)];
        }
    }

    /// <summary>
    /// A Darkflare Shell stops at the first shield or body. TOR lets every cartridge through shields with the Piercing Shots perk
    /// (the shooter's or the party leader's), and some careers and enchantments let shots through shields or bodies
    /// (TORAgentApplyDamageModel.DecideMissileWeaponFlags): the shell would fly on without going off. Patched at game start, as
    /// Regiments.cs does for the same class.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TORAgentApplyDamageModel), nameof(TORAgentApplyDamageModel.DecideMissileWeaponFlags))]
    internal static class DarkflareStops
    {
        private static void Postfix(MissionWeapon __1, ref WeaponFlags __2)
        {
            if (DawiZharrShellMissionLogic.IsDarkflareShell(__1.Item?.StringId))
                __2 &= ~(WeaponFlags.CanPenetrateShield | WeaponFlags.MultiplePenetration);
        }
    }
}
