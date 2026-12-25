// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Hashut's Ledger (backlog 2026-12-14; Anders: "build ... hashut's ledger UI"): one page at the Forge that shows the
    /// whole slave economy, so the many Blackshard outlets read as one system. The Taskmaster keeps it: "Show me
    /// Hashut's Ledger" in the Forge's talk opens it as a window over the conversation.
    /// It counts, for this campaign: captives in (handed to the Forge, taken in slave raids, slaves sold), captives
    /// spent (down the mines, on Hashut's altar, run away), and every Blackshard the player gains or spends through
    /// our code, by source (Blackshard.Add's source). Blackshard that TOR moves itself (promotions into the elite
    /// lines, its level-up and issue rewards, the daily holdings yield, a hireling's share) is not counted; the page
    /// shows the holdings yield as a daily figure instead. Below the counts: the Tower's Edict, any Overseer, Hashut's
    /// blessing, the slaves in the mines and this town's labour bonus.
    /// </summary>
    internal sealed class LedgerBehavior : CampaignBehaviorBase
    {
        // counted things (keys are saved; do not rename)
        public const string ForgeCaptives = "captives_forge", RaidCaptives = "captives_raid", SlavesSold = "slaves_sold",
            MineSlaves = "slaves_mines", AltarCaptives = "captives_altar", Escaped = "slaves_escaped", BlackOrcsEscaped = "orcs_escaped";

        // Blackshard sources (Blackshard.Add): saved as "in:<source>" and "out:<source>"
        public const string FromForge = "forge", FromMines = "mines", FromSmelter = "smelter", FromRevolt = "revolt",
            FromGift = "gift", FromStart = "start", ToShop = "shop", ToPens = "pens", ToGuns = "guns", ToDaemons = "daemons",
            ToTower = "tower", ToPromotions = "promotions", ToDaemonsmith = "daemonsmith";

        private Dictionary<string, int> _counts = new Dictionary<string, int>();

        private static LedgerBehavior Instance => Campaign.Current?.GetCampaignBehavior<LedgerBehavior>();

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzLedger", ref _counts);
            if (_counts == null) _counts = new Dictionary<string, int>();
        }

        /// <summary>Adds to a count. Never throws: the Ledger must not break what it counts.</summary>
        public static void Count(string key, int amount)
        {
            try
            {
                var me = Instance;
                if (me == null || amount == 0 || string.IsNullOrEmpty(key)) return;
                me._counts.TryGetValue(key, out var had);
                me._counts[key] = had + amount;
            }
            catch (Exception e)
            {
                ModLog.Error("ledger: count " + key + ": " + e.Message);
            }
        }

        /// <summary>Blackshard the player gained (amount above 0) or spent, by source.</summary>
        public static void Shards(int amount, string source)
        {
            if (amount == 0) return;
            Count((amount > 0 ? "in:" : "out:") + (source ?? "other"), Math.Abs(amount));
        }

        private int Get(string key) => _counts.TryGetValue(key, out var n) ? n : 0;

        // ---------- at the Forge

        private void AddDialogs(CampaignGameStarter starter)
        {
            try
            {
                starter.AddPlayerLine("dz_ledger_ask", TaskmasterBehavior.HubChoices, "dz_ledger_shown",
                    "{=dz_ledger_ask}Show me Hashut's Ledger.", TaskmasterBehavior.IsTaskmasterTalkingNow, Show, 296, null, null);
                starter.AddDialogLine("dz_ledger_shown", "dz_ledger_shown", TaskmasterBehavior.HubReturn,
                    "{=dz_ledger_shown}He turns the great book toward you. Every chain, every shard and every debt to the Tower is written there, in a hand too neat for the things it records.",
                    null, null, 300, null);
            }
            catch (Exception e)
            {
                ModLog.Error("ledger: dialogs: " + e.Message);
            }
        }

        private static void Show()
        {
            try
            {
                var me = Instance;
                if (me == null) return;
                InformationManager.ShowInquiry(new InquiryData(
                    new TextObject("{=dz_ledger_title}Hashut's Ledger").ToString(), me.Page(), true, false,
                    new TextObject("{=dz_ledger_close}Close the book").ToString(), "", null, null), true);
            }
            catch (Exception e)
            {
                ModLog.Error("ledger: show: " + e.Message);
            }
        }

        private string Page()
        {
            var s = new StringBuilder();
            void Line(string text) => s.Append(text).Append("\n");
            void Row(string label, int n) { if (n != 0) Line("    " + label + ": " + n); }
            string T(string id, string text) => new TextObject("{=" + id + "}" + text).ToString();

            Line(T("dz_ledger_captives_in", "CAPTIVES TAKEN"));
            Row(T("dz_ledger_forge", "Handed to the Forge"), Get(ForgeCaptives));
            Row(T("dz_ledger_raids", "Rounded up in slave raids"), Get(RaidCaptives));
            Row(T("dz_ledger_sold", "Slaves sold back for gold"), Get(SlavesSold));
            if (Get(ForgeCaptives) + Get(RaidCaptives) + Get(SlavesSold) == 0) Line("    " + T("dz_ledger_none", "Nothing yet."));
            Line("");
            Line(T("dz_ledger_captives_out", "CAPTIVES SPENT"));
            Row(T("dz_ledger_mines", "Sent down the mines"), Get(MineSlaves));
            Row(T("dz_ledger_altar", "Burned on Hashut's altar"), Get(AltarCaptives));
            Row(T("dz_ledger_escaped", "Slaves who ran"), Get(Escaped));
            Row(T("dz_ledger_orcs_escaped", "Black Orcs who ran"), Get(BlackOrcsEscaped));
            if (Get(MineSlaves) + Get(AltarCaptives) + Get(Escaped) + Get(BlackOrcsEscaped) == 0) Line("    " + T("dz_ledger_none", "Nothing yet."));
            Line("");

            Line(T("dz_ledger_shards", "BLACKSHARD") + " (" + T("dz_ledger_balance", "in hand") + ": " + Blackshard.Balance(Hero.MainHero) + ")");
            var sources = new (string Key, string Label)[]
            {
                (FromForge, T("dz_ledger_src_forge", "the Forge's furnaces")), (FromMines, T("dz_ledger_src_mines", "the slave mines")),
                (FromSmelter, T("dz_ledger_src_smelter", "melted arms and armour")), (FromRevolt, T("dz_ledger_src_revolt", "the slave revolt")),
                (FromGift, T("dz_ledger_src_gift", "the Tower's Gift")), (FromStart, T("dz_ledger_src_start", "your first shards")),
                (ToPens, T("dz_ledger_src_muster", "the Forge Muster")), (ToGuns, T("dz_ledger_src_guns", "war machines")),
                (ToShop, T("dz_ledger_src_shop", "the Forge's shop")), (ToDaemons, T("dz_ledger_src_daemons", "Daemonbinding")),
                (ToTower, T("dz_ledger_src_tower", "the Tower (tithes, tribute, Overseer)")), (ToPromotions, T("dz_ledger_src_promotions", "promotions")),
                (ToDaemonsmith, T("dz_ledger_src_daemonsmith", "the Daemonsmiths' teaching")),
                ("other", T("dz_ledger_src_other", "other")),
            };
            int totalIn = 0, totalOut = 0;
            foreach (var (key, label) in sources)
            {
                int gained = Get("in:" + key), spent = Get("out:" + key);
                totalIn += gained; totalOut += spent;
                if (gained != 0) Line("    + " + gained + "  " + label);
                if (spent != 0) Line("    - " + spent + "  " + label);
            }
            if (totalIn + totalOut == 0) Line("    " + T("dz_ledger_none", "Nothing yet."));
            else Line("    " + T("dz_ledger_net", "In all") + ": +" + totalIn + " / -" + totalOut);
            int yield = Holdings.MineBlackshard.DailyYield(Clan.PlayerClan);
            if (yield > 0) Line("    " + new TextObject("{=dz_ledger_holdings}Your holdings send {N} a day (not counted above).").SetTextVariable("N", yield));
            int fuel = Hero.MainHero?.Culture?.StringId == CultureGaps.CultureId ? MachineCampaignBehavior.Upkeep(TaleWorlds.CampaignSystem.Party.MobileParty.MainParty) : 0;
            if (fuel > 0) Line("    " + new TextObject("{=dz_ledger_machines}Your daemon engines burn {N} a day (not counted above).").SetTextVariable("N", fuel));
            Line("");

            Line(T("dz_ledger_now", "NOW"));
            float gang = SlaveMinesBehavior.Gang();
            if (gang >= 0.5f) Line("    " + new TextObject("{=dz_ledger_gang}About {N} slaves still dig in your mines.").SetTextVariable("N", (int)Math.Round(gang)));
            var town = Settlement.CurrentSettlement;
            float labour = PrisonerTitheBehavior.Bonus(town);
            if (town != null && labour > 0f)
                Line("    " + new TextObject("{=dz_ledger_labour}Slave labour in {TOWN}: +{PCT}% building and prosperity.")
                    .SetTextVariable("TOWN", town.Name).SetTextVariable("PCT", (int)Math.Round(labour * 100)));
            int restless = SlaveRiskBehavior.Restless(town);
            if (restless > 0)
                Line("    " + new TextObject("{=dz_ledger_restless}{N} slaves in {TOWN} are more than the garrison holds: -{LOYALTY} loyalty a day, and a {PCT}% chance each week that they rise.")
                    .SetTextVariable("N", restless).SetTextVariable("TOWN", town.Name).SetTextVariable("LOYALTY", (int)SlaveRiskBehavior.LoyaltyLoss(restless))
                    .SetTextVariable("PCT", (int)Math.Round(SlaveRiskBehavior.WeeklyChance(restless) * 100)));
            foreach (var line in TributariesBehavior.LedgerLines()) Line("    " + line);
            var blessing = SacrificeBehavior.Active();
            if (blessing != SacrificeBehavior.Blessing.None)
                Line("    " + new TextObject("{=dz_ledger_blessing}Hashut's blessing ({NAME}) for {DAYS} more days.")
                    .SetTextVariable("NAME", SacrificeBehavior.BlessingName(blessing)).SetTextVariable("DAYS", SacrificeBehavior.DaysLeft()));
            if (EdictsBehavior.Vassal())
                Line("    " + T("dz_ledger_edict", "The Tower") + ": " + EdictsBehavior.StatusText());
            return s.ToString();
        }
    }
}
