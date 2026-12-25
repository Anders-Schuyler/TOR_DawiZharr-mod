// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Guards against crashes in base-game code that our campaign setup has run into. Each guard only changes the
    /// outcome in the case that would otherwise throw, and logs it so the root cause can still be found.
    /// </summary>
    internal static class CrashGuards
    {
        /// <summary>
        /// Crash 2026-12-01 (Spring 1, 2504, auto-resolved battle): DefaultPartyMoraleModel.GetEffectivePartyMorale
        /// passes a garrison party's CurrentSettlement to SettlementHelper.IsGarrisonStarving, which dereferences it
        /// and its Town without a null check. A garrison party took part in a battle while not in a settlement (or in
        /// one without a town). A settlement that is missing cannot be starving, so answer false instead of throwing.
        /// </summary>
        [HarmonyPatch(typeof(SettlementHelper), nameof(SettlementHelper.IsGarrisonStarving))]
        internal static class IsGarrisonStarvingGuard
        {
            private static bool _logged;

            private static bool Prefix(Settlement settlement, ref bool __result)
            {
                if (settlement != null && settlement.Town != null) return true; // normal case: run the game's code
                __result = false;
                if (!_logged)
                {
                    _logged = true;
                    ModLog.Info("guard: IsGarrisonStarving got " + (settlement == null ? "no settlement" : settlement.StringId + " without a town")
                        + "; treated as not starving (further cases not logged)");
                }
                return false;
            }
        }

        /// <summary>
        /// Diagnostic for the guard above: logs each garrison party seen without a current settlement, once, so the
        /// rgl log names the party, its home settlement and owner the next time this happens.
        /// </summary>
        [HarmonyPatch(typeof(DefaultPartyMoraleModel), nameof(DefaultPartyMoraleModel.GetEffectivePartyMorale))]
        internal static class StrayGarrisonDiagnostic
        {
            private static readonly HashSet<string> Seen = new();

            private static void Prefix(MobileParty mobileParty)
            {
                if (mobileParty == null || !mobileParty.IsGarrison || mobileParty.CurrentSettlement != null) return;
                if (!Seen.Add(mobileParty.StringId ?? "?")) return;
                ModLog.Info("stray garrison: party " + mobileParty.StringId
                    + ", home " + (mobileParty.HomeSettlement?.StringId ?? "none")
                    + ", owner clan " + (mobileParty.ActualClan?.StringId ?? "none")
                    + ", in battle " + (mobileParty.MapEvent != null)
                    + ", besieging/besieged " + (mobileParty.BesiegedSettlement?.StringId ?? "none"));
            }
        }
    }
}
