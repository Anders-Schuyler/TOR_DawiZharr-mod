// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Bull Centaurs, K'daai and Astragoth go on through a fallen gate (Anders 2026-12-28: "stood idle for a few seconds after the second gate was destroyed. they
    /// then proceeded inside after I walked through the broken gate"). TOR takes attackers who cannot climb ladders out of their formation and sends them at the
    /// closed gate (TORMonsterSiegeLogic); after the last one it gives them only enemies within 15 m on their own level, and with none there it takes their
    /// target away and they stand. From then on this gives those of ours the nearest enemy they can walk to, however far, and walks them there; close to him
    /// they fight as TOR has it. With no enemy on the ground they go in through the gate and wait inside. TOR's own monsters are left as they are.
    /// </summary>
    internal sealed class SiegeBreachMissionLogic : MissionLogic
    {
        private const float Again = 1f;             // seconds between two looks at the same man
        private const int PerFrame = 2;             // men looked at in one frame, for the path searches
        private const int Tried = 5;                // nearest enemies a path is looked for
        private const float Close = 12f;            // a walk this short: the target alone will do, as TOR does within 15 m
        private const float SameLevel = 1.5f, Rise = 0.15f;     // an enemy this much higher or lower, and so much more for each metre of distance, is on the ground as he is
        private const float WideBody = 1.15f, Body = 0.5f;      // TOR's width for a path; if none is that wide, a man's
        private const float InsideBy = 12f;         // with nobody to fight: this far in from the gate
        private const float StuckAfter = 3f;        // has a target, but stands still out of its reach this long

        private sealed class Walker { public float Next, Still; public bool Walking; }

        private readonly Dictionary<Agent, Walker> _walkers = new();
        private readonly List<Agent> _queue = new();
        private List<CastleGate> _gates;
        private Vec3 _gate;
        private Vec2 _in;                           // from the gate into the town
        private bool _hadGate, _open, _failed;
        private float _sinceLook, _openFor, _firstIn = -1f;
        private int _sent, _toTheYard;

        public override void OnMissionTick(float dt)
        {
            if (_failed || !Mission.IsSiegeBattle || Mission.IsSallyOutBattle || !Mission.IsDeploymentFinished || Mission.MissionEnded) return;
            try
            {
                if (_open) _openFor += dt;
                _sinceLook += dt;
                if (_sinceLook >= 0.5f)
                {
                    Look(_sinceLook);
                    _sinceLook = 0f;
                }
                if (!_open) return;
                for (int i = 0; i < PerFrame && _queue.Count > 0; i++)
                {
                    var next = _queue[_queue.Count - 1];
                    _queue.RemoveAt(_queue.Count - 1);
                    if (Ours(next)) Send(next, _walkers[next]);
                }
            }
            catch (Exception e)
            {
                ModLog.Error("siege breach: " + e.Message + " (off for this battle)");
                _failed = true;
            }
        }

        protected override void OnEndMission()
        {
            if (!_open || _walkers.Count == 0) return;
            ModLog.Info("siege breach: " + _walkers.Count + " Bull Centaurs, K'daai and the like after the last gate; sent " + _sent + " times to an enemy, " + _toTheYard + " times inside the gate; "
                        + (_firstIn < 0f ? "none seen inside" : "the first inside after " + _firstIn.ToString("0.0") + " s"));
        }

        private static bool Ours(Agent a) =>
            a != null && a.IsActive() && a.IsHuman && a.IsAIControlled && !a.IsRunningAway && a.Team?.Side == BattleSideEnum.Attacker
            && a.Character?.StringId?.StartsWith("tor_cd_", StringComparison.Ordinal) == true && !a.Character.CanClimbLadders();

        /// <summary>Is a gate still closed (TOR's own test: the outer and the inner one), and who is due.</summary>
        private void Look(float passed)
        {
            _gates ??= Mission.MissionObjects.OfType<CastleGate>()
                .Where(g => g.GameEntity.IsValid && (g.GameEntity.HasTag(CastleGate.OuterGateTag) || g.GameEntity.HasTag(CastleGate.InnerGateTag))).ToList();
            CastleGate closed = null;
            foreach (var gate in _gates)
                if (!gate.IsDestroyed && !gate.IsGateOpen && (closed == null || gate.GameEntity.HasTag(CastleGate.InnerGateTag))) closed = gate;
            if (closed != null)
            {
                var frame = closed.GameEntity.GetGlobalFrame();
                _gate = frame.origin;
                _hadGate = true;
                // inward is away from his own side, which stands outside a closed gate: not every town's gate need face the same way
                _in = frame.rotation.f.AsVec2.Normalized();
                float side = 0f;
                foreach (var a in Mission.Agents)
                    if (a.IsActive() && a.IsHuman && a.Team?.Side == BattleSideEnum.Attacker) side += Math.Sign(Inward(a.Position));
                if (side > 0f) _in = new Vec2(-_in.x, -_in.y);
                if (_open) { _open = false; foreach (var kv in _walkers) Release(kv.Key, kv.Value); }
                return;
            }
            if (!_open)
            {
                _open = true;
                ModLog.Info("siege breach: no gate is closed any more" + (_hadGate ? "" : " (none was when the battle began)"));
            }
            foreach (var a in Mission.Agents)
            {
                if (!Ours(a)) continue;
                if (!_walkers.TryGetValue(a, out var w)) _walkers[a] = w = new Walker();
                w.Still = a.Velocity.AsVec2.Length < 0.3f ? w.Still + passed : 0f;
                if (_hadGate && _firstIn < 0f && Inward(a.Position) > 3f) _firstIn = _openFor;
                if (_openFor >= w.Next && !_queue.Contains(a)) _queue.Add(a);
            }
        }

        /// <summary>Metres past the gate, inward.</summary>
        private float Inward(Vec3 at) => (at.AsVec2 - _gate.AsVec2).DotProduct(_in);

        private void Send(Agent a, Walker w)
        {
            w.Next = _openFor + Again;
            var now = a.GetTargetAgent();
            if (now != null && now.IsActive() && now.IsEnemyOf(a) && Math.Abs(now.Position.z - a.Position.z) <= SameLevel)
            {
                float off = now.Position.AsVec2.Distance(a.Position.AsVec2);
                if (off <= 4f || off <= Close && w.Still < StuckAfter) { Release(a, w); return; }     // at him, or on the way
            }
            var foe = Nearest(a, out float walk);
            if (foe != null && walk <= Close)
            {
                Release(a, w);
                a.SetAutomaticTargetSelection(false);
                a.SetTargetAgent(foe);
                a.ForceAiBehaviorSelection();
                return;
            }
            WorldPosition to;
            if (foe != null)
            {
                to = foe.GetWorldPosition();
                if (!w.Walking) _sent++;
            }
            else
            {
                if (!_hadGate || Inward(a.Position) >= InsideBy - 3f) { Release(a, w); return; }
                to = new WorldPosition(Mission.Scene, UIntPtr.Zero, _gate + _in.ToVec3() * InsideBy, false);
                if (to.GetNavMesh() == UIntPtr.Zero || !Walk(a, to, out _)) { Release(a, w); return; }
                if (!w.Walking) _toTheYard++;
            }
            a.SetScriptedPosition(ref to, false, Agent.AIScriptedFrameFlags.None);
            w.Walking = true;
        }

        private static void Release(Agent a, Walker w)
        {
            if (!w.Walking) return;
            w.Walking = false;
            if (a.IsActive()) a.DisableScriptedMovement();
        }

        /// <summary>The enemy with the shortest walk among the nearest on the ground; men up on the walls are left to those who climb.</summary>
        private Agent Nearest(Agent a, out float walk)
        {
            var at = a.Position;
            var near = Mission.Agents
                .Where(e => e.IsActive() && e.IsHuman && e.IsEnemyOf(a) && !e.IsRunningAway)
                .Select(e => (Foe: e, Off: e.Position.AsVec2.Distance(at.AsVec2), High: Math.Abs(e.Position.z - at.z)))
                .Where(e => e.High <= SameLevel + Rise * e.Off)
                .OrderBy(e => e.Off).Take(Tried);
            Agent best = null;
            walk = float.MaxValue;
            foreach (var e in near)
            {
                if (e.Off >= walk) break;       // no walk is shorter than the straight line
                if (!Walk(a, e.Foe.GetWorldPosition(), out float length) || length >= walk) continue;
                walk = length;
                best = e.Foe;
            }
            return best;
        }

        private bool Walk(Agent a, WorldPosition to, out float length)
        {
            var from = a.GetWorldPosition();
            return Mission.Scene.GetPathDistanceBetweenPositions(ref from, ref to, WideBody, out length)
                   || Mission.Scene.GetPathDistanceBetweenPositions(ref from, ref to, Body, out length);
        }
    }
}
