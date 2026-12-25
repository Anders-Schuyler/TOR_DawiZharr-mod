// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Slave labour (review 2026-12-10, idea 5): the Taskmaster takes all the player's slave levies down into the
    /// mines. They count for the town's labour tally (Chain-Slaves and Labourers, as when handed back) and then pay
    /// ShardsPerWorker Blackshard a week each while a DeathsPerWeek share of them dies, so a gang yields about
    /// ShardsPerWorker / DeathsPerWeek (1.75) shards per worker in all. First-tier slaves, which the pens sell for
    /// gold, count as a quarter of a worker (goblins) or half (orcs), so buying slaves to mine them pays little.
    /// One gang for the player, kept in the save.
    /// </summary>
    internal sealed class SlaveMinesBehavior : CampaignBehaviorBase
    {
        private const float ShardsPerWorker = 0.35f;
        private const float DeathsPerWeek = 0.2f;
        // workers per slave, in SlaveWeight.SlaveIds order: goblin Slave, Chain-Slave, Labourer; orc the same
        private static readonly float[] Workers = { 0.25f, 1f, 1.5f, 0.5f, 1.5f, 2f };

        private float _gang;
        private float _carry;

        /// <summary>Slaves still digging, in workers (Hashut's Ledger).</summary>
        public static float Gang() => Campaign.Current?.GetCampaignBehavior<SlaveMinesBehavior>()?._gang ?? 0f;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
            CampaignEvents.WeeklyTickEvent.AddNonSerializedListener(this, Weekly);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzMineGang", ref _gang);
            dataStore.SyncData("_dzMineCarry", ref _carry);
        }

        private static int SlavesInParty() =>
            MobileParty.MainParty?.MemberRoster.GetTroopRoster().Where(e => SlaveWeight.IsSlave(e.Character)).Sum(e => e.Number) ?? 0;

        private void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddPlayerLine("dz_forge_mines", TaskmasterBehavior.HubChoices, "dz_forge_mines_done",
                "{=dz_forge_mines}Put my slaves to work in the mines.", () => SlavesInParty() > 0, Send, 299, null, null);
            starter.AddDialogLine("dz_forge_mines_done", "dz_forge_mines_done", TaskmasterBehavior.HubReturn,
                "{=dz_forge_mines_done}{DZ_MINE_SENT} go down into the dark. The pits will send you Blackshard each week, while they last.",
                null, null, 300, null);
        }

        private void Send()
        {
            try
            {
                var roster = MobileParty.MainParty.MemberRoster;
                int sent = 0, labour = 0;
                float workers = 0f;
                foreach (var e in roster.GetTroopRoster().Where(e => SlaveWeight.IsSlave(e.Character)).ToList())
                {
                    int i = Array.IndexOf(SlaveWeight.SlaveIds, e.Character.StringId);
                    workers += e.Number * Workers[i];
                    if (e.Character.Tier > 1) labour += e.Number;
                    sent += e.Number;
                    roster.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber);
                }
                _gang += workers;
                EdictsBehavior.Count(EdictKind.MineQuota, sent);
                LedgerBehavior.Count(LedgerBehavior.MineSlaves, sent);
                if (labour > 0) PrisonerTitheBehavior.Record(Settlement.CurrentSettlement, labour, true);
                MBTextManager.SetTextVariable("DZ_MINE_SENT", sent == 1 ? "One slave goes" : sent + " slaves");
                ModLog.Info($"slave mines: {sent} slaves ({workers:0.##} workers) sent, gang {_gang:0.##}");
            }
            catch (Exception e)
            {
                ModLog.Error("slave mines: " + e.Message);
            }
        }

        private void Weekly()
        {
            try
            {
                if (_gang <= 0f) return;
                _carry += _gang * ShardsPerWorker;
                int shards = (int)_carry;
                _carry -= shards;
                _gang *= 1f - DeathsPerWeek;
                if (_gang < 0.5f) { _gang = 0f; _carry = 0f; }
                if (shards <= 0) return;
                Blackshard.Add(Hero.MainHero, shards, LedgerBehavior.FromMines);
                InformationManager.DisplayMessage(new InformationMessage(_gang > 0f
                    ? $"The mines send {shards} Blackshard. About {(int)Math.Round(_gang)} of your slaves still dig."
                    : $"The mines send {shards} Blackshard. The last of your slaves have died in the pits.",
                    Color.FromUint(0xFFB08060)));
            }
            catch (Exception e)
            {
                ModLog.Error("slave mines: weekly: " + e.Message);
            }
        }
    }
}
