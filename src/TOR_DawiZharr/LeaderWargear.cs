// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.Extensions;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The clan leaders' unique wargear (Anders 2026-12-21; docs/BACKLOG.md "Unique wargear for the three clan
    /// leaders"): TW:WH3's items on TOR's scale. Items: dz_items/dz_unique_wargear.xml. What TOR's item traits do
    /// (extra damage, armour penetration, resistances and ward saves, skills, Winds, party speed) is in
    /// dz_custom_xmls/dz_itemtraits.xml; this is the rest. Each effect follows the item, not the hero: whoever has
    /// it in battle gets it, and the campaign bonuses go to the party or fiefs of the hero carrying it.
    /// - The Obsidian Axe: a hit with it sunders (dz_obsidian_sundered: 10% more physical damage taken, 5 s); a kill
    ///   with it gives dz_obsidian_axe_kill (+3% melee damage, 2 minutes), up to 10.
    /// - Chaos Runeshield: dz_runeshield_missile (15% less ranged damage) while carried; allies within 20 m of its
    ///   bearer take no status effect from an enemy (RuneshieldImmunity); the bearer's party heals 15% faster.
    /// - Armour of Gazrakh: once a battle, when a hit leaves the wearer below 60% health, for 20 s each hit taken
    ///   adds dz_gazrakh_stack (3% less damage), up to 10.
    /// - Pauldrons of the Black Fortress, with the Hellshard Amulet: every soldier of the bearer's party in the
    ///   battle gets dz_hellshard_ward (5% ward save).
    /// - Daemonspite Crucible, the burning wand (the Graven Sceptre until 2026-12-23): the bearer's party +5 morale.
    /// - Axe of Azgorh, with the Graven Sceptre's powers (Anders 2026-12-23): with an enemy within 3 m, every 60 s, 20 s of dz_graven_runes_dmg (+20% melee) and
    ///   dz_graven_runes_magic (+10% magic); towns and castles of a clan led by its bearer +1 loyalty and +1
    ///   security a day.
    /// - The Black Hammer of Hashut: with 3 or more enemies within 10 m, every 60 s (40 s with the Stone Mantle, the
    ///   set's -33% cooldown), they become Flammable for 20 s (Regiments.FlammableUntil: 25% more fire damage taken).
    /// - Stone Mantle (the hull of Astragoth's walker): each hit taken adds dz_stone_mantle_res (+3% physical resistance) and dz_stone_mantle_speed
    ///   (+1% speed) for 20 s, up to 10.
    /// The abilities fire on their own, for the player's hero too, should he ever carry one.
    /// </summary>
    internal static class LeaderWargear
    {
        public const string ObsidianAxe = "tor_cd_unique_obsidian_axe";
        public const string Runeshield = "tor_cd_unique_chaos_runeshield";
        public const string Gazrakh = "tor_cd_unique_armour_of_gazrakh";
        public const string HellshardPauldrons = "tor_cd_unique_drazhoath_pauldrons";
        public const string Crucible = "tor_cd_unique_daemonspite_crucible";
        public const string Azgorh = "tor_cd_unique_axe_of_azgorh";
        public const string BlackHammer = "tor_cd_unique_black_hammer_of_hashut";

        public static bool Carries(Hero hero, string itemId)
        {
            var eq = hero?.BattleEquipment;
            if (eq == null) return false;
            for (var i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumEquipmentSetSlots; i++)
                if (eq[i].Item?.StringId == itemId) return true;
            return false;
        }

        public static bool Has(Agent agent, string itemId)
        {
            if (agent == null) return false;
            for (var i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                if (agent.Equipment[i].Item?.StringId == itemId) return true;
            var spawn = agent.SpawnEquipment;
            if (spawn == null) return false;
            for (var i = EquipmentIndex.ArmorItemBeginSlot; i < EquipmentIndex.ArmorItemEndSlot; i++)
                if (spawn[i].Item?.StringId == itemId) return true;
            return false;
        }

        public static Hero LeaderOf(PartyBase party) => party?.LeaderHero;

        // ---- campaign bonuses ----

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORPartyHealingModel), nameof(TORPartyHealingModel.GetDailyHealingForRegulars))]
        internal static class RuneshieldHealingRegulars
        {
            private static void Postfix(PartyBase party, bool isPrisoners, ref ExplainedNumber __result)
            {
                if (!isPrisoners && Carries(LeaderOf(party), Runeshield))
                    __result.AddFactor(0.15f, new TextObject("{=dz_unique_chaos_runeshield}Chaos Runeshield"));
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORPartyHealingModel), nameof(TORPartyHealingModel.GetDailyHealingHpForHeroes))]
        internal static class RuneshieldHealingHeroes
        {
            private static void Postfix(PartyBase party, bool isPrisoners, ref ExplainedNumber __result)
            {
                if (!isPrisoners && Carries(LeaderOf(party), Runeshield))
                    __result.AddFactor(0.15f, new TextObject("{=dz_unique_chaos_runeshield}Chaos Runeshield"));
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORPartyMoraleModel), nameof(TORPartyMoraleModel.GetEffectivePartyMorale))]
        internal static class CrucibleMorale
        {
            private static void Postfix(MobileParty mobileParty, ref ExplainedNumber __result)
            {
                if (Carries(mobileParty?.LeaderHero, Crucible))
                    __result.Add(5f, new TextObject("{=dz_unique_daemonspite_crucible}Daemonspite Crucible"));
            }
        }

        private static bool AzgorhFief(Town town)
        {
            var leader = town?.Settlement?.OwnerClan?.Leader;
            return leader != null && leader.IsAlive && Carries(leader, Azgorh);
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORSettlementLoyaltyModel), nameof(TORSettlementLoyaltyModel.CalculateLoyaltyChange))]
        internal static class AzgorhLoyalty
        {
            private static void Postfix(Town town, ref ExplainedNumber __result)
            {
                if (AzgorhFief(town)) __result.Add(1f, new TextObject("{=dz_unique_axe_of_azgorh}Axe of Azgorh"));
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(DefaultSettlementSecurityModel), nameof(DefaultSettlementSecurityModel.CalculateSecurityChange))]
        internal static class AzgorhSecurity
        {
            private static void Postfix(Town town, ref ExplainedNumber __result)
            {
                if (AzgorhFief(town)) __result.Add(1f, new TextObject("{=dz_unique_axe_of_azgorh}Axe of Azgorh"));
            }
        }

        // ---- Chaos Runeshield: allies near its bearer take no status effect from an enemy ----

        /// <summary> Living Runeshield bearers this battle (LeaderWargearMissionLogic keeps it). </summary>
        internal static readonly List<Agent> RuneshieldBearers = new();
        public const float RuneshieldRadius = 20f;
        internal static bool ImmunityLogged;

        [PatchAtGameStart]
        [HarmonyPatch(typeof(StatusEffectComponent), nameof(StatusEffectComponent.RunStatusEffect))]
        internal static class RuneshieldImmunity
        {
            private static bool Prefix(Agent ___Agent, string effectId, Agent applierAgent)
            {
                if (RuneshieldBearers.Count == 0 || applierAgent == null) return true;
                var target = ___Agent; // AgentComponent's protected field
                if (target == null || target.Team == null || applierAgent.Team == null || !applierAgent.Team.IsEnemyOf(target.Team)) return true;
                var p = target.Position;
                foreach (var bearer in RuneshieldBearers)
                {
                    if (!bearer.IsActive() || bearer.Team == null || bearer.Team.IsEnemyOf(target.Team)) continue;
                    if (bearer.Position.DistanceSquared(p) > RuneshieldRadius * RuneshieldRadius) continue;
                    if (!ImmunityLogged)
                    {
                        ImmunityLogged = true;
                        ModLog.Info("wargear: Chaos Runeshield turns " + effectId + " from " + applierAgent.Character?.StringId + " off " + target.Character?.StringId);
                    }
                    return false;
                }
                return true;
            }
        }
    }

    /// <summary> The battle side of LeaderWargear (see there). </summary>
    internal sealed class LeaderWargearMissionLogic : MissionLogic
    {
        private const float Scan = 1f;
        private const float SunderSeconds = 5f;
        private const float KillSeconds = 120f;
        private const int KillStacks = 10;
        private const float GazrakhBelow = 0.6f;
        private const float GazrakhWindow = 20f;
        private const int GazrakhStacks = 10;
        private const float MantleSeconds = 20f;
        private const int MantleStacks = 10;
        private const float AzgorhReach = 3f, AzgorhCooldown = 60f, AzgorhSeconds = 20f;
        private const float HammerRadius = 10f, HammerCooldown = 60f, HammerCooldownSet = 40f, HammerSeconds = 20f;
        private const int HammerMinEnemies = 3;

        private sealed class Bearer
        {
            public bool Axe, Shield, Gazrakh, Azgorh, Hammer, Mantle;
            public bool GazrakhUsed;
            public float GazrakhUntil = -1f, AzgorhReady, HammerReady;
        }

        private readonly Dictionary<Agent, Bearer> _bearers = new();
        private readonly HashSet<Agent> _hellshard = new();
        private readonly HashSet<string> _logged = new();
        private float _since;
        private bool _failed;

        private void Log(string what)
        {
            if (_logged.Add(what)) ModLog.Info("wargear: " + what);
        }

        public override void AfterStart()
        {
            LeaderWargear.RuneshieldBearers.Clear();
            LeaderWargear.ImmunityLogged = false;
        }

        protected override void OnEndMission()
        {
            LeaderWargear.RuneshieldBearers.Clear();
            _bearers.Clear();
            _hellshard.Clear();
        }

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (_failed || agent == null || !agent.IsHuman) return;
            try
            {
                var b = new Bearer
                {
                    Axe = LeaderWargear.Has(agent, LeaderWargear.ObsidianAxe),
                    Shield = LeaderWargear.Has(agent, LeaderWargear.Runeshield),
                    Gazrakh = LeaderWargear.Has(agent, LeaderWargear.Gazrakh),
                    Azgorh = LeaderWargear.Has(agent, LeaderWargear.Azgorh),
                    Hammer = LeaderWargear.Has(agent, LeaderWargear.BlackHammer),
                    Mantle = LeaderWargear.Has(agent, AstragothWalker.Hull),
                };
                if (b.Axe || b.Shield || b.Gazrakh || b.Azgorh || b.Hammer || b.Mantle)
                {
                    _bearers[agent] = b;
                    if (b.Shield) LeaderWargear.RuneshieldBearers.Add(agent);
                    Log(agent.Character?.StringId + " in battle with his wargear");
                }
                // the Hellshard Amulet: every soldier of a party whose leader wears the pauldrons
                if (agent.Origin?.BattleCombatant is PartyBase party && LeaderWargear.Carries(party.LeaderHero, LeaderWargear.HellshardPauldrons))
                    _hellshard.Add(agent);
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("wargear: " + e);
            }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (_failed) return;
            try
            {
                _hellshard.Remove(affectedAgent);
                _bearers.Remove(affectedAgent);
                LeaderWargear.RuneshieldBearers.Remove(affectedAgent);
                if (affectorAgent == null || affectorAgent == affectedAgent || !affectorAgent.IsActive()) return;
                if (agentState != AgentState.Killed && agentState != AgentState.Unconscious) return;
                if (!_bearers.TryGetValue(affectorAgent, out var b) || !b.Axe) return;
                if (affectorAgent.WieldedWeapon.Item?.StringId != LeaderWargear.ObsidianAxe) return;
                if (affectorAgent.GetComponent<StatusEffectComponent>()?.GetActiveEffectCount("dz_obsidian_axe_kill") >= KillStacks) return;
                affectorAgent.ApplyStatusEffect("dz_obsidian_axe_kill", affectorAgent, KillSeconds, false, false, true);
                Log("The Obsidian Axe: a kill feeds it");
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("wargear: " + e);
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_failed || affectedAgent == null || affectorAgent == null || affectedAgent == affectorAgent) return;
            if (affectedAgent.Team == null || affectorAgent.Team == null || !affectedAgent.Team.IsEnemyOf(affectorAgent.Team)) return;
            try
            {
                float now = Mission.CurrentTime;
                if (affectedAgent.IsActive() && affectorWeapon.Item?.StringId == LeaderWargear.ObsidianAxe)
                {
                    affectedAgent.ApplyStatusEffect("dz_obsidian_sundered", affectorAgent, SunderSeconds, false);
                    Log("The Obsidian Axe sunders");
                }
                if (!affectedAgent.IsActive() || !_bearers.TryGetValue(affectedAgent, out var b)) return;
                var effects = affectedAgent.GetComponent<StatusEffectComponent>();
                if (effects == null) return;
                if (b.Gazrakh)
                {
                    if (!b.GazrakhUsed && affectedAgent.Health < affectedAgent.HealthLimit * GazrakhBelow)
                    {
                        b.GazrakhUsed = true;
                        b.GazrakhUntil = now + GazrakhWindow;
                        Log("Armour of Gazrakh wakes");
                    }
                    if (now <= b.GazrakhUntil && effects.GetActiveEffectCount("dz_gazrakh_stack") < GazrakhStacks)
                        affectedAgent.ApplyStatusEffect("dz_gazrakh_stack", affectedAgent, b.GazrakhUntil - now, false, false, true);
                }
                if (b.Mantle && effects.GetActiveEffectCount("dz_stone_mantle_res") < MantleStacks)
                {
                    affectedAgent.ApplyStatusEffect("dz_stone_mantle_res", affectedAgent, MantleSeconds, false, false, true);
                    affectedAgent.ApplyStatusEffect("dz_stone_mantle_speed", affectedAgent, MantleSeconds, false, false, true);
                    Log("Stone Mantle hardens");
                }
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("wargear: " + e);
            }
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed) return;
            _since += dt;
            if (_since < Scan) return;
            _since = 0f;
            float now = Mission.CurrentTime;
            try
            {
                foreach (var agent in _hellshard)
                    if (agent.IsActive()) agent.ApplyStatusEffect("dz_hellshard_ward", agent, Scan * 2f, false);
                if (_hellshard.Count > 0) Log("Hellshard Amulet wards " + _hellshard.Count);

                foreach (var pair in _bearers.ToList())
                {
                    var agent = pair.Key;
                    var b = pair.Value;
                    if (!agent.IsActive()) continue;
                    if (b.Shield) agent.ApplyStatusEffect("dz_runeshield_missile", agent, Scan * 2f, false);
                    if (agent.IsRunningAway) continue;
                    if (b.Azgorh && now >= b.AzgorhReady && Careers.Keystones.EnemiesNear(agent, AzgorhReach).Count > 0)
                    {
                        b.AzgorhReady = now + AzgorhCooldown;
                        agent.ApplyStatusEffect("dz_graven_runes_dmg", agent, AzgorhSeconds, false);
                        agent.ApplyStatusEffect("dz_graven_runes_magic", agent, AzgorhSeconds, false);
                        Log("Axe of Azgorh, Graven Runes: " + agent.Character?.StringId);
                    }
                    if (b.Hammer && now >= b.HammerReady)
                    {
                        var foes = Careers.Keystones.EnemiesNear(agent, HammerRadius);
                        if (foes.Count >= HammerMinEnemies)
                        {
                            b.HammerReady = now + (b.Mantle ? HammerCooldownSet : HammerCooldown);
                            foreach (var foe in foes) Regiments.FlammableUntil[foe] = now + HammerSeconds;
                            Log("Black Hammer of Hashut: " + foes.Count + " Flammable");
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("wargear: " + e);
            }
        }
    }
}
