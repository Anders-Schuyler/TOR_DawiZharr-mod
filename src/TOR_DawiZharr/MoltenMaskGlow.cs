// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.IO;
using TaleWorlds.Engine;
using TaleWorlds.ModuleManager;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The molten mask burned out white in the encyclopedia (Anders 2026-12-24): its mesh glows at a steady 6 (Vector Argument w),
    /// where the molten blades' 4 pulses to 1.4 at most, and the game brightens a glow in dark rooms. Its glow map is given at 0.35
    /// of its strength, so it glows at about 2 everywhere, the menus included. To go once the mesh is published with 0, 0, 0, 2
    /// (GlowingArmour.cs then gets 2 as well).
    /// </summary>
    internal static class MoltenMaskGlow
    {
        private const string Name = "dz_infernal_helm_molten_001", Map = "dz_infernal_helm_molten_001_e.png";
        private const string TextureFolder = "Textures/weapons/";
        private const int GlowSlot = 1; // DiffuseMap2

        // loaded once and kept, with the one it replaces, for the reason in UntintedBeardParts.cs
        private static Texture _before, _map;

        public static void Apply()
        {
            if (_map != null) return;
            var folder = ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + TextureFolder;
            var material = Material.GetFromResource(Name);
            var map = File.Exists(System.IO.Path.Combine(folder, Map)) ? Texture.LoadTextureFromPath(Map, folder) : null;
            if (material == null || map == null)
            {
                ModLog.Error("molten mask glow: " + (material == null ? "material " + Name : TextureFolder + Map) + " missing");
                return;
            }
            _map = map;
            _before = material.GetTextureWithSlot(GlowSlot);
            material.SetTextureAtSlot(GlowSlot, map);
            ModLog.Info("molten mask glow: had " + (_before?.Name ?? "none") + ", now " + (material.GetTextureWithSlot(GlowSlot)?.Name ?? "none"));
        }
    }
}
