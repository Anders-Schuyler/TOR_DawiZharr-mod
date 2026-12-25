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
    /// Astragoth's walker, step 4 (docs/BACKLOG.md): smoke from both stacks, more of it as Mechanical Overdrive builds; iron
    /// footfalls; steam from the boiler when he is hit. Only for him, by his race.
    /// The effects are entities of their own, moved along with him each tick: put on his skeleton, the smoke would lean and
    /// turn with his back.
    /// </summary>
    internal sealed class WalkerEffectsMissionLogic : MissionLogic
    {
        // build_astragoth_walker.py, build_cape: places on the model as it stands (human_skeleton's rest pose, 1x)
        private static readonly Vec3[] Stacks = { new Vec3(-0.19f, -0.28f, 1.75f), new Vec3(0.19f, -0.28f, 1.75f) };
        private static readonly Vec3 Valve = new Vec3(0f, -0.48f, 1.30f);
        private const string Steam = "prt_steam";   // Native's, with its sprite sheet set up (psys_flue_smoke_tall's is not)
        private const int Plumes = 2, SteamPlumes = 3;
        private const float SteamSeconds = 0.8f, SteamEvery = 4f, Linger = 6f;
        private const float Raised = 0.09f, Planted = 0.045f;   // of a foot's bone over its height at rest, 1x
        private const float StepSlowest = 0.6f, StepEvery = 0.16f;

        private readonly List<(GameEntity Entity, float Until)> _spent = new();
        private readonly List<ParticleSystem>[] _smoke = { new(), new() };
        private readonly GameEntity[] _stacks = new GameEntity[2];
        private readonly Vec3[] _stackAt = new Vec3[2];
        private readonly bool[] _up = new bool[2];
        private readonly int[] _stepSounds = { -1, -1, -1 };
        private Agent _walker;
        private GameEntity _steam;
        private readonly List<ParticleSystem> _steams = new();
        private Vec3 _valveAt;
        private BodySpace _body;
        private float _steamUntil, _steamReady, _nextStep;
        private int _overdrive, _steamSound = -1, _steps, _hisses;
        private bool _started, _failed;

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (_walker == null && agent.IsHuman && AstragothWalker.IsWalker(agent.Character)) _walker = agent;
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (!_started || _failed || affectedAgent != _walker || blow.InflictedDamage <= 0 || Mission.CurrentTime < _steamReady) return;
            _steamReady = Mission.CurrentTime + SteamEvery;
            _steamUntil = Mission.CurrentTime + SteamSeconds;
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed || (_walker == null && _spent.Count == 0)) return;
            try
            {
                float now = Mission.CurrentTime;
                for (int i = _spent.Count - 1; i >= 0; i--)
                {
                    if (now < _spent[i].Until) continue;
                    _spent[i].Entity.Remove(0);
                    _spent.RemoveAt(i);
                }
                if (_walker == null) return;
                if (!_walker.IsActive()) { PutOut(now); _walker = null; return; }
                if (!_started && !Light()) return;
                sbyte back = _walker.Monster.SpineUpperBoneIndex;
                for (int i = 0; i < 2; i++) _stacks[i].SetGlobalFrame(Upright(_body.At(_walker, back, _stackAt[i])));
                Stoke();
                Hiss(now, _body.At(_walker, back, _valveAt));
                Walk(now);
            }
            catch (Exception e)
            {
                _failed = true;
                ModLog.Error("walker effects: " + e.Message + " (off for this battle)");
                try { PutOut(Mission.CurrentTime); } catch { }
            }
        }

        /// <summary>Once his body stands: the stacks' and the valve's places in his back's own space, and the first smoke.</summary>
        private bool Light()
        {
            var skeleton = _walker.AgentVisuals?.GetSkeleton();
            if (skeleton == null) return false;
            _body = BodySpace.Of(_walker);
            sbyte back = _walker.Monster.SpineUpperBoneIndex, head = _walker.Monster.HeadLookDirectionBoneIndex;
            var rest = skeleton.GetBoneEntitialRestFrame(back, false);
            // the rest frames' own size: 1, or already his scale
            float size = skeleton.GetBoneEntitialRestFrame(head, false).origin.z / 1.573f;
            if (size < 0.5f || size > 3f) throw new InvalidOperationException("the rest pose's head is " + (size * 1.573f).ToString("0.00") + " m up");
            for (int i = 0; i < 2; i++)
            {
                _stackAt[i] = rest.TransformToLocal(Stacks[i] * size) * (1f / size);
                _stacks[i] = GameEntity.CreateEmpty(Mission.Scene);
                for (int k = 0; k < Plumes; k++) AddPlume(i);
            }
            _valveAt = rest.TransformToLocal(Valve * size) * (1f / size);
            for (int i = 0; i < 3; i++) _stepSounds[i] = SoundEvent.GetEventIdFromString("dz_walker_step_" + (i + 1));
            _steamSound = SoundEvent.GetEventIdFromString("dz_walker_steam");
            _started = true;
            var body = _walker.AgentVisuals.GetGlobalFrame();
            ModLog.Info("walker effects: stacks " + (_body.At(_walker, back, _stackAt[0]).z - _walker.Position.z).ToString("0.00")
                        + " m up (2.19 at 1.25x), scale " + _walker.AgentScale.ToString("0.00") + ", body frame " + body.rotation.u.Length.ToString("0.00")
                        + ", rest pose " + size.ToString("0.00") + ", " + _body + ", step sounds " + string.Join("/", _stepSounds));
            return true;
        }

        private void AddPlume(int stack)
        {
            var local = MatrixFrame.Identity;
            local.origin = new Vec3(0.02f * (_smoke[stack].Count % 2 == 0 ? 1 : -1), 0f, 0.05f * _smoke[stack].Count);
            var plume = ParticleSystem.CreateParticleSystemAttachedToEntity(IronDaemonMissionLogic.ChimneySmoke, _stacks[stack], ref local);
            if (plume != null) _smoke[stack].Add(plume);
        }

        /// <summary>One plume more on each stack at the second and the fourth step of Mechanical Overdrive.</summary>
        private void Stoke()
        {
            int stacks = Mission.GetMissionBehavior<LeaderAbilitiesMissionLogic>()?.OverdriveStacks(_walker) ?? 0;
            if (stacks <= _overdrive) return;
            _overdrive = stacks;
            if (stacks % 2 != 0) return;
            for (int i = 0; i < 2; i++) AddPlume(i);
        }

        private void Hiss(float now, Vec3 at)
        {
            if (_steam == null)
            {
                if (now >= _steamUntil) return;
                _steam = GameEntity.CreateEmpty(Mission.Scene);
                for (int i = 0; i < SteamPlumes; i++)
                {
                    var local = MatrixFrame.Identity;
                    local.origin = new Vec3(0.09f * (i - 1), 0f, 0.05f * (i % 2));
                    var p = ParticleSystem.CreateParticleSystemAttachedToEntity(Steam, _steam, ref local);
                    if (p != null) _steams.Add(p);
                }
                if (_steamSound >= 0) Mission.MakeSound(_steamSound, at, false, false, -1, -1);
                _hisses++;
            }
            _steam.SetGlobalFrame(Upright(at));
            if (now < _steamUntil) return;
            foreach (var p in _steams) p.SetEnable(false);
            _steams.Clear();
            _spent.Add((_steam, now + 3f));
            _steam = null;
        }

        /// <summary>A footfall each time a foot that was lifted comes down again while he walks.</summary>
        private void Walk(float now)
        {
            var visuals = _walker.AgentVisuals;
            var skeleton = visuals.GetSkeleton();
            if (skeleton == null) return;
            bool walks = _walker.Velocity.AsVec2.Length > StepSlowest;
            for (int i = 0; i < 2; i++)
            {
                sbyte foot = i == 0 ? _walker.Monster.PrimaryFootBoneIndex : _walker.Monster.SecondaryFootBoneIndex;
                if (foot < 0) continue;
                float lift = visuals.GetBoneEntitialFrame(foot, false).origin.z - skeleton.GetBoneEntitialRestFrame(foot, false).origin.z * _body.Stretch;
                if (lift > Raised) { _up[i] = true; continue; }
                if (!_up[i] || lift > Planted) continue;
                _up[i] = false;
                if (!walks || now < _nextStep) continue;
                _nextStep = now + StepEvery;
                _steps++;
                int sound = _stepSounds[MBRandom.RandomInt(3)];
                if (sound >= 0) Mission.MakeSound(sound, _walker.Position, false, false, -1, -1);
            }
        }

        private void PutOut(float now)
        {
            for (int i = 0; i < 2; i++)
            {
                foreach (var p in _smoke[i]) p.SetEnable(false);
                _smoke[i].Clear();
                if (_stacks[i] != null) _spent.Add((_stacks[i], now + Linger)); // the last smoke drifts off first
                _stacks[i] = null;
            }
            foreach (var p in _steams) p.SetEnable(false);
            _steams.Clear();
            if (_steam != null) _spent.Add((_steam, now + 3f));
            _steam = null;
        }

        private static MatrixFrame Upright(Vec3 at) => new MatrixFrame(Mat3.Identity, at);

        protected override void OnEndMission()
        {
            if (_started) ModLog.Info("walker effects: " + _steps + " footfalls, " + _hisses + " bursts of steam, " + (Plumes + _overdrive / 2) + " plumes a stack at the end");
            _walker = null;
            _spent.Clear();
        }
    }
}
