// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Linq;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.Artillery;

namespace TOR_DawiZharr
{
    /// <summary>
    /// An aiming guide for the player manning one of our guns (Anders 2026-12-16: "a translucent circle of the impact
    /// area"): TOR's area-spell ground ring (circular_targeting_rune, as TargetedAOECrosshair uses it) lies where the
    /// shot would land if fired now, sized to the loaded shell's blast (Artillery.cs Shells). The landing point is
    /// found by flying the shot in steps from the gun's muzzle with its speed and direction, gravity and the item's air
    /// friction (ItemObject.GetAirFrictionConstant; drag against the square of the speed) until it meets the ground.
    /// Each shot the player fires logs once per battle how far the blast landed from the ring, to check the model
    /// ("aim guide: ... landed N m from the ring"). Shown only while the player is the gunner of the Dreadquake, the
    /// Deathshrieker or the Magma Cannon, and only to him.
    /// </summary>
    internal sealed class AimGuideMissionLogic : MissionLogic
    {
        private const string RingPrefab = "circular_targeting_rune";
        private const float Gravity = 9.806f;
        private const float Step = 0.02f;      // seconds per flight step
        private const float MaxFlight = 30f;   // seconds; a shot still flying after this shows no ring

        internal static readonly Func<RangedSiegeWeapon, float> Speed =
            AccessTools.MethodDelegate<Func<RangedSiegeWeapon, float>>(AccessTools.PropertyGetter(typeof(RangedSiegeWeapon), "ShootingSpeed"));
        private static readonly Func<RangedSiegeWeapon, Vec3> Direction =
            AccessTools.MethodDelegate<Func<RangedSiegeWeapon, Vec3>>(AccessTools.PropertyGetter(typeof(RangedSiegeWeapon), "ShootingDirection"));
        // where the shot starts: the projectile's own entity, some way behind the game's "leaving position" (1.8 paces in the Deathshrieker)
        internal static readonly Func<RangedSiegeWeapon, Vec3> Muzzle = gun => gun.ProjectileEntityCurrentGlobalPosition;

        private static readonly Func<RangedSiegeWeapon, ItemObject> Loaded =
            AccessTools.MethodDelegate<Func<RangedSiegeWeapon, ItemObject>>(AccessTools.PropertyGetter(typeof(RangedSiegeWeapon), "LoadedMissileItem"));
        private static readonly AccessTools.FieldRef<RangedSiegeWeapon, ItemObject> Original =
            AccessTools.FieldRefAccess<RangedSiegeWeapon, ItemObject>("OriginalMissileItem");

        internal static ItemObject ShotOf(RangedSiegeWeapon gun) => Loaded(gun) ?? Original(gun);

        private static AimGuideMissionLogic _current;

        private GameEntity _ring;
        private float _ringRadius = -1f;
        private ArtilleryRangedSiegeWeapon _gun;
        private Vec3 _predicted, _firedAt;
        private bool _hasPrediction, _awaitingImpact, _loggedError, _loggedShown, _loggedImpact;
        private RangedSiegeWeapon.WeaponState _lastState;

        public override void AfterStart() => _current = this;

        public override void OnMissionTick(float dt)
        {
            try
            {
                var gun = PlayerGun();
                if (gun != _gun) { _gun = gun; _lastState = gun?.State ?? default; }
                if (gun == null) { Show(false); return; }
                if (gun.State != _lastState)
                {
                    // the shot leaves as the gun goes from Shooting to WaitingAfterShooting
                    if (gun.State == RangedSiegeWeapon.WeaponState.WaitingAfterShooting && _hasPrediction)
                    {
                        _firedAt = _predicted;
                        _awaitingImpact = true;
                    }
                    _lastState = gun.State;
                }
                _hasPrediction = Predict(gun, out _predicted);
                if (!_hasPrediction) { Show(false); return; }
                Place(_predicted, RadiusFor(gun));
                Show(true);
                if (!_loggedShown) { _loggedShown = true; ModLog.Info("aim guide: shown on the " + gun.DisplayName); }
            }
            catch (Exception e)
            {
                if (!_loggedError) { _loggedError = true; ModLog.Error("aim guide: " + e.Message); }
                Show(false);
            }
        }

        /// <summary>A shell of the player's landed at this point (Artillery.cs, DawiZharrShellMissionLogic).</summary>
        internal static void ReportImpact(Agent shooter, Vec3 position)
        {
            var me = _current;
            if (me == null || !me._awaitingImpact || shooter == null || !shooter.IsMainAgent) return;
            me._awaitingImpact = false;
            if (me._loggedImpact) return;
            me._loggedImpact = true;
            ModLog.Info($"aim guide: the first shot landed {position.AsVec2.Distance(me._firedAt.AsVec2):0.0} m from the ring");
        }

        private ArtilleryRangedSiegeWeapon PlayerGun()
        {
            var main = Agent.Main;
            if (main == null || !main.IsActive()) return null;
            if (!(main.CurrentlyUsedGameObject is StandingPoint sp)) return null;
            var gun = Mission.MissionObjects.OfType<ArtilleryRangedSiegeWeapon>().FirstOrDefault(g => g.PilotStandingPoint == sp);
            return OurGuns.Of(gun) == null ? null : gun;
        }

        private bool Predict(RangedSiegeWeapon gun, out Vec3 landing)
        {
            landing = default;
            var item = ShotOf(gun);
            float friction = 0f;
            var weapon = item?.PrimaryWeapon;
            if (weapon != null) friction = ItemObject.GetAirFrictionConstant(weapon.WeaponClass, weapon.WeaponFlags);
            var pos = Muzzle(gun);
            var vel = Direction(gun).NormalizedCopy() * Speed(gun);
            var scene = Mission.Scene;
            for (float t = 0f; t < MaxFlight; t += Step)
            {
                var next = pos + vel * Step;
                vel += (new Vec3(0f, 0f, -Gravity) - vel * (vel.Length * friction)) * Step;
                float ground = scene.GetGroundHeightAtPosition(next);
                if (next.z <= ground && vel.z < 0f)
                {
                    float above = pos.z - scene.GetGroundHeightAtPosition(pos);
                    float below = ground - next.z;
                    float f = above + below > 0.0001f ? above / (above + below) : 1f;
                    landing = pos + (next - pos) * f;
                    landing.z = scene.GetGroundHeightAtPosition(landing);
                    return true;
                }
                pos = next;
            }
            return false;
        }

        private static float RadiusFor(RangedSiegeWeapon gun)
        {
            var id = ShotOf(gun)?.StringId;
            return DawiZharrShellMissionLogic.RadiusOf(id) ?? 5f;
        }

        private void Place(Vec3 at, float radius)
        {
            if (_ring == null)
            {
                _ring = GameEntity.Instantiate(Mission.Scene, RingPrefab, false);
                if (_ring == null) throw new InvalidOperationException("prefab " + RingPrefab + " not found");
                _ring.EntityFlags |= EntityFlags.NotAffectedBySeason;
            }
            var frame = MatrixFrame.Identity;
            frame.origin = at;
            frame.rotation.ApplyScaleLocal(new Vec3(radius * 2f, radius * 2f, 1f));
            _ring.SetGlobalFrame(frame);
            _ringRadius = radius;
        }

        private void Show(bool on)
        {
            if (_ring != null && _ring.IsVisibleIncludeParents() != on) _ring.SetVisibilityExcludeParents(on);
        }

        protected override void OnEndMission()
        {
            if (_ring != null) _ring.Remove(0);
            _ring = null;
            if (_current == this) _current = null;
        }
    }
}
