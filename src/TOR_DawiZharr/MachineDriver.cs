// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// An AI driver at the Iron Daemon or the Daemon's Tongue (Anders 2026-12-23): MachineTactics decides, this reads the battle for
    /// it four times a second and moves the rider by the game's scripted movement, which goes before his formation's orders.
    /// His formation has him back while no enemy is near (MachineTactics.Engage), while he retreats, and, on the player's side,
    /// under any order but Charge: a machine told to hold a place holds it, and still fires at what comes before its guns.
    /// Its crew: MachineCrew.cs.
    /// </summary>
    internal sealed partial class IronDaemonMissionLogic
    {
        private const float ThinkEvery = 0.25f;
        private const float ShrapnelLane = 1f;       // half the burst's width at the muzzle; it widens by Spread with every metre
        private const float ShrapnelPast = 12f;      // nor any friend this far behind the enemy aimed at
        private const int LoggedMoves = 30;

        private sealed class Drive
        {
            internal MachineTactics Tactics;
            internal readonly MachineTactics.View View = new MachineTactics.View();
            internal Agent Driver;                   // who has our orders now
            internal float NextThink;
        }

        private readonly MBList<Agent> _driveNear = new MBList<Agent>();
        private int _moves, _breaks, _aiShots;
        private bool _driveFailed;

        private void DriveMachine(Hull h, Agent rider)
        {
            if (_driveFailed) return;
            var d = h.Pilot ??= new Drive { Tactics = h.Tongue ? MachineTactics.Flames() : MachineTactics.Cannons() };
            try
            {
                if (d.Driver != null && d.Driver != rider) LetDrive(d);
                if (Mission.CurrentTime < d.NextThink) return;
                d.NextThink = Mission.CurrentTime + ThinkEvery;
                if (!MayDrive(rider)) { LetDrive(d); return; }
                Look(h, rider, d);
                var was = d.Tactics.Now;
                var now = d.Tactics.Think(d.View);
                if (now == MachineTactics.Move.Leave) { LetDrive(d); return; }
                d.Driver = rider;
                var goal = d.Tactics.Goal;
                var to = Ground(goal);
                if (now == MachineTactics.Move.Stand)
                    rider.SetScriptedPositionAndDirection(ref to, d.Tactics.Face.RotationInRadians, false, Agent.AIScriptedFrameFlags.NoAttack);
                else
                    rider.SetScriptedPosition(ref to, false, Agent.AIScriptedFrameFlags.NoAttack
                        | (now == MachineTactics.Move.Break ? Agent.AIScriptedFrameFlags.NeverSlowDown : Agent.AIScriptedFrameFlags.None));
                if (now == was) return;
                if (now == MachineTactics.Move.Break) _breaks++;
                if (_moves++ < LoggedMoves)
                    ModLog.Info("iron daemon: AI " + rider.Name + (h.Tongue ? " (Daemon's Tongue): " : ": ") + now
                                + (now == MachineTactics.Move.Break ? (d.Tactics.Through > 0 ? " through " + d.Tactics.Through + " enemies" : " away, nobody in the way") : "")
                                + ", " + goal.Distance(d.View.Position).ToString("0") + " m to go, nearest enemy "
                                + NearestEnemy(d.View).ToString("0") + " m, " + (d.View.Loaded ? "loaded" : "reloading"));
            }
            catch (Exception ex)
            {
                _driveFailed = true;
                LetDrive(d);
                ModLog.Error("iron daemon: AI driver: " + ex);
            }
        }

        private bool MayDrive(Agent rider)
        {
            if (rider == null || !rider.IsActive() || !rider.IsAIControlled || rider.IsRetreating() || rider.IsRunningAway) return false;
            if (Mission.Mode == MissionMode.Deployment || Mission.MissionEnded) return false;
            var f = rider.Formation;
            if (f == null || f.IsAIControlled || rider.Team == null || !rider.Team.IsPlayerTeam) return true;
            var order = f.GetReadonlyMovementOrderReference().OrderType;
            return order == OrderType.Charge || order == OrderType.ChargeWithTarget;
        }

        private void Look(Hull h, Agent rider, Drive d)
        {
            var v = d.View;
            v.Now = Mission.CurrentTime;
            v.Position = rider.Position.AsVec2;
            v.Heading = h.Heading;
            v.Speed = rider.MountAgent == null ? 0f : rider.MountAgent.GetRealGlobalVelocity().AsVec2.Length;
            v.Loaded = !h.Reloading;
            v.Firing = h.Burst != null;
            v.LastShot = h.LastShot;
            v.CanStand ??= CanStand;
            v.Enemies.Clear();
            v.Friends.Clear();
            _driveNear.Clear();
            Mission.GetNearbyAgents(v.Position, d.Tactics.Engage * 1.3f, _driveNear);
            foreach (var a in _driveNear)
            {
                if (!a.IsActive() || !a.IsHuman || a == rider || Crewing(a)) continue;
                if (a.IsEnemyOf(rider)) { if (!a.IsRunningAway) v.Enemies.Add(a.Position.AsVec2); }
                else v.Friends.Add(a.Position.AsVec2);
            }
        }

        private bool CanStand(Vec2 at)
        {
            if (!Mission.IsPositionInsideBoundaries(at)) return false;
            return Ground(at).GetNavMesh() != UIntPtr.Zero;
        }

        private WorldPosition Ground(Vec2 at)
        {
            float z = 0f;
            Mission.Scene.GetHeightAtPoint(at, BodyFlags.CommonCollisionExcludeFlags, ref z);
            return new WorldPosition(Mission.Scene, new Vec3(at.x, at.y, z));
        }

        private static float NearestEnemy(MachineTactics.View v)
        {
            float best = float.MaxValue;
            foreach (var e in v.Enemies) best = Math.Min(best, e.Distance(v.Position));
            return best;
        }

        /// <summary>Back to his formation's orders.</summary>
        private static void LetDrive(Drive d)
        {
            var a = d?.Driver;
            if (a == null) return;
            d.Driver = null;
            try { if (a.IsActive()) a.DisableScriptedMovement(); }
            catch (Exception ex) { ModLog.Error("iron daemon: letting the AI driver go: " + ex.Message); }
        }

        /// <summary>The Iron Daemon's shot at the nearest enemy before its cannons, unless a friend stands in the burst.</summary>
        private bool CannonsSeeTarget(Agent rider, Hull h)
        {
            var p = h.Entity.GetGlobalFrame().origin.AsVec2;
            Agent best = null;
            float nearest = AiRange;
            _driveNear.Clear();
            Mission.GetNearbyAgents(p, AiRange + ShrapnelPast, _driveNear);
            foreach (var a in _driveNear)
            {
                if (!a.IsActive() || !a.IsEnemyOf(rider)) continue;
                var to = a.Position.AsVec2 - p;
                float d = to.Length;
                if (d < 4f || d >= nearest || Vec2.DotProduct(to / d, h.Heading) < AiCone) continue;
                nearest = d;
                best = a;
            }
            if (best == null) return false;
            var way = (best.Position.AsVec2 - p) / nearest;
            foreach (var a in _driveNear)
            {
                if (!Spared(a, rider)) continue;
                var to = a.Position.AsVec2 - p;
                float along = Vec2.DotProduct(to, way);
                if (along > 0f && along < nearest + ShrapnelPast && (to - way * along).Length < ShrapnelLane + Spread * along) return false;
            }
            float yaw = (float)Math.Atan2(h.Heading.x * way.y - h.Heading.y * way.x, Vec2.DotProduct(h.Heading, way));
            h.AimYaw = Math.Max(-AimYawMax, Math.Min(AimYawMax, yaw));
            // laid on him, up or down the slope: fired level, everything went over his head where the ground falls away by 3 degrees
            var from = h.Entity.GetGlobalFrame().TransformToParent((Muzzles[0] + Muzzles[1]) * 0.5f);
            float ahead = Math.Max(1f, best.Position.AsVec2.Distance(from.AsVec2)), flight = ahead / (PelletSpeed * 0.95f);
            float rise = best.Position.z + best.GetEyeGlobalHeight() * 0.7f - from.z + 0.5f * Gravity * flight * flight;
            float pitch = (float)Math.Atan2(rise, ahead);
            if (pitch > AiPitchMax) return false;
            h.AimPitch = Math.Max(TonguePitchMin, pitch);
            return true;
        }

        /// <summary>One of the driver's side, whom the guns must not hit. A horse counts as its rider (the game gives it no side), a loose one as nobody.</summary>
        private bool Spared(Agent a, Agent rider)
        {
            var who = a.IsMount ? a.RiderAgent : a;
            return a.IsActive() && who != null && who != rider && !who.IsEnemyOf(rider) && !Crewing(who);
        }

        private void LogDrivers()
        {
            if (_moves > 0) ModLog.Info("iron daemon: AI drivers: " + _aiShots + " shots and bursts, " + _breaks + " charges through, " + _moves + " moves in all");
        }
    }
}
