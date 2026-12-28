// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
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
using TaleWorlds.ObjectSystem;
using TOR_Core.Items;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Forge's arms and armour (docs/UNLOCKS.md, "What gets locked", Anders 2026-12-05: yes to the lock table).
    /// The Taskmaster opens it from his dialogue on the game's trade screen, as TOR's Master Engineer opens Nuln's gun
    /// shop (MasterEngineerTownBehavior at 9df5442: a fresh roster on each visit, OpenScreenAsTrade with the town). Each
    /// piece costs its trade price in gold plus Blackshard (one per Blackshard.GearWorth of its worth, at least 1: what it would melt to),
    /// paid when the player confirms the trade (DoneLogic below; short of Blackshard, the trade is refused).
    /// The three great guns are sold on the same screen (Anders 2026-12-24: all units on one screen, equipment and items on another), at their
    /// own price (OurGuns; the denars exact, GunResale.cs) and rank, one of each a week in each town, to those with the places for them.
    /// What the Forge sells rises with the player's Standing (SlaveRevoltBehavior.Rank):
    ///   0: tier 1 to 4 Dawi-Zharr gear the markets do not sell (the dwarf kits are not merchandise), among them the
    ///      Slave-Cast Darkfire Pistol and its shot, for gold alone (GoldOnly: practice for the gunpowder skill);
    ///   1 Overseer: tier 5 weapons and armour;
    ///   2 Taskmaster: tier 6 weapons, the Infernal Guard's arms and armour, the Starbrand Fireglaive;
    ///   3 Hellforge Castellan: tier 6 armour and the named pieces (Named), the other two Fireglaives among them;
    ///   5 Hand of the Tower: the clan leaders' own pieces, one of each on a visit (Anders 2026-12-27: "clean leader equipment can be sold at forge once
    ///      player is top tier with dawi zharr"; until then rank 4 and one of each in a whole campaign, never again even if lost).
    /// The market lock: every Dawi-Zharr item of rank 1 and up is taken out of the merchandise on each load (the
    /// XML stays as it is) and out of every town's market each day, since AI parties sell their loot to towns. So
    /// the Forge is the only place to buy them; what the player already has or loots stays theirs.
    /// Tiers are the game's own (ItemObject.Tier, worked out from the item's stats when the game loads).
    /// </summary>
    internal static class ForgeShop
    {
        // Rank 3 whatever their tier: one of a kind, or the best of a line.
        private static readonly HashSet<string> Named = new()
        {
            "tor_cd_head_helm_infernal_guard_molten_001",
            "tor_cd_weapon_gun_fireglaive_mk2_b",
            "tor_cd_weapon_gun_fireglaive_mk2_c",
        };

        // A fixed rank whatever their tier: the Darkflare line (Anders 2026-12-07), one pistol per rank, its shells
        // with the first.
        private static readonly Dictionary<string, int> FixedRank = new()
        {
            ["tor_cd_weapon_gun_darkflare_pistol"] = 1,
            ["tor_cd_weapon_ammo_darkflare_shell"] = 1,
            ["tor_cd_weapon_gun_darkflare_pistol_infernal"] = 2,
            ["tor_cd_weapon_gun_darkflare_pistol_ashfall"] = 3,
        };

        // Parts of other things, never sold on their own (the war machines are Goods and the Taskmaster sells them).
        private static readonly HashSet<string> NotSold = new()
        {
            "tor_cd_fireglaive_bayonet",
            "tor_cd_weapon_ammo_dreadquake_shell",
            "tor_cd_weapon_ammo_deathshrieker_rocket",
            "tor_cd_weapon_ammo_magma_shot",
            "tor_cd_weapon_ammo_hellbound_grapeshot",
        };

        // Not merchandise, yet never the Forge's wares either: the parts of Astragoth's walker, the K'daai's armour and axes. Not among NotSold,
        // so that they are still cleared out of the markets.
        private static readonly string[] NotForSale = { "tor_cd_astragoth_walker_", "tor_cd_kdaai_", "tor_cd_weapon_axe_kdaai_",
            // the Black Orcs' own arms and boots, and the light pieces an Acolyte starts in (review 2026-12-27: both had come on sale by themselves,
            // the orcs' before their models were published)
            "tor_cd_weapon_black_orc_", "tor_cd_leg_black_orc_", "tor_cd_body_acolyte_", "tor_cd_head_acolyte_", "tor_cd_leg_acolyte_",
            // the Bull Centaur's body and armour, worn as items, and his arms, sized for his hands (2026-12-27)
            "tor_cd_bull_centaur_", "tor_cd_weapon_bull_centaur_", "tor_cd_weapon_shield_bull_centaur_" };

        // Sold for gold alone, no Blackshard: the practice pistol and its shot, so a new character can train the
        // gunpowder skill before earning any shards (Anders 2026-12-07).
        private static readonly HashSet<string> GoldOnly = new()
        {
            "tor_cd_weapon_gun_slave_cast_pistol",
            "tor_cd_weapon_ammo_slave_cast_shot",
        };

        // Equipment rosters whose items count as the Infernal Guard's.
        private static readonly string[] InfernalGuardRosters = { "infernal_guard", "infernal_deathmask" };

        private static readonly Dictionary<ItemObject, int> RankOfItem = new();
        private static readonly HashSet<ItemObject> InForge = new();
        private static ItemRoster _open;
        private static Settlement _town; // whose Forge it is
        private static int _pendingShards;
        private static List<(GunSpec Gun, int Count)> _pendingGuns = new();
        private static List<string> _pendingLeaders = new();

        public static int Shards(ItemObject item) =>
            GoldOnly.Contains(item.StringId) ? 0
            : OurGuns.OfItem(item.StringId) is GunSpec gun ? EdictsBehavior.Markup(gun.Shards)
            : EdictsBehavior.Markup(Math.Max(1, (int)Math.Round(item.Value / (float)Blackshard.GearWorth))); // an Overseer's markup (Edicts)

        // ---------- classification and the market lock, on each load

        /// <summary>Sorts the Dawi-Zharr gear into ranks and takes rank 1 and up out of the markets.</summary>
        public static void Build()
        {
            RankOfItem.Clear();
            InForge.Clear();
            var infernal = InfernalGuardItems();
            var setNotMerchandise = AccessTools.PropertySetter(typeof(ItemObject), nameof(ItemObject.NotMerchandise));
            int locked = 0;
            foreach (var item in MBObjectManager.Instance.GetObjectTypeList<ItemObject>())
            {
                if (item?.Culture?.StringId != CultureGaps.CultureId || item.IsCraftedByPlayer) continue;
                if (!item.HasArmorComponent && item.WeaponComponent == null) continue;
                if (NotSold.Contains(item.StringId) || item.Value <= 1) continue;
                RankOfItem[item] = RankFor(item, infernal.Contains(item));
            }
            RankAmmoWithGuns();
            foreach (var pair in RankOfItem)
            {
                var item = pair.Key;
                int rank = pair.Value;
                if (rank >= 1 && !item.NotMerchandise)
                {
                    setNotMerchandise.Invoke(item, new object[] { true });
                    locked++;
                }
                if (NotForSale.Any(item.StringId.StartsWith)) continue;
                // a copy with a daemon bound into it or an enchantment on it, back from the save: one of a kind (still cleared out of the markets,
                // where the workshops could turn out more)
                if (ExtendedItemObjectManager.IsRuntimeDuplicatedItem(item)) continue;
                if (item.NotMerchandise || AmmoGuns.ContainsKey(item.StringId)) InForge.Add(item); // ammo also in the Forge, with its guns
            }
            ModLog.Info("Forge shop: " + InForge.Count + " items (" + locked + " taken out of the markets); " + Summary());
        }

        private static bool IsLeaders(ItemObject item) => item.StringId.StartsWith("tor_cd_unique_");

        private static int RankFor(ItemObject item, bool infernalGuard)
        {
            bool weapon = item.WeaponComponent != null;
            if (FixedRank.TryGetValue(item.StringId, out var fixedRank)) return fixedRank;
            if (IsLeaders(item)) return SlaveRevoltBehavior.MaxRank; // the top Standing (Anders 2026-12-24: "for top ranked players to purchase as end-game content"; 2026-12-27: "top tier")
            if (Named.Contains(item.StringId)) return 3;
            if (item.Tier >= ItemObject.ItemTiers.Tier6) return weapon ? 2 : 3;
            if (infernalGuard || item.StringId.Contains("fireglaive")) return 2; // the Starbrand, in place of the plain Fireglaive (gone 2026-12-24)
            if (item.Tier >= ItemObject.ItemTiers.Tier5) return 1;
            return 0;
        }

        // Ammo goes with the first gun that fires it (Anders 2026-12-08, in game: "I don't see any ammo for sale"). The
        // game rates every shot, canister and buckshot tier 6 from its damage, which put all of it at rank 2 while
        // the Slave-Cast and Drakefire pistols are rank 0 (and took the musket balls out of the markets). All our
        // guns share one ammo class (Cartridge), so the pairs are listed: each ammo takes the lowest rank among its
        // guns. The Darkflare shells keep their FixedRank.
        private static readonly Dictionary<string, string[]> AmmoGuns = new()
        {
            ["tor_cd_weapon_ammo_slave_cast_shot"] = new[] { "tor_cd_weapon_gun_slave_cast_pistol" },
            ["tor_cd_weapon_ammo_musket_ball"] = new[] { "tor_cd_weapon_gun_drakefire_pistol", "tor_cd_weapon_gun_handgun_003" },
            ["tor_cd_weapon_ammo_buckshot"] = new[] { "tor_cd_gun_grudge_raker_001", "tor_cd_gun_blunderbuss_veteran_001", "tor_cd_gun_blunderbuss_granite_001" },
            [FlamethrowerMissionLogic.Canister] = new[] { FlamethrowerMissionLogic.Thrower }, // no use without it (Astragoth's, sold since 2026-12-24)
            ["tor_cd_darkfire_canister"] = new[] { "tor_cd_weapon_gun_fireglaive_mk2_a", "tor_cd_weapon_gun_fireglaive_mk2_b", "tor_cd_weapon_gun_fireglaive_mk2_c" },
        };

        private static void RankAmmoWithGuns()
        {
            foreach (var ammo in RankOfItem.Keys.ToList())
            {
                if (FixedRank.ContainsKey(ammo.StringId) || !AmmoGuns.TryGetValue(ammo.StringId, out var gunIds)) continue;
                var ranks = RankOfItem.Where(p => gunIds.Contains(p.Key.StringId)).Select(p => p.Value).ToList();
                if (ranks.Count > 0) RankOfItem[ammo] = ranks.Min();
            }
        }

        private static HashSet<ItemObject> InfernalGuardItems()
        {
            var items = new HashSet<ItemObject>();
            foreach (var roster in MBObjectManager.Instance.GetObjectTypeList<MBEquipmentRoster>())
            {
                if (roster?.StringId == null || !InfernalGuardRosters.Any(roster.StringId.Contains)) continue;
                foreach (var equipment in roster.AllEquipments)
                    for (int i = 0; i < (int)EquipmentIndex.NumEquipmentSetSlots; i++)
                    {
                        var item = equipment[(EquipmentIndex)i].Item;
                        if (item != null) items.Add(item);
                    }
            }
            return items;
        }

        // e.g. "rank 0: 30, rank 1: 12 [...ids...]": the log says what went where, for checking the tiers
        private static string Summary()
        {
            return string.Join("; ", Enumerable.Range(0, SlaveRevoltBehavior.MaxRank + 1).Select(rank =>
            {
                var ids = InForge.Where(i => RankOfItem[i] == rank).Select(i => i.StringId + " (T" + ((int)i.Tier + 1) + ", " + Shards(i) + ")");
                return "rank " + rank + ": " + string.Join(", ", ids);
            }));
        }

        /// <summary>Takes the locked gear out of every town's market (AI parties sell loot to towns).</summary>
        public static void PurgeMarkets()
        {
            try
            {
                int removed = 0;
                foreach (var town in Town.AllTowns)
                {
                    var roster = town?.Settlement?.ItemRoster;
                    if (roster == null) continue;
                    for (int i = roster.Count - 1; i >= 0; i--)
                    {
                        var element = roster.GetElementCopyAtIndex(i);
                        if (element.EquipmentElement.Item == null || element.Amount <= 0) continue;
                        if (!RankOfItem.TryGetValue(element.EquipmentElement.Item, out var rank) || rank < 1) continue;
                        roster.AddToCounts(element.EquipmentElement, -element.Amount);
                        removed += element.Amount;
                    }
                }
                if (removed > 0) ModLog.Info("Forge shop: took " + removed + " locked items out of town markets");
            }
            catch (Exception e)
            {
                ModLog.Error("Forge shop market purge: " + e.Message);
            }
        }

        // ---------- the shop

        public static int RankOf(ItemObject item) => RankOfItem.TryGetValue(item, out var rank) ? rank : -1;

        private static List<ItemObject> ForSale(int standing) =>
            InForge.Where(i => RankOfItem[i] <= standing).OrderBy(i => RankOfItem[i]).ThenBy(i => i.Value).ToList();

        public static bool HasStock(out TextObject why)
        {
            why = null;
            if (ForSale(SlaveRevoltBehavior.Rank()).Count > 0) return true;
            why = new TextObject("{=dz_forge_shop_empty}The Forge has nothing for you yet.");
            return false;
        }

        public static void Open(Settlement settlement)
        {
            try
            {
                if (settlement?.Town == null) return;
                if (Rosters == null) return; // no payment in Blackshard without it, so no trade
                var roster = new ItemRoster();
                foreach (var item in ForSale(SlaveRevoltBehavior.Rank()))
                {
                    bool ammo = item.WeaponComponent?.PrimaryWeapon?.IsConsumable == true;
                    roster.AddToCounts(item, ammo ? MBRandom.RandomInt(2, 6) : IsLeaders(item) ? 1 : MBRandom.RandomInt(1, 4));
                }
                foreach (var gun in OurGuns.All)
                {
                    var item = MBObjectManager.Instance.GetObject<ItemObject>(gun.ItemId);
                    int left = SlaveRevoltBehavior.Rank() < gun.Rank ? 0 : TaskmasterBehavior.GunsLeft(settlement, gun);
                    if (item != null && left > 0) roster.AddToCounts(item, left);
                }
                _open = roster;
                _town = settlement;
                _pendingShards = 0;
                var note = new TextObject("{=dz_forge_shop_note2}The Forge asks gold and Blackshard: one shard for every {DENARS} denars of a piece's worth, at least 1; the slave-cast pistol and its shot for gold alone. You have {SHARDS} Blackshard.");
                note.SetTextVariable("DENARS", Blackshard.GearWorth);
                note.SetTextVariable("SHARDS", Blackshard.Balance(Hero.MainHero));
                InformationManager.DisplayMessage(new InformationMessage(note.ToString()));
                InventoryScreenHelper.OpenScreenAsTrade(roster, settlement.Town);
            }
            catch (Exception e)
            {
                ModLog.Error("Forge shop: " + e.Message);
            }
        }

        private static readonly AccessTools.FieldRef<InventoryLogic, ItemRoster[]> Rosters =
            Lookup.Find("Forge shop", () => AccessTools.FieldRefAccess<InventoryLogic, ItemRoster[]>("_rosters"));

        internal static bool IsForge(InventoryLogic logic)
        {
            if (_open == null || logic == null) return false;
            var rosters = Rosters(logic);
            return rosters != null && rosters.Length > 0 && rosters[(int)InventoryLogic.InventorySide.OtherInventory] == _open;
        }

        /// <summary>
        /// What left the Forge's roster since the screen opened (what the player sold there counts for nothing). Counted per
        /// item and modifier (review 2026-12-10): counted per item, selling a looted rusty copy cancelled the charge
        /// on the Forge's new one.
        /// </summary>
        private static List<(ItemObject Item, int Count)> Bought(InventoryLogic logic)
        {
            var side = InventoryLogic.InventorySide.OtherInventory;
            Dictionary<(ItemObject, ItemModifier), int> Count(IEnumerable<ItemRosterElement> elements)
            {
                var d = new Dictionary<(ItemObject, ItemModifier), int>();
                foreach (var e in elements)
                {
                    if (e.EquipmentElement.Item == null) continue;
                    var key = (e.EquipmentElement.Item, e.EquipmentElement.ItemModifier);
                    d[key] = d.TryGetValue(key, out var n) ? n + e.Amount : e.Amount;
                }
                return d;
            }
            var now = Count(logic.GetElementsInRoster(side));
            var before = Count(logic.GetElementsInInitialRoster(side));
            var bought = new List<(ItemObject, int)>();
            foreach (var pair in before)
            {
                now.TryGetValue(pair.Key, out var left);
                if (pair.Value > left) bought.Add((pair.Key.Item1, pair.Value - left));
            }
            return bought;
        }

        private static int Owed(List<(ItemObject Item, int Count)> bought) => bought.Sum(b => b.Count * Shards(b.Item));

        /// <summary>Blackshard for what the player has taken from the Forge's side so far (ForgeShopTotal.cs shows it while he trades).</summary>
        internal static int Owed(InventoryLogic logic) => Owed(Bought(logic));

        private static List<(GunSpec Gun, int Count)> GunsAmong(List<(ItemObject Item, int Count)> bought) =>
            bought.Select(b => (Gun: OurGuns.OfItem(b.Item.StringId), b.Count)).Where(b => b.Gun != null).ToList();

        /// <summary>Why the player may not have the guns he chose, or null: there must be a war machine place for each. His stores already hold them.</summary>
        private static TextObject NoPlaces(List<(ItemObject Item, int Count)> bought)
        {
            int need = GunsAmong(bought).Sum(g => g.Gun.Places * g.Count);
            if (need == 0) return null;
            int places = MachineCampaignBehavior.Places(MobileParty.MainParty), taken = GunPlaces.Taken(MobileParty.MainParty);
            if (taken <= places) return null;
            return places == 0 ? MachineCampaignBehavior.Text("dz_machine_no_places")
                : MachineCampaignBehavior.Text("dz_gun_places_taken").SetTextVariable("PLACES", places).SetTextVariable("TAKEN", taken - need).SetTextVariable("NEED", need);
        }

        /// <summary>Why the goods sold here cannot pay for the guns he chose, or null: a gun's denars leave the town (below), so what he sells must
        /// be worth no more than the town could pay without them. The screen counts them into its purse.</summary>
        private static TextObject TooMuchSold(InventoryLogic logic, List<(ItemObject Item, int Count)> bought)
        {
            int guns = GunsAmong(bought).Sum(g => g.Count * g.Gun.Gold);
            int over = guns - logic.TotalAmount - _town.Town.Gold;
            return guns == 0 || over <= 0 ? null
                : new TextObject("{=dz_forge_shop_loot}The Forge wants denars for its great guns, and the town cannot pay for all you are selling. Take back goods worth {OVER} denars.")
                    .SetTextVariable("OVER", over);
        }

        /// <summary>
        /// Charges the Blackshard when the player confirms a Forge trade, or refuses it if they are short, or short of places for a gun
        /// (TOR does the same for custom resources on the party screen, CustomResourcePatches; it has no such patch on trade).
        /// </summary>
        [HarmonyPatch(typeof(InventoryLogic), nameof(InventoryLogic.DoneLogic))]
        internal static class PayInBlackshard
        {
            private static bool Prefix(InventoryLogic __instance, ref bool __result)
            {
                _pendingShards = 0;
                try
                {
                    if (!IsForge(__instance)) return true;
                    var bought = Bought(__instance);
                    int owed = Owed(bought);
                    int balance = Blackshard.Balance(Hero.MainHero);
                    var why = NoPlaces(bought) ?? TooMuchSold(__instance, bought);
                    if (why == null && owed <= balance)
                    {
                        _pendingShards = owed;
                        _pendingGuns = GunsAmong(bought);
                        _pendingLeaders = bought.Where(b => IsLeaders(b.Item)).Select(b => b.Item.StringId).ToList();
                        return true;
                    }
                    why ??= new TextObject("{=dz_forge_shop_short}The Forge wants {OWED} Blackshard for this; you have {SHARDS}.")
                        .SetTextVariable("OWED", owed).SetTextVariable("SHARDS", balance);
                    MBInformationManager.AddQuickInformation(why);
                    __result = false;
                    return false;
                }
                catch (Exception e)
                {
                    ModLog.Error("Forge shop payment: " + e.Message);
                    return true;
                }
            }

            private static void Postfix(InventoryLogic __instance, bool __result)
            {
                try
                {
                    if (!__result || !IsForge(__instance)) return;
                    int forGuns = 0;
                    foreach (var (gun, count) in _pendingGuns)
                    {
                        int shards = count * EdictsBehavior.Markup(gun.Shards);
                        forGuns += shards;
                        TaskmasterBehavior.TakeGun(_town, gun, count);
                        _town.Town.ChangeGold(-count * gun.Gold); // a gun's denars leave the town: its market would buy loot with them
                        ModLog.Info("Forge: bought " + count + " " + gun.ItemId + " for " + shards + " Blackshard and " + count * gun.Gold + " denars");
                    }
                    if (_pendingShards > 0)
                    {
                        Blackshard.Add(Hero.MainHero, -forGuns, LedgerBehavior.ToGuns);
                        Blackshard.Add(Hero.MainHero, forGuns - _pendingShards, LedgerBehavior.ToShop);
                        var paid = new TextObject("{=dz_forge_shop_paid}You paid {OWED} Blackshard to the Forge.");
                        paid.SetTextVariable("OWED", _pendingShards);
                        InformationManager.DisplayMessage(new InformationMessage(paid.ToString()));
                    }
                    _open = null;
                }
                catch (Exception e)
                {
                    ModLog.Error("Forge shop payment: " + e.Message);
                }
                finally
                {
                    _pendingShards = 0;
                    _pendingGuns.Clear();
                    _pendingLeaders.Clear();
                }
            }
        }
    }
}
