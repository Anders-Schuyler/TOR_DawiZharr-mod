// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.AI.ArtilleryAI;
using TOR_Core.BattleMechanics.AI.CommonAIFunctions;
using TOR_Core.BattleMechanics.Artillery;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Enemy guns aim at steam engines (design review 4.3, "An army on foot has no answer today"; Anders 2026-12-27: "your recommendation", which was
    /// this half now and the engines' ammunition after he has fought with them).
    /// TOR's gunner (FieldSiegeWeaponAI, read at the commit behind v1.3.15) values each enemy formation by four things multiplied together: its
    /// distance, its strength, its number of men up to 70, and how near it is to the gun's own side. Two or three engines are a formation of two or
    /// three, so they came last however much harm they did, and the shot went at a man picked at random from the formation chosen.
    /// Now a formation with an engine in it is worth at least MachineValue (TOR's values run from 0 to 1, so it comes first), and the gunner is
    /// given the man at that engine's controls as his mark. An engine is known by the mount, not by the man: its driver may be the player or an
    /// engineer, and a driver on foot after his engine is gone is one dwarf like any other.
    /// Left to TOR's own judgement (review 2026-12-27: TOR checks neither, and would have fired every shot at the edge of the gun's turn, or into
    /// its own regiment round the engine):
    /// - an engine this gun cannot be laid on: too far round to the side or behind it, too near or too far for its barrel;
    /// - an engine with men of the gun's own side within Splash of it, unless men of the engine's side there outnumber them.
    /// TOR still looks along the barrel for friends, and our own gunners' refusal of a shot that would land among friends (HoldFire.cs)
    /// still holds: a formation that rule has set aside (-1) stays set aside.
    /// It holds for every side's guns, ours against an enemy Dawi Zharr's engines too. Cannonballs, shells and rockets do an engine their whole
    /// damage (MachineDamage.cs).
    /// </summary>
    [PatchAtGameStart]   // patching runs static constructors of TOR's gun classes (CLAUDE.md, MortarRecoil.cs)
    [HarmonyPatch(typeof(FieldSiegeWeaponAI), "GetTargetValueOfFormation")]
    internal static class GunsAtMachines
    {
        private const float MachineValue = 0.95f;
        private const float Splash = 8f;             // TOR's balls hurt over 6 m; the engine itself is 8 m long
        private const float Slope = 0.05f;           // radians: a gun on uneven ground
        private static AccessTools.FieldRef<FieldSiegeWeaponAI, BaseFieldSiegeWeapon> _gunOf;    // found in battle, so that a change in TOR ends in the catch below
        private static readonly MBList<Agent> Near = new();
        private static Mission _logged;
        private static bool _failed;

        private static void Postfix(FieldSiegeWeaponAI __instance, Formation formation, Target __result)
        {
            if (_failed || __result == null || formation == null || __result.UtilityValue == -1f) return;
            try
            {
                Agent driver = null;
                formation.ApplyActionOnEachUnit(agent =>
                {
                    if (driver == null && agent != null && agent.IsActive() && agent.MountAgent?.IsActive() == true
                        && IronDaemonMissionLogic.IsMachineItem(agent.MountAgent.SpawnEquipment?[EquipmentIndex.Horse].Item)) driver = agent;
                });
                if (driver == null) return;
                _gunOf ??= AccessTools.FieldRefAccess<FieldSiegeWeaponAI, BaseFieldSiegeWeapon>("_fieldSiegeWeapon");
                var gun = _gunOf(__instance);
                if (gun == null || !Bears(gun, driver.Position) || OwnMenRound(gun, driver)) return;
                __result.Agent = driver;
                __result.SelectedWorldPosition = driver.Position;   // TOR keeps the man it is given when a place is already chosen
                if (__result.UtilityValue < MachineValue) __result.UtilityValue = MachineValue;
                if (_logged != Mission.Current)
                {
                    _logged = Mission.Current;
                    ModLog.Info("guns at machines: a gun's AI now values the formation of " + driver.Character?.StringId + " first");
                }
            }
            catch (Exception e)
            {
                _failed = true;
                ModLog.Error("guns at machines: off for this session: " + e.Message);
            }
        }

        private static bool Bears(BaseFieldSiegeWeapon gun, Vec3 at)
        {
            var way = at - gun.GameEntity.GlobalPosition;
            way.z = 0f;
            if (way.Normalize() < 1f) return false;
            GunAim.Angles(gun, way, out float turn, out _);
            if (Math.Abs(turn) > gun.DirectionRestriction * 0.5f) return false;
            float raise = gun.GetTargetReleaseAngle(at);
            return !float.IsNaN(raise) && raise >= gun.BottomReleaseAngleRestriction - Slope && raise <= gun.TopReleaseAngleRestriction + Slope;
        }

        private static bool OwnMenRound(BaseFieldSiegeWeapon gun, Agent driver)
        {
            Near.Clear();
            Mission.Current.GetNearbyAgents(driver.Position.AsVec2, Splash, Near);
            int own = 0, theirs = 0;
            foreach (var man in Near)
            {
                if (man == null || !man.IsHuman || !man.IsActive() || man.Team == null) continue;
                if (man.Team.Side == gun.Side) own++;
                else theirs++;
            }
            return own > 0 && own >= theirs;
        }
    }
}
