// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TOR_Core.CampaignMechanics.Religion;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Forge and its Taskmaster. Since 2026-12-05 (Anders: "the forge scene and npc character still need to be
    /// fixed, see the dawi engineer scene and engineer script") the Forge is a place with a keeper, as TOR's Master
    /// Engineer in Nuln (MasterEngineerTownBehavior at 9df5442): in every Dawi-Zharr town a Taskmaster hero stands in
    /// the Forge (ForgeHall: house_2, TOR's dwarf engineers' hall), reached by the town menu's "Go to the Forge", and
    /// everything is done by talking to him (also possible from the town menu's character list). Before, the Forge
    /// was a town menu.
    /// What he does (phase 5 step 3 and Anders 2026-12-02): takes prisoners for Blackshard on the party screen (more
    /// for higher tiers, Blackshard.YieldFor); sells Black Orcs (from Overseer) and Infernal Engineer Novices for Blackshard
    /// and slaves for gold, all units on one party screen, the Forge Muster (Anders 2026-12-24: "all the units can be on one screen and
    /// equipment/items in another but the unit menu should not be called the slave pens anymore"); sells the Forge's arms and armour and the
    /// great guns for gold and Blackshard on the trade screen, by the player's Standing (ForgeShop, which also keeps the better gear out of
    /// the markets; docs/UNLOCKS.md: the Magma Cannon at rank 1, Deathshrieker at rank 2, Dreadquake Mortar, the top artillery, at rank 3),
    /// one gun of each per town and week; gives out the slave revolt (SlaveRevoltBehavior, which adds its lines to
    /// his hub). The Muster also sells the Forge's one Iron Daemon or Daemon's Tongue of the week, with its crew, to a Despot
    /// of Zharr with a free war machine place (Anders 2026-12-23; prices and rank proposed 2026-12-24, MachineCampaign.cs), and one K'daai
    /// Fireborn a week to Hashut's Fanatics (Anders 2026-12-24: "k'daai shouldn't be in the pens, they should be sold at the forge with the
    /// iron daemons", for the devoted; the price is Claude's proposal).
    /// Stock is per town, refilled weekly, and saved. Player only, but for that machine and the Dreadquake Mortar: lords buy them from the same stock
    /// (ForgeRestock.cs). Their other troops come from party templates and ForgeRestock. TOR does the rest for guns: one place
    /// per 50 Engineering in the party (GunPlaces.cs), ArtilleryCrew troops man them.
    /// </summary>
    public class TaskmasterBehavior : CampaignBehaviorBase
    {
        private const string TemplateId = "tor_cd_forge_taskmaster";
        private const string SpawnTag = "npc_idle";
        private const string BlackOrcId = "tor_cd_black_orc";
        private const string EngineerId = "tor_cd_infernal_engineer_novice";
        // Slave levies (2026-12-10): never offered by notables, only here.
        private const string GoblinThrallId = "tor_cd_goblin_thrall";
        private const string OrcThrallId = "tor_cd_orc_thrall";
        // Ogre Loaders (Anders 2026-12-22): load the Dreadquake and Deathshrieker (GunSlaves.cs); gold like the thralls.
        private const string OgreId = GunLoaders.OgreId;
        private const float OgreShare = 4f;
        private static readonly string[] GoblinLevies = { GoblinThrallId, "tor_cd_goblin_pit_fighter" }; // Slave, Labourer (the Chain-Slave between them was cut 2026-12-27)
        private static readonly string[] OrcLevies = { OrcThrallId, "tor_cd_orc_pit_fighter" };

        // Dialogue tokens other behaviours hang their lines on.
        public const string HubChoices = "dz_forge_choices";
        public const string HubReturn = "dz_forge_hub";
        // The Taskmaster's talk in three branches (design review 3.7, Anders 2026-12-27: "yes"; until then about 14 lines stood side by side): captives,
        // the foundry, the Tower. Only the hunts of the slave revolt stay at the top, so that nobody misses them. After any of them he asks "What else?".
        public const string CaptiveChoices = "dz_forge_captive_choices", FoundryChoices = "dz_forge_foundry_choices", TowerChoices = "dz_forge_tower_choices";
        private const int Priority = 300; // above TOR's and vanilla's lines, which do not know him

        // Prices in Blackshard.
        private static int BlackOrcPrice => DzSettings.BlackOrcBlackshard;
        private const int BlackOrcRank = 1; // Overseer (design review 2.18)
        private static int EngineerPrice => DzSettings.EngineerBlackshard;
        private const string KdaaiId = "tor_cd_kdaai_fireborn";
        private static int KdaaiPrice => DzSettings.KdaaiBlackshard; // one a week (Stock)
        private const int BullCentaurRank = 3; // Hellforge Castellan (Anders 2026-12-28)
        private static int BullCentaurPrice => DzSettings.BullCentaurBlackshard;
        // Thralls cost gold only, below the culture's basic recruit (Anders 2026-12-10: "shouldn't cost blackshard only
        // gold. cheaper than a basic troop recruit"): this share of what the basic troop costs the player to recruit.
        private static float GoblinThrallShare => DzSettings.GoblinThrallGoldShare;
        private static float OrcThrallShare => DzSettings.OrcThrallGoldShare;

        private static int ThrallGold(string id)
        {
            var basic = Hero.MainHero?.Culture?.BasicTroop ?? Troop("tor_cd_hobgoblin_recruit");
            int full = basic == null ? 20 : Campaign.Current.Models.PartyWageModel.GetTroopRecruitmentCost(basic, Hero.MainHero).RoundedResultNumber;
            return Math.Max(1, (int)(full * (id == OgreId ? OgreShare : id == OrcThrallId ? OrcThrallShare : GoblinThrallShare)));
        }

        // A share of the Forge's slaves with every trade (Anders 2026-12-10: "everytime the player trades in prisoners
        // or gives armor, they get blackshard iron and 1-n goblin slaves and 1-n orc slaves"): one goblin per 10 shards
        // (at most 8) and one orc per 20 (at most 4), the remainder as a chance, within the party's room, orcs first.
        // Proportional with no minimum (review 2026-12-10: "at least 1 of each" paid twenty small trades 40 slaves),
        // so splitting a trade gains nothing. Out of the town's weekly thrall stock (the Muster).
        private const int ShardsPerGoblin = 10, ShardsPerOrc = 20, MaxGoblins = 8, MaxOrcs = 4;

        /// <summary>Thralls given with a Forge trade that paid out shards; a message names them. Returns how many orcs
        /// and goblins joined, and whether some were held back for want of room.</summary>
        public static (int Orcs, int Goblins, bool NoRoom) GiveSlaves(int shards)
        {
            if (shards <= 0 || MobileParty.MainParty == null) return (0, 0, false);
            try
            {
                var forge = Campaign.Current?.GetCampaignBehavior<TaskmasterBehavior>();
                var town = Settlement.CurrentSettlement;
                if (forge == null || town == null) return (0, 0, false);
                int room = SlaveRoom();
                int orcs = Math.Min(Math.Min(room, forge.Stock(town, OrcThrallId)), Share(shards, ShardsPerOrc, MaxOrcs));
                int goblins = Math.Min(Math.Min(room - orcs, forge.Stock(town, GoblinThrallId)), Share(shards, ShardsPerGoblin, MaxGoblins));
                var orc = Troop(OrcThrallId);
                var goblin = Troop(GoblinThrallId);
                if (orc == null || goblin == null || orcs + goblins <= 0)
                {
                    if (room <= 0 && shards >= ShardsPerGoblin)
                        InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                            "{=dz_forge_slaves_full}The Taskmaster had slaves for you, but your column has no room for them.").ToString()));
                    return (0, 0, room <= 0 && shards >= ShardsPerGoblin);
                }
                if (orcs > 0) { MobileParty.MainParty.MemberRoster.AddToCounts(orc, orcs); forge.TakeStock(town, OrcThrallId, orcs); }
                if (goblins > 0) { MobileParty.MainParty.MemberRoster.AddToCounts(goblin, goblins); forge.TakeStock(town, GoblinThrallId, goblins); }
                InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                    "{=dz_forge_slaves_given}The Taskmaster adds {ORCS} orc and {GOBLINS} goblin slaves to your column, a share of the Forge's chain gangs.")
                    .SetTextVariable("ORCS", orcs).SetTextVariable("GOBLINS", goblins).ToString()));
                ModLog.Info("Forge: gave " + orcs + " orc and " + goblins + " goblin thralls for a trade of " + shards + " Blackshard");
                return (orcs, goblins, false);
            }
            catch (Exception e)
            {
                ModLog.Error("Forge slaves: " + e.Message);
                return (0, 0, false);
            }
        }

        /// <summary>The reward of a Forge trade in a window of its own (Anders 2026-12-12: "when trading in prisoners
        /// to the taskmaster, it should show your reward (gold and/or blackshard iron) on the UI"); the lines in the
        /// message log scroll away. It opens once the party or trade screen has closed (ShowPendingReward, from
        /// SubModule.OnApplicationTick): opened during the screen's Done, the screen took it down with it (2026-12-12
        /// playtest: "no info on my reward for my prisoners I've turned in").</summary>
        public static void ShowReward(TextObject what, int shards, int gold, (int Orcs, int Goblins, bool NoRoom) slaves)
        {
            try
            {
                var lines = new System.Text.StringBuilder();
                if (shards > 0)
                    lines.AppendLine(new TextObject("{=dz_forge_reward_shards}+{SHARDS} Blackshard (now {TOTAL})")
                        .SetTextVariable("SHARDS", shards).SetTextVariable("TOTAL", Blackshard.Balance(Hero.MainHero)).ToString());
                if (gold > 0)
                    lines.AppendLine(new TextObject("{=dz_forge_reward_gold}+{GOLD} denars").SetTextVariable("GOLD", gold).ToString());
                if (slaves.Orcs + slaves.Goblins > 0)
                    lines.AppendLine(new TextObject("{=dz_forge_reward_slaves}+{ORCS} orc and {GOBLINS} goblin slaves join your column")
                        .SetTextVariable("ORCS", slaves.Orcs).SetTextVariable("GOBLINS", slaves.Goblins).ToString());
                else if (slaves.NoRoom)
                    lines.AppendLine(new TextObject("{=dz_forge_reward_noroom}No room in your column for the slaves the Taskmaster had for you").ToString());
                if (lines.Length == 0)
                    lines.AppendLine(new TextObject("{=dz_forge_reward_none}Nothing.").ToString());
                _pendingReward = new InquiryData(what.ToString(), lines.ToString(), true, false,
                    new TextObject("{=dz_forge_reward_ok}Done").ToString(), "", null, null);
            }
            catch (Exception e)
            {
                ModLog.Error("Forge reward window: " + e.Message);
            }
        }

        private static InquiryData _pendingReward;

        /// <summary>The waiting reward window, once the game is back on the map or a town menu.</summary>
        public static void ShowPendingReward()
        {
            if (_pendingReward == null) return;
            try
            {
                if (Campaign.Current == null) { _pendingReward = null; return; }
                if (!(Game.Current?.GameStateManager?.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)) return;
                var data = _pendingReward;
                _pendingReward = null;
                InformationManager.ShowInquiry(data);
            }
            catch (Exception e)
            {
                _pendingReward = null;
                ModLog.Error("Forge reward window: " + e.Message);
            }
        }

        /// <summary>shards / per, with the remainder as a chance of one more (so the expectation is exactly shards / per).</summary>
        private static int Share(int shards, int per, int max) =>
            Math.Max(0, Math.Min(max, shards / per + (MBRandom.RandomInt(per) < shards % per ? 1 : 0)));

        private static bool IsThrall(CharacterObject troop) => troop.StringId == GoblinThrallId || troop.StringId == OrcThrallId || troop.StringId == OgreId;

        // Weekly stock per town: random in [min, max].
        private static int BlackOrcStockMin => DzSettings.BlackOrcStockMin;
        private static int BlackOrcStockMax => DzSettings.BlackOrcStockMax;
        private static int EngineerStockMin => DzSettings.EngineerStockMin;
        private static int EngineerStockMax => DzSettings.EngineerStockMax;
        private static int GoblinThrallStockMin => DzSettings.GoblinThrallStockMin;
        private static int GoblinThrallStockMax => DzSettings.GoblinThrallStockMax;
        private static int OrcThrallStockMin => DzSettings.OrcThrallStockMin;
        private static int OrcThrallStockMax => DzSettings.OrcThrallStockMax;
        private static int OgreStockMin => DzSettings.OgreStockMin;
        private static int OgreStockMax => DzSettings.OgreStockMax;

        // Saving Dictionary<string, int> and <string, string> relies on TOR_Core registering those container types
        // (TOR_Core SaveGameSystem/SaveableTypeDefiners.cs); vanilla does not.
        // "<settlementId>|<troopId or itemId>" -> left this week; cleared weekly, refilled on the next visit.
        private Dictionary<string, int> _stock = new();
        // settlementId -> heroId of its Taskmaster.
        private Dictionary<string, string> _taskmasters = new();
        private bool _knowsPlayer;
        // settlementId -> the machine (troop id) its Forge last built: the two take turns in each Forge.
        private Dictionary<string, string> _lastMachine = new();
        // the clan leaders' own pieces the player has bought (item id): there is one of each, in all the Forges together
        private Dictionary<string, int> _leadersSold = new();

        private readonly HashSet<string> _loggedPlace = new();

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.WeeklyTickEvent.AddNonSerializedListener(this, () => _stock.Clear());
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, ForgeShop.PurgeMarkets);
            CampaignEvents.GameMenuOpened.AddNonSerializedListener(this, args => PlaceTaskmaster());
            CampaignEvents.BeforeMissionOpenedEvent.AddNonSerializedListener(this, PlaceTaskmaster);
            CampaignEvents.LocationCharactersAreReadyToSpawnEvent.AddNonSerializedListener(this, unused => PlaceTaskmaster());
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this, (settlement, open, newOwner, oldOwner, capturer, detail) => OnOwnerChanged(settlement));
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzTaskmasterStock", ref _stock);
            dataStore.SyncData("_dzForgeTaskmasters", ref _taskmasters);
            dataStore.SyncData("_dzForgeKnowsPlayer", ref _knowsPlayer);
            _stock ??= new Dictionary<string, int>();
            _taskmasters ??= new Dictionary<string, string>();
            dataStore.SyncData("_dzForgeMachines", ref _lastMachine);
            _lastMachine ??= new Dictionary<string, string>();
            dataStore.SyncData("_dzForgeLeadersSold", ref _leadersSold);
            _leadersSold ??= new Dictionary<string, int>();
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            try
            {
                AddMenu(starter);
                AddDialogs(starter);
                ForgeShop.Build();
                ForgeShop.PurgeMarkets();
                int made = 0;
                foreach (var settlement in Settlement.All.Where(IsDawiZharrTown))
                    if (Taskmaster(settlement) == null && Create(settlement)) made++;
                ModLog.Info("Forge Taskmasters: " + _taskmasters.Count + " (" + made + " new)");
            }
            catch (Exception e)
            {
                ModLog.Error("Forge: " + e.Message);
            }
        }

        // ---------- the Taskmaster: one hero per Dawi-Zharr town, as TOR's CreateEngineer

        /// <summary>A Dawi-Zharr town, or any town a Dawi-Zharr clan holds (review 2026-12-10: conquest brings a Forge,
        /// so losing Red Eye does not end the Blackshard loop). A conquered town's house_2 is an ordinary house, not
        /// the engineers' hall.</summary>
        internal static bool IsDawiZharrTown(Settlement settlement) =>
            settlement != null && settlement.IsTown && (settlement.Culture?.StringId == CultureGaps.CultureId
                || settlement.OwnerClan?.Culture?.StringId == CultureGaps.CultureId);

        private void OnOwnerChanged(Settlement settlement)
        {
            try
            {
                if (IsDawiZharrTown(settlement) && Taskmaster(settlement) == null && Create(settlement))
                    ModLog.Info("Forge: a Taskmaster opens a Forge in " + settlement.StringId);
            }
            catch (Exception e)
            {
                ModLog.Error("Forge, new town: " + e.Message);
            }
        }

        private Hero Taskmaster(Settlement settlement)
        {
            if (settlement == null || !_taskmasters.TryGetValue(settlement.StringId, out var id)) return null;
            var hero = Hero.FindFirst(h => h.StringId == id);
            return hero != null && hero.IsAlive ? hero : null;
        }

        internal static bool IsTaskmaster(Hero hero)
        {
            var self = Campaign.Current?.GetCampaignBehavior<TaskmasterBehavior>();
            return hero != null && self != null && self._taskmasters.ContainsValue(hero.StringId);
        }

        private bool Create(Settlement settlement)
        {
            var template = MBObjectManager.Instance.GetObject<CharacterObject>(TemplateId);
            if (template == null)
            {
                ModLog.Error("Forge: template " + TemplateId + " not found");
                return false;
            }
            var hero = HeroCreator.CreateSpecialHero(template, settlement, null, null, 60);
            hero.SupporterOf = settlement.OwnerClan;
            hero.Culture = template.Culture; // Dawi-Zharr, also in a conquered town
            // a copy: the template's own name object is shared, and setting its first name renamed every Taskmaster
            // (review 2026-12-12: "Ghazrun the Taskmaster" in two towns)
            var name = template.GetName().CopyTextObject();
            name.SetTextVariable("FIRSTNAME", hero.FirstName);
            hero.SetName(name, hero.FirstName);
            HeroHelper.SpawnHeroForTheFirstTime(hero, settlement);
            hero.CharacterObject.HiddenInEncyclopedia = true;
            _taskmasters[settlement.StringId] = hero.StringId;
            return true;
        }

        private void PlaceTaskmaster()
        {
            var settlement = Settlement.CurrentSettlement;
            var taskmaster = Taskmaster(settlement);
            // one who died (he is made at 60) is replaced on the next visit, not only at the next load (review 2026-12-12)
            if (taskmaster == null && IsDawiZharrTown(settlement) && Create(settlement)) taskmaster = Taskmaster(settlement);
            if (taskmaster == null) return;
            ForgeHall.Place(taskmaster, settlement, ForgeHall.Hall(settlement), SpawnTag, "Forge Taskmaster", _loggedPlace);
        }

        // ---------- the town menu: into the Forge

        private void AddMenu(CampaignGameStarter starter)
        {
            starter.AddGameMenuOption("town", "dz_forge_enter",
                "{=dz_forge_enter}Go to the Forge",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                    var settlement = Settlement.CurrentSettlement;
                    return IsDawiZharrTown(settlement) && ForgeHall.Hall(settlement) != null;
                },
                args =>
                {
                    var hall = ForgeHall.Hall(Settlement.CurrentSettlement);
                    var center = LocationComplex.Current?.GetLocationWithId("center");
                    if (hall == null || PlayerEncounter.LocationEncounter == null) return;
                    PlayerEncounter.LocationEncounter.CreateAndOpenMissionController(hall, center, null, null);
                }, false, 4, false, null);
        }

        // ---------- dialogue

        private void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("dz_forge_first", "start", HubChoices,
                "{=dz_forge_first}A chaos dwarf in a bull-horned helm looks up from a ledger of names, his whip coiled on the table. \"Another face for my ledger. I am {DZ_TASKMASTER}, Taskmaster of this Forge. Captives, slaves and the engines of Hashut all pass through my hands. What do you want?\"",
                () => IsTaskmasterTalking() && ForgeOpen() && !_knowsPlayer, () => _knowsPlayer = true, Priority, null);
            starter.AddDialogLine("dz_forge_again", "start", HubChoices,
                "{=dz_forge_again}You again. Speak, the furnaces are hungry.",
                () => IsTaskmasterTalking() && ForgeOpen() && _knowsPlayer, null, Priority, null);
            // the Forge serves only while the town is held by a Dawi-Zharr realm at peace with the player (2026-12-10:
            // before, any player could trade and start the revolt in a captured Dawi-Zharr town)
            starter.AddDialogLine("dz_forge_closed", "start", "close_window",
                "{=dz_forge_closed}The Taskmaster does not look up from his ledger. \"The Tower does not deal with you. Not here, not now. Begone.\"",
                () => IsTaskmasterTalking() && !ForgeOpen(), null, Priority, null);
            starter.AddDialogLine("dz_forge_hub", HubReturn, HubChoices,
                "{=dz_forge_hub}What else?",
                IsTaskmasterTalking, null, Priority, null);

            // the three branches
            starter.AddPlayerLine("dz_forge_to_captives", HubChoices, "dz_forge_captives",
                "{=dz_forge_to_captives}I have captives and slaves.", null, null, Priority, null, null);
            starter.AddDialogLine("dz_forge_captives", "dz_forge_captives", CaptiveChoices,
                "{=dz_forge_captives}The furnace or the chain. Which is it to be?", null, null, Priority, null);
            starter.AddPlayerLine("dz_forge_to_foundry", HubChoices, "dz_forge_foundry",
                "{=dz_forge_to_foundry}I have business with the foundry.", null, null, Priority - 1, null, null);
            starter.AddDialogLine("dz_forge_foundry", "dz_forge_foundry", FoundryChoices,
                "{=dz_forge_foundry}Thralls, arms and engines go out; scrap comes in. Name it.", null, null, Priority, null);
            starter.AddPlayerLine("dz_forge_to_tower", HubChoices, "dz_forge_tower",
                "{=dz_forge_to_tower}I would speak of the Tower.", null, null, Priority - 2, null, null);
            starter.AddDialogLine("dz_forge_tower", "dz_forge_tower", TowerChoices,
                "{=dz_forge_tower}The Tower sees you from here as well as from Zharr-Naggrund. Ask.", null, null, Priority, null);
            foreach (var branch in new[] { CaptiveChoices, FoundryChoices, TowerChoices })
                starter.AddPlayerLine("dz_forge_back_" + branch, branch, HubReturn, "{=dz_forge_back}Something else.", null, null, Priority - 10, null, null);

            // prisoners for Blackshard
            starter.AddPlayerLine("dz_forge_prisoners", CaptiveChoices, "dz_forge_prisoners_open",
                "{=dz_forge_prisoners2}I bring captives and slaves for the furnaces.",
                null, null, Priority, HasPrisoners, null);
            starter.AddDialogLine("dz_forge_prisoners_open", "dz_forge_prisoners_open", HubReturn,
                "{=dz_forge_prisoners_open}Let me see them. The stronger they are, the more metal they give. The beardlings of the west burn hottest, and orcs earn a little extra.",
                null, OpenTradeScreen, Priority, null);

            // armour melted for Blackshard (2026-12-10, Smelter.cs)
            starter.AddPlayerLine("dz_forge_smelt", FoundryChoices, "dz_forge_smelt_open",
                "{=dz_forge_smelt}I have armour for the furnaces.",
                null, null, Priority, Smelter.HasMetalArmour, null);
            starter.AddDialogLine("dz_forge_smelt_open", "dz_forge_smelt_open", HubReturn,
                "{=dz_forge_smelt_open}Mail and plate. The furnaces care nothing for the shape it held; they want the metal. Feed them, and the Tower pays in Blackshard.",
                null, Smelter.Open, Priority, null);

            // greenskin prisoners into slave levies (2026-12-10)
            starter.AddPlayerLine("dz_forge_chain", CaptiveChoices, "dz_forge_chain_open",
                "{=dz_forge_chain}I have greenskin captives. Put them in chains for me.",
                null, null, Priority, HasGreenskinPrisoners, null);
            starter.AddDialogLine("dz_forge_chain_open", "dz_forge_chain_open", HubReturn,
                "{=dz_forge_chain_open}Goblins and orcs make poor metal and good fodder. Hand them over; they will march at the front of your column, in irons.",
                null, OpenChainScreen, Priority, null);

            // every unit the Forge sells: Black Orcs, Engineer Novices, slaves, loaders, the K'daai and the week's machine
            starter.AddPlayerLine("dz_forge_muster", FoundryChoices, "dz_forge_muster_open",
                "{=dz_forge_muster}Show me who you can muster.",
                null, null, Priority, HasMusterStock, null);
            starter.AddDialogLine("dz_forge_muster_open", "dz_forge_muster_open", "dz_forge_muster_daemons",
                "{=dz_forge_muster_open}{DZ_ORCS} Apprentices of the Infernal Engineers cost {DZ_ENGINEER_PRICE} Blackshard a head. Goblin slaves go for {DZ_GOBLIN_PRICE} denars, orc slaves for {DZ_ORCSLAVE_PRICE}: chained fodder to walk in front of your guns, not worth a shard. Ogre loaders in their red masks, broken to haul shot and rockets to the engines, {DZ_LOADER_PRICE}; they load, they never fire.",
                SetMusterText, null, Priority, null);
            starter.AddDialogLine("dz_forge_muster_daemons", "dz_forge_muster_daemons", HubReturn,
                "{=dz_forge_muster_daemons2}{DZ_KDAAI}{DZ_CENTAURS}{DZ_MACHINE} You have {DZ_SHARDS} Blackshard. Take what you can pay for.",
                SetShardText, OpenRecruitScreen, Priority, null);

            // arms, armour and the great guns (OurGuns.All) for gold and Blackshard, by Standing (ForgeShop)
            starter.AddPlayerLine("dz_forge_shop", FoundryChoices, "dz_forge_shop_open",
                "{=dz_forge_shop2}Show me the Forge's arms, armour and engines.", null, null, Priority, ForgeShop.HasStock, null);
            starter.AddDialogLine("dz_forge_shop_open", "dz_forge_shop_open", "dz_forge_shop_guns",
                "{=dz_forge_shop_open2}Gold for the smiths, Blackshard for the furnaces. What the Tower lets you see, you may buy.",
                null, null, Priority, null);
            starter.AddDialogLine("dz_forge_shop_guns", "dz_forge_shop_guns", HubReturn,
                "{=dz_forge_shop_guns}The foundry finishes one of each engine a week. {DZ_GUN_WARES} Every 50 Engineering in your party gives a place for one, crewed by your artillery troops; a Dreadquake Mortar takes two. {DZ_PLACES} You have {DZ_SHARDS} Blackshard and {DZ_DENARS} denars.",
                SetGunsText, () => ForgeShop.Open(Hero.OneToOneConversationHero?.CurrentSettlement ?? Settlement.CurrentSettlement), Priority, null);

            // how Standing works
            starter.AddPlayerLine("dz_forge_standing", TowerChoices, "dz_forge_standing_1",
                "{=dz_forge_standing}How does one earn the Tower's trust?", null, null, Priority - 1, null, null);
            starter.AddDialogLine("dz_forge_standing_1", "dz_forge_standing_1", "dz_forge_standing_2",
                "{=dz_forge_standing_1h}By deeds. Overseers may buy Black Orcs, the Magma Cannon and the Forge's better arms, Taskmasters the Deathshrieker and the Infernal Guard's arms and armour, and a Hellforge Castellan the Dreadquake Mortar, the greatest gun we have, and the finest work of the Forge.",
                null, null, Priority, null);
            starter.AddDialogLine("dz_forge_standing_2", "dz_forge_standing_2", HubReturn,
                "{=dz_forge_standing_2c}Above them stand those who meet the Tower's Edicts.{DZ_MACHINE} A Hand of the Tower may buy the arms and armour made for the clan leaders themselves. Your standing: {DZ_STANDING}. {DZ_NEXT}",
                SetStandingText, null, Priority, null);

            starter.AddPlayerLine("dz_forge_bye", HubChoices, "dz_forge_close",
                "{=dz_forge_bye}That is all.", null, null, Priority - 10, null, null);
            starter.AddDialogLine("dz_forge_close", "dz_forge_close", "close_window",
                "{=dz_forge_close}Then go. The ledger does not fill itself.", null, null, Priority, null);
        }

        /// <summary>The Forge trades only in a town held by a Dawi-Zharr realm (the AI kingdom or a player's own) that
        /// is not at war with the player.</summary>
        private static bool ForgeOpen()
        {
            var town = Hero.OneToOneConversationHero?.CurrentSettlement ?? Settlement.CurrentSettlement;
            var owner = town?.MapFaction;
            if (owner == null || owner.Culture?.StringId != CultureGaps.CultureId) return false;
            return Hero.MainHero?.MapFaction == null || !FactionManager.IsAtWarAgainstFaction(Hero.MainHero.MapFaction, owner);
        }

        /// <summary>For other behaviours' lines at the Forge (Edicts): the player speaks with a Taskmaster.</summary>
        internal static bool IsTaskmasterTalkingNow() => IsTaskmasterTalking();

        private static bool IsTaskmasterTalking()
        {
            var hero = Hero.OneToOneConversationHero;
            if (!IsTaskmaster(hero)) return false;
            MBTextManager.SetTextVariable("DZ_TASKMASTER", hero.Name);
            return true;
        }

        private static bool SetShardText()
        {
            MBTextManager.SetTextVariable("DZ_SHARDS", Blackshard.Balance(Hero.MainHero));
            return true;
        }

        private static bool SetStandingText()
        {
            MBTextManager.SetTextVariable("DZ_STANDING", SlaveRevoltBehavior.RankName(SlaveRevoltBehavior.Rank()));
            MBTextManager.SetTextVariable("DZ_MACHINE", IronDaemonMissionLogic.Published ? " " + MachineCampaignBehavior.Text("dz_machine_standing") : "");
            MBTextManager.SetTextVariable("DZ_NEXT", SlaveRevoltBehavior.NextStep());
            return true;
        }

        private static bool SetGunsText()
        {
            MBTextManager.SetTextVariable("DZ_GUN_WARES", string.Join(" ", OurGuns.All.Select(gun => GunText(Settlement.CurrentSettlement, gun))));
            int places = MachineCampaignBehavior.Places(MobileParty.MainParty);
            MBTextManager.SetTextVariable("DZ_PLACES", (places == 0 ? MachineCampaignBehavior.Text("dz_machine_no_places")
                : MachineCampaignBehavior.Text("dz_gun_places_now").SetTextVariable("PLACES", places).SetTextVariable("TAKEN", GunPlaces.Taken(MobileParty.MainParty))).ToString());
            MBTextManager.SetTextVariable("DZ_DENARS", Hero.MainHero.Gold);
            return SetShardText();
        }

        // What the Taskmaster says of one great gun: its price, or why the shop does not show it.
        private static string GunText(Settlement settlement, GunSpec gun)
        {
            var text = SlaveRevoltBehavior.Rank() < gun.Rank ? new TextObject("{=dz_forge_gun_ranked}The {GUN} is only for those of the rank of {RANK} or higher.")
                : GunsLeft(settlement, gun) <= 0 ? new TextObject("{=dz_forge_gun_gone}This week's {GUN} is sold.")
                : new TextObject("{=dz_forge_gun_offer}The {GUN}: {GOLD} denars and {COST} Blackshard.");
            return text.SetTextVariable("GUN", MBObjectManager.Instance.GetObject<ItemObject>(gun.ItemId)?.Name ?? new TextObject(gun.Name))
                .SetTextVariable("RANK", SlaveRevoltBehavior.RankName(gun.Rank))
                .SetTextVariable("GOLD", gun.Gold).SetTextVariable("COST", EdictsBehavior.Markup(gun.Shards)).ToString();
        }

        // ---------- shared helpers

        private static CharacterObject Troop(string id) => MBObjectManager.Instance.GetObject<CharacterObject>(id);

        /// <summary>Blackshard the Forge pays for the regular (non-hero) prisoners in a roster.</summary>
        private static int PrisonerShards(TroopRoster roster)
        {
            int worth = roster.GetTroopRoster().Where(e => !e.Character.IsHero).Sum(e => Blackshard.YieldFor(e.Character) * e.Number);
            return (int)Math.Round(worth * SacrificeBehavior.ForgeYieldFactor()); // Hashut's Hunger (Sacrifice.cs)
        }

        // a troop or gun id; guns and the K'daai: one a week
        private int Stock(Settlement settlement, string id)
        {
            if (settlement == null) return 0;
            if (MachineCampaignBehavior.IsMachineId(id)) StockMachine(settlement);
            var key = settlement.StringId + "|" + id;
            if (!_stock.TryGetValue(key, out var left))
            {
                left = id == BlackOrcId ? MBRandom.RandomInt(BlackOrcStockMin, BlackOrcStockMax + 1) + TributariesBehavior.ExtraBlackOrcs() // greenskin tribute (Tributaries.cs)
                    : id == EngineerId ? MBRandom.RandomInt(EngineerStockMin, EngineerStockMax + 1)
                    : id == GoblinThrallId ? MBRandom.RandomInt(GoblinThrallStockMin, GoblinThrallStockMax + 1)
                    : id == OrcThrallId ? MBRandom.RandomInt(OrcThrallStockMin, OrcThrallStockMax + 1)
                    : id == OgreId ? MBRandom.RandomInt(OgreStockMin, OgreStockMax + 1)
                    : id == BullCentaur.FirstTroop ? MBRandom.RandomInt(DzSettings.BullCentaurStockMin, Math.Max(DzSettings.BullCentaurStockMin, DzSettings.BullCentaurStockMax) + 1)
                    : 1;
                _stock[key] = left;
            }
            return left;
        }

        private void TakeStock(Settlement settlement, string id, int count)
        {
            _stock[settlement.StringId + "|" + id] = Math.Max(0, Stock(settlement, id) - count);
        }

        /// <summary>The great guns of this kind the town's Forge has left this week (ForgeShop).</summary>
        internal static int GunsLeft(Settlement settlement, GunSpec gun) =>
            Campaign.Current?.GetCampaignBehavior<TaskmasterBehavior>()?.Stock(settlement, gun.ItemId) ?? 0;

        internal static void TakeGun(Settlement settlement, GunSpec gun, int count) =>
            Campaign.Current?.GetCampaignBehavior<TaskmasterBehavior>()?.TakeStock(settlement, gun.ItemId, count);

        internal static bool LeadersPieceSold(string id) =>
            Campaign.Current?.GetCampaignBehavior<TaskmasterBehavior>()?._leadersSold.ContainsKey(id) == true;

        internal static void SellLeadersPiece(string id)
        {
            var self = Campaign.Current?.GetCampaignBehavior<TaskmasterBehavior>();
            if (self != null) self._leadersSold[id] = 1;
        }

        // One machine a week in each Forge, the Iron Daemon and the Daemon's Tongue in turn, the first drawn at random; none before
        // the hulls are published.
        private void StockMachine(Settlement settlement)
        {
            var town = settlement.StringId + "|";
            const string iron = IronDaemonMissionLogic.IronDaemonTroop, tongue = IronDaemonMissionLogic.DaemonsTongueTroop;
            if (!IronDaemonMissionLogic.Published) { _stock[town + iron] = _stock[town + tongue] = 0; return; }
            if (_lastMachine.TryGetValue(settlement.StringId, out var last) && _stock.ContainsKey(town + iron) && _stock.ContainsKey(town + tongue)) return;
            var next = last == iron ? tongue : last == tongue || MBRandom.RandomInt(2) == 0 ? iron : tongue;
            _stock[town + iron] = next == iron ? 1 : 0;
            _stock[town + tongue] = next == tongue ? 1 : 0;
            _lastMachine[settlement.StringId] = next;
        }

        /// <summary>The machine this town's Forge has left this week, or null.</summary>
        internal CharacterObject MachineInStock(Settlement settlement) =>
            MachineCampaignBehavior.Sold.Where(id => Stock(settlement, id) > 0).Select(Troop).FirstOrDefault(t => t != null);

        internal void TakeMachine(Settlement settlement, CharacterObject machine) => TakeStock(settlement, machine.StringId, 1);

        // ---------- prisoners for Blackshard, on the party screen

        private static bool HasPrisoners(out TextObject why)
        {
            why = null;
            if (PrisonerShards(MobileParty.MainParty.PrisonRoster) > 0) return true;
            if (MobileParty.MainParty.MemberRoster.GetTroopRoster().Any(e => SlaveWeight.IsSlave(e.Character))) return true;
            why = new TextObject("{=dz_taskmaster_no_prisoners2}You have no prisoners or slaves to hand over.");
            return false;
        }

        private void OpenTradeScreen()
        {
            PartyScreenHelper.OpenScreenWithCondition(
                IsTradeable,
                (leftMembers, leftPrisoners, rightMembers, rightPrisoners, leftLimit, rightLimit) => TradeDoneCondition(leftPrisoners, leftMembers),
                (leftMembers, leftPrisoners, rightMembers, rightPrisoners, taken, released, isForced, leftParty, rightParty) => TradeDone(leftPrisoners, leftMembers),
                () => { },
                PartyScreenLogic.TransferState.Transferable,
                PartyScreenLogic.TransferState.Transferable,
                new TextObject("{=dz_taskmaster_pens}The Forge"),
                10000, false, false, PartyScreenHelper.PartyScreenMode.PrisonerManage,
                TroopRoster.CreateDummyTroopRoster(), TroopRoster.CreateDummyTroopRoster());
        }

        private static bool IsTradeable(CharacterObject character, PartyScreenLogic.TroopType type,
            PartyScreenLogic.PartyRosterSide side, PartyBase leftOwnerParty)
        {
            if (character.IsHero) return false;
            // prisoners, and the slaves in the party (Anders 2026-12-10: "turn in slave troops as if they were prisoners")
            return type == PartyScreenLogic.TroopType.Prisoner || (type == PartyScreenLogic.TroopType.Member && SlaveWeight.IsSlave(character));
        }

        // Slaves handed back pay a little gold, never Blackshard (Anders 2026-12-10: "turned in slaves should not give
        // blackshard only give a small amount of gold and count as a prisoner for a settlement's prisoner prosperity
        // bonus"): half the Muster's price of the line's first-tier slave for each tier, so always below what a slave of
        // that tier is worth to buy and train, and no buy-and-return profit on first-tier slaves.
        private static int SlaveGold(TroopRoster slaves) =>
            slaves.GetTroopRoster().Where(e => SlaveWeight.IsSlave(e.Character)).Sum(e =>
                Math.Max(1, ThrallGold(System.Array.IndexOf(OrcLevies, e.Character.StringId) >= 0 ? OrcThrallId : GoblinThrallId) / 2)
                * Math.Max(1, e.Character.Tier) * e.Number);

        /// <summary>What the Forge will give for what is on its side of the trade screen, for the line at the bottom
        /// of that screen (Anders 2026-12-12: "The forge prisoner trade should show what the player recieved on this
        /// screen", like the trade screen's "You will get"); null on any other party screen. Slaves are "up to": the
        /// Taskmaster's share has a chance of one more, and the Forge's stock and the column's room can cut it.</summary>
        public static string ForgePreview(PartyScreenLogic logic)
        {
            try
            {
                if (_musterStock != null && IsMuster(logic))
                {
                    var left = logic.MemberRosters[(int)PartyScreenLogic.PartyRosterSide.Left];
                    int cost = Cost(_musterStock, left), price = GoldCost(_musterStock, left);
                    return cost <= 0 && price <= 0 ? "" : MachineCampaignBehavior.Text("dz_machine_pens_preview")
                        .SetTextVariable("COST", cost).SetTextVariable("GOLD", price).ToString();
                }
                if (logic == null || logic.LeftPartyName?.ToString() != new TextObject("{=dz_taskmaster_pens}The Forge").ToString()) return null;
                var handedOver = logic.PrisonerRosters[(int)PartyScreenLogic.PartyRosterSide.Left];
                var slaves = logic.MemberRosters[(int)PartyScreenLogic.PartyRosterSide.Left];
                var town = Settlement.CurrentSettlement;
                int shards = PrisonerShards(handedOver), gold = SlaveGold(slaves);
                var forge = Campaign.Current?.GetCampaignBehavior<TaskmasterBehavior>();
                int room = SlaveRoom(), orcs = 0, goblins = 0;
                if (shards > 0 && forge != null && town != null)
                {
                    orcs = Math.Min(Math.Min(room, forge.Stock(town, OrcThrallId)), Math.Min(MaxOrcs, (shards + ShardsPerOrc - 1) / ShardsPerOrc));
                    goblins = Math.Min(Math.Min(room - orcs, forge.Stock(town, GoblinThrallId)), Math.Min(MaxGoblins, (shards + ShardsPerGoblin - 1) / ShardsPerGoblin));
                }
                if (shards <= 0 && gold <= 0) return "";
                var parts = new List<string>();
                if (shards > 0) parts.Add(new TextObject("{=dz_forge_preview_shards}{SHARDS} Blackshard").SetTextVariable("SHARDS", shards).ToString());
                if (gold > 0) parts.Add(new TextObject("{=dz_forge_preview_gold}{GOLD} denars").SetTextVariable("GOLD", gold).ToString());
                if (orcs + goblins > 0)
                    parts.Add(new TextObject("{=dz_forge_preview_slaves}up to {ORCS} orc and {GOBLINS} goblin slaves")
                        .SetTextVariable("ORCS", orcs).SetTextVariable("GOBLINS", goblins).ToString());
                var list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " "
                    + new TextObject("{=dz_forge_preview_and}and").ToString() + " " + parts[parts.Count - 1];
                return new TextObject("{=dz_forge_preview}You will get {LIST}").SetTextVariable("LIST", list).ToString();
            }
            catch (Exception e)
            {
                ModLog.Error("Forge preview: " + e.Message);
                return null;
            }
        }

        private static Tuple<bool, TextObject> TradeDoneCondition(TroopRoster handedOver, TroopRoster slaves)
        {
            if (handedOver.TotalManCount + slaves.TotalManCount == 0)
                return new Tuple<bool, TextObject>(true, new TextObject("{=dz_taskmaster_nothing}Nothing handed over."));
            var text = new TextObject("{=dz_taskmaster_tally5}The furnaces will pay {SHARDS} Blackshard for the prisoners and {GOLD} denars for the slaves.")
                .SetTextVariable("SHARDS", PrisonerShards(handedOver)).SetTextVariable("GOLD", SlaveGold(slaves));
            return new Tuple<bool, TextObject>(true, text);
        }

        private static bool TradeDone(TroopRoster handedOver, TroopRoster slaves)
        {
            if (handedOver.TotalManCount + slaves.TotalManCount == 0) return true;
            int shards = PrisonerShards(handedOver), gold = SlaveGold(slaves);
            Blackshard.Add(Hero.MainHero, shards, LedgerBehavior.FromForge);
            LedgerBehavior.Count(LedgerBehavior.ForgeCaptives, handedOver.TotalRegulars);
            LedgerBehavior.Count(LedgerBehavior.SlavesSold, slaves.TotalManCount);
            if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, gold, true);
            InformationManager.DisplayMessage(new InformationMessage(
                new TextObject("{=dz_taskmaster_traded3}The Taskmaster takes them to the pens. You receive {SHARDS} Blackshard and {GOLD} denars.")
                    .SetTextVariable("SHARDS", shards).SetTextVariable("GOLD", gold).ToString()));
            // both count as the town's labour (its prisoner prosperity bonus); Labourers only, not first-tier slaves (review
            // 2026-12-10: first-tier slaves bought here and handed straight back held the bonus at its cap for
            // about 150 denars a week; the Muster sells first-tier slaves only)
            int labour = handedOver.TotalRegulars + slaves.GetTroopRoster().Where(e => e.Character.Tier > 1).Sum(e => e.Number);
            if (labour > 0) PrisonerTitheBehavior.Record(Settlement.CurrentSettlement, labour, true);
            EdictsBehavior.Count(EdictKind.SlaveLevy, handedOver.TotalRegulars); // lords count for nothing (Edicts)
            EdictsBehavior.Count(EdictKind.MineQuota, slaves.TotalManCount);     // slaves handed back go down the town's mines (until 2026-12-27 a mine gang of the player's own)
            // free slaves only for prisoners: slaves handed back give none, or the two would feed each other
            var given = GiveSlaves(shards);
            ShowReward(new TextObject("{=dz_forge_reward_prisoners}The Taskmaster takes them to the pens"), shards, gold, given);
            if (slaves.TotalManCount > 0) ModLog.Info("Forge: " + slaves.TotalManCount + " slaves handed back for " + gold + " denars");
            return true; // what moved to the pens leaves the player's party when the screen closes
        }

        // ---------- greenskin prisoners into slave levies, on the party screen (2026-12-10)

        /// <summary>The slave levy a greenskin prisoner becomes: goblins and hobgoblins the goblin line, orcs the
        /// orc line; prisoner tier 1 to 3 a Slave, 4 and up a Labourer (until 2026-12-27: 1-2 a Slave, 3-4 a Chain-Slave, 5 and up a Labourer). Null if not a greenskin.</summary>
        private static CharacterObject LevyFor(CharacterObject prisoner)
        {
            if (prisoner == null || prisoner.IsHero || !TOR_DawiZharr.Careers.Greenskins.Is(prisoner)) return null;
            var line = prisoner.Race == FaceGen.GetRaceOrDefault("orc") ? OrcLevies : GoblinLevies;
            if (System.Array.IndexOf(line, prisoner.StringId) >= 0) return prisoner; // already one of ours
            var rank = prisoner.Tier <= 3 ? 0 : 1;
            return Troop(line[rank]);
        }

        private static bool HasGreenskinPrisoners(out TextObject why)
        {
            why = null;
            if (MobileParty.MainParty.PrisonRoster.GetTroopRoster().Any(e => LevyFor(e.Character) != null)) return true;
            why = new TextObject("{=dz_forge_chain_none}You hold no goblin or orc prisoners.");
            return false;
        }

        private static int PartyRoom() =>
            Math.Max(0, MobileParty.MainParty.Party.PartySizeLimit - MobileParty.MainParty.MemberRoster.TotalManCount);

        // How many slaves fit: each takes half a slot (SlaveWeight), so twice the free room, never past the limit.
        private static int SlaveRoom() => (int)(PartyRoom() / SlaveWeight.Weight);

        private void OpenChainScreen()
        {
            PartyScreenHelper.OpenScreenWithCondition(
                (character, type, side, leftOwner) => type == PartyScreenLogic.TroopType.Prisoner && LevyFor(character) != null,
                (leftMembers, leftPrisoners, rightMembers, rightPrisoners, leftLimit, rightLimit) => ChainDoneCondition(leftPrisoners),
                (leftMembers, leftPrisoners, rightMembers, rightPrisoners, taken, released, isForced, leftParty, rightParty) => ChainDone(leftPrisoners),
                () => { },
                PartyScreenLogic.TransferState.NotTransferable,
                PartyScreenLogic.TransferState.Transferable,
                new TextObject("{=dz_forge_chain_name}The chain gang"),
                10000, false, false, PartyScreenHelper.PartyScreenMode.PrisonerManage,
                TroopRoster.CreateDummyTroopRoster(), TroopRoster.CreateDummyTroopRoster());
        }

        private static Tuple<bool, TextObject> ChainDoneCondition(TroopRoster chained)
        {
            var count = chained.TotalManCount;
            if (count == 0)
                return new Tuple<bool, TextObject>(true, new TextObject("{=dz_taskmaster_nothing}Nothing handed over."));
            var room = SlaveRoom();
            if (count > room)
                return new Tuple<bool, TextObject>(false, new TextObject("{=dz_forge_chain_full}Your party has room for {ROOM} more; you chose {COUNT}.")
                    .SetTextVariable("ROOM", room).SetTextVariable("COUNT", count));
            return new Tuple<bool, TextObject>(true, new TextObject("{=dz_forge_chain_tally}{COUNT} greenskins will march with you in chains.")
                .SetTextVariable("COUNT", count));
        }

        private static bool ChainDone(TroopRoster chained)
        {
            var count = 0;
            foreach (var e in chained.GetTroopRoster())
            {
                var levy = LevyFor(e.Character);
                if (levy == null || e.Number <= 0) continue;
                MobileParty.MainParty.MemberRoster.AddToCounts(levy, e.Number, false, e.WoundedNumber);
                count += e.Number;
            }
            if (count == 0) return true;
            InformationManager.DisplayMessage(new InformationMessage(
                new TextObject("{=dz_forge_chain_done}The Taskmaster's men rivet the irons shut. {COUNT} slaves join your column.")
                    .SetTextVariable("COUNT", count).ToString()));
            ModLog.Info("Forge: chained " + count + " greenskin prisoners into slave levies");
            return true; // the prisoners moved left leave the player's party when the screen closes
        }

        // ---------- the Forge Muster: every unit the Forge sells, on the party screen

        // Blackshard prices; the thralls' 0 means gold (ThrallGold)
        private static readonly (string Id, int Price)[] MusterTroops =
        {
            (BlackOrcId, BlackOrcPrice), (EngineerId, EngineerPrice), (GoblinThrallId, 0), (OrcThrallId, 0), (OgreId, 0), (KdaaiId, KdaaiPrice),
            (BullCentaur.FirstTroop, BullCentaurPrice),
            // these cost gold besides (MachineCampaignBehavior.PriceGold)
            (IronDaemonMissionLogic.IronDaemonTroop, MachineCampaignBehavior.PriceShards), (IronDaemonMissionLogic.DaemonsTongueTroop, MachineCampaignBehavior.PriceShards),
        };

        private static Dictionary<CharacterObject, int> _musterStock; // of the Muster's screen last opened, for its preview line

        private static TextObject MusterName => new("{=dz_forge_muster_name}The Forge Muster");

        /// <summary>The Muster's own party screen, where a machine may change hands.</summary>
        internal static bool IsMuster(PartyScreenLogic logic) => logic?.LeftPartyName?.ToString() == MusterName.ToString();

        /// <summary>What the Forge has for this player: Black Orcs from Overseer, Bull Centaurs from Hellforge Castellan, the machine only for a Despot of Zharr, the K'daai only for
        /// a Fanatic of Hashut.</summary>
        private int MusterStock(Settlement settlement, string id) =>
            id == KdaaiId && !EdictsBehavior.IsHashutFanatic() ? 0
            : SlaveRevoltBehavior.Rank() < (id == BlackOrcId ? BlackOrcRank : id == BullCentaur.FirstTroop ? BullCentaurRank : MachineCampaignBehavior.IsMachineId(id) ? MachineCampaignBehavior.PlayerRank : 0) ? 0 : Stock(settlement, id);

        private bool HasMusterStock(out TextObject why)
        {
            why = null;
            var settlement = Settlement.CurrentSettlement;
            if (MusterTroops.Any(p => Troop(p.Id) != null && MusterStock(settlement, p.Id) > 0)) return true;
            why = new TextObject("{=dz_forge_muster_none}No one left to muster this week. The Forge has new ones each week.");
            return false;
        }

        // What the Taskmaster says of the week's machine: its price, and why the player cannot have it if so.
        private string MachineText(Settlement settlement)
        {
            if (!IronDaemonMissionLogic.Published || settlement == null) return "";
            if (SlaveRevoltBehavior.Rank() < MachineCampaignBehavior.PlayerRank)
                return " " + MachineCampaignBehavior.Text("dz_machine_rank").SetTextVariable("RANK", SlaveRevoltBehavior.RankName(MachineCampaignBehavior.PlayerRank));
            var machine = MachineInStock(settlement);
            if (machine == null) return " " + MachineCampaignBehavior.Text("dz_machine_sold");
            var text = " " + MachineCampaignBehavior.Text("dz_machine_offer").SetTextVariable("MACHINE", machine.Name)
                .SetTextVariable("GOLD", MachineCampaignBehavior.PriceGold).SetTextVariable("COST", EdictsBehavior.Markup(MachineCampaignBehavior.PriceShards))
                .SetTextVariable("UPKEEP", MachineCampaignBehavior.UpkeepOf(machine));
            var why = MachineCampaignBehavior.NoPlace(MachineCampaignBehavior.Machines(MobileParty.MainParty.MemberRoster) + 1)
                ?? (PartyRoom() < 1 ? MachineCampaignBehavior.Text("dz_machine_party_full") : null);
            return why == null ? text : text + " " + why;
        }

        // What the Taskmaster says of the week's K'daai: his price and the room he takes, or what the player lacks for him.
        private string KdaaiText(Settlement settlement)
        {
            var troop = Troop(KdaaiId);
            if (troop == null) return "";
            if (!EdictsBehavior.IsHashutFanatic())
            {
                var god = Hero.MainHero?.GetDominantReligion();
                var devotion = god?.StringId == EdictsBehavior.HashutId ? Hero.MainHero.GetDevotionLevelForReligion(god) : DevotionLevel.None;
                return new TextObject("{=dz_forge_kdaai_devotion}The {KDAAI} the daemonsmiths forge for Hashut's most devoted alone. {WHY}").SetTextVariable("KDAAI", troop.Name)
                    .SetTextVariable("WHY", (devotion == DevotionLevel.None ? new TextObject("{=dz_forge_kdaai_nogod}You do not hold him above all other gods.")
                        : new TextObject("{=dz_forge_kdaai_rank}You must be his {NEEDED}; you are his {LEVEL}.")
                            .SetTextVariable("NEEDED", GameTexts.FindText("tor_religion_devotionlevel", DevotionLevel.Fanatic.ToString()))
                            .SetTextVariable("LEVEL", GameTexts.FindText("tor_religion_devotionlevel", devotion.ToString()))).ToString()).ToString();
            }
            if (Stock(settlement, KdaaiId) <= 0)
                return new TextObject("{=dz_forge_kdaai_sold}This week's {KDAAI} is sold; the daemonsmiths bind one a week.").SetTextVariable("KDAAI", troop.Name).ToString();
            return new TextObject("{=dz_forge_kdaai_offer}For Hashut's most devoted, one {KDAAI}, bound in bronze this week: {COST} Blackshard. He takes the room of {PLACES} in your party; you have room for {ROOM}.")
                .SetTextVariable("KDAAI", troop.Name).SetTextVariable("COST", EdictsBehavior.Markup(KdaaiPrice))
                .SetTextVariable("PLACES", KdaaiCampaign.Places).SetTextVariable("ROOM", PartyRoom()).ToString();
        }

        // What he says of the Bull Centaurs: nothing of a price to a player who may not have them yet.
        private string BullCentaurText(Settlement settlement)
        {
            var troop = Troop(BullCentaur.FirstTroop);
            if (troop == null || settlement == null) return "";
            if (SlaveRevoltBehavior.Rank() < BullCentaurRank)
                return " " + new TextObject("{=dz_forge_centaur_rank}The Bull Centaurs of Hashut's temples answer to none below a {RANK}.").SetTextVariable("RANK", SlaveRevoltBehavior.RankName(BullCentaurRank));
            int left = Stock(settlement, BullCentaur.FirstTroop);
            return " " + (left <= 0 ? new TextObject("{=dz_forge_centaur_sold}The temple sends no more Bull Centaurs this week.")
                : new TextObject("{=dz_forge_centaur_offer}The temple lends me its Bull Centaurs, {COUNT} this week, at {PRICE} Blackshard a head.")
                    .SetTextVariable("COUNT", left).SetTextVariable("PRICE", EdictsBehavior.Markup(BullCentaurPrice)));
        }

        private bool SetMusterText()
        {
            MBTextManager.SetTextVariable("DZ_CENTAURS", BullCentaurText(Settlement.CurrentSettlement));
            MBTextManager.SetTextVariable("DZ_KDAAI", KdaaiText(Settlement.CurrentSettlement));
            MBTextManager.SetTextVariable("DZ_MACHINE", MachineText(Settlement.CurrentSettlement));
            MBTextManager.SetTextVariable("DZ_ORCS", SlaveRevoltBehavior.Rank() >= BlackOrcRank
                ? new TextObject("{=dz_forge_pens_orcs}Black Orcs at {PRICE} Blackshard a head.").SetTextVariable("PRICE", EdictsBehavior.Markup(BlackOrcPrice))
                : new TextObject("{=dz_forge_pens_orcs_rank}Black Orcs I sell to an {RANK} of the Tower, or better: one broken loose can take a village with him.").SetTextVariable("RANK", SlaveRevoltBehavior.RankName(BlackOrcRank)));
            MBTextManager.SetTextVariable("DZ_ENGINEER_PRICE", EdictsBehavior.Markup(EngineerPrice));
            MBTextManager.SetTextVariable("DZ_GOBLIN_PRICE", ThrallGold(GoblinThrallId));
            MBTextManager.SetTextVariable("DZ_ORCSLAVE_PRICE", ThrallGold(OrcThrallId));
            MBTextManager.SetTextVariable("DZ_LOADER_PRICE", ThrallGold(OgreId));
            return SetShardText();
        }

        // The Forge's troops sit on the left; the player moves the ones he buys to his party. Only the Forge's troops can
        // move, so the player cannot sell his own (a troop moved back to the left is only un-bought).
        private void OpenRecruitScreen()
        {
            var settlement = Settlement.CurrentSettlement;
            if (settlement == null) return;
            var stock = new Dictionary<CharacterObject, int>();
            var muster = TroopRoster.CreateDummyTroopRoster();
            foreach (var (id, _) in MusterTroops)
            {
                var troop = Troop(id);
                var left = MusterStock(settlement, id);
                if (troop == null || left <= 0) continue;
                muster.AddToCounts(troop, left);
                stock[troop] = left;
            }
            _musterStock = stock;
            PartyScreenHelper.OpenScreenWithCondition(
                (character, type, side, leftOwner) => type == PartyScreenLogic.TroopType.Member && stock.ContainsKey(character),
                (leftMembers, leftPrisoners, rightMembers, rightPrisoners, leftLimit, rightLimit) => RecruitDoneCondition(stock, leftMembers, rightMembers),
                (leftMembers, leftPrisoners, rightMembers, rightPrisoners, taken, released, isForced, leftParty, rightParty) => RecruitDone(settlement, stock, leftMembers),
                () => { },
                PartyScreenLogic.TransferState.Transferable,
                PartyScreenLogic.TransferState.NotTransferable,
                MusterName,
                10000, false, false, PartyScreenHelper.PartyScreenMode.TroopsManage,
                muster, TroopRoster.CreateDummyTroopRoster());
        }

        private static int Bought(Dictionary<CharacterObject, int> stock, TroopRoster left, CharacterObject troop) =>
            stock[troop] - left.GetTroopRoster().Where(e => e.Character == troop).Sum(e => e.Number);

        private static int Cost(Dictionary<CharacterObject, int> stock, TroopRoster left) =>
            stock.Keys.Where(t => !IsThrall(t)).Sum(t => Math.Max(0, Bought(stock, left, t)) * EdictsBehavior.Markup(MusterTroops.First(p => p.Id == t.StringId).Price));

        private static int GoldCost(Dictionary<CharacterObject, int> stock, TroopRoster left) =>
            stock.Keys.Where(IsThrall).Sum(t => Math.Max(0, Bought(stock, left, t)) * ThrallGold(t.StringId))
            + MachinesBought(stock, left) * MachineCampaignBehavior.PriceGold;

        private static int MachinesBought(Dictionary<CharacterObject, int> stock, TroopRoster left) =>
            stock.Keys.Where(t => MachineCampaignBehavior.IsMachineId(t.StringId)).Sum(t => Math.Max(0, Bought(stock, left, t)));

        private static Tuple<bool, TextObject> RecruitDoneCondition(Dictionary<CharacterObject, int> stock, TroopRoster left, TroopRoster party)
        {
            if (stock.Keys.Any(t => Bought(stock, left, t) < 0))
                return new Tuple<bool, TextObject>(false, new TextObject("{=dz_forge_muster_nosell}The Forge buys no troops here. Leave your own where they are."));
            // the Forge's troops are never wounded: any there are the player's own, swapped for healthy ones (review 2026-12-12)
            if (left.GetTroopRoster().Any(e => e.WoundedNumber > 0))
                return new Tuple<bool, TextObject>(false, new TextObject("{=dz_forge_muster_nowounded}The Forge takes no wounded. Keep your own where they are."));
            bool machines = MachinesBought(stock, left) > 0, kdaai = stock.Keys.Any(t => t.StringId == KdaaiId && Bought(stock, left, t) > 0);
            // Room for every troop taken (backlog v0.7 row 4, 2026-12-27; until then only for a K'daai or a machine). A party already over its
            // limit that takes nothing is let through: promotions on this screen change no numbers.
            if (stock.Keys.Any(t => Bought(stock, left, t) > 0))
            {
                // "party" is the player's own roster with what he chose already in it, so a K'daai has lowered its limit by his weight (KdaaiCampaign.cs)
                int over = party.TotalManCount - MobileParty.MainParty.Party.PartySizeLimit;
                var why = (machines ? MachineCampaignBehavior.NoPlace(MachineCampaignBehavior.Machines(party)) : null)
                    ?? (over <= 0 ? null : kdaai ? new TextObject("{=dz_forge_kdaai_full}A K'daai takes the room of {PLACES}. Your party is {OVER} over its limit with what you chose.")
                        .SetTextVariable("PLACES", KdaaiCampaign.Places).SetTextVariable("OVER", over)
                    : machines ? MachineCampaignBehavior.Text("dz_machine_party_full")
                    : new TextObject("{=dz_forge_muster_full2}Your party is {OVER} over its limit with what you chose. Leave some with the Forge; a slave takes half a place.").SetTextVariable("OVER", over));
                if (why != null) return new Tuple<bool, TextObject>(false, why);
            }
            var cost = Cost(stock, left);
            var gold = GoldCost(stock, left);
            // less what TOR will take for promotions made on this screen (review 2026-12-10: both checks passed on the
            // full balance, so one balance paid twice)
            var balance = Blackshard.Balance(Hero.MainHero) - TOR_Core.CampaignMechanics.CustomResources.CustomResourceManager.GetPendingFor(Blackshard.Id);
            if (cost > balance)
                return new Tuple<bool, TextObject>(false, new TextObject("{=dz_forge_pens_poor}That costs {COST} Blackshard; you have {SHARDS}.")
                    .SetTextVariable("COST", cost).SetTextVariable("SHARDS", balance));
            // and less the denars of those promotions, which the screen takes after ours (review 2026-12-24)
            var purse = Hero.MainHero.Gold + Math.Min(0, (GameStateManager.Current?.ActiveState as TaleWorlds.CampaignSystem.GameState.PartyState)?.PartyScreenLogic?.CurrentData?.PartyGoldChangeAmount ?? 0);
            if (gold > purse)
                return new Tuple<bool, TextObject>(false, MachineCampaignBehavior.Text("dz_machine_poor_gold").SetTextVariable("GOLD", gold).SetTextVariable("HAVE", purse));
            return new Tuple<bool, TextObject>(true, new TextObject("{=dz_forge_pens_cost2}That costs {COST} Blackshard and {GOLD} denars.")
                .SetTextVariable("COST", cost).SetTextVariable("GOLD", gold));
        }

        private bool RecruitDone(Settlement settlement, Dictionary<CharacterObject, int> stock, TroopRoster left)
        {
            var cost = Cost(stock, left);
            var gold = GoldCost(stock, left);
            if (!stock.Keys.Any(t => Bought(stock, left, t) > 0)) return true; // by what was taken, not by its price: a setting can make it free (review 2026-12-27)
            int engines = Math.Min(cost, MachinesBought(stock, left) * EdictsBehavior.Markup(MachineCampaignBehavior.PriceShards));
            if (engines > 0) Blackshard.Add(Hero.MainHero, -engines, LedgerBehavior.ToGuns);
            if (cost > engines) Blackshard.Add(Hero.MainHero, engines - cost, LedgerBehavior.ToPens);
            if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, gold, true);
            foreach (var troop in stock.Keys)
            {
                var bought = Bought(stock, left, troop);
                if (bought <= 0) continue;
                TakeStock(settlement, troop.StringId, bought);
                if (!MachineCampaignBehavior.IsMachineId(troop.StringId)) continue;
                MachineCampaignBehavior.Current?.Record(MobileParty.MainParty, troop.StringId, bought);
                ModLog.Info("machines: the player buys the " + troop.Name + " at " + settlement.Name + " for " + MachineCampaignBehavior.PriceGold
                            + " denars and " + engines + " Blackshard");
            }
            InformationManager.DisplayMessage(new InformationMessage(
                new TextObject("{=dz_forge_muster_bought}The Taskmaster musters your new troops. You pay {COST} Blackshard and {GOLD} denars.")
                    .SetTextVariable("COST", cost).SetTextVariable("GOLD", gold).ToString()));
            ModLog.Info("Forge: bought troops for " + cost + " Blackshard and " + gold + " denars");
            return true;
        }
    }
}
