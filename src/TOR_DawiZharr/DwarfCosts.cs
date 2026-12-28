// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Dawi-Zharr dwarf troops cost 1.5 times as much as other troops of their tier: wage, recruitment and upgrade gold
    /// (Anders 2026-12-04: the dwarfs are "superior, but more expensive and rarer" than TOR's Dawi of the same tier;
    /// they also have +15 weapon skills and heavier kit). After TOR's own culture premiums (TORPartyWageModel doubles
    /// Bretonnian knight and Eonir elite wages). Only troops of our culture and the dwarf race; heroes are left alone.
    /// TOR's models declare all three methods, checked on TOR_Core's development branch for v1.3.15.
    /// </summary>
    internal static class DwarfCosts
    {
        public static float Factor => DzSettings.DwarfTroopCostFactor;
        // A war machine's wage a day (Anders 2026-12-24: "2-3x top-tier cavalry troop"): TOR pays its highest knights 40, so two and a half times that.
        internal static int MachineWage => DzSettings.MachineWage; // the Hellbound one three times
        internal static int HellboundWage => DzSettings.HellboundMachineWage;
        private static int _dwarfRace = -1;
        private static readonly TextObject Label = new("{=dz_dwarf_cost}Dawi Zharr dwarf");

        public static bool IsOurDwarf(CharacterObject troop)
        {
            if (troop == null || troop.IsHero || troop.Culture?.StringId != CultureGaps.CultureId) return false;
            if (_dwarfRace < 0) _dwarfRace = TaleWorlds.Core.FaceGen.GetRaceOrDefault("dwarf");
            return DawiZharrRace.Is(troop) || _dwarfRace > 0 && troop.Race == _dwarfRace;
        }

        [HarmonyPatch(typeof(TORPartyWageModel), nameof(TORPartyWageModel.GetCharacterWage))]
        internal static class Wage
        {
            private static void Postfix(CharacterObject __0, ref int __result)
            {
                if (IsOurDwarf(__0)) __result = MathF.Round(__result * Factor);
                if (IronDaemonMissionLogic.IsMachineTroop(__0)) __result = IronDaemonMissionLogic.IsHellboundTroop(__0) ? HellboundWage : MachineWage;
            }
        }

        [HarmonyPatch(typeof(TORPartyWageModel), nameof(TORPartyWageModel.GetTroopRecruitmentCost))]
        internal static class Recruitment
        {
            private static void Postfix(CharacterObject __0, ref ExplainedNumber __result)
            {
                if (IsOurDwarf(__0)) __result.AddFactor(Factor - 1f, Label);
            }
        }

        /// <summary> Drazhoath's K'daai cost 25% less upkeep in his own party (Anders 2026-12-21: "Drazhoath ... -25%
        /// update for k-daai units", read as upkeep, TW:WH3's lord effect). On the party's total wage: a troop's wage
        /// alone has no party. TOR caches the total and hands back a copy, so taking the share off each call is safe.
        /// </summary>
        [HarmonyPatch(typeof(TORPartyWageModel), nameof(TORPartyWageModel.GetTotalWage))]
        internal static class DrazhoathKdaaiUpkeep
        {
            public const float Cut = 0.25f;
            private static readonly TextObject CutLabel = new("{=dz_drazhoath_kdaai_upkeep}Drazhoath's K'daai");
            private static bool _logged;

            private static void Postfix(TORPartyWageModel __instance, MobileParty __0, TroopRoster __1, ref ExplainedNumber __result)
            {
                try
                {
                    if (__0?.LeaderHero?.StringId != ClanLeaderSetupBehavior.Drazhoath || __1 == null) return;
                    float kdaai = 0f;
                    foreach (var element in __1.GetTroopRoster())
                    {
                        var troop = element.Character;
                        if (troop == null || troop.IsHero || !troop.StringId.StartsWith("tor_cd_kdaai")) continue;
                        kdaai += __instance.GetCharacterWage(troop) * element.Number;
                    }
                    if (kdaai <= 0f) return;
                    __result.Add(-Cut * kdaai, CutLabel);
                    if (_logged) return;
                    _logged = true;
                    ModLog.Info("clan leaders: Drazhoath's K'daai upkeep -" + MathF.Round(Cut * kdaai) + " a day");
                }
                catch (System.Exception e)
                {
                    ModLog.Error("clan leaders: Drazhoath's K'daai upkeep: " + e.Message);
                }
            }
        }

        /// <summary>Upgrading into one of our dwarfs (a hobgoblin never upgrades into one, so the target decides).</summary>
        [HarmonyPatch(typeof(TORPartyTroopUpgradeModel), nameof(TORPartyTroopUpgradeModel.GetGoldCostForUpgrade))]
        internal static class Upgrade
        {
            private static void Postfix(PartyBase __0, CharacterObject __2, ref ExplainedNumber __result)
            {
                if (IronDaemonMissionLogic.IsHellboundTroop(__2)) // a price of its own, whatever perks and tiers say; lords pay less, as for a machine
                {
                    __result = new ExplainedNumber(__0 == PartyBase.MainParty ? MachineCampaignBehavior.HellboundGold : MachineCampaignBehavior.LordHellboundGold);
                    return;
                }
                if (IsOurDwarf(__2)) __result.AddFactor(Factor - 1f, Label);
            }
        }
    }
}
