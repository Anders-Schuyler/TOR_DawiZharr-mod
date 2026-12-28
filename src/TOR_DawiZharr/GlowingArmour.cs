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
    /// By the light since 2026-12-28 (Anders: "Yes, make them glow"): the strengths below are what he settled in battles at dusk, and by day
    /// they added next to nothing to the picture; Lit multiplies them by KdaaiBody.Daylight and the setting GearGlow. "dz.gear_glow PERCENT"
    /// in the console tries another strength in a running battle (cheats on).
    /// </summary>
    internal sealed class GlowingArmourMissionLogic : MissionLogic
    {
        // the blades painted as embers and white-hot: the heat is in the paint, so their strengths lie closer together
        private const string TierBlades = "dz_molten_weapons";

        // material, Vector Argument (flicker randomness, flicker speed, flicker power, glow strength)
        private static readonly Dictionary<string, (float X, float Y, float Z, float W)> Glow = new()
        {
            // 6 burned out white (Anders 2026-12-24), 1 did not glow at all in a battle at dusk (2026-12-26); 2 is what he saw on
            // Drazhoath's guard the same day: it glows and its pattern can be read
            ["dz_infernal_helm_molten_001"] = (0f, 0f, 0f, 2f),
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
            // the Bull Centaurs' heads (heat_centaur_blades.py, Anders 2026-12-28); painted like the blades above, so 3, 4 and 5 by tier
            ["dz_centaur_axe_head_001"] = (0.3f, 0.5f, 0.6f, 3f),
            ["dz_centaur_great_axe_head_001"] = (0.3f, 0.5f, 0.6f, 4f),
            ["dz_centaur_halberd_head_001"] = (0.3f, 0.5f, 0.6f, 5f),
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
            // steady since 2026-12-28: the flicker left a quarter of the 4, and at noon the coal looked painted (Anders' picture)
            ["dz_crew_tools"] = (0f, 0f, 0f, 2f),
            // not the Fireglaives (dz_fireglaive_mk3) and the hand bombs (dz_bombs): ranged and thrown weapons get no material with self_illumination (balls of light)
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

        private const string KdaaiMaterial = "dz_kdaai_fireborn";

        private static bool IsBody(TaleWorlds.Library.Vec3 found, Agent agent) =>
            found.z == 0f && System.Math.Abs(found.w - KdaaiBody.Heat(agent.Character?.StringId)) < 0.01f + found.w * 0.001f;

        private static float? _tried;       // dz.gear_glow in percent, until the battle ends
        private float _light = 1f;          // read once a man: every one of his meshes gets the same

        private static float Factor => (_tried ?? DzSettings.GearGlow) / 100f * KdaaiBody.Daylight;

        private static bool Near(float found, float wanted) => System.Math.Abs(found - wanted) < 0.01f + System.Math.Abs(wanted) * 0.001f;

        /// <summary>Tries another strength for every glowing thing but the K'daai's bodies on the field, till the battle's end.</summary>
        [TaleWorlds.Library.CommandLineFunctionality.CommandLineArgumentFunction("gear_glow", "dz")]
        public static string TryGlow(List<string> args)
        {
            if (TaleWorlds.Core.Game.Current == null || !TaleWorlds.Core.Game.Current.CheatMode) return "Cheat mode is off.";
            if (args == null || args.Count != 1 || !float.TryParse(args[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float percent)
                || !(percent >= 0f && percent <= 1000f))
                return "Usage: dz.gear_glow PERCENT (0 to 1000, normal is " + DzSettings.GearGlow.ToString("0") + ").";
            var logic = Mission.Current?.GetMissionBehavior<GlowingArmourMissionLogic>();
            if (logic == null) return "Only in a battle.";
            _tried = percent;
            int before = logic._filled;
            foreach (var agent in Mission.Current.Agents)
                if (agent.IsActive()) logic.Light(agent);
            string text = (logic._filled - before) + " meshes glow at " + percent.ToString("0") + "% now, " + Factor.ToString("0.0") + " times their strength at dusk";
            ModLog.Info("gear glow: " + text);
            return text + ".";
        }

        private int _bodies;
        private string _heat;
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
        // (Glow). The Fireglaives stay steel (Anders the same day) and do not glow at all (self_illumination off in the Modding Kit, 2026-12-26).
        private const float Ember = 1.5f, Molten = 4f, White = 8f;
        private static readonly Dictionary<string, float> MoltenWeapons = new()
        {
            ["tor_cd_weapon_axe_guard_001"] = Ember, ["tor_cd_2h_weapon_bardiche_guard_001"] = Ember,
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
            ["tor_cd_weapon_bull_centaur_axe_001"] = 0f, ["tor_cd_weapon_bull_centaur_great_axe_001"] = 0f, ["tor_cd_weapon_bull_centaur_halberd_001"] = 0f,
        };
        // the same axes burn hotter in a Manburner's hands
        private const string Manburner = "tor_cd_kdaai_manburner";

        public override void OnAgentBuild(Agent agent, TaleWorlds.Core.Banner banner) => Light(agent);

        private void Light(Agent agent)
        {
            try
            {
                if (agent == null || agent.IsMount) return; // the K'daai's minotaur body counts as no human
                _light = Factor;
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
                    var found = mesh.GetVectorArgument();
                    if (name == KdaaiMaterial && IsBody(found, agent)) // his burning body, set by KdaaiBody.cs; his armour's runes are below
                    {
                        if (_bodies++ == 0)
                        {
                            _heat = KdaaiBody.Told;
                            ModLog.Info("glowing armour: the first burning K'daai body, " + _heat);
                        }
                        continue;
                    }
                    // brighter than ours is brought down as well, and a flicker we do not want is taken out: until 2026-12-28 only the
                    // strength was compared, and the K'daai and the walker kept the kit's flicker, which left a quarter of their glow
                    float lit = g.W * _light;
                    if (Near(found.w, lit) && System.Math.Abs(found.x - g.X) < 0.01f
                        && System.Math.Abs(found.y - g.Y) < 0.01f && System.Math.Abs(found.z - g.Z) < 0.01f)
                    {
                        _kept++;
                        continue;
                    }
                    mesh.SetVectorArgument(g.X, g.Y, g.Z, lit);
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
                    // the flamethrower stays low: ranged weapons that glow turned into balls of light (2026-12-24)
                    for (int i = 0; i < meta.MeshCount; i++) Fill(meta.GetMeshAtIndex(i), heat, id.StartsWith(FlamethrowerMissionLogic.Thrower, System.StringComparison.Ordinal) ? 1f : _light);
                }
            }
        }

        private void Fill(Mesh mesh, float heat, float light)
        {
            var name = mesh?.GetMaterial()?.Name;
            if (name == null) return;
            if (name.EndsWith("(copy)")) name = name.Substring(0, name.Length - "(copy)".Length);
            if (!Glow.TryGetValue(name, out var g)) return;
            if (heat > 0f)
            {
                if (name == TierBlades) heat = heat >= White ? 5f : 3f;
                mesh.SetVectorArgument(g.X, g.Y, g.Z, heat * light); // its tier's strength, brighter or dimmer than the editor's
                _filled++;
                return;
            }
            var found = mesh.GetVectorArgument();
            if (_told.Add(name)) // the glare of 2026-12-23/24: what does the engine set on a carried weapon?
                ModLog.Info($"glowing armour: {name} came with {found.x:0.##}, {found.y:0.##}, {found.z:0.##}, {found.w:0.##}");
            // a floor and a ceiling: nothing of ours is made brighter than its value here
            float lit = g.W * light;
            if (Near(found.w, lit) && System.Math.Abs(found.z - g.Z) < 0.01f) { _kept++; return; }
            if (!(found.w < lit)) _capped++;
            mesh.SetVectorArgument(g.X, g.Y, g.Z, lit);
            _filled++;
        }

        public override void AfterStart() => _tried = null;

        protected override void OnEndMission()
        {
            if (_bodies > 0) ModLog.Info("glowing armour: " + _bodies + " meshes of burning K'daai bodies, " + _heat);
            if (_filled + _kept > 0)
                ModLog.Info("glowing armour: " + _kept + " meshes kept the editor's glow, " + _filled
                            + " got ours, " + Factor.ToString("0.0") + " times their strength at dusk" + (_capped > 0 ? ", " + _capped + " of them were too bright" : ""));
        }
    }
}
