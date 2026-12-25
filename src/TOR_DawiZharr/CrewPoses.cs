// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Work poses for the Dreadquake's and Deathshrieker's crew who have nothing of TOR's to play (Anders 2026-12-19:
    /// "do a position and animation pass on the dreadquake and deathshrieker crew as well", after the Iron Daemon's crew
    /// got theirs). TOR's ArtilleryRangedSiegeWeapon animates the gunner (Pilot) and the loader (ammoload, ammopickup)
    /// with the prefab's mangonel actions; the man at the Wait point and the Dreadquake's rear-deck support man
    /// (gen_artillery_prefabs.py SUPPORT_AT, untagged) only stood there. Now, while one stands still at his point, he
    /// plays a siege engine action from his own battle set (as_human_warrior, through as_dwarf_warrior): the waiting
    /// man keeps a lookout as TOR's idle gunner does (act_usage_trebuchet_idle), the support man cranks as at a
    /// ballista. The action is restarted at its end and cleared when he leaves the point.
    /// </summary>
    internal sealed class GunCrewPosesMissionLogic : MissionLogic
    {
        private const float ScanInterval = 1f;
        private const float StillSpeed = 0.3f;  // m/s: slower than this he is at his point, not walking to it
        private const string WaitPose = "act_usage_trebuchet_idle";                // TOR's lookout
        private const string SupportPose = "act_usage_ballista_reload_attacker";   // cranking
        private static readonly string[] TorTags = { "Pilot", "ammoload", "ammopickup" };

        private readonly HashSet<MissionObject> _seen = new();
        private readonly List<(StandingPoint point, ActionIndexCache pose, string what)> _points = new();
        private readonly Dictionary<Agent, (StandingPoint point, ActionIndexCache pose)> _posed = new();
        private readonly HashSet<string> _logged = new();
        private float _sinceScan = ScanInterval;
        private bool _failed;

        public override void OnMissionTick(float dt)
        {
            if (_failed) return;
            try
            {
                _sinceScan += dt;
                if (_sinceScan >= ScanInterval)
                {
                    _sinceScan = 0f;
                    FindGuns();
                }
                if (_points.Count == 0) return;
                // let go of whoever left his point
                List<Agent> gone = null;
                foreach (var kv in _posed)
                {
                    var a = kv.Key;
                    if (a.IsActive() && kv.Value.point.UserAgent == a) continue;
                    (gone ??= new List<Agent>()).Add(a);
                }
                if (gone != null)
                    foreach (var a in gone)
                    {
                        var pose = _posed[a].pose;
                        _posed.Remove(a);
                        if (a.IsActive() && a.GetCurrentAction(1) == pose) a.SetActionChannel(1, ActionIndexCache.act_none, true);
                    }
                foreach (var (point, pose, what) in _points)
                {
                    var a = point.UserAgent;
                    if (a == null || !a.IsActive() || a.IsMainAgent || a.HasMount) continue;
                    if (a.GetCurrentVelocity().LengthSquared > StillSpeed * StillSpeed) continue;
                    bool playing = a.GetCurrentAction(1) == pose;
                    if (playing && a.GetCurrentActionProgress(1) < 0.98f) continue;
                    if (!a.SetActionChannel(1, pose, true)) continue;
                    _posed[a] = (point, pose);
                    if (_logged.Add(what)) ModLog.Info("gun crew poses: " + a.Name + " " + what);
                }
            }
            catch (Exception e)
            {
                _failed = true;
                ModLog.Error("gun crew poses: " + e.Message + " (off for this battle)");
            }
        }

        private void FindGuns()
        {
            foreach (var obj in Mission.MissionObjects)
            {
                if (!(obj is TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon weapon) || !_seen.Add(weapon)) continue;
                var name = OurGuns.Of(weapon)?.Name;
                if (name == null) continue;
                int found = 0;
                foreach (var sp in weapon.StandingPoints)
                {
                    if (sp == null || !sp.GameEntity.IsValid || TorTags.Any(t => sp.GameEntity.HasTag(t))) continue;
                    bool wait = sp.GameEntity.HasTag("Wait");
                    _points.Add((sp, ActionIndexCache.Create(wait ? WaitPose : SupportPose),
                                 (wait ? "keeps a lookout at the " : "cranks at the support place of the ") + name));
                    found++;
                }
                ModLog.Info("gun crew poses: " + name + " has " + found + " crew places without TOR animations");
            }
        }

        protected override void OnEndMission()
        {
            _posed.Clear();
            _points.Clear();
        }
    }
}
