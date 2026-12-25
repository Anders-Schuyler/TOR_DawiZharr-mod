// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Slave raids (backlog 2026-12-14; Anders: "build slave raids"): a Dawi-Zharr player may round up a village's
    /// people as captives instead of pressing its men into service. The choice rides on the game's own "force the
    /// peasants to give volunteers" action, so the same rules hold: the same honour check and 10-day cooldown, the
    /// same warning if not at war, and a fight with the militia if they resist. Only the end differs: villagers taken
    /// as prisoners, twice as many as the volunteers would be (hearth / 15, rounded up), and each captive costs the
    /// village one hearth, so a village the realm means to keep is still worth having. The captives feed the Forge,
    /// the mines, Hashut's altar and the Slave Levy Edict.
    /// How: our menu option sets the village it was picked in, then runs the game's own consequence; the game's
    /// success consequence (village_force_volunteers_ended_successfully_on_consequence) is replaced while that village
    /// is set. Picking the game's own volunteers option clears it.
    /// </summary>
    internal sealed class SlaveRaidsBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents() =>
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, starter =>
            {
                try { SlaveRaids.AddMenu(starter); }
                catch (Exception e) { ModLog.Error("slave raids: menu: " + e.Message); }
            });

        public override void SyncData(IDataStore dataStore) { }
    }

    internal static class SlaveRaids
    {
        public const float HearthPerCaptive = 15f;
        public const float HearthLostPerCaptive = 1f;
        public const float MilitiaKept = 0.2f; // the game's volunteers raid takes 80% too
        private static Settlement _raiding;
        private static CampaignTime _raidingSince;

        private static VillageHostileActionCampaignBehavior Game => Campaign.Current?.GetCampaignBehavior<VillageHostileActionCampaignBehavior>();

        private static bool IsDawiZharrPlayer() =>
            Hero.MainHero?.Culture?.StringId == CultureGaps.CultureId || Clan.PlayerClan?.Kingdom?.StringId == Beachhead.KingdomId;

        internal static void AddMenu(CampaignGameStarter starter)
        {
            starter.AddGameMenuOption("village_hostile_action", "dz_take_captives",
                "{=dz_take_captives}Round up captives for the slave pens", Condition, Consequence, false, 2, false, null);
        }

        private static bool Condition(MenuCallbackArgs args)
        {
            try
            {
                if (!IsDawiZharrPlayer() || Game == null) return false;
                // the game's own test for forcing volunteers: honour, its cooldown, a village with people
                var shown = (bool)AccessTools.Method(typeof(VillageHostileActionCampaignBehavior), "game_menu_village_hostile_action_force_volunteers_condition")
                    .Invoke(Game, new object[] { args });
                args.optionLeaveType = GameMenuOption.LeaveType.ForceToGiveTroops;
                return shown;
            }
            catch (Exception e)
            {
                ModLog.Error("slave raids: condition: " + e.Message);
                return false;
            }
        }

        private static void Consequence(MenuCallbackArgs args)
        {
            try
            {
                AccessTools.Method(typeof(VillageHostileActionCampaignBehavior), "game_menu_village_hostile_action_force_volunteers_on_consequence")
                    .Invoke(Game, new object[] { args });
                _raiding = Settlement.CurrentSettlement; // after: the game's consequence clears it (ClearOnVolunteers)
                _raidingSince = CampaignTime.Now;
                ModLog.Info("slave raids: rounding up captives at " + _raiding?.StringId);
            }
            catch (Exception e)
            {
                ModLog.Error("slave raids: consequence: " + e.Message);
            }
        }

        /// <summary>The player picked the game's own volunteers option: not a slave raid.</summary>
        [HarmonyPatch(typeof(VillageHostileActionCampaignBehavior), "game_menu_village_hostile_action_force_volunteers_on_consequence")]
        internal static class ClearOnVolunteers
        {
            private static void Prefix() => _raiding = null;
        }

        [HarmonyPatch(typeof(VillageHostileActionCampaignBehavior), "village_force_volunteers_ended_successfully_on_consequence")]
        internal static class CaptivesInsteadOfVolunteers
        {
            private static bool Prefix(VillageHostileActionCampaignBehavior __instance, MenuCallbackArgs args)
            {
                var village = Settlement.CurrentSettlement;
                if (_raiding == null || village != _raiding || _raidingSince.ElapsedDaysUntilNow > 2f) { _raiding = null; return true; }
                _raiding = null;
                try
                {
                    Take(__instance, village, args);
                    return false;
                }
                catch (Exception e)
                {
                    ModLog.Error("slave raids: " + e.Message + "; the game's volunteers instead");
                    return true;
                }
            }
        }

        private static void Take(VillageHostileActionCampaignBehavior behavior, Settlement village, MenuCallbackArgs args)
        {
            args.optionLeaveType = GameMenuOption.LeaveType.Continue;
            GameMenu.SwitchToMenu("village");
            var people = village.Culture?.Villager ?? village.Culture?.BasicTroop;
            int count = people == null ? 0 : (int)Math.Ceiling(village.Village.Hearth / HearthPerCaptive);
            var captives = TroopRoster.CreateDummyTroopRoster();
            if (count > 0) captives.AddToCounts(people, count);
            // the game's own cooldown on hostile actions in this village
            var times = AccessTools.Field(typeof(VillageHostileActionCampaignBehavior), "_villageLastHostileActionTimeDictionary")
                .GetValue(behavior) as Dictionary<string, CampaignTime>;
            if (times != null) times[village.StringId] = CampaignTime.Now;
            // the game's setter is internal: as after its own volunteers raid, a fifth of its strength is left
            AccessTools.Property(typeof(Settlement), nameof(Settlement.SettlementHitPoints))?.SetValue(village, village.SettlementHitPoints * MilitiaKept);
            village.Village.Hearth = Math.Max(0f, village.Village.Hearth - count * HearthLostPerCaptive);
            PartyScreenHelper.OpenScreenAsLoot(TroopRoster.CreateDummyTroopRoster(), captives, village.Name, captives.TotalManCount, null);
            LedgerBehavior.Count(LedgerBehavior.RaidCaptives, count);
            ModLog.Info("slave raids: " + count + " captives taken at " + village.StringId + ", hearth now " + village.Village.Hearth.ToString("0"));
            if (PlayerEncounter.Current != null)
            {
                PlayerEncounter.Current.ForceVolunteers = false;
                SkillLevelingManager.OnForceVolunteers(MobileParty.MainParty, village.Party);
                PlayerEncounter.Current.FinalizeBattle();
            }
        }
    }
}
