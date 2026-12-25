// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Helpers;
using SandBox;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.Missions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// A machine stays in the camp where the game gives no mounts (review 2026-12-24, item 1.5: a machine of 150,000 denars died on a wall as one dwarf on
    /// foot): siege assaults and hideouts, for both sides, the player and lords, fought or simulated. HeldBack is the rule. Open battles keep them,
    /// sallies and attacks on a siege camp too. When the besieged raid the camp by night (SiegeAmbush), they ride, and the besiegers surprised in it are on foot.
    /// - Every battle, mission or simulation, draws its troops from the list MapEventSide.MakeReadyParty fills. Taken off that list (Ready), a machine
    ///   cannot enter, be hit, rout or be a casualty. The party's roster is not touched: it is as healthy, wounded or unpaid as before.
    /// - The numbers the game plans and ends such a battle by must not count it (Healthy, Regulars): otherwise a siege waits for a reinforcement that never
    ///   comes, and a side with nobody but a machine left never loses.
    /// - Where men are picked for a fight on foot, a machine is not offered (Strongest, Choice, LordsHall).
    /// - Three missions on foot have an ordinary battle on the map behind them: OnFootMission marks it.
    /// A party beaten in such a battle still loses its machine with everything else in its camp, as in the field.
    /// </summary>
    internal static class MachinesInCamp
    {
        // The player's last battle whose mission has no mounts (OnFootMission). Still marked after the mission: who has lost is worked out then.
        private static readonly WeakReference<MapEvent> OnFoot = new(null);
        private static readonly WeakReference<MapEvent> Told = new(null); // the last battle the player was told about
        private static string _message;                     // for the mission being loaded: shown once it runs (Tick)

        internal static bool HeldBack(MapEvent battle, BattleSideEnum side) =>
            battle != null && IronDaemonMissionLogic.Published
            && (battle.IsSiegeAssault || battle.IsHideoutBattle || battle.IsNavalMapEvent || battle.IsSiegeAmbush && side == BattleSideEnum.Attacker || OnFoot.TryGetTarget(out var marked) && battle == marked);

        /// <summary>Machines of a party that would fight if this were a field battle.</summary>
        internal static int Fit(TroopRoster roster)
        {
            int fit = 0;
            for (int i = 0; roster != null && i < roster.Count; i++)
                if (IronDaemonMissionLogic.IsMachineTroop(roster.GetCharacterAtIndex(i))) fit += roster.GetElementNumber(i) - roster.GetElementWoundedNumber(i);
            return fit;
        }

        /// <summary>How many of a party's healthy men the battle it is in must not count. In a hideout everyone who was not picked is healthy and
        /// in the camp, and the game counts them all: the machine with them.</summary>
        private static int Uncounted(PartyBase party)
        {
            var side = party?.MapEventSide;
            return side?.MapEvent == null || side.MapEvent.IsHideoutBattle || !HeldBack(side.MapEvent, side.MissionSide) ? 0 : Fit(party.MemberRoster);
        }

        /// <summary>One line, once per battle: at once for a simulated one, else when its mission runs.</summary>
        private static void Tell(MapEvent battle, bool mission)
        {
            if (Told.TryGetTarget(out var last) && last == battle) return;
            Told.SetTarget(battle);
            var machines = PartyBase.MainParty.MemberRoster.GetTroopRoster().Where(e => e.Number > e.WoundedNumber && IronDaemonMissionLogic.IsMachineTroop(e.Character)).ToList();
            if (machines.Count == 0) return;
            bool one = machines.Count == 1 && machines[0].Number - machines[0].WoundedNumber == 1;
            var text = MachineCampaignBehavior.Text(one ? "dz_machine_camp" : "dz_machines_camp").SetTextVariable("MACHINE", machines[0].Character.Name).ToString();
            if (mission) _message = text; else InformationManager.DisplayMessage(new InformationMessage(text));
        }

        /// <summary>From MachineSlotsMissionLogic, which is in every mission: messages sent while a mission loads are not seen.</summary>
        internal static void Tick(float time)
        {
            if (_message == null || time < 2f) return;
            InformationManager.DisplayMessage(new InformationMessage(_message));
            _message = null;
        }

        internal static void MissionEnded() => _message = null;

        [HarmonyPatch(typeof(MapEventSide), "MakeReadyParty")]
        internal static class Ready
        {
            private static AccessTools.FieldRef<MapEventSide, List<(FlattenedTroopRosterElement, MapEventParty, float)>> _list;

            private static void Postfix(MapEventSide __instance, MapEventParty battleParty, bool includePlayers)
            {
                try
                {
                    if (!HeldBack(__instance.MapEvent, __instance.MissionSide)) return;
                    _list ??= AccessTools.FieldRefAccess<MapEventSide, List<(FlattenedTroopRosterElement, MapEventParty, float)>>("_readyTroopsPriorityList");
                    int kept = _list(__instance).RemoveAll(t => t.Item2 == battleParty && IronDaemonMissionLogic.IsMachineTroop(t.Item1.Troop));
                    if (Fit(battleParty.Party.MemberRoster) <= 0) return;
                    if (kept > 0) ModLog.Info("machines: " + battleParty.Party.Name + ": " + kept + " stay in the camp, " + __instance.MapEvent.EventType + " as " + __instance.MissionSide);
                    if (battleParty.Party == PartyBase.MainParty) Tell(__instance.MapEvent, includePlayers);
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, kept in the camp: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(PartyBase), nameof(PartyBase.NumberOfHealthyMembers), MethodType.Getter)]
        internal static class Healthy
        {
            private static void Postfix(PartyBase __instance, ref int __result)
            {
                try { if (__result > 0 && __instance.MapEventSide != null) __result = Math.Max(0, __result - Uncounted(__instance)); }
                catch (Exception e) { ModLog.Error("machines, healthy men: " + e.Message); }
            }
        }

        // the one count that does not ask the party: is a beaten side strong enough to go on
        [HarmonyPatch(typeof(MapEventSide), nameof(MapEventSide.GetTotalHealthyTroopCountOfSide))]
        internal static class Regulars
        {
            private static void Postfix(MapEventSide __instance, ref int __result)
            {
                try { if (__result > 0) __result = Math.Max(0, __result - __instance.Parties.Sum(p => Uncounted(p.Party))); }
                catch (Exception e) { ModLog.Error("machines, healthy regulars: " + e.Message); }
            }
        }

        /// <summary>The game's pick for a hideout or a lord's hall, and TOR's for a troll cave: all fought on foot.</summary>
        [HarmonyPatch(typeof(MobilePartyHelper), nameof(MobilePartyHelper.GetStrongestAndPriorTroops), typeof(FlattenedTroopRoster), typeof(int), typeof(bool))]
        internal static class Strongest
        {
            private static void Prefix(ref FlattenedTroopRoster roster)
            {
                try
                {
                    if (!IronDaemonMissionLogic.Published || roster == null || !roster.Any(e => IronDaemonMissionLogic.IsMachineTroop(e.Troop))) return;
                    roster = new FlattenedTroopRoster(roster);
                    roster.RemoveIf(e => IronDaemonMissionLogic.IsMachineTroop(e.Troop));
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, the strongest men: " + e.Message);
                }
            }
        }

        /// <summary>The window in which the player picks men for the same fights: a machine's row is locked.</summary>
        [HarmonyPatch(typeof(MenuContext), nameof(MenuContext.OpenTroopSelection))]
        internal static class Choice
        {
            private static void Prefix(ref Func<CharacterObject, bool> canChangeStatusOfTroop)
            {
                if (!IronDaemonMissionLogic.Published || canChangeStatusOfTroop == null) return;
                var game = canChangeStatusOfTroop;
                canChangeStatusOfTroop = c => !IronDaemonMissionLogic.IsMachineTroop(c) && game(c);
            }
        }

        /// <summary>The defenders of a lord's hall.</summary>
        [HarmonyPatch(typeof(DefaultSiegeLordsHallFightModel), nameof(DefaultSiegeLordsHallFightModel.GetPriorityListForLordsHallFightMission))]
        internal static class LordsHall
        {
            private static void Postfix(FlattenedTroopRoster __result)
            {
                try { if (IronDaemonMissionLogic.Published) __result?.RemoveIf(e => IronDaemonMissionLogic.IsMachineTroop(e.Troop)); }
                catch (Exception e) { ModLog.Error("machines, a lord's hall: " + e.Message); }
            }
        }

        /// <summary>Fights in a town's streets, and TOR's graveyard: missions without mounts. The battle is marked before its troops are picked.</summary>
        [HarmonyPatch]
        internal static class OnFootMission
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(SandBoxMissions), nameof(SandBoxMissions.OpenBattleMissionWhileEnteringSettlement));
                yield return AccessTools.Method(typeof(SandBoxMissions), nameof(SandBoxMissions.OpenCombatMissionWithDialogue), new[] { typeof(MissionInitializerRecord), typeof(CharacterObject) });
                yield return AccessTools.Method(typeof(TorMissionManager), nameof(TorMissionManager.OpenGraveyardMission));
            }

            private static void Prefix() => OnFoot.SetTarget(MapEvent.PlayerMapEvent);
        }

        /// <summary>Is there anyone but the player himself and the machines who can be sent into such a battle?</summary>
        private static bool AnyoneToSend(IEnumerable<PartyBase> parties) => parties.Any(p => p.MemberRoster.GetTroopRoster().Any(e => e.Character != CharacterObject.PlayerCharacter
            && !IronDaemonMissionLogic.IsMachineTroop(e.Character) && (e.Character.IsHero ? !e.Character.HeroObject.IsWounded : e.Number > e.WoundedNumber)));

        /// <summary>"Send troops" is not offered when only the player himself and his machines could go: nobody would, and that is a defeat.</summary>
        [HarmonyPatch(typeof(MenuHelper), nameof(MenuHelper.EncounterOrderAttackCondition))]
        internal static class SendTroops
        {
            private static void Postfix(ref bool __result)
            {
                try
                {
                    var side = PartyBase.MainParty?.MapEventSide;
                    if (!__result || side == null || !HeldBack(side.MapEvent, side.MissionSide) || side.Parties.Sum(p => Fit(p.Party.MemberRoster)) == 0) return;
                    __result = AnyoneToSend(side.Parties.Select(p => p.Party));
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, sending troops: " + e.Message);
                }
            }
        }

        /// <summary>The same in the besieger's own menu, which does not ask the condition above. There is no battle yet: the parties the game asks there, and
        /// its own words for nobody to send.</summary>
        [HarmonyPatch(typeof(SiegeEventCampaignBehavior), "game_menu_siege_strategies_order_assault_on_condition")]
        internal static class OrderAssault
        {
            private static void Postfix(bool __result, MenuCallbackArgs args)
            {
                try
                {
                    if (!__result || !args.IsEnabled || !IronDaemonMissionLogic.Published) return;
                    var main = MobileParty.MainParty;
                    var parties = new List<PartyBase> { main.Party };
                    if (main.Army?.LeaderParty == main) parties.AddRange(main.AttachedParties.Select(p => p.Party));
                    if (AnyoneToSend(parties)) return;
                    args.IsEnabled = false;
                    args.Tooltip = new TextObject("{=ao9bhAhf}You are not leading any troops");
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, ordering an assault: " + e.Message);
                }
            }
        }
    }
}
