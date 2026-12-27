// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections;
using HarmonyLib;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.Voice;

namespace TOR_DawiZharr
{
    /// <summary>
    /// TOR's own battle voices (its option "alternative voice manager") go by the race's name, and a race it does not know shouts like
    /// a man of the Empire. Our hobgoblins and the ogre get the voice TOR gives its goblins and orcs. Our dwarfs need nothing: TOR
    /// gives its own dwarfs the Empire's voice too.
    /// ONLY WITH THAT OPTION: TOR_Core's tor_config.xml ships UseAlternativeVoiceManager="false" and the game has no switch for it
    /// (review 2026-12-26). As shipped the game's own voices speak, by dz_skins.xml (hobgoblin goblin_male_01, the ogre dz_ogre_01),
    /// and this postfix is never called.
    /// </summary>
    [HarmonyPatch(typeof(TORVoiceManager), nameof(TORVoiceManager.GetVoiceToPlay))]
    internal static class GreenskinVoices
    {
        private const string Voice = "orc_male_01"; // TORVoiceManager's for "goblin" and "orc"
        private static bool _told, _failed;

        private static void Postfix(TORVoiceManager __instance, Agent __0, SkinVoiceManager.SkinVoiceType __1, ref string __result)
        {
            try
            {
                if (__0?.Character == null) return;
                var races = TaleWorlds.Core.FaceGen.GetRaceNames();
                int race = __0.Character.Race;
                if (race <= 0 || race >= races.Length || races[race] != "hobgoblin" && races[race] != "dz_ogre") return;
                // VoiceDefinition is internal to TOR
                var voices = AccessTools.Field(typeof(TORVoiceManager), "_voiceDefinitions").GetValue(__instance) as IDictionary;
                var voice = voices != null && voices.Contains(Voice) ? voices[Voice] : null;
                var path = voice == null ? null : AccessTools.Method(voice.GetType(), "GetSoundPathForVoiceType").Invoke(voice, new object[] { __1.TypeID }) as string;
                if (string.IsNullOrEmpty(path)) return;
                __result = path;
                if (_told) return;
                _told = true;
                ModLog.Info("voices: " + races[race] + " shouts as " + Voice);
            }
            catch (Exception ex)
            {
                if (!_failed) ModLog.Error("voices: " + ex.Message);
                _failed = true;
            }
        }
    }
}
