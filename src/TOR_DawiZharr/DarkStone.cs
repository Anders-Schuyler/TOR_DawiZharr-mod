// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Black stone in the Dawi-Zharr fiefs (Anders 2026-12-12: "switch the settlement and castle scenes to dawi scenes
    /// from greenskin ones. if possible tint any grey stone to black stone"). Our towns and castle use TOR's dwarf hold
    /// and dwarf castle scenes (dz_settlements.xslt), which are TOR's and which we cannot edit; so when a mission opens
    /// in one of those scenes at one of our fiefs (a walk round town, a fight in the streets, a siege), every mesh whose
    /// material name reads as stone is darkened through its mesh colour, which the game multiplies into the texture.
    /// A stop-gap, as any runtime tint is: a standalone copy of the scenes with our own black-stone materials would
    /// show the same in every view. The first such mission logs the material names it found, tinted and not, so the
    /// word lists can be checked against what the scenes really use.
    /// </summary>
    internal sealed class DarkStoneMissionLogic : MissionLogic
    {
        private static readonly HashSet<string> Fiefs = new() { "town_RE1", "town_RE2", "castle_RE1" };
        private static readonly string[] Scenes = { "TOR_dwarf_karak_001", "TOR_dwarf_castle_001" };
        // material names that read as built stone; wood, metal, cloth, plants and the ground stay as they are
        private static readonly string[] Stone = { "stone", "brick", "wall", "masonry", "cobble", "granite", "slab",
                                                   "pillar", "column", "statue", "stair", "arch", "rock", "cliff" };
        private static readonly string[] NotStone = { "wood", "plank", "metal", "iron", "gold", "brass", "cloth", "banner",
                                                      "fabric", "leaf", "grass", "tree", "plant", "moss", "water",
                                                      "glass", "fire", "lava", "rope", "terrain" };
        // ARGB multiplier on the texture: near-black with a trace of warmth, so carving still reads
        private const uint Black = 0xFF2E2A28;
        private static bool _logged;

        public override void AfterStart()
        {
            try
            {
                var scene = Mission.Scene;
                if (scene == null || Campaign.Current == null) return;
                var name = Mission.SceneName ?? "";
                if (!Scenes.Any(s => name.StartsWith(s, StringComparison.OrdinalIgnoreCase))) return;
                var settlement = Settlement.CurrentSettlement ?? PlayerEncounter.EncounterSettlement;
                if (settlement == null || !Fiefs.Contains(settlement.StringId)) return;

                var entities = new List<GameEntity>();
                scene.GetEntities(ref entities);
                var seen = new Dictionary<string, (int Count, bool Tinted)>();
                int tinted = 0;
                foreach (var entity in entities)
                {
                    if (entity == null) continue;
                    var count = entity.MultiMeshComponentCount;
                    for (int m = 0; m < count; m++)
                    {
                        var meta = entity.GetMetaMesh(m);
                        if (meta == null) continue;
                        for (int i = 0; i < meta.MeshCount; i++)
                        {
                            var mesh = meta.GetMeshAtIndex(i);
                            var material = mesh?.GetMaterial()?.Name;
                            if (material == null) continue;
                            var lower = material.ToLowerInvariant();
                            bool stone = Stone.Any(lower.Contains) && !NotStone.Any(lower.Contains);
                            if (stone)
                            {
                                mesh.Color = Black;
                                tinted++;
                            }
                            seen.TryGetValue(material, out var s);
                            seen[material] = (s.Count + 1, stone);
                        }
                    }
                }
                ModLog.Info("dark stone: " + settlement.StringId + " (" + name + "): " + tinted + " stone meshes darkened, "
                            + entities.Count + " entities");
                if (!_logged)
                {
                    _logged = true;
                    ModLog.Info("dark stone: darkened: " + string.Join(", ", seen.Where(kv => kv.Value.Tinted)
                        .OrderByDescending(kv => kv.Value.Count).Take(40).Select(kv => kv.Key + " " + kv.Value.Count)));
                    ModLog.Info("dark stone: left as they are: " + string.Join(", ", seen.Where(kv => !kv.Value.Tinted)
                        .OrderByDescending(kv => kv.Value.Count).Take(60).Select(kv => kv.Key + " " + kv.Value.Count)));
                }
            }
            catch (Exception e)
            {
                ModLog.Error("dark stone: " + e.Message);
            }
        }
    }
}
