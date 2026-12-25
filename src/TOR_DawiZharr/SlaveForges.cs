// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The slave forges (Anders 2026-12-06: unique Dawi-Zharr mechanics instead of the Dawi's; TOR scan item 8). The
    /// Dawi-Zharr do not smith alone: slaves work the bellows, haul the ore and stoke the fires.
    /// - Smithing, smelting and refining cost the smith less stamina for every prisoner the party holds: 1% a
    ///   prisoner, at most 50%, while the party is led by a Dawi-Zharr (TORSmithingModel.ApplyEnergyCostModifiers,
    ///   which also holds the Dawi's Runelord and Grungni bonuses).
    /// - Crafting orders in Dawi-Zharr towns ask for what the Dawi-Zharr carry (axes, maces, dwarf and orc
    ///   weapons) instead of TOR's Empire fallback (TORSmithingModel.CultureAllowedCategories).
    /// </summary>
    internal static class SlaveForges
    {
        public const float ReductionPerPrisoner = 0.01f;
        public const float MaxReduction = 0.5f;

        public static void Register()
        {
            try
            {
                var table = (IDictionary)AccessTools.Field(typeof(TORSmithingModel), "CultureAllowedCategories").GetValue(null);
                table[CultureGaps.CultureId] = new System.Collections.Generic.HashSet<TemplateWeaponCategory>
                {
                    TemplateWeaponCategory.Axe, TemplateWeaponCategory.Mace,
                    TemplateWeaponCategory.DwarfWeapon, TemplateWeaponCategory.OrcWeapon,
                };
                ModLog.Info("slave forges: Dawi Zharr crafting orders added");
            }
            catch (Exception e)
            {
                ModLog.Error("slave forges: could not add the crafting order categories: " + e.Message);
            }
        }

        public static float Reduction(MobileParty party)
        {
            if (party?.LeaderHero?.Culture?.StringId != CultureGaps.CultureId || party.PrisonRoster == null) return 0f;
            int prisoners = party.PrisonRoster.TotalManCount - party.PrisonRoster.TotalHeroes;
            return Math.Min(MaxReduction, prisoners * ReductionPerPrisoner);
        }

        [HarmonyPatch(typeof(TORSmithingModel), "ApplyEnergyCostModifiers")]
        internal static class Stamina
        {
            private static void Postfix(Hero hero, ref int __result)
            {
                try
                {
                    float reduction = Reduction(hero?.PartyBelongedTo);
                    if (reduction > 0f) __result -= (int)MathF.Round(__result * reduction);
                }
                catch (Exception e)
                {
                    ModLog.Error("slave forges: model: " + e.Message);
                }
            }
        }
    }

    /// <summary>
    /// Zharr-Naggrund does not abandon its holdings (Anders 2026-12-06; TOR scan item 9). TOR destroys a kingdom
    /// once it holds no settlement, and its clans may then join a kingdom of the same culture or die out within
    /// four weeks (TORFactionDiscontinuationCampaignBehavior). For the Dawi-Zharr there is no other kingdom of their
    /// culture, so a lost war would end them for good. Instead:
    /// - The kingdom is not discontinued while one of its clans has a living lord: the Tower keeps its lords in the
    ///   field (TOR asks CampaignEvents.CanKingdomBeDiscontinuedEvent before it destroys a kingdom).
    /// - While it holds no town or castle, the Tower sends a fresh host each week: every lord party of the kingdom
    ///   gets hobgoblins, and every clan leader gold to raise more, so they can win a foothold back.
    /// </summary>
    internal sealed class ZharrNaggrundBehavior : CampaignBehaviorBase
    {
        public const int HobgoblinsPerParty = 12;
        public const int WildPerParty = 6;
        public const int GoldPerClan = 5000;
        private static readonly string[] Troops = { "tor_cd_hobgoblin_recruit", "tor_cd_hobgoblin_wild" };

        private bool _exiled;

        public override void RegisterEvents()
        {
            CampaignEvents.CanKingdomBeDiscontinuedEvent.AddNonSerializedListener(this, OnCanKingdomBeDiscontinued);
            CampaignEvents.WeeklyTickEvent.AddNonSerializedListener(this, OnWeeklyTick);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("dz_zharr_naggrund_exiled", ref _exiled);
        }

        // Only the Dawi-Zharr kingdom itself (2026-12-10): a player-founded kingdom of the culture was also kept alive
        // and resupplied before.
        private const string KingdomId = "dawi_zharr";
        private static bool IsOurs(Kingdom kingdom) => kingdom?.StringId == KingdomId;

        private static bool HasLivingLord(Kingdom kingdom) =>
            kingdom.Clans.Any(c => !c.IsEliminated && c.Heroes.Any(h => h.IsLord && h.IsAlive && !h.IsChild));

        private void OnCanKingdomBeDiscontinued(Kingdom kingdom, ref bool result)
        {
            if (result && IsOurs(kingdom) && HasLivingLord(kingdom))
            {
                result = false;
                ModLog.Info("zharr-naggrund: " + kingdom.StringId + " holds no settlement but is kept: its lords live");
            }
        }

        private void OnWeeklyTick()
        {
            try
            {
                foreach (var kingdom in Kingdom.All.Where(k => !k.IsEliminated && IsOurs(k)).ToList())
                {
                    bool exiled = kingdom.Fiefs.Count == 0;
                    if (exiled && !_exiled)
                        InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                            "{=dz_tower_sends}The Dawi Zharr have lost every fortress in the east. From Zharr-Naggrund, the Tower sends fresh hosts to win them back.").ToString(),
                            Colors.Red));
                    _exiled = exiled;
                    if (exiled) Resupply(kingdom);
                }
            }
            catch (Exception e)
            {
                ModLog.Error("zharr-naggrund: " + e.Message);
            }
        }

        private static void Resupply(Kingdom kingdom)
        {
            var hobgoblin = MBObjectManager().GetObject<CharacterObject>(Troops[0]);
            var wild = MBObjectManager().GetObject<CharacterObject>(Troops[1]);
            int parties = 0;
            foreach (var clan in kingdom.Clans.Where(c => !c.IsEliminated && c != Clan.PlayerClan))
            {
                if (clan.Leader != null && clan.Leader.IsAlive) GiveGoldAction.ApplyBetweenCharacters(null, clan.Leader, GoldPerClan, true);
                foreach (var component in clan.WarPartyComponents.ToList())
                {
                    var party = component.MobileParty;
                    if (party == null || !party.IsActive || party.MapEvent != null || party.LeaderHero == null) continue;
                    // never past the party's size limit (2026-12-10)
                    int room = Math.Max(0, party.Party.PartySizeLimit - party.Party.NumberOfAllMembers);
                    int hobs = Math.Min(HobgoblinsPerParty, room), wilds = Math.Min(WildPerParty, room - hobs);
                    if (hobgoblin != null && hobs > 0) party.MemberRoster.AddToCounts(hobgoblin, hobs);
                    if (wild != null && wilds > 0) party.MemberRoster.AddToCounts(wild, wilds);
                    parties++;
                }
            }
            ModLog.Info("zharr-naggrund: " + kingdom.StringId + " holds no fief; resupplied " + parties + " parties");
        }

        private static TaleWorlds.ObjectSystem.MBObjectManager MBObjectManager() => TaleWorlds.ObjectSystem.MBObjectManager.Instance;
    }
}
