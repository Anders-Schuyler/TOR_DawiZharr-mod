// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Greenskin tributaries (backlog 2026-12-14; built on Anders's answer "build the recommended version, add the
    /// optional player lever, slaves should go to towns"). Rides on the game's own peace tribute: a greenskin kingdom
    /// (TOR's culture `aserai`) at peace with the Dawi-Zharr realm and paying it a daily tribute is a tributary while
    /// the tribute runs. Nothing in TOR's or the game's diplomacy is changed; this only reads the treaty and adds:
    /// - Slaves: each week a tributary sends max(5, daily tribute / 20) slaves to the realm's towns' labour tallies
    ///   (PrisonerTithe.cs), split evenly. Never to the player's party.
    /// - Black Orcs: each Forge stocks 2 extra Black Orcs a week per tributary, at most 10 extra (TaskmasterBehavior).
    /// - Shown: a line per tributary on Hashut's Ledger, and a message when a tribute starts and ends (to a player in
    ///   the realm).
    /// - Burn the Greenskins counts only greenskins at war with the realm (Edicts.cs).
    /// The player lever: after beating the ruler of a greenskin kingdom at war with the realm (the player in the realm;
    /// only the kingdom's leader can swear it, Anders 2026-12-14),
    /// the defeated-lord dialogue offers "swear your tribe to the Tower". Only when the war goes our way (the game's war
    /// progress score). The lord goes free as with the game's own release; once the encounter is over the code makes
    /// peace with tribute (MakePeaceAction.ApplyByKingdomDecision, the game's tribute and length from its diplomacy model,
    /// at least MinTribute a day). Risk (written in BACKLOG): this bypasses the kingdoms' own vote.
    /// No lord is ever killed.
    /// </summary>
    internal sealed class TributariesBehavior : CampaignBehaviorBase
    {
        public const string GreenskinCulture = "aserai";
        public const int SlavesPerDenars = 20, MinSlaves = 5;
        public const int OrcsPerTributary = 2, MaxExtraOrcs = 10;
        public const int MinTribute = 40, DefaultDays = 40;

        private List<string> _known = new();
        private string _pending = "";

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);
            CampaignEvents.WeeklyTickEvent.AddNonSerializedListener(this, Weekly);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, ApplyPending);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzTributariesKnown", ref _known);
            dataStore.SyncData("_dzTributaryPending", ref _pending);
            _known ??= new List<string>();
            _pending ??= "";
        }

        // ---------- who pays

        public static Kingdom Realm() => Kingdom.All.FirstOrDefault(k => k.StringId == Beachhead.KingdomId && !k.IsEliminated);

        public static bool IsGreenskinKingdom(Kingdom k) => k != null && !k.IsEliminated && k.Culture?.StringId == GreenskinCulture;

        /// <summary>Daily tribute a greenskin kingdom pays the realm (0 if none or at war).</summary>
        public static int Tribute(Kingdom green, Kingdom realm)
        {
            if (!IsGreenskinKingdom(green) || realm == null) return 0;
            var stance = green.GetStanceWith(realm);
            if (stance == null || stance.IsAtWar || stance.GetRemainingTributePaymentCount() <= 0) return 0;
            return Math.Max(0, stance.GetDailyTributeToPay(green));
        }

        public static List<Kingdom> Current()
        {
            var realm = Realm();
            if (realm == null) return new List<Kingdom>();
            return Kingdom.All.Where(k => Tribute(k, realm) > 0).ToList();
        }

        public static int SlavesPerWeek(int dailyTribute) => Math.Max(MinSlaves, dailyTribute / SlavesPerDenars);

        /// <summary>Extra Black Orcs in each Forge's weekly stock.</summary>
        public static int ExtraBlackOrcs()
        {
            try { return Math.Min(MaxExtraOrcs, OrcsPerTributary * Current().Count); }
            catch (Exception e) { ModLog.Error("tributaries: extra orcs: " + e.Message); return 0; }
        }

        private static bool PlayerInRealm() => Clan.PlayerClan?.Kingdom != null && Clan.PlayerClan.Kingdom.StringId == Beachhead.KingdomId;

        /// <summary>Lines for Hashut's Ledger (NOW).</summary>
        public static IEnumerable<string> LedgerLines()
        {
            var lines = new List<string>();
            try
            {
                var realm = Realm();
                foreach (var k in Current())
                {
                    int daily = Tribute(k, realm);
                    lines.Add(new TextObject("{=dz_ledger_tributary}{KINGDOM} pays the Tower {DAILY} denars a day and sends {SLAVES} slaves a week to our towns; {DAYS} days left.")
                        .SetTextVariable("KINGDOM", k.Name).SetTextVariable("DAILY", daily).SetTextVariable("SLAVES", SlavesPerWeek(daily))
                        .SetTextVariable("DAYS", k.GetStanceWith(realm).GetRemainingTributePaymentCount()).ToString());
                }
                int orcs = ExtraBlackOrcs();
                if (orcs > 0)
                    lines.Add(new TextObject("{=dz_ledger_tributary_orcs2}Tribute brings the Forges {N} more Black Orcs a week.").SetTextVariable("N", orcs).ToString());
            }
            catch (Exception e)
            {
                ModLog.Error("tributaries: ledger: " + e.Message);
            }
            return lines;
        }

        // ---------- ticks

        private void Daily()
        {
            try
            {
                var realm = Realm();
                var now = Current();
                var ids = now.Select(k => k.StringId).ToList();
                foreach (var k in now.Where(k => !_known.Contains(k.StringId)))
                {
                    int daily = Tribute(k, realm);
                    ModLog.Info($"tributaries: {k.StringId} starts paying {daily} a day");
                    if (PlayerInRealm())
                        InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=dz_tributary_start}{KINGDOM} bows to the Tower: {DAILY} denars a day, and slaves and Black Orcs while the tribute runs.")
                            .SetTextVariable("KINGDOM", k.Name).SetTextVariable("DAILY", daily).ToString(), Colors.Yellow));
                }
                foreach (var id in _known.Where(id => !ids.Contains(id)).ToList())
                {
                    var k = Kingdom.All.FirstOrDefault(x => x.StringId == id);
                    ModLog.Info($"tributaries: {id} stops paying");
                    if (PlayerInRealm() && k != null)
                        InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=dz_tributary_end}{KINGDOM} no longer pays the Tower. No more slaves or Black Orcs from them.")
                            .SetTextVariable("KINGDOM", k.Name).ToString()));
                }
                _known = ids;
            }
            catch (Exception e)
            {
                ModLog.Error("tributaries: daily: " + e.Message);
            }
        }

        private void Weekly()
        {
            try
            {
                var realm = Realm();
                if (realm == null) return;
                var fiefs = realm.Fiefs.Where(f => f.IsTown).ToList();
                if (fiefs.Count == 0) fiefs = realm.Fiefs.ToList();
                if (fiefs.Count == 0) return;
                foreach (var k in Current())
                {
                    int slaves = SlavesPerWeek(Tribute(k, realm));
                    int each = slaves / fiefs.Count, extra = slaves % fiefs.Count;
                    for (int i = 0; i < fiefs.Count; i++)
                        PrisonerTitheBehavior.Record(fiefs[i].Settlement, each + (i < extra ? 1 : 0), false);
                    ModLog.Info($"tributaries: {k.StringId} sends {slaves} slaves over {fiefs.Count} fiefs");
                }
            }
            catch (Exception e)
            {
                ModLog.Error("tributaries: weekly: " + e.Message);
            }
        }

        // ---------- the player lever

        private static Kingdom DefeatedGreenskinKingdom()
        {
            var hero = Hero.OneToOneConversationHero;
            var realm = Realm();
            var green = hero?.Clan?.Kingdom;
            if (hero == null || realm == null || !PlayerInRealm() || hero.Clan.IsMinorFaction || !IsGreenskinKingdom(green)) return null;
            if (green.Leader != hero) return null; // only the kingdom's leader can swear his tribe
            return FactionManager.IsAtWarAgainstFaction(green, realm) ? green : null;
        }

        /// <summary>The war goes our way: our war progress beats theirs (the game's diplomacy model).</summary>
        private static bool Beaten(Kingdom green, Kingdom realm, out float ours, out float theirs)
        {
            var model = Campaign.Current.Models.DiplomacyModel;
            ours = model.GetWarProgressScore(realm, green, false).ResultNumber;
            theirs = model.GetWarProgressScore(green, realm, false).ResultNumber;
            return ours > theirs;
        }

        private void AddDialogs(CampaignGameStarter starter)
        {
            try
            {
                starter.AddPlayerLine("dz_tribute_swear", "defeated_lord_answer", "dz_tribute_sworn",
                    "{=dz_tribute_swear}Swear your tribe to the Tower. Tribute, slaves and Black Orcs, and you go free.",
                    () => { try { return DefeatedGreenskinKingdom() != null; } catch (Exception e) { ModLog.Error("tributaries: condition: " + e.Message); return false; } },
                    SwearConsequence, 105,
                    (out TextObject why) =>
                    {
                        why = null;
                        try
                        {
                            var green = DefeatedGreenskinKingdom();
                            if (green != null && !Beaten(green, Realm(), out _, out _))
                                why = new TextObject("{=dz_tribute_not_beaten}His tribe is not beaten yet. The war must go our way first.");
                        }
                        catch (Exception e) { ModLog.Error("tributaries: clickable: " + e.Message); why = new TextObject("{=dz_tribute_not_beaten}His tribe is not beaten yet. The war must go our way first."); }
                        return why == null;
                    }, null);
                starter.AddDialogLine("dz_tribute_sworn", "dz_tribute_sworn", "close_window",
                    "{=dz_tribute_sworn}Grr. Da Tower wins dis time. Me boyz'll pay, an' send ya slaves an' Black Orcs. Now let me go, before I change me mind.",
                    null, null, 100, null);
            }
            catch (Exception e)
            {
                ModLog.Error("tributaries: dialogs: " + e.Message);
            }
        }

        private void SwearConsequence()
        {
            var hero = Hero.OneToOneConversationHero;
            try
            {
                var green = DefeatedGreenskinKingdom();
                if (green == null) return;
                _pending = green.StringId;
                ModLog.Info($"tributaries: {hero?.StringId} swears {green.StringId} to the Tower; peace once the encounter ends");
            }
            catch (Exception e)
            {
                ModLog.Error("tributaries: swear: " + e.Message);
            }
            // Free him exactly as the game's own "You are free to go".
            try
            {
                var behavior = Campaign.Current.GetCampaignBehavior<LordConversationsCampaignBehavior>();
                var release = AccessTools.Method(typeof(LordConversationsCampaignBehavior), "conversation_talk_lord_defeat_to_lord_release_on_consequence");
                if (behavior != null && release != null) release.Invoke(behavior, null);
                else
                {
                    if (hero != null && hero.IsPrisoner) EndCaptivityAction.ApplyByReleasedAfterBattle(hero);
                    ModLog.Error("tributaries: the game's release method was not found; released directly");
                }
            }
            catch (Exception e)
            {
                ModLog.Error("tributaries: release: " + e.Message);
            }
        }

        private void ApplyPending()
        {
            if (string.IsNullOrEmpty(_pending) || PlayerEncounter.Current != null || MapEvent.PlayerMapEvent != null) return;
            var id = _pending;
            _pending = "";
            try
            {
                var realm = Realm();
                var green = Kingdom.All.FirstOrDefault(k => k.StringId == id);
                if (realm == null || !IsGreenskinKingdom(green) || !FactionManager.IsAtWarAgainstFaction(green, realm))
                {
                    ModLog.Info($"tributaries: {id} no longer at war with the realm; no oath to apply");
                    return;
                }
                int tribute = 0, days = 0;
                if (green.RulingClan != null && realm.RulingClan != null)
                    tribute = Campaign.Current.Models.DiplomacyModel.GetDailyTributeToPay(green.RulingClan, realm.RulingClan, out days);
                tribute = Math.Max(MinTribute, tribute);
                if (days <= 0) days = DefaultDays;
                MakePeaceAction.ApplyByKingdomDecision(green, realm, tribute, days);
                if (!_known.Contains(green.StringId)) _known.Add(green.StringId);
                ModLog.Info($"tributaries: oath applied, {green.StringId} pays {tribute} a day for {days} days");
                InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=dz_tributary_sworn}{KINGDOM} swears to the Tower: {DAILY} denars a day for {DAYS} days, and slaves and Black Orcs while it lasts.")
                    .SetTextVariable("KINGDOM", green.Name).SetTextVariable("DAILY", tribute).SetTextVariable("DAYS", days).ToString(), Colors.Yellow));
            }
            catch (Exception e)
            {
                ModLog.Error("tributaries: apply oath: " + e.Message);
            }
        }
    }
}
