// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Every Dawi-Zharr lord and wanderer can march, shoot and fight hand to hand (Anders 2026-12-12: "all dawi-zhar ai
    /// characters and wanderers should have some athletics, firearm, and one-handed skill"): Athletics, Gunpowder and
    /// One-Handed are raised to at least Floor, never lowered. For heroes of our culture who are lords or wanderers
    /// (hired ones too), not the player. Runs when a session starts (heroes already in the save) and when a hero is made.
    /// Lords (not wanderers) also get Engineering of at least LordEngineering (Anders 2026-12-14: "every dawi-zharr lord
    /// should have atleast 100 engineering"); with TOR's one gun per 50 Engineering, an artillery lord places two.
    /// </summary>
    internal sealed class SkillFloorsBehavior : CampaignBehaviorBase
    {
        public const int Floor = 50;
        public const int LordEngineering = 100;

        public override void RegisterEvents()
        {
            CampaignEvents.OnGameLoadFinishedEvent.AddNonSerializedListener(this, RaiseAll);
            CampaignEvents.OnNewGameCreatedPartialFollowUpEndEvent.AddNonSerializedListener(this, _ => RaiseAll());
            CampaignEvents.HeroCreated.AddNonSerializedListener(this, (hero, born) => Raise(hero));
        }

        public override void SyncData(IDataStore dataStore) { }

        private static void RaiseAll()
        {
            try
            {
                int raised = 0;
                foreach (var hero in Hero.AllAliveHeroes)
                    if (Raise(hero)) raised++;
                if (raised > 0) ModLog.Info("skill floors: " + raised + " Dawi Zharr lords and wanderers given Athletics, Gunpowder and One-Handed " + Floor + ", lords Engineering " + LordEngineering);
            }
            catch (Exception e)
            {
                ModLog.Error("skill floors: raise all: " + e.Message);
            }
        }

        private static bool Raise(Hero hero)
        {
            try
            {
                if (hero == null || hero == Hero.MainHero || hero.IsChild || hero.Culture?.StringId != CultureGaps.CultureId) return false;
                if (!hero.IsLord && !hero.IsWanderer) return false;
                var gunpowder = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<SkillObject>("Gunpowder");
                bool changed = false;
                foreach (var skill in new[] { DefaultSkills.Athletics, DefaultSkills.OneHanded, gunpowder })
                {
                    if (skill == null || hero.GetSkillValue(skill) >= Floor) continue;
                    hero.SetSkillValue(skill, Floor);
                    changed = true;
                }
                if (hero.IsLord && hero.GetSkillValue(DefaultSkills.Engineering) < LordEngineering)
                {
                    hero.SetSkillValue(DefaultSkills.Engineering, LordEngineering);
                    changed = true;
                }
                return changed;
            }
            catch (Exception e)
            {
                ModLog.Error("skill floors: " + e.Message);
                return false;
            }
        }
    }
}
