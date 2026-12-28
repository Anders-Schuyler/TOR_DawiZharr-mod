// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Core.ImageIdentifiers;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    public enum EdictKind { SlaveLevy = 0, IronTithe = 1, MineQuota = 2, BurnGreenskins = 3, TakeFortress = 4, GunsToFront = 5 }

    /// <summary>
    /// Edicts of the Tower (backlog 2026-12-14; Anders: "edicts first, numbers need to be refined", then "build it").
    /// Zharr-Naggrund sends the player's clan, while a Dawi-Zharr vassal of clan tier 2 or more, one demand every
    /// 42 days, with 30 days to meet it (a conquest 60), as a journal quest (DzEdictQuest). Sizes grow with clan tier
    /// (T): a Slave Levy of 20 + 10T prisoners handed to a Forge, an Iron Tithe of 100 + 50T Blackshard, a Mine Quota
    /// of 10T slaves, 3 + T/2 greenskin parties beaten, the nearest enemy fortress taken, or (T3 and up, a gun owned)
    /// two or three battles won with one of our guns on the field. Met: 30 + 10T influence, +5 relation with the
    /// ruler and a mark of favour; three marks in a row bring the Tower's Gift (a gun, 300 Blackshard or two K'daai).
    /// Every Edict met also counts, for good, towards Standing ranks 4 and 5 (SlaveRevoltBehavior.EdictMet).
    /// Failed: -(20 + 5T) influence, -5 relation; two failures in a row bring an Overseer, who takes 20% of the
    /// Blackshard (at most 500) and puts the Forge's Blackshard prices up by 25% for 42 days. Once a year an Edict
    /// can be swapped at the Forge for 50 influence; one that can no longer be met is swapped free.
    /// Rule (Anders 2026-12-14): no Edict asks for or rewards a lord's death; TOR does not replace dead lords.
    /// </summary>
    public class EdictsBehavior : CampaignBehaviorBase
    {
        public const int FirstDelay = 14;
        public static int DaysBetween => DzSettings.EdictDaysBetween;
        public static int DaysToMeet => DzSettings.EdictDaysToMeet;
        public static int DaysToConquer => DzSettings.EdictDaysToConquer;
        public const int MarksForGift = 3, GiftKdaai = 2;
        public static int GiftShards => DzSettings.TowerGiftBlackshard;
        public const float OverseerTake = 0.2f;
        public const int OverseerMaxTake = 500, OverseerDays = 42, PetitionInfluence = 50, PetitionDays = 84;
        public const float OverseerMarkup = 1.25f;
        public const int MinTier = 2;
        private const string KdaaiId = "tor_cd_kdaai_fireborn";
        internal const string HashutId = "cult_of_hashut";

        private CampaignTime _nextAt = CampaignTime.Zero;
        private int _marks, _failures, _lastKind = -1;
        private CampaignTime _petitionAt = CampaignTime.Zero;
        private CampaignTime _overseerUntil = CampaignTime.Zero;
        private int _reissue = -1; // a voided Edict's kind: a new one at the next daily tick

        private static EdictsBehavior Instance => Campaign.Current?.GetCampaignBehavior<EdictsBehavior>();

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);
            CampaignEvents.OnQuestCompletedEvent.AddNonSerializedListener(this, OnQuestCompleted);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, starter => AddDialogs(starter));
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzEdictNext", ref _nextAt);
            dataStore.SyncData("_dzEdictMarks", ref _marks);
            dataStore.SyncData("_dzEdictFailures", ref _failures);
            dataStore.SyncData("_dzEdictLast", ref _lastKind);
            dataStore.SyncData("_dzEdictPetition", ref _petitionAt);
            dataStore.SyncData("_dzEdictOverseer", ref _overseerUntil);
            dataStore.SyncData("_dzEdictReissue", ref _reissue);
        }

        // ---------- who, and the 42-day rhythm

        /// <summary>The player's clan serves the Tower: a vassal (not a mercenary) of the Dawi-Zharr, tier 2 or more.</summary>
        public static bool Vassal()
        {
            var clan = Clan.PlayerClan;
            return clan != null && clan.Kingdom?.StringId == Beachhead.KingdomId && !clan.IsUnderMercenaryService
                && clan.Tier >= MinTier && Hero.MainHero != null && Hero.MainHero.IsAlive;
        }

        /// <summary>A new Edict can be sent: a vassal, and not in a cell.</summary>
        public static bool Eligible() => Vassal() && !Hero.MainHero.IsPrisoner;

        public static DzEdictQuest Active() =>
            Campaign.Current?.QuestManager?.Quests.OfType<DzEdictQuest>().FirstOrDefault(q => q.IsOngoing);

        /// <summary>Forge prices in Blackshard: a quarter more while an Overseer sits at the Forge (two failed Edicts
        /// running), a fifth less under Hashut's Bull's Bargain (Sacrifice.cs).</summary>
        public static int Markup(int price)
        {
            var me = Instance;
            if (me == null || price <= 0) return price;
            float factor = (me._overseerUntil.IsFuture ? OverseerMarkup : 1f) * SacrificeBehavior.PriceFactor(); // and the Bull's Bargain
            return factor == 1f ? price : Math.Max(1, (int)Math.Ceiling(price * factor));
        }

        private void Daily()
        {
            try
            {
                if (!Eligible() || Active() != null) return;
                if (_reissue >= 0) { int not = _reissue; _reissue = -1; Issue(not, _nextAt); return; }
                if (_nextAt == CampaignTime.Zero) { _nextAt = CampaignTime.DaysFromNow(FirstDelay); return; } // a new vassal's grace
                if (_nextAt.IsFuture) return;
                Issue(-1, CampaignTime.DaysFromNow(DaysBetween));
            }
            catch (Exception e)
            {
                ModLog.Error("edicts: daily: " + e.Message);
            }
        }

        /// <summary>Issue an Edict now; <paramref name="not"/> is a kind not to pick (the one being swapped).</summary>
        private bool Issue(int not, CampaignTime next)
        {
            var giver = Giver();
            if (giver == null) { ModLog.Info("edicts: no Dawi Zharr lord to speak for the Tower; none issued"); _nextAt = CampaignTime.DaysFromNow(7); return false; }
            int tier = Math.Max(MinTier, Clan.PlayerClan.Tier);
            var kinds = Enum.GetValues(typeof(EdictKind)).Cast<EdictKind>()
                .Where(k => (int)k != _lastKind && (int)k != not && CanBeMet(k, tier)).ToList();
            if (kinds.Count == 0) kinds = new List<EdictKind> { EdictKind.IronTithe };
            var kind = kinds[MBRandom.RandomInt(kinds.Count)];
            Settlement target = kind == EdictKind.TakeFortress ? FortressTarget() : null;
            int needed = Needed(kind, tier);
            var days = kind == EdictKind.TakeFortress ? DaysToConquer : DaysToMeet;
            var quest = new DzEdictQuest("dz_edict_" + (int)CampaignTime.Now.ToHours, giver, kind, needed, tier, target, days);
            quest.StartQuest();
            _lastKind = (int)kind;
            _nextAt = next;
            InformationManager.ShowInquiry(new InquiryData(
                new TextObject("{=dz_edict_arrives_title}An Edict of the Tower").ToString(),
                new TextObject("{=dz_edict_arrives}A rider in the Tower's black brings a sealed tablet from Zharr-Naggrund, spoken through {GIVER}:{newline}{newline}{DEMAND}{newline}{newline}You have {DAYS} days. The Tower rewards obedience and remembers failure.")
                    .SetTextVariable("GIVER", giver.Name).SetTextVariable("DEMAND", quest.Demand()).SetTextVariable("DAYS", days).ToString(),
                true, false, new TextObject("{=dz_edict_arrives_ok}It will be done").ToString(), "", null, null), true);
            ModLog.Info("edicts: issued " + kind + " (" + needed + ", tier " + tier + (target != null ? ", " + target.StringId : "") + "), next in " + (int)(next - CampaignTime.Now).ToDays + " days");
            return true;
        }

        private static Hero Giver()
        {
            var kingdom = Clan.PlayerClan?.Kingdom;
            if (kingdom == null) return null;
            if (kingdom.Leader != null && kingdom.Leader != Hero.MainHero && kingdom.Leader.IsAlive) return kingdom.Leader;
            return kingdom.Clans.Where(c => c != Clan.PlayerClan && c.Leader != null && c.Leader.IsAlive && !c.IsUnderMercenaryService)
                .Select(c => c.Leader).FirstOrDefault();
        }

        public static int Needed(EdictKind kind, int tier) => kind switch
        {
            EdictKind.SlaveLevy => 20 + 10 * tier,
            EdictKind.IronTithe => 100 + 50 * tier,
            EdictKind.MineQuota => 10 * tier,
            EdictKind.BurnGreenskins => 3 + tier / 2,
            EdictKind.TakeFortress => 1,
            EdictKind.GunsToFront => tier >= 6 ? 3 : 2,
            _ => 1,
        };

        private static bool CanBeMet(EdictKind kind, int tier)
        {
            switch (kind)
            {
                case EdictKind.TakeFortress: return FortressTarget() != null;
                case EdictKind.GunsToFront: return tier >= 3 && OwnsGun();
                case EdictKind.BurnGreenskins: return GreenskinsNear();
                default: return true;
            }
        }

        private static IEnumerable<Settlement> OurFortresses() =>
            Settlement.All.Where(s => s.IsFortification && s.MapFaction?.StringId == Beachhead.KingdomId);

        /// <summary>The nearest town or castle of a kingdom at war with the Dawi-Zharr, measured from our fortresses.</summary>
        public static Settlement FortressTarget()
        {
            var ours = OurFortresses().ToList();
            var realm = Clan.PlayerClan?.Kingdom;
            if (ours.Count == 0 || realm == null) return null;
            return Settlement.All.Where(s => s.IsFortification && s.MapFaction != null && s.MapFaction.IsKingdomFaction
                    && s.MapFaction != realm && realm.IsAtWarWith(s.MapFaction))
                .OrderBy(s => ours.Min(o => o.Position.Distance(s.Position))).FirstOrDefault();
        }

        private const float GreenskinRange = 100f;

        private static bool GreenskinsNear()
        {
            var ours = OurFortresses().Select(s => s.Position).ToList();
            if (ours.Count == 0) return false;
            var realm = TributariesBehavior.Realm(); // greenskins at peace (tributaries) cannot be fought: they do not count
            return MobileParty.All.Any(p => p.IsActive && !p.IsMainParty && IsGreenskinParty(p.Party)
                && (realm == null || p.MapFaction == null || FactionManager.IsAtWarAgainstFaction(p.MapFaction, realm))
                && ours.Any(o => o.Distance(p.Position) < GreenskinRange));
        }

        /// <summary>A party not of the Dawi-Zharr realm whose troops are mostly orcs and goblins (our hobgoblins
        /// share a race with TOR's, so the realm is left out).</summary>
        public static bool IsGreenskinParty(PartyBase party)
        {
            if (party == null || party.MapFaction?.StringId == Beachhead.KingdomId) return false;
            var roster = party.MemberRoster;
            if (roster == null || roster.TotalManCount == 0) return false;
            int green = roster.GetTroopRoster().Where(e => TOR_DawiZharr.Careers.Greenskins.Is(e.Character)).Sum(e => e.Number);
            return green * 2 > roster.TotalManCount;
        }

        private static bool OwnsGun() =>
            MobileParty.MainParty?.ItemRoster.Any(e => e.EquipmentElement.Item != null && e.Amount > 0
                && e.EquipmentElement.Item.StringId.StartsWith("tor_cd_artillery_")) == true;

        // ---------- met or failed

        private void OnQuestCompleted(QuestBase quest, QuestBase.QuestCompleteDetails detail)
        {
            if (quest is not DzEdictQuest edict) return;
            try
            {
                if (edict.Swapped) return; // petition or void: handled where it was swapped
                if (detail == QuestBase.QuestCompleteDetails.Success) Rewarded(edict);
                else if (detail == QuestBase.QuestCompleteDetails.Cancel) ModLog.Info("edicts: " + edict.Kind + " called off without blame");
                else Failed(edict);
            }
            catch (Exception e)
            {
                ModLog.Error("edicts: completion: " + e.Message);
            }
        }

        private void Rewarded(DzEdictQuest edict)
        {
            int tier = edict.Tier;
            int influence = 30 + 10 * tier;
            if (edict.HalfReward) influence /= 2;
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, influence);
            if (edict.QuestGiver != null && edict.QuestGiver.IsAlive) ChangeRelationAction.ApplyPlayerRelation(edict.QuestGiver, 5);
            _failures = 0;
            _marks++;
            var text = new TextObject("{=dz_edict_met}The Tower is satisfied. +{INFLUENCE} influence. Marks of the Tower's favour: {MARKS} of {NEEDED}.")
                .SetTextVariable("INFLUENCE", influence).SetTextVariable("MARKS", Math.Min(_marks, MarksForGift)).SetTextVariable("NEEDED", MarksForGift);
            InformationManager.DisplayMessage(new InformationMessage(text.ToString(), Color.FromUint(0xFFE0B040)));
            ModLog.Info("edicts: " + edict.Kind + " met, +" + influence + " influence, marks " + _marks);
            SlaveRevoltBehavior.EdictMet(); // a rank's window first, the Gift's after it
            if (_marks >= MarksForGift) { _marks = 0; OfferGift(); }
        }

        private void Failed(DzEdictQuest edict)
        {
            int loss = 20 + 5 * edict.Tier;
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, -loss);
            if (edict.QuestGiver != null && edict.QuestGiver.IsAlive) ChangeRelationAction.ApplyPlayerRelation(edict.QuestGiver, -5);
            _marks = 0;
            _failures++;
            InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=dz_edict_failed}The Tower has noted your failure. -{INFLUENCE} influence.")
                .SetTextVariable("INFLUENCE", loss).ToString(), Color.FromUint(0xFFD05030)));
            ModLog.Info("edicts: " + edict.Kind + " failed, -" + loss + " influence, failures " + _failures);
            if (_failures < 2) return;
            _failures = 0;
            int balance = Blackshard.Balance(Hero.MainHero);
            int take = Math.Min(OverseerMaxTake, (int)(balance * OverseerTake));
            if (take > 0) Blackshard.Add(Hero.MainHero, -take, LedgerBehavior.ToTower);
            _overseerUntil = CampaignTime.DaysFromNow(OverseerDays);
            InformationManager.ShowInquiry(new InquiryData(
                new TextObject("{=dz_edict_overseer_title}An Overseer of the Tower").ToString(),
                new TextObject("{=dz_edict_overseer}Twice now you have failed the Tower. An Overseer arrives with a ledger and a squad of Infernal Guard, and takes the Tower's due: {SHARDS} Blackshard. For the next {DAYS} days the Forges charge you a quarter more in Blackshard, so that all may see what disobedience costs.")
                    .SetTextVariable("SHARDS", take).SetTextVariable("DAYS", OverseerDays).ToString(),
                true, false, new TextObject("{=dz_edict_overseer_ok}Bow your head").ToString(), "", null, null), true);
            ModLog.Info("edicts: Overseer took " + take + " Blackshard, Forge prices +25% for " + OverseerDays + " days");
        }

        // ---------- the Tower's Gift

        private void OfferGift()
        {
            var elements = new List<InquiryElement>();
            int rank = SlaveRevoltBehavior.Rank();
            // the gun of the player's Standing: tier 1, 2, or 3 from rank 3 up (Anders 2026-12-23)
            var gun = MBObjectManager.Instance.GetObject<ItemObject>(OurGuns.All[rank >= 3 ? 2 : rank == 2 ? 1 : 0].ItemId);
            if (gun != null) elements.Add(new InquiryElement("gun", gun.Name.ToString(), new ItemImageIdentifier(gun, "")));
            elements.Add(new InquiryElement("shards", new TextObject("{=dz_edict_gift_shards}{SHARDS} Blackshard").SetTextVariable("SHARDS", GiftShards).ToString(), null));
            var kdaai = MBObjectManager.Instance.GetObject<CharacterObject>(KdaaiId);
            bool fanatic = IsHashutFanatic();
            if (kdaai != null)
                elements.Add(new InquiryElement("kdaai", new TextObject("{=dz_edict_gift_kdaai}{COUNT} K'daai Fireborn").SetTextVariable("COUNT", GiftKdaai).ToString(),
                    null, fanatic, fanatic ? "" : new TextObject("{=dz_kdaai_fanatics}Hashut binds his K'daai only to his Fanatics.").ToString()));
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(
                new TextObject("{=dz_edict_gift_title}The Tower's Gift").ToString(),
                new TextObject("{=dz_edict_gift}Three Edicts met without fail. The Tower rewards those who serve it well. Choose your gift.").ToString(),
                elements, false, 1, 1, new TextObject("{=dz_edict_gift_take}Take it").ToString(), "", chosen => GiveGift((string)chosen[0].Identifier, gun, kdaai), null), true);
        }

        private static void GiveGift(string what, ItemObject gun, CharacterObject kdaai)
        {
            try
            {
                switch (what)
                {
                    case "gun": MobileParty.MainParty.ItemRoster.AddToCounts(gun, 1); break;
                    case "kdaai": MobileParty.MainParty.MemberRoster.AddToCounts(kdaai, GiftKdaai); break;
                    default: Blackshard.Add(Hero.MainHero, GiftShards, LedgerBehavior.FromGift); break;
                }
                ModLog.Info("edicts: the Tower's Gift: " + what);
            }
            catch (Exception e)
            {
                ModLog.Error("edicts: gift: " + e.Message);
            }
        }

        internal static bool IsHashutFanatic()
        {
            try
            {
                var religion = Hero.MainHero?.GetDominantReligion();
                return religion != null && religion.StringId == HashutId
                    && (int)Hero.MainHero.GetDevotionLevelForReligion(religion) >= (int)TOR_Core.CampaignMechanics.Religion.DevotionLevel.Fanatic;
            }
            catch { return false; }
        }

        // ---------- swaps: the petition, and an Edict that can no longer be met

        /// <summary>The quest found its demand can no longer be met (a war ended, the fortress fell to another): a new
        /// Edict at once, without blame, and the rhythm kept.</summary>
        internal static void Voided(DzEdictQuest edict)
        {
            var me = Instance;
            if (me == null) return;
            ModLog.Info("edicts: " + edict.Kind + " can no longer be met; a new one follows tomorrow");
            me._reissue = (int)edict.Kind; // not now: this runs inside a campaign event
        }

        private bool CanPetition(out TextObject why)
        {
            why = null;
            if (_petitionAt != CampaignTime.Zero && CampaignTime.Now < _petitionAt + CampaignTime.Days(PetitionDays))
                why = new TextObject("{=dz_edict_petition_year}The Tower hears one petition a year from each vassal.");
            else if (Clan.PlayerClan.Influence < PetitionInfluence)
                why = new TextObject("{=dz_edict_petition_poor}A petition costs {COST} influence.").SetTextVariable("COST", PetitionInfluence);
            return why == null;
        }

        private void Petition()
        {
            var edict = Active();
            if (edict == null || !CanPetition(out _)) return;
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, -PetitionInfluence);
            _petitionAt = CampaignTime.Now;
            edict.Swap(new TextObject("{=dz_edict_log_petition}You petitioned the Tower, and it sent another demand in place of this one."));
            Issue((int)edict.Kind, _nextAt);
        }

        // ---------- at the Forge: the tithe, the petition, and what the Tower wants

        private void AddDialogs(CampaignGameStarter starter)
        {
            const int priority = 300;
            starter.AddPlayerLine("dz_edict_ask", TaskmasterBehavior.TowerChoices, "dz_edict_status",
                "{=dz_edict_ask}What does the Tower demand of me?", () => Eligible() && TaskmasterBehavior.IsTaskmasterTalkingNow(),
                null, priority - 2, null, null);
            starter.AddDialogLine("dz_edict_status", "dz_edict_status", TaskmasterBehavior.HubReturn,
                "{=dz_edict_status}{DZ_EDICT_STATUS}", SetStatusText, null, priority, null);

            starter.AddPlayerLine("dz_edict_tithe", TaskmasterBehavior.TowerChoices, "dz_edict_tithe_paid",
                "{=dz_edict_tithe}Here is the Tower's tithe: {DZ_EDICT_TITHE} Blackshard.",
                () => { var e = Active(); if (e == null || e.Kind != EdictKind.IronTithe || !TaskmasterBehavior.IsTaskmasterTalkingNow()) return false; MBTextManager.SetTextVariable("DZ_EDICT_TITHE", e.Needed); return true; },
                PayTithe, priority + 1, (out TextObject why) => { why = null; var e = Active(); if (e != null && Blackshard.Balance(Hero.MainHero) < e.Needed) why = new TextObject("{=dz_taskmaster_poor}You do not have enough Blackshard."); return why == null; }, null);
            starter.AddDialogLine("dz_edict_tithe_paid", "dz_edict_tithe_paid", TaskmasterBehavior.HubReturn,
                "{=dz_edict_tithe_paid}He weighs the shards, counts them twice and writes your name in a different ledger. \"The Tower's due. It will be sent up the road with the next convoy.\"",
                null, null, priority, null);

            starter.AddPlayerLine("dz_edict_petition", TaskmasterBehavior.TowerChoices, "dz_edict_petitioned",
                "{=dz_edict_petition}I would petition the Tower for another task ({COST} influence).",
                () => { if (Active() == null || !TaskmasterBehavior.IsTaskmasterTalkingNow()) return false; MBTextManager.SetTextVariable("COST", PetitionInfluence); return true; },
                Petition, priority - 3, CanPetition, null);
            starter.AddDialogLine("dz_edict_petitioned", "dz_edict_petitioned", TaskmasterBehavior.HubReturn,
                "{=dz_edict_petitioned}\"Petitions.\" He spits into the brazier. \"Very well. The Tower is not unreasonable, once. Your new task is in your journal. Do not ask again this year.\"",
                null, null, priority, null);
        }

        private bool SetStatusText()
        {
            MBTextManager.SetTextVariable("DZ_EDICT_STATUS", Status());
            return true;
        }

        /// <summary>What the Tower wants now, as the Taskmaster says it (also on Hashut's Ledger).</summary>
        public static string StatusText() => Instance?.Status()?.ToString() ?? "";

        private TextObject Status()
        {
            var edict = Active();
            TextObject text;
            if (edict != null)
                text = new TextObject("{=dz_edict_status_active}{DEMAND} So far: {DONE} of {NEEDED}, with {DAYS} days left. Marks of favour: {MARKS} of {GIFT}; three in a row bring the Tower's Gift.")
                    .SetTextVariable("DEMAND", edict.Demand()).SetTextVariable("DONE", Math.Min(edict.Done, edict.Needed)).SetTextVariable("NEEDED", edict.Needed)
                    .SetTextVariable("DAYS", Math.Max(0, (int)Math.Ceiling((edict.QuestDueTime - CampaignTime.Now).ToDays)));
            else
                text = new TextObject("{=dz_edict_status_none}Nothing, for now. The next Edict comes in about {DAYS} days. Marks of favour: {MARKS} of {GIFT}; three in a row bring the Tower's Gift.")
                    .SetTextVariable("DAYS", _nextAt == CampaignTime.Zero ? FirstDelay : Math.Max(1, (int)Math.Ceiling((_nextAt - CampaignTime.Now).ToDays)));
            text.SetTextVariable("MARKS", _marks).SetTextVariable("GIFT", MarksForGift);
            if (_overseerUntil.IsFuture)
                text = new TextObject("{=dz_edict_status_overseer}{TEXT} And the Tower's Overseer still watches you: the Forge's Blackshard prices stay a quarter higher for {DAYS} more days.")
                    .SetTextVariable("TEXT", text).SetTextVariable("DAYS", Math.Max(1, (int)Math.Ceiling((_overseerUntil - CampaignTime.Now).ToDays)));
            return text;
        }

        private static void PayTithe()
        {
            var edict = Active();
            if (edict == null || edict.Kind != EdictKind.IronTithe || Blackshard.Balance(Hero.MainHero) < edict.Needed) return;
            Blackshard.Add(Hero.MainHero, -edict.Needed, LedgerBehavior.ToTower);
            edict.Progress(edict.Needed);
        }

        // ---------- progress from elsewhere

        /// <summary>Prisoners handed to a Forge, and slaves from the player's ranks handed back there for the mines (both TaskmasterBehavior.TradeDone).</summary>
        internal static void Count(EdictKind kind, int amount)
        {
            try
            {
                var edict = Active();
                if (edict != null && edict.Kind == kind && amount > 0) edict.Progress(amount);
            }
            catch (Exception e)
            {
                ModLog.Error("edicts: count: " + e.Message);
            }
        }

        /// <summary>The player's battle in which one of our guns stood on the player's side
        /// (PlacedGunsMissionLogic), read when that battle's map event ends (Guns to the Front).</summary>
        internal static MapEvent GunMapEvent;

        internal static void GunOnPlayerSide()
        {
            if (Campaign.Current != null) GunMapEvent = MapEvent.PlayerMapEvent;
        }
    }

    /// <summary>One Edict of the Tower in the player's journal (EdictsBehavior). Progress comes from the Forge, the
    /// mines and battles; the fortress Edict watches who takes its target.</summary>
    public class DzEdictQuest : QuestBase
    {
        [SaveableField(1)] private int _kind;
        [SaveableField(2)] private int _needed;
        [SaveableField(3)] private int _done;
        [SaveableField(4)] private int _tier;
        [SaveableField(5)] private Settlement _target;
        [SaveableField(6)] private JournalLog _log;
        [SaveableField(7)] private bool _half;
        [SaveableField(8)] private bool _swapped;

        public DzEdictQuest(string questId, Hero giver, EdictKind kind, int needed, int tier, Settlement target, int days)
            : base(questId, giver, CampaignTime.DaysFromNow(days), 0)
        {
            _kind = (int)kind;
            _needed = needed;
            _tier = tier;
            _target = target;
        }

        public EdictKind Kind => (EdictKind)_kind;
        public int Needed => _needed;
        public int Done => _done;
        public int Tier => _tier;
        public bool HalfReward => _half;
        public bool Swapped => _swapped;

        public override TextObject Title => Kind switch
        {
            EdictKind.SlaveLevy => new TextObject("{=dz_edict_title_levy}Edict of the Tower: the Slave Levy"),
            EdictKind.IronTithe => new TextObject("{=dz_edict_title_tithe}Edict of the Tower: the Iron Tithe"),
            EdictKind.MineQuota => new TextObject("{=dz_edict_title_mines}Edict of the Tower: the Mine Quota"),
            EdictKind.BurnGreenskins => new TextObject("{=dz_edict_title_greenskins}Edict of the Tower: Burn the Greenskins"),
            EdictKind.TakeFortress => new TextObject("{=dz_edict_title_fortress}Edict of the Tower: Take {TARGET}").SetTextVariable("TARGET", _target?.Name ?? new TextObject("")),
            _ => new TextObject("{=dz_edict_title_guns}Edict of the Tower: Guns to the Front"),
        };

        public override bool IsRemainingTimeHidden => false;

        /// <summary>Not empty: the game calls off every quest without an issue or a special type when a save is loaded, or an heir takes over
        /// (QuestManager.OnGameLoaded). TOR's quests do the same.</summary>
        public override string SpecialQuestType => nameof(DzEdictQuest);

        public TextObject Demand() => (Kind switch
        {
            EdictKind.SlaveLevy => new TextObject("{=dz_edict_demand_levy}The furnaces of Zharr-Naggrund are hungry. Hand {COUNT} prisoners to the Taskmaster of any Dawi Zharr Forge."),
            EdictKind.IronTithe => new TextObject("{=dz_edict_demand_tithe}The Tower's war chest wants metal. Pay {COUNT} Blackshard to the Taskmaster of any Dawi Zharr Forge."),
            EdictKind.MineQuota => new TextObject("{=dz_edict_demand_mines2}The mines of the beachhead fall short of their quota. Hand {COUNT} slaves from your ranks back to a Forge."),
            EdictKind.BurnGreenskins => new TextObject("{=dz_edict_demand_greenskins}Greenskin vermin prowl too near our holdings. Destroy {COUNT} of their warbands."),
            EdictKind.TakeFortress => new TextObject("{=dz_edict_demand_fortress}{TARGET} stands in the Tower's way. Take it for the Dawi Zharr."),
            _ => new TextObject("{=dz_edict_demand_guns}The Tower would see its engines prove their worth. Win {COUNT} battles with one of our war machines on the field."),
        }).SetTextVariable("COUNT", _needed).SetTextVariable("TARGET", _target?.Name ?? new TextObject(""));

        protected override void SetDialogs() { }

        protected override void InitializeQuestOnGameLoad() { }

        protected override void OnTimedOut()
        {
            AddLog(new TextObject("{=dz_edict_log_timeout}The days are spent and the Edict unmet. The Tower will remember."));
        }

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this, (settlement, open, newOwner, oldOwner, capturer, detail) => OnOwnerChanged(settlement, capturer ?? newOwner));
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDaily);
        }

        protected override void OnStartQuest()
        {
            try
            {
                _log = AddDiscreteLog(Demand(), Kind switch
                {
                    EdictKind.SlaveLevy => new TextObject("{=dz_edict_task_levy}Prisoners handed to a Forge"),
                    EdictKind.IronTithe => new TextObject("{=dz_edict_task_tithe}Blackshard paid"),
                    EdictKind.MineQuota => new TextObject("{=dz_edict_task_mines2}Slaves handed back to a Forge"),
                    EdictKind.BurnGreenskins => new TextObject("{=dz_edict_task_greenskins}Greenskin warbands destroyed"),
                    EdictKind.TakeFortress => new TextObject("{=dz_edict_task_fortress}{TARGET} taken").SetTextVariable("TARGET", _target?.Name ?? new TextObject("")),
                    _ => new TextObject("{=dz_edict_task_guns}Battles won with a war machine"),
                }, 0, _needed);
            }
            catch (Exception e)
            {
                ModLog.Error("edicts: start quest: " + e.Message);
            }
        }

        public void Progress(int amount)
        {
            if (!IsOngoing || amount <= 0) return;
            _done += amount;
            _log?.UpdateCurrentProgress(Math.Min(_done, _needed));
            if (_done < _needed) return;
            AddLog(new TextObject("{=dz_edict_log_met}The Edict is met. The Tower has its due."));
            CompleteQuestWithSuccess();
        }

        /// <summary>Ended without blame for a replacement (EdictsBehavior.Petition and Voided).</summary>
        public void Swap(TextObject why)
        {
            _swapped = true;
            CompleteQuestWithCancel(why);
        }

        private void OnMapEventEnded(MapEvent mapEvent)
        {
            try
            {
                if (mapEvent == null || !mapEvent.IsPlayerMapEvent) return;
                bool gun = EdictsBehavior.GunMapEvent == mapEvent;
                if (gun) EdictsBehavior.GunMapEvent = null;
                if (!IsOngoing || !mapEvent.HasWinner || mapEvent.WinningSide != mapEvent.PlayerSide) return;
                if (Kind == EdictKind.GunsToFront && gun) Progress(1);
                else if (Kind == EdictKind.BurnGreenskins)
                {
                    int beaten = mapEvent.PartiesOnSide(mapEvent.DefeatedSide).Count(p => IsGreenskinBand(p));
                    if (beaten > 0) Progress(beaten);
                }
            }
            catch (Exception e)
            {
                ModLog.Error("edicts: battle: " + e.Message);
            }
        }

        /// <summary>A defeated party counted from the troops it brought to the battle (its roster may be empty now).</summary>
        private static bool IsGreenskinBand(MapEventParty side)
        {
            var party = side?.Party;
            if (party == null || party.MapFaction?.StringId == Beachhead.KingdomId) return false;
            int all = 0, green = 0;
            foreach (var troop in side.Troops)
            {
                all++;
                if (TOR_DawiZharr.Careers.Greenskins.Is(troop.Troop)) green++;
            }
            return all > 0 && green * 2 > all;
        }

        // taker: who took it, not the new owner, which after a siege is the ruler until he gives it away
        private void OnOwnerChanged(Settlement settlement, Hero taker)
        {
            if (!IsOngoing || Kind != EdictKind.TakeFortress || settlement == null || settlement != _target) return;
            if (settlement.MapFaction?.StringId == Beachhead.KingdomId)
            {
                _half = taker?.Clan != Clan.PlayerClan;
                AddLog(_half
                    ? new TextObject("{=dz_edict_log_fortress_other}{TARGET} has fallen to another clan of the Dawi Zharr. The Tower counts it, though not as your deed.").SetTextVariable("TARGET", settlement.Name)
                    : new TextObject("{=dz_edict_log_fortress}{TARGET} is yours, in the Tower's name.").SetTextVariable("TARGET", settlement.Name));
                Progress(1);
            }
            else Void();
        }

        private void OnDaily()
        {
            try
            {
                if (!IsOngoing) return;
                if (!EdictsBehavior.Vassal())
                {
                    AddLog(new TextObject("{=dz_edict_log_left}You no longer serve the Tower as its vassal. The Edict lapses."));
                    CompleteQuestWithCancel();
                    return;
                }
                if (Kind == EdictKind.TakeFortress && (_target == null || _target.MapFaction == null || Clan.PlayerClan.Kingdom == null
                    || !Clan.PlayerClan.Kingdom.IsAtWarWith(_target.MapFaction)))
                    Void();
            }
            catch (Exception e)
            {
                ModLog.Error("edicts: quest daily: " + e.Message);
            }
        }

        /// <summary>The demand can no longer be met: swapped free for another.</summary>
        private void Void()
        {
            if (!IsOngoing) return;
            Swap(new TextObject("{=dz_edict_log_void}The Tower's demand can no longer be met; a new Edict replaces it."));
            EdictsBehavior.Voided(this);
        }
    }
}
