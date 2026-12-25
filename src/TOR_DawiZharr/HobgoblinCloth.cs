// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.IO;
using TaleWorlds.Engine;
using TaleWorlds.ModuleManager;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The hobgoblins' cloth was black in the shade (Anders 2026-12-22, archers and Wolf Raiders in custom battle), though
    /// its texture is tan and blue and its sunlit edges showed that. The shader takes a material's ambient light from the
    /// blue channel of its specular map (Shaders/Sources/standart.rsh, compute_occlusion_factors), and these are the
    /// only clothes of ours that borrow Native's specular and normal maps; the pointed hood, with maps of its own and
    /// otherwise the same settings, was lit. So each material gets its own small specular map from
    /// Textures/hobgoblin_cloth (tools/oneoff/hob_cloth_specular.py), and Native's normal map again if the slot is empty.
    /// The log says what the slots held before: that is how to tell whether Native's maps were missing.
    /// Material.GetFromResource gives the shared material, as in UntintedBeardParts.cs.
    /// </summary>
    internal static class HobgoblinCloth
    {
        // our material, the Native texture set it borrows
        private static readonly (string Material, string Maps)[] Materials =
        {
            ("dz_hob_bandit_1", "bandit_1"), ("dz_hob_bandit_1_layer", "bandit_1"),
            ("dz_hob_khuzait_belt_leather", "khuzait_belt_leather"), ("dz_hob_khuzait_leather_armor", "khuzait_leather_armor"),
            ("dz_hob_khuzait_helmet", "khuzait_helmet"), ("dz_hob_khuzait_helmet_fur", "khuzait_helmet"),
            ("dz_hob_leather_lamellar_armor", "leather_lamellar_armor"), ("dz_hob_metal_lamellar_armor", "metal_lamellar_armor"),
            ("dz_hob_khuzait_leather_plate", "khuzait_leather_plate"), ("dz_hob_khuzait_sturdy_armor", "khuzait_sturdy_armor"),
            ("dz_hob_brass_lamellar", "brass_lamellar"), ("dz_hob_plated_leather_armor_set", "plated_leather_armor_set"),
            ("dz_hob_aserai_plated_skirt", "aserai_plated_skirt"), ("dz_hob_khuzait_heavy_armor", "khuzait_heavy_armor"),
        };
        private const string TextureFolder = "Textures/hobgoblin_cloth/";
        private const int NormalSlot = 2, SpecularSlot = 4;

        // kept for the whole session: see UntintedBeardParts on what the garbage collector does to dropped textures
        private static readonly System.Collections.Generic.Dictionary<string, Texture> Maps = new();
        private static readonly System.Collections.Generic.List<Texture> Before = new();
        private static bool _done;

        public static void Apply()
        {
            if (_done) return;
            _done = true;
            int fixedUp = 0;
            var folder = ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + TextureFolder;
            foreach (var (name, maps) in Materials)
            {
                try
                {
                    var material = Material.GetFromResource(name);
                    if (material == null)
                    {
                        ModLog.Error("hobgoblin cloth: material " + name + " not found");
                        continue;
                    }
                    var specular = material.GetTextureWithSlot(SpecularSlot);
                    var normal = material.GetTextureWithSlot(NormalSlot);
                    ModLog.Info("hobgoblin cloth: " + name + " had specular " + Describe(specular) + ", normal " + Describe(normal));
                    if (specular != null) Before.Add(specular);
                    if (normal != null) Before.Add(normal);

                    if (!Maps.TryGetValue(maps, out var own))
                    {
                        var file = "dz_hob_" + maps + "_s.png";
                        own = File.Exists(System.IO.Path.Combine(folder, file)) ? Texture.LoadTextureFromPath(file, folder) : null;
                        if (own == null) ModLog.Error("hobgoblin cloth: " + TextureFolder + file + " missing");
                        else Maps[maps] = own;
                    }
                    if (own != null)
                    {
                        material.SetTextureAtSlot(SpecularSlot, own);
                        fixedUp++;
                    }
                    if (normal == null)
                    {
                        var native = Texture.CheckAndGetFromResource(maps + "_n");
                        if (native == null) ModLog.Error("hobgoblin cloth: " + maps + "_n not found for " + name);
                        else
                        {
                            Before.Add(native);
                            material.SetTextureAtSlot(NormalSlot, native);
                        }
                    }
                }
                catch (Exception e)
                {
                    ModLog.Error("hobgoblin cloth: " + name + ": " + e.Message);
                }
            }
            ModLog.Info("hobgoblin cloth: " + fixedUp + " of " + Materials.Length + " materials have their own specular map");
        }

        private static string Describe(Texture t) => t == null ? "none" : t.Name + " (" + t.Width + (t.IsLoaded() ? ", loaded)" : ", not loaded)");
    }
}
