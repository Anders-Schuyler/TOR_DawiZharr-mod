// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.BarterSystem;
using TaleWorlds.CampaignSystem.BarterSystem.Barterables;
using TaleWorlds.CampaignSystem.CampaignBehaviors.BarterBehaviors;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The great guns cannot be turned into gold (design review 2026-12-24, 1.1): the Forge sells them for 120 to 160
    /// Blackshard, and as trade goods worth 25,000 to 50,000 denars any town bought them. Their value stays (the tiers
    /// go by it, and it keeps them out of the game's hideout loot); the sale is refused instead:
    ///   - on every trade screen (town, village, caravan, TOR's story traders), where the player's guns show a price of 0. A gun
    ///     bought on the same screen may go back. TOR's greenskin quartermaster, who pays in the player's own custom
    ///     resource for goods (TeefBehavior: Blackshard, for us), gets none either, nor any weapon a Dawi Zharr player smithed: he counts
    ///     its full worth, where a town pays a quarter of what it pays for other gear (about 180 Blackshard for a master's);
    ///   - in barter with lords: guns are not on the table;
    ///   - by a party that was handed a gun (the player's companions): the game sells all goods of a lord's party in
    ///     the next town.
    /// Dropping, stashing, carrying and firing them are as before, and so is handing one to a companion's party.
    /// On the Forge's own screen (ForgeShop.cs) a gun costs exactly what OurGuns says.
    /// TOR takes out the game's incidents (IncidentsCampaignBehaviour), one of which buys goods at twice their value.
    /// The war machines need nothing: they are troops, and their mounts never come into an inventory.
    /// </summary>
    internal static class GunResale
    {
        private const string GunPrefix = "tor_cd_artillery_";
        private const string Quartermaster = "tor_kwartamasta_greenskins_0"; // TeefBehavior.QuartermasterId

        internal static bool IsGreatGun(ItemObject item) => item?.StringId != null && item.StringId.StartsWith(GunPrefix, StringComparison.Ordinal);

        // how many of these the player bought on the screen now open: those he may give back for what he paid
        private static int Bought(InventoryLogic logic, EquipmentElement gun) =>
            logic.GetBoughtItems().Where(b => b.Item1.EquipmentElement.IsEqualTo(gun)).Sum(b => b.Item1.Amount);

        private static bool AtQuartermaster()
        {
            var talk = Campaign.Current?.ConversationManager;
            return talk != null && talk.IsConversationInProgress && talk.OneToOneConversationCharacter?.HeroObject?.Template?.StringId == Quartermaster;
        }

        /// <summary>A weapon from the player's own forge, as TOR tells one (TORTradeItemPriceFactorModel), or a copy of it: a daemon bound into it
        /// adds a number to its id. Loot, the Forge's wares and daemons bound into those have ids of their own.</summary>
        private static bool IsPlayerSmithed(ItemObject item) =>
            item?.StringId != null && item.IsCraftedWeapon && item.StringId.StartsWith("crafted_item_", StringComparison.Ordinal);

        [HarmonyPatch(typeof(InventoryLogic), "TransferItem")]
        private static class NotOnTradeScreens
        {
            // one message of each kind per screen: TOR's sell-all asks again and again
            private static readonly WeakReference Told = new(null), ToldSmithed = new(null);

            private static void Refuse(InventoryLogic screen, WeakReference told, TextObject why)
            {
                if (told.Target == screen) return;
                told.Target = screen;
                MBInformationManager.AddQuickInformation(why);
            }

            private static bool Prefix(InventoryLogic __instance, ref TransferCommand transferCommand, ref List<TransferCommandResult> __result)
            {
                try
                {
                    if (transferCommand.ToSide != InventoryLogic.InventorySide.OtherInventory
                        || transferCommand.FromSide == InventoryLogic.InventorySide.OtherInventory) return true;
                    var gun = transferCommand.ElementToTransfer.EquipmentElement;
                    // from the pack or straight off a hero; other peoples trade for their own resource by TOR's rules
                    if (IsPlayerSmithed(gun.Item) && !__instance.IsTrading && Hero.MainHero?.Culture?.StringId == CultureGaps.CultureId && AtQuartermaster())
                    {
                        __result = new List<TransferCommandResult>();
                        Refuse(__instance, ToldSmithed, new TextObject("{=dz_smithed_no_sale}He gives no Blackshard for weapons you smithed yourself. A town will buy them."));
                        return false;
                    }
                    if (!IsGreatGun(gun.Item)) return true;
                    if (__instance.IsTrading ? transferCommand.Amount <= Bought(__instance, gun) : !AtQuartermaster()) return true;
                    __result = new List<TransferCommandResult>(); // as the game answers for a quest item
                    Refuse(__instance, Told, new TextObject("{=dz_gun_no_sale}No one here will pay for a great gun of the Dawi Zharr."));
                    return false;
                }
                catch (Exception e)
                {
                    ModLog.Error("great guns, trade: " + e.Message);
                    return true;
                }
            }
        }

        /// <summary>The price on the screen: nothing. TOR's sell-all counts the town's gold by it, so a gun it cannot sell does not
        /// use up what the other goods would fetch. The Forge asks its own price, whatever the market or the buyer's Trade.</summary>
        [HarmonyPatch(typeof(InventoryLogic), nameof(InventoryLogic.GetItemPrice))]
        private static class NoPrice
        {
            private static void Postfix(InventoryLogic __instance, EquipmentElement equipmentElement, bool isBuying, ref int __result)
            {
                try
                {
                    if (!__instance.IsTrading || !IsGreatGun(equipmentElement.Item)) return;
                    if (isBuying)
                    {
                        if (ForgeShop.IsForge(__instance) && OurGuns.OfItem(equipmentElement.Item.StringId) is GunSpec spec) __result = spec.Gold;
                    }
                    else if (Bought(__instance, equipmentElement) == 0) __result = 0;
                }
                catch (Exception e)
                {
                    ModLog.Error("great guns, price: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ItemBarterBehavior), nameof(ItemBarterBehavior.CheckForBarters))]
        private static class NotInBarter
        {
            private static void Postfix(BarterData args)
            {
                try
                {
                    args.GetBarterables().RemoveAll(b => b is ItemBarterable item && IsGreatGun(item.ItemRosterElement.EquipmentElement.Item));
                }
                catch (Exception e)
                {
                    ModLog.Error("great guns, barter: " + e.Message);
                }
            }
        }

        // Not a price of 0 for parties: PartiesSellLootCampaignBehavior divides the town's gold by the price.
        [HarmonyPatch(typeof(SellItemsAction), "ApplyInternal")]
        private static class NotByParties
        {
            private static bool Prefix(PartyBase sellerParty, ItemRosterElement itemRosterElement) =>
                sellerParty == null || !sellerParty.IsMobile || !IsGreatGun(itemRosterElement.EquipmentElement.Item);
        }
    }
}
