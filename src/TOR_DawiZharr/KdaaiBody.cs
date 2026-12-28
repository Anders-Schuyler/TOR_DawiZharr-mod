// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The K'daai Fireborn's own body: fire (Anders 2026-12-22: "the kdaai's armor should be seperate from their bodies", "the
    /// kdaai armor should be separated out into helmet, body, feet, arms, shoulders"). All five armour slots hold armour, so the
    /// burning body is not an item: it is put on where the game builds a character's skin, in battle (Agent.AddSkinMeshes)
    /// and in menus and on the map (AgentVisuals.AddSkinMeshesToEntity), for whoever wears a piece of the Fireborn's armour.
    /// Every piece covers head, body, hands and legs in dz_kdaai_armour.xml, so the minotaur under it never shows.
    /// His race stays TOR's medium_humanoid_monster: a race of his own would need its own monsters and action sets.
    /// GlowingArmour.cs sets the glow, by material. Without the mesh (packages older than this code) nothing is added.
    /// </summary>
    internal static class KdaaiBody
    {
        private const string Mesh = "dz_kdaai_fireborn_fire";
        private const string Pieces = "tor_cd_kdaai_fireborn_";
        private static bool _logged;
        private static bool _loggedError;

        private static bool Wears(Equipment equipment)
        {
            if (equipment == null) return false;
            for (var slot = EquipmentIndex.ArmorItemBeginSlot; slot < EquipmentIndex.ArmorItemEndSlot; slot++)
                if (equipment[slot].Item?.StringId?.StartsWith(Pieces, StringComparison.Ordinal) == true) return true;
            return false;
        }

        private const string Manburner = "tor_cd_kdaai_manburner";

        /// <summary>
        /// How hot his body burns in battle (Anders 2026-12-28: "k'daai body could use a stronger glow effect to look like molten fire"): steady,
        /// without the Modding Kit's flicker, and by the light. The shader adds the glow before the picture is exposed, and the game exposes a
        /// noon 8 times shorter than a morning and 400 times shorter than a night, so one number cannot serve. Every light of the game names its
        /// exposure (target_exposure, in powers of two): the strength here is what that exposure takes away. Measured in Anders' pictures of a
        /// custom battle's morning (exposure -7.98; strength 4 and 12): each 1 added 0.0042 to the red of the screen (0 to 1, linear); molten
        /// is about 0.5, so 120 there, near 1000 at noon and 3 at night. A Manburner burns hotter still.
        /// </summary>
        internal static float Heat(string troop) => Strength * (troop == Manburner ? 1.3f : 1f);

        private const float Molten = 0.474f;    // 120 at an exposure of -7.98
        private static float? _tried;           // dz.kdaai_glow in percent, until the battle ends

        internal static float Percent => _tried ?? DzSettings.KdaaiGlow;

        internal static float Strength => Percent / 100f * Molten * (float)Math.Pow(2d, -Exposure(out _));

        /// <summary>For the log and the console: the strength and the light it was reckoned for.</summary>
        internal static string Told
        {
            get
            {
                float exposure = Exposure(out string light);
                return Percent.ToString("0") + "%, strength " + Strength.ToString("0.0") + " for " + light + " (exposure " + exposure.ToString("0.0") + ")";
            }
        }

        // a custom battle's lights: Native/Atmospheres/TOD_<n>_00_SemiCloudy.xml, target_exposure (its morning is 06, noon 12, afternoon 04,
        // evening 03, night 01: BannerlordMissions.CreateAtmosphereInfoForMission)
        private static readonly float[] CustomLights = { -2.49f, -2.49f, -2.5f, -2.57f, -5f, -5f, -7.98f, -8.95f, -9.57f, -10f, -10.29f, -10.45f, -11f };

        // the campaign's: Native/Atmospheres/Interpolated/<name>.xml, Postfx#target_exposure from midnight to noon by the hour; the afternoon
        // runs back the same way (differences under 0.5)
        private static readonly Dictionary<string, float[]> CampaignLights = new()
        {
            ["semicloudy_field_battle"] = new[] { -2.5f, -2.5f, -2.5f, -2.7f, -4.6f, -6f, -7f, -8.1f, -9.2f, -10.2f, -10.4f, -10.5f, -10.6f },
            ["semicloudy_aserai"] = new[] { -2.5f, -2.5f, -2.5f, -2.7f, -5.5f, -7.2f, -8.8f, -9.5f, -9.8f, -10.2f, -10.3f, -10.4f, -10.5f },
            ["dense_rainy"] = new[] { -2.5f, -2.5f, -2.5f, -2.7f, -3.3f, -3.8f, -4.4f, -5f, -5.6f, -6.4f, -7.2f, -8f, -8.7f },
            ["semi_rainy"] = new[] { -1.5f, -1.5f, -1.5f, -2.1f, -3.5f, -4.8f, -5.6f, -6.4f, -7.2f, -8.1f, -8.9f, -9.7f, -10.5f },
            ["dense_snowy"] = new[] { -2.5f, -3.4f, -4.3f, -5.3f, -6.2f, -7.1f, -8f, -8.6f, -9f, -9.3f, -9.7f, -10f, -10.4f },
            ["semi_snowy"] = new[] { -2.5f, -2.5f, -2.5f, -2.9f, -4f, -5.1f, -6.2f, -6.9f, -7.3f, -7.6f, -8f, -8.4f, -8.7f },
            ["wet"] = new[] { -1.1f, -1.1f, -1.1f, -1.8f, -3.2f, -4.4f, -5.3f, -6.1f, -6.9f, -7.7f, -8.5f, -9.3f, -10f },
        };

        /// <summary>
        /// How much stronger than at dusk or night any glow must be to look the same in this battle's light: 1 there, 6 in a custom battle's
        /// afternoon, 45 in its morning, 360 at noon. Rooms keep 1: nothing was ever amiss there.
        /// </summary>
        internal static float Daylight
        {
            get
            {
                if (Mission.Current?.Scene != null && Mission.Current.Scene.IsAtmosphereIndoor) return 1f;
                return Math.Max(1f, (float)Math.Pow(2d, -2.5d - Exposure(out _)));
            }
        }

        private static readonly System.Reflection.PropertyInfo Record = AccessTools.Property(typeof(Mission), "InitializerRecord");  // not public

        private static float Exposure(out string light)
        {
            var mission = Mission.Current;
            var sky = mission != null && Record?.GetValue(mission) is MissionInitializerRecord record ? record.AtmosphereOnCampaign : default;
            string name = sky.AtmosphereName ?? "";
            if (name.StartsWith("TOD_", StringComparison.Ordinal) && name.Length >= 6 && int.TryParse(name.Substring(4, 2), out int number)
                && number < CustomLights.Length)
            {
                light = name;
                return CustomLights[number];
            }
            if (mission?.Scene != null && mission.Scene.IsAtmosphereIndoor)
            {
                light = "a room";
                return -5f;
            }
            string id = sky.InterpolatedAtmosphereName ?? "";
            if (!CampaignLights.TryGetValue(id, out var hours)) hours = CampaignLights["semicloudy_field_battle"];
            float hour = id.Length > 0 ? sky.TimeInfo.TimeOfDay : mission?.Scene?.TimeOfDay ?? 12f;
            light = (id.Length > 0 ? id : "a light without a name") + " at " + hour.ToString("0.0") + " o'clock";
            float h = Math.Max(0f, Math.Min(12f, 12f - Math.Abs(12f - hour)));
            int from = Math.Min(11, (int)h);
            return hours[from] + (hours[from + 1] - hours[from]) * (h - from);
        }

        private const float InMenus = 2f;       // menus are dim: more burned the molten helmet out to white in the encyclopedia

        private static MetaMesh Burning(float heat)
        {
            var fire = MetaMesh.GetCopy(Mesh, false, true);
            if (fire != null)
                for (int i = 0; i < fire.MeshCount; i++) fire.GetMeshAtIndex(i)?.SetVectorArgument(0f, 0f, 0f, heat);
            return fire;
        }

        // the bodies in this battle, so another strength can be tried on them (dz.kdaai_glow)
        private static readonly Dictionary<Agent, MetaMesh> OnField = new();

        internal static void Forget()
        {
            OnField.Clear();
            _tried = null;
        }

        /// <summary>Every K'daai on the field gets a fresh body at the strength now set, the way the game changes a figure's mesh.</summary>
        internal static string Reheat(float percent)
        {
            _tried = percent;
            int changed = 0, seen = 0;
            foreach (var agent in OnField.Keys.ToList())
            {
                if (agent.Mission != Mission.Current || !agent.IsActive() || agent.AgentVisuals == null) continue;
                float heat = Heat(agent.Character?.StringId);
                var fresh = Burning(heat);
                if (fresh == null) break;
                agent.AgentVisuals.ReplaceMeshWithMesh(OnField[agent], fresh, BodyMeshTypes.Underwear);
                OnField[agent] = fresh;
                changed++;
                foreach (var mesh in agent.AgentVisuals.GetSkeleton().GetAllMeshes())
                    if (mesh != null && mesh.GetVectorArgument().z == 0f && Math.Abs(mesh.GetVectorArgument().w - heat) < 0.01f + heat * 0.001f) { seen++; break; }
            }
            string text = changed + " of " + OnField.Count + " K'daai have a body at " + Told + " now, found again on " + seen;
            ModLog.Info("k'daai glow: " + text);
            return text + ".";
        }

        private static void PutOn(MBAgentVisuals visuals, Equipment equipment, string where, float heat, Agent agent = null)
        {
            try
            {
                if (visuals == null || !Wears(equipment)) return;
                var fire = Burning(heat);
                if (!_logged)
                {
                    _logged = true;
                    ModLog.Info(fire == null ? $"k'daai body: no mesh {Mesh}, he shows his armour only" : $"k'daai body: put on ({where})");
                }
                // Underwear: a kind of body mesh no item has, so nothing takes its place
                if (fire == null) return;
                visuals.AddMultiMesh(fire, BodyMeshTypes.Underwear);
                if (agent != null) OnField[agent] = fire;
            }
            catch (Exception e)
            {
                if (!_loggedError) ModLog.Error("k'daai body: " + e.Message);
                _loggedError = true;
            }
        }

        [HarmonyPatch(typeof(Agent), "AddSkinMeshes")]
        [PatchAtGameStart]
        internal static class InBattle
        {
            private static void Postfix(Agent __instance) => PutOn(__instance?.AgentVisuals, __instance?.SpawnEquipment, "battle", Heat(__instance?.Character?.StringId), __instance);
        }

        [HarmonyPatch(typeof(AgentVisuals), "AddSkinMeshesToEntity")]
        [PatchAtGameStart]
        internal static class InViews
        {
            private static readonly AccessTools.FieldRef<AgentVisuals, AgentVisualsData> Data =
                Lookup.Find("k'daai body, menus", () => AccessTools.FieldRefAccess<AgentVisuals, AgentVisualsData>("_data"));

            private static void Postfix(AgentVisuals __instance)
            {
                var data = Data != null && __instance != null ? Data(__instance) : null;
                PutOn(data?.AgentVisuals, data?.EquipmentData, "menus", InMenus);
            }
        }
    }
}
