// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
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

        private static void PutOn(MBAgentVisuals visuals, Equipment equipment, string where)
        {
            try
            {
                if (visuals == null || !Wears(equipment)) return;
                var fire = MetaMesh.GetCopy(Mesh, false, true);
                if (!_logged)
                {
                    _logged = true;
                    ModLog.Info(fire == null ? $"k'daai body: no mesh {Mesh}, he shows his armour only" : $"k'daai body: put on ({where})");
                }
                // Underwear: a kind of body mesh no item has, so nothing takes its place
                if (fire != null) visuals.AddMultiMesh(fire, BodyMeshTypes.Underwear);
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
            private static void Postfix(Agent __instance) => PutOn(__instance?.AgentVisuals, __instance?.SpawnEquipment, "battle");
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
                PutOn(data?.AgentVisuals, data?.EquipmentData, "menus");
            }
        }
    }
}
