// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Orc raider camps that are always active (Anders 2026-12-18: "turn hideout greenskin 67 as always active", "and
    /// 66"; backlog "More orc raider camps"). The game keeps only some hideouts filled at a time; these two, TOR's Orc
    /// Raiders camps inside the Dawi Zharr lands (66 by the Thousand Woes, 67 on the west edge by Talabec Spring), are
    /// refilled whenever they are empty, so the beachhead always has orcs to fight and prisoners to enslave.
    /// - Daily: a kept camp with too few bandit parties to count as infested is filled up with the game's own
    ///   BanditSpawnCampaignBehavior.AddBanditToHideout and the camp clan's default party template (TOR's
    ///   greenskin_bandit_template), as the game fills a new hideout. Bandits then roam around it by the game's rules.
    /// - After a camp is cleared it stays empty for RefillDays, so clearing it is worth something.
    /// - Nothing is patched; if the game's method is missing (another game version) the behaviour logs once and does
    ///   nothing.
    /// </summary>
    internal sealed class KeptCampsBehavior : CampaignBehaviorBase
    {
        public static readonly string[] CampIds = { "hideout_greenskin_66", "hideout_greenskin_67" };
        public const double RefillDays = 3;
        private const int MaxPartiesPerFill = 4;

        private static readonly MethodInfo AddBanditToHideout =
            AccessTools.Method(typeof(BanditSpawnCampaignBehavior), "AddBanditToHideout");

        // Last day each camp was seen infested, by index in CampIds; saved.
        private double[] _lastInfested = new double[CampIds.Length];
        private bool _warned;

        public override void RegisterEvents()
        {
            // Daily only: at session launch a new game has not placed its hideouts yet.
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);
        }

        public override void SyncData(IDataStore dataStore)
        {
            for (int i = 0; i < CampIds.Length; i++)
            {
                double d = _lastInfested[i];
                dataStore.SyncData("dz_kept_camp_" + CampIds[i], ref d);
                _lastInfested[i] = d;
            }
        }

        private void Daily()
        {
            try
            {
                var spawner = Campaign.Current?.GetCampaignBehavior<BanditSpawnCampaignBehavior>();
                if (spawner == null || AddBanditToHideout == null)
                {
                    if (!_warned) { _warned = true; ModLog.Info("kept camps: the game's AddBanditToHideout was not found; camps are not refilled"); }
                    return;
                }
                double today = CampaignTime.Now.ToDays;
                for (int i = 0; i < CampIds.Length; i++)
                {
                    var settlement = MBObjectManager.Instance.GetObject<Settlement>(CampIds[i]);
                    var hideout = settlement?.Hideout;
                    if (hideout == null) continue;
                    if (hideout.IsInfested) { _lastInfested[i] = today; continue; }
                    // Cleared recently (it was infested within RefillDays): leave it empty a while.
                    if (_lastInfested[i] > 0 && today - _lastInfested[i] < RefillDays) continue;
                    if (MobileParty.MainParty?.CurrentSettlement == settlement) continue;
                    Fill(spawner, settlement, hideout);
                    if (hideout.IsInfested) _lastInfested[i] = today;
                }
            }
            catch (Exception e)
            {
                ModLog.Info("kept camps: " + e.Message);
            }
        }

        private static void Fill(BanditSpawnCampaignBehavior spawner, Settlement settlement, Hideout hideout)
        {
            Clan clan = null;
            foreach (var c in Clan.BanditFactions)
                if (c.Culture == settlement.Culture) { clan = c; break; }
            if (clan?.DefaultPartyTemplate == null) return;
            int added = 0;
            while (!hideout.IsInfested && added < MaxPartiesPerFill)
            {
                AddBanditToHideout.Invoke(spawner, new object[] { hideout, clan.DefaultPartyTemplate, false });
                added++;
            }
            if (added > 0) ModLog.Info($"kept camps: {settlement.StringId} filled with {added} {clan.StringId} parties");
        }
    }
}
