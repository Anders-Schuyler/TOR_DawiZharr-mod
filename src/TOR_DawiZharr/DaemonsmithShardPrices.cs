// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.AbilitySystem;
using TOR_Core.AbilitySystem.SpellBook;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Daemonsmiths teach for Blackshard, not gold (backlog "paying Daemonsmith trainers in Blackshard", Anders
    /// 2026-12-15). In the spell book our trainer opens (DaemonsmithTrainerBehavior.OpenSpellBook: trainer mode,
    /// TrainerCulture dawi_zharr), a Dawi-Zharr party pays TOR's gold price at Blackshard.Denars a shard, after TOR's
    /// own discounts (the Librarian perk): tier 1 50, tier 2 100, tier 3 250, tier 4 500 (TOR: 5,000 to 50,000 gold).
    /// The payer is the one TOR charges (the party leader for a companion), and the payer's culture decides: a caster of
    /// another culture in a Dawi-Zharr hall still pays gold, as TOR's code does. TOR's other trainers are untouched.
    /// Patches SpellItemVM (TOR_Core.AbilitySystem.SpellBook, checked at TOR 2af0872): RefreshValues writes the learn
    /// button's text (we rewrite it), ExecuteLearnSpell charges gold (we charge Blackshard instead and skip TOR's).
    /// </summary>
    internal static class DaemonsmithShardPrices
    {
        /// <summary>True while our trainer's spell book is open.</summary>
        private static bool OurBook()
        {
            var state = Game.Current?.GameStateManager?.ActiveState as SpellBookState;
            return state != null && state.IsTrainerMode && state.TrainerCulture == CultureGaps.CultureId;
        }

        // as TOR's ExecuteLearnSpell: a companion's lessons are paid by the party's owner
        private static Hero Payer(Hero hero) =>
            hero == null ? null : hero.IsPartyLeader ? hero : hero.PartyBelongedTo?.Owner ?? hero;

        private static bool PaysInShards(Hero student) =>
            OurBook() && Payer(student)?.Culture?.StringId == CultureGaps.CultureId;

        public static int Shards(Hero student, AbilityTemplate template)
        {
            int gold = template.GoldCost;
            var model = Campaign.Current?.Models?.GetAbilityModel();
            if (model != null) gold = model.GetSpellGoldCostForHero(student, template);
            return Math.Max(1, (int)Math.Round(gold / (float)Blackshard.Denars));
        }

        [HarmonyPatch(typeof(SpellItemVM), nameof(SpellItemVM.RefreshValues))]
        [PatchAtGameStart] // TOR UI class: patch once the game texts exist
        public static class LearnTextPatch
        {
            public static void Postfix(SpellItemVM __instance)
            {
                try
                {
                    var tr = Traverse.Create(__instance);
                    var student = tr.Property("Hero").GetValue<Hero>();
                    var template = tr.Property("Template").GetValue<AbilityTemplate>();
                    if (template == null || !PaysInShards(student)) return;
                    var text = new TextObject("{=dz_learn_spell_shards}Learn {SHARDS} Blackshard");
                    text.SetTextVariable("SHARDS", Shards(student, template));
                    __instance.LearnText = text.ToString();
                }
                catch (Exception e)
                {
                    ModLog.Error("Daemonsmith prices: learn text: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(SpellItemVM), "ExecuteLearnSpell")]
        [PatchAtGameStart] // TOR UI class: patch once the game texts exist
        public static class LearnPatch
        {
            public static bool Prefix(SpellItemVM __instance)
            {
                try
                {
                    var tr = Traverse.Create(__instance);
                    var student = tr.Property("Hero").GetValue<Hero>();
                    var template = tr.Property("Template").GetValue<AbilityTemplate>();
                    if (template == null || !PaysInShards(student)) return true;
                    var payer = Payer(student);
                    int price = Shards(student, template);
                    if (Blackshard.Balance(payer) >= price)
                    {
                        Blackshard.Add(payer, -price, LedgerBehavior.ToDaemonsmith);
                        student.AddAbility(template.StringID);
                        var done = new TextObject("{=dz_learned_spell_shards}{SPELL_NAME} learned for {SHARDS} Blackshard");
                        done.SetTextVariable("SPELL_NAME", template.Name);
                        done.SetTextVariable("SHARDS", price);
                        MBInformationManager.AddQuickInformation(done);
                        ModLog.Info("Daemonsmith prices: " + student.Name + " learned " + template.StringID + " for " + price + " Blackshard");
                    }
                    else
                    {
                        var poor = new TextObject("{=dz_spell_not_enough_shards}Not enough Blackshard ({HAVE} of {SHARDS})");
                        poor.SetTextVariable("HAVE", Blackshard.Balance(payer));
                        poor.SetTextVariable("SHARDS", price);
                        MBInformationManager.AddQuickInformation(poor);
                    }
                    __instance.RefreshValues();
                    return false;
                }
                catch (Exception e)
                {
                    ModLog.Error("Daemonsmith prices: learn: " + e.Message + "; TOR's gold price used");
                    return true;
                }
            }
        }
    }
}
