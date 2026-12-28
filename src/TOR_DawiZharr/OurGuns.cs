// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Linq;
using TOR_Core.BattleMechanics.Artillery;

namespace TOR_DawiZharr
{
    /// <summary>What there is to know of one of our three great guns. Not here: its shot (Artillery.cs, Shells) and its full crew, which
    /// is the number of places in its prefab (CrewStrength.cs).</summary>
    internal sealed class GunSpec
    {
        public string Name;      // how the gun's DisplayName ends (Prefabs/dz_artillery.xml)
        public string ItemId;
        public string Ability;   // the item's prefab: the ability template that places it
        public int MinCrew;      // fewer men do not load it (CrewStrength.cs)
        public int Places;       // war machine places it takes (GunPlaces.cs)
        public int Shards, Gold; // the Forge's price in Blackshard and denars (the gold is the item's value, dz_artillery.xml)
        public int Rank;         // Standing the Forge asks for
    }

    /// <summary>
    /// One table of our great guns (design review 2026-12-24, 3.6): names, items, prices and rules stood in ten files. Of tells ours from
    /// TOR's in battle. No action names or other engine lookups in here: it is read while modules load.
    /// </summary>
    internal static class OurGuns
    {
        public static readonly GunSpec Magma = new()
        {
            Name = "Magma Cannon", ItemId = "tor_cd_artillery_cannon_001", Ability = "DZCannonSpawner",
            MinCrew = 2, Places = 1, Shards = DzSettings.MagmaCannonBlackshard, Gold = DzSettings.MagmaCannonDenars, Rank = 1,
        };

        public static readonly GunSpec Deathshrieker = new()
        {
            Name = "Deathshrieker Rocket Launcher", ItemId = "tor_cd_artillery_deathshrieker_001", Ability = "DZDeathshriekerSpawner",
            MinCrew = 2, Places = 1, Shards = DzSettings.DeathshriekerBlackshard, Gold = DzSettings.DeathshriekerDenars, Rank = 2,
        };

        public static readonly GunSpec Dreadquake = new()
        {
            Name = "Dreadquake Mortar", ItemId = "tor_cd_artillery_mortar_001", Ability = "DZDreadquakeMortarSpawner",
            MinCrew = 3, Places = 2, Shards = DzSettings.DreadquakeBlackshard, Gold = DzSettings.DreadquakeDenars, Rank = 3,
        };

        /// <summary>Tiers 1, 2 and 3 (Anders 2026-12-23). Below the three, which must exist first.</summary>
        public static readonly GunSpec[] All = { Magma, Deathshrieker, Dreadquake };

        public static GunSpec Of(ArtilleryRangedSiegeWeapon gun) =>
            gun?.DisplayName == null ? null : All.FirstOrDefault(g => gun.DisplayName.EndsWith(g.Name));

        public static GunSpec OfItem(string id) => All.FirstOrDefault(g => g.ItemId == id);

        public static GunSpec OfAbility(string id) => All.FirstOrDefault(g => g.Ability == id);
    }
}
