// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.Artillery;

namespace TOR_DawiZharr
{
    /// <summary>Who loads our guns.</summary>
    internal static class GunLoaders
    {
        /// <summary>The Ogre Loader, whom the Forge sells and artillery lords buy.</summary>
        public const string OgreId = "tor_cd_ogre_loader";

        public static bool IsLoader(string id) => id == OgreId || id == DzSlaveRevoltQuest.GunSlaveId;
    }

    /// <summary>
    /// Orc Gun-Slaves load the Dreadquake Mortar and the Deathshrieker, never fire them (Anders 2026-12-15: "the orc
    /// slave could only load not fire"; "Orc slaves should reload faster than a dawi-zharr engineer"). TOR lets any
    /// ArtilleryCrew agent take any of a gun's spots (ArtilleryStandingPoint, AmmoPickUpStandingPoint at 2af0872); on
    /// our two guns (OurGuns.Of):
    /// - the gunner's spot (the machine's PilotStandingPoint) is closed to Gun-Slaves, so only dwarfs (or the player)
    ///   aim and fire;
    /// - an idle Gun-Slave of the gun's crew formation is sent to a free ammo pile, and while one is fetching or
    ///   carrying a shot to the gun, the pile and the loading spot are closed to the engineers. With no Gun-Slave
    ///   alive and in the crew, the engineers load as before, so a gun never stalls for want of a slave;
    /// - a reload loaded by a Gun-Slave is faster than any engineer's (GunReload.cs).
    /// The Magma Cannon (2026-12-22) follows the same rules in an army with dwarfs in it; the slave revolt's stolen one,
    /// which orc bands crew alone, is left as TOR made it, or no one could fire it.
    /// Ogre Loaders (Anders 2026-12-22: "make an ogre loader troop to replace the orc gun-slave") do the same work, faster
    /// (GunLoaders). Orc Gun-Slaves stay with the revolt's bands.
    /// </summary>
    internal sealed class GunSlaveMissionLogic : MissionLogic
    {
        private const float ScanInterval = 0.5f;
        private const float SendRange = 80f; // a Gun-Slave farther from the gun than this is not sent to it

        internal static readonly AccessTools.FieldRef<RangedSiegeWeapon, StandingPointWithWeaponRequirement> LoadSpot =
            Lookup.Find("gun slaves", () => AccessTools.FieldRefAccess<RangedSiegeWeapon, StandingPointWithWeaponRequirement>("LoadAmmoStandingPoint"));
        private static readonly Func<UsableMachine, List<StandingPoint>> Piles =
            Lookup.Find("gun slaves", () => AccessTools.MethodDelegate<Func<UsableMachine, List<StandingPoint>>>(AccessTools.PropertyGetter(typeof(UsableMachine), "AmmoPickUpPoints")));
        private static readonly AccessTools.FieldRef<RangedSiegeWeapon, Agent> Reloader =
            Lookup.Find("gun slaves", () => AccessTools.FieldRefAccess<RangedSiegeWeapon, Agent>("ReloaderAgent"));
        // without one of them no spot is ever entered below, and the patches, which every standing point in a battle runs through, do nothing
        private static readonly bool Ready = LoadSpot != null && Piles != null && Reloader != null;

        /// <summary>Spots of our guns: the gun and whether the spot is the gunner's.</summary>
        internal static readonly Dictionary<UsableMissionObject, (ArtilleryRangedSiegeWeapon Gun, bool Pilot)> Spots = new();

        private readonly HashSet<ArtilleryRangedSiegeWeapon> _seen = new();
        private readonly List<ArtilleryRangedSiegeWeapon> _guns = new();
        private float _sinceScan;
        private int _sent;
        private bool _loggedError;

        internal static bool IsGunSlave(Agent agent) => GunLoaders.IsLoader(agent?.Character?.StringId);

        internal static bool IsOgre(Agent agent) => agent?.Character?.StringId == GunLoaders.OgreId;

        /// <summary>A Gun-Slave is fetching, carrying or loading this gun's shot.</summary>
        internal static bool SlaveAtWork(ArtilleryRangedSiegeWeapon gun)
        {
            if (IsGunSlave(Reloader(gun))) return true;
            var load = LoadSpot(gun);
            if (load != null && (IsGunSlave(load.UserAgent) || IsGunSlave(load.MovingAgent))) return true;
            foreach (var sp in Piles(gun))
                if (IsGunSlave(sp.UserAgent) || IsGunSlave(sp.MovingAgent)) return true;
            return false;
        }

        /// <summary>A Gun-Slave at one of the gun's helpers' places (CrewStrength.cs: places without a tag of TOR's): he loads faster than
        /// any engineer, so he is sent to the shells and leaves that place to one of them.</summary>
        internal static Agent SlaveHelper(ArtilleryRangedSiegeWeapon gun)
        {
            foreach (var sp in gun.StandingPoints)
                if (sp != null && sp.UserAgent != null && sp.UserAgent.IsActive() && sp.UserAgent.IsAIControlled && IsGunSlave(sp.UserAgent)
                    && sp.GameEntity.IsValid && CrewStrengthMissionLogic.IsHelperPlace(sp)) return sp.UserAgent;
            return null;
        }

        public override void OnMissionTick(float dt)
        {
            if (!Ready) return;
            _sinceScan += dt;
            if (_sinceScan < ScanInterval) return;
            _sinceScan = 0f;
            try
            {
                foreach (var obj in Mission.MissionObjects)
                {
                    if (!(obj is ArtilleryRangedSiegeWeapon gun) || !_seen.Add(gun)) continue;
                    var spec = OurGuns.Of(gun);
                    if (spec == null || spec == OurGuns.Magma && !DwarfsOnSide(gun)) continue;
                    _guns.Add(gun);
                    if (gun.PilotStandingPoint != null) Spots[gun.PilotStandingPoint] = (gun, true);
                    foreach (var sp in Piles(gun)) Spots[sp] = (gun, false);
                    var load = LoadSpot(gun);
                    if (load != null) Spots[load] = (gun, false);
                }
                foreach (var gun in _guns) SendSlave(gun);
            }
            catch (Exception e)
            {
                if (!_loggedError) { _loggedError = true; ModLog.Error("gun slaves: " + e.Message + " (off for this battle)"); }
                _guns.Clear();
                Spots.Clear();   // no one is sent any more, so nothing may stay closed for it
            }
        }

        private bool DwarfsOnSide(ArtilleryRangedSiegeWeapon gun) =>
            Mission.Agents.Any(a => a.IsHuman && a.Team != null && a.Team.Side == gun.Side && DawiZharrRace.IsDwarf(a.Character));

        /// <summary>An idle Gun-Slave of the gun's crew goes to a free ammo pile while the gun waits for a shot.</summary>
        private void SendSlave(ArtilleryRangedSiegeWeapon gun)
        {
            if (gun.IsDestroyed || gun.IsDeactivated || SlaveAtWork(gun)) return;
            var pile = Piles(gun).FirstOrDefault(sp => !sp.IsDeactivated && !sp.HasUser && !sp.HasAIMovingTo);
            if (pile == null) return;
            var helper = SlaveHelper(gun);
            if (helper != null)
            {
                helper.StopUsingGameObject();
                Send(helper, pile, gun);
                return;
            }
            var formations = gun.UserFormations;
            if (formations == null || formations.Count == 0) return;
            var origin = gun.GameEntity.GlobalPosition;
            Agent slave = null;
            float best = SendRange * SendRange;
            foreach (var formation in formations)
            {
                foreach (var unit in formation.Arrangement.GetAllUnits())
                {
                    if (!(unit is Agent agent) || !IsGunSlave(agent) || !agent.IsActive() || !agent.IsAIControlled) continue;
                    if (agent.IsUsingGameObject || agent.AIMoveToGameObjectIsEnabled()) continue;
                    float d = agent.Position.DistanceSquared(origin);
                    if (d < best) { best = d; slave = agent; }
                }
            }
            if (slave != null) Send(slave, pile, gun);
        }

        private void Send(Agent slave, StandingPoint pile, ArtilleryRangedSiegeWeapon gun)
        {
            // as the game assigns an engineer: he leaves the formation once and belongs to the gun. With AIMoveToGameObjectEnable alone
            // (until 2026-12-24) TOR's EnsureCrewDetachedFromFormation took him out of the formation again every tick, and the second
            // time LineFormation.RemoveUnit reads the place -1, -1: a crash as he stood at the shells
            gun.AddAgentAtSlotIndex(slave, gun.StandingPoints.IndexOf(pile));
            if (_sent++ == 0) ModLog.Info("gun slaves: " + (IsOgre(slave) ? "an Ogre Loader" : "an Orc Gun-Slave") + " is sent to load the " + gun.DisplayName);
        }

        protected override void OnEndMission()
        {
            if (_sent > 0) ModLog.Info("gun slaves: " + _sent + " loads fetched by Ogre Loaders or Orc Gun-Slaves this battle");
            Spots.Clear();
        }
    }

    /// <summary>Our guns' gunner spot is closed to Gun-Slaves; their ammo and loading spots are closed to the engineers
    /// while a Gun-Slave is at work on that gun. TOR's crew spots override IsDisabledForAgent and call the base, so the
    /// base and TOR's overrides are all patched (the result is only ever turned on).</summary>
    [HarmonyPatch]
    internal static class GunSlaveSpotPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var type in new[] { typeof(StandingPoint), typeof(StandingPointWithWeaponRequirement),
                         typeof(ArtilleryStandingPoint), typeof(AmmoPickUpStandingPoint) })
            {
                var m = AccessTools.DeclaredMethod(type, nameof(StandingPoint.IsDisabledForAgent), new[] { typeof(Agent) });
                if (m != null) yield return m;
            }
        }

        private static void Postfix(StandingPoint __instance, Agent agent, ref bool __result)
        {
            if (__result || agent == null || GunSlaveMissionLogic.Spots.Count == 0) return;
            try
            {
                if (!GunSlaveMissionLogic.Spots.TryGetValue(__instance, out var spot)) return;
                bool slave = GunSlaveMissionLogic.IsGunSlave(agent);
                if (spot.Pilot) __result = slave;
                else if (!slave && !agent.IsPlayerControlled) __result = GunSlaveMissionLogic.SlaveAtWork(spot.Gun) 
                    || (__instance.MovingAgent != agent && GunSlaveMissionLogic.SlaveHelper(spot.Gun) != null);   // one on his way finishes this load
            }
            catch (Exception)
            {
                // never let a crew spot fail for this
            }
        }
    }
}
