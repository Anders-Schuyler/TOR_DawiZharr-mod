// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TOR_Core.AbilitySystem;
using TOR_Core.AbilitySystem.Scripts;
using TOR_Core.AbilitySystem.Spells;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.BattleMechanics.StatusEffect;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.CampaignMechanics.CharacterCreation;
using TOR_Core.CampaignMechanics.Choices;
using TOR_Core.CharacterDevelopment;
using TOR_Core.CharacterDevelopment.CareerSystem;
using TOR_Core.Extensions;
using TOR_Core.Extensions.ExtendedInfoSystem;
using Passive = TOR_Core.CharacterDevelopment.CareerSystem.CareerChoiceObject.PassiveEffect;
using Mutation = TOR_Core.CharacterDevelopment.CareerSystem.CareerChoiceObject.MutationObject;

namespace TOR_DawiZharr.Careers
{
    /// <summary>
    /// Phase 5 (docs/PHASE5.md): the three Dawi-Zharr careers, Infernal Seneschal, Hellforge Engineer (artillery)
    /// and Daemonsmith (sorcerer; renamed from Sorcerer-Prophet, Anders 2026-12-01). TOR builds its careers, choice groups and choices in its BeginGameStart
    /// (TORCareers, TORCareerChoiceGroups, TORCareerChoices); ours runs right after, so we register our careers and
    /// groups, append the careers to TORCareers._allCareers and our choice sets to TORCareerChoices._allCareerChoices
    /// (both private). Done after TORCareerChoices' own check that every career has choices, so it never throws.
    /// Checked against TOR_Core at the installed build (commit 9df5442, 2026-05-28).
    ///
    /// Step 2: career abilities Hashut's Bulwark, Daemonic Overcharge, Killing Fire and Taskmaster's Lash (CareerAbilities.cs, data from
    /// tools/oneoff/gen_career_abilities.py); Lore of Hashut spells as tier rewards (Daemonsmith every tier,
    /// Hellforge Engineer at tier 3). Keystones still have no effect; passives use only TOR's generic effects.
    /// </summary>
    internal static class DawiZharrCareers
    {
        public const string SeneschalId = "DzInfernalSeneschal";
        public const string HellforgeEngineerId = "DzHellforgeEngineer";
        public const string DaemonsmithId = "DzDaemonsmithSorcerer";
        public const string TaskmasterId = "DzInfernalTaskmaster"; // fourth career (Anders 2026-12-01)

        public static CareerObject Seneschal { get; private set; }
        public static CareerObject HellforgeEngineer { get; private set; }
        public static CareerObject Daemonsmith { get; private set; }
        public static CareerObject Taskmaster { get; private set; }

        internal static readonly Dictionary<string, CareerSpec> Specs = new();

        /// <summary>Called from SubModule.BeginGameStart (campaigns), after TOR has built its careers.</summary>
        public static void Register()
        {
            Specs.Clear();
            Seneschal = HellforgeEngineer = Daemonsmith = Taskmaster = null;
            if (TORCareers.Instance == null || TORCareerChoices.Instance == null)
            {
                ModLog.Error("TOR's careers are not built; Dawi Zharr careers not registered");
                return;
            }
            try
            {
                var objects = Game.Current.ObjectManager;
                var seneschal = objects.RegisterPresumedObject(new CareerObject(SeneschalId));
                var engineer = objects.RegisterPresumedObject(new CareerObject(HellforgeEngineerId));
                var daemonsmith = objects.RegisterPresumedObject(new CareerObject(DaemonsmithId));
                var taskmaster = objects.RegisterPresumedObject(new CareerObject(TaskmasterId));

                // Ability id, charge function, charge needed (TORCareers.InitializeAll for TOR's: Ironbreaker 500,
                // Necromancer 2000), ability script. Overcharge and Killing Fire need none: their AbilityEffectType
                // CareerAbilityEffect already gets TOR's CareerAbilityScript. The two Augment abilities need one, or
                // their root mutations never apply (CareerAbilities.cs, DzHashutsBulwarkAbilityScript).
                // Overcharge and the Lash charge from the whole party's (greenskins') damage, so they need 1500 like
                // TOR's party-charged careers (Spellsinger 1500, Necromancer 2000); at 300 and 400 one volley or a
                // few seconds of melee filled them (Anders 2026-12-04).
                seneschal.Initialize("Infernal Seneschal", null, CareerAbilities.BulwarkAbility, CareerAbilities.BulwarkCharge, 400, typeof(DzHashutsBulwarkAbilityScript));
                engineer.Initialize("Hellforge Engineer", null, CareerAbilities.OverchargeAbility, CareerAbilities.OverchargeCharge, 1500);
                daemonsmith.Initialize("Daemonsmith", null, CareerAbilities.KillingFireAbility, CareerAbilities.KillingFireCharge, 1000);
                taskmaster.Initialize("Infernal Taskmaster", null, CareerAbilities.LashAbility, CareerAbilities.LashCharge, 1500, typeof(DzTaskmastersLashAbilityScript));

                foreach (var spec in Trees.Build(seneschal, engineer, daemonsmith, taskmaster))
                {
                    Specs[spec.Career.StringId] = spec;
                    foreach (var group in spec.Groups)
                    {
                        var groupObject = objects.RegisterPresumedObject(new CareerChoiceGroupObject(group.Id));
                        groupObject.Initialize(group.Name, spec.Career, group.Tier, UnlockCondition(group.Tier));
                    }
                }

                var careersField = AccessTools.Field(typeof(TORCareers), "_allCareers");
                var careers = (careersField?.GetValue(TORCareers.Instance) as IEnumerable<CareerObject>)?.ToList();
                var choicesList = AccessTools.Field(typeof(TORCareerChoices), "_allCareerChoices")?.GetValue(TORCareerChoices.Instance)
                    as List<TORCareerChoicesBase>;
                if (careers == null || choicesList == null)
                {
                    ModLog.Error("TOR's career lists not found; Dawi Zharr careers not registered");
                    return;
                }
                var ours = new[] { seneschal, engineer, daemonsmith, taskmaster };
                foreach (var career in ours)
                {
                    choicesList.Add(new DawiZharrCareerChoices(career)); // registers and initializes its 36 choices
                    if (!careers.Contains(career)) careers.Add(career);
                }
                careersField.SetValue(TORCareers.Instance, new MBReadOnlyList<CareerObject>(careers));

                Seneschal = seneschal;
                HellforgeEngineer = engineer;
                Daemonsmith = daemonsmith;
                Taskmaster = taskmaster;
                ModLog.Info("careers: registered " + string.Join(", ", ours.Select(c => c.StringId)));
            }
            catch (Exception e)
            {
                ModLog.Error("could not register the Dawi Zharr careers: " + e.Message);
            }
        }

        /// <summary>TOR's tiers: tier 1 always open, tier 2 at clan tier 2, tier 3 at clan tier 4.</summary>
        private static CareerChoiceGroupObject.ConditionDelegate UnlockCondition(int tier)
        {
            int clanTier = tier switch { 1 => 0, 2 => 2, _ => 4 };
            return (Hero hero, out string text) =>
            {
                text = clanTier == 0 ? string.Empty : "Required clan tier: " + clanTier;
                return (hero?.Clan?.Tier ?? 0) >= clanTier;
            };
        }
    }

    internal sealed class CareerSpec
    {
        public CareerObject Career;
        public string RootText;
        public List<Mutation> RootMutations;
        public List<GroupSpec> Groups = new();
        public Action<Hero> Tier1, Tier2, Tier3; // one-off rewards when a career tier first opens (TOR: UnlockCareerBenefitsTierN)
    }

    internal sealed class GroupSpec
    {
        public string Id;
        public string Name;
        public int Tier;
        public string KeystoneText;
        public List<Mutation> KeystoneMutations = new();
        public List<(string Text, Func<Passive> Effect)> Passives = new();
        public string KeystoneId => Id + "Keystone";
        public string PassiveId(int i) => Id + "Passive" + (i + 1);
    }

    /// <summary>
    /// One choice set per career, built from its CareerSpec. TOR's base constructor calls RegisterAll and the two
    /// Initialize methods before this class's constructor body runs, so everything here is looked up from the spec
    /// by CareerID (set by the base before those calls) and kept in a field initialised at declaration.
    /// </summary>
    internal sealed class DawiZharrCareerChoices : TORCareerChoicesBase
    {
        private readonly Dictionary<string, CareerChoiceObject> _choices = new();

        public DawiZharrCareerChoices(CareerObject career) : base(career) { }

        private CareerSpec Spec => DawiZharrCareers.Specs[CareerID.StringId];
        private string RootId => CareerID.StringId + "Root";

        protected override void RegisterAll()
        {
            var objects = Game.Current.ObjectManager;
            _choices[RootId] = objects.RegisterPresumedObject(new CareerChoiceObject(RootId));
            foreach (var group in Spec.Groups)
            {
                _choices[group.KeystoneId] = objects.RegisterPresumedObject(new CareerChoiceObject(group.KeystoneId));
                for (int i = 0; i < group.Passives.Count; i++)
                    _choices[group.PassiveId(i)] = objects.RegisterPresumedObject(new CareerChoiceObject(group.PassiveId(i)));
            }
        }

        protected override void InitializeKeyStones()
        {
            _choices[RootId].Initialize(CareerID, Spec.RootText, null, true, ChoiceType.Keystone, Spec.RootMutations);
            foreach (var group in Spec.Groups)
                _choices[group.KeystoneId].Initialize(CareerID, group.KeystoneText, group.Id, false, ChoiceType.Keystone,
                    group.KeystoneMutations.Count > 0 ? group.KeystoneMutations : null);
        }

        protected override void InitializePassives()
        {
            foreach (var group in Spec.Groups)
                for (int i = 0; i < group.Passives.Count; i++)
                    _choices[group.PassiveId(i)].Initialize(CareerID, group.Passives[i].Text, group.Id, false, ChoiceType.Passive, null, group.Passives[i].Effect());
        }

        // TOR calls these once per tier for the main hero, when a group of that tier first counts as open.
        protected override void UnlockCareerBenefitsTier1() => Spec.Tier1?.Invoke(Hero.MainHero);
        protected override void UnlockCareerBenefitsTier2() => Spec.Tier2?.Invoke(Hero.MainHero);
        protected override void UnlockCareerBenefitsTier3() => Spec.Tier3?.Invoke(Hero.MainHero);
    }

    /// <summary>
    /// The four trees. Step 4 (docs/PHASE5.md "proposal v2", approved by Anders 2026-12-04): every keystone changes
    /// the career ability, by a mutation here (duration, resistance) or by a check in the ability scripts
    /// (CareerAbilities.cs, Keystones.Has); passives use only TOR's generic passive types, themed on Blackshard,
    /// slaves, wages and troop strength. Each passive type was checked in TOR_Core at 9df5442.
    /// </summary>
    internal static class Trees
    {
        public static IEnumerable<CareerSpec> Build(CareerObject seneschal, CareerObject engineer, CareerObject daemonsmith, CareerObject taskmaster)
        {
            yield return new CareerSpec
            {
                Career = seneschal,
                RootText = "Hashut's Bulwark: for 8s take half damage from physical attacks, your weapon burns with Hashut's fire, and troops within 10 paces will not break. Lasts 1s longer per 100 Athletics. (Charges by dealing melee and ranged damage, twice as fast by taking damage. At most once every 30 seconds.)",
                RootMutations = new List<Mutation>
                {
                    new Mutation // duration scales with Athletics, as TOR's Ironbreaker root does for Impenetrable
                    {
                        MutationTargetType = typeof(TriggeredEffectTemplate),
                        MutationTargetOriginalId = "dz_apply_hashuts_bulwark",
                        PropertyName = "ImbuedStatusEffectDuration",
                        PropertyValue = (choice, originalValue, agent) => CareerHelper.AddSkillEffectToValue(choice, agent, new List<SkillObject> { DefaultSkills.Athletics }, 0.01f),
                        MutationType = OperationType.Add,
                    },
                },
                Groups =
                {
                    Group("DzAshSwornOath", "Ash-Sworn Oath", 1,
                        "Hashut's Bulwark lasts 3 seconds longer.",
                        new[] { AddTo(typeof(TriggeredEffectTemplate), "dz_apply_hashuts_bulwark", "ImbuedStatusEffectDuration", 3f) },
                        Health(10), Damage(DamageType.Physical, 5, AttackTypeMask.Melee), Resist(DamageType.Physical, 10, AttackTypeMask.Melee), ShrugOff(15)),
                    Group("DzFireglaiveDrill", "Fireglaive Drill", 1,
                        "While Hashut's Bulwark lasts, you deal +25% ranged damage.", null,
                        Damage(DamageType.Fire, 10, AttackTypeMask.Ranged), Ammo(3), TroopSkills(20, "Gunpowder and Polearm", Dz, "Gunpowder", nameof(DefaultSkills.Polearm)), Health(10)),
                    Group("DzHellshieldWall", "Hellshield Wall", 2,
                        "Troops steadied by Hashut's Bulwark also gain +15% physical resistance.", null,
                        Health(15), Resist(DamageType.Physical, 10, AttackTypeMask.Ranged), TroopSkill(20, nameof(DefaultSkills.OneHanded), "One-Handed"),
                        TroopResist(DamageType.Physical, 10, AttackTypeMask.Ranged, DzLabel, Dz)),
                    Group("DzWardenOfTheZiggurat", "Warden of the Ziggurat", 2,
                        "Hashut's Bulwark steadies troops within 20 paces instead of 10, and the Infernal Guard among them wield burning weapons.", null,
                        BlackshardUpgrade(20), Companions(5), TroopSkill(20, nameof(DefaultSkills.TwoHanded), "Two-Handed"), PartySize(25)),
                    Group("DzBloodOfTheFurnace", "Blood of the Furnace", 2,
                        "Hashut's Bulwark also gives you +50% fire resistance and heals you 3 HP a second while it lasts.", null,
                        Resist(DamageType.Fire, 20, AttackTypeMask.All), Health(15), HealingRate(2), SwingSpeed(10)),
                    Group("DzDeathmask", "Deathmask", 3,
                        "Enemies within 10 paces lose 15 morale when you call Hashut's Bulwark.", null,
                        Damage(DamageType.Physical, 10, AttackTypeMask.Melee), Penetration(20, AttackTypeMask.Melee), Health(20), KillMorale(20)),
                    Group("DzIronWillOfHashut", "Iron Will of Hashut", 3,
                        // capped at 65% (Anders 2026-12-10; was 75%, which with the tree's other resistances passed 100%)
                        "Hashut's Bulwark cuts the physical damage you take by 65% instead of 50%, and you start every battle with it half charged.",
                        new[] { AddTo(typeof(StatusEffectTemplate), "dz_bulwark_resistance", "BaseEffectValue", 0.15f) },
                        Health(25), Resist(DamageType.Physical, 10, AttackTypeMask.Melee), Damage(DamageType.Fire, 10, AttackTypeMask.Melee),
                        // the Dawi-Zharr themselves only, not their greenskins (Anders 2026-12-10)
                        TroopResist(DamageType.All, 10, AttackTypeMask.All, DzDwarfLabel, DzDwarf)),
                },
            };
            yield return new CareerSpec
            {
                Career = engineer,
                RootText = "Daemonic Overcharge: for 20s, artillery crewed within 25 paces of you reloads twice as fast (never under 7s) and nearby troops deal 20% more ranged damage. Lasts 1s longer per 50 Engineering. (Charges by ranged damage from your party, double from your own. At most once every 75 seconds.)",
                RootMutations = new List<Mutation>
                {
                    new Mutation // aura duration scales with Engineering
                    {
                        MutationTargetType = typeof(AbilityTemplate),
                        MutationTargetOriginalId = CareerAbilities.OverchargeAbility,
                        PropertyName = "Duration",
                        PropertyValue = (choice, originalValue, agent) => CareerHelper.AddSkillEffectToValue(choice, agent, new List<SkillObject> { DefaultSkills.Engineering }, 0.02f),
                        MutationType = OperationType.Add,
                    },
                },
                // Anders 2026-12-01: Obsidian Skin (spell tier 2) and Burning Wrath (tier 1), so Entry level suffices.
                Tier3 = hero => CareerAbilities.GrantSpells(hero, SpellCastingLevel.Entry, "DZObsidianSkin", "DZBurningWrath"),
                Groups =
                {
                    Group("DzHellforgeApprentice", "Hellforge Apprentice", 1,
                        "Daemonic Overcharge lasts 5 seconds longer.",
                        new[] { AddTo(typeof(AbilityTemplate), CareerAbilities.OverchargeAbility, "Duration", 5f) },
                        Damage(DamageType.Magical, 5, AttackTypeMask.Ranged), MapSpeed(1), Resist(DamageType.Fire, 15, AttackTypeMask.Spell), Companions(5)),
                    Group("DzBlackPowder", "Black Powder", 1,
                        "Daemonic Overcharge gives +30% ranged damage instead of +20%, and every shot fired in it carries an extra 15% of its damage as magic damage.", null,
                        Damage(DamageType.Physical, 10, AttackTypeMask.Ranged), Ammo(3), TroopSkill(20, "Gunpowder", "Gunpowder"), Accuracy(15)),
                    Group("DzDaemonBoundEngines", "Daemon-Bound Engines", 2,
                        "Overcharged artillery reloads in 35% of its usual time instead of 50%, but never under 7s.", null,
                        TroopDamage(DamageType.Fire, 10, AttackTypeMask.Ranged, EngineerLabel, InfernalEngineer), PartySize(25), Damage(DamageType.Magical, 10, AttackTypeMask.Ranged),
                        TroopSkills(20, "Gunpowder", InfernalEngineer, "Gunpowder")),
                    Group("DzInfernalEngineers", "Infernal Engineers", 2,
                        "Daemonic Overcharge reaches troops within 40 paces instead of 25.", null,
                        Companions(5), TroopWages(25, EngineerLabel, InfernalEngineer), TroopResist(DamageType.Physical, 10, AttackTypeMask.All, EngineerLabel, InfernalEngineer), Health(10)),
                    Group("DzSiegeMaster", "Siege Master", 2,
                        "Troops in Daemonic Overcharge also reload crossbows and guns 25% faster.", null,
                        PartySize(50), Health(15), TroopSkill(20, nameof(DefaultSkills.Athletics), "Athletics"), BlackshardUpgrade(20)),
                    Group("DzHellcannonForging", "Hellcannon Forging", 3,
                        "Troops in Daemonic Overcharge will not break and gain +20% fire resistance.", null,
                        Damage(DamageType.Fire, 15, AttackTypeMask.Ranged), Penetration(20, AttackTypeMask.Ranged), Health(20),
                        TroopDamage(DamageType.Magical, 10, AttackTypeMask.Ranged, DzLabel, Dz)),
                    Group("DzMasterOfTheForge", "Master of the Forge", 3,
                        "Daemonic Overcharge charges 50% faster and is ready again 15 seconds sooner.",
                        new[] { AddTo(typeof(AbilityTemplate), CareerAbilities.OverchargeAbility, "CoolDown", -15f) },
                        Health(25), BlackshardGain(3), Resist(DamageType.Fire, 20, AttackTypeMask.Spell), BlackshardUpgrade(25)),
                },
            };
            yield return new CareerSpec
            {
                Career = daemonsmith,
                RootText = "Killing Fire: for 10s, fire pulses from you every second, burning enemies within 6 paces for 10 damage, plus 5 per point of Winds of Magic regeneration. Lasts 1s longer per 50 Spellcraft. (Charges over time, and faster by dealing spell damage. At most once every 60 seconds.)",
                RootMutations = new List<Mutation>
                {
                    new Mutation // duration scales with Spellcraft
                    {
                        MutationTargetType = typeof(AbilityTemplate),
                        MutationTargetOriginalId = CareerAbilities.KillingFireAbility,
                        PropertyName = "Duration",
                        PropertyValue = (choice, originalValue, agent) => CareerHelper.AddSkillEffectToValue(choice, agent, new List<SkillObject> { TORSkills.Spellcraft }, 0.02f),
                        MutationType = OperationType.Add,
                    },
                },
                // No tier 1 spells (Anders 2026-12-02: the career "should start only knowing the burning wrath spell").
                // Tier 1 opens at once (the first time the career screen opens), so its reward was part of the start.
                // Dark Subjugation and Curse of Hashut (spell tier 2, open to an Entry caster) are now learned from
                // the Daemonsmith trainers (DaemonsmithTrainerBehavior.cs).
                Tier2 = hero => CareerAbilities.GrantSpells(hero, SpellCastingLevel.Adept, "DZObsidianSkin", "DZHashutsFury"),
                Tier3 = hero => CareerAbilities.GrantSpells(hero, SpellCastingLevel.Adept, "DZAshStorm", "DZFlamesOfAzgorh"),
                // The passives add up to 35 Winds, 1 recharge, 25% cooldown and 25% fire, inside the range of TOR's casters
                // (2026-12-24; were 50, 2, 40% and 40%). Heavy armour without burden stays.
                Groups =
                {
                    Group("DzRitesOfHashut", "Rites of Hashut", 1,
                        "Killing Fire lasts 3 seconds longer.",
                        new[] { AddTo(typeof(AbilityTemplate), CareerAbilities.KillingFireAbility, "Duration", 3f) },
                        Winds(5), Damage(DamageType.Fire, 5, AttackTypeMask.Spell), Resist(DamageType.Magical, 10, AttackTypeMask.Spell), Cooldown(5)),
                    Group("DzBloodOffering", "Blood Offering", 1,
                        "Each enemy Killing Fire kills restores 2 Winds of Magic.", null,
                        Winds(5), BlackshardGain(2), BuffDuration(10), Damage(DamageType.Magical, 5, AttackTypeMask.Spell)),
                    Group("DzDaemonicBinding", "Daemonic Binding", 2,
                        "Enemies Killing Fire touches keep burning for 4 seconds.", null,
                        Winds(5), Cooldown(5), DebuffDuration(15), BuffDuration(15)),
                    Group("DzCurseOfStone", "Obsidian Flesh", 2,
                        "While Killing Fire burns, your skin turns to obsidian: +40% physical resistance.", null,
                        // power for the curse's price (SorcerersCurse.cs); was physical resistance and hitpoints (2026-12-10)
                        Damage(DamageType.Fire, 5, AttackTypeMask.Spell), Damage(DamageType.Magical, 10, AttackTypeMask.Spell), Winds(5), Cooldown(5)),
                    Group("DzAshenConclave", "Ashen Conclave", 2,
                        "Killing Fire reaches 9 paces instead of 6.", null,
                        Companions(5), WindsRegen(0.5f), SpellRadius(10), Winds(5)),
                    Group("DzZigguratOfZharrNaggrund", "Ziggurat of Zharr-Naggrund", 3,
                        "Killing Fire deals 5 more damage with each pulse, and each pulse costs the enemies in it 3 morale.", null,
                        PartySize(50), PartyMorale(10), Damage(DamageType.Fire, 5, AttackTypeMask.Spell), Winds(5)),
                    Group("DzAvatarOfHashut", "Avatar of Hashut", 3,
                        "When Killing Fire ends it erupts, spending half your remaining Winds of Magic: 3 damage per point spent to enemies within 9 paces.", null,
                        Damage(DamageType.Fire, 10, AttackTypeMask.Spell), Cooldown(10), Winds(5), WindsRegen(0.5f)),
                },
            };
            yield return new CareerSpec
            {
                Career = taskmaster,
                RootText = "Taskmaster's Lash: goblins, hobgoblins and Black Orcs around you are driven for 12s. It grows with your career tier: at tier 1 they get +10% melee damage, +7.5% attack speed, +7.5% physical resistance, +10 combat skills and +15 morale; at tier 2 +15%, +11%, +11%, +20 and +20; at tier 3 +20%, +15%, +15%, +30 and +25. Range 10 paces, +1 per 20 Leadership; duration +1s per 33 Leadership. (Charges by damage your greenskin troops deal, and by your own melee hits; quickest at tier 1, slowest at tier 3. At most once every 50 seconds.)",
                RootMutations = new List<Mutation>
                {
                    new Mutation // duration grows with Leadership (the range grows in TaskmastersLashScript)
                    {
                        MutationTargetType = typeof(TriggeredEffectTemplate),
                        MutationTargetOriginalId = "dz_apply_taskmasters_lash",
                        PropertyName = "ImbuedStatusEffectDuration",
                        PropertyValue = (choice, originalValue, agent) => CareerHelper.AddSkillEffectToValue(choice, agent, new List<SkillObject> { DefaultSkills.Leadership }, 0.03f),
                        MutationType = OperationType.Add,
                    },
                },
                Groups =
                {
                    Group("DzCrackOfTheWhip", "Crack of the Whip", 1,
                        "Taskmaster's Lash lasts 4 seconds longer.",
                        new[] { AddTo(typeof(TriggeredEffectTemplate), "dz_apply_taskmasters_lash", "ImbuedStatusEffectDuration", 4f) },
                        Health(10), Damage(DamageType.Physical, 5, AttackTypeMask.Melee), GreenskinSkill(20, nameof(DefaultSkills.OneHanded), "One-Handed"), ShrugOff(15)),
                    Group("DzSlaveDrivers", "Slave Drivers", 1,
                        "Taskmaster's Lash reaches 10 paces farther.", null,
                        PartySize(25), MapSpeed(1), PartyWeight(20, GreenskinLabel, Greenskin), GreenskinSkill(20, nameof(DefaultSkills.Athletics), "Athletics")),
                    Group("DzHobgoblinCutthroats", "Hobgoblin Cutthroats", 2,
                        "Lashed greenskins also deal +20% ranged damage.", null,
                        GreenskinSkill(20, nameof(DefaultSkills.Throwing), "Throwing"), GreenskinSkill(20, nameof(DefaultSkills.Bow), "Bow"), Health(15),
                        TroopDamage(DamageType.Physical, 10, AttackTypeMask.Ranged, GreenskinLabel, Greenskin)),
                    Group("DzBlackOrcPens", "Black Orc Pens", 2,
                        "Lashed Black Orcs also gain +20% physical resistance.", null,
                        TroopSkills(20, "Two-Handed and Polearm", Greenskin, nameof(DefaultSkills.TwoHanded), nameof(DefaultSkills.Polearm)), Health(15),
                        TroopResist(DamageType.Physical, 15, AttackTypeMask.All, "Black Orc troops", BlackOrc), Damage(DamageType.Physical, 5, AttackTypeMask.Melee)),
                    Group("DzChainGangs", "Chain Gangs", 2,
                        "Lashed greenskins heal 2 HP a second while the Lash lasts.", null,
                        PartySize(50), TroopWages(25, GreenskinLabel, Greenskin), Health(10), Companions(5)),
                    Group("DzOverseerOfZharr", "Overseer of Zharr-Naggrund", 3,
                        "Taskmaster's Lash restores 50 morale instead of 25, and lashed greenskins will not break.", null,
                        GreenskinSkill(30, nameof(DefaultSkills.Athletics), "Athletics"), Damage(DamageType.Physical, 10, AttackTypeMask.Melee), Health(20),
                        TroopDamage(DamageType.Physical, 10, AttackTypeMask.Melee, GreenskinLabel, Greenskin)),
                    Group("DzWhipOfHashut", "Whip of Hashut", 3,
                        "Lashed greenskins' weapons burn with Hashut's fire, and Taskmaster's Lash charges 25% faster and is ready again 10 seconds sooner.",
                        new[] { AddTo(typeof(AbilityTemplate), CareerAbilities.LashAbility, "CoolDown", -10f) },
                        Health(25), SwingSpeed(10), Damage(DamageType.Fire, 10, AttackTypeMask.Melee), Penetration(20, AttackTypeMask.Melee)),
                },
            };
        }

        private static GroupSpec Group(string id, string name, int tier, string keystoneText, Mutation[] keystoneMutations, params (string, Func<Passive>)[] passives)
        {
            var group = new GroupSpec { Id = id, Name = name, Tier = tier, KeystoneText = keystoneText };
            if (keystoneMutations != null) group.KeystoneMutations.AddRange(keystoneMutations);
            group.Passives.AddRange(passives);
            return group;
        }

        /// <summary>A keystone mutation that adds a fixed amount to a float or whole number property (TOR's OperationType.Add).</summary>
        private static Mutation AddTo(Type target, string originalId, string property, float amount) => new Mutation
        {
            MutationTargetType = target,
            MutationTargetOriginalId = originalId,
            PropertyName = property,
            PropertyValue = (choice, originalValue, agent) => amount,
            MutationType = OperationType.Add,
        };

        // Troop filters for troop passives. Troops only: TOR applies troop skills to non-hero troops of the main
        // party, troop damage and resistance to its agents other than the player.
        private const string DzLabel = "all Dawi Zharr troops";
        private const string EngineerLabel = "Infernal Engineer troops";
        private const string GreenskinLabel = "goblin, hobgoblin and Black Orc troops";
        private static bool Dz(CharacterObject c) => c != null && !c.IsHero && c.Culture?.StringId == CultureGaps.CultureId;
        private const string DzDwarfLabel = "Dawi Zharr dwarf troops";
        private static bool DzDwarf(CharacterObject c) => Dz(c) && DawiZharrRace.Is(c);
        private static bool InfernalEngineer(CharacterObject c) => c != null && !c.IsHero && c.StringId.Contains("infernal_engineer");
        private static bool BlackOrc(CharacterObject c) => c != null && !c.IsHero && c.StringId.Contains("black_orc");
        private static bool Greenskin(CharacterObject c) => c != null && !c.IsHero && Greenskins.Is(c);

        // Generic TOR passives, in the forms and wording TOR's own careers use them (checked at 9df5442).
        private static string Attack(AttackTypeMask mask) => mask switch
        {
            AttackTypeMask.Melee => "melee",
            AttackTypeMask.Ranged => "ranged",
            AttackTypeMask.Spell => "spell",
            AttackTypeMask.All => "all",
            _ => mask.ToString().ToLowerInvariant(),
        };
        private static string Kind(DamageType type) => type == DamageType.Magical ? "Magic" : type.ToString();

        private static (string, Func<Passive>) Health(int n) =>
            ($"+{n} personal Hitpoints.", () => new Passive(n, PassiveEffectType.Health));
        private static (string, Func<Passive>) Damage(DamageType type, int pct, AttackTypeMask mask) =>
            ($"+{pct}% personal {Attack(mask)} '{Kind(type)}' damage.", () => new Passive(PassiveEffectType.Damage, new DamageProportionTuple(type, pct), mask));
        private static (string, Func<Passive>) Resist(DamageType type, int pct, AttackTypeMask mask) =>
            (mask == AttackTypeMask.All ? $"+{pct}% personal '{Kind(type)} Resistance'." : $"+{pct}% personal '{Kind(type)} Resistance' against {Attack(mask)} attacks.",
             () => new Passive(PassiveEffectType.Resistance, new DamageProportionTuple(type, pct), mask));
        private static (string, Func<Passive>) ShrugOff(int n) =>
            ($"Hits below {n} damage no longer stagger you.", () => new Passive(n, PassiveEffectType.ShruggedOff));
        private static (string, Func<Passive>) SwingSpeed(int pct) =>
            ($"+{pct}% personal weapon swing speed.", () => new Passive(pct, PassiveEffectType.SwingSpeed, true));
        private static (string, Func<Passive>) Penetration(int pct, AttackTypeMask mask) =>
            ($"+{pct}% personal 'Armour Penetration' for {Attack(mask)} attacks.", () => new Passive(-pct, PassiveEffectType.ArmorPenetration, mask));
        private static (string, Func<Passive>) MapSpeed(int n) =>
            ($"+{n} party move speed on campaign map.", () => new Passive(n, PassiveEffectType.PartyMovementSpeed));
        private static (string, Func<Passive>) PartySize(int n) =>
            ($"+{n} party size.", () => new Passive(n, PassiveEffectType.PartySize));
        private static (string, Func<Passive>) Companions(int n) =>
            ($"+{n} Companion limit.", () => new Passive(n, PassiveEffectType.CompanionLimit));
        private static (string, Func<Passive>) Winds(int n) =>
            ($"+{n} personal max 'Winds of Magic' capacity.", () => new Passive(n, PassiveEffectType.WindsOfMagic));
        private static (string, Func<Passive>) WindsRegen(float n) =>
            ($"+{n.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} 'Winds of Magic' recharge rate.", () => new Passive(n, PassiveEffectType.WindsRegeneration));
        private static (string, Func<Passive>) Cooldown(int pct) =>
            ($"-{pct}% spell cooldowns.", () => new Passive(-pct, PassiveEffectType.WindsCooldownReduction, true));
        private static (string, Func<Passive>) DebuffDuration(int pct) =>
            ($"+{pct}% duration of your hexes.", () => new Passive(pct, PassiveEffectType.DebuffDuration, true));
        // TOR applies BuffDuration to every Augment ability of the player; only the Daemonsmith has it, whose career
        // ability is not an Augment, so it reaches Obsidian Skin and Hashut's Fury. TOR's own passives pass 0.20f
        // with asPercent, which divides it to 0.2%; ours passes whole percent.
        private static (string, Func<Passive>) BuffDuration(int pct) =>
            ($"+{pct}% duration of your 'Augment' spells (Obsidian Skin, Hashut's Fury).", () => new Passive(pct, PassiveEffectType.BuffDuration, true));
        private static (string, Func<Passive>) SpellRadius(int pct) =>
            ($"+{pct}% spell radius.", () => new Passive(pct, PassiveEffectType.SpellRadius, true));
        private static (string, Func<Passive>) Ammo(int n) =>
            ($"+{n} extra ammo per ammunition pouch, or quiver you equip.", () => new Passive(n, PassiveEffectType.Ammo));
        private static (string, Func<Passive>) Accuracy(int pct) =>
            ($"Personal ranged weapons receive +{pct}% accuracy.", () => new Passive(-pct, PassiveEffectType.AccuracyPenalty, true));
        private static (string, Func<Passive>) MoveSpeed(int pct) =>
            ($"{(pct >= 0 ? "+" : "")}{pct}% personal movement speed.", () => new Passive(pct, PassiveEffectType.MovementSpeed, true));
        private static (string, Func<Passive>) HealingRate(int n) =>
            ($"Personal healing rate increased by +{n}.", () => new Passive(n, PassiveEffectType.HealthRegeneration));
        private static (string, Func<Passive>) PartyMorale(int n) =>
            ($"+{n} 'Morale' for all troops.", () => new Passive(n, PassiveEffectType.TroopMorale, false, null, true));
        private static (string, Func<Passive>) KillMorale(int pct) =>
            ($"Your kills cause {pct}% more morale damage to enemies.", () => new Passive(PassiveEffectType.MoraleDamageToEnemyOnKill,
                new DamageProportionTuple(DamageType.All, pct), AttackTypeMask.All, (attacker, victim, mask) => attacker != null && attacker.IsMainAgent));
        // Blackshard is the Dawi-Zharr culture resource (CultureGaps.BlackshardResource), which TOR's
        // CustomResourceGain and CustomResourceUpgradeCostModifier passives act on for a Dawi-Zharr player.
        private static (string, Func<Passive>) BlackshardGain(int n) =>
            ($"+{n} daily 'Blackshard'.", () => new Passive(n, PassiveEffectType.CustomResourceGain));
        // Blackshard is paid on promotion since 2026-12-10, so the old upkeep discounts cut the promotion cost instead
        // (TOR's Necromancer and Orc Boss use the same passive for Dark Energy and Teef).
        private static (string, Func<Passive>) BlackshardUpgrade(int pct) =>
            ($"-{pct}% 'Blackshard' cost for promoting troops.", () => new Passive(-pct, PassiveEffectType.CustomResourceUpgradeCostModifier, true));
        private static (string, Func<Passive>) TroopWages(int pct, string label, Func<CharacterObject, bool> filter) =>
            ($"-{pct}% wages for {label}.", () => new Passive(-pct, PassiveEffectType.TroopWages, true, c => filter(c)));
        private static (string, Func<Passive>) PartyWeight(int pct, string label, Func<CharacterObject, bool> filter) =>
            ($"{char.ToUpperInvariant(label[0])}{label.Substring(1)} take {pct}% less party room.", () => new Passive(pct / 100f, PassiveEffectType.UnitPartyWeight, false, c => filter(c)));
        private static (string, Func<Passive>) TroopDamage(DamageType type, int pct, AttackTypeMask mask, string label, Func<CharacterObject, bool> filter) =>
            ($"+{pct}% {Attack(mask)} '{Kind(type)}' damage for {label}.", () => new Passive(PassiveEffectType.TroopDamage, new DamageProportionTuple(type, pct), mask,
                (attacker, victim, m) => filter(attacker?.Character as CharacterObject)));
        private static (string, Func<Passive>) TroopResist(DamageType type, int pct, AttackTypeMask mask, string label, Func<CharacterObject, bool> filter) =>
            (mask == AttackTypeMask.All ? $"+{pct}% '{Kind(type)} Resistance' for {label}." : $"+{pct}% '{Kind(type)} Resistance' against {Attack(mask)} attacks for {label}.",
             () => new Passive(PassiveEffectType.TroopResistance, new DamageProportionTuple(type, pct), mask,
                (attacker, victim, m) => filter(victim?.Character as CharacterObject)));
        private static (string, Func<Passive>) GreenskinSkill(int n, string skillId, string skillName) =>
            ($"+{n} {skillName} skill for {GreenskinLabel}.", () => new Passive(n, skillId, character => Greenskins.Is(character)));
        private static (string, Func<Passive>) TroopSkill(int n, string skillId, string skillName) =>
            ($"+{n} {skillName} skill for {DzLabel}.", () => new Passive(n, skillId, character => character?.Culture?.StringId == CultureGaps.CultureId));
        private static (string, Func<Passive>) TroopSkills(int n, string skillNames, Func<CharacterObject, bool> filter, params string[] skillIds)
        {
            string label = filter == Dz ? DzLabel : filter == InfernalEngineer ? EngineerLabel : GreenskinLabel;
            return ($"+{n} {skillNames} skill for {label}.", () => new Passive(n, skillIds.ToList(), c => filter(c)));
        }
    }

    /// <summary>
    /// Party size passives take effect at once (Anders 2026-12-02: "+20 party size did nothing"). The game caches a
    /// party's size limit (PartyBase.PartySizeLimit) and recalculates it only when the party's roster changes
    /// (_partyMemberSizeLastCheckVersion against MemberRoster.VersionNo), so a party size passive taken on the career
    /// screen showed up only after the next recruit, death or upgrade. When the main hero gains or loses a career
    /// choice, the main party's cached limit is cleared. Harmless for TOR's careers, which have the same delay.
    /// </summary>
    [HarmonyPatch]
    internal static class PartySizeRefresh
    {
        private static readonly AccessTools.FieldRef<TaleWorlds.CampaignSystem.Party.PartyBase, int> LastCheckVersion =
            Lookup.Find("party size passives at once", () => AccessTools.FieldRefAccess<TaleWorlds.CampaignSystem.Party.PartyBase, int>("_partyMemberSizeLastCheckVersion"));

        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(HeroExtensions), nameof(HeroExtensions.TryAddCareerChoice));
            yield return AccessTools.Method(typeof(HeroExtensions), nameof(HeroExtensions.TryRemoveCareerChoice));
        }

        private static void Postfix(Hero __0, bool __result)
        {
            if (LastCheckVersion == null || !__result || __0 != Hero.MainHero) return;
            var party = TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.Party;
            if (party != null) LastCheckVersion(party) = -1;
        }
    }

    /// <summary>
    /// The career screen shows the sprite "CareerSystem\Illustrations\&lt;career id&gt;" (CareerObjectVM), which only
    /// TOR's careers have. Ours register their own (UiSprites.cs); a career whose illustration failed to load
    /// borrows a TOR one instead.
    /// </summary>
    [HarmonyPatch(typeof(CareerObjectVM), MethodType.Constructor, typeof(CareerObject))]
    internal static class CareerIllustration
    {
        private static void Postfix(CareerObjectVM __instance, CareerObject career)
        {
            string borrowed = career?.StringId switch
            {
                DawiZharrCareers.SeneschalId => "Ironbreaker",
                DawiZharrCareers.HellforgeEngineerId => "Runelord",
                DawiZharrCareers.DaemonsmithId => "Necrarch",
                DawiZharrCareers.TaskmasterId => "OrcBoss",
                _ => null,
            };
            if (borrowed == null || UiSprites.Has(UiSprites.CareerIllustrations + career.StringId)) return;
            __instance.SpriteName = UiSprites.CareerIllustrations + borrowed;
        }
    }

    /// <summary>
    /// The career start: TOR grants careers by profession in TORCharacterCreationContentHandler.ApplyProfessionBonuses
    /// and gives the Mercenary career to any hero still without one at its end. Granting ours first (prefix) keeps
    /// TOR's switch from matching and its fallback from running. Daemonsmiths get TOR's entry spellcaster setup
    /// (as TOR's Magister apprentice) with the Lore of Hashut and Burning Wrath. If our careers failed to register,
    /// nothing happens and TOR's Mercenary fallback applies.
    /// </summary>
    [HarmonyPatch(typeof(TORCharacterCreationContentHandler), "ApplyProfessionBonuses")]
    internal static class StartingCareer
    {
        private static readonly AccessTools.FieldRef<TORCharacterCreationContentHandler, string> Profession =
            AccessTools.FieldRefAccess<TORCharacterCreationContentHandler, string>("_selectedProfessionId");

        private static CareerObject CareerFor(string professionId) => professionId switch
        {
            "option_3_dz_infernal_guard" => DawiZharrCareers.Seneschal,
            "option_3_dz_overseer" => DawiZharrCareers.Taskmaster, // Anders 2026-12-02 (was Seneschal)
            "option_3_dz_engineer" => DawiZharrCareers.HellforgeEngineer,
            "option_3_dz_acolyte" => DawiZharrCareers.Daemonsmith,
            _ => null,
        };

        private static void Prefix(TORCharacterCreationContentHandler __instance)
        {
            try
            {
                var hero = Hero.MainHero;
                if (hero?.Culture?.StringId != CultureGaps.CultureId) return;
                var career = CareerFor(Profession(__instance));
                if (career == null) return;
                if (career == DawiZharrCareers.Daemonsmith)
                {
                    hero.AddAttribute("SpellCaster");
                    hero.AddAbility("DZBurningWrath");
                    hero.AddKnownLore(TOR_DawiZharr.Spells.LoreOfHashut.LoreId);
                    hero.AddKnownLore(TOR_DawiZharr.Spells.LoreOfHashut.MinorMagic); // as TOR's college casters
                    hero.SetSpellCastingLevel(SpellCastingLevel.Entry);
                    // at least 25, keeping what the creation menus gave (2026-12-10: SetInitialSkillLevel sets, not adds)
                    hero.HeroDeveloper.SetInitialSkillLevel(TORSkills.Spellcraft, Math.Max(25, hero.GetSkillValue(TORSkills.Spellcraft)));
                    hero.HeroDeveloper.AddPerk(TORPerks.Spellcraft.EntrySpells);
                }
                hero.AddCareer(career);
                ModLog.Info("career start: " + career.StringId);
            }
            catch (Exception e)
            {
                ModLog.Error("could not grant the Dawi Zharr career: " + e.Message);
            }
        }
    }
}
