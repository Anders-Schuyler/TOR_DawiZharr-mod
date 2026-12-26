// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.IO;
using TaleWorlds.Engine;
using TaleWorlds.ModuleManager;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Keeps the tusks and the braids' gold and silver bands their own colour. The face generator tints every part
    /// of a beard mesh with the hair colour (the mesh factor colour), so the tusks went black with black hair
    /// (Anders's screenshot, 2026-12-07). The game's standard shader multiplies by that colour unless the material
    /// has the use_double_colormap_with_mask_texture flag; then it tints only where its second diffuse texture
    /// (slot 1) is red or green (Shaders/Sources/standart.rsh, the colormap_mask lerps). TOR's sculpted beards'
    /// metal uses that flag with a mask for the same reason. This gives dz_tusk and dz_beard_rings the flag and a
    /// black mask (Textures/beards/dz_no_tint_mask.png): no tint anywhere. The flag combinations match TOR's
    /// dwarf_beard_001 (dz_tusk's shader) and dwarf_beard_metal_001 (dz_beard_rings' shader), so the game has the
    /// shader variants. dz_horn (the horned hairs' horns, 2026-12-14) is set up as dz_tusk. Material.GetFromResource gives the shared material, as in BannerIcons.cs. The braids
    /// (dz_braid) keep the tint on purpose.
    /// </summary>
    internal static class UntintedBeardParts
    {
        private static readonly string[] Materials = { "dz_tusk", "dz_beard_rings", "dz_horn" };
        private const string Flag = "use_double_colormap_with_mask_texture";
        private const string TextureFolder = "Textures/beards/";
        private const string Mask = "dz_no_tint_mask.png";

        // Loaded once per session and kept. Apply runs each time the main menu comes back; loading the mask again each
        // time left the old texture to the garbage collector, whose finalizer released a native texture the
        // materials had dropped: an access violation in NativeObject.Finalize while a save loaded (2026-12-20, after
        // leaving character creation for the menu).
        private static Texture _mask;
        private static bool _done; // the shared materials keep it for the session (log 2026-12-25: flags and slot still set)

        public static void Apply()
        {
            if (_done) return;
            try
            {
                var folder = ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + TextureFolder;
                if (!File.Exists(System.IO.Path.Combine(folder, Mask)))
                {
                    ModLog.Error("untinted beard parts: " + TextureFolder + Mask + " missing");
                    return;
                }
                var mask = _mask ?? (_mask = Texture.LoadTextureFromPath(Mask, folder));
                if (mask == null)
                {
                    ModLog.Error("untinted beard parts: could not load " + Mask);
                    return;
                }
                _done = true;
                foreach (var name in Materials)
                {
                    var material = Material.GetFromResource(name);
                    if (material == null)
                    {
                        ModLog.Error("untinted beard parts: material " + name + " not found");
                        continue;
                    }
                    material.SetTextureAtSlot(1, mask);
                    material.AddMaterialShaderFlag(Flag, true);
                    ModLog.Info("untinted beard parts: " + name + " flags " + material.GetShaderFlags().ToString("X")
                                + ", slot 1 " + (material.GetTextureWithSlot(1)?.Name ?? "none"));
                }
            }
            catch (Exception e)
            {
                ModLog.Error("untinted beard parts: " + e.Message);
            }
        }
    }
}
