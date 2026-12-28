// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TOR_Core.AbilitySystem;
using TOR_Core.Extensions;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Iron Daemon and the Daemon's Tongue on the campaign map (Anders 2026-12-23: "it should be a troop, not an AI lord's
    /// mount"; into the mod 2026-12-24). One troop is one machine with its crew of three; the battle side is IronDaemon.cs.
    /// - Places: each takes one of the war machine places the guns use (a Dreadquake two), one per 50 Engineering (TOR's GetPlaceableArtilleryCount), added
    ///   up over the party's heroes as TOR adds them up for a battle (Places). No one buys one without a free place. In battle:
    ///   MachineSlotsMissionLogic.
    /// - The clan leaders start with one each (Starting), once per campaign. After that a machine is only ever bought at a Forge:
    ///   by the player at the Forge Muster (TaskmasterBehavior), by lords here (LordBuys), from the same weekly stock.
    /// - No other way to get one (_owned: what each party was given or sold). Members beyond that, however they came (a garrison, a
    ///   disbanded party, freed prisoners), and all prisoners become ordinary engineers: the crew lives, the machine is scrap.
    /// - A machine shot to a wreck is gone, whether its driver lives or not (Lost, told by IronDaemon.cs): if he does, he is an engineer after the battle.
    /// - Upkeep (Anders 2026-12-24: "the iron daemons should also cost a daily blackshard amount"): UpkeepCost in dz_extendedunitproperties.xml.
    ///   TOR takes the player's every day and shows it. A lord's clan pays in FeedLordsMachines.
    /// - Not paid, not in battle (Anders, same day: "the iron daemon troop is wounded if they daily wage is not paid"): HoldUnpaid. The player's party loses morale as well
    ///   ("keep the morale penalty as well"): UnpaidMachines for Blackshard, the game's own penalty for denars.
    /// - They do not desert (MachinesDoNotDesert), and stay in the camp where the game gives no mounts, as in a siege assault (MachinesInCamp.cs).
    /// - A party whose places shrink keeps its machines: they take the places first and it has fewer for its guns.
    /// Nothing here does anything until the hull is published (IronDaemonMissionLogic.Published).
    /// </summary>
    internal sealed class MachineCampaignBehavior : CampaignBehaviorBase
    {
        // Price: the gold is Anders's (2026-12-24, raised from 15000), the Blackshard Claude's proposal: a Dreadquake Mortar is 160 Blackshard, with its crew about 220.
        internal static int PriceShards => DzSettings.MachineBlackshard;
        internal static int PriceGold => DzSettings.MachineDenars;
        internal const int PlayerRank = 4;    // Despot of Zharr, to buy one
        internal const int HellboundRank = 5; // Hand of the Tower, to have one made Hellbound (HellboundByRank)

        // Lords (Claude's proposal 2026-12-24, so that they stay rare): one machine per lord, for one in four of his weekly restocks, one
        // sold to a lord in the whole realm per fortnight, from his own gold and his clan's Blackshard (AiBlackshard.cs).
        internal const float LordChance = 0.25f, DaysBetweenLords = 14f; // a lord's Dreadquake too, on a clock of its own (Artillery.cs)
        private const int LordPriceGold = 120000; // Anders 2026-12-24: "lords can pay a slightly reduced price"
        internal const int LordGoldReserve = 95000; // at 90,000 or less the game limits the wages of all the clan's parties, and their troops desert (MakeClanFinancialEvaluation)

        // What the Forges sell; then every machine troop. A Hellbound one is only ever a promoted machine (Anders 2026-12-24: "able to be upgraded into
        // hellbound versions"): anywhere, on the party screen, once its crew has the experience and, for the player, at HellboundRank. Prices are Claude's proposals: a third of a new machine's gold.
        internal static readonly string[] Sold = { IronDaemonMissionLogic.IronDaemonTroop, IronDaemonMissionLogic.DaemonsTongueTroop };
        internal static readonly string[] Ids = { IronDaemonMissionLogic.IronDaemonTroop, IronDaemonMissionLogic.DaemonsTongueTroop,
            IronDaemonMissionLogic.HellboundTroop, IronDaemonMissionLogic.HellboundTongueTroop };
        internal const int LordHellboundGold = 40000;
        internal static int HellboundGold => DzSettings.HellboundDenars;

        /// <summary>A promoted machine is the one that was bought: both count as one (_owned).</summary>
        private static string Line(string id) => id == IronDaemonMissionLogic.HellboundTroop ? IronDaemonMissionLogic.IronDaemonTroop
            : id == IronDaemonMissionLogic.HellboundTongueTroop ? IronDaemonMissionLogic.DaemonsTongueTroop : id;

        // Who starts with which (Anders 2026-12-23: only the three clan leaders, "an iron daemon of either variety")
        private static readonly Dictionary<string, string> Starting = new()
        {
            [ClanLeaderSetupBehavior.Drazhoath] = IronDaemonMissionLogic.DaemonsTongueTroop,
            ["tor_cd_lord_khezdrak"] = IronDaemonMissionLogic.IronDaemonTroop, // Astragoth
            [DawiZharrArtillery.Zhatan] = IronDaemonMissionLogic.IronDaemonTroop,
        };

        // TOR_Core registers this container type for saving (as in TaskmasterBehavior)
        private Dictionary<string, int> _owned = new();   // "<owner>|<troop id>" -> machines given or sold to it (Key)
        private Dictionary<string, int> _started = new(); // clan leaders who have had their first
        private float _lastLordBuy = -1000f;
        private int _noFuel; // 1: the player's Blackshard did not cover the last day
        private bool _toldUnpaid;
        private readonly Dictionary<string, int> _wrecks = new(); // of the battle being fought; not saved, as no one saves in a battle

        internal static MachineCampaignBehavior Current => Campaign.Current?.GetCampaignBehavior<MachineCampaignBehavior>();

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => { HideUnpublished(); StartLeaders(); });
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, StartLeaders); // a leader who had no party at the start
            CampaignEvents.DailyTickPartyEvent.AddNonSerializedListener(this, Check);
            CampaignEvents.HourlyTickPartyEvent.AddNonSerializedListener(this, HoldUnpaid);
            CampaignEvents.DailyTickSettlementEvent.AddNonSerializedListener(this, s => AllToCrew(s?.Party?.PrisonRoster));
            CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, (party, _) => Forget(party));
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, AfterBattle);
            CampaignEvents.OnPlayerBattleEndEvent.AddNonSerializedListener(this, _ => ScrapPlayersWrecks()); // before the loot screen, where a wreck could still be promoted
            CampaignEvents.HourlyTickPartyEvent.AddNonSerializedListener(this, p => { if (p.IsMainParty && p.MapEvent == null) ScrapPlayersWrecks(); }); // he left an ally's battle before its end
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzMachinesOwned", ref _owned);
            dataStore.SyncData("_dzMachinesStarted", ref _started);
            dataStore.SyncData("_dzMachinesNoFuel", ref _noFuel);
            dataStore.SyncData("_dzMachinesLordBuy", ref _lastLordBuy);
            _owned ??= new Dictionary<string, int>();
            _started ??= new Dictionary<string, int>();
        }

        // ---------- places

        internal static CharacterObject Troop(string id) => MBObjectManager.Instance.GetObject<CharacterObject>(id);

        internal static bool IsMachineId(string id) => Array.IndexOf(Ids, id) >= 0;

        /// <summary>War machine places of a party: its heroes', as TOR counts them for a battle (AbilityManagerMissionLogic).</summary>
        internal static int Places(MobileParty party) =>
            party?.MemberRoster == null ? 0 : party.MemberRoster.GetTroopRoster().Where(e => e.Character.IsHero && e.Number > 0)
                .Sum(e => e.Character.HeroObject.GetPlaceableArtilleryCount());

        internal static int Machines(TroopRoster roster) =>
            roster == null ? 0 : roster.GetTroopRoster().Where(e => IronDaemonMissionLogic.IsMachineTroop(e.Character)).Sum(e => e.Number);

        internal static TextObject Text(string id) => GameTexts.FindText(id).CopyTextObject();

        /// <summary>Why the player cannot field this many machines, or null: no place at all, or all of them taken.</summary>
        internal static TextObject NoPlace(int machines)
        {
            int places = Places(MobileParty.MainParty);
            if (machines <= places) return null;
            return places == 0 ? Text("dz_machine_no_places") : Text("dz_machine_places_taken").SetTextVariable("PLACES", places);
        }

        /// <summary>No encyclopedia page before the publish: its picture would ask for a model that is not there.</summary>
        private static void HideUnpublished()
        {
            foreach (var id in Ids)
                if (Troop(id) is CharacterObject troop) troop.HiddenInEncyclopedia = !IronDaemonMissionLogic.Published;
        }

        // ---------- who gets one

        private void StartLeaders()
        {
            if (!IronDaemonMissionLogic.Published || _started.Count >= Starting.Count) return;
            foreach (var pair in Starting)
            {
                try
                {
                    if (_started.ContainsKey(pair.Key)) continue;
                    var leader = Hero.AllAliveHeroes.FirstOrDefault(h => h.StringId == pair.Key);
                    var party = leader?.PartyBelongedTo;
                    var troop = Troop(pair.Value);
                    if (troop == null || party == null || party.LeaderHero != leader || party.MapEvent != null) continue; // tried again daily
                    party.MemberRoster.AddToCounts(troop, 1);
                    Record(party, pair.Value, 1);
                    _started[pair.Key] = 1;
                    int guns = DawiZharrArtillery.PlacesFor(pair.Key);
                    int places = leader.GetSkillValue(DefaultSkills.Engineering) / 50; // the attribute may not be granted yet
                    ModLog.Info("machines: " + leader.Name + " starts with a " + troop.Name + " (" + places + " places, guns take " + guns + ")");
                    if (places < guns + 1) ModLog.Info("machines: " + leader.Name + " has too few places and will bring a gun less");
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, clan leaders: " + e.Message);
                }
            }
        }

        /// <summary>A lord at a Forge, once per weekly restock (ForgeRestock.cs): buys its machine if he has a free place besides his
        /// guns' and the means. It is then gone for the player too, and the other way round. The head of his clan pays, as for a Dreadquake
        /// (Artillery.cs): the game leaves no other lord much above 10,000 denars. Not the player's clan, whose purse is the player's.</summary>
        internal void LordBuys(MobileParty party, Hero leader, Settlement town)
        {
            var head = leader.Clan?.Leader;
            if (!IronDaemonMissionLogic.Published || !leader.CanPlaceArtillery() || head == null || leader.Clan == Clan.PlayerClan) return;
            float now = (float)CampaignTime.Now.ToDays;
            if (now - _lastLordBuy < DaysBetweenLords || Machines(party.MemberRoster) > 0) return;
            if (Places(party) <= DawiZharrArtillery.PlacesFor(leader.StringId)) return;
            if (head.Gold < LordPriceGold + LordGoldReserve || AiBlackshardBehavior.Purse(party.Party) < PriceShards) return;
            if (party.MemberRoster.TotalManCount >= party.Party.PartySizeLimit || party.HasLimitedWage() && party.TotalWage + DwarfCosts.MachineWage > party.PaymentLimit) return;
            // the head's own Dreadquake first: neither the clan's Blackshard nor his gold goes on another lord's machine before it (review 2026-12-25)
            if (leader != head && DawiZharrArtilleryBehavior.SavedByClan(party.Party) > 0) return;
            if (MBRandom.RandomFloat >= LordChance) return;
            var forge = Campaign.Current.GetCampaignBehavior<TaskmasterBehavior>();
            var troop = forge?.MachineInStock(town);
            if (troop == null) return;
            GiveGoldAction.ApplyBetweenCharacters(head, null, LordPriceGold, true);
            AiBlackshardBehavior.Spend(party.Party, PriceShards);
            forge.TakeMachine(town, troop);
            party.MemberRoster.AddToCounts(troop, 1);
            Record(party, troop.StringId, 1);
            _lastLordBuy = now;
            ModLog.Info("machines: " + leader.Name + " buys the " + troop.Name + " at " + town.Name + " for " + LordPriceGold + " denars and "
                        + PriceShards + " Blackshard");
        }

        /// <summary>Whether a lord may have his machine made Hellbound: TOR looks at no gold when it plans promotions. He keeps the same reserves as when he buys one.</summary>
        internal static bool LordCanBind(PartyBase party, int shardsLeft) =>
            IronDaemonMissionLogic.Published && party?.LeaderHero != null && party.LeaderHero.Gold >= LordHellboundGold + LordGoldReserve && shardsLeft >= LordShardReserve;

        /// <summary>Why this party may not have a machine made Hellbound, or null: the player's own and his clan's need his rank. Lords are bound by none.</summary>
        internal static TextObject NoHellbound(PartyBase party)
        {
            if (party == null || SlaveRevoltBehavior.Rank() >= HellboundRank) return null;
            if (party != PartyBase.MainParty && (party.MobileParty?.ActualClan ?? party.Owner?.Clan) != Clan.PlayerClan) return null;
            return Text("dz_machine_hellbound_rank").SetTextVariable("RANK", SlaveRevoltBehavior.RankName(HellboundRank));
        }

        // ---------- who owns what

        /// <summary>A lord's machines go by his own id, not his party's: beaten in an autoresolved battle he loses the party, and TOR gives him a new one
        /// with the troops that got away (TORAutoResolveRetreatPatches). The player's go by "player", also after an heir takes over.</summary>
        private static string Key(MobileParty party, string id) =>
            (party.IsMainParty ? "player" : party.LordPartyComponent?.Owner?.StringId ?? party.StringId) + "|" + Line(id);

        /// <summary>Notes machines a party was given or sold; without this they are taken from it again (Check).</summary>
        internal void Record(MobileParty party, string id, int count)
        {
            _owned.TryGetValue(Key(party, id), out var had);
            _owned[Key(party, id)] = had + count;
        }

        private void Forget(MobileParty party)
        {
            if (party == null || _owned.Count == 0 || party.LordPartyComponent != null) return; // a lord's next party: Check
            foreach (var id in Sold) _owned.Remove(Key(party, id));
        }

        /// <summary>In a battle: a machine is shot to a wreck, or its driver killed. The roster is left alone until the battle is over (AfterBattle).</summary>
        internal void Lost(MobileParty party, string id, bool wrecked)
        {
            var key = Key(party, id);
            if (_owned.TryGetValue(key, out var owned))
            {
                if (owned > 1) _owned[key] = owned - 1; else _owned.Remove(key);
            }
            if (wrecked) ModLog.Info("machines: " + party.Name + ": a " + id + " is a wreck");
        }

        /// <summary>The end of a battle: a wreck's driver is still in the party's roster, so one machine is to be taken from it (TakeExcess).</summary>
        internal void Scrap(MobileParty party, string id)
        {
            var key = Wreck(party, id);
            _wrecks.TryGetValue(key, out var had);
            _wrecks[key] = had + 1;
        }

        private static string Wreck(MobileParty party, string id) => Key(party, "") + id; // by the troop itself, not its Line

        private static int Have(MobileParty party, string line) =>
            Ids.Where(id => Line(id) == line).Select(Troop).Where(t => t != null).Sum(t => party.MemberRoster.GetTroopCount(t));

        /// <summary>The driver of a wreck stays out of what is left of the battle; after it he is an engineer (AfterBattle).</summary>
        internal static void HoldWreck(MobileParty party, string id)
        {
            try
            {
                var troop = Troop(id);
                int index = troop == null ? -1 : party.MemberRoster.FindIndexOfTroop(troop);
                if (index < 0 || party.MemberRoster.GetElementNumber(index) <= party.MemberRoster.GetElementWoundedNumber(index)) return;
                party.MemberRoster.WoundTroop(troop, 1);
                ModLog.Info("machines: " + party.Name + ": the driver of a wreck sits out the rest of the battle");
            }
            catch (Exception e)
            {
                ModLog.Error("machines, a wreck's driver: " + e.Message);
            }
        }

        private void AfterBattle(MapEvent battle)
        {
            try
            {
                if (_wrecks.Count == 0 || battle == null) return; // the player may have left it before its end: then Check, within a day
                foreach (var party in battle.InvolvedParties.Select(p => p.MobileParty).Where(p => p != null && p.IsActive).ToList()) TakeExcess(party);
            }
            catch (Exception e)
            {
                ModLog.Error("machines, wrecks: " + e.Message);
            }
        }

        // A lord's clan keeps this much of its Blackshard: the dearest promotion (tier 9), so that machines do not end the clan's elite lines.
        internal const int LordShardReserve = 60;

        /// <summary>Blackshard a day for the machines in a party (UpkeepCost of each, TOR's data).</summary>
        internal static int Upkeep(MobileParty party) => party?.MemberRoster == null ? 0 : Ids.Select(Troop).Where(t => t != null)
            .Sum(t => party.MemberRoster.GetTroopCount(t) * UpkeepOf(t));

        internal static int UpkeepOf(CharacterObject machine) => machine.GetCustomResourceRequiredForUpkeep()?.Item2 ?? 0;

        /// <summary>Just before TOR's daily tick (MachineFuel): does what the player has, with what comes in, cover the day?</summary>
        internal void CheckFuel()
        {
            try
            {
                var hero = Hero.MainHero;
                int cost = !IronDaemonMissionLogic.Published || hero?.PartyBelongedTo == null || !hero.PartyBelongedTo.IsMainParty ? 0 : Upkeep(hero.PartyBelongedTo);
                bool ours = hero?.Culture?.StringId == CultureGaps.CultureId;
                float have = cost <= 0 ? 0f : hero.GetCustomResourceValue(Blackshard.Id);
                _noFuel = cost > 0 && have + (ours ? hero.GetCultureSpecificCustomResourceChange(Blackshard.Id) : -cost) < 0f ? 1 : 0;
                // TOR takes the day's cost only in the resource of the hero's own culture: a player of another one pays here
                if (cost > 0 && !ours) Blackshard.Add(hero, -(int)Math.Min(cost, have), LedgerBehavior.ToGuns);
            }
            catch (Exception e)
            {
                ModLog.Error("machines, fuel: " + e.Message);
            }
        }

        /// <summary>The player has machines and their last day's Blackshard was not covered.</summary>
        internal bool PlayerOwesFuel(MobileParty party) => _noFuel != 0 && party != null && party.IsMainParty && Machines(party.MemberRoster) > 0;

        /// <summary>A party that did not pay its machines (denars: any party with unpaid wages; Blackshard: the player) has them as wounded troops, which
        /// the game leaves out of battles. Every hour, because wounded troops heal; once paid they heal as others do.</summary>
        private void HoldUnpaid(MobileParty party)
        {
            TextObject told = null;
            try
            {
                if (party == null || !(party.HasUnpaidWages > 0f || party.IsMainParty && _noFuel != 0))
                {
                    if (party != null && party.IsMainParty) _toldUnpaid = false;
                    return;
                }
                if (!IronDaemonMissionLogic.Published || !party.IsActive || party.MapEvent != null) return;
                foreach (var troop in Ids.Select(Troop).Where(t => t != null))
                {
                    int index = party.MemberRoster.FindIndexOfTroop(troop);
                    if (index < 0) continue;
                    int fit = party.MemberRoster.GetElementNumber(index) - party.MemberRoster.GetElementWoundedNumber(index);
                    if (fit <= 0) continue;
                    party.MemberRoster.WoundTroop(troop, fit);
                    if (party.IsMainParty && _toldUnpaid) continue;
                    ModLog.Info("machines: " + party.Name + " did not pay its " + troop.StringId + " (" + (party.HasUnpaidWages > 0f ? "denars" : "Blackshard") + "): wounded");
                    if (!party.IsMainParty) continue;
                    told = Text("dz_machine_unpaid");
                }
                if (told == null) return;
                _toldUnpaid = true;
                InformationManager.DisplayMessage(new InformationMessage(told.ToString()));
            }
            catch (Exception e)
            {
                ModLog.Error("machines, unpaid: " + e.Message);
            }
        }

        /// <summary>Daily: a lord's machines burn his clan's Blackshard, down to LordShardReserve and without a penalty past it. The player's
        /// own is taken by TOR, for the player's party only.</summary>
        private static void FeedLordsMachines(MobileParty party)
        {
            if (party.IsMainParty || party.ActualClan == null || party.ActualClan == Clan.PlayerClan) return;
            int cost = Upkeep(party);
            if (cost > 0) AiBlackshardBehavior.Spend(party.Party, Math.Min(cost, Math.Max(0, AiBlackshardBehavior.Purse(party.Party) - LordShardReserve)));
        }

        /// <summary>Daily for every party: losses are noted, and machines it did not get from a Forge become engineers.</summary>
        private void Check(MobileParty party)
        {
            try
            {
                if (!IronDaemonMissionLogic.Published || party == null || !party.IsActive || party.MapEvent != null) return;
                AllToCrew(party.PrisonRoster);
                TakeExcess(party);
                FeedLordsMachines(party);
                foreach (var id in Sold)
                {
                    if (!_owned.TryGetValue(Key(party, id), out var owned)) continue;
                    var troop = Troop(id);
                    int have = Have(party, id);
                    if (have >= owned) continue;
                    if (have > 0) _owned[Key(party, id)] = have; else _owned.Remove(Key(party, id));
                    ModLog.Info("machines: " + party.Name + " has lost " + (owned - have) + " " + id + " (" + have + " left)");
                    if (party.IsMainParty && troop != null && Hero.MainHero.HasAttribute("enlisted")) // TOR's hirelings give up their troops
                        InformationManager.DisplayMessage(new InformationMessage(Text("dz_machine_enlisted").SetTextVariable("MACHINE", troop.Name).ToString()));
                }
            }
            catch (Exception e)
            {
                ModLog.Error("machines, daily check: " + e.Message);
            }
        }

        private void ScrapPlayersWrecks()
        {
            try { if (_wrecks.Count > 0 && MobileParty.MainParty != null) TakeExcess(MobileParty.MainParty); }
            catch (Exception e) { ModLog.Error("machines, the player's wrecks: " + e.Message); }
        }

        internal void TakeExcess(MobileParty party)
        {
            foreach (var line in Sold)
            {
                _owned.TryGetValue(Key(party, line), out var owned);
                bool given = party.IsMainParty && Game.Current.CheatMode; // by the console, for tests: only wrecks go
                int over = given ? 0 : Have(party, line) - owned;         // more than it was sold
                foreach (var id in Ids.Where(id => Line(id) == line))     // wrecks first, whichever they were; also if another machine was lost in a way _owned has not seen
                {
                    var key = Wreck(party, id);
                    if (!_wrecks.TryGetValue(key, out var wrecks)) continue;
                    _wrecks.Remove(key);
                    over -= Scrapped(party, id, wrecks, true);
                }
                foreach (var id in Ids.Where(id => Line(id) == line)) over -= Scrapped(party, id, over, false);
                if (given && Have(party, line) is int left && left > owned) _owned[Key(party, line)] = left;
            }
        }

        /// <summary>Up to this many of a party's machines become engineers. Returns how many.</summary>
        private static int Scrapped(MobileParty party, string id, int count, bool wrecks)
        {
            var troop = Troop(id);
            int gone = troop == null ? 0 : Math.Min(count, party.MemberRoster.GetTroopCount(troop));
            if (gone <= 0) return 0;
            ToCrew(party.MemberRoster, troop, gone);
            ModLog.Info("machines: " + party.Name + " held " + gone + " " + id + (wrecks ? " shot to wrecks" : " no Forge gave it") + "; the crew are engineers now");
            if (party.IsMainParty)
                InformationManager.DisplayMessage(new InformationMessage(Text(wrecks ? "dz_machine_wrecked" : "dz_machine_crew_only").SetTextVariable("MACHINE", troop.Name).ToString()));
            return gone;
        }

        internal static void AllToCrew(TroopRoster roster)
        {
            if (!IronDaemonMissionLogic.Published || roster == null || roster.Count == 0) return;
            foreach (var id in Ids)
            {
                var troop = Troop(id);
                int have = troop == null ? 0 : roster.GetTroopCount(troop);
                if (have == 0) continue;
                ToCrew(roster, troop, have);
                ModLog.Info("machines: " + have + " " + id + " taken in battle; the crew are engineers now");
            }
        }

        private static void ToCrew(TroopRoster roster, CharacterObject machine, int count)
        {
            var crew = Troop(DawiZharrArtillery.CrewId);
            int wounded = Math.Min(count, roster.GetElementCopyAtIndex(roster.FindIndexOfTroop(machine)).WoundedNumber);
            roster.AddToCounts(machine, -count, false, -wounded);
            if (crew != null) roster.AddToCounts(crew, count, false, wounded);
        }
    }

    /// <summary>
    /// After a battle the loser's wounded go to the winners' prisons and the loser's prisoners into the winners' ranks (or the player's
    /// loot screen). No machine comes along: its crew does, as engineers. The rosters of a winner that is not the player are his
    /// party's own, so there only what no Forge gave him is taken.
    /// </summary>
    [HarmonyPatch(typeof(MapEvent), "LootDefeatedPartyMembers")]
    internal static class NoMachinesFromBattle
    {
        private static void Postfix(MBReadOnlyList<MapEventParty> winnerParties)
        {
            try
            {
                var machines = MachineCampaignBehavior.Current;
                if (!IronDaemonMissionLogic.Published || machines == null || winnerParties == null) return;
                foreach (var winner in winnerParties)
                {
                    MachineCampaignBehavior.AllToCrew(winner.RosterToReceiveLootPrisoners);
                    if (!winner.IsNpcParty) MachineCampaignBehavior.AllToCrew(winner.RosterToReceiveLootMembers);
                    else if (winner.Party.MobileParty != null) machines.TakeExcess(winner.Party.MobileParty);
                }
            }
            catch (Exception e)
            {
                ModLog.Error("machines, after battle: " + e.Message);
            }
        }
    }

    /// <summary>
    /// On the party screen a machine moves only from the Forge Muster to the player, or out of the player's own party when he dismisses it.
    /// It is never given to a garrison, a companion's party or an errand: there it would be scrap (MachineCampaignBehavior.Check).
    /// Only the plain party screen has no name on its left side; a companion's new party opens as "Normal" and without an owner too.
    /// </summary>
    [HarmonyPatch(typeof(PartyScreenLogic), nameof(PartyScreenLogic.IsTroopTransferable))]
    internal static class MachinesStayWithTheirParty
    {
        private static void Postfix(PartyScreenLogic __instance, PartyScreenLogic.TroopType troopType, CharacterObject character, ref bool __result)
        {
            if (!__result || troopType != PartyScreenLogic.TroopType.Member || !IronDaemonMissionLogic.IsMachineTroop(character)) return;
            bool ownScreen = __instance.LeftOwnerParty == null && __instance.LeftPartyName == null;
            __result = ownScreen || TaskmasterBehavior.IsMuster(__instance);
        }
    }

    /// <summary>
    /// Below rank 5 the player's machines are not made Hellbound (MachineCampaignBehavior.NoHellbound). Model: the rule, asked by TOR for the party screen's button and for
    /// the parties that promote on their own. Button: no count on it, and the reason in its hint. Command: whatever else asks the party screen for a promotion
    /// (a mod's upgrade-all button); refused before TOR sets the Blackshard aside for it, which it does whether the promotion then happens or not.
    /// </summary>
    internal static class HellboundByRank
    {
        [HarmonyPatch(typeof(TORPartyTroopUpgradeModel), nameof(TORPartyTroopUpgradeModel.CanPartyUpgradeTroopToTarget))]
        internal static class Model
        {
            private static void Postfix(PartyBase upgradingParty, CharacterObject upgradeTarget, ref bool __result)
            {
                try
                {
                    if (__result && IronDaemonMissionLogic.IsHellboundTroop(upgradeTarget) && MachineCampaignBehavior.NoHellbound(upgradingParty) != null) __result = false;
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, Hellbound by rank: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(UpgradeTargetVM), nameof(UpgradeTargetVM.Refresh))]
        internal static class Button
        {
            private static void Prefix(CharacterObject ____upgradeTarget, ref int upgradableAmount, ref bool isInsufficient, ref string hintString)
            {
                try
                {
                    if (!IronDaemonMissionLogic.IsHellboundTroop(____upgradeTarget) || MachineCampaignBehavior.NoHellbound(PartyBase.MainParty) is not TextObject why) return;
                    upgradableAmount = 0;
                    isInsufficient = true;
                    hintString = hintString + "\n" + why;
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, Hellbound by rank, the button: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(PartyScreenLogic), nameof(PartyScreenLogic.AddCommand))]
        internal static class Command
        {
            [HarmonyPriority(Priority.First)]
            private static bool Prefix(PartyScreenLogic.PartyCommand command)
            {
                try
                {
                    if (command.Code != PartyScreenLogic.PartyCommandCode.UpgradeTroop || !IronDaemonMissionLogic.IsHellboundTroop(command.Character.UpgradeTargets[command.UpgradeTarget])
                        || MachineCampaignBehavior.NoHellbound(PartyBase.MainParty) is not TextObject why) return true;
                    MBInformationManager.AddQuickInformation(why);
                    return false;
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, Hellbound by rank, the command: " + e.Message);
                    return true;
                }
            }
        }
    }

    /// <summary>Lords leave troops in garrisons and take some out, drawn at random: never a machine.</summary>
    [HarmonyPatch(typeof(GarrisonTroopsCampaignBehavior), "GetASuitableCharacterFromPartyRosterByWeight")]
    internal static class NoMachinesInGarrisons
    {
        private static void Postfix(TroopRoster troopRoster, ref CharacterObject __result)
        {
            if (!IronDaemonMissionLogic.IsMachineTroop(__result)) return;
            var others = troopRoster.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number > 0 && !IronDaemonMissionLogic.IsMachineTroop(e.Character)).ToList();
            __result = others.Count == 0 ? null : others[MBRandom.RandomInt(others.Count)].Character;
        }
    }

    /// <summary>
    /// Strength in autoresolved battles and where lords weigh each other up (TOR keeps the game's model). The game knows only tier and
    /// horse, so a machine would be one tier 6 rider, 3.1. Four times that: in the simulation blows go by power to the 0.7, dealt and
    /// taken, so it is worth 2.6 such riders there, and four where parties are compared.
    /// </summary>
    [HarmonyPatch(typeof(DefaultMilitaryPowerModel), nameof(DefaultMilitaryPowerModel.GetDefaultTroopPower))]
    internal static class MachinePower
    {
        private const float Factor = 4f;

        [ThreadStatic] internal static bool ForExperience; // experience and loot shares go by the rider's own power

        private static void Postfix(CharacterObject troop, ref float __result)
        {
            if (!ForExperience && IronDaemonMissionLogic.IsMachineTroop(troop)) __result *= Factor;
        }
    }

    /// <summary>MachinePower is for strength only: the game reckons experience, and by it loot shares, from the same number.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TORCombatXpModel), nameof(TORCombatXpModel.GetXpFromHit))]
    internal static class MachineExperience
    {
        private static void Prefix() => MachinePower.ForExperience = true;
        private static void Finalizer() => MachinePower.ForExperience = false;
    }

    /// <summary>
    /// Machines come off their team's war machine places before any gun is placed (Anders 2026-12-23), for every team. TOR adds up a
    /// team's places as it is deployed (AbilityManagerMissionLogic.InitTeam) and takes one off for each gun placed. Only a machine that
    /// takes the field counts: not one still in reserve (it takes its place, if one is left, when it arrives), nor in a siege, where its
    /// men fight on foot. A machine lost gives no place back, as a gun lost does not.
    /// </summary>
    internal sealed class MachineSlotsMissionLogic : MissionLogic
    {
        private static AccessTools.FieldRef<AbilityManagerMissionLogic, Dictionary<Team, int>> _slots;
        private readonly Dictionary<Team, int> _fielded = new();

        internal static Dictionary<Team, int> Slots(AbilityManagerMissionLogic logic)
        {
            _slots ??= AccessTools.FieldRefAccess<AbilityManagerMissionLogic, Dictionary<Team, int>>("_artillerySlots");
            return logic == null ? null : _slots(logic);
        }

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            try
            {
                if (agent?.Team == null || !agent.IsHuman || !IronDaemonMissionLogic.IsMachineTroop(agent.Character)) return;
                if (!agent.HasMount) return; // on foot: MachinesInCamp.cs keeps it out of such battles, but a test mission may have one
                _fielded.TryGetValue(agent.Team, out var had);
                _fielded[agent.Team] = had + 1;
                Take(Slots(Mission.GetMissionBehavior<AbilityManagerMissionLogic>()), agent.Team, 1);
            }
            catch (Exception e)
            {
                ModLog.Error("machines, places in battle: " + e.Message);
            }
        }

        public override void OnMissionTick(float dt) => MachinesInCamp.Tick(Mission.CurrentTime);

        protected override void OnEndMission() => MachinesInCamp.MissionEnded();

        private void Take(Dictionary<Team, int> slots, Team team, int count)
        {
            if (slots == null || count <= 0 || !slots.TryGetValue(team, out var places)) return; // not counted yet: AfterCount
            slots[team] = Math.Max(0, places - count);
            ModLog.Info("machines: " + team.Side + (team == Mission.PlayerTeam ? " (player)" : "") + ": " + count + " of " + places
                        + " war machine places taken by machines, " + slots[team] + " left for guns");
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(AbilityManagerMissionLogic), "InitTeam")]
        internal static class AfterCount
        {
            private static void Postfix(AbilityManagerMissionLogic __instance, Team team)
            {
                try
                {
                    var logic = __instance.Mission?.GetMissionBehavior<MachineSlotsMissionLogic>();
                    if (logic == null || team == null || !logic._fielded.TryGetValue(team, out var count)) return;
                    logic.Take(Slots(__instance), team, count);
                }
                catch (Exception e)
                {
                    ModLog.Error("machines, places in battle: " + e.Message);
                }
            }
        }
    }

    /// <summary>Machines do not desert (review 2026-12-24): the game takes the party's newest troop first when it is over its size or wage limit, so a
    /// machine just bought would walk off. As many of the next troop go in its place, so that a machine does not shield the party from the rule.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TORPartyDesertionModel), nameof(TORPartyDesertionModel.GetTroopsToDesert))]
    internal static class MachinesDoNotDesert
    {
        private static void Postfix(MobileParty mobileParty, TroopRoster __result)
        {
            try
            {
                if (mobileParty?.MemberRoster == null || __result == null) return;
                int owed = 0;
                foreach (var element in __result.GetTroopRoster().ToList())
                {
                    if (!MachineCampaignBehavior.IsMachineId(element.Character?.StringId)) continue;
                    __result.AddToCounts(element.Character, -element.Number, false, -element.WoundedNumber);
                    owed += element.Number;
                }
                for (int i = mobileParty.MemberRoster.Count - 1; i >= 0 && owed > 0; i--)
                {
                    var troop = mobileParty.MemberRoster.GetElementCopyAtIndex(i);
                    if (troop.Character == null || troop.Character.IsHero || MachineCampaignBehavior.IsMachineId(troop.Character.StringId)) continue;
                    int at = __result.FindIndexOfTroop(troop.Character);
                    int going = at < 0 ? 0 : __result.GetElementNumber(at), goingHurt = at < 0 ? 0 : __result.GetElementWoundedNumber(at);
                    int hurt = Math.Min(owed, Math.Max(0, troop.WoundedNumber - goingHurt)); // the wounded first, as the game does
                    int fit = Math.Min(owed - hurt, Math.Max(0, troop.Number - troop.WoundedNumber - (going - goingHurt)));
                    if (hurt + fit <= 0) continue;
                    __result.AddToCounts(troop.Character, hurt + fit, false, hurt);
                    owed -= hurt + fit;
                }
            }
            catch (Exception e)
            {
                ModLog.Error("machines, desertion: " + e.Message);
            }
        }
    }

    /// <summary>The Blackshard for the player's machines was not paid: -20 party morale until a paid day, as the elite troops' unpaid upkeep before
    /// 2026-12-10. TOR has no penalty of its own; unpaid denars have the game's.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TORPartyMoraleModel), nameof(TORPartyMoraleModel.GetEffectivePartyMorale))]
    internal static class UnpaidMachines
    {
        private static float Penalty => DzSettings.UnpaidMachineMorale;

        private static void Postfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            if (mobileParty?.IsMainParty == true && MachineCampaignBehavior.Current?.PlayerOwesFuel(mobileParty) == true)
                __result.Add(Penalty, MachineCampaignBehavior.Text("dz_machine_unpaid_morale"));
        }
    }

    /// <summary>Whether the player's Blackshard covers the day, asked just before TOR takes it (afterwards 0 left could mean either).</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(ExtendedInfoManager), "DailyTick")]
    internal static class MachineFuel
    {
        private static void Prefix() => MachineCampaignBehavior.Current?.CheckFuel();
    }
}
