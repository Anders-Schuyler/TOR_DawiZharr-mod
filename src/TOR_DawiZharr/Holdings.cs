// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Dawi-Zharr holdings: the culture rules TOR keys on culture ids and gives the Dawi but not us (TOR scan,
    /// Anders 2026-12-06). Village growth, mines, town loyalty and the rule of conquered towns.
    /// </summary>
    internal static class Holdings
    {
        private static bool IsDawiZharr(CultureObject culture) => culture?.StringId == CultureGaps.CultureId;

        private static bool IsMine(Village village)
        {
            var id = village?.VillageType?.StringId;
            return id == "iron_mine" || id == "silver_mine" || id == "salt_mine" || id == "clay_mine";
        }

        /// <summary>
        /// Village growth x4 (Anders: "dawi-zharr should get a x4 bonus"; TOR gives Empire and Bretonnia x2, Dawi and
        /// elves x3). TOR's TORSettlementProsperityModel scales both the hearth tiers (where growth slows) and the
        /// daily change by the owner clan's culture, from a private table; we add our culture to it. Slaves are
        /// taken in every raid, so the villages fill up fast.
        /// </summary>
        internal static class HearthScaling
        {
            public const float Multiplier = 4f;

            public static void Register()
            {
                try
                {
                    var model = typeof(TORSettlementProsperityModel);
                    var table = (IDictionary)AccessTools.Field(model, "ScalingByCultureId").GetValue(null);
                    var settings = AccessTools.Inner(model, "HearthScalingSettings");
                    table[CultureGaps.CultureId] = Activator.CreateInstance(settings, Multiplier, Multiplier);
                    ModLog.Info("village growth: Dawi Zharr hearth scaling x" + Multiplier);
                }
                catch (Exception e)
                {
                    ModLog.Error("village growth: could not add the Dawi Zharr hearth scaling: " + e.Message);
                }
            }
        }

        /// <summary>
        /// The slave mines (Anders: "add a mining bonus for dawi-zharr villages, extra wolf mounts, iron, blackshard
        /// iron"). TOR doubles iron, silver and salt in Dawi villages; ours get the same for their mines, and their
        /// wolf farms breed twice the wolves. Extra goods every village makes on top (DawiZharrMinesBehavior) and the
        /// Blackshard the player's own villages pay (MineBlackshard) are below.
        /// </summary>
        [HarmonyPatch(typeof(TORVillageProductionCalculatorModel), nameof(TORVillageProductionCalculatorModel.CalculateDailyProductionAmount))]
        internal static class MineOutput
        {
            public const float MineFactor = 1f; // +100%, as TOR's Dawi
            public const float WolfFactor = 1f;
            private static readonly TextObject MinesText = new TextObject("{=dz_slave_mines}Slave mines");
            private static readonly TextObject PensText = new TextObject("{=dz_wolf_pens}Hobgoblin wolf pens");

            private static void Postfix(Village village, ItemObject item, ref ExplainedNumber __result)
            {
                try
                {
                    if (village?.Settlement == null || item == null || !IsDawiZharr(village.Settlement.Culture)) return;
                    var category = item.ItemCategory;
                    if (category == DefaultItemCategories.Iron || category == DefaultItemCategories.Silver ||
                        category == DefaultItemCategories.Salt || category == DefaultItemCategories.Clay)
                        __result.AddFactor(MineFactor, MinesText);
                    else if (item.IsMountable && item.StringId.Contains("wolf"))
                        __result.AddFactor(WolfFactor, PensText);
                }
                catch (Exception e)
                {
                    ModLog.Error("holdings: production: " + e.Message);
                }
            }
        }

        /// <summary>
        /// Blackshard from the mines: the player's own Dawi-Zharr villages pay into their Blackshard each day, 1 a
        /// village and 3 a mine, while not raided. Shown in TOR's daily resource breakdown. Only the player has a
        /// culture resource in TOR, so AI clans get nothing here (they have the extra goods instead).
        /// </summary>
        // Patched at game start, not at load: patching runs TORCustomResourceModel's static constructor, which needs
        // the game texts (crashlog8, PatchAtGameStartAttribute).
        [HarmonyPatch(typeof(TORCustomResourceModel), nameof(TORCustomResourceModel.GetCultureSpecificCustomResourceChange))]
        [PatchAtGameStart]
        internal static class MineBlackshard
        {
            public const int PerVillage = 1;
            public const int PerMine = 3;
            private static readonly TextObject Text = new TextObject("{=dz_mine_blackshard}Blackshard from your mines");

            public static int DailyYield(Clan clan)
            {
                if (clan == null) return 0;
                int total = 0;
                foreach (var settlement in clan.Settlements)
                {
                    var village = settlement.Village;
                    if (village == null || village.VillageState != Village.VillageStates.Normal) continue;
                    if (!IsDawiZharr(settlement.Culture)) continue;
                    total += IsMine(village) ? PerMine : PerVillage;
                }
                return total;
            }

            private static void Postfix(Hero hero, string resourceid, ref ExplainedNumber __result)
            {
                try
                {
                    if (hero == null || hero != Hero.MainHero || resourceid != Blackshard.Id) return;
                    if (hero.PartyBelongedTo == null) return; // TOR returns an empty number then
                    int yield = DailyYield(hero.Clan);
                    if (yield > 0) __result.Add(yield, Text);
                }
                catch (Exception e)
                {
                    ModLog.Error("holdings: resource: " + e.Message);
                }
            }
        }

        /// <summary>
        /// Town loyalty (Anders: "build the loyalty bonus for dawi-zharr towns. also dawi-zharr should get a
        /// 'subjugation' bonus to help rule non-culture towns"). TOR gives culture bonuses only to Dawi and greenskin
        /// players. For any Dawi-Zharr owner, AI lords too (so the kingdom keeps its towns):
        /// - Iron Rule of Hashut: +2 in towns of their own culture.
        /// - Subjugation: in towns of another culture, +1, +1 more with 100 troops in the garrison and +1 more with
        ///   200. The Dawi-Zharr rule conquered towns with chains and fear, so the bigger the garrison, the quieter
        ///   the streets. At most +3, which offsets the game's penalty for an owner of another culture.
        /// </summary>
        [HarmonyPatch(typeof(TORSettlementLoyaltyModel), nameof(TORSettlementLoyaltyModel.CalculateLoyaltyChange))]
        internal static class Loyalty
        {
            public const float IronRule = 2f;
            public const int GarrisonStep = 100;
            private static readonly TextObject IronRuleText = new TextObject("{=dz_iron_rule}Iron Rule of Hashut");
            private static readonly TextObject SubjugationText = new TextObject("{=dz_subjugation}Subjugation");

            public static float SubjugationFor(Town town)
            {
                int garrison = town?.GarrisonParty?.MemberRoster?.TotalManCount ?? 0;
                return 1f + Math.Min(2, garrison / GarrisonStep);
            }

            private static void Postfix(Town town, ref ExplainedNumber __result)
            {
                try
                {
                    var owner = town?.OwnerClan;
                    if (owner == null || !IsDawiZharr(owner.Culture)) return;
                    if (IsDawiZharr(town.Culture)) __result.Add(IronRule, IronRuleText);
                    else __result.Add(SubjugationFor(town), SubjugationText);
                }
                catch (Exception e)
                {
                    ModLog.Error("holdings: town: " + e.Message);
                }
            }
        }
    }

    /// <summary>
    /// Goods the slaves dig and breed in every Dawi-Zharr village on top of its own trade (see Holdings.MineOutput):
    /// iron ore from every village that is not a mine already, and wolves for the hobgoblin wolf riders. Added to the
    /// village's stock each day, like its own production, so villagers carry them to market. Fractions are rolled.
    /// </summary>
    internal sealed class DawiZharrMinesBehavior : CampaignBehaviorBase
    {
        public const float IronPerDay = 1f;
        public const float WolvesPerDay = 0.1f; // each of the two wolf breeds

        private static readonly string[] WolfIds = { "tor_greenskin_mount_wolf_001", "tor_greenskin_mount_wolf_004" };
        private ItemObject _iron;
        private ItemObject[] _wolves;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.DailyTickSettlementEvent.AddNonSerializedListener(this, OnDailyTickSettlement);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            _iron = MBObjectManager.Instance.GetObject<ItemObject>("iron");
            _wolves = Array.ConvertAll(WolfIds, id => MBObjectManager.Instance.GetObject<ItemObject>(id));
            if (_iron == null) ModLog.Error("mines: no iron ore item 'iron'");
            if (Array.Exists(_wolves, w => w == null)) ModLog.Error("mines: a wolf mount item is missing");
        }

        private void OnDailyTickSettlement(Settlement settlement)
        {
            try
            {
                var village = settlement?.Village;
                if (village == null || village.VillageState != Village.VillageStates.Normal) return;
                if (settlement.Culture?.StringId != CultureGaps.CultureId) return;
                if (_iron != null && village.VillageType?.PrimaryProduction?.ItemCategory != DefaultItemCategories.Iron)
                    Add(settlement, _iron, IronPerDay);
                foreach (var wolf in _wolves)
                    if (wolf != null) Add(settlement, wolf, WolvesPerDay);
            }
            catch (Exception e)
            {
                ModLog.Error("mines: " + e.Message);
            }
        }

        private static void Add(Settlement settlement, ItemObject item, float perDay)
        {
            int count = (int)perDay;
            if (MBRandom.RandomFloat < perDay - count) count++;
            if (count > 0) settlement.ItemRoster.AddToCounts(item, count);
        }
    }
}
