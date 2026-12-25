// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The prisoner tithe (Anders 2026-12-07: "the dawi-zharr controlled settlements should get a productivity bonus
    /// to the settlement and attached villages based upon the amount of prisoners sold to the tavern and/or forge").
    /// Every regular prisoner sold or handed into a Dawi-Zharr town or castle adds one slave to its tally: the
    /// tavern's ransom broker, the town menu's sell-all, AI lords and patrols selling or handing over prisoners (all of
    /// these go through the game's SellPrisonersAction and its OnPrisonerSold event), and the Forge Taskmaster
    /// (TaskmasterBehavior.TradeDone calls Record). Counted only while a Dawi-Zharr clan owns the place.
    /// Anders's answers (2026-12-07): every 10 slaves give +1% labour, at most +30% (300 slaves); the tally wears down
    /// 1% a day, as slaves are worked to death; everyone's sales count. While a Dawi-Zharr clan owns them, the labour
    /// raises the town's construction speed, its prosperity (flat, up to +1 a day at the cap), and its bound
    /// villages' production and hearth growth (PrisonerTithePatches). A new owner of another culture frees them:
    /// the tally is cleared.
    /// </summary>
    internal sealed class PrisonerTitheBehavior : CampaignBehaviorBase
    {
        public const float BonusPerSlave = 0.001f; // +1% per 10
        public const float MaxBonus = 0.30f; // reached at 300 slaves
        public const float MaxProsperity = 1f; // prosperity a day at the cap
        public const float DailyWear = 0.01f;
        private const float Forgotten = 0.5f; // a tally below this is dropped

        /// <summary>The running campaign's tithe, or null outside a campaign.</summary>
        public static PrisonerTitheBehavior Current { get; private set; }

        // settlementId -> slaves in the tally. Dictionary<string, float> is a container TOR_Core registers for saving
        // (TOR_Core SaveGameSystem/SaveableTypeDefiners.cs); vanilla does not.
        private Dictionary<string, float> _tally = new();

        public PrisonerTitheBehavior()
        {
            Current = this;
        }

        public override void RegisterEvents()
        {
            Current = this;
            CampaignEvents.OnPrisonerSoldEvent.AddNonSerializedListener(this, OnPrisonerSold);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this, OnOwnerChanged);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzPrisonerTithe", ref _tally);
            _tally ??= new Dictionary<string, float>();
        }

        private static bool IsDawiZharr(Clan clan) => clan?.Culture?.StringId == CultureGaps.CultureId;

        /// <summary>The town or castle whose tally counts for a settlement: itself, or a village's bound fief.</summary>
        private static Settlement Fief(Settlement settlement)
        {
            if (settlement == null) return null;
            if (settlement.IsTown || settlement.IsCastle) return settlement;
            return settlement.Village?.Bound;
        }

        /// <summary>Slaves in the tally of a town or castle, or of a village's bound fief.</summary>
        public float Tally(Settlement settlement)
        {
            var fief = Fief(settlement);
            return fief != null && _tally.TryGetValue(fief.StringId, out var slaves) ? slaves : 0f;
        }

        /// <summary>
        /// The labour bonus (0 to MaxBonus) for a town, castle or village, while a Dawi-Zharr clan owns it; else 0.
        /// </summary>
        public static float Bonus(Settlement settlement)
        {
            if (Current == null || settlement == null || !IsDawiZharr(settlement.OwnerClan)) return 0f;
            return Math.Min(MaxBonus, Current.Tally(settlement) * BonusPerSlave);
        }

        /// <summary>Adds sold or handed-over regular prisoners to a Dawi-Zharr town's or castle's tally.</summary>
        public static void Record(Settlement settlement, int prisoners, bool byPlayer)
        {
            var self = Current;
            var fief = Fief(settlement);
            if (self == null || fief == null || prisoners <= 0 || !IsDawiZharr(fief.OwnerClan)) return;
            self._tally.TryGetValue(fief.StringId, out var before);
            float after = before + prisoners;
            self._tally[fief.StringId] = after;
            if (!byPlayer) return;
            var text = new TextObject("{=dz_tithe_recorded}{COUNT} slaves go to the forges of {TOWN}. Its slave tally is now {TALLY}: +{BONUS}% labour in the town and its villages.")
                .SetTextVariable("COUNT", prisoners)
                .SetTextVariable("TOWN", fief.Name)
                .SetTextVariable("TALLY", (int)Math.Round(after))
                .SetTextVariable("BONUS", (int)Math.Round(Math.Min(MaxBonus, after * BonusPerSlave) * 100f));
            InformationManager.DisplayMessage(new InformationMessage(text.ToString()));
        }

        /// <summary>Takes a share of a fief's tally (a slave rising, SlaveRisk.cs); returns the slaves lost.</summary>
        public int Lose(Settlement settlement, float share)
        {
            var fief = Fief(settlement);
            if (fief == null || !_tally.TryGetValue(fief.StringId, out var slaves)) return 0;
            float lost = slaves * Math.Max(0f, Math.Min(1f, share));
            _tally[fief.StringId] = slaves - lost;
            return (int)Math.Round(lost);
        }

        private void OnPrisonerSold(PartyBase seller, PartyBase buyer, TroopRoster prisoners)
        {
            try
            {
                if (seller == null || prisoners == null) return;
                // The buyer is the town or castle (ransom broker, sell-all, AI lords and patrols). A fief's own dungeon
                // sold off daily has no buyer and is not counted: those prisoners were counted as they came in.
                var settlement = buyer?.Settlement ?? (seller.IsMobile ? seller.MobileParty.CurrentSettlement : null);
                Record(settlement, prisoners.TotalRegulars, seller == PartyBase.MainParty);
            }
            catch (Exception e)
            {
                ModLog.Error("prisoner tithe: " + e.Message);
            }
        }

        private void OnDailyTick()
        {
            try
            {
                foreach (var id in _tally.Keys.ToList())
                {
                    float left = _tally[id] * (1f - DailyWear);
                    if (left < Forgotten) _tally.Remove(id);
                    else _tally[id] = left;
                }
            }
            catch (Exception e)
            {
                ModLog.Error("tithe: daily: " + e.Message);
            }
        }

        private void OnOwnerChanged(Settlement settlement, bool openToClaim, Hero newOwner, Hero oldOwner, Hero capturer,
            ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail detail)
        {
            if (settlement == null || IsDawiZharr(newOwner?.Clan)) return;
            if (_tally.Remove(settlement.StringId))
                ModLog.Info("prisoner tithe: " + settlement.StringId + " taken by a non-Dawi Zharr clan, slaves freed");
        }
    }

    /// <summary>
    /// What the prisoner tithe's labour raises (PrisonerTitheBehavior.Bonus), each shown in the game's tooltip as
    /// "Slave labour". Patched at load: the vanilla classes' static constructors only build TextObjects, and TOR's two
    /// models are patched at load already (Holdings).
    /// </summary>
    internal static class PrisonerTithePatches
    {
        private static readonly TextObject LabourText = new TextObject("{=dz_slave_labour}Slave labour");

        /// <summary>Bound villages make more of their goods (on top of Holdings.MineOutput).</summary>
        [HarmonyPatch(typeof(TORVillageProductionCalculatorModel), nameof(TORVillageProductionCalculatorModel.CalculateDailyProductionAmount))]
        internal static class VillageProduction
        {
            private static void Postfix(Village village, ref ExplainedNumber __result)
            {
                try
                {
                    float bonus = PrisonerTitheBehavior.Bonus(village?.Settlement);
                    if (bonus > 0f) __result.AddFactor(bonus, LabourText);
                }
                catch (Exception e)
                {
                    ModLog.Error("tithe: village model: " + e.Message);
                }
            }
        }

        /// <summary>Bound villages grow faster (on top of Holdings.HearthScaling); a shrinking village is left be.</summary>
        [HarmonyPatch(typeof(TORSettlementProsperityModel), nameof(TORSettlementProsperityModel.CalculateHearthChange))]
        internal static class VillageHearth
        {
            private static void Postfix(Village village, ref ExplainedNumber __result)
            {
                try
                {
                    float bonus = PrisonerTitheBehavior.Bonus(village?.Settlement);
                    if (bonus > 0f && __result.ResultNumber > 0f) __result.AddFactor(bonus, LabourText);
                }
                catch (Exception e)
                {
                    ModLog.Error("tithe: village hearth: " + e.Message);
                }
            }
        }

        /// <summary>The town's prosperity: flat, up to MaxProsperity a day at the cap. TOR does not override it.</summary>
        [HarmonyPatch(typeof(DefaultSettlementProsperityModel), nameof(DefaultSettlementProsperityModel.CalculateProsperityChange))]
        internal static class TownProsperity
        {
            private static void Postfix(Town fortification, ref ExplainedNumber __result)
            {
                try
                {
                    float bonus = PrisonerTitheBehavior.Bonus(fortification?.Settlement);
                    if (bonus > 0f)
                        __result.Add(bonus / PrisonerTitheBehavior.MaxBonus * PrisonerTitheBehavior.MaxProsperity, LabourText);
                }
                catch (Exception e)
                {
                    ModLog.Error("tithe: fortification model: " + e.Message);
                }
            }
        }

        /// <summary>
        /// The town's or castle's construction speed. Town.Construction reads CalculateDailyConstructionPower; the days
        /// shown to finish a project read CalculateDailyConstructionPowerWithoutBoost, so both get it.
        /// </summary>
        [HarmonyPatch(typeof(DefaultBuildingConstructionModel), nameof(DefaultBuildingConstructionModel.CalculateDailyConstructionPower))]
        internal static class Construction
        {
            private static void Postfix(Town town, ref ExplainedNumber __result)
            {
                try
                {
                    float bonus = PrisonerTitheBehavior.Bonus(town?.Settlement);
                    if (bonus > 0f) __result.AddFactor(bonus, LabourText);
                }
                catch (Exception e)
                {
                    ModLog.Error("tithe: town model: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(DefaultBuildingConstructionModel), nameof(DefaultBuildingConstructionModel.CalculateDailyConstructionPowerWithoutBoost))]
        internal static class ConstructionEstimate
        {
            private static void Postfix(Town town, ref int __result)
            {
                try
                {
                    float bonus = PrisonerTitheBehavior.Bonus(town?.Settlement);
                    if (bonus > 0f && __result > 0) __result = MathF.Round(__result * (1f + bonus));
                }
                catch (Exception e)
                {
                    ModLog.Error("tithe: town int model: " + e.Message);
                }
            }
        }
    }
}
