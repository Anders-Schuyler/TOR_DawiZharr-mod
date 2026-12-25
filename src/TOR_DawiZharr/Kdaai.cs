// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// K'daai Fireborn and Manburners in battle (Anders 2026-12-03). Each living K'daai carries the status dz_kdaai_flames (TOR's
    /// torch_fire_sparks particle on its skeleton, no other effect), renewed before it runs out.
    /// Their body and axes are our own armour and weapons (KdaaiBody.cs); the glow strength is set by GlowingArmour.cs.
    /// Since 2026-12-22 (Anders: "add a small AoE fire damage effect for all enemies within melee range of a k'daai fireborne")
    /// each enemy within HeatRange burns: every second he gets dz_kdaai_heat (3 fire damage a second) or, near a Manburner,
    /// dz_manburner_heat (6) for 2 s, so it ends within 2 s of stepping away. Never both, and no more for several K'daai: TOR adds
    /// up damage over time, so the hotter one is chosen here. No stagger; kills are the K'daai's. K'daai do not burn each other.
    /// The Manburner also wears dz_manburner_cloak, a cloak of fire.
    /// </summary>
    internal sealed class KdaaiMissionLogic : MissionLogic
    {
        private const string TroopPrefix = "tor_cd_kdaai";
        private const string FlameStatus = "dz_kdaai_flames";
        private const string Manburner = "tor_cd_kdaai_manburner";
        private const string CloakStatus = "dz_manburner_cloak";
        private const string Heat = "dz_kdaai_heat", ManburnerHeat = "dz_manburner_heat";
        private const float HeatRange = 3f, HeatEvery = 1f, HeatSeconds = 2f;
        private const float FlameSeconds = 12f;
        private const float RenewEvery = 8f;

        private readonly List<Agent> _kdaai = new();
        private readonly Dictionary<Agent, Agent> _burning = new();   // enemy in reach, and the K'daai who burns him
        private readonly MBList<Agent> _near = new();
        private float _sinceRenew, _sinceHeat;
        private bool _loggedError, _heatFailed, _heatLogged;

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (agent?.Character == null || !agent.Character.StringId.StartsWith(TroopPrefix)) return;
            _kdaai.Add(agent);
            Ignite(agent);
        }

        public override void OnMissionTick(float dt)
        {
            if (_kdaai.Count == 0) return;
            _sinceHeat += dt;
            if (_sinceHeat >= HeatEvery && !_heatFailed)
            {
                _sinceHeat = 0;
                Burn();
            }
            _sinceRenew += dt;
            if (_sinceRenew < RenewEvery) return;
            _sinceRenew = 0;
            _kdaai.RemoveAll(a => a == null || !a.IsActive());
            foreach (var agent in _kdaai) Ignite(agent);
        }

        private static bool IsManburner(Agent agent) => agent.Character?.StringId == Manburner;

        private void Burn()
        {
            try
            {
                _burning.Clear();
                foreach (var kdaai in _kdaai)
                {
                    if (kdaai == null || !kdaai.IsActive() || kdaai.Team == null) continue;
                    var at = kdaai.Position;
                    _near.Clear();
                    Mission.GetNearbyEnemyAgents(at.AsVec2, HeatRange, kdaai.Team, _near);
                    foreach (var enemy in _near)
                    {
                        if (enemy == null || !enemy.IsActive() || !enemy.IsHuman || System.Math.Abs(enemy.Position.z - at.z) > HeatRange) continue;
                        if (enemy.Character != null && enemy.Character.StringId.StartsWith(TroopPrefix)) continue;
                        if (!_burning.TryGetValue(enemy, out var by) || (IsManburner(kdaai) && !IsManburner(by))) _burning[enemy] = kdaai;
                    }
                }
                foreach (var pair in _burning)
                {
                    bool hot = IsManburner(pair.Value);
                    if (hot) pair.Key.RemoveStatusEffect(Heat);
                    pair.Key.ApplyStatusEffect(hot ? ManburnerHeat : Heat, pair.Value, HeatSeconds, false);
                }
                if (_heatLogged || _burning.Count == 0) return;
                _heatLogged = true;
                ModLog.Info("k'daai heat: " + _burning.Count + " enemies burn beside " + _kdaai.Count + " K'daai");
            }
            catch (System.Exception e)
            {
                _heatFailed = true;
                ModLog.Error("k'daai heat: " + e.Message);
            }
        }

        private void Ignite(Agent agent)
        {
            try
            {
                agent.ApplyStatusEffect(FlameStatus, agent, FlameSeconds, false);
                if (IsManburner(agent)) agent.ApplyStatusEffect(CloakStatus, agent, FlameSeconds, false);
            }
            catch (System.Exception e)
            {
                if (!_loggedError) ModLog.Error("k'daai flames: " + e.Message);
                _loggedError = true;
            }
        }
    }
}
