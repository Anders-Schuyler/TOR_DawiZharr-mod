// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace TOR_DawiZharr
{
    /// <summary>
    /// AI lords restock at the Forge (systems review 2026-12-10, "AI lords buy Black Orcs and engineers"). The
    /// player buys Black Orcs and Engineer Novices at the Forge; nobody recruits them, so AI armies used up
    /// what their party templates started with and never got more. Now, when a Dawi-Zharr lord's party enters a town
    /// of a Dawi-Zharr realm, it tops its Black Orcs up to OrcTarget and its engineers up to EngineerTarget (every
    /// tier of each line counts). A lord who places artillery keeps 3 to 5 engineers per gun he may place (Anders
    /// 2026-12-14: "3-5 for every 50 points of engineering"; TOR gives a lord one gun per 50 Engineering, at least one,
    /// GetPlaceableArtilleryCount); the number is drawn from 3 to 5 per gun at each visit. At most once a week per party, within its party limit and its leader's gold, at
    /// the game's recruitment price. Not the player's clan. With it, now and then, the Forge's Dreadquake Mortar, Iron Daemon or
    /// Daemon's Tongue, from the stock the player buys from (Anders 2026-12-23 and 24; the rules: LordBuys in Artillery.cs and MachineCampaign.cs).
    /// </summary>
    internal sealed class ForgeRestockBehavior : CampaignBehaviorBase
    {
        private const string BlackOrcId = "tor_cd_black_orc";
        private const string EngineerId = "tor_cd_infernal_engineer_novice";
        private const int OrcTarget = 8;
        private const int EngineerTarget = 4;
        private const int CrewPerGunMin = 3, CrewPerGunMax = 5; // engineers per gun a lord may place (Anders 2026-12-14)
        private const string AdeptId = "tor_cd_infernal_engineer_adept";
        private const float DaysBetween = 7f;
        private const int GoldReserve = 2000; // leaves the lord this much for wages

        private Dictionary<string, float> _lastRestock = new();
        private bool _gunnersCrewed;

        public override void RegisterEvents()
        {
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => CrewGunners());
        }

        /// <summary>
        /// Once per campaign: every Dawi-Zharr lord who can place artillery gets Engineer Adepts up to
        /// CrewPerGunMin engineers per gun (review 2026-12-10: they started with 1 or 2 Novices, and TOR lets only
        /// ArtilleryCrew troops serve a gun), and the Warhost, the artillery clan, its Ogre Loaders. Not the player's clan.
        /// </summary>
        private void CrewGunners()
        {
            if (_gunnersCrewed) return;
            _gunnersCrewed = true;
            try
            {
                var adept = MBObjectManager.Instance.GetObject<CharacterObject>(AdeptId);
                if (adept == null) return;
                var ogre = MBObjectManager.Instance.GetObject<CharacterObject>(GunLoaders.OgreId);
                var wild = MBObjectManager.Instance.GetObject<CharacterObject>("tor_cd_hobgoblin_wild");
                int parties = 0, troops = 0, loaders = 0;
                foreach (var party in MobileParty.AllLordParties)
                {
                    var leader = party.LeaderHero;
                    if (leader == null || leader.Clan == Clan.PlayerClan || leader.Culture?.StringId != CultureGaps.CultureId) continue;
                    if (!TOR_Core.Extensions.HeroExtensions.CanPlaceArtillery(leader)) continue;
                    int have = party.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero && e.Character.StringId.StartsWith("tor_cd_infernal_engineer")).Sum(e => e.Number);
                    int add = Math.Min(CrewPerGunMin * Guns(leader) - have, party.Party.PartySizeLimit - party.MemberRoster.TotalManCount);
                    if (add > 0)
                    {
                        party.MemberRoster.AddToCounts(adept, add);
                        parties++; troops += add;
                    }
                    if (ogre == null || leader.Clan?.StringId != DawiZharrArtillery.GunnerClanId) continue;
                    // one per gun, each in the place of a hobgoblin of the same level, as a new game leaves little room; the other lords buy theirs at the Forge
                    int ogres = Math.Min(DawiZharrArtillery.GunsFor(leader.StringId).Sum(g => g.Charges), wild == null ? 0 : party.MemberRoster.GetTroopCount(wild));
                    if (ogres <= 0) continue;
                    party.MemberRoster.AddToCounts(wild, -ogres);
                    party.MemberRoster.AddToCounts(ogre, ogres);
                    loaders += ogres;
                }
                ModLog.Info($"forge restock: {troops} Engineer Adepts to {parties} artillery lords, {loaders} Ogre Loaders to the Warhost of Zharr");
            }
            catch (Exception e)
            {
                ModLog.Error("forge restock, gunner crews: " + e.Message);
            }
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzForgeRestock", ref _lastRestock);
            dataStore.SyncData("_dzGunnersCrewed", ref _gunnersCrewed);
            _lastRestock ??= new Dictionary<string, float>();
            // forget parties gone for more than a month (review 2026-12-10: the list only grew)
            if (dataStore.IsLoading && Campaign.Current != null)
            {
                float now = (float)CampaignTime.Now.ToDays;
                foreach (var id in _lastRestock.Where(kv => now - kv.Value > 30f).Select(kv => kv.Key).ToList())
                    _lastRestock.Remove(id);
            }
        }

        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            try
            {
                if (party == null || !party.IsLordParty || settlement == null || !settlement.IsTown) return;
                var leader = party.LeaderHero;
                if (leader == null || leader.Clan == null || leader.Clan == Clan.PlayerClan) return;
                if (leader.Culture?.StringId != CultureGaps.CultureId) return;
                if (settlement.OwnerClan?.Kingdom == null || settlement.OwnerClan.Kingdom.Culture?.StringId != CultureGaps.CultureId) return;
                float now = (float)CampaignTime.Now.ToDays;
                if (_lastRestock.TryGetValue(party.StringId, out var last) && now - last < DaysBetween) return;
                _lastRestock[party.StringId] = now;

                int orcs = Buy(party, leader, BlackOrcId, "tor_cd_black_orc", OrcTarget);
                int guns = Math.Max(0, Guns(leader) - MachineCampaignBehavior.Machines(party.MemberRoster)); // a machine has a gun's place and its own crew
                int engineers = Buy(party, leader, EngineerId, "tor_cd_infernal_engineer",
                    guns > 0 ? guns * MBRandom.RandomInt(CrewPerGunMin, CrewPerGunMax + 1) : EngineerTarget);
                // one loader per gun he brings, not per place (Anders 2026-12-15): an Ogre Loader, less any Orc Gun-Slaves taken from the revolt's bands
                int orcLoaders = party.MemberRoster.GetTroopRoster().Where(e => e.Character.StringId == DzSlaveRevoltQuest.GunSlaveId).Sum(e => e.Number);
                int wanted = Math.Min(guns, DawiZharrArtillery.GunsFor(leader.StringId).Sum(g => g.Charges)) - orcLoaders;
                int loaders = wanted > 0 ? Buy(party, leader, GunLoaders.OgreId, GunLoaders.OgreId, wanted) : 0;
                // Astragoth's clan alone keeps Bull Centaurs (Anders 2026-12-24); every tier of the line counts
                int centaurs = leader.Clan.StringId == BullCentaur.ClanId ? Buy(party, leader, BullCentaur.FirstTroop, BullCentaur.TroopPrefix, DzSettings.BullCentaurPerDisciplesParty) : 0;
                if (orcs + engineers + loaders + centaurs > 0)
                    ModLog.Info($"forge restock: {party.Name} bought {orcs} Black Orcs, {engineers} engineers, {loaders} Ogre Loaders and {centaurs} Bull Centaurs at {settlement.Name}");
                Campaign.Current.GetCampaignBehavior<DawiZharrArtilleryBehavior>()?.LordBuys(party, leader, settlement);
                MachineCampaignBehavior.Current?.LordBuys(party, leader, settlement);
            }
            catch (Exception e)
            {
                ModLog.Error("forge restock: " + e.Message);
            }
        }

        /// <summary>Guns the lord may place (TOR: one per 50 Engineering, at least one for an AI lord); 0 if he places none.</summary>
        private static int Guns(Hero leader) =>
            TOR_Core.Extensions.HeroExtensions.CanPlaceArtillery(leader) ? Math.Max(1, TOR_Core.Extensions.HeroExtensions.GetPlaceableArtilleryCount(leader)) : 0;

        private static int Buy(MobileParty party, Hero leader, string troopId, string lineKey, int target)
        {
            var troop = MBObjectManager.Instance.GetObject<CharacterObject>(troopId);
            if (troop == null) return 0;
            int have = party.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero && e.Character.StringId.StartsWith(lineKey)).Sum(e => e.Number);
            int room = party.Party.PartySizeLimit - party.MemberRoster.TotalManCount;
            int want = Math.Min(target - have, room);
            if (want <= 0) return 0;
            int price = Math.Max(1, Campaign.Current.Models.PartyWageModel.GetTroopRecruitmentCost(troop, leader).RoundedResultNumber);
            int afford = Math.Max(0, (leader.Gold - GoldReserve) / price);
            int count = Math.Min(want, afford);
            if (count <= 0) return 0;
            GiveGoldAction.ApplyBetweenCharacters(leader, null, count * price, true);
            party.MemberRoster.AddToCounts(troop, count);
            return count;
        }
    }
}
