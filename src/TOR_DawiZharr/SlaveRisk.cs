// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Slave risk in towns (backlog 2026-12-14, from the brainstorm; built when Anders said "work the backlog"): the more
    /// slaves a Dawi-Zharr town or castle works (its labour tally, PrisonerTithe.cs), the more danger, unless the garrison
    /// holds them. In lore the Black Orcs led the great revolt, so a rising here is led by one.
    /// - Held: each garrison soldier holds 2 slaves, a seasoned hobgoblin (tier 4+, Escapes.IsOverseer) holds 5.
    ///   Slaves past that are restless.
    /// - Loyalty: -1 a day for every 50 restless slaves, at most -3 ("Restless slaves" in the tooltip). That feeds the
    ///   game's own rebellion, which against a Dawi-Zharr owner is already a slave rising (RebelArmies.cs).
    /// - Risings: each week a town with restless slaves may rise, 1% for every 8 restless, at most 30%. The garrison
    ///   puts it down: it loses 1 soldier for every 8 restless slaves (never more than a third), the tally loses a
    ///   quarter (slaves killed or fled), and the town loses prosperity (1 for every 4 restless), security (10) and
    ///   loyalty (5). The owner, if it is the player's clan, is told.
    /// Hashut's Ledger shows a town's restless slaves and its weekly chance.
    /// </summary>
    internal sealed class SlaveRiskBehavior : CampaignBehaviorBase
    {
        public static int HeldPerSoldier => DzSettings.TownSlavesHeldPerSoldier;
        public static int HeldPerOverseer => DzSettings.TownSlavesHeldPerOverseer;
        public const float RestlessPerLoyalty = 50f, MaxLoyaltyLoss = 3f;
        public const float RestlessPerChancePoint = 8f;
        public static float MaxChance => DzSettings.TownRisingMaxChance;
        public const float RestlessPerDeath = 8f, MaxGarrisonLoss = 1f / 3f;
        public const float TallyLost = 0.25f, RestlessPerProsperity = 4f, SecurityLost = 10f, LoyaltyLost = 5f;

        public override void RegisterEvents() => CampaignEvents.WeeklyTickEvent.AddNonSerializedListener(this, Weekly);

        public override void SyncData(IDataStore dataStore) { }

        /// <summary>Slaves the garrison holds down.</summary>
        public static int Held(Town town)
        {
            var roster = town?.GarrisonParty?.MemberRoster;
            if (roster == null) return 0;
            int held = 0;
            foreach (var e in roster.GetTroopRoster())
                if (e.Character != null && !e.Character.IsHero)
                    held += (e.Number - e.WoundedNumber) * (EscapesBehavior.IsOverseer(e.Character) ? HeldPerOverseer : HeldPerSoldier);
            return held;
        }

        /// <summary>Slaves past what the garrison holds, in a town or castle a Dawi-Zharr clan owns; else 0.</summary>
        public static int Restless(Settlement settlement)
        {
            var town = settlement?.Town;
            if (town == null || PrisonerTitheBehavior.Current == null || settlement.OwnerClan?.Culture?.StringId != CultureGaps.CultureId) return 0;
            return Math.Max(0, (int)PrisonerTitheBehavior.Current.Tally(settlement) - Held(town));
        }

        public static float LoyaltyLoss(int restless) => Math.Min(MaxLoyaltyLoss, (float)Math.Floor(restless / RestlessPerLoyalty));

        public static float WeeklyChance(int restless) => Math.Min(MaxChance, restless / RestlessPerChancePoint / 100f);

        private void Weekly()
        {
            foreach (var settlement in Settlement.All.Where(s => s.IsTown || s.IsCastle).ToList())
            {
                try
                {
                    int restless = Restless(settlement);
                    if (restless <= 0 || MBRandom.RandomFloat >= WeeklyChance(restless)) continue;
                    Rise(settlement, restless);
                }
                catch (Exception e)
                {
                    ModLog.Error("slave risk: " + settlement?.StringId + ": " + e.Message);
                }
            }
        }

        private static void Rise(Settlement settlement, int restless)
        {
            var town = settlement.Town;
            int dead = 0;
            var roster = town.GarrisonParty?.MemberRoster;
            if (roster != null)
            {
                int regulars = roster.TotalRegulars;
                int toKill = Math.Min((int)Math.Ceiling(restless / RestlessPerDeath), (int)(regulars * MaxGarrisonLoss));
                while (toKill > 0)
                {
                    var stacks = roster.GetTroopRoster().Where(e => e.Character != null && !e.Character.IsHero && e.Number > 0).ToList();
                    if (stacks.Count == 0) break;
                    var e = stacks[MBRandom.RandomInt(stacks.Count)];
                    int wounded = e.Number - e.WoundedNumber > 0 ? 0 : 1; // a stack of wounded loses a wounded man
                    roster.AddToCounts(e.Character, -1, false, -wounded);
                    dead++;
                    toKill--;
                }
            }
            int lost = PrisonerTitheBehavior.Current?.Lose(settlement, TallyLost) ?? 0;
            float prosperity = restless / RestlessPerProsperity;
            town.Prosperity = Math.Max(0f, town.Prosperity - prosperity);
            town.Security = Math.Max(0f, town.Security - SecurityLost);
            town.Loyalty = Math.Max(0f, town.Loyalty - LoyaltyLost);
            ModLog.Info("slave risk: " + settlement.StringId + " rose (" + restless + " restless): " + dead + " of the garrison dead, "
                + lost + " slaves lost, -" + prosperity.ToString("0") + " prosperity");
            if (settlement.OwnerClan != Clan.PlayerClan) return;
            InformationManager.DisplayMessage(new InformationMessage(
                new TextObject("{=dz_slave_rising}The slaves of {TOWN} rise behind a Black Orc and burn the lower forges. The garrison puts them down: {DEAD} soldiers dead, {LOST} slaves killed or fled. A bigger garrison, or seasoned hobgoblin overseers, would have held them.")
                    .SetTextVariable("TOWN", settlement.Name).SetTextVariable("DEAD", dead).SetTextVariable("LOST", lost).ToString(),
                Color.FromUint(0xFFD08040)));
        }

        /// <summary>"Restless slaves" in a Dawi-Zharr town's or castle's loyalty.</summary>
        [HarmonyPatch(typeof(TORSettlementLoyaltyModel), nameof(TORSettlementLoyaltyModel.CalculateLoyaltyChange))]
        internal static class RestlessLoyalty
        {
            private static void Postfix(Town town, ref ExplainedNumber __result)
            {
                try
                {
                    float loss = LoyaltyLoss(Restless(town?.Settlement));
                    if (loss > 0f) __result.Add(-loss, new TextObject("{=dz_restless_slaves}Restless slaves"));
                }
                catch (Exception e)
                {
                    ModLog.Error("slave risk, loyalty: " + e.Message);
                }
            }
        }
    }
}
