// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.Extensions;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Utilities;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Granite Guard and the Immortals, Regiments of Renown (Anders 2026-12-11, after Warhammer III; troops from
    /// tools/oneoff/add_granite_guard_immortals.py, villages in CultureFlavour.Regiment). Their armour piercing (Granite
    /// Guard) is TOR's Piercing attribute; the rest is here:
    /// - Suppressed! (Granite Guard): an enemy hit by their shot moves 15% slower for 3 s (status dz_suppressed).
    /// - Dig in! (Granite Guard): standing still, 15% less physical damage (dz_dig_in, refreshed every half second).
    /// - Anti-infantry (Immortals): +15% physical damage in melee against soldiers on foot.
    /// - Undying Will (Immortals): once a battle, a blow that would kill one leaves him standing with 15% of his
    ///   health (at least 1 hit point), with half damage of every kind for 3 s (dz_undying_will). At 1 hit point the
    ///   ward alone would save no one (review 2026-12-11).
    /// Oglah Khan's Wolfboyz (Anders 2026-12-11, tools/oneoff/add_wolfboyz.py), hobgoblin wolf archers at the Kennels:
    /// - Flammable! : an enemy a Wolfboy hits, shot or blade, takes 25% more fire damage for 6 s.
    /// - Pelt of Wulfag: enemies within 12 m of a Wolfboy lose 1 morale every 2 s (the hex of Warhammer III).
    /// - Cowardly Despoilers (after the 8th-edition rule: a bonus charging a flank or rear, a penalty when charged):
    ///   a Wolfboy's hit, shot or blade, on an enemy who faces more than 70 degrees away deals 20% more physical
    ///   damage; a Wolfboy takes 10% more physical damage in melee.
    /// </summary>
    internal static class Regiments
    {
        public const string GranitePrefix = "tor_cd_ror_granite_";
        public const string ImmortalPrefix = "tor_cd_ror_immortal";

        public static bool IsGranite(Agent agent) => agent?.Character?.StringId?.StartsWith(GranitePrefix) == true;
        public static bool IsImmortal(Agent agent) => agent?.Character?.StringId?.StartsWith(ImmortalPrefix) == true;
        public const string WolfboyPrefix = "tor_cd_ror_wolfboy";
        public static bool IsWolfboy(Agent agent) => agent?.Character?.StringId?.StartsWith(WolfboyPrefix) == true;

        /// <summary> Flammable! : agents a Wolfboy hit, with the mission time it wears off (cleared each battle). </summary>
        internal static readonly Dictionary<Agent, float> FlammableUntil = new();
        internal static bool FlammableLogged;
        internal static bool DespoilersLogged;

        /// <summary> Immortals who have used their Undying Will this battle (cleared by the mission logic). </summary>
        internal static readonly HashSet<Agent> UndyingUsed = new();
        internal static int UndyingSaves;
        /// <summary> Anti-infantry has fired this battle (logged once, so a playtest can see it work). </summary>
        internal static bool AntiInfantryLogged;

        /// <summary> Anti-infantry: TOR passes every melee and ranged hit's extra damage array through
        /// ApplyCareerPassives (TORAgentApplyDamageModel.ApplyGeneralDamageModifiers, at 2af0872; signature checked in the
        /// installed DLL). A postfix runs even when TOR's method returned early. Parameters by position. </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORDamageHelper), nameof(TORDamageHelper.ApplyCareerPassives))]
        internal static class AntiInfantry
        {
            private const float Bonus = 0.15f;

            private static void Postfix(Agent __0, Agent __1, AttackTypeMask __2, float[] __3)
            {
                if (__3 == null || __2 != AttackTypeMask.Melee || __1 == null || !__1.IsHuman || __1.HasMount) return;
                if (!IsImmortal(__0)) return;
                __3[(int)DamageType.Physical] += Bonus;
                if (AntiInfantryLogged) return;
                AntiInfantryLogged = true;
                ModLog.Info("immortals: anti-infantry +" + (int)(Bonus * 100) + "% on " + __0.Character.StringId + " hitting " + __1.Character?.StringId);
            }
        }

        /// <summary> Flammable! : the fire part of a hit on a marked enemy is 25% larger. Done on the victim's resistance
        /// array (__4), not the extra damage array: TOR adds the extra damage array to the damage proportions, which
        /// would give every attacker a new 25% fire share (review 2026-12-11), while resistance only counts where the
        /// hit has fire in it (TOR lowers resistances[Fire] the same way). Only fire attacks gain: fire arrows,
        /// Blazing Beards, fire weapons and fire spells. </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORDamageHelper), nameof(TORDamageHelper.ApplyCareerPassives))]
        internal static class Flammable
        {
            private const float Bonus = 0.25f;

            private static void Postfix(Agent __0, Agent __1, float[] __4)
            {
                if (__4 == null || __1 == null || FlammableUntil.Count == 0) return;
                if (!FlammableUntil.TryGetValue(__1, out var until) || Mission.Current == null || Mission.Current.CurrentTime > until) return;
                __4[(int)DamageType.Fire] -= Bonus;
                if (FlammableLogged) return;
                FlammableLogged = true;
                ModLog.Info("wolfboyz: Flammable! +" + (int)(Bonus * 100) + "% fire on " + __1.Character?.StringId + " hit by " + __0?.Character?.StringId);
            }
        }

        /// <summary> Cowardly Despoilers: on TOR's extra damage array for the Wolfboy's flank and rear hits (an extra 20%
        /// of the hit as physical, as anti-infantry) and on his own physical resistance in melee (only counts where the
        /// hit is physical, as Flammable!). Flank or rear: the victim looks more than 70 degrees away from the
        /// attacker (cos 70 = 0.34). </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORDamageHelper), nameof(TORDamageHelper.ApplyCareerPassives))]
        internal static class CowardlyDespoilers
        {
            private const float Bonus = 0.20f;
            private const float Penalty = 0.10f;
            private const float FrontCos = 0.34f;

            private static void Postfix(Agent __0, Agent __1, AttackTypeMask __2, float[] __3, float[] __4)
            {
                try
                {
                    if (__0 == null || __1 == null || __3 == null || __4 == null) return;
                    if (IsWolfboy(__1) && __2 == AttackTypeMask.Melee) __4[(int)DamageType.Physical] -= Penalty;
                    if (!IsWolfboy(__0) || !__1.IsHuman) return;
                    var facing = __1.LookDirection.AsVec2;
                    var toAttacker = (__0.Position - __1.Position).AsVec2;
                    if (facing.LengthSquared < 1e-4f || toAttacker.LengthSquared < 1e-4f) return;
                    if (facing.Normalized().DotProduct(toAttacker.Normalized()) >= FrontCos) return;
                    __3[(int)DamageType.Physical] += Bonus;
                    if (DespoilersLogged) return;
                    DespoilersLogged = true;
                    ModLog.Info("wolfboyz: Cowardly Despoilers +" + (int)(Bonus * 100) + "% on " + __1.Character?.StringId + " hit from the flank or rear");
                }
                catch (System.Exception e)
                {
                    ModLog.Error("wolfboyz: Cowardly Despoilers: " + e.Message);
                }
            }
        }

        /// <summary> Undying Will: TOR's ApplyGeneralDamageModifiers is the last step of a weapon hit's damage ("Called last
        /// in the CalculateDamage chain"). The game rounds the result (Mission.GetAttackCollisionResults) and kills
        /// below 1 hit point (Agent.HandleBlow), so a blow is lethal when Health - round(damage) &lt; 1. A lethal blow
        /// on an Immortal who still has his will does no damage and raises him to Floor of his full health. Spells
        /// take another path (TOR's own damage call) and can still kill him. </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORAgentApplyDamageModel), nameof(TORAgentApplyDamageModel.ApplyGeneralDamageModifiers))]
        internal static class UndyingWill
        {
            private const float WardSeconds = 3f;
            private const float Floor = 0.15f;

            private static void Postfix(ref AttackInformation __0, ref float __result)
            {
                try
                {
                    if (__0.IsVictimAgentMount) return;
                    var victim = __0.VictimAgent;
                    if (victim == null || !victim.IsActive() || victim.Health - MathF.Round(__result) >= 1f || !IsImmortal(victim)) return;
                    if (UndyingUsed.Contains(victim)) return;
                    UndyingUsed.Add(victim);
                    __result = 0f;
                    victim.Health = MathF.Max(victim.Health, MathF.Max(1f, (float)System.Math.Floor(victim.HealthLimit * Floor)));
                    victim.ApplyStatusEffect("dz_undying_will", victim, WardSeconds, false);
                    if (UndyingSaves++ < 3) ModLog.Info("immortals: Undying Will saved " + victim.Character.StringId + " (" + UndyingSaves + " this battle)");
                }
                catch (System.Exception e)
                {
                    ModLog.Error("immortals: Undying Will: " + e.Message);
                }
            }
        }
    }

    /// <summary> The regiments' battle side: Suppressed! and Dig in! for the Granite Guard, the Immortals' Undying
    /// Will reset each battle, the Wolfboyz' Flammable! marks and Pelt of Wulfag. </summary>
    internal sealed class RegimentsMissionLogic : MissionLogic
    {
        private const float SuppressSeconds = 3f;
        private const float DigInInterval = 0.5f;
        private const float DigInSeconds = 1f;
        private const float StillSpeedSquared = 0.09f; // under 0.3 m/s

        private const float FlammableSeconds = 6f;
        private const float PeltInterval = 2f;
        private const float PeltRadiusSquared = 144f; // 12 m
        private const float PeltMoraleLoss = 1f;

        private readonly List<Agent> _granite = new();
        private readonly List<Agent> _wolfboyz = new();
        private float _sinceScan, _sincePelt;
        private bool _failed, _loggedSuppress, _loggedDigIn, _loggedMark, _loggedPelt, _peltFailed;

        public override void AfterStart()
        {
            Regiments.UndyingUsed.Clear();
            Regiments.UndyingSaves = 0;
            Regiments.AntiInfantryLogged = false;
            Regiments.FlammableUntil.Clear();
            Regiments.FlammableLogged = false;
            Regiments.DespoilersLogged = false;
        }

        protected override void OnEndMission()
        {
            Regiments.UndyingUsed.Clear();
            Regiments.FlammableUntil.Clear();
            _granite.Clear();
            _wolfboyz.Clear();
        }

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (Regiments.IsGranite(agent)) _granite.Add(agent);
            else if (Regiments.IsWolfboy(agent)) _wolfboyz.Add(agent);
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            _granite.Remove(affectedAgent);
            _wolfboyz.Remove(affectedAgent);
            Regiments.UndyingUsed.Remove(affectedAgent);
            Regiments.FlammableUntil.Remove(affectedAgent);
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_failed || affectedAgent == null || affectorAgent == null || affectedAgent == affectorAgent) return;
            // a horse archer's shot often hits the horse: TOR's damage model reads the rider as the victim, so mark him
            if (affectedAgent.IsMount) affectedAgent = affectedAgent.RiderAgent;
            if (affectedAgent == null) return;
            if (!affectedAgent.IsActive() || affectedAgent.Team == null || affectorAgent.Team == null || !affectedAgent.Team.IsEnemyOf(affectorAgent.Team)) return;
            if (Regiments.IsWolfboy(affectorAgent))
            {
                Regiments.FlammableUntil[affectedAgent] = Mission.CurrentTime + FlammableSeconds;
                if (!_loggedMark)
                {
                    _loggedMark = true;
                    ModLog.Info("wolfboyz: first enemy marked Flammable! this battle");
                }
                return;
            }
            if (!blow.IsMissile || !Regiments.IsGranite(affectorAgent)) return;
            try
            {
                affectedAgent.ApplyStatusEffect("dz_suppressed", affectorAgent, SuppressSeconds, false);
                if (!_loggedSuppress)
                {
                    _loggedSuppress = true;
                    ModLog.Info("granite guard: first enemy suppressed this battle");
                }
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("granite guard: Suppressed!: " + e.Message);
            }
        }

        public override void OnMissionTick(float dt)
        {
            Pelt(dt);
            if (_failed || _granite.Count == 0) return;
            _sinceScan += dt;
            if (_sinceScan < DigInInterval) return;
            _sinceScan = 0f;
            try
            {
                int dug = 0;
                foreach (var agent in _granite)
                {
                    if (!agent.IsActive() || agent.MovementVelocity.LengthSquared > StillSpeedSquared) continue;
                    agent.ApplyStatusEffect("dz_dig_in", agent, DigInSeconds, false);
                    dug++;
                }
                if (!_loggedDigIn && dug > 0)
                {
                    _loggedDigIn = true;
                    ModLog.Info("granite guard: " + dug + " dug in");
                }
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("granite guard: Dig in!: " + e.Message);
            }
        }

        /// <summary> Pelt of Wulfag: every 2 s, each enemy soldier within 12 m of a living Wolfboy loses 1 morale (once
        /// per pass, however many Wolfboyz are near him). </summary>
        private void Pelt(float dt)
        {
            if (_peltFailed || _wolfboyz.Count == 0) return;
            _sincePelt += dt;
            if (_sincePelt < PeltInterval) return;
            _sincePelt = 0f;
            try
            {
                var shaken = new HashSet<Agent>();
                foreach (var wolfboy in _wolfboyz)
                {
                    if (!wolfboy.IsActive() || wolfboy.Team == null) continue;
                    var at = wolfboy.Position;
                    foreach (var enemy in Mission.Agents)
                    {
                        if (!enemy.IsActive() || !enemy.IsHuman || enemy.Team == null || !enemy.Team.IsEnemyOf(wolfboy.Team)) continue;
                        if (enemy.Position.DistanceSquared(at) <= PeltRadiusSquared) shaken.Add(enemy);
                    }
                }
                foreach (var enemy in shaken) enemy.SetMorale(System.Math.Max(0f, enemy.GetMorale() - PeltMoraleLoss));
                if (!_loggedPelt && shaken.Count > 0)
                {
                    _loggedPelt = true;
                    ModLog.Info("wolfboyz: Pelt of Wulfag shakes " + shaken.Count + " enemies");
                }
            }
            catch (System.Exception e)
            {
                _peltFailed = true;
                ModLog.Error("wolfboyz: Pelt of Wulfag: " + e.Message);
            }
        }
    }
}
