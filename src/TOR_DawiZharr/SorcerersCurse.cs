// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.AbilitySystem.Spells;
using TOR_Core.Extensions;
using TOR_Core.Models;

namespace TOR_DawiZharr.Careers
{
    /// <summary>
    /// The sorcerer's curse (Anders 2026-12-10: "develop the sorcerers curse more each cast as ability to reduce max
    /// HP and slow the sorcerer. slowly disappears after the battle"). A Daemonsmith's magic turns flesh to stone:
    /// each spell the player casts adds stacks by the Winds it cost (one per 10, at least one), Killing Fire adds
    /// KillingFireStacks, at most MaxStacks. Each stack costs HealthPerStack of the hero's battle hitpoints and
    /// SpeedPerStack of their speed, at once and in later battles, and adds FirePowerPerStack to their fire spells
    /// (review 2026-12-10: a trade, not only a penalty). Outside battle the stone recedes, DecayPerDay
    /// stacks a day. Kept in the save (_dzStoneCurse).
    /// Rebalanced after review 2026-12-10: one stack per cast reached the maximum in one battle and 2 a day could
    /// not wear it down; Killing Fire, the strongest ability, cost nothing.
    /// </summary>
    internal sealed class SorcerersCurseBehavior : CampaignBehaviorBase
    {
        public const int MaxStacks = 20;
        public const float HealthPerStack = 0.015f; // 30% at most
        public const float SpeedPerStack = 0.01f;   // 20% at most
        public const int KillingFireStacks = 2;
        public const float FirePowerPerStack = 0.01f; // the trade: +20% fire spell damage at most
        private const float DecayPerDay = 4f;

        private float _stacks;

        public static SorcerersCurseBehavior Current => Campaign.Current?.GetCampaignBehavior<SorcerersCurseBehavior>();
        public static int Stacks => (int)Math.Ceiling(Current?._stacks ?? 0f);

        public static bool Applies(Hero hero) => hero != null && hero == Hero.MainHero && hero.GetCareer() == DawiZharrCareers.Daemonsmith;

        public static int AddStacks(int count)
        {
            var self = Current;
            if (self == null || count <= 0) return Stacks;
            self._stacks = Math.Min(MaxStacks, self._stacks + count);
            return Stacks;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () =>
            {
                if (_stacks <= 0f) return;
                _stacks = Math.Max(0f, _stacks - DecayPerDay);
                if (_stacks <= 0f) InformationManager.DisplayMessage(new InformationMessage(
                    new TaleWorlds.Localization.TextObject("{=dz_curse_gone}The stone has left your limbs, for now.").ToString()));
            });
        }

        public override void SyncData(IDataStore dataStore) => dataStore.SyncData("_dzStoneCurse", ref _stacks);
    }

    /// <summary>
    /// The curse in battle (field battles and sieges only, not towns, taverns or arenas): applied to the player's
    /// agent when it spawns and after each cast. Hitpoints through HealthLimit; speed through TOR's agent stat model
    /// (SpeedFactor below), the way TOR's own slows work, so it also slows a player-steered agent.
    /// </summary>
    internal sealed class SorcerersCurseMissionLogic : MissionLogic
    {
        /// <summary>The cursed agent and its speed factor, read by the stat model postfix.</summary>
        internal static Agent CursedAgent;
        internal static float SpeedFactor = 1f;

        private Agent _agent;
        private bool _cursed; // a battle where the curse applied: the after-battle line is for those only (review 2026-12-12)
        private float _baseHealthLimit;
        private readonly HashSet<Ability> _watched = new();
        private bool _failed;

        private static bool IsBattle(Mission mission) =>
            mission != null && (mission.IsFieldBattle || mission.IsSiegeBattle || mission.IsSallyOutBattle);

        public override void OnMissionTick(float dt)
        {
            if (_failed) return;
            try
            {
                var agent = Mission.Current?.MainAgent;
                if (agent == null || !agent.IsActive() || agent == _agent) return;
                _agent = agent;
                if (!IsBattle(Mission) || !SorcerersCurseBehavior.Applies(agent.GetHero())) return;
                _cursed = true;
                _baseHealthLimit = agent.HealthLimit;
                var component = agent.GetComponent<AbilityComponent>();
                if (component != null)
                {
                    foreach (var ability in component.KnownAbilitySystem)
                        if (ability is Spell && _watched.Add(ability)) ability.OnCastComplete += OnCast;
                    var career = component.CareerAbility;
                    if (career != null && career.StringID == CareerAbilities.KillingFireAbility && _watched.Add(career))
                        career.OnCastComplete += OnKillingFire;
                }
                Apply(agent, SorcerersCurseBehavior.Stacks > 0);
            }
            catch (Exception e)
            {
                _failed = true;
                ModLog.Error("sorcerer's curse: " + e.Message);
            }
        }

        private void OnCast(Ability ability) =>
            Add(Math.Max(1, (ability?.Template?.WindsOfMagicCost ?? 0) / 10));

        private void OnKillingFire(Ability ability) => Add(SorcerersCurseBehavior.KillingFireStacks);

        private void Add(int count)
        {
            try
            {
                if (_agent == null || !_agent.IsActive()) return;
                int before = SorcerersCurseBehavior.Stacks;
                int now = SorcerersCurseBehavior.AddStacks(count);
                if (now != before) Apply(_agent, now / 5 != before / 5 || now == SorcerersCurseBehavior.MaxStacks);
            }
            catch (Exception e)
            {
                ModLog.Error("sorcerer's curse: " + e.Message);
            }
        }

        private void Apply(Agent agent, bool tell)
        {
            int stacks = SorcerersCurseBehavior.Stacks;
            if (stacks <= 0) return;
            float health = 1f - stacks * SorcerersCurseBehavior.HealthPerStack;
            float speed = 1f - stacks * SorcerersCurseBehavior.SpeedPerStack;
            agent.HealthLimit = Math.Max(1f, _baseHealthLimit * health);
            if (agent.Health > agent.HealthLimit) agent.Health = agent.HealthLimit;
            CursedAgent = agent;
            SpeedFactor = speed;
            agent.UpdateAgentProperties(); // runs the stat model, which applies SpeedFactor
            if (tell)
                InformationManager.DisplayMessage(new InformationMessage(
                    $"The curse of stone creeps through you: -{(int)Math.Round((1f - health) * 100f)}% hitpoints, -{(int)Math.Round((1f - speed) * 100f)}% speed, +{stacks}% fire spell damage.",
                    Color.FromUint(0xFFB08060)));
        }

        protected override void OnEndMission()
        {
            foreach (var ability in _watched)
            {
                ability.OnCastComplete -= OnCast;
                ability.OnCastComplete -= OnKillingFire;
            }
            _watched.Clear();
            CursedAgent = null;
            SpeedFactor = 1f;
            if (_cursed && _agent != null && SorcerersCurseBehavior.Stacks > 0 && SorcerersCurseBehavior.Applies(_agent.GetHero()))
            {
                ModLog.Info("sorcerer's curse: " + SorcerersCurseBehavior.Stacks + " stacks after the battle");
                InformationManager.DisplayMessage(new InformationMessage(
                    $"The curse of stone holds {SorcerersCurseBehavior.Stacks} of {SorcerersCurseBehavior.MaxStacks} marks on you; it recedes a little each day.",
                    Color.FromUint(0xFFB08060)));
            }
        }
    }

    /// <summary>
    /// The curse's reward: the cursed hero's fire spells and abilities hit FirePowerPerStack harder per stack. TOR's
    /// TORAbilityModel.CalculateAbilityDamage (at 2af0872, in the installed DLL) gives every spell's damage per victim
    /// with the caster known. Parameters by position.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TORAbilityModel), nameof(TORAbilityModel.CalculateAbilityDamage))]
    internal static class SorcerersCurseFirePower
    {
        private static void Postfix(Agent __0, TOR_Core.BattleMechanics.DamageSystem.DamageType __3, ref int __result)
        {
            if (__result <= 0 || __0 == null || __0 != SorcerersCurseMissionLogic.CursedAgent) return;
            if (__3 != TOR_Core.BattleMechanics.DamageSystem.DamageType.Fire) return;
            __result = (int)Math.Round(__result * (1f + SorcerersCurseBehavior.Stacks * SorcerersCurseBehavior.FirePowerPerStack));
        }
    }

    /// <summary>The curse's slow, applied in TOR's agent stat model after TOR's own speed changes.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TORAgentStatCalculateModel), nameof(TORAgentStatCalculateModel.UpdateAgentStats))]
    internal static class SorcerersCurseSpeed
    {
        private static void Postfix(Agent __0, AgentDrivenProperties __1)
        {
            var cursed = SorcerersCurseMissionLogic.CursedAgent;
            if (cursed == null || __0 != cursed || __1 == null) return;
            float f = SorcerersCurseMissionLogic.SpeedFactor;
            __1.MaxSpeedMultiplier *= f;
            __1.CombatMaxSpeedMultiplier *= f;
        }
    }
}
