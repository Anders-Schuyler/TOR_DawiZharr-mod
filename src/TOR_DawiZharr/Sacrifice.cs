// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TOR_Core.CampaignMechanics.Religion;
using TOR_Core.Extensions;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Sacrifice to Hashut (backlog 2026-12-14; Anders: "work the backlog starting with idea 1 & 2"). A follower of
    /// Hashut burns prisoners on the god's altar, at the Shrine of Hashut or in a Dawi-Zharr town: a third fate for a
    /// captive besides the Forge and the mines. An offering is worth what the Forge would pay for it (Blackshard.
    /// YieldFor), which is its cost. Devotion: +1 per 10 of worth, at most 10 a week (praying gives 5 a blessing, so
    /// burning about doubles the climb to Devoted and Fanatic, and to the K'daai). Faith xp: 2 per point of worth.
    /// Worth 50 or more brings a choice of blessing: 7 days, 14 from 100, 21 from 200 (one at a time; a new one
    /// replaces it): Hashut's Hunger (the Forge pays 25% more Blackshard for prisoners), the Bull's Bargain (Forge
    /// Blackshard prices 20% lower) or Fire in the Veins (+1 Winds of Magic recharge).
    /// Rule (Anders 2026-12-14): no lords. Only regular prisoners can be put on the altar; TOR does not replace dead lords.
    /// </summary>
    public class SacrificeBehavior : CampaignBehaviorBase
    {
        public const string HashutId = "cult_of_hashut";
        public const int WorthPerDevotion = 10, XpPerWorth = 2;
        public static int WeeklyDevotion => DzSettings.SacrificeWeeklyDevotion;
        public static int BlessingWorth => DzSettings.SacrificeWorthForBlessing;
        public static int LongerWorth => DzSettings.SacrificeWorthForLongerBlessing;
        public static int LongestWorth => DzSettings.SacrificeWorthForLongestBlessing;
        public const int ShortDays = 7, LongerDays = 14, LongestDays = 21;
        public static float HungerFactor => DzSettings.HashutsHungerYieldFactor;
        public static float BargainFactor => DzSettings.BullsBargainPriceFactor;
        public static float FireWinds => DzSettings.FireInTheVeinsWinds;
        private const string AltarName = "{=dz_altar_name}Hashut's altar";

        public enum Blessing { None = 0, Hunger = 1, Bargain = 2, Fire = 3 }

        private int _blessing;
        private CampaignTime _blessingUntil = CampaignTime.Zero;
        private int _week = -1, _weekDevotion;

        private static SacrificeBehavior Instance => Campaign.Current?.GetCampaignBehavior<SacrificeBehavior>();

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzSacrificeBlessing", ref _blessing);
            dataStore.SyncData("_dzSacrificeUntil", ref _blessingUntil);
            dataStore.SyncData("_dzSacrificeWeek", ref _week);
            dataStore.SyncData("_dzSacrificeWeekDevotion", ref _weekDevotion);
        }

        // ---------- the blessings, read elsewhere

        public static Blessing Active()
        {
            var me = Instance;
            return me != null && me._blessing != 0 && me._blessingUntil.IsFuture ? (Blessing)me._blessing : Blessing.None;
        }

        /// <summary>Multiplier on the Blackshard the Forge pays for prisoners (TaskmasterBehavior.PrisonerShards).</summary>
        public static int DaysLeft()
        {
            var me = Instance;
            return me == null || !me._blessingUntil.IsFuture ? 0 : Math.Max(1, (int)Math.Ceiling((me._blessingUntil - CampaignTime.Now).ToDays));
        }

        public static TextObject BlessingName(Blessing blessing) => blessing switch
        {
            Blessing.Hunger => new TextObject("{=dz_blessing_hunger}Hashut's Hunger"),
            Blessing.Bargain => new TextObject("{=dz_blessing_bargain}The Bull's Bargain"),
            Blessing.Fire => new TextObject("{=dz_blessing_fire}Fire in the Veins"),
            _ => new TextObject(""),
        };

        public static float ForgeYieldFactor() => Active() == Blessing.Hunger ? HungerFactor : 1f;

        /// <summary>Multiplier on the Forge's Blackshard prices (EdictsBehavior.Markup).</summary>
        public static float PriceFactor() => Active() == Blessing.Bargain ? BargainFactor : 1f;

        [HarmonyPatch(typeof(TORAbilityModel), nameof(TORAbilityModel.GetWindsRechargeRate))]
        internal static class FireInTheVeins
        {
            private static void Postfix(CharacterObject baseCharacter, ref float __result)
            {
                if (baseCharacter != null && Hero.MainHero != null && baseCharacter == Hero.MainHero.CharacterObject && Active() == Blessing.Fire)
                    __result += FireWinds;
            }
        }

        // ---------- who and where

        private static bool IsFollower()
        {
            var religion = Hero.MainHero?.GetDominantReligion();
            return religion != null && religion.StringId == HashutId;
        }

        private static bool HasOfferings() =>
            MobileParty.MainParty?.PrisonRoster.GetTroopRoster().Any(e => !e.Character.IsHero && e.Number > 0) == true;

        private static bool AtHashutShrine()
        {
            var component = Settlement.CurrentSettlement?.SettlementComponent as TOR_Core.CampaignMechanics.TORCustomSettlement.ShrineComponent;
            return component != null && component.IsActive && component.Religion?.StringId == HashutId;
        }

        private static bool AtDawiZharrTown()
        {
            var town = Settlement.CurrentSettlement;
            return TaskmasterBehavior.IsDawiZharrTown(town) && town.MapFaction != null && Hero.MainHero?.MapFaction != null
                && !FactionManager.IsAtWarAgainstFaction(Hero.MainHero.MapFaction, town.MapFaction);
        }

        private void AddMenus(CampaignGameStarter starter)
        {
            starter.AddGameMenuOption("town", "dz_sacrifice_town", "{=dz_sacrifice_town}Burn captives on Hashut's altar",
                args => MenuCondition(args, AtDawiZharrTown()), args => Open(), false, 6, false, null);
            starter.AddGameMenuOption("shrine_menu", "dz_sacrifice_shrine", "{=dz_sacrifice_shrine}Burn captives on Hashut's altar",
                args => MenuCondition(args, AtHashutShrine()), args => Open(), false, 2, false, null);
        }

        private static bool MenuCondition(MenuCallbackArgs args, bool here)
        {
            if (!here || !IsFollower()) return false;
            args.optionLeaveType = GameMenuOption.LeaveType.Ransom;
            if (!HasOfferings())
            {
                args.IsEnabled = false;
                args.Tooltip = new TextObject("{=dz_sacrifice_none}You have no captives to offer. Lords are not for the fire.");
            }
            return true;
        }

        // ---------- the altar: a party screen, prisoners to the left

        private static void Open()
        {
            PartyScreenHelper.OpenScreenWithCondition(
                (character, type, side, leftOwner) => !character.IsHero && type == PartyScreenLogic.TroopType.Prisoner,
                (leftMembers, leftPrisoners, rightMembers, rightPrisoners, leftLimit, rightLimit) => DoneCondition(leftPrisoners),
                (leftMembers, leftPrisoners, rightMembers, rightPrisoners, taken, released, isForced, leftParty, rightParty) => Done(leftPrisoners),
                () => { },
                PartyScreenLogic.TransferState.Transferable,
                PartyScreenLogic.TransferState.Transferable,
                new TextObject(AltarName),
                10000, false, false, PartyScreenHelper.PartyScreenMode.PrisonerManage,
                TroopRoster.CreateDummyTroopRoster(), TroopRoster.CreateDummyTroopRoster());
        }

        public static int Worth(TroopRoster roster) =>
            roster.GetTroopRoster().Where(e => !e.Character.IsHero).Sum(e => Blackshard.YieldFor(e.Character) * e.Number);

        private int WeekRoom()
        {
            int week = (int)(CampaignTime.Now.ToDays / 7);
            if (week != _week) { _week = week; _weekDevotion = 0; }
            return Math.Max(0, WeeklyDevotion - _weekDevotion);
        }

        private static int DaysFor(int worth) => worth >= LongestWorth ? LongestDays : worth >= LongerWorth ? LongerDays : worth >= BlessingWorth ? ShortDays : 0;

        /// <summary>What Hashut gives for what is on the altar, for the screen's bottom line (ForgePreviewLine); null
        /// on any other party screen.</summary>
        public static string Preview(PartyScreenLogic logic)
        {
            if (logic == null || logic.LeftPartyName?.ToString() != new TextObject(AltarName).ToString()) return null;
            var me = Instance;
            if (me == null) return null;
            int worth = Worth(logic.PrisonerRosters[(int)PartyScreenLogic.PartyRosterSide.Left]);
            if (worth <= 0) return "";
            return Outcome(worth, me.WeekRoom()).ToString();
        }

        private static TextObject Outcome(int worth, int room)
        {
            int devotion = Math.Min(room, worth / WorthPerDevotion), days = DaysFor(worth);
            var text = days > 0
                ? new TextObject("{=dz_sacrifice_outcome_blessing}Hashut grants {DEVOTION} devotion ({ROOM} more this week) and a blessing of {DAYS} days")
                : new TextObject("{=dz_sacrifice_outcome}Hashut grants {DEVOTION} devotion ({ROOM} more this week); offer {NEEDED} worth for a blessing");
            return text.SetTextVariable("DEVOTION", devotion).SetTextVariable("ROOM", room).SetTextVariable("DAYS", days).SetTextVariable("NEEDED", BlessingWorth);
        }

        private static Tuple<bool, TextObject> DoneCondition(TroopRoster offered)
        {
            int worth = Worth(offered);
            if (worth <= 0) return new Tuple<bool, TextObject>(true, new TextObject("{=dz_sacrifice_nothing}Nothing offered."));
            var me = Instance;
            return new Tuple<bool, TextObject>(true, Outcome(worth, me?.WeekRoom() ?? 0));
        }

        private static bool Done(TroopRoster offered)
        {
            var me = Instance;
            int worth = Worth(offered), count = offered.TotalRegulars;
            if (me == null || worth <= 0) return true;
            try
            {
                int devotion = Math.Min(me.WeekRoom(), worth / WorthPerDevotion);
                var religion = ReligionObject.All.FirstOrDefault(r => r.StringId == HashutId);
                if (devotion > 0 && religion != null)
                {
                    Hero.MainHero.AddReligiousInfluence(religion, devotion, true);
                    me._weekDevotion += devotion;
                }
                Hero.MainHero.AddSkillXp(TOR_Core.CharacterDevelopment.TORSkills.Faith, worth * XpPerWorth);
                InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=dz_sacrifice_done}The fires take {COUNT} captives. Hashut is fed: +{DEVOTION} devotion.")
                    .SetTextVariable("COUNT", count).SetTextVariable("DEVOTION", devotion).ToString(), Color.FromUint(0xFFE07030)));
                LedgerBehavior.Count(LedgerBehavior.AltarCaptives, count);
                ModLog.Info("sacrifice: " + count + " captives, worth " + worth + ", +" + devotion + " devotion");
                int days = DaysFor(worth);
                if (days > 0) me.OfferBlessing(days);
            }
            catch (Exception e)
            {
                ModLog.Error("sacrifice: " + e.Message);
            }
            return true; // what is on the altar leaves the party when the screen closes
        }

        private void OfferBlessing(int days)
        {
            var current = Active();
            var elements = new List<InquiryElement>
            {
                new InquiryElement(Blessing.Hunger, new TextObject("{=dz_blessing_hunger}Hashut's Hunger").ToString(), null, true,
                    new TextObject("{=dz_blessing_hunger_hint}The Forge pays a quarter more Blackshard for prisoners.").ToString()),
                new InquiryElement(Blessing.Bargain, new TextObject("{=dz_blessing_bargain}The Bull's Bargain").ToString(), null, true,
                    new TextObject("{=dz_blessing_bargain_hint}The Forge's Blackshard prices are a fifth lower.").ToString()),
                new InquiryElement(Blessing.Fire, new TextObject("{=dz_blessing_fire}Fire in the Veins").ToString(), null, true,
                    new TextObject("{=dz_blessing_fire_hint}Your Winds of Magic recharge faster.").ToString()),
            };
            var text = new TextObject("{=dz_blessing_pick}The flames roar up and Hashut answers. Choose his blessing; it lasts {DAYS} days.").SetTextVariable("DAYS", days);
            if (current != Blessing.None)
                text = new TextObject("{=dz_blessing_replace}{TEXT} It replaces the blessing you have now.").SetTextVariable("TEXT", text);
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(
                new TextObject("{=dz_blessing_title}The Bull God's Blessing").ToString(), text.ToString(), elements, false, 1, 1,
                new TextObject("{=dz_blessing_take}Accept it").ToString(), "", chosen =>
                {
                    _blessing = (int)(Blessing)chosen[0].Identifier;
                    _blessingUntil = CampaignTime.DaysFromNow(days);
                    ModLog.Info("sacrifice: blessing " + (Blessing)_blessing + " for " + days + " days");
                }, null), true);
        }
    }
}
