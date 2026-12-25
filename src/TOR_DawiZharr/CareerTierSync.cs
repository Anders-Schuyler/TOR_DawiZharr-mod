// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TOR_Core.Extensions;

namespace TOR_DawiZharr.Careers
{
    /// <summary>
    /// Opens a Dawi-Zharr career's tiers as soon as the clan tier allows (2026-12-10). TOR sets CareerTierN, and gives a
    /// tier's one-off rewards (the Daemonsmith's and Engineer's spells), only from CareerChoiceGroupObject.IsActiveForHero,
    /// which only the career screen calls: until the player opened that screen, the Lash stayed at tier 1 and the spells
    /// were missing. This asks the same question of every group of the player's career on load, daily and when the clan
    /// tier rises. TOR's UnlockCareerBenefits skips a tier already unlocked, so asking again is harmless.
    /// </summary>
    internal sealed class CareerTierSyncBehavior : CampaignBehaviorBase
    {
        private bool _failed;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, unused => Sync());
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Sync);
            CampaignEvents.ClanTierIncrease.AddNonSerializedListener(this, (clan, notify) => { if (clan == Clan.PlayerClan) Sync(); });
            CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, GiveStartingSlaves);
            CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, CharacterCreationHooks.GiveStage2Reward);
        }

        public override void SyncData(IDataStore dataStore) { }

        // The Infernal Taskmaster starts with a small chain gang (Anders 2026-12-10: "the taskmaster career should start
        // with 3 orc slaves").
        private const int StartingOrcThralls = 3;
        private const int StartingHobgoblins = 5;

        private static void GiveStartingSlaves()
        {
            try
            {
                if (Hero.MainHero?.GetCareer() != DawiZharrCareers.Taskmaster || MobileParty.MainParty == null) return;
                var orc = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>("tor_cd_orc_thrall");
                if (orc == null) return;
                MobileParty.MainParty.MemberRoster.AddToCounts(orc, StartingOrcThralls);
                // and a gang of hobgoblins (systems review 2026-12-10, "Overseer's gang")
                var hobgoblin = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>("tor_cd_hobgoblin_recruit");
                if (hobgoblin != null) MobileParty.MainParty.MemberRoster.AddToCounts(hobgoblin, StartingHobgoblins);
                ModLog.Info("career start: Taskmaster's " + StartingOrcThralls + " orc slaves and " + StartingHobgoblins + " hobgoblins");
            }
            catch (Exception e)
            {
                ModLog.Error("Taskmaster's starting thralls: " + e.Message);
            }
        }

        private void Sync()
        {
            if (_failed) return;
            try
            {
                var hero = Hero.MainHero;
                var career = hero?.GetCareer();
                if (career == null || !DawiZharrCareers.Specs.ContainsKey(career.StringId)) return;
                foreach (var group in career.ChoiceGroups) group.IsActiveForHero(hero);
            }
            catch (Exception e)
            {
                _failed = true;
                ModLog.Error("career tier sync failed, left to the career screen: " + e.Message);
            }
        }
    }
}
