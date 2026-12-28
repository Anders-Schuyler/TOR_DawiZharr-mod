// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Blackshard iron and the Winds of Magic (Anders 2026-12-27: "remove the daw zharr rule that they ignore armor weight penalty for
    /// winds of magic regen and instead only blackshard iron armor weights are ignored. which are all infernal guard- tier and higher
    /// armors plus all lords armor").
    /// TOR (TORAbilityModel.GetWindsRechargeRate, read at the commit of 2026-05-26 behind the installed v1.3.15) cuts the regeneration of
    /// a spellcaster in the player's party by max((armour weight * perks - 5) / 15, 0), as a factor: head, body, leg, glove and cape
    /// slots of the battle set, 5 weight free, the whole regeneration gone near 20, below nothing past that. It spares only vampire
    /// companions and players with the Arkayne or Warden of Talsyn perk; lords outside the player's party get a flat rate, no cut.
    /// Until today our patch set the cut to nothing for every character of the Dawi Zharr culture (CultureGaps.ArmourNoBurden, 2026-12-01).
    /// Now the cut is worked out again without the weight of the pieces listed in dz_custom_xmls/dz_blackshard_iron.xml. The rule is the
    /// iron's: it holds for whoever wears a listed piece, and a Dawi Zharr in other armour is cut like anyone.
    /// The list is data (tools/blackshard_iron.py checks it and writes the line in each piece's tooltip; validate.py runs the same checks).
    /// </summary>
    internal static class BlackshardIron
    {
        private const string ListFile = "dz_blackshard_iron.xml";
        private const float FreeWeight = 5f;    // TOR: "first 5 wt unpenalized, mage robes ish"
        private const float WeightPerWhole = 15f;

        private static readonly HashSet<string> Listed = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> Said = new Dictionary<string, string>();

        /// <summary>Reads the list. At module load, beside the item properties.</summary>
        public static void Load()
        {
            var path = TorDataMerge.CustomXmlPath(ListFile);
            if (!File.Exists(path))
            {
                ModLog.Error("Blackshard iron: missing " + path + ", every armour piece weighs on the Winds of Magic");
                return;
            }
            try
            {
                var doc = new XmlDocument();
                doc.Load(path);
                Listed.Clear();
                foreach (XmlNode node in doc.SelectNodes("/BlackshardIron/Item"))
                {
                    var id = node.Attributes?["id"]?.Value;
                    if (!string.IsNullOrEmpty(id)) Listed.Add(id);
                }
                ModLog.Info("Blackshard iron: " + Listed.Count + " armour pieces whose weight the Winds of Magic ignore");
            }
            catch (Exception e)
            {
                ModLog.Error("Blackshard iron: could not load " + ListFile + ": " + e.Message);
            }
        }

        /// <summary>
        /// A listed piece, or an enchanted or daemon-bound copy of one: TOR names a copy by the original's id, a number and, if it has
        /// one, the modifier's id (EnchantmentHelper). blackshard_iron.py makes sure no other piece of ours begins like a listed one.
        /// </summary>
        public static bool Is(ItemObject item)
        {
            var id = item?.StringId;
            if (string.IsNullOrEmpty(id)) return false;
            if (Listed.Contains(id)) return true;
            foreach (var listed in Listed)
                if (id.Length > listed.Length && char.IsDigit(id[listed.Length]) && id.StartsWith(listed, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>
        /// The armour's weight as the game adds it up (modifiers included), and the same without the pieces of Blackshard iron.
        /// False when no piece of it is worn.
        /// </summary>
        public static bool Weigh(Equipment equipment, out float all, out float counted)
        {
            all = equipment.GetTotalWeightOfArmor(true);
            counted = all;
            Equipment rest = null;
            for (var slot = EquipmentIndex.ArmorItemBeginSlot; slot < EquipmentIndex.ArmorItemEndSlot; slot++)
            {
                if (!Is(equipment[slot].Item)) continue;
                rest ??= new Equipment(equipment);
                rest[slot] = EquipmentElement.Invalid;
            }
            if (rest == null) return false;
            counted = rest.GetTotalWeightOfArmor(true);
            return true;
        }

        /// <summary>
        /// Installed TOR returns a plain float with no breakdown, so a postfix cannot change only the armour's term: the transpiler passes
        /// the cut (the method's only Mathf.Max call) through Adjust. TOR changed the method after the installed version (2026-06-26).
        /// The code put in reads argument 1 as a CharacterObject and a float from the stack, so on any other signature it would be
        /// invalid for every caster: the patch then leaves itself out (Prepare), and all armour weighs as TOR has it.
        /// </summary>
        [HarmonyPatch(typeof(TORAbilityModel), nameof(TORAbilityModel.GetWindsRechargeRate))]
        internal static class NoBurden
        {
            private static bool Prepare()
            {
                var methods = typeof(TORAbilityModel).GetMethods(AccessTools.all).Where(m => m.Name == "GetWindsRechargeRate").ToList();
                if (methods.Count == 1 && Fits(methods[0])) return true;
                ModLog.Error("Blackshard iron: TOR changed GetWindsRechargeRate, the rule is off (all armour weighs on the Winds of Magic)");
                return false;
            }

            internal static bool Fits(System.Reflection.MethodInfo method) =>
                !method.IsStatic && method.ReturnType == typeof(float)
                && method.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(CharacterObject) });

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                int anchors = 0;
                foreach (var instruction in instructions)
                {
                    yield return instruction;
                    if ((instruction.opcode == System.Reflection.Emit.OpCodes.Call || instruction.opcode == System.Reflection.Emit.OpCodes.Callvirt)
                        && instruction.operand is System.Reflection.MethodInfo method
                        && method.Name == "Max" && method.DeclaringType?.Name == "Mathf" && method.ReturnType == typeof(float))
                    {
                        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_1); // baseCharacter (arg 0 is the model)
                        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call,
                            AccessTools.Method(typeof(NoBurden), nameof(Adjust)));
                        anchors++;
                    }
                }
                if (anchors != 1)
                    ModLog.Error("Blackshard iron: expected 1 anchor in TOR's Winds of Magic regeneration, found " + anchors);
            }

            /// <summary>
            /// TOR's cut for this character, worked out again without the Blackshard iron. TOR's cut already holds whatever perks lighten
            /// the armour (Form Fitting Armor today): their share is read back from it rather than asked for again, so a perk TOR adds
            /// later is followed too. A cut of nothing stays nothing.
            /// </summary>
            public static float Adjust(float weightPenalty, CharacterObject character)
            {
                try
                {
                    var equipment = character?.Equipment;
                    if (weightPenalty <= 0f || equipment == null) return weightPenalty;
                    float cut = Cut(weightPenalty, equipment, out float all, out float counted);
                    if (counted < all) Say(character, all, counted, weightPenalty, cut);
                    return cut;
                }
                catch (Exception e)
                {
                    ModLog.Error("Blackshard iron: " + e.GetType().Name + ": " + e.Message);
                    return weightPenalty;
                }
            }

            /// <summary>The numbers alone, for Adjust and for the check outside the game (docs/HANDOFF.md, 2026-12-27).</summary>
            internal static float Cut(float weightPenalty, Equipment equipment, out float all, out float counted)
            {
                if (!Weigh(equipment, out all, out counted) || all <= 0f) return weightPenalty;
                float perks = (weightPenalty * WeightPerWhole + FreeWeight) / all;
                return Math.Max((counted * perks - FreeWeight) / WeightPerWhole, 0f);
            }

            /// <summary>One log line for a caster each time the numbers change (TOR asks every hour and for every screen).</summary>
            private static void Say(CharacterObject character, float all, float counted, float before, float after)
            {
                var text = "armour " + all.ToString("0.#") + ", of it " + (all - counted).ToString("0.#") + " Blackshard iron: cut of the Winds of Magic "
                           + before.ToString("0.##") + " -> " + after.ToString("0.##");
                var who = character.StringId ?? "?";
                lock (Said)
                {
                    if (Said.TryGetValue(who, out var last) && last == text) return;
                    Said[who] = text;
                }
                ModLog.Info("Blackshard iron: " + (character.Name?.ToString() ?? who) + ", " + text);
            }
        }
    }
}
