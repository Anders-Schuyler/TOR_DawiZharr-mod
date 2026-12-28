// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Localization;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Blackshard, the Dawi-Zharr culture resource (phase 5 step 3, docs/PHASE5.md). Earned from prisoners handed to
    /// the Forge (TaskmasterBehavior), the player's mines (Holdings), a hireling's share (CultureGaps), career passives
    /// and TOR's generic gains (level-ups, issues, hideouts). Spent at the Forge (Black Orcs, Engineer Novices,
    /// thralls, war machines, the shop), on Daemonbinding, and since 2026-12-10 once per troop promoted into the elite
    /// lines (ResourceCost UpgradeCost in dz_extendedunitproperties.xml; TOR's party screen charges it and blocks the
    /// promotion without enough). The daily upkeep and its unpaid-upkeep morale penalty were removed that day,
    /// and since 2026-12-24 only the Iron Daemon and the Daemon's Tongue have both again (MachineCampaign.cs).
    /// </summary>
    internal static class Blackshard
    {
        public static string Id => CultureGaps.CultureResource.ResourceId;

        /// <summary>The one price of Blackshard, in denars (Anders 2026-12-24: "blackshard iron should have a single price"). Whatever turns
        /// denars or goods into Blackshard is worked out from it: the Daemonsmiths' spells, the furnaces' armour, the Blackshard on the
        /// Forge's wares. It is TOR's own rate: its greenskin quartermaster sells the player's culture resource at 100 denars and counts
        /// goods as GearWorth does (TeefBehavior, GoldExchange 100 and ItemExchange 400). What the Forge asks in Blackshard for troops, guns,
        /// machines, daemons and promotions is a cost of its own, no exchange. Never pay out denars at this rate: a captive gives
        /// Blackshard worth five to eight times his ransom.</summary>
        public static int Denars => DzSettings.BlackshardDenars;

        /// <summary>Denars of worth in arms and armour that count as one Blackshard. Gear counts a quarter of its worth, what a town pays a
        /// leader with about 100 Trade for it (TORTradeItemPriceFactorModel; without Trade about a seventh).</summary>
        public static int GearWorth => 4 * Denars;

        // Blackshard per prisoner by troop tier (0 to 7+): the stronger the captive, the more the furnaces yield.
        private static int[] YieldByTier => DzSettings.PrisonerBlackshardByTier;

        // Bonus by race (Anders 2026-12-10): the Dawi of the west (TOR's dwarf race, not our own dawi_zharr race) give half
        // again as much, orcs a quarter more; rounded up.
        private static float OrcFactor => DzSettings.PrisonerOrcFactor;
        private static float DawiFactor => DzSettings.PrisonerDawiFactor;
        private static int _orcRace = -1, _dwarfRace = -1;

        public static int YieldFor(CharacterObject prisoner)
        {
            if (prisoner == null || prisoner.IsHero) return 0;
            int yield = YieldByTier[Math.Max(0, Math.Min(prisoner.Tier, YieldByTier.Length - 1))];
            if (_orcRace < 0)
            {
                _orcRace = FaceGen.GetRaceOrDefault("orc");
                _dwarfRace = FaceGen.GetRaceOrDefault("dwarf");
            }
            if (_orcRace > 0 && prisoner.Race == _orcRace) return (int)Math.Ceiling(yield * OrcFactor);
            if (_dwarfRace > 0 && prisoner.Race == _dwarfRace) return (int)Math.Ceiling(yield * DawiFactor);
            return yield;
        }

        public static int Balance(Hero hero) => hero == null ? 0 : (int)hero.GetCustomResourceValue(Id);

        /// <param name="source">Where it came from or went (LedgerBehavior.From... and To...), for Hashut's Ledger.</param>
        public static void Add(Hero hero, int amount, string source = null)
        {
            if (hero == null || amount == 0) return;
            hero.AddCustomResource(Id, amount);
            if (hero == Hero.MainHero) LedgerBehavior.Shards(amount, source);
        }
    }
}
