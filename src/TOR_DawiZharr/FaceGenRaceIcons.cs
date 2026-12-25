// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.ModuleManager;
using TOR_Core.CampaignMechanics.CharacterCreation;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Beard and hair icons in the face editor for our races (crashlog10, 2026-12-07: a null reference on Next from
    /// the culture stage). TOR's FaceGenPatches.ReplaceImages asks FaceGenHelper.GetBeardName and GetHairName for an
    /// icon name per beard and hair, looking the race up by its number in TOR_Armory's tor_skins.xml. Our races
    /// (dawi_zharr, hobgoblin; ModuleData/dz_skins.xml) come after TOR's in the game's race list, so tor_skins.xml has
    /// no race at that number and TOR's helper throws. Since the dawi_zharr race (2026-12-06) every Dawi-Zharr player
    /// is one of ours, so the face stage always crashed. For our races these prefixes read our own dz_skins.xml
    /// instead, by race name, and return the beard's or hair's name when TOR has an icon of that name (TOR's dwarf
    /// beards and hair, which our race reuses); otherwise null, and TOR leaves the game's default icon. Other races go
    /// to TOR unchanged. Patched at game start: FaceGenHelper's static fields read TOR's paths
    /// (PatchAtGameStartAttribute).
    /// </summary>
    internal static class FaceGenRaceIcons
    {
        private const string SkinsFile = "ModuleData/dz_skins.xml";
        private static Dictionary<string, XmlNode> _races;

        private static Dictionary<string, XmlNode> Races
        {
            get
            {
                if (_races != null) return _races;
                _races = new Dictionary<string, XmlNode>();
                try
                {
                    var path = ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + SkinsFile;
                    if (!File.Exists(path))
                    {
                        ModLog.Error("face editor icons: " + SkinsFile + " not found");
                        return _races;
                    }
                    var doc = new XmlDocument();
                    using (var reader = XmlReader.Create(path, new XmlReaderSettings { IgnoreComments = true }))
                        doc.Load(reader);
                    foreach (XmlNode race in doc.GetElementsByTagName("race"))
                    {
                        var id = race.Attributes?["id"]?.Value;
                        if (!string.IsNullOrEmpty(id)) _races[id] = race;
                    }
                    ModLog.Info("face editor icons: our races " + string.Join(", ", _races.Keys));
                }
                catch (Exception e)
                {
                    ModLog.Error("face editor icons: " + e.Message);
                }
                return _races;
            }
        }

        /// <summary>
        /// True (run TOR's helper) for races that are not ours. For ours, sets the icon name or null and returns false.
        /// </summary>
        private static bool Lookup(string meshPath, string spritePrefix, int index, int race, int gender, ref string result)
        {
            try
            {
                var names = FaceGen.GetRaceNames();
                if (names == null || race < 0 || race >= names.Length) return true;
                if (race == AstragothWalker.Index) { result = null; return false; } // his face is part of the walker: no icons
                if (!Races.TryGetValue(names[race], out var raceNode)) return true;
                result = null;
                var skins = raceNode.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "skin").ToList();
                if (gender < 0 || gender >= skins.Count) return false;
                var meshes = skins[gender].SelectNodes(meshPath);
                if (meshes == null || index < 0 || index >= meshes.Count) return false;
                var name = meshes[index].Attributes?["name"]?.Value;
                if (string.IsNullOrEmpty(name)) return false;
                var prefix = spritePrefix.Replace("{GENDER}", gender == 1 ? "Female" : "Male");
                if (UiSprites.Has(prefix + name)) result = name;
                return false;
            }
            catch (Exception e)
            {
                ModLog.Error("face editor icons: " + e.Message);
                result = null;
                return false;
            }
        }

        [HarmonyPatch(typeof(FaceGenHelper), nameof(FaceGenHelper.GetBeardName))]
        [PatchAtGameStart]
        internal static class Beards
        {
            private static bool Prefix(int index, int race, int gender, ref string __result) =>
                Lookup("beard_meshes/beard_mesh", "FaceGen\\Beard\\", index, race, gender, ref __result);
        }

        [HarmonyPatch(typeof(FaceGenHelper), nameof(FaceGenHelper.GetHairName))]
        [PatchAtGameStart]
        internal static class Hair
        {
            private static bool Prefix(int index, int race, int gender, ref string __result) =>
                Lookup("hair_meshes/hair_mesh", "FaceGen\\Hair\\{GENDER}\\", index, race, gender, ref __result);
        }
    }
}
