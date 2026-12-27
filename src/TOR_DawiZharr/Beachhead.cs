// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Keeps the Dawi-Zharr beachhead alive (Anders, 2026-12-01). A test campaign held all three fiefs past day 100
    /// but lost them to Ostermark by day ~207: three poor fiefs on two fronts (Red Eye and the Empire) could not replace
    /// losses. Two answers, both lore fits for an expedition fed by Zharr-Naggrund: fortress militia, and a convoy of
    /// fresh troops every two weeks while the kingdom still holds a fief.
    /// </summary>
    internal static class Beachhead
    {
        public const string KingdomId = "dawi_zharr";

        private static bool OwnedByDawiZharr(Settlement settlement) =>
            settlement?.OwnerClan?.Culture?.StringId == CultureGaps.CultureId;

        // ---------- Fortress holds: militia

        public const float TownMilitiaBonus = 2f;    // per day, on top of TOR's +2 for towns
        public const float CastleMilitiaBonus = 1f;  // per day, on top of TOR's +1 for castles
        public const float VeteranMilitiaBonus = 0.15f;

        // The game retires this share of the militia every day ("Retired" in the tooltip; 373.65 -> -9.34 in game,
        // i.e. 2.5%), so militia settles where daily gains equal retirement. Hell-Forge Discipline gives back this
        // share of it: a quarter since the rebalance (design review 2.16; was half), so militia settles about a third higher.
        public const float GameRetiredRate = 0.025f;
        public const float RetirementGivenBack = 0.25f;

        /// <summary>
        /// Dawi-Zharr towns and castles raise militia faster (TOR: towns +2 to +4, castles +1 to +2) and keep more of
        /// it (a quarter of the daily retirement given back).
        /// </summary>
        [HarmonyPatch(typeof(TORSettlementMilitiaModel), nameof(TORSettlementMilitiaModel.CalculateMilitiaChange))]
        internal static class FortressMilitia
        {
            private static void Postfix(Settlement settlement, ref ExplainedNumber __result)
            {
                try
                {
                    if (!OwnedByDawiZharr(settlement) || !(settlement.IsTown || settlement.IsCastle)) return;
                    __result.Add(settlement.IsTown ? TownMilitiaBonus : CastleMilitiaBonus,
                        new TextObject("{=str_dz_hellforge_watch}Hell-Forge Watch"));
                    var givenBack = settlement.Militia * GameRetiredRate * RetirementGivenBack;
                    if (givenBack > 0f)
                        __result.Add(givenBack, new TextObject("{=str_dz_hellforge_discipline}Hell-Forge Discipline"));
                }
                catch (Exception e)
                {
                    ModLog.Error("beachhead: model: " + e.Message);
                }
            }
        }

        /// <summary>More of the new militia are veterans (the culture's elite militia: Warriors and Blunderbussers).</summary>
        [PatchAtGameStart] // the model's static constructor reads game texts (str_culture): not while modules load (CLAUDE.md; review 2026-12-26)
        [HarmonyPatch(typeof(DefaultSettlementMilitiaModel), nameof(DefaultSettlementMilitiaModel.CalculateVeteranMilitiaSpawnChance))]
        internal static class FortressVeteranMilitia
        {
            private static void Postfix(Settlement settlement, ref ExplainedNumber __result)
            {
                try
                {
                    if (OwnedByDawiZharr(settlement) && (settlement.IsTown || settlement.IsCastle))
                        __result.Add(VeteranMilitiaBonus, new TextObject("{=str_dz_hellforge_watch}Hell-Forge Watch"));
                }
                catch (Exception e)
                {
                    ModLog.Error("beachhead: veteran militia: " + e.Message);
                }
            }
        }
    }

    /// <summary>
    /// Hell-Forge convoys: every second week Zharr-Naggrund reinforces the beachhead. AI Dawi-Zharr lord parties below
    /// half their size limit get a package of troops (capped by free space), and garrisons below a floor get a smaller
    /// one. Skips parties in battle and settlements under siege; stops once the kingdom holds no town or castle, so a
    /// destroyed beachhead does not come back. Player parties are never touched. None comes while the slave revolt's
    /// Iron Gang holds the road (SlaveRevoltBehavior.RoadCut, 2026-12-06).
    /// </summary>
    public class HellForgeConvoyBehavior : CampaignBehaviorBase
    {
        private const int WeeksBetweenConvoys = 2;
        private const float LordPartyThreshold = 0.5f;
        // Were 150 / 80, then 300 / 200 (Anders 2026-12-01: The Veldt fell at about day 156); 200 / 120 since the rebalance
        // (design review 2.16), about what a TOR town or castle starts with. If the AI-only run loses the beachhead, step up
        // as docs/BALANCE.md says.
        private const int TownGarrisonFloor = 200;
        private const int CastleGarrisonFloor = 120;

        // Dwarfs halved (Anders 2026-12-11, review "dwarfs are not rare in practice"): 3 a lord (was 6) and 4 a
        // garrison (was 7) every second week; hobgoblins make up the numbers, so a package is as large as before.
        private static readonly (string id, int count)[] LordPackage =
        {
            ("tor_cd_hobgoblin_cutthroat", 9), ("tor_cd_hobgoblin_wild", 8),
            ("tor_cd_clansman", 1), ("tor_cd_warrior", 1), ("tor_cd_blunderbusser", 1),
        };

        private static readonly (string id, int count)[] GarrisonPackage =
        {
            ("tor_cd_hobgoblin_wild", 13), ("tor_cd_clansman", 2), ("tor_cd_blunderbusser", 1), ("tor_cd_infernal_guard", 1),
        };

        public override void RegisterEvents()
        {
            CampaignEvents.WeeklyTickEvent.AddNonSerializedListener(this, OnWeeklyTick);
            CampaignEvents.OnSiegeEventStartedEvent.AddNonSerializedListener(this, OnSiegeStarted);
        }

        public override void SyncData(IDataStore dataStore) { } // stateless: the week number decides

        // for the AI-only run (docs/BALANCE.md, "The kingdom"): one log line a week, and one for each siege of ours
        private static readonly string[] Neighbours = { "karak_kadrin", "ostermark", "bloody_spearz", "crooked_eye" };

        private static void KingdomReport()
        {
            try
            {
                var ours = Kingdom.All.FirstOrDefault(k => k.StringId == Beachhead.KingdomId);
                if (ours == null) return;
                int day = (int)Campaign.Current.Models.CampaignTimeModel.CampaignStartTime.ElapsedDaysUntilNow;
                var lords = ours.Clans.Where(c => c != Clan.PlayerClan).SelectMany(c => c.AliveLords).Where(h => !h.IsChild).ToList();
                var parties = lords.Select(h => h.PartyBelongedTo).Where(p => p != null && lords.Contains(p.LeaderHero)).Distinct().ToList();
                var fiefs = ours.Fiefs.Select(f => $"{f.Settlement.StringId} militia {f.Settlement.Militia:0} garrison {f.GarrisonParty?.MemberRoster.TotalManCount ?? 0} food {f.FoodStocks:0}");
                var wars = Kingdom.All.Where(k => k != ours && !k.IsEliminated && k.IsAtWarWith(ours)).Select(k => k.StringId);
                var others = Kingdom.All.Where(k => Neighbours.Contains(k.StringId)).Select(k => $"{k.StringId} {k.Fiefs.Count} fiefs, strength {k.CurrentTotalStrength:0}");
                ModLog.Info($"kingdom report: day {day}; {ours.Fiefs.Count} fiefs [{string.Join(", ", fiefs)}]; {lords.Count} lords, {parties.Count} lead {parties.Sum(p => p.MemberRoster.TotalManCount)} men, "
                    + $"{lords.Count(h => h.IsPrisoner)} prisoners; strength {ours.CurrentTotalStrength:0}; at war with {string.Join(", ", wars)}; {string.Join("; ", others)}");
            }
            catch (Exception e)
            {
                ModLog.Error("kingdom report: " + e.Message);
            }
        }

        private static void OnSiegeStarted(SiegeEvent siege)
        {
            if (siege?.BesiegedSettlement?.MapFaction?.StringId == Beachhead.KingdomId)
                ModLog.Info($"kingdom report: {siege.BesiegerCamp?.LeaderParty?.MapFaction?.StringId} besieges {siege.BesiegedSettlement.StringId}");
        }

        private void OnWeeklyTick()
        {
            KingdomReport();
            try
            {
                if ((int)Math.Floor(CampaignTime.Now.ToWeeks) % WeeksBetweenConvoys != 0) return;
                var kingdom = Kingdom.All.FirstOrDefault(k => k.StringId == Beachhead.KingdomId);
                if (kingdom == null || kingdom.IsEliminated) return;
                var fiefs = kingdom.Fiefs.Where(f => f.IsTown || f.IsCastle).ToList();
                if (fiefs.Count == 0) return;
                if (SlaveRevoltBehavior.RoadCut())
                {
                    // the slave revolt's part 2: the Iron Gang holds the road (SlaveRevolt.cs)
                    ModLog.Info("Hell-Forge convoy: the Iron Gang holds the road, no convoy this time");
                    InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=dz_convoy_cut}The Iron Gang holds the road: no Hell-Forge convoy reached the beachhead.").ToString()));
                    return;
                }

                int lords = 0, lordTroops = 0, garrisons = 0, garrisonTroops = 0;
                foreach (var clan in kingdom.Clans)
                {
                    foreach (var component in clan.WarPartyComponents.ToList())
                    {
                        var party = component.MobileParty;
                        // never the player's clan (2026-12-10: its companion-led parties were fed too)
                        if (party == null || party == MobileParty.MainParty || party.ActualClan == Clan.PlayerClan || !party.IsActive || party.IsDisbanding
                            || party.MapEvent != null || party.LeaderHero == null) continue;
                        var limit = party.Party.PartySizeLimit;
                        var size = party.MemberRoster.TotalManCount;
                        if (size >= limit * LordPartyThreshold) continue;
                        var added = Give(party, LordPackage, limit - size);
                        if (added > 0) { lords++; lordTroops += added; }
                    }
                }

                var fiefReport = new List<string>();
                foreach (var town in fiefs)
                {
                    var settlement = town.Settlement;
                    var floor = town.IsTown ? TownGarrisonFloor : CastleGarrisonFloor;
                    if (settlement.IsUnderSiege) { fiefReport.Add(settlement.StringId + " under siege"); continue; }
                    if (town.GarrisonParty == null)
                    {
                        // A fief can be left with no garrison party at all; the first convoys skipped those.
                        settlement.AddGarrisonParty();
                        if (town.GarrisonParty == null) { fiefReport.Add(settlement.StringId + " no garrison"); continue; }
                    }
                    var garrison = town.GarrisonParty;
                    var before = garrison.MemberRoster.TotalManCount;
                    if (before >= floor) { fiefReport.Add($"{settlement.StringId} {before}/{floor}"); continue; }
                    // within the garrison's limit (review 2026-12-10: unlimited, the surplus deserted or cost wages)
                    var added = Give(garrison, GarrisonPackage, Math.Max(0, garrison.Party.PartySizeLimit - before));
                    fiefReport.Add($"{settlement.StringId} {before}+{added}/{floor}");
                    if (added > 0) { garrisons++; garrisonTroops += added; }
                }

                ModLog.Info($"Hell-Forge convoy: {lordTroops} troops to {lords} lord parties, {garrisonTroops} to {garrisons} garrisons"
                    + $" [{string.Join(", ", fiefReport)}]");
                if ((lords > 0 || garrisons > 0) && Clan.PlayerClan?.Kingdom == kingdom)
                {
                    InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                        "{=str_dz_convoy_arrived}A Hell-Forge convoy from Zharr-Naggrund reinforces the Dawi Zharr.").ToString()));
                }
            }
            catch (Exception e)
            {
                ModLog.Error("beachhead: weekly: " + e.Message);
            }
        }

        /// <summary>Adds the package to the party, stopping at the given free space. Returns troops added.</summary>
        private static int Give(MobileParty party, IEnumerable<(string id, int count)> package, int space)
        {
            int added = 0;
            foreach (var (id, count) in package)
            {
                if (space - added <= 0) break;
                var troop = MBObjectManager.Instance.GetObject<CharacterObject>(id);
                if (troop == null) continue;
                var n = Math.Min(count, space - added);
                party.MemberRoster.AddToCounts(troop, n, false, 0, 0, true, -1);
                added += n;
            }
            return added;
        }
    }
}
