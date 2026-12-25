// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The machine's three places are driver, loader and stoker, and the driver's is filled first (Anders 2026-12-23: "remaining crew
    /// should take over the driver spot. driver slot should be prioritized"). When the driver is killed the loader steps over to the
    /// controls, then the stoker; without either, the next engineer of that side within call becomes the driver before anyone else
    /// is called. The loader goes first: he stands beside the controls, and the machine needs its speed more than its reload.
    /// - An AI's machine: its crew are figures with no agents, so the blow that would kill the driver takes a crewman's figure instead and
    ///   the driver lives on, unhurt, as the man who stepped over. The game reads his health again after OnAgentHit and only then lets
    ///   him die (Agent.HandleBlow, v1.3.15). The third such blow kills him.
    /// - The player's machine: the crew are engineers, hidden on the ground under it, and one mounts the hidden horse as the player does.
    /// Whoever only climbs off keeps his machine: nobody takes it from him, and his crew wait aboard. If he is killed on foot his figures go, as they
    /// are no agents and cannot drive, and the next engineer within call takes it. For PlayerFirst seconds after a
    /// driver's death the crew also wait if the player stands beside the machine, as he may want it himself.
    /// </summary>
    internal sealed partial class IronDaemonMissionLogic
    {
        private const float StepOverAfter = 0.5f;    // s after the driver's death
        private const float PlayerFirst = 8f;
        private const float ClimbByFlag = 4f;        // s of asking for the mount with his AI off, then ClimbByAi s as a horse his AI has picked
        private const float ClimbByAi = 3f;
        private const int ClimbTries = 2;

        /// <summary>A blow has just taken the last health of an AI's driver: a crewman of his own takes it for him.</summary>
        private void CrewTakesBlow(Agent driver)
        {
            if (driver == null || !driver.IsHuman || driver.Health >= 1f) return;
            foreach (var h in _hulls.Values)
            {
                if (h.Rider != driver || !h.OwnCrew) continue;
                for (int i = 0; i < Seats; i++)
                {
                    if (!h.Own[i]) continue;
                    h.Own[i] = false;
                    Release(h, i);
                    driver.Health = driver.HealthLimit;
                    ModLog.Info("iron daemon: AI driver killed, the crewman from the " + StandNames[i] + " takes the controls, "
                                + AboardCount(h) + " crew left beside him");
                    return;
                }
                return;
            }
        }

        /// <summary>A driver was killed at the controls, or on foot after he was ordered off: his place is free for the crew.</summary>
        private void DriverRemoved(Agent agent, AgentState state)
        {
            if (state != AgentState.Killed && state != AgentState.Unconscious) return;
            foreach (var h in _hulls.Values)
            {
                if (h.Rider != agent && !((h.OwnCrew && h.First == agent || h.Last == agent) && h.Climber == null && (h.Rider == null || !h.Rider.IsActive()))) continue;
                h.Vacant = true;
                h.Side = agent.Team;
                h.VacantAt = Mission.CurrentTime;
                h.ClimbTries = 0;
                ModLog.Info("iron daemon: driver " + agent.Name + " killed" + (h.Rider == agent ? "" : " on foot") + ", " + AboardCount(h) + " crew aboard");
            }
        }

        /// <summary>Each tick: an engineer aboard, or the first to come, takes a dead driver's place.</summary>
        private void FillDriver(Agent mount, Hull h, Agent rider)
        {
            if (rider != null && rider.IsActive())       // a dead one may still be named for a moment
            {
                if (h.Climber != null) EndClimb(mount, h, h.Climber == rider);
                h.Vacant = false;
                return;
            }
            float now = Mission.CurrentTime;
            if (h.Climber != null) { Climb(mount, h, now); return; }
            if (!h.Vacant || Mission.MissionEnded || now < h.VacantAt + StepOverAfter) return;
            var me = Mission.MainAgent;
            if (me != null && me.Team == h.Side && now < h.VacantAt + PlayerFirst && (_climbHorse == mount || FreeHullNear(me, out _) == mount)) return;
            for (int i = 0; i < Seats; i++)
            {
                var a = h.Crew[i];
                if (a == null || !h.Aboard[i] || !a.IsActive()) continue;
                Release(h, i);
                h.Climber = a;
                h.ClimbFrom = now;
                h.ClimbAsk = 0f;
                h.ClimbByAi = false;
                a.Controller = AgentControllerType.None;     // his AI would wipe the mount request every frame
                Solid(mount, false);                         // as when the player climbs on (OnCollectPlayerEventControlFlags)
                var side = mount.Frame.rotation.s; side.z = 0f; side.Normalize();
                var at = mount.Position - side * MountSide;
                at.z = Mission.Scene.GetGroundHeightAtPosition(at);
                a.TeleportToPosition(at);
                LetRide(a);
                ModLog.Info("iron daemon: " + a.Name + " steps from the " + StandNames[i] + " to the controls; may ride: " + a.CheckSkillForMounting(mount));
                return;
            }
        }

        private void Climb(Agent mount, Hull h, float now)
        {
            var a = h.Climber;
            if (!a.IsActive()) { EndClimb(mount, h, false); return; }
            a.AgentVisuals?.SetVisible(false);
            if (now > h.ClimbFrom + ClimbByFlag + ClimbByAi) { EndClimb(mount, h, false); return; }
            if (now < h.ClimbAsk) return;
            if (now <= h.ClimbFrom + ClimbByFlag)
            {
                h.ClimbAsk = now + 0.25f;
                LetRide(a);
                if ((a.EventControlFlags & Agent.EventControlFlag.Mount) == 0) a.Mount(mount);
                return;
            }
            if (h.ClimbByAi) return;
            h.ClimbByAi = true;
            ModLog.Info("iron daemon: " + a.Name + " not at the controls yet (" + a.GetCurrentActionType(0) + "), asked again through his AI");
            a.Controller = AgentControllerType.AI;
            a.SetSelectedMountIndex(mount.Index);
        }

        private void EndClimb(Agent mount, Hull h, bool done)
        {
            var a = h.Climber;
            h.Climber = null;
            if (_climbHorse != mount) Solid(mount, true);
            if (a != null && a.IsActive())
            {
                a.Controller = AgentControllerType.AI;
                if (!done)
                {
                    a.SetSelectedMountIndex(-1);
                    a.AgentVisuals?.SetVisible(true);
                    SetDown(h, a);
                }
            }
            if (done) { ModLog.Info("iron daemon: " + a.Name + " has the controls"); return; }
            if (++h.ClimbTries < ClimbTries) return;
            h.Vacant = false;
            for (int i = 0; i < Seats; i++) // back into the battle, not hidden under a hull nobody drives
            {
                var left = h.Crew[i];
                if (left == null) continue;
                Release(h, i);
                if (left.IsActive()) SetDown(h, left);
            }
            ModLog.Error("iron daemon: no crewman could take the controls; the machine stands and its crew fight on foot");
        }

        // ---- who may ride ----

        private Agent _lent;    // the player on foot, given the right to mount while a free machine is in reach

        /// <summary>TOR takes the right to ride from every dwarf each time it works out his numbers in a campaign (TORAgentStatCalculateModel), and the game
        /// from every AI who starts on foot. Without it Agent.Mount does nothing, so neither the player nor a crewman could take the controls. Given
        /// here, for our machines alone, to who drives one, who climbs to its controls, and the player beside a free one.</summary>
        private static void LetRide(Agent a)
        {
            if (a == null || !a.IsActive()) return;
            var flags = a.GetAgentFlags();
            if ((flags & AgentFlag.CanRide) == 0) a.SetAgentFlags(flags | AgentFlag.CanRide);
        }

        private void KeepRiding()
        {
            if (_rideFailed) return;
            try
            {
                foreach (var h in _hulls.Values) { LetRide(h.Rider); LetRide(h.Climber); LetRide(h.First); }
                var me = Mission.MainAgent;
                bool beside = me != null && me.IsActive() && me.MountAgent == null && FreeHullNear(me, out _) != null;
                if (_lent != null && (!beside || _lent != me))
                {
                    if (_lent.IsActive() && _lent.MountAgent == null) _lent.SetAgentFlags(_lent.GetAgentFlags() & ~AgentFlag.CanRide);
                    _lent = null;
                }
                if (!beside || (me.GetAgentFlags() & AgentFlag.CanRide) != 0) return;
                LetRide(me);
                _lent = me;
            }
            catch (Exception ex)
            {
                _rideFailed = true;
                ModLog.Error("iron daemon: who may ride: " + ex.Message);
            }
        }

        private bool _rideFailed;

        // ---- an AI's machine and its own crew ----

        /// <summary>The machine an AI driver came with has two crew of its own, figures in his likeness: engineers of the line stand in
        /// other formations and would never be within call. A place they lose is open to engineers, as on the player's machine.</summary>
        private void KeepOwnCrew(Hull h, Agent driver)
        {
            if (driver != null && driver.IsActive() && h.First == null)
            {
                h.First = driver;
                h.OwnCrew = !driver.IsMainAgent && driver.IsAIControlled && driver.Character != Game.Current?.PlayerTroop;
                if (h.OwnCrew) for (int i = 0; i < Seats; i++) { Release(h, i); h.Own[i] = true; }
            }
            if (!h.OwnCrew) return;
            if (driver == null && h.First.IsActive()) driver = h.First;      // ordered off his machine: his crew wait aboard
            if (driver != h.First)
            {
                h.OwnCrew = false;
                for (int i = 0; i < Seats; i++) if (h.Own[i]) { h.Own[i] = false; Release(h, i); }
                return;
            }
            for (int i = 0; i < Seats; i++)
            {
                if (!h.Own[i]) continue;
                h.Aboard[i] = true;
                var frame = FigureFrame(h.Entity.GetGlobalFrame().TransformToParent(Stands[i]), h, SeatTurns[i]);
                if (h.Figures[i] == null && !_figureFailed) h.Figures[i] = MakeFigure(driver, frame, SeatActions[i], SeatProps[i]);
                MoveFigure(h.Figures[i], frame);
            }
        }
    }

    /// <summary>
    /// Which AI may look for a free machine as a lost horse is looked for (HumanAIComponent, 80 m about): only a machine's own driver. Else any
    /// knight whose horse was killed would drive off with one before its crew get to the controls. The player asks elsewhere (Agent.OnUse).
    /// </summary>
    [PatchAtGameStart]
    [HarmonyLib.HarmonyPatch]
    internal static class MachineRiders
    {
        private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var model in new[] { typeof(TOR_Core.Models.TORAgentStatCalculateModel), typeof(CustomBattleAgentStatCalculateModel) })
                yield return HarmonyLib.AccessTools.DeclaredMethod(model, "CanAgentRideMount");
        }

        private static void Postfix(Agent __0, Agent __1, ref bool __result)
        {
            if (!IronDaemonMissionLogic.IsMachineItem(__1?.SpawnEquipment?[EquipmentIndex.Horse].Item)) return;
            __result = __1.RiderAgent == null && IronDaemonMissionLogic.IsMachineTroop(__0?.Character);
        }
    }

    /// <summary>A driver never bears his formation's standard: he is hidden, and the standard with him.</summary>
    [PatchAtGameStart]
    [HarmonyLib.HarmonyPatch]
    internal static class DriversBearNoStandard
    {
        private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var model in new[] { typeof(TOR_Core.Models.TORBattleBannerBearersModel), typeof(CustomBattleBannerBearersModel) })
                yield return HarmonyLib.AccessTools.DeclaredMethod(model, "CanAgentBecomeBannerBearer");
        }

        private static void Postfix(Agent __0, ref bool __result)
        {
            if (__result && IronDaemonMissionLogic.IsMachineTroop(__0?.Character)) __result = false;
        }
    }

    /// <summary>Nor as a reinforcement, when the game gives a lost standard to the next man to arrive and asks nobody: he comes without it, the man after him gets it.</summary>
    [HarmonyLib.HarmonyPatch(typeof(BannerBearerLogic), nameof(BannerBearerLogic.SpawnBannerBearer))]
    internal static class DriversArriveWithoutStandard
    {
        private static bool Prefix(BannerBearerLogic __instance, ref Agent __result, IAgentOriginBase troopOrigin, bool isPlayerSide, Formation formation, bool spawnWithHorse, bool isReinforcement,
            int formationTroopCount, int formationTroopIndex, bool isAlarmed, bool wieldInitialWeapons, bool forceDismounted, Vec3? initialPosition, Vec2? initialDirection,
            string specialActionSetSuffix, bool useTroopClassForSpawn)
        {
            if (!IronDaemonMissionLogic.IsMachineTroop(troopOrigin?.Troop)) return true;
            __result = __instance.Mission.SpawnTroop(troopOrigin, isPlayerSide, true, spawnWithHorse, isReinforcement, formationTroopCount, formationTroopIndex, isAlarmed, wieldInitialWeapons,
                forceDismounted, initialPosition, initialDirection, specialActionSetSuffix, null, formation.FormationIndex, useTroopClassForSpawn);
            return false;
        }
    }
}
