// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Core.ImageIdentifiers;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.CampaignMechanics.Crafting;
using TOR_Core.Extensions;
using TOR_Core.Items;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Daemonbinding (Anders 2026-12-06: enchanting and smithing are other factions' mechanics; "create unique ones
    /// for the dawi-zharr based upon their lore"). The Daemonsmiths do not carve runes: they bind daemons into
    /// weapons and armour, and a daemon needs a vessel of flesh to cross over. At the Daemonsmith in a Dawi-Zharr
    /// town the player picks a piece of wargear from the party's stores and a daemon to bind into it, and pays in
    /// Blackshard and in prisoners, who go into the furnace as vessels (a prisoner counts its tier, at least 1). Then
    /// the binding is tried: a daemon may break free, and the item and everything paid are lost. The Daemonsmith
    /// career halves that risk.
    /// This replaces both of TOR's enchanting pieces for the Dawi-Zharr: the enchanter (none in our towns) and its
    /// ingredients (gems, scrolls): the vessels are prisoners, which the Dawi-Zharr already take in every battle.
    /// The daemons are item traits in TOR's format (dz_custom_xmls/dz_itemtraits.xml), added to TOR's list at load;
    /// the bound item is made with TOR's own EnchantmentHelper.CreateEnchantedItem, which TOR saves with the game.
    /// One daemon per item.
    /// </summary>
    internal static class Daemonbinding
    {
        public const string TraitPrefix = "dz_bind_";
        private const string TraitsFile = "dz_itemtraits.xml";

        public sealed class Binding
        {
            public string TraitId;
            public bool Greater;
            public int Blackshard => Greater ? 80 : 30;
            public int Vessels => Greater ? 15 : 6;
            public float Risk => Greater ? 0.20f : 0.10f;
            public ItemTrait Trait => ItemTraitManager.Instance.GetItemTraitByStringId(TraitId);
        }

        public static readonly Binding[] Bindings =
        {
            new Binding { TraitId = "dz_bind_fire_daemon" },
            new Binding { TraitId = "dz_bind_ash_spirit" },
            new Binding { TraitId = "dz_bind_ward_daemon" },
            new Binding { TraitId = "dz_bind_cinder_imp" },
            new Binding { TraitId = "dz_bind_bull_daemon", Greater = true },
            new Binding { TraitId = "dz_bind_hunger_daemon", Greater = true },
            new Binding { TraitId = "dz_bind_shrieker_daemon", Greater = true },
            new Binding { TraitId = "dz_bind_obsidian_daemon", Greater = true },
            new Binding { TraitId = "dz_bind_furnace_daemon", Greater = true },
            new Binding { TraitId = "dz_bind_soul_daemon", Greater = true },
        };

        /// <summary>Adds our daemons to TOR's item traits. TOR loads its own in its OnSubModuleLoad, before ours.</summary>
        public static void LoadTraits()
        {
            try
            {
                var path = TorDataMerge.CustomXmlPath(TraitsFile);
                var serializer = new XmlSerializer(typeof(List<ItemTrait>), new XmlRootAttribute("ItemTraits"));
                List<ItemTrait> ours;
                using (var stream = File.OpenRead(path)) ours = (List<ItemTrait>)serializer.Deserialize(stream);
                var all = ItemTraitManager.Instance.GetItemTraits();
                int added = 0;
                foreach (var trait in ours)
                {
                    if (all.Any(t => t.ItemTraitStringId == trait.ItemTraitStringId)) continue;
                    all.Add(trait);
                    added++;
                }
                var missing = Bindings.Where(b => b.Trait == null).Select(b => b.TraitId).ToList();
                if (missing.Count > 0) ModLog.Error("daemonbinding: traits missing: " + string.Join(", ", missing));
                ModLog.Info("daemonbinding: " + added + " daemon traits added to TOR's item traits");
            }
            catch (Exception e)
            {
                ModLog.Error("daemonbinding: could not load " + TraitsFile + ": " + e.Message);
            }
        }

        public static bool IsBound(ItemObject item) =>
            item != null && item.GetTraits().Any(t => t.ItemTraitStringId.StartsWith(TraitPrefix));

        public static IEnumerable<Binding> BindingsFor(ItemObject item) =>
            item == null || IsBound(item)
                ? Enumerable.Empty<Binding>()
                : Bindings.Where(b => b.Trait != null && ItemTrait.IsValidFor(b.Trait, item.ItemType));

        public static int VesselValue(CharacterObject prisoner) => Math.Max(1, prisoner.Tier);

        public static int VesselsHeld(MobileParty party) =>
            party?.PrisonRoster == null ? 0 : party.PrisonRoster.GetTroopRoster()
                .Where(e => e.Character != null && !e.Character.IsHero)
                .Sum(e => e.Number * VesselValue(e.Character));

        public static float RiskFor(Binding binding) =>
            Hero.MainHero.HasCareer(Careers.DawiZharrCareers.Daemonsmith) ? binding.Risk / 2f : binding.Risk;

        private static List<EquipmentElement> BindableItems(MobileParty party)
        {
            var list = new List<EquipmentElement>();
            for (int i = 0; i < party.ItemRoster.Count; i++)
            {
                var element = party.ItemRoster.GetElementCopyAtIndex(i);
                if (element.Amount > 0 && BindingsFor(element.EquipmentElement.Item).Any())
                    list.Add(element.EquipmentElement);
            }
            return list;
        }

        public static bool CanStart(out TextObject why)
        {
            why = null;
            if (Hero.MainHero?.Culture?.StringId != CultureGaps.CultureId)
            {
                why = new TextObject("{=dz_bind_not_dz}Only the Dawi Zharr may ask this of a Daemonsmith.");
                return false;
            }
            if (BindableItems(MobileParty.MainParty).Count == 0)
            {
                why = new TextObject("{=dz_bind_no_items}You carry no weapon or armour a daemon could be bound into.");
                return false;
            }
            return true;
        }

        // ---------- the flow: item, daemon, confirm, try

        public static void Begin()
        {
            var party = MobileParty.MainParty;
            var items = BindableItems(party);
            if (items.Count == 0) return;
            var elements = items.Select(e => new InquiryElement(e, e.GetModifiedItemName().ToString(),
                new ItemImageIdentifier(e.Item, ""))).ToList();
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(
                new TextObject("{=dz_bind_title}Daemonbinding").ToString(),
                new TextObject("{=dz_bind_pick_item}Which piece of wargear shall hold the daemon?").ToString(),
                elements, true, 1, 1,
                new TextObject("{=dz_bind_next}Choose").ToString(), new TextObject("{=dz_bind_cancel}Leave").ToString(),
                chosen => PickDaemon((EquipmentElement)chosen[0].Identifier), null, "", true));
        }

        private static void PickDaemon(EquipmentElement item)
        {
            int shards = Blackshard.Balance(Hero.MainHero);
            int vessels = VesselsHeld(MobileParty.MainParty);
            var elements = new List<InquiryElement>();
            foreach (var binding in BindingsFor(item.Item))
            {
                bool affordable = shards >= binding.Blackshard && vessels >= binding.Vessels;
                var hint = new TextObject("{=dz_bind_hint}{DESC}\n{COST} Blackshard, {VESSELS} vessels (prisoners by tier). {RISK}% chance the daemon breaks free.");
                hint.SetTextVariable("DESC", binding.Trait.ItemTraitDescription);
                hint.SetTextVariable("COST", binding.Blackshard);
                hint.SetTextVariable("VESSELS", binding.Vessels);
                hint.SetTextVariable("RISK", (int)Math.Round(RiskFor(binding) * 100f));
                elements.Add(new InquiryElement(binding, binding.Trait.ItemTraitName, null, affordable, hint.ToString()));
            }
            var text = new TextObject("{=dz_bind_pick_daemon}Which daemon? You have {SHARDS} Blackshard and {VESSELS} vessels in your prisoners.");
            text.SetTextVariable("SHARDS", shards);
            text.SetTextVariable("VESSELS", vessels);
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(
                new TextObject("{=dz_bind_title}Daemonbinding").ToString(), text.ToString(), elements, true, 1, 1,
                new TextObject("{=dz_bind_next}Choose").ToString(), new TextObject("{=dz_bind_cancel}Leave").ToString(),
                chosen => Confirm(item, (Binding)chosen[0].Identifier), null));
        }

        private static void Confirm(EquipmentElement item, Binding binding)
        {
            var text = new TextObject("{=dz_bind_confirm}The Daemonsmith will bind a {DAEMON} into your {ITEM}. The furnace takes {COST} Blackshard and {VESSELS} vessels from among your prisoners, the weakest first. There is a {RISK}% chance the daemon breaks free, and then the {ITEM} and all you paid are lost.");
            text.SetTextVariable("DAEMON", binding.Trait.ItemTraitName);
            text.SetTextVariable("ITEM", item.GetModifiedItemName());
            text.SetTextVariable("COST", binding.Blackshard);
            text.SetTextVariable("VESSELS", binding.Vessels);
            text.SetTextVariable("RISK", (int)Math.Round(RiskFor(binding) * 100f));
            InformationManager.ShowInquiry(new InquiryData(new TextObject("{=dz_bind_title}Daemonbinding").ToString(),
                text.ToString(), true, true, new TextObject("{=dz_bind_do}Begin the binding").ToString(),
                new TextObject("{=dz_bind_cancel}Leave").ToString(), () => Bind(item, binding), null));
        }

        private static void Bind(EquipmentElement item, Binding binding)
        {
            try
            {
                var party = MobileParty.MainParty;
                if (party.ItemRoster.GetItemNumber(item.Item) <= 0 || Blackshard.Balance(Hero.MainHero) < binding.Blackshard ||
                    VesselsHeld(party) < binding.Vessels)
                    return; // something changed since the choice
                Blackshard.Add(Hero.MainHero, -binding.Blackshard, LedgerBehavior.ToDaemons);

                if (MBRandom.RandomFloat < RiskFor(binding))
                {
                    int burned = TakeVessels(party, binding.Vessels);
                    party.ItemRoster.AddToCounts(item, -1);
                    var lost = new TextObject("{=dz_bind_failed}The {DAEMON} tears free of the binding and is gone in a gout of fire. Your {ITEM} is slag, and the {COUNT} prisoners fed to the furnace are ash.");
                    lost.SetTextVariable("DAEMON", binding.Trait.ItemTraitName);
                    lost.SetTextVariable("ITEM", item.GetModifiedItemName());
                    lost.SetTextVariable("COUNT", burned);
                    Show(lost);
                    ModLog.Info("daemonbinding: " + binding.TraitId + " into " + item.Item.StringId + " failed");
                    return;
                }

                var name = new TextObject("{=dz_bind_name}Daemon-bound {ITEM}");
                name.SetTextVariable("ITEM", item.Item.Name);
                var bound = EnchantmentHelper.CreateEnchantedItem(item.Item, new List<string> { binding.TraitId },
                    name.ToString(), false, item.ItemModifier);
                if (bound == null)
                {
                    // TOR could not make the item: refund the shards; the prisoners are taken only on a binding that
                    // made something (review 2026-12-12: they were lost here too)
                    Blackshard.Add(Hero.MainHero, binding.Blackshard, LedgerBehavior.ToDaemons);
                    ModLog.Error("daemonbinding: TOR could not create the bound item for " + item.Item.StringId);
                    return;
                }
                int fed = TakeVessels(party, binding.Vessels);
                party.ItemRoster.AddToCounts(item, -1);
                party.ItemRoster.AddToCounts(new EquipmentElement(bound, item.ItemModifier), 1);
                var done = new TextObject("{=dz_bind_done}The furnace roars as {COUNT} prisoners go into it. When it dies down, the {DAEMON} is held fast in the {ITEM}.");
                done.SetTextVariable("COUNT", fed);
                done.SetTextVariable("DAEMON", binding.Trait.ItemTraitName);
                done.SetTextVariable("ITEM", item.GetModifiedItemName());
                Show(done);
                ModLog.Info("daemonbinding: " + binding.TraitId + " bound into " + item.Item.StringId + " as " + bound.StringId);
            }
            catch (Exception e)
            {
                ModLog.Error("daemonbinding: " + e.Message);
            }
        }

        /// <summary>Removes prisoners worth at least the given vessels, weakest first; returns how many died.</summary>
        private static int TakeVessels(MobileParty party, int needed)
        {
            int burned = 0;
            var prisoners = party.PrisonRoster.GetTroopRoster()
                .Where(e => e.Character != null && !e.Character.IsHero && e.Number > 0)
                .OrderBy(e => e.Character.Tier).ToList();
            foreach (var element in prisoners)
            {
                if (needed <= 0) break;
                int value = VesselValue(element.Character);
                int take = Math.Min(element.Number, (needed + value - 1) / value);
                party.PrisonRoster.AddToCounts(element.Character, -take);
                needed -= take * value;
                burned += take;
            }
            return burned;
        }

        private static void Show(TextObject text) =>
            InformationManager.ShowInquiry(new InquiryData(new TextObject("{=dz_bind_title}Daemonbinding").ToString(),
                text.ToString(), true, false, new TextObject("{=dz_bind_ok}So be it").ToString(), null, null, null));
    }
}
