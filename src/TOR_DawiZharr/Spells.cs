// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ModuleManager;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TOR_Core.AbilitySystem;
using TOR_Core.AbilitySystem.Spells;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.BattleMechanics.TriggeredEffect.Scripts;
using TOR_Core.Extensions;
using TOR_Core.CharacterDevelopment;
using TOR_Core.Models;
using TOR_Core.Utilities;

namespace TOR_DawiZharr.Spells
{
    /// <summary>
    /// Phase 4: the Lore of Hashut. TOR reads its ability templates, triggered effects and status effects only from
    /// TOR_Core's folder, in its OnSubModuleLoad, into private dictionaries. Ours run after TOR's (module order), so
    /// we add our files' entries to those dictionaries, as for item properties. Checked against TOR v1.3.15.
    /// </summary>
    internal static class LoreOfHashut
    {
        public const string LoreId = "LoreOfHashut";
        public const string MinorMagic = "MinorMagic";

        /// <summary>
        /// Anders 2026-12-14: "a dawi-zharr spell caster should also know the minor magic lore and be able to purchase
        /// access to the lore of metal or lore of fire". TOR's college casters start with Minor Magic beside their
        /// lore (TORCharacterCreationContentHandler); ours had only Hashut. Gives it to every Dawi-Zharr hero who
        /// knows the Lore of Hashut and lacks it (old saves, companions, lords), once per load.
        /// </summary>
        public static void GiveMinorMagic()
        {
            int given = 0;
            foreach (var hero in TaleWorlds.CampaignSystem.Hero.AllAliveHeroes)
            {
                if (hero?.Culture?.StringId != CultureGaps.CultureId || hero.GetExtendedInfo() == null) continue;
                if (!hero.HasKnownLore(LoreId) || hero.HasKnownLore(MinorMagic)) continue;
                hero.AddKnownLore(MinorMagic);
                given++;
            }
            ModLog.Info("lores: Minor Magic given to " + given + " Dawi Zharr casters");
        }
        private const string Folder = "ModuleData/dz_custom_xmls/";

        private static string PathOf(string file) => ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + Folder + file;

        public static void Load()
        {
            Merge<StatusEffectTemplate>("dz_statuseffects.xml", "StatusEffects", typeof(StatusEffectManager), "_idToStatusEffect", t => t.StringID);
            Merge<TriggeredEffectTemplate>("dz_triggeredeffects.xml", "TriggeredEffectTemplates", typeof(TriggeredEffectManager), "_dictionary", t => t.StringID);
            Merge<AbilityTemplate>("dz_abilitytemplates.xml", "AbilityTemplates", typeof(AbilityFactory), "_templates", t => t.StringID);
        }

        private static void Merge<T>(string file, string root, Type owner, string field, Func<T, string> idOf)
        {
            var path = PathOf(file);
            try
            {
                if (!File.Exists(path)) { ModLog.Error("missing " + path); return; }
                List<T> items;
                using (var stream = File.OpenRead(path))
                    items = new XmlSerializer(typeof(List<T>), new XmlRootAttribute(root)).Deserialize(stream) as List<T>;
                var dictionary = AccessTools.Field(owner, field)?.GetValue(null) as Dictionary<string, T>;
                if (items == null || dictionary == null) { ModLog.Error("could not merge " + file + " into TOR's " + owner.Name); return; }
                foreach (var item in items) dictionary[idOf(item)] = item;
                ModLog.Info("merged " + items.Count + " entries from " + file);
            }
            catch (Exception e)
            {
                ModLog.Error("could not load " + file + ": " + e.Message);
            }
        }

        /// <summary>
        /// Registers the Lore of Hashut with TOR's lores (built lazily in LoreObject.GetAll). Each lore lists the
        /// cultures barred from it; Hashut's bars every culture but the Dawi-Zharr.
        /// </summary>
        [HarmonyPatch(typeof(LoreObject), nameof(LoreObject.GetAll))]
        internal static class RegisterLore
        {
            private static readonly AccessTools.FieldRef<Dictionary<string, LoreObject>> Lores =
                AccessTools.StaticFieldRefAccess<Dictionary<string, LoreObject>>(AccessTools.Field(typeof(LoreObject), "_lores"));

            private static readonly HashSet<string> OpenLores = new HashSet<string> { LoreId, "MinorMagic", "LoreOfMetal", "LoreOfFire" };

            private static void Postfix(ref List<LoreObject> __result)
            {
                try
                {
                    var lores = Lores();
                    if (lores == null) return;
                    // TOR's lores bar only the cultures TOR knows, so a Dawi-Zharr trainer offered all eleven and the Lore
                    // of Hashut sat last, off the spell book's tab strip (Anders 2026-12-02: "hashut is not a listed lore
                    // for him to train"). The Dawi-Zharr may learn only the lores in OpenLores ("the trainer should only
                    // offer minor, hashut, metal and fire"); the bar also keeps the rest from Dawi-Zharr heroes wherever
                    // TOR checks DisabledForCultures.
                    foreach (var other in lores.Values)
                    {
                        var barredHere = other.DisabledForCultures.Contains(CultureGaps.CultureId);
                        if (OpenLores.Contains(other.ID)) { if (barredHere) other.DisabledForCultures.Remove(CultureGaps.CultureId); }
                        else if (!barredHere) other.DisabledForCultures.Add(CultureGaps.CultureId);
                    }
                    if (lores.ContainsKey(LoreId)) return;
                    var barred = new HashSet<string>(TORConstants.Cultures.All)
                    {
                        TORConstants.Cultures.CHAOS, TORConstants.Cultures.DRUCHII, TORConstants.Cultures.EONIR,
                    };
                    var cultures = MBObjectManager.Instance?.GetObjectTypeList<BasicCultureObject>();
                    if (cultures != null) foreach (var c in cultures) barred.Add(c.StringId);
                    barred.Remove(CultureGaps.CultureId);
                    var ctor = AccessTools.Constructor(typeof(LoreObject), new[] { typeof(string), typeof(string), typeof(string), typeof(List<string>), typeof(bool) });
                    if (ctor == null) { ModLog.Error("LoreObject constructor not found; Lore of Hashut not registered"); return; }
                    var lore = (LoreObject)ctor.Invoke(new object[] { LoreId, "Lore of Hashut", UiSprites.LoreSymbol, barred.ToList(), false });
                    lores[LoreId] = lore;
                    __result?.Add(lore);
                }
                catch (Exception e)
                {
                    ModLog.Error("spells: lores: " + e.Message);
                }
            }
        }
    }

    /// <summary>
    /// Blessing of Hashut (from praying at the Shrine of Hashut): +10 party morale. TOR codes each god's blessing
    /// effect by hand (MobileParty.HasBlessing(religionId) checks), so ours is a postfix on TOR's morale model.
    /// </summary>
    [HarmonyPatch(typeof(TOR_Core.Models.TORPartyMoraleModel), nameof(TOR_Core.Models.TORPartyMoraleModel.GetEffectivePartyMorale))]
    internal static class HashutBlessing
    {
        public const float MoraleBonus = 10f;

        private static void Postfix(TaleWorlds.CampaignSystem.Party.MobileParty mobileParty, ref TaleWorlds.CampaignSystem.ExplainedNumber __result)
        {
            try
            {
                if (mobileParty != null && mobileParty.HasBlessing("cult_of_hashut"))
                    __result.Add(MoraleBonus, new TaleWorlds.Localization.TextObject("{=str_dz_blessing_name}Blessing of Hashut"));
            }
            catch (Exception e)
            {
                ModLog.Error("spells: winds: " + e.Message);
            }
        }
    }

    /// <summary>Dark Subjugation: besides its debuffs, enemies it hits lose heart (morale).</summary>
    public class DarkSubjugationScript : ITriggeredScript
    {
        private const float MoraleLoss = 20f;

        public void OnTrigger(Vec3 position, Agent triggeredByAgent, IEnumerable<Agent> triggeredAgents, float duration)
        {
            if (triggeredAgents == null) return;
            foreach (var agent in triggeredAgents)
            {
                if (agent == null || !agent.IsActive() || !agent.IsHuman) continue;
                agent.SetMorale(Math.Max(0f, agent.GetMorale() - MoraleLoss));
            }
        }
    }

    /// <summary>
    /// Ash Storm, choking ash (Anders 2026-12-14: "ash storm shouldn't be a damage spell, it should reduce one-handed,
    /// two-handed, & polearm skills, reduce speed, and increase fire damage taken"; then "all combat related skills
    /// ... bow, throwing, crossbow, firearms": the ash and soot make it hard to see and fight): enemies carrying
    /// DzAshChoked (status dz_ash_storm_choke, imbued by dz_ash_storm_tick beside the slow and the fire weakness) lose
    /// 30% of every weapon skill, at least 40 points, never below 0. Athletics and Riding are left alone: the storm's
    /// 35% slow already covers movement. TOR recalculates an agent's stats every second while a
    /// movement effect runs and once when it ends, and the slow lasts as long as the choke, so the penalty lifts
    /// with it (the same route as LashSkillBonus). Parameters by position.
    /// </summary>
    [HarmonyPatch(typeof(TORAgentStatCalculateModel), nameof(TORAgentStatCalculateModel.GetEffectiveSkill))]
    internal static class AshStormSkillPenalty
    {
        public const string Attribute = "DzAshChoked";
        private const float Share = 0.3f;
        private const int Least = 40;

        private static readonly HashSet<string> Weapons = new()
        {
            DefaultSkills.OneHanded.StringId, DefaultSkills.TwoHanded.StringId, DefaultSkills.Polearm.StringId,
            DefaultSkills.Bow.StringId, DefaultSkills.Crossbow.StringId, DefaultSkills.Throwing.StringId,
            TORSkills.GunPowder.StringId,
        };

        private static void Postfix(Agent __0, SkillObject __1, ref int __result)
        {
            try
            {
                if (__0 == null || __1 == null || __result <= 0) return;
                if (!Weapons.Contains(__1.StringId)) return;
                if (!__0.HasAttribute(Attribute)) return;
                __result = System.Math.Max(0, __result - System.Math.Max(Least, (int)(__result * Share)));
            }
            catch (Exception e)
            {
                ModLog.Error("spells: skill: " + e.Message);
            }
        }
    }
}
