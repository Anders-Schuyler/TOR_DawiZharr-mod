// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Rebel armies (Anders 2026-12-10). A town that rebels against a Dawi-Zharr clan raises an orc and goblin slave
    /// army (dz_slave_rebel_template), whatever the town's culture. A Dawi-Zharr town that rebels against anyone else
    /// raises the culture's rebels (dz_rebel_template: hobgoblins, Warriors, Blunderbussers), the game's own rule.
    /// The game builds a rebel clan's parties from its culture's rebel template (LordPartyComponent.InitializationArgs.
    /// InitializeLordPartyProperties, v1.3.15), and the rebel clan takes the town's culture, so
    /// the slave army is put in after the party is built (its heroes are orcs: RebelArmiesOrcLeaders): for the first party while the rebellion is being made
    /// (RebellionsCampaignBehavior.CreateRebelPartyAndClan), and for the clan's later parties from a saved list.
    /// </summary>
    internal sealed class RebelArmiesBehavior : CampaignBehaviorBase
    {
        public const string SlaveTemplateId = "dz_slave_rebel_template";

        private List<string> _slaveRebelClans = new();

        internal static RebelArmiesBehavior Current => Campaign.Current?.GetCampaignBehavior<RebelArmiesBehavior>();

        /// <summary>Set while the game makes a rebellion against a Dawi-Zharr clan.</summary>
        internal static bool MakingSlaveRising;

        public override void RegisterEvents() =>
            CampaignEvents.OnClanDestroyedEvent.AddNonSerializedListener(this, clan => _slaveRebelClans.Remove(clan.StringId));

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzSlaveRebelClans", ref _slaveRebelClans);
            _slaveRebelClans ??= new List<string>();
        }

        internal static bool IsSlaveRising(Clan clan) =>
            clan != null && clan.IsRebelClan && (MakingSlaveRising || (Current?._slaveRebelClans.Contains(clan.StringId) ?? false));

        internal static void Remember(Clan clan)
        {
            var self = Current;
            if (self != null && clan != null && !self._slaveRebelClans.Contains(clan.StringId)) self._slaveRebelClans.Add(clan.StringId);
        }

        /// <summary>Replaces the party's troops (not its heroes) with the slave army.</summary>
        internal static void Enslave(MobileParty party)
        {
            var template = MBObjectManager.Instance.GetObject<PartyTemplateObject>(SlaveTemplateId);
            if (template == null || party?.MemberRoster == null) return;
            var roster = party.MemberRoster;
            foreach (var e in roster.GetTroopRoster().Where(e => !e.Character.IsHero).ToList())
                roster.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber);
            foreach (var stack in template.Stacks)
                roster.AddToCounts(stack.Character, MBRandom.RandomInt(stack.MinValue, stack.MaxValue + 1));
        }
    }

    [HarmonyPatch(typeof(RebellionsCampaignBehavior), "CreateRebelPartyAndClan")]
    internal static class RebelArmiesRising
    {
        private static void Prefix(Settlement settlement)
        {
            RebelArmiesBehavior.MakingSlaveRising = settlement?.OwnerClan?.Culture?.StringId == CultureGaps.CultureId;
        }

        private static void Postfix(Settlement settlement)
        {
            try
            {
                if (!RebelArmiesBehavior.MakingSlaveRising) return;
                var rebels = settlement?.OwnerClan;
                if (rebels != null && rebels.IsRebelClan)
                {
                    RebelArmiesBehavior.Remember(rebels);
                    ModLog.Info("rebel armies: " + settlement.StringId + " rose against its Dawi Zharr masters; slave army for " + rebels.StringId);
                }
            }
            catch (Exception e)
            {
                ModLog.Error("rebel armies: " + e.Message);
            }
            finally
            {
                RebelArmiesBehavior.MakingSlaveRising = false;
            }
        }

        private static Exception Finalizer(Exception __exception)
        {
            RebelArmiesBehavior.MakingSlaveRising = false;
            return __exception;
        }
    }

    /// <summary>
    /// A slave rising is led by orcs (Anders 2026-12-10): its leader, governor and supporters are made from TOR's
    /// greenskin rebel templates instead of the town culture's. The three methods take the template first.
    /// </summary>
    [HarmonyPatch]
    internal static class RebelArmiesOrcLeaders
    {
        private static readonly string[] OrcTemplates =
            { "tor_greenskin_rogue_lord_0", "tor_greenskin_rogue_lord_1", "tor_greenskin_rogue_lord_2" };

        private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var name in new[] { "CreateRebelLeader", "CreateRebelGovernor", "CreateRebelSupporterHero" })
            {
                var m = AccessTools.Method(typeof(RebellionsCampaignBehavior), name);
                if (m != null) yield return m;
            }
        }

        private static void Prefix(ref CharacterObject __0)
        {
            if (!RebelArmiesBehavior.MakingSlaveRising) return;
            var orc = MBObjectManager.Instance.GetObject<CharacterObject>(OrcTemplates[MBRandom.RandomInt(OrcTemplates.Length)]);
            if (orc != null) __0 = orc;
        }
    }

    [HarmonyPatch]
    internal static class RebelArmiesParty
    {
        private static System.Reflection.MethodBase TargetMethod() =>
            AccessTools.Method(AccessTools.Inner(typeof(LordPartyComponent), "InitializationArgs"), "InitializeLordPartyProperties");

        private static void Postfix(MobileParty __0, Hero __1)
        {
            try
            {
                if (__0 == null || !RebelArmiesBehavior.IsSlaveRising(__1?.Clan)) return;
                RebelArmiesBehavior.Enslave(__0);
            }
            catch (Exception e)
            {
                ModLog.Error("rebel armies, party: " + e.Message);
            }
        }
    }
}
