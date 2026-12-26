// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using TaleWorlds.Engine;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Dawi-Zharr clan emblems (Anders 2026-12-02; original designs, tools/oneoff/make_clan_emblems.py). Banner
    /// icons are cells of a 4x4 texture atlas held by a material, looked up by name. Ours is the material
    /// dz_banner_icons in TOR_DawiZharr_Assets, made in the Modding Kit (2026-12-03): cells 0-2 are icons
    /// 17661-17663 (dz_banner_icons.xml). Three runtime tries (TOR's material with our texture, copies of it with a
    /// file texture and with raw pixels, 2026-12-02/03) were all drawn blank: the banner shader takes no texture made
    /// at runtime.
    /// The editor saved the material's alpha test as 0.002 (its field reads 0-255) without the alpha_test shader
    /// flag; TOR's banner materials have 0.498 and the flag, which cut the empty part of each cell away. FixMaterial
    /// sets both at load, so a wrong value in the package needs no second editor session.
    /// The banners and colours themselves are data (dz_clans.xml, dz_kingdoms.xml): Legion white torch on red, Warhost
    /// gold skull on blue, Disciples and kingdom white skull and cauldron on charcoal, its flames and bolts orange (a
    /// second layer, icon 17664; Anders 2026-12-03).
    /// </summary>
    internal static class BannerIcons
    {
        public const string MaterialName = "dz_banner_icons";
        private const float AlphaTest = 0.4980392f; // TOR's dwarf_banners_4 and the game's custom_banner_icons_01

        private static bool _done; // the shared material keeps it for the session (log 2026-12-25: 0.498 before the second run)

        /// <summary>Gives our banner material TOR's alpha settings. Called once the engine is up (main menu).</summary>
        public static void FixMaterial()
        {
            if (_done) return;
            try
            {
                var material = Material.GetFromResource(MaterialName);
                if (material == null)
                {
                    ModLog.Error("banner icons: material " + MaterialName + " not found: is TOR_DawiZharr_Assets enabled?");
                    return;
                }
                _done = true;
                var before = material.GetAlphaTestValue();
                material.SetAlphaTestValue(AlphaTest);
                material.AddMaterialShaderFlag("alpha_test", true);
                ModLog.Info("banner icons: " + MaterialName + " alpha test " + before.ToString("0.000") + " -> "
                    + material.GetAlphaTestValue().ToString("0.000") + ", blend " + material.GetAlphaBlendMode()
                    + ", clan emblems 17661-17663");
            }
            catch (System.Exception e)
            {
                ModLog.Error("banner icons: " + e);
            }
        }
    }
}
