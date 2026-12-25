// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Tribute to the Tower, a late-game Blackshard sink (review 2026-12-10: mid-game Blackshard piles up against TOR's
    /// 5000 cap). Once a week the Forge's Taskmaster takes TributeShards: a clan in a Dawi-Zharr realm gains Influence,
    /// anyone else gains relation with the Dawi-Zharr ruler (the Tower remembers its friends).
    /// </summary>
    internal sealed class TowerTributeBehavior : CampaignBehaviorBase
    {
        public const int TributeShards = 250;
        public const int Influence = 25;
        public const int Relation = 5;
        private const float WeekDays = 7f;

        private float _lastTribute = -1000f;

        public override void RegisterEvents() =>
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);

        public override void SyncData(IDataStore dataStore) => dataStore.SyncData("_dzTowerTribute", ref _lastTribute);

        private static Kingdom DawiZharr => Kingdom.All.FirstOrDefault(k => k.StringId == Beachhead.KingdomId);

        private static bool InDawiZharrRealm =>
            Clan.PlayerClan?.Kingdom != null && Clan.PlayerClan.Kingdom.Culture?.StringId == CultureGaps.CultureId;

        private bool Ready => (float)CampaignTime.Now.ToDays - _lastTribute >= WeekDays;

        private void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddPlayerLine("dz_forge_tribute", TaskmasterBehavior.HubChoices, "dz_forge_tribute_done",
                "{=dz_forge_tribute}I bring tribute for the Tower: {DZ_TRIBUTE} Blackshard.",
                Offer, Pay, 299, Clickable, null);
            starter.AddDialogLine("dz_forge_tribute_done", "dz_forge_tribute_done", TaskmasterBehavior.HubReturn,
                "{=dz_forge_tribute_done}The Tower takes it. {DZ_TRIBUTE_RESULT}", null, null, 300, null);
        }

        private bool Offer()
        {
            MBTextManager.SetTextVariable("DZ_TRIBUTE", TributeShards);
            return Blackshard.Balance(Hero.MainHero) >= TributeShards / 2; // shown once it is within reach
        }

        private bool Clickable(out TextObject why)
        {
            why = null;
            if (!Ready)
            {
                int days = (int)Math.Ceiling(WeekDays - ((float)CampaignTime.Now.ToDays - _lastTribute));
                why = new TextObject("{=dz_forge_tribute_wait}The Tower took your last tribute; come back in {DAYS} days.").SetTextVariable("DAYS", days);
                return false;
            }
            if (Blackshard.Balance(Hero.MainHero) < TributeShards)
            {
                why = new TextObject("{=dz_forge_tribute_short}You need {N} Blackshard.").SetTextVariable("N", TributeShards);
                return false;
            }
            return true;
        }

        private void Pay()
        {
            try
            {
                if (!Ready || Blackshard.Balance(Hero.MainHero) < TributeShards) return;
                Blackshard.Add(Hero.MainHero, -TributeShards, LedgerBehavior.ToTower);
                _lastTribute = (float)CampaignTime.Now.ToDays;
                string result;
                if (InDawiZharrRealm)
                {
                    ChangeClanInfluenceAction.Apply(Clan.PlayerClan, Influence);
                    result = $"Your name is spoken in the Tower: +{Influence} influence.";
                }
                else
                {
                    var ruler = DawiZharr?.Leader;
                    if (ruler != null && ruler != Hero.MainHero) ChangeRelationAction.ApplyPlayerRelation(ruler, Relation, true, true);
                    result = ruler != null ? $"{ruler.Name} will hear of it." : "It will be remembered.";
                }
                MBTextManager.SetTextVariable("DZ_TRIBUTE_RESULT", result);
                ModLog.Info($"tower tribute: {TributeShards} Blackshard ({(InDawiZharrRealm ? "influence" : "relation")})");
            }
            catch (Exception e)
            {
                ModLog.Error("tower tribute: " + e.Message);
            }
        }
    }
}
