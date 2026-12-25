// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Kiln's Breath, Astragoth's flamethrower on the side of his left arm (Anders 2026-12-23: "astragoth should have a
    /// flamethrower in his off-hand not a shield. look at the dawi irondrake flamethrower"; only how it shoots, its flame
    /// and its ammunition, not its gun). The game lets nothing in the left hand attack, so to the game it is a shield
    /// strapped to the forearm, and the fire is ours, after TOR's FirearmsMissionLogic: a burst is 12 fire missiles,
    /// unseen themselves, under one drakegun_fire stream. It burns the canisters he carries (one a burst, three bursts to
    /// a reload, as the Irondrakes), and he holds his left arm out while it burns.
    /// TOR's 1.2 s with the stream shut 0.5 s early looked like a fireball (Anders 2026-12-23: "it shot a fire ball vs being
    /// a flamethrower"): its flames fly at 20 m/s and live 1 s, so the stream was shut before its front had arrived and
    /// left the mouth as one cloud. Now it burns 3 s, as in the clip, with the same missiles, damage and time for a magazine.
    /// The missiles are plain ones: AddCustomMissileWithWeaponDamage would add the hammer's damage, so the canister itself
    /// has the Irondrakes' 25 (15 and a tenth of the drakegun's 100).
    /// Each burst starts as in a reference clip (2026-12-23): blue-white light and white sparks
    /// at the mouth, then the fire; its light turns from blue-white to orange. No explosion effect: it made the start a ball too.
    /// Lords fire on their own at an enemy in front within Reach; the player with the key that switches a weapon's mode
    /// (X), which a one-handed hammer does not use.
    /// </summary>
    internal sealed class FlamethrowerMissionLogic : MissionLogic
    {
        public const string Thrower = "tor_cd_unique_kilns_breath";
        public const string Canister = "tor_cd_weapon_ammo_kiln_canister";

        private const float BurstLength = 3f, ShotInterval = 0.25f;     // TOR's drakegun: 1.2 and 0.1, 12 missiles as well
        private const float LightFade = 0.5f;                           // the light goes down over the burst's last part
        private const float SoundEvery = 1.1f;                          // the drakegun's roar is 1.2 s long
        private const float Swing = 6f;                                 // how fast the jet follows a new aim, share of the way per s
        private const float BaseSpeed = 15f, Speed = 33f;               // TOR's drakegun
        private const float MissileLife = 0.45f;                        // about 14 m, then the fire is spent
        private const float Spread = 0.05f;                             // radians
        private const int Magazine = 3;                                 // TOR's drakegun
        private const float BetweenBursts = 1.5f, Reload = 9f;     // three bursts and a reload: 21 s, as with TOR's 1.2 s bursts
        private const float Reach = 10f, MinDot = 0.8f, MaxRise = 3f, LaneWidth = 0.8f;
        private const float DecideInterval = 0.25f;
        // the mouth in the item's own space, which is the forearm bone's: x along the arm, z out of its outer side (build_dz_wargear.py, build_flamer)
        private static readonly Vec3 Muzzle = new Vec3(0.48f, 0f, 0.17f);
        // stands with the left forearm level and straight ahead, the hammer in front of him: a guard's idle, 65 s long
        private const string Pose = "act_idle_1h_with_shield_3_left_stance";
        private const string Flame = "drakegun_fire", Sound = "drakefire";
        private const string Sparks = "psys_game_sparkle_b";            // the game's white sparks, 0.3 s each
        private const float SparkTime = 0.35f, FlashLight = 0.15f, ToOrange = 0.45f;
        private static readonly Vec3 BlueWhite = new Vec3(0.6f, 0.85f, 1f), Orange = new Vec3(1f, 0.45f, 0.1f);

        private sealed class Bearer
        {
            public Agent Agent;
            public int Left = Magazine;         // bursts before a reload
            public float Ready;                 // mission time of the next possible burst
            public float NextLook;
            public float Until, NextShot, NextSound; // the burst that burns now
            public Vec3 Way;                    // where the jet points
            public BodySpace Body;
            public Agent Target;
            public GameEntity Stream;
            public ParticleSystem Fire, Sparks;
            public Light Light;
            public bool Burning, Posed, ReloadTold = true;
        }

        private readonly Dictionary<Agent, Bearer> _bearers = new();
        private readonly List<Agent> _gone = new();
        private readonly List<(Mission.Missile Missile, float Until)> _missiles = new();
        private readonly List<(GameEntity Entity, float Until)> _spent = new();
        private readonly MBList<Agent> _near = new();
        private ActionIndexCache _pose;
        private bool _poseMade, _failed;
        private ItemObject _canister;
        private int _bursts, _hits, _damage;

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (_failed || !agent.IsHuman) return;
            for (var i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                if (agent.Equipment[i].Item?.StringId == Thrower)
                {
                    _bearers[agent] = new Bearer { Agent = agent };
                    ModLog.Info("Kiln's Breath: " + agent.Character?.StringId + " carries it, " + Canisters(agent, out _) + " canisters");
                    return;
                }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent != null && _bearers.TryGetValue(affectedAgent, out var b))
            {
                Stop(b, false);
                _bearers.Remove(affectedAgent);
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_bursts == 0 || affectorWeapon.Item?.StringId != Canister) return;
            _hits++;
            _damage += blow.InflictedDamage;
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed || (_bearers.Count == 0 && _missiles.Count == 0 && _spent.Count == 0)) return;
            try
            {
                float now = Mission.CurrentTime;
                Expire(now);
                _gone.Clear();
                foreach (var b in _bearers.Values)
                {
                    if (!b.Agent.IsActive()) { Stop(b, false); _gone.Add(b.Agent); continue; }
                    if (b.Burning) Burn(b, now, dt);
                    else Decide(b, now);
                }
                foreach (var a in _gone) _bearers.Remove(a);
            }
            catch (Exception e)
            {
                _failed = true;
                foreach (var b in _bearers.Values) try { Stop(b, false); } catch { }
                ModLog.Error("Kiln's Breath: " + e.Message + " (off for this battle)");
            }
        }

        // ---- when to fire ----

        private void Decide(Bearer b, float now)
        {
            var agent = b.Agent;
            bool player = agent.IsMainAgent && agent.IsPlayerControlled;
            if (player && !b.ReloadTold && now >= b.Ready)
            {
                b.ReloadTold = true;
                Tell(new TextObject("{=dz_kiln_ready}Kiln's Breath is ready again."));
            }
            if (player)
            {
                var input = Mission.InputManager;
                if (input == null || !input.IsGameKeyPressed(CombatHotKeyCategory.ToggleWeaponMode)) return;
            }
            else
            {
                if (now < b.Ready || now < b.NextLook) return;
                b.NextLook = now + DecideInterval;
            }
            if (Mission.Mode != MissionMode.Battle || !InHand(agent)) return;
            int canisters = Canisters(agent, out var slot);
            if (canisters <= 0)
            {
                if (player) Tell(new TextObject("{=dz_kiln_empty}Kiln's Breath: no canisters left."));
                return;
            }
            if (player)
            {
                if (now < b.Ready)
                {
                    if (!b.ReloadTold)
                        Tell(new TextObject("{=dz_kiln_reload}Kiln's Breath is being recharged: {SECONDS} s.").SetTextVariable("SECONDS", MathF.Ceiling(b.Ready - now)));
                    return;
                }
                b.Target = null;
            }
            else
            {
                // never in the middle of his own blow
                var stage = agent.GetCurrentActionStage(1);
                if (stage == Agent.ActionStage.AttackReady || stage == Agent.ActionStage.AttackQuickReady || stage == Agent.ActionStage.AttackRelease) return;
                b.Target = FindTarget(agent);
                if (b.Target == null) return;
            }
            Start(b, now, slot, canisters, player);
        }

        private Agent FindTarget(Agent agent)
        {
            if (agent.Team == null || agent.IsRetreating()) return null;
            var at = agent.Position;
            var look = agent.LookDirection.AsVec2.Normalized();
            _near.Clear();
            Mission.GetNearbyEnemyAgents(at.AsVec2, Reach, agent.Team, _near);
            Agent best = null;
            float nearest = float.MaxValue;
            foreach (var enemy in _near)
            {
                if (!enemy.IsActive() || !enemy.IsHuman) continue;
                var to = enemy.Position - at;
                float distance = to.AsVec2.Length;
                if (distance < 0.5f || distance >= nearest || Math.Abs(to.z) > MaxRise) continue;
                if (Vec2.DotProduct(to.AsVec2.Normalized(), look) < MinDot) continue;
                nearest = distance;
                best = enemy;
            }
            if (best == null) return null;
            // no friend between them, no wall either
            if (FriendInLane(agent, (best.Position - at).AsVec2.Normalized(), nearest + 1f)) return null;
            var eyes = agent.GetEyeGlobalPosition();
            var chest = Chest(best);
            return Mission.Scene.RayCastForClosestEntityOrTerrain(eyes, chest, out float wall) && wall < eyes.Distance(chest) - 0.5f ? null : best;
        }

        private bool FriendInLane(Agent agent, Vec2 lane, float length)
        {
            var at = agent.Position;
            _near.Clear();
            Mission.GetNearbyAllyAgents(at.AsVec2, Reach, agent.Team, _near);
            foreach (var friend in _near)
            {
                if (friend == agent || !friend.IsActive() || friend.RiderAgent == agent) continue;
                var to = (friend.Position - at).AsVec2;
                float along = Vec2.DotProduct(to, lane);
                if (along > 0.3f && along < length && (to - lane * along).Length < LaneWidth) return true;
            }
            return false;
        }

        // ---- a burst ----

        private void Start(Bearer b, float now, EquipmentIndex slot, int canisters, bool player)
        {
            _canister ??= MBObjectManager.Instance.GetObject<ItemObject>(Canister);
            if (_canister == null) return;
            var agent = b.Agent;
            agent.SetWeaponAmountInSlot(slot, (short)(canisters - 1), false);
            b.Left--;
            b.Burning = true;
            b.Until = now + BurstLength;
            b.NextShot = b.NextSound = now;
            b.NextLook = now + DecideInterval;
            bool reload = b.Left <= 0;
            b.Ready = b.Until + (reload ? Reload : BetweenBursts);
            if (reload) b.Left = Magazine;
            b.ReloadTold = !reload;
            Hold(b);
            b.Body = BodySpace.Of(agent);
            var muzzle = MuzzleAt(b);
            b.Stream = GameEntity.CreateEmpty(Mission.Scene);
            var local = MatrixFrame.Identity;
            b.Fire = ParticleSystem.CreateParticleSystemAttachedToEntity(Flame, b.Stream, ref local);
            b.Sparks = ParticleSystem.CreateParticleSystemAttachedToEntity(Sparks, b.Stream, ref local);
            b.Light = Light.CreatePointLight(10f);
            b.Light.Frame = MatrixFrame.Identity;
            b.Light.SetLightFlicker(0.3f, 0.1f);
            Shine(b, now);
            b.Light.SetVisibility(true);
            b.Stream.AddLight(b.Light);
            b.Way = Aim(b, muzzle);
            b.Stream.SetGlobalFrame(new MatrixFrame(Mat3.CreateMat3WithForward(b.Way), muzzle));
            if (_bursts++ == 0)
                ModLog.Info("Kiln's Breath: first burst by " + agent.Character?.StringId + (b.Target != null ? " at " + b.Target.Position.Distance(agent.Position).ToString("0.0") + " m" : "")
                            + ", mouth " + (muzzle.z - agent.Position.z).ToString("0.00") + " m up, scale " + agent.AgentScale.ToString("0.00") + ", " + b.Body);
            if (player)
                Tell(new TextObject("{=dz_kiln_left}Kiln's Breath: {LEFT} canisters left.").SetTextVariable("LEFT", canisters - 1));
        }

        private void Burn(Bearer b, float now, float dt)
        {
            var agent = b.Agent;
            if (now >= b.Until || !InHand(agent)) { Stop(b, true); return; }
            if (!(agent.IsMainAgent && agent.IsPlayerControlled) && now >= b.NextLook)
            {
                b.NextLook = now + DecideInterval;
                // on to the next enemy when this one is down; shut off when a friend steps into the fire
                if (b.Target == null || !b.Target.IsActive()) b.Target = FindTarget(agent);
                if (FriendInLane(agent, b.Way.AsVec2.Normalized(), b.Target != null ? b.Target.Position.Distance(agent.Position) + 1f : Reach)) { Stop(b, true); return; }
            }
            Hold(b);
            var muzzle = MuzzleAt(b);
            // the whole jet turns with its mouth, so it sweeps round to a new aim and does not jump there
            var swung = b.Way + (Aim(b, muzzle) - b.Way) * Math.Min(1f, dt * Swing);
            if (swung.Length > 0.1f) b.Way = swung.NormalizedCopy();
            var aim = b.Way;
            b.Stream?.SetGlobalFrame(new MatrixFrame(Mat3.CreateMat3WithForward(aim), muzzle));
            if (b.Sparks != null && now >= b.Until - BurstLength + SparkTime)
            {
                b.Sparks.SetEnable(false);
                b.Sparks = null;
            }
            Shine(b, now);
            if (now >= b.NextSound && b.Until - now > LightFade)
            {
                b.NextSound = now + SoundEvery;
                int sound = SoundEvent.GetEventIdFromString(Sound);
                if (sound >= 0) Mission.MakeSound(sound, muzzle, false, false, -1, -1);
            }
            if (now < b.NextShot) return;
            b.NextShot = now + ShotInterval;
            var side = Vec3.CrossProduct(aim, Vec3.Up).NormalizedCopy();
            var way = (aim + side * MBRandom.RandomFloatRanged(-Spread, Spread) + Vec3.Up * MBRandom.RandomFloatRanged(-Spread, Spread)).NormalizedCopy();
            var missile = Mission.AddCustomMissile(agent, new MissionWeapon(_canister, null, null, 1), muzzle, way, Mat3.CreateMat3WithForward(way),
                                                   BaseSpeed, Speed, true, null);
            if (missile == null) return;
            missile.Entity?.RemoveAllParticleSystems(); // the stream is the flame, as TOR does
            _missiles.Add((missile, now + MissileLife));
        }

        /// <summary> The burst's light: the blue-white flash, then the fire's orange, fading as the last flames leave. </summary>
        private static void Shine(Bearer b, float now)
        {
            if (b.Light == null) return;
            float since = now - (b.Until - BurstLength);
            float orange = MBMath.ClampFloat((since - FlashLight) / (ToOrange - FlashLight), 0f, 1f);
            float left = MBMath.ClampFloat((b.Until - now) / LightFade, 0f, 1f);
            b.Light.LightColor = BlueWhite * (1f - orange) + Orange * orange;
            b.Light.Intensity = (300f - 180f * orange) * left;
        }

        private void Stop(Bearer b, bool alive)
        {
            b.Burning = false;
            b.Target = null;
            b.Fire?.SetEnable(false);
            b.Fire = null;
            b.Sparks?.SetEnable(false);
            b.Sparks = null;
            b.Light?.SetVisibility(false);
            b.Light = null;
            if (b.Stream != null) _spent.Add((b.Stream, Mission.CurrentTime + 1.5f)); // the last flames burn out first
            b.Stream = null;
            if (alive && b.Posed && b.Agent.GetCurrentAction(1) == _pose) b.Agent.SetActionChannel(1, ActionIndexCache.act_none, true);
            b.Posed = false;
        }

        /// <summary> His left arm out ahead, taken up again when a blow or a step of his own replaced it. </summary>
        private void Hold(Bearer b)
        {
            if (b.Agent.HasMount) return;
            if (!_poseMade)
            {
                _pose = ActionIndexCache.Create(Pose); // here, never in a static field (CLAUDE.md: broke every face screen)
                _poseMade = true;
            }
            if (b.Agent.GetCurrentAction(1) == _pose) return;
            if (b.Agent.SetActionChannel(1, _pose, true)) b.Posed = true;
        }

        private static Vec3 MuzzleAt(Bearer b) => b.Body.At(b.Agent, b.Agent.Monster.OffHandItemSecondaryBoneIndex, Muzzle);

        private static Vec3 Aim(Bearer b, Vec3 muzzle)
        {
            var look = b.Agent.LookDirection;
            if (b.Target == null || !b.Target.IsActive()) return look.NormalizedCopy();
            var to = Chest(b.Target) - muzzle;
            // he may have run past the mouth: never back over his own shoulder
            return to.Length < 0.3f || Vec2.DotProduct(to.AsVec2.Normalized(), look.AsVec2.Normalized()) < 0.3f ? look.NormalizedCopy() : to.NormalizedCopy();
        }

        private static Vec3 Chest(Agent agent) => agent.Position + Vec3.Up * (agent.GetEyeGlobalHeight() * 0.7f);

        // ---- the rest ----

        private void Expire(float now)
        {
            for (int i = _missiles.Count - 1; i >= 0; i--)
            {
                if (now < _missiles[i].Until) continue;
                var missile = _missiles[i].Missile;
                _missiles.RemoveAt(i);
                // by the object, not its number: numbers are given out again
                if (Mission.MissilesList.Any(m => ReferenceEquals(m, missile))) Mission.RemoveMissileAsClient(missile.Index);
            }
            for (int i = _spent.Count - 1; i >= 0; i--)
            {
                if (now < _spent[i].Until) continue;
                _spent[i].Entity.Remove(0);
                _spent.RemoveAt(i);
            }
        }

        private static bool InHand(Agent agent)
        {
            var i = agent.GetOffhandWieldedItemIndex();
            return i != EquipmentIndex.None && agent.Equipment[i].Item?.StringId == Thrower;
        }

        private static int Canisters(Agent agent, out EquipmentIndex slot)
        {
            for (slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumAllWeaponSlots; slot++)
                if (agent.Equipment[slot].Item?.StringId == Canister && agent.Equipment[slot].Amount > 0) return agent.Equipment[slot].Amount;
            slot = EquipmentIndex.None;
            return 0;
        }

        private static void Tell(TextObject text) => InformationManager.DisplayMessage(new InformationMessage(text.ToString(), Color.FromUint(0xFFE0B040)));

        protected override void OnEndMission()
        {
            if (_bursts > 0) ModLog.Info("Kiln's Breath: " + _bursts + " bursts, " + _hits + " hits, " + _damage + " damage");
            foreach (var b in _bearers.Values) b.Fire?.SetEnable(false);
            _bearers.Clear();
            _missiles.Clear();
            _spent.Clear();
        }
    }
}
