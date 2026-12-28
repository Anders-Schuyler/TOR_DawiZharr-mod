// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Escapes (backlog "Hobgoblin treachery", turned round by Anders 2026-12-14: "hobgoblins should actually do the
    /// restraining and black orcs and slaves trying to escape"). The hobgoblins are the Dawi-Zharr's overseers; the
    /// Black Orcs (who led the great revolt in lore) and the chained slaves are the ones who run.
    /// Campaign: while the player's party is below 30 morale, each slave and Black Orc not held may escape in the
    /// night: 8% a day at 0 morale, falling to nothing at 30. Each hobgoblin of tier 4 or more (Veteran Cutthroat and up) holds
    /// 3 slaves or 1 Black Orc; the
    /// hobgoblins' hold is shared out over them all. A Black Orc who goes takes three days' wages from the pay chest.
    /// (The player's party only; vanilla's desertion still applies below its own threshold, to every party.)
    /// Battle: EscapeFlightLogic.
    /// </summary>
    public class EscapesBehavior : CampaignBehaviorBase
    {
        public static float MoraleThreshold => DzSettings.EscapeMoraleThreshold;
        public static float MaxDailyChance => DzSettings.EscapeMaxDailyChance;
        public const int BlackOrcWeight = 3, WageDaysStolen = 3;
        public static int HeldPerHobgoblin => DzSettings.SlavesHeldPerHobgoblin;
        public const int OverseerTier = 4; // Anders 2026-12-14: "should be tier 4 atleast" (Veteran Cutthroat, Marksman, Sneaky Git, Wolf Ravager and up)
        internal const string HobgoblinPrefix = "tor_cd_hobgoblin_";
        internal static readonly string[] BlackOrcIds = { "tor_cd_black_orc", "tor_cd_black_orc_brute", "tor_cd_black_orc_boss" };

        internal static bool IsHobgoblin(CharacterObject c) => c != null && !c.IsHero && c.StringId.StartsWith(HobgoblinPrefix);
        /// <summary>A hobgoblin seasoned enough to keep slaves and Black Orcs in line: tier 4 (Veteran Cutthroat,
        /// Marksman, Sneaky Git, Wolf Ravager) and up. Lower tiers hold no one.</summary>
        internal static bool IsOverseer(CharacterObject c) => IsHobgoblin(c) && c.Tier >= OverseerTier;
        internal static bool IsBlackOrc(CharacterObject c) => c != null && Array.IndexOf(BlackOrcIds, c.StringId) >= 0;
        /// <summary>Those who run: Black Orcs and the chained slaves.</summary>
        internal static bool IsRunner(CharacterObject c) => c != null && !c.IsHero && (IsBlackOrc(c) || SlaveWeight.IsSlave(c));

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Nightly);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void Nightly()
        {
            try
            {
                var party = MobileParty.MainParty;
                if (party == null || !party.IsActive || party.MapEvent != null || party.Morale >= MoraleThreshold) return;
                var roster = party.MemberRoster;
                var runners = roster.GetTroopRoster().Where(e => IsRunner(e.Character) && e.Number > 0).ToList();
                if (runners.Count == 0) return;
                int weight = runners.Sum(e => e.Number * (IsBlackOrc(e.Character) ? BlackOrcWeight : 1));
                int guards = roster.GetTroopRoster().Where(e => IsOverseer(e.Character)).Sum(e => e.Number - e.WoundedNumber);
                float loose = Math.Max(0, weight - guards * HeldPerHobgoblin) / (float)weight;
                float chance = MaxDailyChance * (MoraleThreshold - party.Morale) / MoraleThreshold * loose;
                if (chance <= 0f) return;
                int slaves = 0, orcs = 0, stolen = 0;
                foreach (var e in runners)
                {
                    int gone = 0;
                    for (int i = 0; i < e.Number; i++)
                        if (MBRandom.RandomFloat < chance) gone++;
                    if (gone == 0) continue;
                    int healthy = e.Number - e.WoundedNumber;
                    int wounded = Math.Max(0, gone - healthy); // the healthy run first
                    roster.AddToCounts(e.Character, -gone, false, -wounded);
                    if (IsBlackOrc(e.Character))
                    {
                        orcs += gone;
                        stolen += gone * WageDaysStolen * Math.Max(1, Campaign.Current.Models.PartyWageModel.GetCharacterWage(e.Character));
                    }
                    else slaves += gone;
                }
                if (slaves + orcs == 0) return;
                LedgerBehavior.Count(LedgerBehavior.Escaped, slaves);
                LedgerBehavior.Count(LedgerBehavior.BlackOrcsEscaped, orcs);
                stolen = Math.Min(stolen, Hero.MainHero.Gold);
                if (stolen > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, stolen, true);
                var text = orcs > 0
                    ? new TextObject("{=dz_escape_orcs}In the night {SLAVES} slaves and {ORCS} Black Orcs break out of the column, and the Black Orcs take {GOLD} denars of the pay chest with them. Seasoned hobgoblin overseers would have held them.")
                    : new TextObject("{=dz_escape_slaves}In the night {SLAVES} slaves slip their chains and vanish into the dark. Seasoned hobgoblin overseers would have held them.");
                InformationManager.DisplayMessage(new InformationMessage(text.SetTextVariable("SLAVES", slaves).SetTextVariable("ORCS", orcs)
                    .SetTextVariable("GOLD", stolen).ToString(), Color.FromUint(0xFFD08040)));
                ModLog.Info("escapes: " + slaves + " slaves and " + orcs + " Black Orcs ran at morale " + party.Morale.ToString("0")
                    + " (" + guards + " hobgoblins for a weight of " + weight + "), " + stolen + " denars taken");
            }
            catch (Exception e)
            {
                ModLog.Error("escapes: " + e.Message);
            }
        }
    }

    /// <summary>
    /// Escapes in battle: once a side has lost 40% of the men it fielded, its Black Orcs and slaves with no hobgoblin
    /// of tier 4 or more within 15 m lose 2 morale every 2 seconds, so they break before the rest. Any side, the AI's too.
    /// </summary>
    internal sealed class EscapeFlightLogic : MissionLogic
    {
        private const float Interval = 2f, BreakRatio = 0.6f, MoraleLoss = 2f, OverseerReach = 15f;
        private readonly Dictionary<Team, int> _fielded = new();
        private readonly HashSet<Team> _told = new();
        private float _since;

        public override void OnMissionTick(float dt)
        {
            _since += dt;
            if (_since < Interval) return;
            _since = 0f;
            try
            {
                foreach (var team in Mission.Teams)
                {
                    if (team == null) continue;
                    int active = team.ActiveAgents.Count(a => a.IsHuman);
                    if (!_fielded.TryGetValue(team, out var most) || active > most) _fielded[team] = most = active;
                    if (most < 10 || active >= most * BreakRatio) continue;
                    var overseers = team.ActiveAgents.Where(a => a.IsHuman && EscapesBehavior.IsOverseer(a.Character as CharacterObject))
                        .Select(a => a.Position).ToList();
                    int shaken = 0;
                    foreach (var agent in team.ActiveAgents)
                    {
                        if (!agent.IsHuman || agent.IsPlayerControlled || agent.IsHero) continue;
                        if (!EscapesBehavior.IsRunner(agent.Character as CharacterObject)) continue;
                        if (overseers.Any(p => p.DistanceSquared(agent.Position) <= OverseerReach * OverseerReach)) continue;
                        agent.SetMorale(Math.Max(0f, agent.GetMorale() - MoraleLoss));
                        shaken++;
                    }
                    if (shaken > 0 && _told.Add(team))
                        ModLog.Info("escapes: " + shaken + " Black Orcs and slaves of a beaten side lose heart (" + active + " of " + most + " left)");
                }
            }
            catch (Exception e)
            {
                ModLog.Error("escape flight: " + e.Message);
            }
        }
    }
}
