// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;
using TOR_Core.Models;
using TOR_Core.Utilities;

namespace TOR_DawiZharr
{
    /// <summary>
    /// K'daai Fireborn and Manburners in battle (Anders 2026-12-03). Small flames (TOR's torch_fire_sparks) lick at the hem of
    /// each (KdaaiGlide); until 2026-12-28 they burned on the whole body, and the Manburner wore a cloak of fire on his shoulders (Anders: "remove
    /// the fire vfx from the top of the k'daai"). His upper body shows its own glow instead.
    /// Their body and axes are our own armour and weapons (KdaaiBody.cs); the glow strength is set by GlowingArmour.cs.
    /// Since 2026-12-22 (Anders: "add a small AoE fire damage effect for all enemies within melee range of a k'daai fireborne")
    /// each enemy within HeatRange burns: every second he gets dz_kdaai_heat (3 fire damage a second) or, near a Manburner,
    /// dz_manburner_heat (6) for 2 s, so it ends within 2 s of stepping away. Never both, and no more for several K'daai: TOR adds
    /// up damage over time, so the hotter one is chosen here. No stagger; kills are the K'daai's. K'daai do not burn each other.
    /// They run faster than a man (KdaaiSpeed, below), and they glide (KdaaiGlide, below).
    /// </summary>
    internal sealed class KdaaiMissionLogic : MissionLogic
    {
        internal const string TroopPrefix = "tor_cd_kdaai";
        private const string Manburner = "tor_cd_kdaai_manburner";
        private const string Heat = "dz_kdaai_heat", ManburnerHeat = "dz_manburner_heat";
        private const float HeatRange = 3f, HeatEvery = 1f, HeatSeconds = 2f;
        private const float TidyEvery = 8f;

        private readonly List<Agent> _kdaai = new();
        private readonly Dictionary<Agent, Agent> _burning = new();   // enemy in reach, and the K'daai who burns him
        private readonly MBList<Agent> _near = new();
        private float _sinceTidy, _sinceHeat;
        private bool _heatFailed, _heatLogged;
        private float _fastest, _multiplier;

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (agent?.Character == null || !agent.Character.StringId.StartsWith(TroopPrefix)) return;
            _kdaai.Add(agent);
            _glide.Add(agent);
        }

        private readonly KdaaiGlide _glide = new();

        public override void AfterStart() => KdaaiCrush.Reset();

        public override void OnMissionTick(float dt)
        {
            if (_kdaai.Count == 0) return;
            _glide.Tick(dt);
            foreach (var k in _kdaai)
            {
                if (k == null || !k.IsActive()) continue;
                float v = k.Velocity.Length;
                if (v <= _fastest) continue;
                _fastest = v;
                _multiplier = k.AgentDrivenProperties?.MaxSpeedMultiplier ?? 0f;
            }
            _sinceHeat += dt;
            if (_sinceHeat >= HeatEvery && !_heatFailed)
            {
                _sinceHeat = 0;
                Burn();
            }
            _sinceTidy += dt;
            if (_sinceTidy < TidyEvery) return;
            _sinceTidy = 0;
            _kdaai.RemoveAll(a => a == null || !a.IsActive());
        }

        /// <summary>One line a battle, so the K'daai's real speed can be read afterwards and KdaaiSpeed.Factor set by it.</summary>
        protected override void OnEndMission()
        {
            KdaaiCrush.Report();
            KdaaiBody.Forget();
            if (_fastest > 0f)
                ModLog.Info("k'daai speed: fastest " + _fastest.ToString("0.0") + " m/s, speed multiplier " + _multiplier.ToString("0.00") + " (factor " + KdaaiSpeed.Factor.ToString("0.00") + ")");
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
    }

    /// <summary>
    /// The K'daai glide (Anders 2026-12-27: "is it possible to freeze the k'daai's leg bones so that it appears to glide along the ground instead
    /// of walking. and if possible leave a short fire vfx trail").
    /// Legs: his model has none, a column of fire hangs on both leg bones, but every step of the run still showed in it. TOR's Spirit Host has walk
    /// and run clips in which the leg bones stand still and the body leans into the way; the set as_dz_kdaai_warrior (dz_action_sets.xml,
    /// tools/oneoff/gen_kdaai_glide.py) binds every walk and run to them. Each K'daai gets the set on the tick after he is built, the way the
    /// game itself hands a soldier another set (Mission.SpawnTroop: FillAnimationSystemData, Agent.SetActionSet). His race keeps its own: TOR's
    /// beasts share it.
    /// The trail of fire is gone again (Anders 2026-12-28: "remove the buring ground vfxs left on teh ground as k'daai move"): its drops kept
    /// burning where they fell. What is left: the hem's small flames, on
    /// both shins and feet of every K'daai, out when he falls.
    /// </summary>
    internal sealed class KdaaiGlide
    {
        private const string Set = "as_dz_kdaai_warrior";
        private const float Every = 0.1f;
        private readonly List<Agent> _new = new();
        private const string HemEffect = "torch_fire_sparks";
        private static readonly sbyte[] HemBones = { 2, 3, 6, 7 };   // l_calf, l_foot, r_calf, r_foot
        private readonly List<(Agent Agent, List<ParticleSystem> Fires)> _hems = new();
        private bool _hemFailed;
        private float _since;
        private bool _setFailed, _logged;
        private int _gliding;

        public void Add(Agent agent) => _new.Add(agent);

        public void Tick(float dt)
        {
            if (_new.Count > 0)
            {
                foreach (var agent in _new)
                {
                    if (agent == null || !agent.IsActive()) continue;
                    Freeze(agent);
                    LightHem(agent);
                }
                _new.Clear();
                if (!_logged && _gliding > 0)
                {
                    _logged = true;
                    ModLog.Info("k'daai glide: " + _gliding + " on " + Set + ", " + _hems.Count + " with flames at the hem");
                }
            }
            _since += dt;
            if (_since < Every) return;
            _since = 0f;
            QuenchHems();
        }

        private void Freeze(Agent agent)
        {
            if (_setFailed) return;
            try
            {
                var set = MBActionSet.GetActionSet(Set);
                if (!set.IsValid)
                {
                    _setFailed = true;
                    ModLog.Error("k'daai glide: no animation set " + Set + ", he walks as before");
                    return;
                }
                var data = agent.Monster.FillAnimationSystemData(set, agent.Character.GetStepSize(), false);
                agent.SetActionSet(ref data);
                _gliding++;
            }
            catch (Exception e)
            {
                _setFailed = true;
                ModLog.Error("k'daai glide: he walks as before: " + e.Message);
            }
        }

        private void LightHem(Agent agent)
        {
            if (_hemFailed) return;
            try
            {
                var fires = new List<ParticleSystem>();
                foreach (var bone in HemBones)
                {
                    var fire = TORParticleSystem.ApplyParticleToAgentBone(agent, HemEffect, bone, out _);
                    if (fire != null) fires.Add(fire);
                }
                if (fires.Count > 0) _hems.Add((agent, fires));
            }
            catch (Exception e)
            {
                _hemFailed = true;
                ModLog.Error("k'daai hem: " + e.Message);
            }
        }

        private void QuenchHems()
        {
            for (int i = _hems.Count - 1; i >= 0; i--)
            {
                if (_hems[i].Agent.IsActive()) continue;
                foreach (var fire in _hems[i].Fires) fire.SetRuntimeEmissionRateMultiplier(0f);
                _hems.RemoveAt(i);
            }
        }

        /// <summary>Tries another strength for the burning bodies on the field; till its end; the settings file keeps the one to stay.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("kdaai_glow", "dz")]
        public static string TryGlow(List<string> args)
        {
            if (Game.Current == null || !Game.Current.CheatMode) return "Cheat mode is off.";
            if (args == null || args.Count != 1 || !float.TryParse(args[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float glow)
                || !(glow >= 0f && glow <= 1000f))
                return "Usage: dz.kdaai_glow PERCENT (0 to 1000, normal is " + DzSettings.KdaaiGlow.ToString("0") + "). Now: " + KdaaiBody.Told;
            if (Mission.Current == null) return "Only in a battle.";
            try
            {
                return KdaaiBody.Reheat(glow);
            }
            catch (Exception e)
            {
                ModLog.Error("k'daai glow: " + e.Message);
                return "It failed: " + e.Message;
            }
        }

    }

    /// <summary>
    /// The K'daai run faster than infantry and slower than cavalry (Anders 2026-12-26: "k'daai should be faster. speed should be faster than
    /// infantry slower than cavalry"). As Astragoth's walker (AstragothWalker.Speed): applied where the game works a man's speed out afresh
    /// each time, before TOR's slows and boosts, so those still count and nothing adds up. By troop, not by monster: they stand on TOR's
    /// minotaur monster, which TOR's own beasts share. The walker ran 4.6 m/s at 1 and about 7 at 1.55 (cavalry: about 10); the K'daai's own
    /// speed at 1 was never measured, so the battle log now names it ("k'daai speed:"): set Factor by that.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch]
    internal static class KdaaiSpeed
    {
        internal static float Factor => DzSettings.KdaaiSpeedFactor;

        private static bool Prepare() => Targets().Any();

        private static IEnumerable<MethodBase> TargetMethods() => Targets();

        private static IEnumerable<MethodBase> Targets() =>
            new[] { "TaleWorlds.MountAndBlade.CustomBattleAgentStatCalculateModel", "SandBox.GameComponents.SandboxAgentStatCalculateModel" }
                .Select(AccessTools.TypeByName).Where(t => t != null)
                .Select(t => (MethodBase)AccessTools.DeclaredMethod(t, "UpdateAgentStats")).Where(m => m != null);

        private static void Postfix(Agent __0, AgentDrivenProperties __1)
        {
            if (__1 == null || __0 == null || !__0.IsHuman) return;
            string id = __0.Character?.StringId;
            if (id == null || !id.StartsWith(KdaaiMissionLogic.TroopPrefix, StringComparison.Ordinal)) return;
            __1.MaxSpeedMultiplier *= Factor;
            __1.TopSpeedReachDuration /= Factor; // their weight would have them gather speed for many seconds
        }
    }

    /// <summary>
    /// The K'daai break blocks and cut on into the next man (Anders 2026-12-28: "both k'daai fireborne need a similar crush ability to help
    /// them deal damage"). In the campaign TOR's own rules do it, by their attributes MonsterAttack, CrushThrough and Slice
    /// (dz_extendedunitproperties.xml). A custom battle has the game's plain model instead, which knows no attributes: here the same two rules
    /// (TORAgentApplyDamageModel, read in the installed DLL) for the K'daai alone. Shields give way to less force than TOR asks, in both
    /// kinds of battle. Both count for one line in the battle's log.
    /// </summary>
    internal static class KdaaiCrush
    {
        // TOR's (and the game's) limit for breaking through a shield is 58 x 1.2 = 70. In the first battle that counted it (2026-12-28) a
        // K'daai's swing had 28 on average and 44 at most, so he never broke one; his own limit lets about half of them through
        private static float ShieldEnergy => DzSettings.KdaaiShieldForce;
        private const float GoesOn = 0.3f;               // the share of a swing's force left for the next man

        private static int _shields, _shieldsBroken, _parries, _parriesBroken, _hits, _later;
        private static float _energy, _strongest;

        internal static void Reset()
        {
            _shields = _shieldsBroken = _parries = _parriesBroken = _hits = _later = 0;
            _energy = _strongest = 0f;
        }

        internal static void Report()
        {
            if (_shields + _parries + _hits == 0) return;
            ModLog.Info("k'daai crush: shields broken " + _shieldsBroken + " of " + _shields + " blocks (force " + (_shields > 0 ? _energy / _shields : 0f).ToString("0")
                + " on average, " + _strongest.ToString("0") + " at most, " + ShieldEnergy.ToString("0") + " needed), weapon parries broken " + _parriesBroken + " of " + _parries
                + "; hits " + _hits + ", of them on a second or later man " + _later);
        }

        private static bool IsKdaai(Agent agent) =>
            agent?.Character?.StringId?.StartsWith(KdaaiMissionLogic.TroopPrefix, StringComparison.Ordinal) == true;

        private static bool Breaks(float energy, StrikeType strike, WeaponComponentData defence, bool passive) =>
            defence == null || !defence.IsShield || (!passive && strike == StrikeType.Swing && energy > ShieldEnergy);

        private static void CountBlock(float energy, WeaponComponentData defence, bool broken)
        {
            if (defence?.IsShield == true)
            {
                _shields++;
                _energy += energy;
                _strongest = Math.Max(_strongest, energy);
                if (broken) _shieldsBroken++;
            }
            else
            {
                _parries++;
                if (broken) _parriesBroken++;
            }
        }

        private static void CountHit(float force)
        {
            _hits++;
            if (force < 0.99f) _later++;                  // a swing starts with 1
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(CustomAgentApplyDamageModel), nameof(CustomAgentApplyDamageModel.DecideCrushedThrough))]
        internal static class BlocksInCustomBattle
        {
            private static void Postfix(Agent __0, float __2, StrikeType __4, WeaponComponentData __5, bool __6, ref bool __result)
            {
                if (!IsKdaai(__0)) return;
                __result = __result || Breaks(__2, __4, __5, __6);
                CountBlock(__2, __5, __result);
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(CustomAgentApplyDamageModel), nameof(CustomAgentApplyDamageModel.CalculateRemainingMomentum))]
        internal static class SwingInCustomBattle
        {
            private static void Postfix(float __0, Agent __3, ref float __result)
            {
                if (!IsKdaai(__3)) return;
                __result = __0 * GoesOn;
                CountHit(__0);
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORAgentApplyDamageModel), nameof(TORAgentApplyDamageModel.DecideCrushedThrough))]
        internal static class BlocksInCampaign
        {
            private static void Postfix(Agent __0, float __2, StrikeType __4, WeaponComponentData __5, bool __6, ref bool __result)
            {
                if (!IsKdaai(__0)) return;
                __result = __result || Breaks(__2, __4, __5, __6);
                CountBlock(__2, __5, __result);
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORAgentApplyDamageModel), nameof(TORAgentApplyDamageModel.CalculateRemainingMomentum))]
        internal static class SwingInCampaign
        {
            private static void Postfix(float __0, Agent __3)
            {
                if (IsKdaai(__3)) CountHit(__0);
            }
        }
    }
}
