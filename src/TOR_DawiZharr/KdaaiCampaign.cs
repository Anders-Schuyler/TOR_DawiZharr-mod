// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.CampaignMechanics.Religion;
using TOR_Core.CampaignMechanics.TORCustomSettlement;
using TOR_Core.CampaignMechanics.TORCustomSettlement.CustomSettlementMenus;
using TOR_Core.Extensions;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// K'daai Fireborn on the campaign map (Anders 2026-12-03: "lighter k'daai and you should have to be at a high
    /// worship rank with hashut to be able to even get them").
    /// Weight: TOR counts the K'daai as a minotaur (Minotaur attribute), and each minotaur in the player clan's parties
    /// costs 8 party slots (TORPartySizeModel.ApplyMonstrousUnitWeight: -7 each on top of the troop itself). Here each
    /// K'daai gets 5 of those back, so it costs 3; TOR's own minotaurs keep their weight. Player clan only, as TOR's.
    /// The player buys them at the Forge, as a Fanatic of Hashut (TOR's top devotion rank; TaskmasterBehavior.cs), and prayer gives him none
    /// (Anders 2026-12-24: "since they are forged by daemonsmiths it might be devoted & purchase at the forge"). TOR's shrine gives its
    /// religion's first basic Soldier troop to followers at Devoted or above who pray there (ShrineMenuLogic.PrayingTick): the K'daai are
    /// taken out of the cult's troop list for the length of the call.
    /// Other parties: TOR gives every lord of the shrine's religion who enters it 3 to 14 of that troop, free. K'daai are tier 6
    /// where the other cults' troops are tier 3, so at the Shrine of Hashut a lord gets PerVisit, and none that would
    /// take his party past MostInParty (design review 2026-12-24, 1.4), more in the Legion of Azgorh. The player's own companions and family get none there: he could take
    /// them over. Drazhoath's four at the start are ClanLeaders.cs's.
    /// </summary>
    internal static class KdaaiCampaign
    {
        internal const string TroopPrefix = "tor_cd_kdaai";
        private const string Religion = "cult_of_hashut";
        private const int SlotsBack = 5;
        internal const int Places = 8 - SlotsBack; // one K'daai's room in the player's party
        internal const string LegionId = "dawi_zharr_clan_1"; // Drazhoath's, the K'daai clan (Anders 2026-12-24)
        // a lord's K'daai of either kind, by the shrine: 6 lords with 6 and 12 with 3 are 72 in all, as 18 with 4 were
        private static int MostInLegionParty => DzSettings.KdaaiPerLegionParty;
        private static int MostInParty => DzSettings.KdaaiPerLordParty;

        [HarmonyPatch(typeof(TORPartySizeModel), nameof(TORPartySizeModel.GetPartyMemberSizeLimit))]
        private static class LighterKdaai
        {
            private static void Postfix(PartyBase party, ref ExplainedNumber __result)
            {
                try
                {
                    if (party?.MemberRoster == null || party.LeaderHero?.Clan != Clan.PlayerClan) return;
                    int count = 0;
                    foreach (var element in party.MemberRoster.GetTroopRoster())
                    {
                        var troop = element.Character;
                        if (troop != null && troop.StringId.StartsWith(TroopPrefix) && troop.IsMinotaur()) count += element.Number;
                    }
                    if (count > 0)
                        __result.Add(SlotsBack * count, new TextObject("{=dz_kdaai_weight}K'daai are lighter than minotaurs"));
                }
                catch (Exception e)
                {
                    ModLog.Error("k'daai weight: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ShrineMenuLogic), "PrayingTick")]
        private static class NoneByPrayer
        {
            private static int _toldOnDay = -1;

            private static void Prefix(out List<CharacterObject> __state)
            {
                __state = null;
                try
                {
                    var religion = Hero.MainHero?.GetDominantReligion();
                    if (religion == null || religion.StringId != Religion) return;
                    var kdaai = religion.ReligiousTroops.Where(t => t != null && t.StringId.StartsWith(TroopPrefix)).ToList();
                    if (kdaai.Count == 0) return;
                    religion.ReligiousTroops.RemoveAll(t => kdaai.Contains(t));
                    __state = kdaai;
                    int today = (int)CampaignTime.Now.ToDays;
                    if ((int)Hero.MainHero.GetDevotionLevelForReligion(religion) >= (int)DevotionLevel.Devoted && _toldOnDay != today)
                    {
                        _toldOnDay = today;
                        InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                            "{=dz_kdaai_at_forge}No K'daai come from the altar: the daemonsmiths forge them for Hashut's most devoted. Ask at the Forge.").ToString(), Colors.Yellow));
                    }
                }
                catch (Exception e)
                {
                    ModLog.Error("k'daai shrine gate: " + e.Message);
                }
            }

            private static void Finalizer(List<CharacterObject> __state) => PutBack(__state);
        }

        private static void PutBack(List<CharacterObject> kdaai)
        {
            if (kdaai == null) return;
            var religion = ReligionObject.All.FirstOrDefault(r => r.StringId == Religion);
            if (religion == null) return;
            foreach (var troop in kdaai)
                if (!religion.ReligiousTroops.Contains(troop)) religion.ReligiousTroops.Insert(0, troop);  // ours is listed first
        }

        /// <summary>K'daai a lord gets at one visit: one; in the Legion two, three for a Fanatic. TOR's own rule gives none below Follower.</summary>
        private static int PerVisit(DevotionLevel devotion, bool legion) => devotion switch
        {
            DevotionLevel.Follower => legion ? 2 : 1,
            DevotionLevel.Devoted => legion ? 2 : 1,
            DevotionLevel.Fanatic => legion ? 3 : 1,
            _ => 0,
        };

        internal static int ShrineGift(DevotionLevel devotion, bool legion, int held, int room) =>
            Math.Max(0, Math.Min(PerVisit(devotion, legion), Math.Min((legion ? MostInLegionParty : MostInParty) - held, room)));

        /// <summary>
        /// TOR's gift to lords who enter a shrine, for our troop only: the K'daai are out of the cult's list while TOR's
        /// method runs (its blessing and every other cult's gift go on as they were), then come here in our number, by
        /// TOR's own conditions and with its event.
        /// </summary>
        [HarmonyPatch(typeof(TORCustomSettlementCampaignBehavior), "OnSettlementEntered")]
        private static class FewForLords
        {
            private static void Prefix(MobileParty party, Settlement settlement, Hero leaderHero, out List<CharacterObject> __state)
            {
                __state = null;
                try
                {
                    if (party == null || leaderHero == null || party == MobileParty.MainParty) return;
                    if (settlement?.SettlementComponent is not ShrineComponent shrine || shrine.Religion?.StringId != Religion) return;
                    var kdaai = shrine.Religion.ReligiousTroops?.Where(t => t != null && t.StringId.StartsWith(TroopPrefix)).ToList();
                    if (kdaai == null || kdaai.Count == 0) return;
                    shrine.Religion.ReligiousTroops.RemoveAll(t => kdaai.Contains(t));
                    __state = kdaai;
                }
                catch (Exception e)
                {
                    ModLog.Error("k'daai for lords: " + e.Message);
                }
            }

            private static void Finalizer(MobileParty party, Settlement settlement, Hero leaderHero, List<CharacterObject> __state)
            {
                if (__state == null) return;
                PutBack(__state);
                try
                {
                    if (leaderHero.Clan == Clan.PlayerClan) return; // the Forge is his clan's one source
                    var religion = leaderHero.GetDominantReligion();
                    if (religion == null || religion.StringId != Religion) return;
                    var troop = __state.FirstOrDefault(t => t.IsBasicTroop && t.Occupation == Occupation.Soldier);
                    if (troop == null) return;
                    int held = party.MemberRoster.GetTroopRoster().Where(e => e.Character != null && e.Character.StringId.StartsWith(TroopPrefix)).Sum(e => e.Number);
                    int count = ShrineGift(leaderHero.GetDevotionLevelForReligion(religion), leaderHero.Clan?.StringId == LegionId, held, party.Party.PartySizeLimit - party.MemberRoster.TotalManCount);
                    if (count <= 0) return;
                    party.MemberRoster.AddToCounts(troop, count);
                    CampaignEventDispatcher.Instance.OnTroopRecruited(leaderHero, settlement, null, troop, count);
                }
                catch (Exception e)
                {
                    ModLog.Error("k'daai for lords: " + e.Message);
                }
            }
        }
    }
}
