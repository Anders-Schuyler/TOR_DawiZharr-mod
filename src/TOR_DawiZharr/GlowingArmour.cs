// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// A backup for glowing armour (2026-12-05: the molten Infernal Guard helmet, dz_infernal_helm_molten_001). The
    /// game's shader makes a material with the self_illumination flag glow with its DiffuseMap2 colour times the
    /// mesh's Vector Argument w, flickering by x, y, z (Shaders/Sources/standart.rsh, apply_self_illumination). The
    /// Vector Argument is set per mesh in the Modding Kit (docs/MODDING_KIT.md), but whether the game keeps it on an
    /// armour piece built onto an agent is untested. So in battle, any mesh with one of these materials whose glow
    /// strength (w) is below the value here gets the values below. The editor's 2 did not read as hot in daylight
    /// (Anders's screenshots, 2026-12-07), so the value here is a floor, not only a backup. Only missions: the
    /// inventory and party screens show what the editor set.
    /// </summary>
    internal sealed class GlowingArmourMissionLogic : MissionLogic
    {
        // the blades painted as embers and white-hot: the heat is in the paint, so their strengths lie closer together
        private const string TierBlades = "dz_molten_weapons";

        // material, Vector Argument (flicker randomness, flicker speed, flicker power, glow strength)
        private static readonly Dictionary<string, (float X, float Y, float Z, float W)> Glow = new()
        {
            // its glow map is at 0.35 strength (MoltenMaskGlow.cs), so 6 is about 2: the full 6 glared (Anders 2026-12-24)
            ["dz_infernal_helm_molten_001"] = (0f, 0f, 0f, 6f),
            // the Blazing Beards' glowing beards (2026-12-09, build_blazing_beards.py): a flicker like embers
            // (the shader multiplies w by |sin| * 0.6 * power, so about 0.6 w on average)
            ["dz_blazing_dwarf_beard_001"] = (1f, 0.8f, 1.6f, 4f),
            ["dz_blazing_dwarf_longbeard_beard_001"] = (1f, 0.8f, 1.6f, 4f),
            // the molten axe heads (2026-12-12, build_molten_axes.py) of the burning weapons: a slow pulse like
            // cooling metal; on the weapon's own entity, not the skeleton (GlowWeapons)
            ["dz_molten_axe_head_001"] = (0.3f, 0.5f, 0.6f, 4f),
            ["dz_molten_axe_head_002"] = (0.3f, 0.5f, 0.6f, 4f),
            // the ember and white-hot blades of build_molten_tiers.py (waiting for the publish; strength by tier: Fill)
            [TierBlades] = (0.3f, 0.5f, 0.6f, 3f),
            // the reworked Fireglaives' firing chamber (2026-12-22, build_fireglaive_mk3.py, waiting for the publish): the coals
            ["dz_fireglaive_mk3"] = (0.3f, 0.5f, 0.6f, 4f),
            // the clan leaders' glowing weapon heads (2026-12-21, build_dz_wargear.py): the Obsidian Axe, the Black Hammer
            ["dz_obsidian_axe_head_001"] = (0.3f, 0.5f, 0.6f, 4f),
            ["dz_hashut_hammer_head_001"] = (0.3f, 0.5f, 0.6f, 4f),
            // published 2026-12-22: the K'daai Fireborn's own body and axes (the haft and part of one head came out of the
            // editor without a strength), Drazhoath's Daemonspite Crucible, Astragoth's walker
            ["dz_kdaai_fireborn"] = (0f, 0f, 0f, 2f),
            ["dz_kdaai_axes"] = (0.3f, 0.5f, 0.6f, 4f),
            // built 2026-12-23, waiting for the publish: the Darkfire Pistol with the Black Hammer's shaft
            ["dz_darkfire_arms"] = (0.3f, 0.5f, 0.6f, 4f),
            ["dz_burning_sceptre_001"] = (0.3f, 0.5f, 0.6f, 4f),
            ["dz_astragoth_walker"] = (0f, 0f, 0f, 2f),
            // the artillery crew's coal tongs (2026-12-22, waiting for the publish): the coal
            ["dz_crew_tools"] = (0.3f, 0.5f, 0.6f, 4f),
            // the Naphtha and Blazing Bombs' core and fuse (waiting for the publish)
            ["dz_bombs"] = (0.3f, 0.5f, 0.6f, 4f),
        };

        // Materials that must not take the hair colour. The face generator sets a beard's mesh colour to the hair
        // colour and the shader multiplies the whole texture by it unless the material has a tint mask in slot 1,
        // which the glow map holds here (Shaders/Sources/standart.rsh). White keeps the embers their own colour.
        private static readonly HashSet<string> Untinted = new()
        {
            "dz_blazing_dwarf_beard_001", "dz_blazing_dwarf_longbeard_beard_001",
            // The hobgoblin hats (Anders 2026-12-18: "the hobgoblin hats looked wrong ingame ... remove any tinting
            // from them to help investigate"). Native's khuzait_helmet has a tint mask in slot 1
            // (use_double_colormap_with_mask_texture, khuzait_helmet_c) that limits the clan colours to the cloth;
            // our copies (hob_cloth_materials.py, colours painted in) have none, so the whole hat is multiplied by
            // the clan's colour. White on both colours shows the painted texture as it is. A test: if the hats look
            // right with this, the other dz_hob_ cloth materials need the same, or the materials a neutral mask.
            "dz_hob_khuzait_helmet", "dz_hob_khuzait_helmet_fur",
        };

        private int _filled;
        private int _capped;
        private readonly HashSet<string> _told = new();
        private int _untintLogged;
        private int _kept;
        private bool _loggedError;
        private bool _loggedWeaponError;
        // The burning weapons (dz_meleeweapons.xml, dz_crafting_pieces.xml) and how hot each glows. Anders 2026-12-22: "infernal
        // guard and higher troop weapons should have molten/burning blades with more intensity as they increase in tier": ember for
        // the Infernal Guard (level 36), molten for the Ironsworn (41), white-hot for the best (46). 0 = the material's own strength
        // (Glow). The Fireglaives' blades stay steel (Anders the same day); only their firing chamber glows.
        private const float Ember = 1.5f, Molten = 4f, White = 8f;
        private static readonly Dictionary<string, float> MoltenWeapons = new()
        {
            ["tor_cd_weapon_axe_guard_001"] = Ember, ["tor_cd_2h_weapon_bardiche_guard_001"] = Ember,
            ["tor_cd_weapon_gun_fireglaive_mk2_a"] = 0f, ["tor_cd_weapon_gun_fireglaive_mk2_b"] = 0f,
            ["tor_cd_weapon_gun_fireglaive_mk2_c"] = 0f,
            ["tor_cd_weapon_axe_ironsworn_001"] = Molten, ["tor_cd_weapon_axe_ironsworn_002"] = White,
            ["tor_cd_weapon_axe_blazing_001"] = Molten, ["tor_cd_weapon_axe_blazing_002"] = White,
            ["tor_cd_2h_weapon_bardiche_immortal_001"] = Ember, ["tor_cd_2h_weapon_bardiche_immortal_002"] = Molten,
            ["tor_cd_2h_weapon_bardiche_immortal_003"] = White,
            ["tor_cd_weapon_axe_kdaai_001"] = 0f, ["tor_cd_weapon_axe_kdaai_002"] = 0f, ["tor_cd_weapon_axe_kdaai_003"] = 0f,
            ["tor_cd_weapon_axe_kdaai_off_001"] = 0f, ["tor_cd_weapon_axe_kdaai_off_002"] = 0f,
            ["tor_cd_weapon_axe_kdaai_off_003"] = 0f,
            ["tor_cd_unique_daemonspite_crucible"] = 0f, ["tor_cd_unique_obsidian_axe"] = 0f, ["tor_cd_unique_black_hammer_of_hashut"] = 0f,
            [FlamethrowerMissionLogic.Thrower] = 0f,
            ["tor_cd_weapon_crew_tongs_001"] = 0f,
            ["tor_cd_naptha_bomb"] = 0f, ["tor_cd_blazing_bomb"] = 0f,
        };
        // the same axes burn hotter in a Manburner's hands
        private const string Manburner = "tor_cd_kdaai_manburner";

        public override void OnAgentBuild(Agent agent, TaleWorlds.Core.Banner banner)
        {
            try
            {
                if (agent == null || agent.IsMount) return; // the K'daai's minotaur body counts as no human
                try
                {
                    GlowWeapons(agent);
                }
                catch (System.Exception e)
                {
                    if (!_loggedWeaponError) ModLog.Error("glowing armour (weapons): " + e.Message);
                    _loggedWeaponError = true;
                }
                var skeleton = agent.AgentVisuals?.GetSkeleton();
                if (skeleton == null) return;
                foreach (var mesh in skeleton.GetAllMeshes())
                {
                    var name = mesh?.GetMaterial()?.Name;
                    if (name == null) continue;
                    if (name.EndsWith("(copy)")) name = name.Substring(0, name.Length - "(copy)".Length);
                    if (Untinted.Contains(name))
                    {
                        if (_untintLogged < 6 && name.StartsWith("dz_hob_"))
                        {
                            _untintLogged++;
                            ModLog.Info($"untinted {name} on {agent.Character?.StringId}: colours were {mesh.Color:X8}, {mesh.Color2:X8}");
                        }
                        mesh.Color = 0xFFFFFFFF;
                        mesh.Color2 = 0xFFFFFFFF;
                    }
                    if (!Glow.TryGetValue(name, out var g)) continue;
                    if (mesh.GetVectorArgument().w >= g.W)
                    {
                        _kept++;
                        continue;
                    }
                    mesh.SetVectorArgument(g.X, g.Y, g.Z, g.W);
                    _filled++;
                }
            }
            catch (System.Exception e)
            {
                if (!_loggedError) ModLog.Error("glowing armour: " + e.Message);
                _loggedError = true;
            }
        }

        /// <summary>By id, or as a copy: TOR gives an enchanted or daemon-bound weapon its old id with a number behind it.</summary>
        private static bool Burns(string id, out float heat)
        {
            if (MoltenWeapons.TryGetValue(id, out heat)) return true;
            if (!id.StartsWith("tor_cd_", System.StringComparison.Ordinal)) return false;
            foreach (var pair in MoltenWeapons)
                if (id.StartsWith(pair.Key, System.StringComparison.Ordinal))
                {
                    heat = pair.Value;
                    return true;
                }
            return false;
        }

        /// <summary>A weapon is an entity of its own, held or holstered, its meshes built from its crafting pieces.</summary>
        private void GlowWeapons(Agent agent)
        {
            // only our molten weapons, and only slots that hold one: asked for every slot of every agent, the engine read
            // protected memory for agents with no weapon entity there (2026-12-12, a town visit; townsfolk carry none)
            for (var slot = TaleWorlds.Core.EquipmentIndex.WeaponItemBeginSlot; slot < TaleWorlds.Core.EquipmentIndex.NumAllWeaponSlots; slot++)
            {
                var weapon = agent.Equipment[slot];
                var id = weapon.IsEmpty ? null : weapon.Item?.StringId;
                if (id == null || !Burns(id, out var heat)) continue;
                if (heat <= 0f && agent.Character?.StringId == Manburner) heat = White;
                var entity = agent.GetWeaponEntityFromEquipmentSlot(slot);
                if (!entity.IsValid) continue;
                // only as many meta meshes as the entity has: past the last one GetMetaMesh read freed memory (2026-12-12
                // playtest: "Attempted to read or write protected memory")
                var count = entity.MultiMeshComponentCount;
                for (int m = 0; m < count; m++)
                {
                    var meta = entity.GetMetaMesh(m);
                    if (meta == null) continue;
                    for (int i = 0; i < meta.MeshCount; i++) Fill(meta.GetMeshAtIndex(i), heat);
                }
            }
        }

        private void Fill(Mesh mesh, float heat)
        {
            var name = mesh?.GetMaterial()?.Name;
            if (name == null) return;
            if (name.EndsWith("(copy)")) name = name.Substring(0, name.Length - "(copy)".Length);
            if (!Glow.TryGetValue(name, out var g)) return;
            if (heat > 0f)
            {
                if (name == TierBlades) heat = heat >= White ? 5f : 3f;
                mesh.SetVectorArgument(g.X, g.Y, g.Z, heat); // its tier's strength, brighter or dimmer than the editor's
                _filled++;
                return;
            }
            var found = mesh.GetVectorArgument();
            if (_told.Add(name)) // the glare of 2026-12-23/24: what does the engine set on a carried weapon?
                ModLog.Info($"glowing armour: {name} came with {found.x:0.##}, {found.y:0.##}, {found.z:0.##}, {found.w:0.##}");
            // a floor and a ceiling: nothing of ours is made brighter than its value here
            if (found.w >= g.W && found.w <= g.W * 1.01f) { _kept++; return; }
            if (!(found.w < g.W)) _capped++;
            mesh.SetVectorArgument(g.X, g.Y, g.Z, g.W);
            _filled++;
        }

        protected override void OnEndMission()
        {
            if (_filled + _kept > 0)
                ModLog.Info("glowing armour: " + _kept + " meshes kept the editor's glow, " + _filled
                            + " got ours" + (_capped > 0 ? ", " + _capped + " of them were too bright" : ""));
        }
    }
}
