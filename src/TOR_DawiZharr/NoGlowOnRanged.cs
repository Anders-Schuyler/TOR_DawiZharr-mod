// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using TaleWorlds.Engine;

namespace TOR_DawiZharr
{
    /// <summary>
    /// No self-illumination on weapons that shoot or are thrown (Anders 2026-12-23 to 25: the Fireglaives white balls of light in
    /// battle, a green one at Zhatan's hip where the bombs hang). The light is the material's glow texture (slot 1) times a huge
    /// number: with that texture alone drawn 300 times too strong, its stray specks at the small blade's tip lie where his picture
    /// of the 25th shows a white dot. The strength (the mesh's Vector Argument w) is 4 in the package on every level and still 4
    /// as the agent is built (log), so it changes afterwards. Of our carried things that glow, the ranged ones glared and no melee
    /// one was seen to; what the engine puts there is not known. Without the shader flag the texture is not read at all. The
    /// coals keep their painted colours. The materials' flags are then those of dz_fireglaive_mk2_a, so the shader variant exists.
    /// RULE: a ranged or thrown weapon gets no material with self_illumination. To do in the Modding Kit: untick it on these two.
    /// </summary>
    internal static class NoGlowOnRanged
    {
        private static readonly string[] Materials = { "dz_fireglaive_mk3", "dz_bombs" };
        private const string Flag = "self_illumination";
        private static bool _done; // the shared material keeps it for the session

        public static void Apply()
        {
            if (_done) return;
            _done = true;
            foreach (var name in Materials)
            {
                try
                {
                    var material = Material.GetFromResource(name);
                    if (material == null)
                    {
                        ModLog.Error("no glow on ranged weapons: material " + name + " not found");
                        continue;
                    }
                    var before = material.GetShaderFlags();
                    material.RemoveMaterialShaderFlag(Flag);
                    var after = material.GetShaderFlags();
                    var line = "no glow on ranged weapons: " + name + " flags " + before.ToString("X") + " -> " + after.ToString("X");
                    if (after == before) ModLog.Error(line + ", unchanged: it will glare");
                    else ModLog.Info(line);
                }
                catch (Exception e)
                {
                    ModLog.Error("no glow on ranged weapons: " + name + ": " + e.Message);
                }
            }
        }
    }
}
