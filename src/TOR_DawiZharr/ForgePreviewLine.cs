// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.ViewModelCollection.Party;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Forge's reward on its trade screen (Anders 2026-12-12: "The forge prisoner trade should show what the player
    /// recieved on this screen", pointing at the trade screen's "You will get 23"): the party screen's gold-change line
    /// at the bottom, which the game fills for ransoms, shows TaskmasterBehavior.ForgePreview while the Forge's screen
    /// is open; on the Forge Muster's screen, what the troops chosen cost (2026-12-24, with the Iron Daemons). The game rewrites that line when gold
    /// changes and refreshes the party information after each transfer, so both are followed. The Muster's screen also shows the party's true
    /// limit: the game keeps the one it opened with, but each K'daai chosen lowers it (KdaaiCampaign.cs), and the Forge checks the true one.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch]
    internal static class ForgePreviewLine
    {
        [HarmonyPatch(typeof(PartyVM), "OnPartyGoldChanged")]
        [HarmonyPostfix]
        private static void AfterGold(PartyVM __instance) => Fill(__instance);

        private static readonly MethodInfo SetLimit =
            Lookup.Find("Forge Muster, room shown", () => AccessTools.PropertySetter(typeof(PartyScreenLogic), nameof(PartyScreenLogic.RightPartyMembersSizeLimit)));

        [HarmonyPatch(typeof(PartyVM), "RefreshPartyInformation")]
        [HarmonyPrefix]
        private static void BeforeRefresh(PartyVM __instance)
        {
            try
            {
                if (TaskmasterBehavior.IsMuster(__instance.PartyScreenLogic))
                    SetLimit?.Invoke(__instance.PartyScreenLogic, new object[] { PartyBase.MainParty.PartySizeLimit });
            }
            catch (Exception e)
            {
                ModLog.Error("Forge Muster, room shown: " + e.Message);
            }
        }

        [HarmonyPatch(typeof(PartyVM), "RefreshPartyInformation")]
        [HarmonyPostfix]
        private static void AfterRefresh(PartyVM __instance) => Fill(__instance);

        private static void Fill(PartyVM vm)
        {
            try
            {
                var text = TaskmasterBehavior.ForgePreview(vm?.PartyScreenLogic) ?? SacrificeBehavior.Preview(vm?.PartyScreenLogic); // or Hashut's altar
                if (text != null && vm.GoldChangeText != text) vm.GoldChangeText = text;
            }
            catch (Exception e)
            {
                ModLog.Error("Forge preview line: " + e.Message);
            }
        }
    }
}
