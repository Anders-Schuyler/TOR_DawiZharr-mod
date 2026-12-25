// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using TaleWorlds.Library;

namespace TOR_DawiZharr
{
    /// <summary>
    /// How an AI driver uses the Iron Daemon and the Daemon's Tongue (Anders 2026-12-23: "stay at range fire at enemies and when
    /// the enemy approaches charge through to get distance and then fire again"). Decides only where to go; MachineDriver.cs
    /// reads the battle for it and gives the orders, and the guns fire by themselves whenever they bear.
    /// - Stand: at range, still, facing the nearest enemy.
    /// - Approach: nobody within range and the guns loaded: closer. Never while they reload.
    /// - Shift: loaded, but no shot for ShiftAfter seconds (friends in the way, or it stands turned away): to another firing place.
    /// - Break: enemies within Press while the guns reload, or within LoadedPress whatever they do: through them and on until the
    ///   nearest is Clear metres off (RunOut at most). It needs that much: men gain about 4 m a second while it turns round.
    /// Horsemen keep up with it, so it gets a shot or two at them as they come and then rides them down; turning on them after 9 s
    /// with a shot ready was tried in the simulator: no more shots, and less room from men on foot (2026-12-23).
    /// No engine calls, so tools/oneoff/machine_ai_sim runs this same file outside the game.
    /// </summary>
    public sealed class MachineTactics
    {
        public enum Move { Leave, Stand, Approach, Shift, Break }

        /// <summary>What the driver sees. Distances are from the middle of the machine.</summary>
        public sealed class View
        {
            public float Now, Speed;
            public Vec2 Position, Heading;
            public bool Loaded, Firing;             // Firing: a burst burns now
            public float LastShot;
            public readonly List<Vec2> Enemies = new List<Vec2>(), Friends = new List<Vec2>();
            public Func<Vec2, bool> CanStand;       // inside the battle's bounds and on walkable ground
        }

        private const float ShiftAfter = 5f;        // s loaded without a shot
        private const float ArriveWithin = 6f;
        private const float BreakLimit = 18f, ShiftLimit = 12f;     // s: then it stands where it is
        private const float StuckAfter = 2f, StuckMetres = 1.5f;    // a charge that has stopped picks another way
        private const float LaneHalf = 2.5f;        // the machine is 3.1 m wide
        private const float LoadedPress = 8f;       // with a shot ready it waits this long: the guns do most up close
        private const float Contact = 5.5f;         // touching the hull: a burning burst no longer holds it
        private const int Ways = 16;

        public readonly float Range, Press, Clear, RunOut, Engage;

        /// <param name="range">stands off this far from the nearest enemy</param>
        /// <param name="press">an enemy this near starts the charge</param>
        /// <param name="clear">the charge ends once the nearest enemy is this far behind</param>
        /// <param name="runOut">how far the charge carries it at most</param>
        /// <param name="engage">leaves its formation's orders when an enemy is this near</param>
        public MachineTactics(float range, float press, float clear, float runOut, float engage)
        {
            Range = range; Press = press; Clear = clear; RunOut = runOut; Engage = engage;
        }

        /// <summary>The Iron Daemon's shrapnel carries 45 m.</summary>
        public static MachineTactics Cannons() => new MachineTactics(38f, 16f, 46f, 90f, 100f);
        /// <summary>The Daemon's Tongue's fire is laid on enemies up to 22 m from the mouths, 2.2 m ahead of the middle.</summary>
        public static MachineTactics Flames() => new MachineTactics(20f, 10f, 40f, 80f, 80f);

        public Move Now { get; private set; } = Move.Leave;
        public Vec2 Goal { get; private set; }
        public Vec2 Face { get; private set; } = new Vec2(0f, 1f);
        /// <summary>Enemies in the way of the charge under way, for the log.</summary>
        public int Through { get; private set; }

        private float _since, _idleFrom, _progressAt;
        private Vec2 _progress, _failedWay;
        private bool _hasFailedWay;

        public Move Think(View v)
        {
            int near = Nearest(v.Enemies, v.Position, out float d);
            if (near < 0 || (Now == Move.Leave && d > Engage) || d > Engage * 1.3f) { Now = Move.Leave; return Now; }
            var to = v.Enemies[near] - v.Position;
            if (d > 0.1f) Face = to / d;
            if (Now == Move.Leave) Stand(v);

            if (Now == Move.Break)
            {
                if (v.Now - _progressAt >= StuckAfter)
                {
                    if (v.Position.Distance(_progress) < StuckMetres)
                    {
                        _failedWay = (Goal - v.Position).Normalized();
                        _hasFailedWay = true;
                        if (!StartBreak(v)) Stand(v);
                        return Now;
                    }
                    _progress = v.Position; _progressAt = v.Now;
                }
                if (d < Clear && v.Position.Distance(Goal) > ArriveWithin && v.Now - _since < BreakLimit) return Now;
                Stand(v);
            }
            if (d < (v.Firing ? Contact : v.Loaded ? Math.Min(Press, LoadedPress) : Press)) { _hasFailedWay = false; if (StartBreak(v)) return Now; }
            if (Now == Move.Shift)
            {
                if (v.Loaded && v.LastShot < _since && v.Position.Distance(Goal) > ArriveWithin && v.Now - _since < ShiftLimit) return Now;
                Stand(v);
            }
            if (Now == Move.Approach && (d <= Range || !v.Loaded)) Stand(v);
            if (d > Range * 1.1f && v.Loaded)
            {
                Goal = v.Enemies[near] - Face * (Range * 0.85f);
                if (Now != Move.Approach) { Now = Move.Approach; _since = v.Now; }
                return Now;
            }
            // standing: where it stops, not back to where it was told to
            if (v.Speed > 1f || v.Position.Distance(Goal) > 3f) Goal = v.Position;
            if (!v.Loaded || v.Firing) _idleFrom = v.Now;
            else if (v.Now - _idleFrom > ShiftAfter) StartShift(v, v.Enemies[near], d);
            return Now;
        }

        private void Stand(View v)
        {
            Now = Move.Stand;
            Goal = v.Position;
            _since = _idleFrom = v.Now;
        }

        /// <summary>The way out: rather ahead than round, through the enemies who came up but not into the thick of an army, no
        /// friends under the wheels, and open ground at the end of it.</summary>
        private bool StartBreak(View v)
        {
            float best = float.MinValue;
            var goal = Vec2.Zero;
            int through = 0;
            foreach (float length in new[] { RunOut, RunOut * 0.6f })      // a shorter run where the field ends
            {
                for (int i = 0; i < Ways; i++)
                {
                    var way = Turn(v.Heading, (float)(2 * Math.PI * i / Ways));
                    if (_hasFailedWay && Vec2.DotProduct(way, _failedWay) > 0.9f) continue;
                    var end = v.Position + way * length;
                    if (!v.CanStand(end) || !v.CanStand(v.Position + way * (length * 0.5f))) continue;
                    int foes = InLane(v.Enemies, v.Position, way, length, LaneHalf), friends = InLane(v.Friends, v.Position, way, length, LaneHalf);
                    Nearest(v.Enemies, end, out float clear);
                    float score = Vec2.DotProduct(way, v.Heading) + 2.5f * Math.Min(1f, clear / length) + 1.6f * Math.Min(foes, 4) / 4f
                                  - 0.15f * Math.Max(0, foes - 10) - 0.5f * friends;
                    if (score <= best) continue;
                    best = score; goal = end; through = foes;
                }
                if (best > float.MinValue) break;
            }
            if (best == float.MinValue) return false;
            Now = Move.Break;
            Goal = goal;
            Through = through;
            _since = _progressAt = v.Now;
            _progress = v.Position;
            return true;
        }

        /// <summary>Another firing place round the same enemy, with no friend between, the nearest such.</summary>
        private void StartShift(View v, Vec2 enemy, float distance)
        {
            _idleFrom = v.Now;
            var back = (v.Position - enemy) / Math.Max(distance, 0.1f);
            float reach = Math.Max(Press + 4f, Math.Min(distance, Range) * 0.85f), best = float.MaxValue;
            var goal = Vec2.Zero;
            for (int i = -4; i <= 4; i++)
            {
                var from = Turn(back, i * (float)Math.PI / 8f);
                var at = enemy + from * reach;
                if (!v.CanStand(at)) continue;
                Nearest(v.Enemies, at, out float clear);
                if (clear < Press) continue;
                float cost = at.Distance(v.Position) + 40f * InLane(v.Friends, at, -from, reach, LaneHalf);
                if (cost >= best) continue;
                best = cost; goal = at;
            }
            if (best == float.MaxValue || goal.Distance(v.Position) <= 1f) return;
            Now = Move.Shift;
            Goal = goal;
            _since = v.Now;
        }

        internal static Vec2 Turn(Vec2 v, float angle)
        {
            float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
            return new Vec2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private static int Nearest(List<Vec2> all, Vec2 at, out float distance)
        {
            int best = -1;
            distance = float.MaxValue;
            for (int i = 0; i < all.Count; i++)
            {
                float d = all[i].Distance(at);
                if (d < distance) { distance = d; best = i; }
            }
            return best;
        }

        /// <summary>How many stand within half of the line from there, up to length.</summary>
        public static int InLane(List<Vec2> all, Vec2 from, Vec2 way, float length, float half)
        {
            int n = 0;
            foreach (var p in all)
            {
                var to = p - from;
                float along = Vec2.DotProduct(to, way);
                if (along > 0f && along < length && (to - way * along).Length < half) n++;
            }
            return n;
        }
    }
}
