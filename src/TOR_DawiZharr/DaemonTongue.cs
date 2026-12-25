// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Daemon's Tongue (Anders 2026-12-23: "create a flamethrower version of the iron daemon (daemon's tongue)"): the Iron
    /// Daemon with two flame guns for its steam cannons. Everything but the guns is the Iron Daemon's own code (IronDaemon.cs): hull, crew, driver, camera, aim, reload.
    /// Its guns work as a larger version of the Irondrakes' drakegun (Anders 2026-12-24; TOR's FirearmsMissionLogic): one pull of the attack key is one
    /// burst from both, three bursts to a load, then the reload; a burst is a fire missile every 0.1 s, which goes through whom it hits, under a stream
    /// of TOR's drakegun flame. Larger (Anders, same day: "should fire longer, farther, and deal more damage than a
    /// drakegun"): 3 s for 1.2 s, two mouths, about 30 m, each flame 3.4 times as hard at the mouth (speed over base speed, squared: 2.2 to 1.2), three streams side by side from each mouth, every
    /// second missile with a flame of its own (TOR's stream ends sooner), and whom it touches burns on.
    /// </summary>
    internal sealed partial class IronDaemonMissionLogic
    {
        private const string TongueHullMesh = "dz_daemons_tongue_hull", TongueGunsMesh = "dz_daemons_tongue_guns";
        // the guns' mouths are where the cannons' are (Muzzles); under each a pilot flame (build_daemon_tongue_v3.py)
        private static readonly Vec3[] Pilots = { new Vec3(-0.42f, 2.114f, 2.15f), new Vec3(0.42f, 2.114f, 2.15f) };
        private const string PilotFlame = "psys_torch_fire";            // Native's torch

        private const float BurstSeconds = 3f, FlameEvery = 0.1f, StreamTail = 0.5f;
        private const int TongueBursts = 3;                             // to a load, as the drakegun
        private const float BurstGap = 0.5f;                            // from the end of one to the next
        private const float TongueReload = 20f;                         // s, with a loader: three bursts and a reload take 30 s
        private const float FlameBase = 18.2f, FlameSpeed = 40f;        // Kiln's Breath's ratio, so a missile does the same damage
        private const float HellboundFlameBase = 16.6f;                 // a fifth more damage, as the Hellbound shot: it goes by speed over base speed, squared
        private const float FlameLife = 0.85f;                          // s: about 30 m
        private const float FlameSpread = 0.06f;                        // radians
        private const float StreamScale = 1.5f;
        private const int StreamsAGun = 3;                              // side by side: the flame effect may not grow with StreamScale
        private const float StreamFan = 0.07f;                          // radians between them
        private const string MouthSparks = "psys_game_sparkle_b";       // Kiln's Breath's: white sparks as a burst starts
        private const float SparkSeconds = 0.35f;
        private const float BurnSeconds = 5f;                           // as the Magma Shot's
        private const string BurnStatus = "dz_deathshrieker_burn";
        private const float TonguePitchMin = -0.35f;                    // the mouths are 2.3 m up: down to what stands 4 m off
        private const float TongueReach = 22f, FlameReach = 30f, TongueNear = 3f, LaneHalf = 1.6f;
        private const float LookEvery = 0.25f;
        private const float TongueCone = 0.976f;                        // cosine of 12.6 degrees: the guns turn 11.5 (AimYawMax)
        private const float AiPitchMax = 0.3f;                          // an AI driver's guns, up a slope; both machines
        private const float FlameXpShare = 0.1f;                        // of a hit's experience: one burst is 60 missiles
        private const float SoundEvery = 1.1f;                          // the drakegun's roar is 1.2 s long
        private static readonly Vec3 FlashColour = new Vec3(0.6f, 0.85f, 1f), FireColour = new Vec3(1f, 0.45f, 0.1f);

        private sealed class Flames
        {
            internal float Start, Until, NextShot, NextLook, NextSound;
            internal int Shots;
            internal readonly GameEntity[] Streams = new GameEntity[2 * StreamsAGun];   // the left gun's, then the right's
            internal readonly ParticleSystem[] Fires = new ParticleSystem[2 * StreamsAGun];
            internal readonly ParticleSystem[] Sparks = new ParticleSystem[2];
            internal readonly Light[] Lights = new Light[2];
        }

        private static ItemObject _fuel;
        private readonly List<(Mission.Missile Missile, float Until)> _flames = new List<(Mission.Missile, float)>();
        private readonly List<(GameEntity Entity, float Until)> _embers = new List<(GameEntity, float)>();
        private readonly Dictionary<Agent, float> _alight = new Dictionary<Agent, float>();
        private readonly MBList<Agent> _tongueNear = new MBList<Agent>();
        private int _tongueBursts, _tongueHits, _tongueDamage;

        private static ItemObject TongueFuel() => _fuel ??= MBObjectManager.Instance.GetObject<ItemObject>(FlamethrowerMissionLogic.Canister);

        /// <summary>The two flame guns on the hull, which is the Iron Daemon's without its cannons.</summary>
        private static void AddTongueGuns(Hull h)
        {
            var guns = MetaMesh.GetCopy(TongueGunsMesh, false, true);
            if (guns == null) return;
            h.Entity.AddMultiMesh(guns, true);
            foreach (var at in Pilots)
            {
                var frame = new MatrixFrame(Mat3.Identity, at);
                ParticleSystem.CreateParticleSystemAttachedToEntity(PilotFlame, h.Entity, ref frame);
            }
        }

        // ---- when an AI driver fires ----

        /// <summary>The nearest enemy ahead within TongueReach, the guns laid on him; no friend may stand anywhere the fire
        /// reaches.</summary>
        private bool TongueSeesTarget(Agent rider, Hull h)
        {
            var from = h.Entity.GetGlobalFrame().TransformToParent((Muzzles[0] + Muzzles[1]) * 0.5f);
            Agent best = null;
            float nearest = TongueReach;
            _tongueNear.Clear();
            Mission.GetNearbyAgents(from.AsVec2, FlameReach, _tongueNear);
            foreach (var a in _tongueNear)
            {
                if (!a.IsActive() || !a.IsEnemyOf(rider)) continue;
                var to = a.Position.AsVec2 - from.AsVec2;
                float d = to.Length;
                if (d < TongueNear || d >= nearest || Vec2.DotProduct(to / d, h.Heading) < TongueCone) continue;
                nearest = d;
                best = a;
            }
            if (best == null) return false;
            var way = (best.Position.AsVec2 - from.AsVec2).Normalized();
            foreach (var a in _tongueNear)
            {
                if (!Spared(a, rider)) continue;
                var to = a.Position.AsVec2 - from.AsVec2;
                float along = Vec2.DotProduct(to, way);
                if (along > 0f && along < FlameReach && (to - way * along).Length < LaneHalf) return false;
            }
            float yaw = (float)Math.Atan2(h.Heading.x * way.y - h.Heading.y * way.x, Vec2.DotProduct(h.Heading, way));
            h.AimYaw = Math.Max(-AimYawMax, Math.Min(AimYawMax, yaw));
            float flight = nearest / (FlameSpeed * 0.85f);
            float rise = best.Position.z + best.GetEyeGlobalHeight() * 0.7f - from.z + 0.5f * Gravity * flight * flight;
            float pitch = (float)Math.Atan2(rise, nearest);
            if (pitch > AiPitchMax) return false;
            h.AimPitch = Math.Max(TonguePitchMin, pitch);
            return true;
        }

        // ---- a burst ----

        private void Ignite(Agent rider, Hull h)
        {
            float now = Mission.CurrentTime;
            h.Loaded--;
            h.Reloading = h.Loaded <= 0;
            h.Ready = now + BurstSeconds + (h.Reloading ? Reload(h) : BurstGap);
            if (TongueFuel() == null) { ModLog.Error("daemon's tongue: no item " + FlamethrowerMissionLogic.Canister); return; }
            var b = h.Burst = new Flames { Start = now, Until = now + BurstSeconds, NextShot = now, NextLook = now + LookEvery, NextSound = now };
            for (int s = 0; s < b.Streams.Length; s++)
            {
                var local = MatrixFrame.Identity;
                b.Streams[s] = GameEntity.CreateEmpty(Mission.Scene, false, false, false);
                b.Fires[s] = ParticleSystem.CreateParticleSystemAttachedToEntity("drakegun_fire", b.Streams[s], ref local);
                b.Streams[s].SetGlobalFrame(StreamFrame(h, s));
            }
            for (int i = 0; i < 2; i++)
            {
                var local = MatrixFrame.Identity;
                var middle = b.Streams[i * StreamsAGun + StreamsAGun / 2];
                b.Sparks[i] = ParticleSystem.CreateParticleSystemAttachedToEntity(MouthSparks, middle, ref local);
                var light = b.Lights[i] = Light.CreatePointLight(14f);
                light.Frame = MatrixFrame.Identity;
                light.SetLightFlicker(0.3f, 0.1f);
                light.SetVisibility(true);
                middle.AddLight(light);
            }
            if (_tongueBursts++ < 3)
                ModLog.Info("daemon's tongue: " + (rider.IsMainAgent ? "player" : "AI") + " burst, " + h.Loaded + " left in the load, a reload takes " + Reload(h).ToString("0") + " s"
                            + (h.Aboard[LoaderSeat] ? "" : " (no loader)") + ", pitch " + h.AimPitch.ToString("0.00"));
        }

        private MatrixFrame StreamFrame(Hull h, int stream)
        {
            var way = AimDirection(h);
            var side = Vec3.CrossProduct(way, Vec3.Up).NormalizedCopy();
            way = (way + side * (StreamFan * (stream % StreamsAGun - StreamsAGun / 2))).NormalizedCopy();
            var rot = Mat3.CreateMat3WithForward(way);
            var frame = new MatrixFrame(rot, h.Entity.GetGlobalFrame().TransformToParent(Muzzles[stream / StreamsAGun]) + way * 0.05f);
            frame.rotation.ApplyScaleLocal(StreamScale);
            return frame;
        }

        private void Burn(Agent rider, Hull h)
        {
            var b = h.Burst;
            float now = Mission.CurrentTime;
            if (now >= b.Until || rider == null || !rider.IsActive()) { Quench(h); return; }
            if (rider.IsAIControlled && now >= b.NextLook)
            {
                b.NextLook = now + LookEvery;
                if (!TongueSeesTarget(rider, h) && FriendAhead(rider, h)) { Quench(h); return; }
            }
            var way = AimDirection(h);
            float left = b.Until - now, orange = MBMath.ClampFloat((now - b.Start - 0.15f) / 0.3f, 0f, 1f);
            for (int s = 0; s < b.Streams.Length; s++)
            {
                b.Streams[s].SetGlobalFrame(StreamFrame(h, s));
                if (left <= StreamTail && b.Fires[s] != null) { b.Fires[s].SetEnable(false); b.Fires[s] = null; }
            }
            for (int i = 0; i < 2; i++)
            {
                if (now - b.Start >= SparkSeconds && b.Sparks[i] != null) { b.Sparks[i].SetEnable(false); b.Sparks[i] = null; }
                b.Lights[i].LightColor = FlashColour * (1f - orange) + FireColour * orange;
                b.Lights[i].Intensity = (400f - 220f * orange) * MBMath.ClampFloat(left / StreamTail, 0f, 1f);
            }
            if (now >= b.NextSound && left > StreamTail)
            {
                b.NextSound = now + SoundEvery;
                int sound = SoundEvent.GetEventIdFromString("drakefire");
                if (sound >= 0) Mission.MakeSound(sound, b.Streams[0].GetGlobalFrame().origin, false, false, -1, -1);
            }
            if (now < b.NextShot) return;
            b.NextShot = now + FlameEvery;
            var side = Vec3.CrossProduct(way, Vec3.Up).NormalizedCopy();
            var hull = h.Entity.GetGlobalFrame();
            for (int i = 0; i < 2; i++)
            {
                var dir = (way + side * Rand(FlameSpread) + Vec3.Up * Rand(FlameSpread * 0.7f)).NormalizedCopy();
                var at = hull.TransformToParent(Muzzles[i]) + way * 0.3f;
                var missile = Mission.AddCustomMissile(rider, new MissionWeapon(_fuel, null, null, 1), at, dir, Mat3.CreateMat3WithForward(dir), h.Hellbound ? HellboundFlameBase : FlameBase, FlameSpeed, true, null);
                if (missile == null) continue;
                if (b.Shots++ / 2 % 2 != 0) missile.Entity?.RemoveAllParticleSystems();
                _flames.Add((missile, now + FlameLife));
            }
        }

        private bool FriendAhead(Agent rider, Hull h)
        {
            var from = h.Entity.GetGlobalFrame().origin.AsVec2;
            var way = AimDirection(h).AsVec2.Normalized();
            _tongueNear.Clear();
            Mission.GetNearbyAgents(from, FlameReach, _tongueNear);
            foreach (var a in _tongueNear)
            {
                if (!Spared(a, rider)) continue;
                var to = a.Position.AsVec2 - from;
                float along = Vec2.DotProduct(to, way);
                if (along > 2f && (to - way * along).Length < LaneHalf) return true;
            }
            return false;
        }

        private void Quench(Hull h)
        {
            var b = h.Burst;
            if (b == null) return;
            h.Burst = null;
            for (int i = 0; i < 2; i++)
            {
                b.Sparks[i]?.SetEnable(false);
                b.Lights[i]?.SetVisibility(false);
            }
            for (int s = 0; s < b.Streams.Length; s++)
            {
                b.Fires[s]?.SetEnable(false);
                if (b.Streams[s] != null) _embers.Add((b.Streams[s], Mission.CurrentTime + 1.5f)); // the last flames burn out first
            }
        }

        private void ExpireFlames()
        {
            if (_flames.Count == 0 && _embers.Count == 0) return;
            float now = Mission.CurrentTime;
            for (int i = _flames.Count - 1; i >= 0; i--)
            {
                if (now < _flames[i].Until) continue;
                var missile = _flames[i].Missile;
                _flames.RemoveAt(i);
                // by the object, not its number: numbers are given out again
                if (Mission.MissilesList.Any(m => ReferenceEquals(m, missile))) Mission.RemoveMissileAsClient(missile.Index);
            }
            for (int i = _embers.Count - 1; i >= 0; i--)
            {
                if (now < _embers[i].Until) continue;
                _embers[i].Entity.Remove(0);
                _embers.RemoveAt(i);
            }
        }

        // ---- hits ----

        /// <summary>Whoever the fire touches burns on; lit again only once a second, as many missiles strike together.</summary>
        private void FlameHit(Agent victim, Agent rider, in Blow blow)
        {
            _tongueHits++;
            _tongueDamage += blow.InflictedDamage;
            float now = Mission.CurrentTime;
            if (!victim.IsActive() || (_alight.TryGetValue(victim, out float until) && now < until)) return;
            _alight[victim] = now + 1f;
            victim.ApplyStatusEffect(BurnStatus, rider, BurnSeconds);
        }

        private void LogTongue()
        {
            if (_tongueBursts > 0) ModLog.Info("daemon's tongue: " + _tongueBursts + " bursts, " + _tongueHits + " hits, " + _tongueDamage + " damage");
            _flames.Clear();
            _embers.Clear();
            _alight.Clear();
        }

        /// <summary>For IronDaemonHitXp: this weapon is the fuel and this character drives a Daemon's Tongue, so it is not Kiln's
        /// Breath.</summary>
        internal static bool IsTongueHit(WeaponComponentData weapon, object[] args)
        {
            if (_fuel == null || weapon != _fuel.PrimaryWeapon) return false;
            var logic = Mission.Current?.GetMissionBehavior<IronDaemonMissionLogic>();
            // the first character in the call is the one who struck
            var striker = args?.OfType<BasicCharacterObject>().FirstOrDefault();
            return logic != null && striker != null && logic._hulls.Values.Any(h => h.Tongue && h.Rider?.Character == striker);
        }
    }
}
