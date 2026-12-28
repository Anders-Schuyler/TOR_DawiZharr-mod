// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;
using TOR_Core.Extensions;
using TOR_Core.Quests;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The slave revolt (docs/UNLOCKS.md; Anders's idea, his answers 2026-12-05): three hunts for runaway greenskin
    /// slaves, given out by the Forge's Taskmaster, each won raising the player's Standing with the Tower of Zharr
    /// (rank 1 Overseer, 2 Taskmaster, 3 Hellforge Castellan), which gates the war machines (TaskmasterBehavior).
    /// Two ranks above them are earned with Edicts of the Tower (Anders 2026-12-24: "add the 2 new ranks"; names and numbers are
    /// Claude's proposals): 4 Despot of Zharr with 3 Edicts met in all, 5 Hand of the Tower with 6 (EdictMet).
    /// Built like TOR's EngineerQuest and MasterEngineerTownBehavior (9df5442): the quest giver is a special hero met
    /// in a scene, the target is a QuestPartyComponent party led by a special hero of a bandit clan, ignored by every
    /// other party and with no aggression of its own, so the revolt is the player's alone and neutral to everyone else
    /// (Anders 2026-12-05). The player only: no AI hero takes it.
    /// A part opens when the last one is won and the player's clan has reached its tier (1, 2, 3). About 30 days per
    /// part; if the band gets away the Taskmaster finds the trail again after about 14 days, the band 20% larger per
    /// escape. While a band roams, the Dawi-Zharr villages near it lose a little hearth each day.
    /// The parts differ (2026-12-06): part 1 roams round its village; part 2 holds the road where it ambushed a
    /// Hell-Forge convoy, carries the convoy's guns and armour as loot, and while it lives no convoy reaches the
    /// beachhead (HellForgeConvoyBehavior asks RoadCut); part 3 is dug in at a camp by the Swill Pens that Red Eye
    /// stragglers keep joining. All three stay neutral to everyone but the player.
    /// </summary>
    public class SlaveRevoltBehavior : CampaignBehaviorBase
    {
        public const int MaxRank = 5;
        private const int Parts = 3;                    // of the revolt, each worth a rank; Edicts for the ranks above
        private const int EdictsPerRank = 3;
        private const int RetryDays = 14;
        private const float GrowthPerEscape = 0.2f;
        private const int FurnaceShards = 40;           // part 1, captives to the furnace
        private const float PensProsperity = 100f;      // part 1, captives back to the pens: The Thousand Chains
        private const int PensRelation = 5;             // and Ghorvak Smeltjaw, who runs its forges
        private const string PensTown = "town_RE2";
        private const string GhorvakId = "tor_cd_lord_ghorvak";
        private const int ShardsPerGun = 15;            // part 2, the convoy's guns given back to the Forge
        private const int Priority = 310;

        private int _rank;
        private int _edictsMet;    // in all, also those before rank 3; not the marks of favour (Edicts.cs), which start again
        private string _riseText;  // the Edicts' ranks given at a hand-in, for the line after it
        private int _escapes;
        private CampaignTime _retryAt = CampaignTime.Zero;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, starter => AddDialogs(starter));
            CampaignEvents.OnQuestCompletedEvent.AddNonSerializedListener(this, OnQuestCompleted);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, RemoveOrphans);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, SweepOrphans);
            Orphans.Clear(); // a new or loaded campaign: bands left from the last one are not this one's (review 2026-12-12)
        }

        // ---------- bands left behind (systems review 2026-12-10): a quest that ended while its band was in a battle
        // could not remove it, and the band roamed on with no quest. Such bands wait here until the battle is over.

        private static readonly List<(MobileParty Party, Hero Leader)> Orphans = new();

        public static void RemoveLater(MobileParty party, Hero leader)
        {
            if (party != null || leader != null) Orphans.Add((party, leader));
        }

        private static bool Remove(MobileParty party, Hero leader)
        {
            if (party != null && party.IsActive && party.MapEvent != null) return false;
            if (leader != null && leader.IsAlive) KillCharacterAction.ApplyByRemove(leader);
            if (party != null && party.IsActive) DestroyPartyAction.Apply(null, party);
            return true;
        }

        private void RemoveOrphans()
        {
            try
            {
                for (int i = Orphans.Count - 1; i >= 0; i--)
                    if (Remove(Orphans[i].Party, Orphans[i].Leader)) Orphans.RemoveAt(i);
            }
            catch (Exception e)
            {
                Orphans.Clear();
                ModLog.Error("slave revolt: removing a band: " + e.Message);
            }
        }

        // after a load the list is empty: bands named as revolt bands that no ongoing hunt tracks are removed
        private void SweepOrphans()
        {
            try
            {
                var names = new HashSet<string>(RevoltParts.AllParts.Select(p => p.PartyName.ToString()));
                var hunted = new HashSet<MobileParty>(Campaign.Current.QuestManager.Quests.OfType<DzSlaveRevoltQuest>()
                    .Where(q => q.IsOngoing).Select(q => q.Band).Where(b => b != null));
                foreach (var party in MobileParty.All.Where(p => p.IsActive && p.ActualClan?.StringId == DzSlaveRevoltQuest.BanditClanId
                             && names.Contains(p.Name.ToString()) && !hunted.Contains(p)).ToList())
                {
                    ModLog.Info("slave revolt: removing a band no hunt tracks: " + party.Name);
                    RemoveLater(party, party.LeaderHero);
                }
            }
            catch (Exception e)
            {
                ModLog.Error("slave revolt: orphan sweep: " + e.Message);
            }
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzStanding", ref _rank);
            dataStore.SyncData("_dzStandingEdicts", ref _edictsMet);
            dataStore.SyncData("_dzRevoltEscapes", ref _escapes);
            dataStore.SyncData("_dzRevoltRetryAt", ref _retryAt);
            dataStore.SyncData("_dzRedEyeBroken", ref _redEyeBroken);
        }

        // ---------- the end of the war with the Red Eye tribe

        /// <summary>
        /// The Red Eye tribe (design review 4.7, "An end for the war with the Red Eye tribe, which can never end now"; Anders 2026-12-27: "yes").
        /// We take its fiefs at the start, so the tribe lives landless at a shrine, at war with the Dawi Zharr for good: it has nothing to lose and
        /// TOR's greenskins claim the towns. The third hunt is against what is left of it (the Red Fist's camp, where its stragglers gather), so
        /// handing that hunt in ends the war: peace is made at once, and from then on neither realm's lords will vote to declare war on the other
        /// (RedEyePeace below). The tribe lives on at its shrine; no lord dies for it. A campaign in which the player never does the hunts keeps the war.
        /// </summary>
        private const string RedEyeKingdom = "red_eye";
        private bool _redEyeBroken;

        internal static bool RedEyeBroken() => Campaign.Current?.GetCampaignBehavior<SlaveRevoltBehavior>()?._redEyeBroken == true;

        internal static bool IsRedEyeAndRealm(IFaction one, IFaction other) =>
            one != null && other != null
            && ((one.StringId == RedEyeKingdom && IsOurs(other)) || (IsOurs(one) && other.StringId == RedEyeKingdom));

        // the realm, or a kingdom of Dawi Zharr the player founded with a Forge town in it (review 2026-12-27: the Taskmaster serves him too)
        private static bool IsOurs(IFaction faction) => faction.StringId == Beachhead.KingdomId || (faction.IsKingdomFaction && faction.Culture?.StringId == CultureGaps.CultureId);

        private void BreakRedEye()
        {
            try
            {
                _redEyeBroken = true;
                var tribe = Kingdom.All.FirstOrDefault(k => k.StringId == RedEyeKingdom && !k.IsEliminated);
                var foes = tribe == null ? new List<Kingdom>() : Kingdom.All.Where(k => !k.IsEliminated && k != tribe && IsOurs(k) && FactionManager.IsAtWarAgainstFaction(tribe, k)).ToList();
                if (foes.Count == 0) ModLog.Info("slave revolt: the Red Eye tribe is broken; no war with the Dawi Zharr to end");
                foreach (var realm in foes)
                {
                    MakePeaceAction.Apply(tribe, realm);
                    ModLog.Info("slave revolt: the Red Eye tribe is broken; peace between " + tribe.StringId + " and " + realm.StringId + ", and no new war between them");
                    MBInformationManager.AddQuickInformation(new TextObject("{=dz_revolt_red_eye_peace}With the Red Fist broken, what is left of the {TRIBE} gives up the pens. Its war with {REALM} is over.")
                        .SetTextVariable("TRIBE", tribe.Name).SetTextVariable("REALM", realm.Name));
                }
            }
            catch (Exception e)
            {
                ModLog.Error("slave revolt: the Red Eye peace: " + e.Message);
            }
        }

        // ---------- Standing

        public static int Rank() => Campaign.Current?.GetCampaignBehavior<SlaveRevoltBehavior>()?._rank ?? 0;

        /// <summary>Edicts met in all that a rank asks for: none up to rank 3.</summary>
        private static int EdictsFor(int rank) => Math.Max(0, rank - Parts) * EdictsPerRank;

        /// <summary>One rank up, if the Edicts met are enough for it. Never down, and never past a part of the revolt.</summary>
        private bool Rise()
        {
            if (_rank < Parts || _rank >= MaxRank || _edictsMet < EdictsFor(_rank + 1)) return false;
            _rank++;
            ModLog.Info("standing: " + _edictsMet + " Edicts met, rank " + _rank);
            return true;
        }

        /// <summary>An Edict is met (EdictsBehavior.Rewarded): counted, and the rank it earns given with a window. The game shows windows one after
        /// the other, so the Tower's Gift for the same Edict comes after this one.</summary>
        internal static void EdictMet()
        {
            try
            {
                var me = Campaign.Current?.GetCampaignBehavior<SlaveRevoltBehavior>();
                if (me == null) return;
                me._edictsMet++;
                while (me.Rise())
                    InformationManager.ShowInquiry(new InquiryData(
                        new TextObject("{=dz_rise_title}The Tower Raises You").ToString(),
                        new TextObject("{=dz_rise}A rider in the Tower's black comes from Zharr-Naggrund, this time without a demand. He lays down a tablet of black iron with your name cut into it. The Tower has counted {COUNT} Edicts met, and names you {RANK}.{newline}{newline}{UNLOCK}")
                            .SetTextVariable("COUNT", me._edictsMet).SetTextVariable("RANK", RankName(me._rank)).SetTextVariable("UNLOCK", Unlock(me._rank)).ToString(),
                        true, false, new TextObject("{=dz_revolt_kneel}I serve the Tower.").ToString(), "", null, null), true);
            }
            catch (Exception e)
            {
                ModLog.Error("standing: an Edict met: " + e.Message);
            }
        }

        /// <summary>What a rank opens, as the player is told when he rises to it.</summary>
        private static TextObject Unlock(int rank) => rank switch
        {
            1 => new TextObject("{=dz_revolt_unlock_1d}The Forge will sell you Black Orcs, the Magma Cannon and its better arms."),
            2 => new TextObject("{=dz_revolt_unlock_2}The foundry will sell you the Deathshrieker, and the Forge the arms and armour of the Infernal Guard."),
            3 => new TextObject("{=dz_revolt_unlock_3c}The foundry will sell you the Dreadquake Mortar, the Forge its finest work, the temple will lend you its Bull Centaurs, and the Tower of Zharr knows your name. The Red Eye will not trouble these pens again."),
            4 => IronDaemonMissionLogic.Published
                ? new TextObject("{=dz_revolt_unlock_4c}The Forge will sell you the daemon engine in its yard, if you have a place for it among your guns.")
                : new TextObject("{=dz_revolt_unlock_4d}The Tower counts you among its despots."),
            _ => IronDaemonMissionLogic.Published
                ? new TextObject("{=dz_revolt_unlock_5b}The Forge will sell you the arms and armour made for the clan leaders themselves, and your daemon engines may be made Hellbound, once their crews have the experience. No one who serves the Tower stands higher.")
                : new TextObject("{=dz_revolt_unlock_5c}The Forge will sell you the arms and armour made for the clan leaders themselves. No one who serves the Tower stands higher."),
        };

        /// <summary>What the player's next rank asks of him, as the Taskmaster says it.</summary>
        internal static TextObject NextStep()
        {
            int rank = Rank();
            if (rank < Parts) return new TextObject("{=dz_standing_pens}There is trouble in the pens; ask me about it.");
            if (rank >= MaxRank) return new TextObject("{=dz_standing_top}No one who serves the Tower stands higher.");
            var text = EdictsBehavior.Vassal()
                ? new TextObject("{=dz_standing_edicts}The Tower asks {NEEDED} Edicts met, in all, before it names you {RANK}; it has counted {DONE}.")
                : new TextObject("{=dz_standing_edicts_novassal}The Tower asks {NEEDED} Edicts met, in all, before it names you {RANK}; it has counted {DONE}. It sends them only to sworn vassals of the Dawi Zharr whose clan is of tier {TIER} or higher, and you are none.");
            return text.SetTextVariable("NEEDED", EdictsFor(rank + 1)).SetTextVariable("RANK", RankName(rank + 1)).SetTextVariable("TIER", EdictsBehavior.MinTier)
                .SetTextVariable("DONE", Campaign.Current.GetCampaignBehavior<SlaveRevoltBehavior>()._edictsMet);
        }

        /// <summary>Console, cheat mode only, for tests (Anders 2026-12-24): dz.set_standing 0 to 5. Otherwise only the three deeds and the Edicts set the
        /// rank, and it decides which guns and machines the Forge sells. From rank 3 up the count of Edicts is brought in line with the rank, so that
        /// the next Edict met neither lags behind it nor gives two ranks at once; below, it stays, to test the rise at the third part's hand-in.</summary>
        [CommandLineFunctionality.CommandLineArgumentFunction("set_standing", "dz")]
        public static string SetStanding(List<string> args)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            var behavior = Campaign.Current.GetCampaignBehavior<SlaveRevoltBehavior>();
            if (behavior == null || args == null || args.Count != 1 || !int.TryParse(args[0], out var rank) || rank < 0 || rank > MaxRank)
                return "Usage: dz.set_standing [0 to " + MaxRank + "] (1 Overseer, 2 Taskmaster, 3 Hellforge Castellan, 4 Despot of Zharr, 5 Hand of the Tower)";
            behavior._rank = rank;
            if (rank >= Parts) behavior._edictsMet = Math.Max(EdictsFor(rank), Math.Min(behavior._edictsMet, EdictsFor(rank + 1) - 1));
            ModLog.Info("slave revolt: Standing set to " + rank + " by console");
            return "Standing with the Tower: " + rank + ", " + RankName(rank) + ". Edicts met: " + behavior._edictsMet;
        }

        public static TextObject RankName(int rank) => rank switch
        {
            1 => new TextObject("{=dz_rank_1}Overseer"),
            2 => new TextObject("{=dz_rank_2}Taskmaster"),
            3 => new TextObject("{=dz_rank_3}Hellforge Castellan"),
            4 => new TextObject("{=dz_rank_4}Despot of Zharr"),
            5 => new TextObject("{=dz_rank_5}Hand of the Tower"),
            _ => new TextObject("{=dz_rank_0}nobody"),
        };

        private static DzSlaveRevoltQuest Active() =>
            Campaign.Current?.QuestManager?.Quests.OfType<DzSlaveRevoltQuest>().FirstOrDefault(q => q.IsOngoing);

        /// <summary>The Iron Gang holds the road (part 2 under way, its band alive): no Hell-Forge convoy gets through.</summary>
        public static bool RoadCut()
        {
            var quest = Active();
            return quest != null && quest.Part == 2 && !quest.Won && quest.Target != null && quest.Target.IsActive;
        }

        // the convoy's guns in the player's party, whatever their modifiers, at most as many as the convoy carried
        // (review 2026-12-12: looted and bought guns of the same kinds were paid for too)
        private const int StolenGunsCarried = 6; // RevoltParts part 2's cargo: 4 handguns, 2 blunderbusses

        private static int StolenGunsHeld() => Math.Min(StolenGunsCarried,
            MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item != null && RevoltParts.StolenGuns.Contains(e.EquipmentElement.Item.StringId)).Sum(e => e.Amount));

        private static int TakeStolenGuns()
        {
            var roster = MobileParty.MainParty.ItemRoster;
            int taken = 0;
            for (int i = roster.Count - 1; i >= 0 && taken < StolenGunsCarried; i--)
            {
                var element = roster.GetElementCopyAtIndex(i);
                if (element.EquipmentElement.Item == null || element.Amount <= 0) continue;
                if (!RevoltParts.StolenGuns.Contains(element.EquipmentElement.Item.StringId)) continue;
                int take = Math.Min(element.Amount, StolenGunsCarried - taken);
                roster.AddToCounts(element.EquipmentElement, -take);
                taken += take;
            }
            return taken;
        }

        private int NextPart => _rank + 1; // asked only below rank 3 (Parts)

        private void OnQuestCompleted(QuestBase quest, QuestBase.QuestCompleteDetails detail)
        {
            if (quest is not DzSlaveRevoltQuest revolt || detail == QuestBase.QuestCompleteDetails.Success) return;
            if (revolt.SpawnFailed)
            {
                // a band that never appeared did not escape (review 2026-12-10): retry, no larger band
                _retryAt = CampaignTime.DaysFromNow(RetryDays);
                ModLog.Info("slave revolt: part " + revolt.Part + " never spawned; retry in " + RetryDays + " days");
                return;
            }
            _escapes++;
            _retryAt = CampaignTime.DaysFromNow(RetryDays);
            ModLog.Info("slave revolt: part " + revolt.Part + " ended without success (" + detail + "); retry in " + RetryDays + " days, band +" + (int)(_escapes * GrowthPerEscape * 100) + "%");
        }

        private void StartPart()
        {
            var part = NextPart;
            var factor = 1f + _escapes * GrowthPerEscape;
            var quest = new DzSlaveRevoltQuest("dz_slave_revolt_" + part + "_" + (int)CampaignTime.Now.ToHours,
                Hero.OneToOneConversationHero, part, factor);
            quest.StartQuest();
            ModLog.Info("slave revolt: part " + part + " started (band x" + factor.ToString("0.0") + ")");
        }

        private enum Choice { None, Furnace, Pens, ReturnGuns, KeepGuns }

        private void Reward(Choice choice)
        {
            _riseText = null;
            var quest = Active();
            if (quest == null || !quest.Won) return;
            var part = quest.Part;
            quest.HandIn();
            _rank = Math.Max(_rank, part);
            _escapes = 0;
            _retryAt = CampaignTime.Zero;
            if (part >= Parts) BreakRedEye();
            if (choice == Choice.Furnace)
                Blackshard.Add(Hero.MainHero, FurnaceShards, LedgerBehavior.FromRevolt);
            else if (choice == Choice.ReturnGuns)
            {
                var guns = TakeStolenGuns();
                Blackshard.Add(Hero.MainHero, guns * ShardsPerGun, LedgerBehavior.FromRevolt);
                ModLog.Info("slave revolt: " + guns + " stolen guns given back for " + guns * ShardsPerGun + " Blackshard");
            }
            else if (choice == Choice.Pens)
            {
                var town = Settlement.Find(PensTown)?.Town;
                if (town != null) town.Prosperity += PensProsperity;
                var ghorvak = Hero.FindFirst(h => h.StringId == GhorvakId);
                if (ghorvak != null && ghorvak.IsAlive) ChangeRelationAction.ApplyPlayerRelation(ghorvak, PensRelation);
            }
            MBTextManager.SetTextVariable("DZ_REVOLT_REWARD", new TextObject("{=dz_revolt_reward}Kneel. You rise to {RANK} in the Tower's standing. {UNLOCK}")
                .SetTextVariable("RANK", RankName(part)).SetTextVariable("UNLOCK", Unlock(part)));
            // the Edicts for the ranks above may be met already: his next line, not a window over this one
            while (Rise())
                _riseText = (_riseText == null
                    ? new TextObject("{=dz_revolt_rise_first}Stay on your knees. The Tower has counted {COUNT} Edicts met in your name, and it does not make you wait for what is earned. Rise again, {RANK}. {UNLOCK}")
                    : new TextObject("{=dz_revolt_rise_again}{BEFORE} And once more: rise, {RANK}. {UNLOCK}").SetTextVariable("BEFORE", _riseText))
                    .SetTextVariable("COUNT", _edictsMet).SetTextVariable("RANK", RankName(_rank)).SetTextVariable("UNLOCK", Unlock(_rank)).ToString();
            MBTextManager.SetTextVariable("DZ_REVOLT_RISE", _riseText ?? "");
            ModLog.Info("slave revolt: part " + part + " handed in (" + choice + "); Standing " + _rank);
        }

        // ---------- dialogue: on the Taskmaster's hub

        private static bool Talking() => TaskmasterBehavior.IsTaskmaster(Hero.OneToOneConversationHero);

        private void AddDialogs(CampaignGameStarter starter)
        {
            var hub = TaskmasterBehavior.HubChoices;
            var back = TaskmasterBehavior.HubReturn;

            // asking for the next part
            starter.AddPlayerLine("dz_revolt_ask", hub, "dz_revolt_answer",
                "{=dz_revolt_ask}{DZ_REVOLT_ASK}",
                () =>
                {
                    if (!Talking() || Active() != null || _rank >= Parts) return false;
                    MBTextManager.SetTextVariable("DZ_REVOLT_ASK", _rank == 0 && _escapes == 0
                        ? new TextObject("{=dz_revolt_ask_first}You spoke of trouble in the pens.")
                        : new TextObject("{=dz_revolt_ask_more}Is there more work in the pens?"));
                    return true;
                }, null, Priority, null, null);
            starter.AddDialogLine("dz_revolt_cold", "dz_revolt_answer", back,
                "{=dz_revolt_cold}The trail is cold. My trackers will have it again in {DZ_DAYS} days.",
                () =>
                {
                    if (CampaignTime.Now >= _retryAt) return false;
                    MBTextManager.SetTextVariable("DZ_DAYS", Math.Max(1, (int)Math.Ceiling((_retryAt - CampaignTime.Now).ToDays)));
                    return true;
                }, null, Priority, null);
            starter.AddDialogLine("dz_revolt_tier", "dz_revolt_answer", back,
                "{=dz_revolt_tier}The Tower does not hand this to nobodies. Come back when your clan is of tier {DZ_TIER}.",
                () =>
                {
                    if (CampaignTime.Now < _retryAt || Clan.PlayerClan.Tier >= NextPart) return false;
                    MBTextManager.SetTextVariable("DZ_TIER", NextPart);
                    return true;
                }, null, Priority, null);
            starter.AddDialogLine("dz_revolt_pitch", "dz_revolt_answer", "dz_revolt_offer",
                "{=dz_revolt_pitch}{DZ_REVOLT_PITCH}",
                () =>
                {
                    if (CampaignTime.Now < _retryAt || Clan.PlayerClan.Tier < NextPart) return false;
                    MBTextManager.SetTextVariable("DZ_REVOLT_PITCH", RevoltParts.Get(NextPart).Pitch);
                    return true;
                }, null, Priority, null);
            starter.AddPlayerLine("dz_revolt_accept", "dz_revolt_offer", "dz_revolt_go",
                "{=dz_revolt_accept}I will hunt them down.", null, StartPart, Priority, null, null);
            starter.AddPlayerLine("dz_revolt_decline", "dz_revolt_offer", back,
                "{=dz_revolt_decline}Not now.", null, null, Priority, null, null);
            starter.AddDialogLine("dz_revolt_go", "dz_revolt_go", back,
                "{=dz_revolt_go}Then go. My trackers will mark them for you. Thirty days, no more, before they reach the mountains.",
                null, null, Priority, null);

            // while the hunt is on
            starter.AddPlayerLine("dz_revolt_progress", hub, "dz_revolt_progress_answer",
                "{=dz_revolt_progress}About the runaways...",
                () => Talking() && Active() != null && !Active().Won, null, Priority, null, null);
            starter.AddDialogLine("dz_revolt_progress_answer", "dz_revolt_progress_answer", back,
                "{=dz_revolt_progress_answer}{DZ_REVOLT_LEADER} still runs free. You have {DZ_DAYS} days before the trail goes cold.",
                () =>
                {
                    var quest = Active();
                    if (quest == null) return false;
                    MBTextManager.SetTextVariable("DZ_REVOLT_LEADER", RevoltParts.Get(quest.Part).LeaderName);
                    MBTextManager.SetTextVariable("DZ_DAYS", Math.Max(0, (int)Math.Ceiling(quest.QuestDueTime.RemainingDaysFromNow)));
                    return true;
                }, null, Priority, null);

            // handing in
            starter.AddPlayerLine("dz_revolt_done", hub, "dz_revolt_done_answer",
                "{=dz_revolt_done}{DZ_REVOLT_LEADER} is dealt with.",
                () =>
                {
                    var quest = Active();
                    if (!Talking() || quest == null || !quest.Won) return false;
                    MBTextManager.SetTextVariable("DZ_REVOLT_LEADER", RevoltParts.Get(quest.Part).LeaderName);
                    return true;
                }, null, Priority + 5, null, null);
            starter.AddDialogLine("dz_revolt_done_1", "dz_revolt_done_answer", "dz_revolt_captives",
                "{=dz_revolt_done_1}Good. And the wretches you caught? The furnaces pay in Blackshard. Or they go back to the pens of The Thousand Chains, and Ghorvak Smeltjaw will not forget who refilled them.",
                () => Active()?.Part == 1, null, Priority, null);
            starter.AddPlayerLine("dz_revolt_furnace", "dz_revolt_captives", "dz_revolt_reward",
                "{=dz_revolt_furnace}To the furnaces. (" + FurnaceShards + " Blackshard)", null, () => Reward(Choice.Furnace), Priority, null, null);
            starter.AddPlayerLine("dz_revolt_pens", "dz_revolt_captives", "dz_revolt_reward",
                "{=dz_revolt_pens}Back to the pens. (prosperity for The Thousand Chains, Ghorvak's favour)", null, () => Reward(Choice.Pens), Priority, null, null);
            // part 2: the convoy's guns
            starter.AddDialogLine("dz_revolt_done_2", "dz_revolt_done_answer", "dz_revolt_guns",
                "{=dz_revolt_done_2}Good. And the guns Urzug's gang took from the convoy? Thunderers and blunderbusses, every one stamped with the Tower's mark. They belong to the Forge.",
                () => Active()?.Part == 2, null, Priority, null);
            starter.AddPlayerLine("dz_revolt_guns_return", "dz_revolt_guns", "dz_revolt_reward",
                "{=dz_revolt_guns_return}Take them back, all {DZ_GUNS} of them. ({DZ_GUN_SHARDS} Blackshard)",
                () =>
                {
                    var guns = StolenGunsHeld();
                    MBTextManager.SetTextVariable("DZ_GUNS", guns);
                    MBTextManager.SetTextVariable("DZ_GUN_SHARDS", guns * ShardsPerGun);
                    return true;
                }, () => Reward(Choice.ReturnGuns), Priority,
                (out TextObject why) =>
                {
                    why = null;
                    if (StolenGunsHeld() > 0) return true;
                    why = new TextObject("{=dz_revolt_guns_none}You carry none of the convoy's guns.");
                    return false;
                }, null);
            starter.AddPlayerLine("dz_revolt_guns_keep", "dz_revolt_guns", "dz_revolt_reward",
                "{=dz_revolt_guns_keep}Spoils of war. They stay with me.", null, () => Reward(Choice.KeepGuns), Priority, null, null);

            starter.AddDialogLine("dz_revolt_done_n", "dz_revolt_done_answer", "dz_revolt_kneel",
                "{=dz_revolt_done_n}So it is done. The Tower has been watching you.",
                () => Active()?.Part > 2, null, Priority, null);
            starter.AddPlayerLine("dz_revolt_kneel", "dz_revolt_kneel", "dz_revolt_reward",
                "{=dz_revolt_kneel}I serve the Tower.", null, () => Reward(Choice.None), Priority, null, null);
            starter.AddDialogLine("dz_revolt_reward", "dz_revolt_reward", back,
                "{=dz_revolt_reward_line}{DZ_REVOLT_REWARD}", () => _riseText == null, null, Priority, null);
            starter.AddDialogLine("dz_revolt_reward_on", "dz_revolt_reward", "dz_revolt_rise",
                "{=dz_revolt_reward_line}{DZ_REVOLT_REWARD}", () => _riseText != null, null, Priority, null);
            starter.AddDialogLine("dz_revolt_rise", "dz_revolt_rise", back,
                "{=dz_revolt_rise_line}{DZ_REVOLT_RISE}", null, null, Priority, null);

            // the bands themselves, as TOR's cultist and Goswin lines
            starter.AddDialogLine("dz_revolt_encounter", "start", "close_window",
                "{=dz_revolt_encounter}{DZ_REVOLT_SHOUT}",
                () =>
                {
                    var quest = Active();
                    if (quest == null || quest.Won || quest.Target == null) return false;
                    if (Campaign.Current.CurrentConversationContext != ConversationContext.PartyEncounter) return false;
                    if (Campaign.Current.ConversationManager.ConversationParty != quest.Target) return false;
                    MBTextManager.SetTextVariable("DZ_REVOLT_SHOUT", RevoltParts.Get(quest.Part).Shout);
                    return true;
                }, null, Priority, null);
            starter.AddDialogLine("dz_revolt_captured", "start", "close_window",
                "{=dz_revolt_captured}Go on, put me back in chains. We broke 'em once, we'll break 'em again.",
                () =>
                {
                    var quest = Active();
                    return quest != null && quest.Leader != null && Hero.OneToOneConversationHero == quest.Leader
                           && Campaign.Current.CurrentConversationContext == ConversationContext.CapturedLord;
                }, null, Priority, null);
        }
    }

    /// <summary>
    /// Orc Gun-Slaves cannot be recruited from prisoners (Anders 2026-12-06): they crew the revolt bands' stolen
    /// cannon, and recruited they would be cheap artillery crew for the player. TOR's prisoner model decides
    /// (TORPrisonerRecruitmentCalculationModel.IsPrisonerRecruitable); they also gain no conformity, so the party
    /// screen never shows them as ready to recruit.
    /// </summary>
    internal static class GunSlavesNotRecruitable
    {
        private static bool IsGunSlave(CharacterObject troop) => GunLoaders.IsLoader(troop?.StringId); // Ogre Loaders too

        [HarmonyPatch(typeof(TOR_Core.Models.TORPrisonerRecruitmentCalculationModel), "IsPrisonerRecruitable")]
        internal static class Recruitable
        {
            private static void Postfix(CharacterObject prisoner, ref int conformityNeeded, ref bool __result)
            {
                try
                {
                    if (!IsGunSlave(prisoner)) return;
                    __result = false;
                    conformityNeeded = 0;
                }
                catch (Exception e)
                {
                    ModLog.Error("slave revolt: conformity: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(TaleWorlds.CampaignSystem.GameComponents.DefaultPrisonerRecruitmentCalculationModel), "GetConformityChangePerHour")]
        internal static class Conformity
        {
            private static void Postfix(CharacterObject troopToBoost, ref ExplainedNumber __result)
            {
                try
                {
                    if (IsGunSlave(troopToBoost)) __result = new ExplainedNumber();
                }
                catch (Exception e)
                {
                    ModLog.Error("slave revolt: boost: " + e.Message);
                }
            }
        }
    }

    /// <summary>The three parts. Party templates and leader templates: dz_partytemplates.xml, dz_quest_characters.xml.</summary>
    internal sealed class RevoltPart
    {
        public int Number;
        public TextObject Title, LeaderName, LeaderFirstName, PartyName, Pitch, Shout, Situation;
        public string LeaderTemplate, PartyTemplate, Home;
        public BandSite Site;
        public string RoadFrom;                             // Road: the band holds the road from here to Home
        public (string Id, int Count)[] Cargo = { };        // loot the band carries
        public int Cannons;                                 // relic Dawi-Zharr Cannons the leader may place (Artillery.cs)
        public int GunSlaves;                               // Orc Gun-Slaves (ArtilleryCrew) to man them
    }

    /// <summary>Where a band keeps: round its village, on a road, or dug in at a camp.</summary>
    internal enum BandSite { Roam, Road, Camp }

    internal static class RevoltParts
    {
        public static IEnumerable<RevoltPart> AllParts => Parts;

        private static readonly List<RevoltPart> Parts = new()
        {
            new RevoltPart
            {
                Number = 1,
                Title = new TextObject("{=dz_revolt_title_1}The Broken Chains"),
                LeaderName = new TextObject("{=dz_revolt_leader_1}Snitch Chainbiter"),
                LeaderFirstName = new TextObject("{=dz_revolt_leader_first_1}Snitch"),
                PartyName = new TextObject("{=dz_revolt_party_1}The Broken Chains"),
                LeaderTemplate = "tor_cd_revolt_snitch", PartyTemplate = "dz_revolt_broken_chains", Home = "village_RE2_1",
                Site = BandSite.Roam,
                Situation = new TextObject("{=dz_revolt_situation_1}They roam near {PLACE}."),
                Pitch = new TextObject("{=dz_revolt_pitch_1}The pens are restless. A goblin called Snitch Chainbiter bit through his chains and took thirty or forty wretches with him, picks and all, and a few of our Black Orcs went with them. They hide in the valley by The Thousand Chains and gnaw at its villages. Bring them back, or what is left of them, and the Tower will remember it."),
                Shout = new TextObject("{=dz_revolt_shout_1}No more chains! No more furnace! Get 'em, ladz!"),
            },
            new RevoltPart
            {
                Number = 2,
                Title = new TextObject("{=dz_revolt_title_2}The Iron Gang"),
                LeaderName = new TextObject("{=dz_revolt_leader_2}Urzug Blackjaw"),
                LeaderFirstName = new TextObject("{=dz_revolt_leader_first_2}Urzug"),
                PartyName = new TextObject("{=dz_revolt_party_2}The Iron Gang"),
                LeaderTemplate = "tor_cd_revolt_urzug", PartyTemplate = "dz_revolt_iron_gang", Home = "village_RE2_2",
                Site = BandSite.Road, RoadFrom = "town_RE2",
                Cannons = 1, GunSlaves = 4, // the convoy's cannon (Anders 2026-12-06: the orc bands may use the relic)
                Situation = new TextObject("{=dz_revolt_situation_2}They fell on a Hell-Forge convoy on the road to {PLACE} and hold it still. While they do, no convoy reaches the beachhead."),
                Cargo = new[]
                {
                    ("tor_cd_weapon_gun_handgun_003", 4), ("tor_cd_gun_grudge_raker_001", 2),
                    ("tor_cd_weapon_ammo_musket_ball", 3), ("tor_cd_weapon_ammo_buckshot", 2),
                    ("tor_cd_body_hob_brass_lamellar", 3),
                },
                Pitch = new TextObject("{=dz_revolt_pitch_2}Worse news. Urzug Blackjaw, a Black Orc we kept for the fighting pits, broke out with sixty or more of his kind. They fell on a Hell-Forge convoy, took its armour and its guns, and now they hold the road by the Kennels of Woe. Break them before they learn to aim."),
                Shout = new TextObject("{=dz_revolt_shout_2}Dis time da stunties is on da wrong end of da boomstikks! WAAAGH!"),
            },
            new RevoltPart
            {
                Number = 3,
                Title = new TextObject("{=dz_revolt_title_3}The Red Fist"),
                LeaderName = new TextObject("{=dz_revolt_leader_3}Grukk Redfist"),
                LeaderFirstName = new TextObject("{=dz_revolt_leader_first_3}Grukk"),
                PartyName = new TextObject("{=dz_revolt_party_3}The Red Fist"),
                LeaderTemplate = "tor_cd_revolt_grukk", PartyTemplate = "dz_revolt_red_fist", Home = "village_RE1_3",
                Site = BandSite.Camp,
                Cannons = 1, GunSlaves = 4, // dragged off from the foundry, defending the camp
                Situation = new TextObject("{=dz_revolt_situation_3}They are dug in at a war camp by {PLACE}, and what is left of the Red Eye tribe keeps drifting in."),
                Pitch = new TextObject("{=dz_revolt_pitch_3}It ends now. Grukk Redfist, the Black Orc warboss who started all this, is camped in the hills by the Swill Pens with more than a hundred orcs, his Black Orcs at their core and trolls among them. We bred his kind to fight for us; now they lead the slaves against us. He has a shaman with him, Mogrot Wyrdeye, who hears the green gods. Kill him or chain him, and you will stand as a Castellan of the Hellforge."),
                Shout = new TextObject("{=dz_revolt_shout_3}Da Red Fist bows to no stunty! Gork an' Mork is watchin', an' dey want yer 'ead!"),
            },
        };

        // the Tower's guns the Iron Gang took from the convoy (part 2's cargo); the Taskmaster wants them back
        public static readonly string[] StolenGuns = { "tor_cd_weapon_gun_handgun_003", "tor_cd_gun_grudge_raker_001" };

        public static RevoltPart Get(int number) => Parts[Math.Max(1, Math.Min(Parts.Count, number)) - 1];
    }

    /// <summary>One part of the slave revolt: hunt one band. As TOR's EngineerQuest, one stage per quest.</summary>
    public class DzSlaveRevoltQuest : QuestBase
    {
        /// <summary>Set when the band could not be made; such a cancel is no escape (not saved: HourlyTick finds it again).</summary>
        public bool SpawnFailed { get; private set; }

        public const int DaysPerPart = 30;
        public const string BanditClanId = "greenskin_bandits"; // TOR's greenskin bandits, as TOR uses forest/mountain bandits
        private const float DrainRadius = 15f;
        private const float HearthPerDay = 2f;
        private const float RoadSiteRadius = 3f;            // the ambush site: a reachable point this near the road's middle
        private const float CampMinDistance = 3f, CampMaxDistance = 6f; // the camp: this far from the village
        private const float CampHoldDistance = 1.5f;        // back to the camp when farther than this
        private const int CampJoinDays = 3;                 // Red Eye stragglers join the camp every few days
        private const int CampJoinMin = 4, CampJoinMax = 8;
        private const int CampJoinCap = 30;                 // at most this many in all
        private static readonly string[] Stragglers = { "tor_gs_orc_boy", "tor_gs_goblin", "tor_gs_orc_arrer_boy" };

        [SaveableField(1)] private int _part;
        [SaveableField(2)] private MobileParty _target;
        [SaveableField(3)] private JournalLog _huntLog;
        [SaveableField(4)] private JournalLog _returnLog;
        [SaveableField(5)] private bool _won;
        [SaveableField(6)] private Hero _leader;
        [SaveableField(7)] private float _sizeFactor;
        // added 2026-12-06 (default 0 in older saves: no site, so the band keeps TOR's patrol round its village)
        [SaveableField(8)] private float _siteX;
        [SaveableField(9)] private float _siteY;
        [SaveableField(10)] private int _campJoined;
        [SaveableField(11)] private CampaignTime _nextJoin;

        public DzSlaveRevoltQuest(string questId, Hero questGiver, int part, float sizeFactor)
            : base(questId, questGiver, CampaignTime.DaysFromNow(DaysPerPart), 0)
        {
            _part = part;
            _sizeFactor = sizeFactor;
        }

        public int Part => _part;
        public bool Won => _won;
        public MobileParty Target => _target;
        public Hero Leader => _leader;
        private RevoltPart Data => RevoltParts.Get(_part);

        public override TextObject Title =>
            new TextObject("{=dz_revolt_quest_title}The Slave Revolt: {PART}").SetTextVariable("PART", Data.Title);

        public override bool IsRemainingTimeHidden => false;

        public override string SpecialQuestType => nameof(DzSlaveRevoltQuest); // else the game calls it off on load (DzEdictQuest)

        protected override void SetDialogs() { }

        protected override void InitializeQuestOnGameLoad() { }

        public const string GunSlaveId = "tor_cd_orc_gun_slave";

        /// <summary>How many relic cannons this hero may place: the leader of a band of an ongoing part with guns.</summary>
        public static int CannonsFor(Hero hero)
        {
            if (hero == null || Campaign.Current?.QuestManager == null) return 0;
            var quest = Campaign.Current.QuestManager.Quests.OfType<DzSlaveRevoltQuest>()
                .FirstOrDefault(q => q.IsOngoing && q.Leader == hero);
            return quest == null || !hero.CanPlaceArtillery() ? 0 : quest.Data.Cannons;
        }

        /// <summary>A band with guns: its leader can place artillery (TOR builds an agent's abilities only for an AbilityUser).</summary>
        private void ArmLeader()
        {
            if (Data.Cannons <= 0 || _leader == null || !_leader.IsAlive) return;
            if (!_leader.HasAttribute("AbilityUser")) _leader.AddAttribute("AbilityUser");
            if (!_leader.CanPlaceArtillery()) _leader.AddAttribute(DawiZharrArtillery.Attribute);
        }

        protected override void RegisterEvents()
        {
            base.RegisterEvents();
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
        }

        protected override void OnStartQuest()
        {
            try
            {
                var home = Settlement.Find(Data.Home) ?? QuestGiver?.CurrentSettlement ?? Settlement.CurrentSettlement;
                Spawn(home);
                var situation = Data.Situation.CopyTextObject().SetTextVariable("PLACE", home?.Name ?? new TextObject(""));
                _huntLog = AddDiscreteLog(
                    new TextObject("{=dz_revolt_log_hunt}A Taskmaster of the Forge sent me after {LEADER} and the runaways of the slave pens. {SITUATION}")
                        .SetTextVariable("LEADER", Data.LeaderName).SetTextVariable("SITUATION", situation),
                    new TextObject("{=dz_revolt_task_hunt}Hunt down {LEADER}").SetTextVariable("LEADER", Data.LeaderName), 0, 1);
            }
            catch (Exception e)
            {
                ModLog.Error("slave revolt: start quest: " + e.Message);
            }
        }

        private void Spawn(Settlement home)
        {
            var clan = Clan.All.FirstOrDefault(c => c.StringId == BanditClanId);
            var template = MBObjectManager.Instance.GetObject<CharacterObject>(Data.LeaderTemplate);
            if (home == null || clan == null || template == null)
            {
                ModLog.Error("slave revolt: cannot spawn part " + _part + " (home " + (home != null) + ", clan " + (clan != null) + ", template " + (template != null) + "); the hunt is called off");
                SpawnFailed = true; // called off at the first hourly tick (CancelFailedSpawn)
                return;
            }
            try
            {
                SpawnBand(home, clan, template);
            }
            catch (Exception e)
            {
                // a half-made band (systems review 2026-12-10): take it off the map and call the hunt off
                ModLog.Error("slave revolt: spawning part " + _part + " failed: " + e.Message + "; the hunt is called off");
                SpawnFailed = true;
                SlaveRevoltBehavior.RemoveLater(_target, _leader);
                _target = null;
                _leader = null;
            }
        }

        private void SpawnBand(Settlement home, Clan clan, CharacterObject template)
        {
            // as TOR's EngineerQuest.SpawnQuestParty
            _leader = HeroCreator.CreateSpecialHero(template, home, clan, null, 40);
            _leader.CharacterObject.HiddenInEncyclopedia = true;
            _leader.SetName(Data.LeaderName, Data.LeaderFirstName);
            _target = QuestPartyComponent.CreateParty(home, _leader, clan, Data.PartyTemplate);
            _target.Party.SetCustomName(Data.PartyName);
            _target.Aggressiveness = 0f;
            _target.IgnoreByOtherPartiesTill(CampaignTime.Never);
            AddTrackedObject(_target);
            _target.SetPartyUsedByQuest(true);
            Grow(_target, _sizeFactor);
            ArmLeader();
            var gunSlave = MBObjectManager.Instance.GetObject<CharacterObject>(GunSlaveId);
            if (Data.GunSlaves > 0 && gunSlave != null) _target.MemberRoster.AddToCounts(gunSlave, Data.GunSlaves);
            foreach (var (id, count) in Data.Cargo)
            {
                var item = MBObjectManager.Instance.GetObject<ItemObject>(id);
                if (item != null) _target.ItemRoster.AddToCounts(item, count);
            }
            PlaceBand(home);
            _nextJoin = CampaignTime.DaysFromNow(CampJoinDays);
            ModLog.Info("slave revolt: " + Data.PartyName + " spawned near " + home.Name + ", " + _target.MemberRoster.TotalManCount + " strong, " + Data.Site
                + (HasSite ? " at (" + _siteX.ToString("0.0") + ", " + _siteY.ToString("0.0") + ")" : ""));
        }

        private bool HasSite => _siteX != 0f || _siteY != 0f;
        private CampaignVec2 SitePosition => new CampaignVec2(new Vec2(_siteX, _siteY), true);

        // The ambush site on the road, or the camp; TOR's QuestPartyComponent has set the band patrolling round its
        // village, and makes no decisions of its own, so a new order holds.
        private void PlaceBand(Settlement home)
        {
            try
            {
                if (Data.Site == BandSite.Roam) return;
                CampaignVec2 site;
                if (Data.Site == BandSite.Road)
                {
                    var from = Settlement.Find(Data.RoadFrom);
                    var middle = from == null ? home.GatePosition
                        : new CampaignVec2((from.GatePosition.ToVec2() + home.GatePosition.ToVec2()) * 0.5f, true);
                    site = Reachable(middle, RoadSiteRadius, 0f, home);
                }
                else site = Reachable(home.GatePosition, CampMaxDistance, CampMinDistance, home);
                _siteX = site.ToVec2().x;
                _siteY = site.ToVec2().y;
                _target.Position = site;
                KeepToSite();
            }
            catch (Exception e)
            {
                ModLog.Error("slave revolt: placing " + Data.PartyName + ": " + e.Message + "; it patrols round " + home.Name);
                _siteX = _siteY = 0f;
            }
        }

        // a point the player can walk to, else the village's gate
        private static CampaignVec2 Reachable(CampaignVec2 center, float maxDistance, float minDistance, Settlement fallback)
        {
            try
            {
                var point = NavigationHelper.FindPointAroundPosition(center, MobileParty.NavigationType.Default, maxDistance, minDistance);
                var navigation = MobileParty.NavigationType.Default;
                if (point.IsValid() && NavigationHelper.CanPlayerNavigateToPosition(point, out navigation)) return point;
            }
            catch (Exception e)
            {
                ModLog.Error("slave revolt: no site found (" + e.Message + "), using " + fallback.Name);
            }
            return fallback.GatePosition;
        }

        // the road band patrols its stretch; the camp stays put, and goes back to it after a fight moves it
        private void KeepToSite()
        {
            if (!HasSite || _target == null || !_target.IsActive || _target.MapEvent != null) return;
            var site = SitePosition;
            if (Data.Site == BandSite.Road)
                SetPartyAiAction.GetActionForPatrollingAroundPoint(_target, site, MobileParty.NavigationType.Default, false);
            else if (Data.Site == BandSite.Camp)
            {
                if (_target.Position.Distance(site) > CampHoldDistance) _target.SetMoveGoToPoint(site, MobileParty.NavigationType.Default);
                else _target.SetMoveModeHold();
            }
        }

        // part 3: what is left of the Red Eye tribe drifts into the camp
        private void CampJoins()
        {
            if (Data.Site != BandSite.Camp || _campJoined >= CampJoinCap || CampaignTime.Now < _nextJoin) return;
            if (_target == null || !_target.IsActive || _target.MapEvent != null) return;
            var troops = Stragglers.Select(id => MBObjectManager.Instance.GetObject<CharacterObject>(id)).Where(t => t != null).ToList();
            if (troops.Count == 0) return;
            var count = Math.Min(MBRandom.RandomInt(CampJoinMin, CampJoinMax + 1), CampJoinCap - _campJoined);
            for (int i = 0; i < count; i++) _target.MemberRoster.AddToCounts(troops[MBRandom.RandomInt(troops.Count)], 1);
            if (_campJoined == 0)
                AddLog(new TextObject("{=dz_revolt_log_camp}Red Eye stragglers are drifting into {LEADER}'s camp. The longer I wait, the more there will be.")
                    .SetTextVariable("LEADER", Data.LeaderName));
            _campJoined += count;
            _nextJoin = CampaignTime.DaysFromNow(CampJoinDays);
            ModLog.Info("slave revolt: " + count + " Red Eye stragglers joined the camp (" + _campJoined + " of " + CampJoinCap + "), now " + _target.MemberRoster.TotalManCount);
        }

        // after an escape the band comes back larger
        private static void Grow(MobileParty party, float factor)
        {
            if (factor <= 1f) return;
            foreach (var element in party.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero).ToList())
            {
                var extra = (int)Math.Round(element.Number * (factor - 1f));
                if (extra > 0) party.MemberRoster.AddToCounts(element.Character, extra);
            }
        }

        private void OnMapEventEnded(MapEvent mapEvent)
        {
            if (_won || _target == null || !mapEvent.IsPlayerMapEvent) return;
            if (mapEvent.InvolvedParties.All(p => p.MobileParty != _target)) return;
            if (mapEvent.WinningSide != mapEvent.PlayerSide) return; // lost: the band still roams, try again in time
            _won = true;
            _huntLog?.UpdateCurrentProgress(1);
            _returnLog = AddDiscreteLog(
                new TextObject("{=dz_revolt_log_return}{LEADER}'s band is broken. I should report to a Taskmaster at the Forge.")
                    .SetTextVariable("LEADER", Data.LeaderName),
                new TextObject("{=dz_revolt_task_return}Report to a Taskmaster at the Forge"), 0, 1);
            ChangeQuestDueTime(CampaignTime.DaysFromNow(1000)); // reporting back is not timed
            ModLog.Info("slave revolt: part " + _part + " won");
        }

        // While the band roams, the Dawi-Zharr villages near it suffer (Anders 2026-12-05: neutral parties cannot raid).
        private void OnDailyTick()
        {
            try
            {
                if (_won || _target == null || !_target.IsActive) return;
                KeepToSite();
                CampJoins();
                foreach (var village in Village.All)
                {
                    var settlement = village.Settlement;
                    if (settlement?.Culture?.StringId != CultureGaps.CultureId) continue;
                    if (_target.Position.Distance(settlement.Position) > DrainRadius) continue;
                    if (village.Hearth > 10f) village.Hearth = Math.Max(10f, village.Hearth - HearthPerDay); // never raises one below 10
                }
            }
            catch (Exception e)
            {
                ModLog.Error("slave revolt: daily: " + e.Message);
            }
        }

        protected override void HourlyTick()
        {
            if (_target == null && !_won) SpawnFailed = true; // saved and loaded before this tick
            if (SpawnFailed && IsOngoing) CancelFailedSpawn();
            else if (_won) CleanUp();
        }

        /// <summary>A hunt whose band could not be made is called off here, not in OnStartQuest: the game puts a quest
        /// on its list and starts its events only after OnStartQuest, so one finished there stayed on the list and the
        /// map for good (review 2026-12-12).</summary>
        private void CancelFailedSpawn() =>
            CompleteQuestWithCancel(new TextObject("{=dz_revolt_cancel}The runaways scattered before anyone could follow them."));

        protected override void OnTimedOut()
        {
            AddLog(new TextObject("{=dz_revolt_log_escaped}{LEADER} slipped away into the mountains. The Taskmaster may find the trail again in a few weeks.")
                .SetTextVariable("LEADER", Data.LeaderName));
            CleanUp();
        }

        protected override void OnFinalize()
        {
            CleanUp();
        }

        public void HandIn()
        {
            _returnLog?.UpdateCurrentProgress(1);
            CompleteQuestWithSuccess();
        }

        // as TOR's EngineerQuest.HourlyTick: the leader is removed (killed or taken, either way the band is over)
        private void CleanUp()
        {
            if (_target != null && _target.IsActive && _target.MapEvent != null)
            {
                // in the middle of a battle: once the quest is over no tick of ours comes back, so hand it on
                if (!IsOngoing) { SlaveRevoltBehavior.RemoveLater(_target, _leader); _target = null; _leader = null; }
                return;
            }
            if (_leader != null && _leader.IsAlive) KillCharacterAction.ApplyByRemove(_leader);
            _leader = null;
            if (_target != null && _target.IsActive) DestroyPartyAction.Apply(null, _target);
            _target = null;
        }

        public MobileParty Band => _target;
    }

    /// <summary>Save ids for our own classes. TOR's definer uses base 771000; ours must differ from every mod's.</summary>
    public class DawiZharrSaveableTypeDefiner : SaveableTypeDefiner
    {
        public DawiZharrSaveableTypeDefiner() : base(731946000) { }

        protected override void DefineClassTypes()
        {
            AddClassDefinition(typeof(DzSlaveRevoltQuest), 1);
            AddClassDefinition(typeof(DzEdictQuest), 2);
        }
    }
}
