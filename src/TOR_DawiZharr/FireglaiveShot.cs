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

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Fireglaive's shot (Anders 2026-12-07: "remove the smoke buff effect from the fireglaive firing vfx. and
    /// replace the default gun firing sound with a more laser sounding sfx"). TOR's FirearmsMissionLogic gives every
    /// musket shot a burst of the "handgun_shoot_2" smoke particles and one of its five musket bangs
    /// (OnAgentShootMissile, last branch). For our Fireglaives (item ids tor_cd_weapon_gun_fireglaive*) this prefix
    /// skips TOR's handler and plays one of our laser shots instead (dz_fireglaive_shot_1 to _3, ModuleData/
    /// dz_sounds.xml, made by tools/oneoff/make_fireglaive_sounds.py). Nothing else in that handler applies to a
    /// Fireglaive (its ammo is neither scatter nor buckshot, it is no drakegun, drakefire or trollhammer), except a
    /// scatter-shot trait, which a perk could add: that shot is left to TOR (its scatter branch makes no smoke).
    /// The missile itself is the ammunition's and unchanged. Checked against TOR v1.3.15
    /// (FirearmsMissionLogic at the last commit before 2026-05-28; installed signature by reflection, 2026-12-07).
    /// The flash (Anders 2026-12-12: "the fireglaives should still have the normal firearm flash of fire when
    /// shooting. the bullet trail vfx is too much for them"): TOR's own musket flash, handgun_shoot_2, as TOR plays
    /// it for every gun (this brings back the puff of smoke that came with it); no trail on the shot. The shot leaves
    /// from near the hands, which on a short gun is the muzzle but on the long Fireglaive is mid-shaft (2026-12-12
    /// playtest: "the fireglaive firing vfx is not at the end of the barrel"): the flash goes to the gun's far end
    /// along the shot, found from the held weapon's bounding box (Muzzle).
    /// </summary>
    [HarmonyPatch(typeof(FirearmsMissionLogic), nameof(FirearmsMissionLogic.OnAgentShootMissile))]
    internal static class FireglaiveShot
    {
        private const string ItemPrefix = "tor_cd_weapon_gun_fireglaive";
        private static readonly string[] SoundNames = { "dz_fireglaive_shot_1", "dz_fireglaive_shot_2", "dz_fireglaive_shot_3" };
        private const string Fallback = "musket_fire_sound_1"; // TOR's, if ours did not load
        private const string MuzzleFlash = "handgun_shoot_2";   // TOR's, on every gun's shot
        private static readonly Random Rng = new();
        private static int[] _soundIds;

        private static bool Prefix(Agent shooterAgent, Vec3 position, Mat3 orientation)
        {
            try
            {
                var item = shooterAgent?.WieldedWeapon.Item;
                if (item == null || !item.StringId.StartsWith(ItemPrefix, StringComparison.Ordinal)) return true;
                var traits = item.GetTraits(shooterAgent);
                if (traits != null && traits.Any(t => t.StatsTuple?.StatType == ItemTraitStatType.ScatterShot)) return true;
                var id = SoundId();
                if (id >= 0) Mission.Current?.MakeSound(id, position, false, false, -1, -1);
                Flash(Muzzle(shooterAgent, position, orientation.f), orientation);
                return false;
            }
            catch (Exception e)
            {
                ModLog.Error("fireglaive shot: " + e.Message);
                return true;
            }
        }

        /// <summary>The held weapon's furthest point along the shot, else the shot's own start.</summary>
        internal static Vec3 Muzzle(Agent agent, Vec3 position, Vec3 forward)
        {
            try
            {
                var slot = agent.GetPrimaryWieldedItemIndex();
                if (slot == EquipmentIndex.None) return position;
                var entity = agent.GetWeaponEntityFromEquipmentSlot(slot);
                if (!entity.IsValid) return position;
                var box = entity.GetLocalBoundingBox();
                var frame = entity.GetGlobalFrame();
                var dir = forward.NormalizedCopy();
                var far = 0f;
                for (int k = 0; k < 8; k++)
                {
                    var local = new Vec3((k & 1) == 0 ? box.min.x : box.max.x, (k & 2) == 0 ? box.min.y : box.max.y,
                                         (k & 4) == 0 ? box.min.z : box.max.z);
                    var along = Vec3.DotProduct(frame.TransformToParent(local) - position, dir);
                    if (along > far) far = along;
                }
                // a bad box (empty, or the whole agent's) must not throw the flash away from the gun
                return far > 0f && far < 2.5f ? position + dir * far : position;
            }
            catch (Exception e)
            {
                if (!_muzzleFailed) ModLog.Error("fireglaive shot: muzzle: " + e.Message);
                _muzzleFailed = true;
                return position;
            }
        }

        private static bool _muzzleFailed;

        internal static void Flash(Vec3 position, Mat3 orientation)
        {
            try
            {
                Mission.Current?.AddParticleSystemBurstByName(MuzzleFlash, new MatrixFrame(orientation, position), false);
            }
            catch (Exception e)
            {
                if (!_fireFailed) ModLog.Error("fireglaive shot: flash: " + e.Message);
                _fireFailed = true;
            }
        }

        private static bool _fireFailed;

        private static int SoundId()
        {
            if (_soundIds == null)
            {
                _soundIds = SoundNames.Select(SoundEvent.GetEventIdFromString).Where(i => i >= 0).ToArray();
                if (_soundIds.Length < SoundNames.Length)
                    ModLog.Error("fireglaive shot: " + (SoundNames.Length - _soundIds.Length) + " of our sounds not found "
                                 + "(ModuleData/dz_sounds.xml, ModuleSounds); using what loaded");
                if (_soundIds.Length == 0)
                {
                    var fallback = SoundEvent.GetEventIdFromString(Fallback);
                    _soundIds = fallback >= 0 ? new[] { fallback } : new int[0];
                }
                else ModLog.Info("fireglaive shot: " + _soundIds.Length + " laser sounds loaded");
            }
            return _soundIds.Length == 0 ? -1 : _soundIds[Rng.Next(_soundIds.Length)];
        }
    }
}
