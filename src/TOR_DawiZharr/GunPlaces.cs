// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.BattleMechanics.AI.CastingAI.AgentCastingBehavior;
using TOR_Core.BattleMechanics.AI.CommonAIFunctions;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// What a gun of ours needs before it is set down (design review 2026-12-24, 2.2 and 2.5). TOR takes one war machine place for each gun
    /// and asks after nothing else.
    /// - Places: the Dreadquake Mortar takes two (OurGuns), every other gun one, a machine one (MachineCampaign.cs). The Forge asks before it
    ///   sells (Taken, TaskmasterBehavior).
    /// - Crew: an AI lord sets a gun down only if his team has its least crew beyond that of the guns already down, and, if he is a dwarf, one
    ///   engineer more than guns: Gun-Slaves and Ogre Loaders may not aim. Heroes do not count: the lord himself is ArtilleryCrew.
    ///   The player is never refused for crew.
    /// - A gun he cannot set down he leaves behind, for want of places at once, for want of crew after Patience seconds: TOR's gun tactic
    ///   holds the whole army back as long as a gun is left to place.
    /// </summary>
    internal static class GunPlaces
    {
        private const float Patience = 60f;
        private const int TorCrew = 2;   // a gun of TOR's: gunner and loader

        /// <summary>War machine places a party's guns and machines take.</summary>
        internal static int Taken(MobileParty party) =>
            party.GetArtilleryItems().Sum(e => e.Amount * (OurGuns.OfItem(e.EquipmentElement.Item.StringId)?.Places ?? 1))
            + MachineCampaignBehavior.Machines(party.MemberRoster);

        private sealed class Tally
        {
            public int Men, Guns;             // the least crews of the guns set down, and their number; a gun lost still counts
            public int Crew, Aimers;          // on the field, counted once a second
            public float CountedAt = -1000f;
        }

        private sealed class Since
        {
            public float Time;
        }

        // by team and by gun, and gone with them
        private static readonly ConditionalWeakTable<Team, Tally> Tallies = new();
        private static readonly ConditionalWeakTable<ItemBoundAbility, Since> Refused = new();

        private static bool EnoughCrew(Agent caster, GunSpec spec)
        {
            var tally = Tallies.GetOrCreateValue(caster.Team);
            float now = Mission.Current.CurrentTime;
            if (now - tally.CountedAt >= 1f)
            {
                tally.CountedAt = now;
                tally.Crew = tally.Aimers = 0;
                foreach (var man in caster.Team.ActiveAgents)
                {
                    if (man.IsHero || !man.IsAIControlled || !man.HasAttribute(DawiZharrArtilleryBehavior.CrewAttribute)) continue;
                    tally.Crew++;
                    if (!GunSlaveMissionLogic.IsGunSlave(man)) tally.Aimers++;
                }
            }
            // the slave revolt's cannon has a crew of orcs only, who may aim it (GunSlaves.cs)
            return tally.Crew >= tally.Men + spec.MinCrew && (!DawiZharrRace.IsDwarf(caster.Character) || tally.Aimers > tally.Guns);
        }

        /// <summary>A gun is set down, by anyone: TOR has taken one place for it; here the second, and its crew is spoken for.</summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(AbilityManagerMissionLogic), "OnCastComplete")]
        internal static class Placed
        {
            private static void Postfix(AbilityManagerMissionLogic __instance, Ability ability, Agent agent)
            {
                try
                {
                    if (!(ability is ItemBoundAbility) || agent?.Team == null || ability.StringID == "AnvilOfDoomSpawner"
                        || ability.Template.AbilityEffectType != AbilityEffectType.ArtilleryPlacement) return;
                    var spec = OurGuns.OfAbility(ability.StringID);
                    var tally = Tallies.GetOrCreateValue(agent.Team);
                    tally.Men += spec?.MinCrew ?? TorCrew;
                    tally.Guns++;
                    int more = (spec?.Places ?? 1) - 1;
                    if (more <= 0) return;
                    var slots = MachineSlotsMissionLogic.Slots(__instance);
                    if (slots == null || !slots.TryGetValue(agent.Team, out var left)) return;
                    slots[agent.Team] = Math.Max(0, left - more);
                    ModLog.Info("artillery: the " + spec.Name + " takes " + spec.Places + " places, " + slots[agent.Team] + " left");
                }
                catch (Exception e)
                {
                    ModLog.Error("gun places, a gun set down: " + e.Message);
                }
            }
        }

        /// <summary>Asked for the player's button and before every cast.</summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(ItemBoundAbility), nameof(ItemBoundAbility.IsDisabled))]
        internal static class Refusal
        {
            private static void Postfix(ItemBoundAbility __instance, Agent casterAgent, ref TextObject disabledReason, ref bool __result)
            {
                if (__result || casterAgent?.Team == null) return;
                try
                {
                    var spec = OurGuns.OfAbility(__instance.StringID);
                    if (spec == null) return;
                    if (Mission.Current.GetArtillerySlotsLeftForTeam(casterAgent.Team) < spec.Places)
                    {
                        disabledReason = new TextObject("{=dz_gun_two_places}The {GUN} takes two places for war machines; you have one left.").SetTextVariable("GUN", spec.Name);
                        __result = true;
                    }
                    else if (casterAgent.IsAIControlled && !EnoughCrew(casterAgent, spec))
                    {
                        disabledReason = new TextObject("{=!}too few crew");
                        __result = true;
                    }
                }
                catch (Exception e)
                {
                    ModLog.Error("gun places, before a gun is set down: " + e.Message);
                }
            }
        }

        /// <summary>An AI lord weighs up his guns, every 3 s once TOR's tactic has found them a place: one he cannot set down is worth nothing, so he
        /// turns to the next, and in the end leaves it behind.</summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(ArtilleryPlacementCastingBehavior), nameof(ArtilleryPlacementCastingBehavior.CalculateUtility), new Type[0])]
        internal static class Choice
        {
            private static void Postfix(ArtilleryPlacementCastingBehavior __instance, ref List<BehaviorOption> __result)
            {
                try
                {
                    var spec = OurGuns.OfAbility(__instance.AbilityTemplate?.StringID);
                    var agent = __instance.Agent;
                    if (spec == null || agent?.Team == null || __result == null || __result.Count == 0) return;
                    var gun = agent.GetComponent<AbilityComponent>()?.KnownAbilitySystem.OfType<ItemBoundAbility>().FirstOrDefault(a => a.StringID == spec.Ability);
                    if (gun == null || gun.GetRemainingCharges() <= 0) return;
                    bool places = Mission.Current.GetArtillerySlotsLeftForTeam(agent.Team) >= spec.Places;
                    if (places && EnoughCrew(agent, spec))
                    {
                        Refused.Remove(gun);
                        return;
                    }
                    float now = Mission.Current.CurrentTime;
                    if (!Refused.TryGetValue(gun, out var since)) Refused.Add(gun, since = new Since { Time = now });
                    // a target of its own: the lord's other guns and the tactic share the one TOR gave it
                    var at = __instance.CurrentTarget;
                    __result = new List<BehaviorOption>
                    {
                        new BehaviorOption { Behavior = __instance, Target = new Target { TacticalPosition = at.TacticalPosition, Formation = at.Formation, UtilityValue = 0f } },
                    };
                    if (places && now - since.Time <= Patience) return;
                    gun.SetChargeNum(0);
                    ModLog.Info("artillery: " + agent.Name + " leaves the " + spec.Name + " behind: " + (places ? "too few crew" : "no places left"));
                }
                catch (Exception e)
                {
                    ModLog.Error("gun places, an AI lord's choice: " + e.Message);
                }
            }
        }
    }
}
