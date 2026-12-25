// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr.Spells
{
    /// <summary>
    /// The Ash Storm's dark cloud, on the dz_ash_storm prefab (Prefabs/dz_spelleffects.xml) next to TOR's dust storm
    /// swirl. A prefab can only use particle systems by their compiled GUID, and the inline cloud we had was never
    /// found in game ("Unable to find particle system with name dz_ash_storm", rgl_log_30560; Anders 2026-12-19: "storm
    /// of ash had no vfx"). The game's dark smoke has no GUID we can reach from XML, but by name it works (the Iron
    /// Daemon's chimneys), so this attaches it from code: columns in the middle and two rings out to
    /// <see cref="Reach"/>, the edge of the spell's triggered effect (dz_ash_storm_tick, Radius 14).
    /// The first try attached the columns to the spell's own entity and nothing showed (Anders, same day: "did not see
    /// any vfx from storm of ash", though the log had `ash storm: 17 columns`): TOR makes that entity a child of one
    /// of its own (Ability.cs, parentEntity.AddChild). So the columns are on an entity of ours in the scene, made as
    /// the Iron Daemon's hull is, that follows the storm every tick and fades out when the spell's entity is removed.
    /// </summary>
    public sealed class DzAshStormCloud : ScriptComponentBehavior
    {
        internal const float Reach = 13f;         // m, outer ring; the effect reaches 14
        private const string Smoke = "psys_burnt_limb_smoke";
        private static readonly int[] RingCounts = { 2, 8, 14, 20 };
        private static readonly float[] RingRadii = { 0.1f, 0.4f, 0.7f, 0.97f };
        private const float FadeTime = 2f;        // s, the smoke thins out after the storm ends
        private static bool _failed, _logged;
        private TaleWorlds.Engine.GameEntity _cloud;

        public override TickRequirement GetTickRequirement() => TickRequirement.Tick;

        protected override void OnTick(float dt)
        {
            if (_failed) return;
            try
            {
                var at = GameEntity.GetGlobalFrame().origin;
                if (_cloud == null) _cloud = MakeCloud(at);
                if (_cloud == null) return;
                var frame = MatrixFrame.Identity;
                frame.origin = at;
                _cloud.SetGlobalFrame(frame);
            }
            catch (Exception ex)
            {
                _failed = true;
                ModLog.Error("ash storm cloud: " + ex.Message);
            }
        }

        private static TaleWorlds.Engine.GameEntity MakeCloud(Vec3 at)
        {
            var scene = Mission.Current?.Scene;
            if (scene == null) return null;
            var cloud = TaleWorlds.Engine.GameEntity.CreateEmpty(scene, false, false, false);
            var start = MatrixFrame.Identity;
            start.origin = at;
            cloud.SetGlobalFrame(start);
            int n = 0;
            for (int r = 0; r < RingCounts.Length; r++)
            {
                for (int i = 0; i < RingCounts[r]; i++)
                {
                    float a = (float)(2 * Math.PI * (i + 0.5f * r) / RingCounts[r]);
                    float d = Reach * RingRadii[r];
                    var local = MatrixFrame.Identity;
                    local.origin = new Vec3((float)Math.Cos(a) * d, (float)Math.Sin(a) * d, 0.2f);
                    ParticleSystem.CreateParticleSystemAttachedToEntity(Smoke, cloud, ref local);
                    n++;
                }
            }
            if (!_logged)
            {
                _logged = true;
                ModLog.Info("ash storm: " + n + " columns of " + Smoke + " out to " + Reach + " m, on our own entity at "
                            + at.x.ToString("0") + ", " + at.y.ToString("0") + ", " + at.z.ToString("0.0"));
            }
            return cloud;
        }

        protected override void OnRemoved(int removeReason)
        {
            base.OnRemoved(removeReason);
            var cloud = _cloud;
            _cloud = null;
            if (cloud == null) return;
            try { cloud.FadeOut(FadeTime, true); }
            catch (Exception ex) { ModLog.Error("ash storm cloud removal: " + ex.Message); }
        }
    }
}
