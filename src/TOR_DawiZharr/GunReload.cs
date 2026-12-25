// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;
using TOR_Core.Models;
using TOR_DawiZharr.Careers;

namespace TOR_DawiZharr
{
    /// <summary>
    /// How long a gun takes to reload, all our rules in one place (design review 2026-12-24, 2.3; before, two patches ran in no fixed order
    /// and a Hellsmith with an Ogre Loader came down to 1.4 s). On TOR's time (20 s, less 15% or 30% for a CrewII or CrewIII gunner and 20%
    /// or 35% for such a loader):
    /// - a Gun-Slave or Ogre Loader who loads one of our guns: his own cut in place of a loader's (he has CrewI, which TOR does not count);
    /// - Daemonic Overcharge: half the time, or 35% with the keystone Daemon-Bound Engines, while gunner or loader carries its attribute
    ///   (status dz_overcharge_crew, refreshed every 2 s on friendly troops near the Hellforge Engineer), on every gun;
    /// - never under LeastShare, the best TOR's own crews reach. CrewStrength.cs then stretches the time for a short crew.
    /// Custom battles have no campaign model: TOR's flat 5 s there. Parameters by position, so that a rename in TOR does not break the patch.
    /// </summary>
    [HarmonyPatch(typeof(TORSiegeEngineCalculationModel), nameof(TORSiegeEngineCalculationModel.CalculateCannonReloadSpeed))]
    internal static class GunReload
    {
        private const string Overcharged = "DzDaemonicOvercharge";
        private const float SlaveLoader = -0.45f;  // the Hellsmith (CrewIII) loads at -0.35
        private const float OgreLoader = -0.55f;   // a shell under each arm
        private const float Overcharge = 0.5f, DaemonBound = 0.35f;
        private const float LeastShare = 0.35f;    // 7 s of TOR's 20: CrewIII at both posts
        private static readonly WeakReference Told = new(null);   // the battle it was logged in

        /// <summary>base time, gunner, loader</summary>
        private static void Postfix(float __0, Agent __1, Agent __2, ref float __result)
        {
            try
            {
                float time = __result;
                // only on our guns: the gunner sits on a spot of theirs (the revolt's stolen cannon keeps TOR's time)
                bool slave = GunSlaveMissionLogic.IsGunSlave(__2) && __1?.CurrentlyUsedGameObject is UsableMissionObject spot
                             && GunSlaveMissionLogic.Spots.ContainsKey(spot);
                if (slave)
                {
                    float gunner = __1.HasAttribute("CrewII") ? -0.15f : __1.HasAttribute("CrewIII") ? -0.30f : 0f;
                    time = __0 * (1f + gunner + (GunSlaveMissionLogic.IsOgre(__2) ? OgreLoader : SlaveLoader));
                }
                if (__1 != null && __1.HasAttribute(Overcharged) || __2 != null && __2.HasAttribute(Overcharged))
                    time *= Keystones.Has(Keystones.DaemonBoundEngines) ? DaemonBound : Overcharge;
                __result = Floored(time, __0, __result);
                if (!slave || Told.Target == Mission.Current) return;
                Told.Target = Mission.Current;
                ModLog.Info($"gun slaves: {(GunSlaveMissionLogic.IsOgre(__2) ? "an Ogre Loader" : "an Orc Gun-Slave")} loaded a gun, reload {__result:0.0} s (TOR's base {__0:0.0} s)");
            }
            catch (Exception)
            {
                // keep TOR's time
            }
        }

        /// <summary>Not under LeastShare of the base, and never longer than TOR has it.</summary>
        private static float Floored(float time, float whole, float tors) => Math.Min(tors, Math.Max(time, whole * LeastShare));
    }
}
