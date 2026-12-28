// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.AI.ArtilleryAI;
using TOR_Core.BattleMechanics.AI.CommonAIFunctions;
using TOR_Core.BattleMechanics.Artillery;

namespace TOR_DawiZharr
{
    /// <summary>
    /// AI gunners of our guns look at who stands where the shot will land (Anders 2026-12-24, asked whether they should take another
    /// target "when at least as many friends as enemies stand there": "yes"). TOR's own test (BaseFieldSiegeWeapon.IsSafeToFire) looks
    /// along the barrel only, so a mortar's high arc passes every time, and our blasts are far larger than TOR's.
    /// Men count within DeadlyShare of the blast's radius of the place where the shot will burst (GunAim.BurstPoint: the man aimed at, or
    /// whoever stands in a flat shot's way before him), now or by the time it gets there (their way there at
    /// their present speed). A refused shot makes TOR's gunner (FieldSiegeWeaponAI) pick again: another man, but of the same formation,
    /// for it always takes the formation it values most. So after SkipAfter refusals in a row that formation is left out for SkipTime
    /// seconds, and the gun turns to the next, or waits. A steam engine of its own side anywhere in the shot's way refuses it too, whoever
    /// stands at the target (Anders 2026-12-28: "magma cannon shot a friendly iron daemon"): the engine is one agent, a point, to the tests
    /// above, and its hull began within the paces before the muzzle they leave to the crew. TOR's guns, and a gun the player aims, keep TOR's rule.
    /// </summary>
    internal static class HoldFire
    {
        private const float DeadlyShare = 0.6f;    // beyond it a shot does under a sixth of its damage, the Magma Cannon's a quarter
        private const float Recount = 0.25f;       // seconds between counts for one target: TOR asks twice a tick
        private const int SkipAfter = 8;
        private const float SkipTime = 6f;

        private sealed class Gunner
        {
            public Target Target;
            public float CountedAt = float.MinValue;
            public bool Holds;
            public int Refused;
            public readonly Dictionary<Formation, float> Skipped = new();   // until when (mission time)
        }

        // by gun, and gone with it
        private static readonly ConditionalWeakTable<BaseFieldSiegeWeapon, Gunner> Gunners = new();
        private static AccessTools.FieldRef<FieldSiegeWeaponAI, BaseFieldSiegeWeapon> _gunOf;   // read in battle, so that a change in TOR ends in Fail
        private static bool _logged, _loggedMachine, _failed;

        private static bool Hold(BaseFieldSiegeWeapon gun)
        {
            if (GunAim.Failed || !GunAim.IsOurs(gun)) return false;
            var target = gun.Target;
            var radius = DawiZharrShellMissionLogic.RadiusOf(AimGuideMissionLogic.ShotOf(gun)?.StringId);
            if (radius == null || target == null || target.SelectedWorldPosition == Vec3.Zero) return false;   // no man chosen yet
            float now = Mission.Current.CurrentTime;
            var gunner = Gunners.GetOrCreateValue(gun);
            if (gunner.Target == target && now - gunner.CountedAt < Recount) return gunner.Holds;
            gunner.Target = target;
            gunner.CountedAt = now;
            var aim = GunAim.AimOf(gun);
            // a man the gun cannot hit counts as refused too: TOR's gunner lets a target go only after a shot or when this says no
            bool canHit = aim != null && GunAim.CanHit(gun, aim);
            bool machine = canHit && IronDaemonMissionLogic.OwnMachineInWay(gun.PilotAgent, GunAim.Way(gun, aim), GunAim.Step);
            if (machine && !_loggedMachine) { _loggedMachine = true; ModLog.Info("hold fire: " + ((gun as ArtilleryRangedSiegeWeapon)?.DisplayName ?? "a gun") + " waits, a steam engine of its own side is in the way"); }
            gunner.Holds = !canHit || machine || TooManyFriends(gun, GunAim.BurstPoint(gun, aim), aim.Shot.Time, radius.Value * DeadlyShare);
            if (!gunner.Holds)
            {
                gunner.Refused = 0;
                return false;
            }
            if (canHit && !machine && !_logged) { _logged = true; ModLog.Info("hold fire: " + ((gun as ArtilleryRangedSiegeWeapon)?.DisplayName ?? "a gun") + " spares its own men and looks for another target"); }
            if (++gunner.Refused >= SkipAfter && target.Formation != null)
            {
                gunner.Refused = 0;
                gunner.Skipped[target.Formation] = now + SkipTime;
            }
            return true;
        }

        private static bool TooManyFriends(BaseFieldSiegeWeapon gun, Vec3 landing, float flight, float reach)
        {
            var at = landing.AsVec2;
            int friends = 0, enemies = 0;
            foreach (var man in Mission.Current.Agents)
            {
                if (!man.IsHuman || !man.IsActive() || man.Team == null) continue;
                bool friend = man.Team.Side == gun.Side;
                var from = man.Position.AsVec2 - at;
                var way = man.Velocity.AsVec2 * flight;
                float length = way.LengthSquared;
                float t = length < 0.01f ? 0f : MathF.Clamp(-(from.x * way.x + from.y * way.y) / length, 0f, 1f);
                if ((from + way * t).LengthSquared > reach * reach) continue;
                if (friend) friends++;
                else enemies++;
            }
            return friends > 0 && friends >= enemies;
        }

        private static void Fail(string where, Exception e)
        {
            if (_failed) return;
            _failed = true;
            ModLog.Error("hold fire: " + where + ": " + e.Message + " (off from now on)");
        }

        // At game start: patching runs static constructors of TOR's gun classes (CLAUDE.md, MortarRecoil.cs)
        [PatchAtGameStart]
        [HarmonyPatch(typeof(BaseFieldSiegeWeapon), nameof(BaseFieldSiegeWeapon.IsSafeToFire))]
        internal static class SafePatch
        {
            public static void Postfix(BaseFieldSiegeWeapon __instance, ref bool __result)
            {
                if (!__result || _failed) return;
                try
                {
                    if (Hold(__instance)) __result = false;
                }
                catch (Exception e)
                {
                    Fail("landing point", e);
                }
            }
        }

        /// <summary>TOR leaves out a formation whose value is -1.</summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(FieldSiegeWeaponAI), "GetTargetValueOfFormation")]
        internal static class ValuePatch
        {
            public static void Postfix(FieldSiegeWeaponAI __instance, Formation formation, Target __result)
            {
                if (_failed || __result == null || formation == null) return;
                try
                {
                    _gunOf ??= AccessTools.FieldRefAccess<FieldSiegeWeaponAI, BaseFieldSiegeWeapon>("_fieldSiegeWeapon");
                    if (!Gunners.TryGetValue(_gunOf(__instance), out var gunner) || !gunner.Skipped.TryGetValue(formation, out float until)) return;
                    if (Mission.Current.CurrentTime < until) __result.UtilityValue = -1f;
                    else gunner.Skipped.Remove(formation);
                }
                catch (Exception e)
                {
                    Fail("target", e);
                }
            }
        }
    }
}
