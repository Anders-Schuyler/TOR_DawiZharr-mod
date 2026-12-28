// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Blackshard for parties other than the player's own (review 2026-12-10, idea 6). TOR charges a promotion's
    /// Blackshard only on the player's party screen; its CanPartyUpgradeTroopToTarget resource check is empty (at
    /// 2af0872), so AI lords and the player's companions promoted into the elite lines for free.
    /// Now every clan has a budget: Dawi-Zharr clans earn WeeklyStipend a week, what their lords' machines burn in
    /// that week (MachineCampaign.cs), and the Forge's yield (Blackshard.YieldFor) for prisoners their parties sell; the
    /// player's clan pays from the player's own Blackshard. The game's daily promotions (PartyUpgraderCampaignBehavior) are cut to what the budget pays for and charged afterwards.
    /// </summary>
    internal sealed class AiBlackshardBehavior : CampaignBehaviorBase
    {
        private static int WeeklyStipend => DzSettings.LordClanWeeklyBlackshard;
        private static int Cap => DzSettings.LordClanBlackshardCap;

        private Dictionary<string, int> _budget = new();

        public static AiBlackshardBehavior Current => Campaign.Current?.GetCampaignBehavior<AiBlackshardBehavior>();

        public override void RegisterEvents()
        {
            CampaignEvents.WeeklyTickEvent.AddNonSerializedListener(this, Weekly);
            CampaignEvents.OnPrisonerSoldEvent.AddNonSerializedListener(this, OnPrisonerSold);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzAiBlackshard", ref _budget);
            _budget ??= new Dictionary<string, int>();
        }

        private static bool IsDawiZharr(Clan clan) => clan != null && !clan.IsEliminated && clan.Culture?.StringId == CultureGaps.CultureId;

        private void Weekly()
        {
            try
            {
                foreach (var clan in Clan.All.Where(c => c != Clan.PlayerClan && IsDawiZharr(c)))
                    Earn(clan, WeeklyStipend + Fuel(clan));
                foreach (var id in _budget.Keys.Where(id => Clan.All.All(c => c.StringId != id || c.IsEliminated)).ToList())
                    _budget.Remove(id);
            }
            catch (Exception e)
            {
                ModLog.Error("ai blackshard: weekly: " + e.Message);
            }
        }

        /// <summary>A week's Blackshard for the machines of a clan's lords (review 2026-12-24, item 1.7): they burn 70 a week each, so with the stipend
        /// alone their clan could never save for a Hellbound promotion as others can.</summary>
        private static int Fuel(Clan clan) => IronDaemonMissionLogic.Published ? 7 * clan.WarPartyComponents.Sum(w => MachineCampaignBehavior.Upkeep(w.MobileParty)) : 0;

        private void OnPrisonerSold(PartyBase seller, PartyBase buyer, TroopRoster prisoners)
        {
            try
            {
                var clan = seller?.MobileParty?.ActualClan;
                if (clan == null || clan == Clan.PlayerClan || !IsDawiZharr(clan) || prisoners == null) return;
                Earn(clan, prisoners.GetTroopRoster().Sum(e => Blackshard.YieldFor(e.Character) * e.Number));
            }
            catch (Exception e)
            {
                ModLog.Error("AI Blackshard: " + e.Message);
            }
        }

        private void Earn(Clan clan, int shards)
        {
            if (shards <= 0) return;
            _budget.TryGetValue(clan.StringId, out var have);
            _budget[clan.StringId] = Math.Min(Cap, have + shards);
        }

        /// <summary>Blackshard the party's purse holds: its clan's budget, or the player's own for the player's clan.</summary>
        internal static int Purse(PartyBase party)
        {
            var clan = party?.MobileParty?.ActualClan ?? party?.Owner?.Clan;
            if (clan == null) return 0;
            if (clan == Clan.PlayerClan) return Blackshard.Balance(Hero.MainHero);
            var self = Current;
            return self != null && self._budget.TryGetValue(clan.StringId, out var have) ? have : 0;
        }

        internal static void Spend(PartyBase party, int shards)
        {
            try
            {
                if (shards <= 0) return;
                var clan = party?.MobileParty?.ActualClan ?? party?.Owner?.Clan;
                if (clan == null) return;
                if (clan == Clan.PlayerClan) { Blackshard.Add(Hero.MainHero, -shards, LedgerBehavior.ToPromotions); return; }
                var self = Current;
                if (self == null) return;
                self._budget.TryGetValue(clan.StringId, out var have);
                self._budget[clan.StringId] = Math.Max(0, have - shards);
            }
            catch (Exception e)
            {
                ModLog.Error("ai blackshard: spend: " + e.Message);
            }
        }

        /// <summary>A troop's Blackshard price for promoting into it (TOR's ResourceCost UpgradeCost), 0 if none.</summary>
        internal static int Cost(CharacterObject target)
        {
            if (target == null) return 0;
            var req = target.GetCustomResourceRequiredForUpgrade();
            return req?.Item1?.StringId == Blackshard.Id ? Math.Max(0, req.Item2) : 0;
        }

        /// <summary>The same for this party. The Legion of Azgorh's lords pay none for a Fireglaive: with one stipend for every clan, the Fireglaive clan
        /// (Anders 2026-12-24) would lose its own in a year of war. ClanUpgradeShares keeps them to their share of a party.</summary>
        internal static int Cost(PartyBase party, CharacterObject target) =>
            target?.StringId == "tor_cd_infernal_guard_fireglaive" && party?.MobileParty?.IsLordParty == true
            && party.MobileParty.ActualClan?.StringId == KdaaiCampaign.LegionId ? 0 : Cost(target);

        internal static bool Applies(PartyBase party) => party != null && party != PartyBase.MainParty;
    }

    /// <summary>
    /// Cuts the promotions TOR plans for a party to what its purse pays for, the whole list against one purse (the list
    /// holds TOR's private readonly TORTroopUpgradeArgs structs: changed through reflection and written back). TOR
    /// removes the game's PartyUpgraderCampaignBehavior and promotes AI parties and garrisons through its own
    /// TORPartyUpgraderCampaignBehavior (UpgradeReadyTroops: GetTroopUpgradeList, then UpgradeTroop for each), so that
    /// is what is patched (review 2026-12-12: the game's methods were patched without error but never ran, and AI lords
    /// promoted into the Blackshard lines for free). Its class has a static constructor: patched at game start.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch("TOR_Core.CampaignMechanics.TORPartyUpgraderCampaignBehavior", "GetTroopUpgradeList")]
    internal static class AiBlackshardLimit
    {
        private static void Postfix(PartyBase party, object __result)
        {
            try
            {
                if (!AiBlackshardBehavior.Applies(party) || __result is not IList list || list.Count == 0) return;
                int purse = Math.Max(0, AiBlackshardBehavior.Purse(party) - DawiZharrArtilleryBehavior.SavedByClan(party));
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    object args = list[i];
                    var t = args.GetType();
                    var target = t.GetField("UpgradeTarget").GetValue(args) as CharacterObject;
                    int cost = AiBlackshardBehavior.Cost(party, target);
                    if (cost <= 0) continue;
                    var countField = t.GetField("PossibleUpgradeCount");
                    int count = (int)countField.GetValue(args);
                    int affordable = Math.Min(count, purse / cost);
                    if (MachineCampaignBehavior.IsMachineId(target.StringId) && !MachineCampaignBehavior.LordCanBind(party, purse - cost)) affordable = 0;
                    if (affordable <= 0) { list.RemoveAt(i); continue; }
                    purse -= affordable * cost;
                    if (affordable == count) continue;
                    countField.SetValue(args, affordable);
                    list[i] = args;
                }
            }
            catch (Exception e)
            {
                ModLog.Error("AI Blackshard, limit: " + e.Message);
            }
        }
    }

    /// <summary>
    /// TOR caps a lord's promotions above level 25 by the shares of his CULTURE's party template, so our clans, each with a template of its
    /// own (dz_partytemplates.xml, Anders 2026-12-24), would drift to one mix. For the length of the call the shares are the clan's.
    /// Garrisons and other cultures keep TOR's.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch("TOR_Core.CampaignMechanics.TORPartyUpgraderCampaignBehavior", "GetTroopUpgradeList")]
    internal static class ClanUpgradeShares
    {
        private const int CutoffLevel = 25; // TOR's _cutoffLevel

        private static readonly FieldInfo Shares = Lookup.Find("clan armies", () =>
            AccessTools.Field(AccessTools.TypeByName("TOR_Core.CampaignMechanics.TORPartyUpgraderCampaignBehavior"), "_cultureTemplateData")
            ?? throw new MissingFieldException("_cultureTemplateData"));

        private static Dictionary<string, Tuple<int, List<PartyTemplateStack>>> Table => Shares?.GetValue(null) as Dictionary<string, Tuple<int, List<PartyTemplateStack>>>;

        private static void Prefix(PartyBase party, out Tuple<int, List<PartyTemplateStack>> __state)
        {
            __state = null;
            try
            {
                var clan = party?.MobileParty?.ActualClan;
                if (clan == null || clan == Clan.PlayerClan || !party.MobileParty.IsLordParty || clan.Culture?.StringId != CultureGaps.CultureId) return;
                var template = clan.DefaultPartyTemplate;
                if (template?.Stacks == null || template == clan.Culture.DefaultPartyTemplate) return;
                var table = Table;
                if (table == null || !table.TryGetValue(CultureGaps.CultureId, out var cultures) || cultures == null) return;
                // the highest first, as TOR has them: a troop's unused share goes down to the one it is promoted from
                table[CultureGaps.CultureId] = Tuple.Create(template.Stacks.Sum(s => s.MaxValue),
                    template.Stacks.Where(s => s.Character.Level > CutoffLevel).OrderByDescending(s => s.Character.Level).ToList());
                __state = cultures;
            }
            catch (Exception e)
            {
                ModLog.Error("clan armies, shares: " + e.Message);
            }
        }

        private static void Finalizer(Tuple<int, List<PartyTemplateStack>> __state)
        {
            if (__state == null) return;
            try { Table[CultureGaps.CultureId] = __state; }
            catch (Exception e) { ModLog.Error("clan armies, shares back: " + e.Message); }
        }
    }

    /// <summary>Charges the purse for the promotions TOR actually made (counted from the roster: TOR may refuse some
    /// for wages or room). The struct argument is read through __args.</summary>
    [PatchAtGameStart]
    [HarmonyPatch("TOR_Core.CampaignMechanics.TORPartyUpgraderCampaignBehavior", "UpgradeTroop")]
    internal static class AiBlackshardCharge
    {
        private static void Prefix(PartyBase party, object[] __args, out (CharacterObject Target, int Before, int Cost) __state)
        {
            __state = default;
            try
            {
                object upgradeArgs = __args != null && __args.Length > 3 ? __args[3] : null;
                if (!AiBlackshardBehavior.Applies(party) || upgradeArgs == null) return;
                var target = upgradeArgs.GetType().GetField("UpgradeTarget").GetValue(upgradeArgs) as CharacterObject;
                int cost = AiBlackshardBehavior.Cost(party, target);
                if (cost <= 0) return;
                __state = (target, party.MemberRoster.GetTroopCount(target), cost);
            }
            catch (Exception e)
            {
                ModLog.Error("AI Blackshard, charge: " + e.Message);
            }
        }

        private static void Postfix(PartyBase party, (CharacterObject Target, int Before, int Cost) __state)
        {
            try
            {
                if (__state.Target == null) return;
                int made = party.MemberRoster.GetTroopCount(__state.Target) - __state.Before;
                if (made > 0) AiBlackshardBehavior.Spend(party, made * __state.Cost);
            }
            catch (Exception e)
            {
                ModLog.Error("ai blackshard: upgrade postfix: " + e.Message);
            }
        }
    }
}
