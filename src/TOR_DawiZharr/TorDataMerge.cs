// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using HarmonyLib;
using TaleWorlds.ModuleManager;
using TaleWorlds.ObjectSystem;
using TOR_Core.CampaignMechanics.Religion;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Items;
using TOR_Core.Utilities;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Merges this module's ModuleData/dz_custom_xmls files into TOR's data. TOR reads its custom XMLs only from
    /// TOR_Core's folder (TORPaths.TORCoreModuleExtendedDataPath), so a submod has to add to them from code.
    /// Checked against TOR_Core's development branch for TOR v1.3.15.
    /// </summary>
    internal static class TorDataMerge
    {
        private const string CustomXmlFolder = "ModuleData/dz_custom_xmls/";
        private const string ItemPropertiesFile = "dz_extendeditemproperties.xml";
        private const string UnitPropertiesFile = "dz_extendedunitproperties.xml";
        private const string TorUnitPropertiesFile = "tor_extendedunitproperties.xml";
        private const string ReligionsFile = "dz_religions.xml";

        internal static string CustomXmlPath(string file)
        {
            return ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + CustomXmlFolder + file;
        }

        /// <summary>
        /// Item properties: TOR calls ExtendedItemObjectManager.LoadXML("", true) once in its OnSubModuleLoad, and
        /// LoadXML without the clear flag adds to (or overrides) what is already there. Nothing reloads it later.
        /// </summary>
        public static void LoadItemProperties()
        {
            var path = CustomXmlPath(ItemPropertiesFile);
            if (!File.Exists(path))
            {
                ModLog.Error("missing " + path);
                return;
            }
            try
            {
                ExtendedItemObjectManager.LoadXML(path);
                ModLog.Info("merged item properties from " + path);
            }
            catch (Exception e)
            {
                ModLog.Error("could not load " + ItemPropertiesFile + ": " + e.Message);
            }
        }

        /// <summary>
        /// Religions: TOR registers its Religion type and loads it with MBObjectManager.LoadXML("Religions") in its
        /// BeginGameStart (campaign only). The game has no XmlSchemas/Religions.xsd, so it cannot merge a second
        /// Religions file through SubModule.xml (KeyNotFoundException in MBObjectManager.MergeElements). Our
        /// BeginGameStart runs right after TOR's, so the type is registered: load our document directly, without a
        /// merge, then refresh TOR's cached ReligionObject.All list.
        /// </summary>
        public static void LoadReligions()
        {
            var path = CustomXmlPath(ReligionsFile);
            if (!File.Exists(path))
            {
                ModLog.Error("missing " + path);
                return;
            }
            try
            {
                var doc = new XmlDocument();
                doc.Load(path);
                MBObjectManager.Instance.LoadXml(doc, false);
                ReligionObject.FillAll();
                ModLog.Info("loaded religions from " + path);
            }
            catch (Exception e)
            {
                ModLog.Error("could not load " + ReligionsFile + ": " + e.Message);
            }
        }

        /// <summary>
        /// Unit properties: TOR rebuilds its unit dictionary from scratch with ExtendedInfoManager.TryLoadCharacters on
        /// every new game, every session launch and every custom battle. A postfix on that method adds our entries each
        /// time TOR loads its own file, so the merge survives every reload.
        /// </summary>
        [HarmonyPatch(typeof(ExtendedInfoManager), nameof(ExtendedInfoManager.TryLoadCharacters))]
        internal static class TryLoadCharactersPatch
        {
            // filepath is an `in` parameter and infos an `out` parameter in TOR, so both are taken by ref here.
            // Neither is reassigned: entries are added to the dictionary TOR just filled.
            private static void Postfix(ref string filepath, ref Dictionary<string, CharacterExtendedInfo> infos)
            {
                if (infos == null || !IsTorUnitPropertiesFile(filepath)) return; // also stops our own call below recursing
                var path = CustomXmlPath(UnitPropertiesFile);
                if (!File.Exists(path))
                {
                    ModLog.Error("missing " + path);
                    return;
                }
                try
                {
                    ExtendedInfoManager.TryLoadCharacters(path, out var ours);
                    foreach (var entry in ours)
                    {
                        infos[entry.Key] = entry.Value;
                    }
                    AstragothWalker.AddUnitProperties(infos); // his custom battle commander
                    ModLog.Info("merged " + ours.Count + " unit properties from " + path);
                }
                catch (Exception e)
                {
                    ModLog.Error("could not load " + UnitPropertiesFile + ": " + e.Message);
                }
            }

            private static bool IsTorUnitPropertiesFile(string filepath)
            {
                if (string.IsNullOrEmpty(filepath)) return false;
                try
                {
                    var tor = Path.GetFullPath(TORPaths.TORCoreModuleExtendedDataPath + TorUnitPropertiesFile);
                    return string.Equals(Path.GetFullPath(filepath), tor, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception)
                {
                    return filepath.EndsWith(TorUnitPropertiesFile, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }
}
