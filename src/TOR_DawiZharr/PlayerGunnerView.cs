// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews.SiegeWeapon;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Lets the player aim and fire a gun he mans in a field battle (Anders 2026-12-10: "attempted to use & fire
    /// dreadquake ... unable to fire"). The aiming camera and fire key come from the game's
    /// RangedSiegeWeaponViewController, which gives any RangedSiegeWeapon (TOR's ArtilleryRangedSiegeWeapon is one) a
    /// RangedSiegeWeaponView when the player uses it. The game adds that controller only to siege missions, and TOR adds
    /// it nowhere, so in field battles a manned gun took no input. This adds it to any mission that lacks it, once the
    /// mission screen is up.
    /// </summary>
    internal sealed class PlayerGunnerViewMissionLogic : MissionLogic
    {
        private bool _done;

        public override void OnMissionTick(float dt)
        {
            if (_done)
                return;
            if (!(ScreenManager.TopScreen is MissionScreen screen) || screen.Mission != Mission)
                return;
            _done = true;
            if (Mission.GetMissionBehavior<RangedSiegeWeaponViewController>() != null)
            {
                ModLog.Info("player gunner: this battle already has the siege weapon controls");
                return;
            }
            screen.AddMissionView(new RangedSiegeWeaponViewController());
            ModLog.Info("player gunner: siege weapon controls added to this battle");
        }

        /// <summary>The tick patch's per-battle records go with the battle, so it is not kept in memory (review 2026-12-12).</summary>
        protected override void OnEndMission() => PlayerGunnerTickPatch.Forget();
    }

    /// <summary>
    /// TOR's gun runs the game's own gun tick (aiming from input, firing on the attack key, the shot's states) only
    /// while its AI has a target: ArtilleryRangedSiegeWeapon.OnTick calls base.OnTick only if Target != null. A gun
    /// the player mans has none, so it never turned or fired for him (Anders 2026-12-11: "player still cannot aim
    /// nor fire the dreadquake"). When the main agent is its pilot and it has no target, this runs that tick.
    /// Applied at game start: patching runs TOR's static constructor, which builds animation handles
    /// (ActionIndexCache.Create) that must not be made while modules load.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyLib.HarmonyPatch(typeof(TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon), "OnTick")]
    internal static class PlayerGunnerTickPatch
    {
        private static bool _logged;
        private static readonly System.Collections.Generic.HashSet<TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon> _reported = new();

        /// <summary>
        /// The crew's AI picks a target and TOR keeps it after the player takes the gun (FieldSiegeWeaponAI only acts
        /// for an AI pilot and never clears it), so the postfix below never ran in any game (Anders 2026-12-12: "player
        /// can use deathshrieker but cannot fire nor aim it"). Drop it while the player mans the gun; the crew's AI
        /// picks a new one when an AI gunner takes over. Also reports once per gun what the game's aiming needs.
        /// </summary>
        private static void Prefix(TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon __instance)
        {
            try
            {
                var pilot = __instance.PilotAgent;
                if (pilot == null || !pilot.IsMainAgent) return;
                if (_mission != Mission.Current)
                {
                    // a new battle: forget the last one's guns, so they are not kept alive, and log afresh
                    _mission = Mission.Current;
                    _reported.Clear();
                    _manned.Clear();
                    _lastState.Clear();
                    _stateLines = 0;
                }
                bool hadTarget = __instance.Target != null;
                if (hadTarget) __instance.ClearTarget();
                ReportState(__instance);
                if (!_reported.Add(__instance)) return;
                var view = __instance.GetComponent<TaleWorlds.MountAndBlade.View.MissionViews.SiegeWeapon.RangedSiegeWeaponView>();
                ModLog.Info("player gunner: the player mans the " + __instance.DisplayName + "; crew's target "
                            + (hadTarget ? "dropped" : "none") + ", aiming view " + (view != null ? "attached" : "MISSING")
                            + ", controls " + (Mission.Current?.GetMissionBehavior<RangedSiegeWeaponViewController>() != null ? "present" : "MISSING")
                            + ", state " + __instance.State + ", camera holder " + (__instance.CameraHolder != null ? "yes" : "none"));
            }
            catch (Exception e)
            {
                ModLog.Error("player gunner: prefix: " + e.Message);
            }
        }

        private static void Postfix(TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon __instance, float dt)
        {
            try
            {
                var pilot = __instance.PilotAgent;
                bool playerPilot = pilot != null && pilot.IsMainAgent;
                if (!playerPilot)
                {
                    if (_manned.Contains(__instance)) GiveCameraBack(__instance, dt);
                    return;
                }
                if (__instance.Target != null) return;
                _manned.Add(__instance);
                GameGunTick(__instance, dt);
                if (_logged) return;
                _logged = true;
                ModLog.Info("player gunner: the player mans the " + __instance.DisplayName + "; the gun takes his aim and fire");
            }
            catch (Exception e)
            {
                ModLog.Error("player gunner: tick: " + e.Message);
            }
        }

        /// <summary>Guns the player has manned this battle whose aiming camera may still be on.</summary>
        private static readonly System.Collections.Generic.HashSet<RangedSiegeWeapon> _manned = new();

        /// <summary>
        /// The game hands the camera back to the player in the gun's view tick (RangedSiegeWeaponView.HandleUserInput:
        /// in weapon camera mode and the pilot no longer the main agent: ResetCamera). That tick runs inside the gun's
        /// own tick, which TOR runs only while its AI has a target, so after the player left the gun the camera stayed
        /// on it (Anders 2026-12-14: "the camera does not return to the player character when I leave the mortar").
        /// Run the view's input once more each tick until it has let the camera go.
        /// </summary>
        private static void GiveCameraBack(RangedSiegeWeapon gun, float dt)
        {
            var view = gun.GetComponent<TaleWorlds.MountAndBlade.View.MissionViews.SiegeWeapon.RangedSiegeWeaponView>();
            if (view == null) { _manned.Remove(gun); return; }
            var tr = HarmonyLib.Traverse.Create(view);
            if (tr.Field("_isInWeaponCameraMode").GetValue<bool>())
                tr.Method("HandleUserInput", new[] { typeof(float) }).GetValue(dt);
            if (tr.Field("_isInWeaponCameraMode").GetValue<bool>()) return;
            _manned.Remove(gun);
            ModLog.Info("player gunner: the player left the " + gun.GetType().Name + "; camera back on him");
        }

        private static readonly System.Collections.Generic.Dictionary<RangedSiegeWeapon, RangedSiegeWeapon.WeaponState> _lastState = new();
        private static int _stateLines;
        private static Mission _mission;

        internal static void Forget()
        {
            _mission = null;
            _reported.Clear();
            _manned.Clear();
            _lastState.Clear();
            _stateLines = 0;
        }

        /// <summary>
        /// While the player mans a gun, logs each change of its state and who is at the loading point (2026-12-12 test:
        /// "unable to fire the deathshrieker"; he took it just after it fired, state WaitingAfterShooting, and a gun
        /// fires only when loaded and Idle, loaded by the crew's loader).
        /// </summary>
        private static void ReportState(RangedSiegeWeapon w)
        {
            if (_lastState.TryGetValue(w, out var last) && last == w.State) return;
            _lastState[w] = w.State;
            if (_stateLines++ >= 16) return;
            var tr = HarmonyLib.Traverse.Create(w);
            var load = tr.Property("LoadAmmoStandingPoint").GetValue<StandingPoint>() ?? tr.Field("LoadAmmoStandingPoint").GetValue<StandingPoint>();
            var reloader = tr.Property("ReloaderAgent").GetValue<Agent>() ?? tr.Field("ReloaderAgent").GetValue<Agent>();
            ModLog.Info("player gunner: " + w.GetType().Name + " state " + w.State + "; loading point "
                        + (load == null ? "none" : load.HasUser ? "used by " + load.UserAgent.Name : load.HasAIMovingTo ? "a loader on his way" : "empty")
                        + "; reloader " + (reloader?.Name?.ToString() ?? "none"));
        }

        /// <summary>The game's RangedSiegeWeapon.OnTick itself, not TOR's override of it.</summary>
        [HarmonyLib.HarmonyReversePatch]
        [HarmonyLib.HarmonyPatch(typeof(RangedSiegeWeapon), "OnTick")]
        private static void GameGunTick(RangedSiegeWeapon instance, float dt)
        {
            throw new System.NotImplementedException("Harmony replaces this body");
        }
    }
}
