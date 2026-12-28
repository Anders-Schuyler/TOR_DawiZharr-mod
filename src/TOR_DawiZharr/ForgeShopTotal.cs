// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.ViewModelCollection.Inventory;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Forge's trade screen shows what the trade costs in Blackshard as the player picks (backlog v0.7 row 3: "Today the cost shows only
    /// at Done"). The game's trade screen knows denars alone: its line at the bottom middle ("You will pay 1,200", SPInventoryVM.TradeLbl, a
    /// text as wide as it needs) gets the Blackshard behind it while the Forge's screen is open, as the party screen's line does for the
    /// Forge Muster (ForgePreviewLine.cs). The game writes that line anew when the denars change (OnTotalAmountChange) and tells the screen
    /// after every transfer (AfterTransfer): both are followed, and what was added last is taken off before the new is put on.
    /// The charge itself is ForgeShop.PayInBlackshard, at Done, unchanged.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch]
    internal static class ForgeShopTotal
    {
        private static readonly AccessTools.FieldRef<SPInventoryVM, InventoryLogic> Logic =
            Lookup.Find("Forge shop, running total", () => AccessTools.FieldRefAccess<SPInventoryVM, InventoryLogic>("_inventoryLogic"));
        private const string Gap = "     ";
        private static string _added = "";

        [HarmonyPatch(typeof(SPInventoryVM), "OnTotalAmountChange")]
        [HarmonyPostfix]
        private static void AfterAmount(SPInventoryVM __instance) => Fill(__instance);

        [HarmonyPatch(typeof(SPInventoryVM), "AfterTransfer")]
        [HarmonyPostfix]
        private static void AfterTransfer(SPInventoryVM __instance) => Fill(__instance);

        private static void Fill(SPInventoryVM vm)
        {
            try
            {
                if (Logic == null || vm == null) return;
                var logic = Logic(vm);
                if (!ForgeShop.IsForge(logic))
                {
                    _added = "";
                    return;
                }
                string label = vm.TradeLbl ?? "";
                if (_added.Length > 0 && label.EndsWith(_added, StringComparison.Ordinal)) label = label.Substring(0, label.Length - _added.Length);
                if (label.EndsWith(Gap, StringComparison.Ordinal)) label = label.Substring(0, label.Length - Gap.Length);
                int owed = ForgeShop.Owed(logic), have = Blackshard.Balance(Hero.MainHero);
                if (owed <= 0)
                {
                    _added = "";
                }
                else
                {
                    var text = owed <= have
                        ? new TextObject("{=dz_forge_shop_total}Blackshard: {OWED} of your {SHARDS}")
                        : new TextObject("{=dz_forge_shop_total_short}Blackshard: {OWED}, and you have only {SHARDS}");
                    _added = (label.Length > 0 ? Gap : "") + text.SetTextVariable("OWED", owed).SetTextVariable("SHARDS", have);
                }
                string whole = label + _added;
                if (vm.TradeLbl != whole) vm.TradeLbl = whole;
            }
            catch (Exception e)
            {
                ModLog.Error("Forge shop, running total: " + e.Message);
            }
        }
    }
}
