// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;

namespace TOR_DawiZharr
{
    /// <summary>
    /// A Dawi-Zharr's beard shows under every helmet (Anders 2026-12-12: "the beard should be tagged to show on all
    /// helmets"). A helmet's beard_cover_type picks the beard mesh to wear under it: type1 to type4 name the beard's
    /// cover_type meshes, which our race's skins (dz_skins.xml) set to the full beard, but "all" removes the beard,
    /// and 667 of TOR's and the game's helmets say "all". Rather than override those items for every race, the
    /// equipment's BeardCoverType reads "none" while the game builds the skin meshes of one of our dwarfs: in battle
    /// (Agent.AddSkinMeshes) and on the map, in menus and in the inventory (AgentVisuals.AddSkinMeshesToEntity).
    /// Equipment.get_BeardCoverType is 80 bytes of IL, too big for the JIT to inline into its callers, so the postfix
    /// sees every call. A closed helmet may show beard through its chin; accepted. Patched at game start like our
    /// other visual patches (PatchAtGameStartAttribute).
    /// </summary>
    internal static class BeardsUnderHelmets
    {
        [ThreadStatic] private static bool _ours;
        private static bool _logged;

        private static void Note(string where)
        {
            if (_logged) return;
            _logged = true;
            Debug.Print("[TOR_DawiZharr] beards under helmets: a Dawi Zharr's beard kept under a covering helmet (" + where + ")");
        }

        [HarmonyPatch(typeof(Equipment), nameof(Equipment.BeardCoverType), MethodType.Getter)]
        [PatchAtGameStart]
        internal static class Cover
        {
            private static void Postfix(ref ArmorComponent.BeardCoverTypes __result)
            {
                if (!_ours || __result != ArmorComponent.BeardCoverTypes.All) return;
                __result = ArmorComponent.BeardCoverTypes.None;
                Note("all read as none");
            }
        }

        [HarmonyPatch(typeof(Agent), "AddSkinMeshes")]
        [PatchAtGameStart]
        internal static class InBattle
        {
            private static void Prefix(Agent __instance, out bool __state)
            {
                __state = _ours;
                _ours = __instance != null && DawiZharrRace.Is(__instance.Character) && !AstragothWalker.IsWalker(__instance.Character); // his beard is part of the walker's crown
            }

            private static Exception Finalizer(Exception __exception, bool __state)
            {
                _ours = __state;
                return __exception;
            }
        }

        [HarmonyPatch(typeof(AgentVisuals), "AddSkinMeshesToEntity")]
        [PatchAtGameStart]
        internal static class InViews
        {
            private static readonly AccessTools.FieldRef<AgentVisuals, AgentVisualsData> Data =
                Lookup.Find("beards under helmets, menus", () => AccessTools.FieldRefAccess<AgentVisuals, AgentVisualsData>("_data"));

            private static void Prefix(AgentVisuals __instance, out bool __state)
            {
                __state = _ours;
                var data = Data != null && __instance != null ? Data(__instance) : null;
                _ours = data != null && DawiZharrRace.Index > 0 && data.RaceData == DawiZharrRace.Index;
            }

            private static Exception Finalizer(Exception __exception, bool __state)
            {
                _ours = __state;
                return __exception;
            }
        }
    }
}
