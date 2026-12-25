// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.CharacterDevelopment;
using TOR_Core.Extensions;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Items;
using TOR_DawiZharr.Careers;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The limits on resistances. TOR adds them up from the unit, every armour piece's traits, status effects and career
    /// passives with no ceiling and no floor (TORDamageHelper).
    /// - One kind of damage: no resistance above 80%, for every agent (review 2026-12-10; a deliberate override of TOR,
    ///   docs/HANDOFF.md): the Seneschal's Bulwark (65%) with the career passives and one bound Obsidian daemon took no
    ///   melee damage, and five Cinder Imps on five pieces gave 125% fire resistance.
    /// - Ward save (resistance to All) at most 50%, and weakness to one kind of damage at most 50% (Anders 2026-12-24,
    ///   design review 1.6). TOR takes the ward off what the resistance has left, so 80% and 80% let 4% through (Zhatan
    ///   took 16% of a shot), and our fire debuffs added up past -100%.
    ///   TOR adds the ward of the Faith skill (0.08% a point: 16% for each of our lords) and of the Dampener perk (5%) after
    ///   these arrays, so the limit leaves room for them (Later): 50% is the whole ward.
    /// The second pair holds only for what we stack on top: the most a total may be is the limit or what TOR's own
    /// sources come to without ours, whichever is more. TOR goes past both by design: 100% ward for a Necrarch's ghosts
    /// and a Spellsinger's tree spirits against friendly spells, Arcane Conduit's -75%, a skeleton (-50% holy) under
    /// Accusation (-40%), a dryad (-50% fire) under Starfire (-34%). None of that may change.
    /// </summary>
    internal static class ResistanceCap
    {
        public const float Max = 0.8f;
        public const float WardMax = 0.5f;
        public const float WeaknessMax = -0.5f;
        private const int Ward = (int)DamageType.All;
        private const string OurStatuses = "dz_", OurTraits = "dz_", OurUnits = "tor_cd_";

        // StatusEffect to a private class of TOR's, so read as IDictionary
        private static readonly System.Reflection.FieldInfo Effects = AccessTools.Field(typeof(StatusEffectComponent), "_currentEffects");
        private static bool _loggedError, _loggedWard;

        internal static void Clamp(float[] resistances)
        {
            if (resistances == null) return;
            for (int i = 0; i < resistances.Length; i++)
                if (i != Ward && resistances[i] > Max) resistances[i] = Max;
        }

        /// <summary>The 50% limits. <paramref name="ours"/>: our own part of the ward (0 or more) and of each weakness (0 or
        /// less); asked for only when a limit is passed, which is rare. <paramref name="later"/>: the ward TOR still adds.</summary>
        internal static void Limit(float[] resistances, float later, Func<float[]> ours)
        {
            float[] part = null;
            float wardMax = Math.Max(0f, WardMax - later);
            for (int i = 0; i < resistances.Length; i++)
            {
                float total = resistances[i];
                if (i == Ward ? total <= wardMax : total >= WeaknessMax) continue;
                part ??= ours();
                resistances[i] = i == Ward
                    ? Math.Min(total, Math.Max(wardMax, total - part[i]))
                    : Math.Max(total, Math.Min(WeaknessMax, total - part[i]));
            }
        }

        /// <summary>The ward TORAgentApplyDamageModel.CalculateWardSaveFactor adds to the resistance to All: TOR's own, never cut.</summary>
        private static float Later(Agent victim)
        {
            if (victim?.Character is not CharacterObject character) return 0f;
            float later = -TORSkillEffects.FaithWardSave.GetSkillEffectValue(character.GetSkillValue(TORSkills.Faith));
            if (character.GetPerkValue(TORPerks.Spellcraft.Dampener)) later -= TORPerks.Spellcraft.Dampener.SecondaryBonus;
            return later;
        }

        /// <summary>What our mod adds to this ward and these weaknesses, from the places TOR reads them
        /// (TORAgentApplyDamageModel.AssignCharacterProperties and AssignUnitProperties).</summary>
        private static float[] Ours(Agent victim, AttackTypeMask mask, float[] before, float[] after)
        {
            var part = new float[after.Length];
            void Add(DamageType type, float value)
            {
                if ((int)type == Ward ? value > 0f : value < 0f) part[(int)type] += value;
            }

            // Career passives, and what our patches on the same method add (Flammable!, Cowardly Despoilers). TOR's careers
            // have no negative resistance, so a drop is ours.
            bool ourCareer = Campaign.Current != null && Hero.MainHero?.GetCareer() is { } career && DawiZharrCareers.Specs.ContainsKey(career.StringId);
            for (int i = 0; i < after.Length; i++)
                if (after[i] < before[i] || ourCareer) Add((DamageType)i, after[i] - before[i]);
            if (victim == null) return part;

            if (Effects?.GetValue(victim.GetComponent<StatusEffectComponent>()) is IDictionary effects)
                foreach (StatusEffect effect in effects.Keys)
                {
                    var t = effect.Template;
                    if (t.Type == StatusEffectTemplate.EffectType.Resistance && (t.AttackTypeMask & mask) != 0 && t.StringID.StartsWith(OurStatuses))
                        Add(t.DamageType, t.BaseEffectValue);
                }

            if (!victim.IsHero)
            {
                if (victim.Character?.StringId?.StartsWith(OurUnits) == true)
                    foreach (var r in victim.Character.GetDefenseProperties()) Add(r.ResistedDamageType, r.ReductionPercent);
                return part;
            }
            var worn = new List<ItemObject>(victim.Character.GetCharacterEquipment(EquipmentIndex.NumAllWeaponSlots));
            if (victim.WieldedWeapon.Item != null)  // TOR counts the shield only beside a weapon in hand
            {
                worn.Add(victim.WieldedWeapon.Item);
                if (victim.WieldedOffhandWeapon.Item != null) worn.Add(victim.WieldedOffhandWeapon.Item);
            }
            foreach (var item in worn)
                foreach (ItemTrait trait in item.GetTraits(victim))
                    if (trait.ResistanceTuple is { } r && trait.ItemTraitStringId.StartsWith(OurTraits)) Add(r.ResistedDamageType, r.ReductionPercent);
            return part;
        }

        /// <summary>Weapons again, for what TOR adds between ApplyCareerPassives and the damage (the Slayer's keystone).</summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORDamageHelper), nameof(TORDamageHelper.CalculateDamageWithProportions))]
        internal static class Weapons
        {
            private static void Prefix(float[] __4) => Clamp(__4); // resistancePercentages, by position
        }

        /// <summary>Weapons and spells: TOR's ability damage (TORAbilityModel.CalculateAbilityDamage) never calls
        /// CalculateSingleTypeDamage, which this used to patch (review 2026-12-12: no cap on spell damage, so five
        /// Cinder Imps made a lord immune to fire spells). Both the spell and the weapon path call ApplyCareerPassives
        /// after every resistance is in and before damage and ward (CalculateWardSaveFactor) are worked out, so the limits
        /// go on its result, after our other patches on it.</summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORDamageHelper), nameof(TORDamageHelper.ApplyCareerPassives))]
        internal static class Everything
        {
            private static void Prefix(float[] __4, out float[] __state) => __state = (float[])__4?.Clone();

            [HarmonyPriority(Priority.Last)]
            private static void Postfix(Agent __1, AttackTypeMask __2, float[] __4, float[] __state)
            {
                if (__4 == null) return;
                try
                {
                    float ward = __4[Ward];
                    float later = ward > 0f ? Later(__1) : 0f;
                    Limit(__4, later, () => Ours(__1, __2, __state ?? __4, __4));  // no state: another mod's patch skipped our prefix
                    if (__4[Ward] < ward && !_loggedWard)
                    {
                        _loggedWard = true;
                        ModLog.Info("resistance: ward save of " + __1?.Character?.StringId + " held at " + (__4[Ward] + later).ToString("P0") + ", was " + (ward + later).ToString("P0"));
                    }
                }
                catch (Exception e)
                {
                    if (!_loggedError) ModLog.Error("resistance limits: " + e);
                    _loggedError = true;
                }
                Clamp(__4);
            }
        }
    }
}
