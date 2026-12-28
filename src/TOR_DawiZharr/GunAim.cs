// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.AI.CommonAIFunctions;
using TOR_Core.BattleMechanics.Artillery;

namespace TOR_DawiZharr
{
    /// <summary>
    /// How AI gunners aim our guns (2026-12-24, found in the review of HoldFire.cs). Two limits in how barrels are raised:
    /// - the game (RangedSiegeWeapon.CalculateLocalDirectionAndLocalAngleToShootTarget) adds sin(angle) to a level direction of length 1,
    ///   so it never raises a barrel above 45 degrees, whatever was asked for. The Dreadquake and the Deathshrieker aim from 45 to 80, so
    ///   in AI hands both fired at 45 always and hit only what stood at that one distance (about 120 and 190 m);
    /// - TOR (BaseFieldSiegeWeapon.GetTargetReleaseAngle) reckons without the air, and the Magma Cannon's shots fell some 10 percent short.
    /// Here the shot's flight is stepped with gravity and air friction, as the aim guide does, for the elevation that reaches the man aimed at.
    /// Moving men are led by the real time of flight. The point aimed at is kept for AimTime, or the barrel would never come to rest on it, and
    /// the game fires only then. A man no elevation or turn reaches (too near, too far, too far aside) is no target.
    /// Only our three guns, known by their shots, and only with an AI gunner; the player's aim and TOR's guns are left as they are.
    /// </summary>
    internal static class GunAim
    {
        private const float Gravity = 9.806f;      // as AimGuide.cs
        internal const float Step = 0.1f;           // seconds; stepped by the mean of the speeds, so coarse steps do
        private const float LongestFlight = 25f;
        private const float AimTime = 0.8f;
        private const int Samples = 12, Halvings = 14;
        private const int ShotsLogged = 9;

        /// <summary>An elevation that reaches the point aimed at.</summary>
        internal struct Solution
        {
            public float Angle, Time, Distance;   // radians, seconds, level distance from the muzzle
        }

        internal sealed class Gunner
        {
            public Target Target;
            public float AimedAt = float.MinValue;
            public bool Reached;       // the point can be hit
            public Vec3 Point;
            public Solution Shot;
        }

        private delegate void AnglesOf(RangedSiegeWeapon gun, Vec3 direction, out float turn, out float angle);

        private static readonly ConditionalWeakTable<BaseFieldSiegeWeapon, Gunner> Gunners = new();
        private static readonly Dictionary<int, (string Gun, Vec3 Muzzle, Vec3 Point)> Fired = new();   // by the gunner's index
        private static AnglesOf _anglesOf;
        private static int _logged;
        private static Mission _mission;
        internal static bool Failed { get; private set; }

        internal static void Fail(string where, Exception e)
        {
            if (Failed) return;
            Failed = true;
            ModLog.Error("gun aim: " + where + ": " + e.Message + " (off from now on, TOR aims)");
        }

        /// <summary>One of our three guns with an AI gunner.</summary>
        internal static bool IsOurs(BaseFieldSiegeWeapon gun) =>
            gun?.PilotAgent != null && gun.PilotAgent.IsAIControlled
            && DawiZharrShellMissionLogic.RadiusOf(AimGuideMissionLogic.ShotOf(gun)?.StringId) != null;

        /// <summary>What the gun aims at now; null while it has no man to aim at.</summary>
        internal static Gunner AimOf(BaseFieldSiegeWeapon gun)
        {
            var target = gun.Target;
            var man = target?.Agent;
            if (man == null || !man.IsActive()) return null;
            float now = Mission.Current.CurrentTime;
            var gunner = Gunners.GetOrCreateValue(gun);
            if (gunner.Target == target && now >= gunner.AimedAt && now - gunner.AimedAt < AimTime)
            {
                // the muzzle moves as the barrel turns
                gunner.Reached = Solve(gun, gunner.Point, out gunner.Shot);
                return gunner;
            }
            gunner.Target = target;
            gunner.AimedAt = now;
            var at = man.CollisionCapsuleCenter;
            gunner.Point = at;
            gunner.Reached = Solve(gun, at, out gunner.Shot);
            var speed = man.GetAverageRealGlobalVelocity().AsVec2;
            if (!gunner.Reached || speed.LengthSquared < 0.25f) return gunner;
            for (int i = 0; i < 2; i++)
            {
                var lead = speed * gunner.Shot.Time;
                gunner.Point = at + lead.ToVec3(0f);
                gunner.Reached = Solve(gun, gunner.Point, out var shot);
                if (!gunner.Reached) break;
                gunner.Shot = shot;
            }
            return gunner;
        }

        /// <summary>A direction of the world as turn and elevation in the gun's own frame.</summary>
        internal static void Angles(RangedSiegeWeapon gun, Vec3 direction, out float turn, out float angle)
        {
            _anglesOf ??= (AnglesOf)Delegate.CreateDelegate(typeof(AnglesOf), AccessTools.Method(typeof(RangedSiegeWeapon), "CalculateLocalAnglesFromGlobalDirection"));
            _anglesOf(gun, direction, out turn, out angle);
        }

        private static float Friction(BaseFieldSiegeWeapon gun)
        {
            var weapon = AimGuideMissionLogic.ShotOf(gun)?.PrimaryWeapon;
            return weapon == null ? 0f : ItemObject.GetAirFrictionConstant(weapon.WeaponClass, weapon.WeaponFlags);
        }

        /// <summary>The elevation, within the gun's limits, whose shot passes through the point; the high arc for a gun that prefers it.
        /// TOR sets a gun down tilted toward the enemy, and the limits tilt with it: they are taken from the level that much off.</summary>
        internal static bool Solve(BaseFieldSiegeWeapon gun, Vec3 point, out Solution shot)
        {
            var way = point - AimGuideMissionLogic.Muzzle(gun);
            float distance = way.AsVec2.Length;
            Angles(gun, way.AsVec2.Normalized().ToVec3(0f), out _, out float tilt);
            return Solve(AimGuideMissionLogic.Speed(gun), Friction(gun), distance, way.z, gun.BottomReleaseAngleRestriction - tilt,
                gun.TopReleaseAngleRestriction - tilt, gun.PreferHighAngle, out shot);
        }

        internal static bool Solve(float speed, float friction, float distance, float height, float bottom, float top, bool high, out Solution shot)
        {
            shot = default;
            shot.Distance = distance;
            // from the steep end down, or from the flat end up: the first elevation that no longer falls short
            float from = high ? top : bottom, to = high ? bottom : top;
            float shortOf = from;
            if (Above(speed, friction, distance, height, from, out float time) - height is var first && first >= 0f)
            {
                shot.Angle = from;
                shot.Time = time;
                return first <= 1f;    // a little over the point at the gun's limit still hits the man; more is too near for it
            }
            for (int i = 1; i <= Samples; i++)
            {
                float angle = from + (to - from) * i / Samples;
                if (Above(speed, friction, distance, height, angle, out time) < height)
                {
                    shortOf = angle;
                    continue;
                }
                float over = angle;
                for (int k = 0; k < Halvings; k++)
                {
                    float middle = 0.5f * (shortOf + over);
                    if (Above(speed, friction, distance, height, middle, out float t) < height) shortOf = middle;
                    else { over = middle; time = t; }
                }
                shot.Angle = over;
                shot.Time = time;
                return true;
            }
            return false;
        }

        /// <summary>The shot's height over the muzzle when it has gone that far; far below when it sinks under the given height before.</summary>
        private static float Above(float speed, float friction, float distance, float height, float angle, out float time)
        {
            float x = 0f, z = 0f, vx = speed * MathF.Cos(angle), vz = speed * MathF.Sin(angle);
            time = 0f;
            while (time < LongestFlight)
            {
                Fly(friction, ref vx, ref vz, out float dx, out float dz);
                if (x + dx >= distance)
                {
                    float part = dx > 0.0001f ? (distance - x) / dx : 0f;
                    time += Step * part;
                    return z + dz * part;
                }
                x += dx;
                z += dz;
                time += Step;
                if (vz < 0f && z < height) break;
            }
            return -10000f;
        }

        // one step of the flight; drag as the game's: speed squared times the friction
        private static void Fly(float friction, ref float vx, ref float vz, out float dx, out float dz)
        {
            float drag = MathF.Sqrt(vx * vx + vz * vz) * friction;
            float mx = vx - vx * drag * Step * 0.5f, mz = vz - (Gravity + vz * drag) * Step * 0.5f;
            drag = MathF.Sqrt(mx * mx + mz * mz) * friction;
            vx -= mx * drag * Step;
            vz -= (Gravity + mz * drag) * Step;
            dx = mx * Step;
            dz = mz * Step;
        }

        /// <summary>The shot's way to the point aimed at, a point every Step seconds from the muzzle on.</summary>
        internal static List<Vec3> Way(BaseFieldSiegeWeapon gun, Gunner aim)
        {
            var muzzle = AimGuideMissionLogic.Muzzle(gun);
            var line = (aim.Point - muzzle).AsVec2.Normalized();
            float friction = Friction(gun), speed = AimGuideMissionLogic.Speed(gun);
            float x = 0f, z = 0f, vx = speed * MathF.Cos(aim.Shot.Angle), vz = speed * MathF.Sin(aim.Shot.Angle);
            var way = new List<Vec3> { muzzle };
            for (float t = 0f; t < LongestFlight && x < aim.Shot.Distance; t += Step)
            {
                Fly(friction, ref vx, ref vz, out float dx, out float dz);
                x += dx;
                z += dz;
                way.Add(muzzle + (line * x).ToVec3(z));
            }
            return way;
        }

        /// <summary>Where the shot bursts: on the first man in its way, whoever he is, else at the point aimed at.</summary>
        internal static Vec3 BurstPoint(BaseFieldSiegeWeapon gun, Gunner aim)
        {
            const float Beside = 0.6f, Clear = 6f;   // paces off the line; the gun's own crew
            var muzzle = AimGuideMissionLogic.Muzzle(gun);
            var line = (aim.Point - muzzle).AsVec2;
            if (line.Length < Clear) return aim.Point;
            line = line.Normalized();
            float friction = Friction(gun), speed = AimGuideMissionLogic.Speed(gun);
            var path = new List<(float X, float Z)> { (0f, 0f) };
            float x = 0f, z = 0f, vx = speed * MathF.Cos(aim.Shot.Angle), vz = speed * MathF.Sin(aim.Shot.Angle);
            for (float t = 0f; t < LongestFlight && x < aim.Shot.Distance; t += Step)
            {
                Fly(friction, ref vx, ref vz, out float dx, out float dz);
                x += dx;
                z += dz;
                path.Add((x, z));
            }
            float nearest = aim.Shot.Distance;
            var burst = aim.Point;
            foreach (var man in Mission.Current.Agents)
            {
                if (!man.IsActive()) continue;
                var way = man.Position - muzzle;
                float along = way.x * line.x + way.y * line.y;
                if (along < Clear || along >= nearest || Math.Abs(way.x * line.y - way.y * line.x) > Beside) continue;
                int i = path.FindIndex(p => p.X >= along);
                if (i < 1) continue;
                float part = (along - path[i - 1].X) / Math.Max(0.0001f, path[i].X - path[i - 1].X);
                float over = path[i - 1].Z + (path[i].Z - path[i - 1].Z) * part - way.z;
                if (over < -0.3f || over > (man.IsHuman ? 1.9f : 2.2f)) continue;
                nearest = along;
                burst = man.Position;
            }
            return burst;
        }

        /// <summary>Turns the gun toward its man; true when it rests on him.</summary>
        private static bool Aim(BaseFieldSiegeWeapon gun)
        {
            var aim = AimOf(gun);
            if (aim == null || !Turn(gun, aim, out float turn, out float angle)) return false;
            gun.AimAtRotation(turn, angle);
            if (!gun.CheckIsTargetReached(aim.Point)) return false;
            if (_mission != Mission.Current) { _mission = Mission.Current; Fired.Clear(); }
            Fired[gun.PilotAgent.Index] = ((gun as ArtilleryRangedSiegeWeapon)?.DisplayName, AimGuideMissionLogic.Muzzle(gun), aim.Point);
            return true;
        }

        private static bool Turn(BaseFieldSiegeWeapon gun, Gunner aim, out float turn, out float angle)
        {
            turn = angle = 0f;
            if (!aim.Reached) return false;
            var level = (aim.Point - AimGuideMissionLogic.Muzzle(gun)).AsVec2.Normalized();
            var direction = (level * MathF.Cos(aim.Shot.Angle)).ToVec3(MathF.Sin(aim.Shot.Angle));
            Angles(gun, direction, out turn, out angle);
            return Math.Abs(turn) <= gun.DirectionRestriction * 0.5f;
        }

        /// <summary>The gun can hit its man: elevation and turn are within its limits.</summary>
        internal static bool CanHit(BaseFieldSiegeWeapon gun, Gunner aim) => Turn(gun, aim, out _, out _);

        /// <summary>A shell of an AI gunner's came down (Artillery.cs): the first few tell in the log how well the guns aim.</summary>
        internal static void ReportImpact(Agent shooter, Vec3 position)
        {
            if (_logged >= ShotsLogged || shooter == null || _mission != Mission.Current || !Fired.TryGetValue(shooter.Index, out var shot)) return;
            Fired.Remove(shooter.Index);
            _logged++;
            ModLog.Info($"gun aim: {shot.Gun} aimed {(shot.Point - shot.Muzzle).AsVec2.Length:0} m away, burst {(position - shot.Muzzle).AsVec2.Length:0} m away, "
                + $"{position.AsVec2.Distance(shot.Point.AsVec2):0.0} m from the point");
        }

        private const int SilentLogged = 8;
        private static readonly HashSet<string> Silent = new();   // by gun and reason, this battle
        private static Mission _silentMission;

        /// <summary>Why a manned, loaded gun leaves an enemy formation alone (2026-12-28: two guns stood a whole battle without a shot,
        /// and the log could not say why). Once for each gun and reason.</summary>
        private static void TellSilent(BaseFieldSiegeWeapon gun, Gunner spot)
        {
            if (_silentMission != Mission.Current) { _silentMission = Mission.Current; Silent.Clear(); }
            if (Silent.Count >= SilentLogged) return;
            var way = spot.Point - AimGuideMissionLogic.Muzzle(gun);
            string why;
            if (spot.Reached)
            {
                Angles(gun, way.AsVec2.Normalized().ToVec3(0f), out float turn, out _);
                why = "too far aside, " + (Math.Abs(turn) * 57.3f).ToString("0") + " degrees of " + (gun.DirectionRestriction * 28.65f).ToString("0");
            }
            else why = "no elevation reaches it";
            string key = (gun as ArtilleryRangedSiegeWeapon)?.DisplayName + (spot.Reached ? " aside" : " reach");
            if (!Silent.Add(key)) return;
            ModLog.Info("gun aim: " + (gun as ArtilleryRangedSiegeWeapon)?.DisplayName + " leaves an enemy formation alone: " + way.AsVec2.Length.ToString("0")
                        + " m away and " + way.z.ToString("0") + " m up, " + why);
        }

        // At game start: patching runs static constructors of TOR's gun classes (CLAUDE.md, MortarRecoil.cs). The virtual method TOR's gunner
        // calls, so nothing of it is built into its callers.
        [PatchAtGameStart]
        [HarmonyPatch(typeof(RangedSiegeWeapon), nameof(RangedSiegeWeapon.AimAtThreat))]
        internal static class AimPatch
        {
            public static bool Prefix(RangedSiegeWeapon __instance, ref bool __result)
            {
                if (Failed || !(__instance is BaseFieldSiegeWeapon gun)) return true;
                try
                {
                    if (!IsOurs(gun)) return true;
                    __result = Aim(gun);
                    return false;
                }
                catch (Exception e)
                {
                    Fail("aim", e);
                    return true;
                }
            }
        }

        /// <summary>TOR asks this for a formation before it chooses one, and again before it fires.</summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(BaseFieldSiegeWeapon), nameof(BaseFieldSiegeWeapon.IsTargetInRange))]
        internal static class RangePatch
        {
            public static void Postfix(BaseFieldSiegeWeapon __instance, Vec3 position, ref bool __result)
            {
                if (Failed) return;
                try
                {
                    if (!IsOurs(__instance)) return;
                    var spot = new Gunner { Point = position };
                    spot.Reached = Solve(__instance, position, out spot.Shot);
                    __result = CanHit(__instance, spot);
                    if (!__result && __instance.Target == null) TellSilent(__instance, spot);
                }
                catch (Exception e)
                {
                    Fail("range", e);
                }
            }
        }
    }
}
