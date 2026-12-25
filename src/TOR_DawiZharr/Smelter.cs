// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Linq;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Forge's furnaces take armour for Blackshard (Anders 2026-12-10: "trade in armor and get blackshard iron").
    /// The Taskmaster opens an empty stash (the game's stash screen: no gold changes hands); what the player puts in
    /// is weighed when the screen closes. Mail and plate (ArmorComponent material Chainmail or Plate) melt into one
    /// Blackshard for every Blackshard.GearWorth denars of their summed worth (rounded down; small pieces add up); anything
    /// else (cloth, leather, weapons) is handed back. Worth is the piece's value with its modifier (a rusty mail shirt
    /// is worth less), as the game prices it. Buying armour to melt costs 320 denars a shard or more, against
    /// 100 at the greenskins' quartermaster; the Forge's own wares cost as many shards as they melt to, and their gold besides.
    /// </summary>
    internal static class Smelter
    {
        private static ItemRoster _open;

        public static bool IsMetalArmour(ItemObject item)
        {
            var material = item?.ArmorComponent?.MaterialType;
            return material == ArmorComponent.ArmorMaterialTypes.Chainmail || material == ArmorComponent.ArmorMaterialTypes.Plate;
        }

        public static bool HasMetalArmour(out TextObject why)
        {
            why = null;
            if (MobileParty.MainParty.ItemRoster.Any(e => IsMetalArmour(e.EquipmentElement.Item))) return true;
            why = new TextObject("{=dz_smelter_none}You carry no mail or plate to melt.");
            return false;
        }

        public static void Open()
        {
            try
            {
                if (Rosters == null) return; // the furnace could not tell its stash from another, and would keep what is put in
                _open = new ItemRoster();
                var note = new TextObject("{=dz_smelter_note}Put mail and plate in the furnace's mouth: one Blackshard for every {DENARS} denars of their worth. Cloth, leather and weapons are handed back.");
                note.SetTextVariable("DENARS", Blackshard.GearWorth);
                InformationManager.DisplayMessage(new InformationMessage(note.ToString()));
                InventoryScreenHelper.OpenScreenAsStash(_open);
            }
            catch (Exception e)
            {
                _open = null;
                ModLog.Error("Forge smelter: " + e.Message);
            }
        }

        private static readonly AccessTools.FieldRef<InventoryLogic, ItemRoster[]> Rosters =
            Lookup.Find("Forge smelter", () => AccessTools.FieldRefAccess<InventoryLogic, ItemRoster[]>("_rosters"));

        private static bool IsSmelter(InventoryLogic logic)
        {
            if (_open == null || logic == null) return false;
            var rosters = Rosters(logic);
            return rosters != null && rosters.Length > 0 && rosters[(int)InventoryLogic.InventorySide.OtherInventory] == _open;
        }

        /// <summary>When the stash closes: melt the mail and plate, hand back the rest.</summary>
        [HarmonyPatch(typeof(InventoryLogic), nameof(InventoryLogic.DoneLogic))]
        internal static class MeltOnDone
        {
            private static void Postfix(InventoryLogic __instance, bool __result)
            {
                if (!__result || !IsSmelter(__instance)) return;
                var furnace = _open;
                _open = null;
                try
                {
                    int worth = 0, pieces = 0, returned = 0;
                    var melted = new System.Collections.Generic.List<(EquipmentElement Element, int Count)>();
                    foreach (var e in furnace.ToList())
                    {
                        if (e.Amount <= 0 || e.EquipmentElement.Item == null) continue;
                        if (IsMetalArmour(e.EquipmentElement.Item))
                        {
                            worth += e.EquipmentElement.ItemValue * e.Amount;
                            pieces += e.Amount;
                            melted.Add((e.EquipmentElement, e.Amount));
                            continue;
                        }
                        MobileParty.MainParty.ItemRoster.AddToCounts(e.EquipmentElement, e.Amount);
                        returned += e.Amount;
                    }
                    furnace.Clear();
                    // too little metal for one shard: handed back, not melted for nothing (review 2026-12-12)
                    if (pieces > 0 && worth < Blackshard.GearWorth)
                    {
                        foreach (var (element, count) in melted) MobileParty.MainParty.ItemRoster.AddToCounts(element, count);
                        InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                            "{=dz_smelter_toolittle}Too little metal for a single shard of Blackshard: the {COUNT} pieces are handed back.").SetTextVariable("COUNT", pieces).ToString()));
                        pieces = 0;
                        worth = 0;
                    }
                    int shards = worth / Blackshard.GearWorth;
                    Blackshard.Add(Hero.MainHero, shards, LedgerBehavior.FromSmelter);
                    if (pieces > 0)
                    {
                        var done = new TextObject("{=dz_smelter_done}The furnaces swallow {PIECES} pieces of armour worth {WORTH} denars. You receive {SHARDS} Blackshard.");
                        done.SetTextVariable("PIECES", pieces).SetTextVariable("WORTH", worth).SetTextVariable("SHARDS", shards);
                        InformationManager.DisplayMessage(new InformationMessage(done.ToString()));
                    }
                    if (returned > 0)
                        InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                            "{=dz_smelter_returned}The Taskmaster tosses back {COUNT} items that are not mail or plate.").SetTextVariable("COUNT", returned).ToString()));
                    var given = TaskmasterBehavior.GiveSlaves(shards);
                    if (pieces > 0)
                        TaskmasterBehavior.ShowReward(new TextObject("{=dz_smelter_reward}The furnaces swallow the armour"), shards, 0, given);
                    ModLog.Info("Forge smelter: " + pieces + " pieces, " + worth + " denars, " + shards + " Blackshard, " + returned + " returned");
                }
                catch (Exception e)
                {
                    ModLog.Error("Forge smelter: " + e.Message);
                }
            }
        }
    }
}
