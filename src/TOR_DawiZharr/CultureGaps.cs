// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TOR_Core.CampaignMechanics.ServeAsAHireling;
using TOR_Core.CharacterDevelopment;
using TOR_Core.Extensions;
using TOR_Core.Models;
using TOR_Core.Utilities;

namespace TOR_DawiZharr
{
    /// <summary>
    /// TOR gives some cultures bonuses keyed by culture id (TORConstants.Cultures). The Dawi-Zharr culture is unknown
    /// to TOR, so where TOR balanced a settlement around such a bonus, this fills the gap for our culture.
    /// Checked against TOR_Core's development branch for TOR v1.3.15.
    /// </summary>
    internal static class CultureGaps
    {
        public const string CultureId = "dawi_zharr";

        /// <summary>
        /// Food. TORSettlementFoodModel.CalculateTownFoodStocksChange gives greenskin-owned greenskin camps +60
        /// ("Squigherds") and dwarf-owned karaks +75. The Red Eye holdings we take over are greenskin camps balanced
        /// around that +60: their villages make little food (mines, lumber, wolf farms). Under Dawi-Zharr owners they
        /// lost the bonus and starved (seen 2026-12-01). Our towns and castles get the same +60.
        /// </summary>
        [HarmonyPatch(typeof(TORSettlementFoodModel), nameof(TORSettlementFoodModel.CalculateTownFoodStocksChange))]
        internal static class SlaveRationsFood
        {
            public const float Bonus = 60f;

            private static void Postfix(Town town, ref ExplainedNumber __result)
            {
                var settlement = town?.Settlement;
                if (settlement == null || !(settlement.IsTown || settlement.IsCastle)) return;
                if (settlement.OwnerClan?.Culture?.StringId != CultureId) return;
                __result.Add(Bonus, new TextObject("{=str_dz_food_slave_rations}Slave Rations"));
            }
        }

        /// <summary>
        /// Hiring. TORHiringCompatibilityModel decides, by the player's culture, whose notables the player may recruit
        /// from and whose wanderers he may hire; any culture it does not list gets false, so nobody could recruit in
        /// Dawi-Zharr towns (seen 2026-12-01). Anders's rules (2026-12-01): only Dawi-Zharr and Chaos players may hire
        /// Dawi-Zharr; a Dawi-Zharr player may recruit Dawi-Zharr, Greenskins and Chaos (greenskin companions no longer, 2026-12-24). TOR's rule that cross-culture
        /// recruiting is not allowed from castle villages or Regiments of Renown applies here too. Cases without a
        /// Dawi-Zharr side keep TOR's answer.
        /// </summary>
        internal static class HiringRules
        {
            /// <summary>true/false when a Dawi-Zharr rule applies, null when TOR's answer should stand.</summary>
            internal static bool? Rule(string playerCulture, string otherCulture)
            {
                if (playerCulture == null || otherCulture == null) return null;
                if (playerCulture == CultureId)
                    return otherCulture == CultureId
                        || otherCulture == TORConstants.Cultures.GREENSKIN
                        || otherCulture == TORConstants.Cultures.CHAOS;
                if (otherCulture == CultureId)
                    return playerCulture == TORConstants.Cultures.CHAOS;
                return null;
            }

            /// <summary>TOR's "elite pool" sellers: castle-bound villages and Regiment of Renown notables.</summary>
            private static bool HasEliteUnits(Hero seller)
            {
                var settlement = seller?.CurrentSettlement;
                if (settlement == null) return false;
                if (settlement.IsVillage && settlement.Village?.Bound != null && settlement.Village.Bound.IsCastle) return true;
                return settlement.IsRoRSettlement() &&
                       (seller.Occupation == Occupation.Artisan || seller.Occupation == Occupation.Merchant ||
                        seller.Occupation == Occupation.Headman || seller.Occupation == Occupation.RuralNotable);
            }

            [HarmonyPatch(typeof(TORHiringCompatibilityModel), nameof(TORHiringCompatibilityModel.CanPlayerHireTroopFromSeller))]
            internal static class Troops
            {
                private static void Postfix(Hero player, Hero seller, ref bool __result)
                {
                    var playerCulture = player?.Culture?.StringId;
                    var sellerCulture = seller?.Culture?.StringId;
                    var rule = Rule(playerCulture, sellerCulture);
                    if (rule == null) return;
                    __result = rule.Value && (playerCulture == sellerCulture || !HasEliteUnits(seller));
                }
            }

            [HarmonyPatch(typeof(TORHiringCompatibilityModel), nameof(TORHiringCompatibilityModel.CanPlayerHireWanderer))]
            internal static class Wanderers
            {
                private static void Postfix(Hero player, Hero wanderer, ref bool __result)
                {
                    var playerCulture = player?.Culture?.StringId;
                    var wandererCulture = wanderer?.Culture?.StringId;
                    var rule = Rule(playerCulture, wandererCulture);
                    // Anders 2026-12-24: no greenskin companions, only our own hobgoblins and Black Orc (tor_cd_wanderer_2 to _4, of our culture)
                    if (playerCulture == CultureId && wandererCulture == TORConstants.Cultures.GREENSKIN) rule = false;
                    if (rule != null) __result = rule.Value;
                }
            }
        }

        /// <summary>
        /// Town Clansmen (Anders 2026-12-02). The game gives a culture's elite recruit (ours: the Clansman, the only way
        /// into the dwarf tree) only from rural notables of castle-bound villages (DefaultVolunteerModel
        /// .GetBasicVolunteer, which TOR's TORVolunteerModel falls through to): for the Dawi-Zharr that is the three
        /// villages of The Veldt, against many for TOR's Dawi. Artisans and merchants of Dawi-Zharr towns now offer a
        /// Clansman instead of a Hobgoblin Wild one draw in four. The game draws each volunteer slot as it fills, so this
        /// applies to the player and AI lords alike. Parameter by position (__0).
        /// </summary>
        [HarmonyPatch(typeof(TORVolunteerModel), nameof(TORVolunteerModel.GetBasicVolunteer))]
        internal static class TownClansmen
        {
            private const float Chance = 0.25f;

            private static void Postfix(Hero __0, ref CharacterObject __result)
            {
                var seller = __0;
                var culture = seller?.Culture;
                if (culture?.StringId != CultureId || __result == null || __result != culture.BasicTroop) return;
                if (seller.CurrentSettlement?.IsTown != true) return;
                if (seller.Occupation != Occupation.Artisan && seller.Occupation != Occupation.Merchant) return;
                if (culture.EliteBasicTroop != null && MBRandom.RandomFloat < Chance) __result = culture.EliteBasicTroop;
            }
        }

        /// <summary>
        /// Serving as a hireling (Anders 2026-12-02). TOR's ServeAsAHirelingHelpers picks the payout by the player's
        /// culture and sends unknown ones to the plain branch: a flat wage of 25 x level (TOR puts the Dawi with the
        /// Empire, Sylvania and Eonir, whose wage grows with battles fought and days served) and no culture resource
        /// (the Empire, Eonir and Bretonnia earn theirs). Dawi-Zharr players get the Dawi wage, TOR's formula copied
        /// as of the installed build (9df5442), and a Blackshard share: 1 a day, +5% per battle fought by hand, as
        /// TOR's Empire prestige branch. The lord's lines are culture texts (tor_hirelinglord*.dawi_zharr in
        /// dz_strings.xml). Parameters by position; the ref ExplainedNumber is __1.
        /// </summary>
        internal static class Hireling
        {
            private const float BlackshardPerDay = 1f;

            /// <summary>
            /// Camp activities (2026-12-02: TOR showed a developer's reminder on screen
            /// for each of our careers). ServeAsAHirelingActivities builds a dictionary of five trained
            /// skills per career in its constructor, then complains on screen about every career in TORCareers.All
            /// without one. The transpiler adds ours right after the dictionary is assigned, before that check.
            /// The menu texts are tor_hirelingactivity0..4.&lt;career id&gt; in dz_strings.xml.
            /// </summary>
            [HarmonyPatch(typeof(ServeAsAHirelingActivities), MethodType.Constructor)]
            internal static class Activities
            {
                private static System.Collections.Generic.IEnumerable<CodeInstruction> Transpiler(
                    System.Collections.Generic.IEnumerable<CodeInstruction> instructions)
                {
                    int anchors = 0;
                    foreach (var instruction in instructions)
                    {
                        yield return instruction;
                        if (anchors == 0 && instruction.opcode == System.Reflection.Emit.OpCodes.Stfld
                            && instruction.operand is System.Reflection.FieldInfo field && field.Name == "_activitySets")
                        {
                            yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0);
                            yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call,
                                AccessTools.Method(typeof(Activities), nameof(AddOurs)));
                            anchors++;
                        }
                    }
                    if (anchors != 1) ModLog.Error("hireling activities: TOR's activity list not found, ours not added");
                }

                public static void AddOurs(ServeAsAHirelingActivities activities)
                {
                    var sets = activities?._activitySets;
                    if (sets == null) return;
                    Add(sets, Careers.DawiZharrCareers.Seneschal, DefaultSkills.OneHanded, DefaultSkills.TwoHanded,
                        DefaultSkills.Athletics, DefaultSkills.Leadership, DefaultSkills.Tactics);
                    Add(sets, Careers.DawiZharrCareers.HellforgeEngineer, DefaultSkills.Engineering, DefaultSkills.Crafting,
                        TORSkills.GunPowder, DefaultSkills.Steward, DefaultSkills.Athletics);
                    Add(sets, Careers.DawiZharrCareers.Daemonsmith, TORSkills.Spellcraft, TORSkills.Faith,
                        DefaultSkills.Crafting, DefaultSkills.Engineering, DefaultSkills.Medicine);
                    Add(sets, Careers.DawiZharrCareers.Taskmaster, DefaultSkills.Leadership, DefaultSkills.Roguery,
                        DefaultSkills.OneHanded, DefaultSkills.Athletics, DefaultSkills.Steward);
                }

                private static void Add(System.Collections.Generic.Dictionary<TOR_Core.CharacterDevelopment.CareerSystem.CareerObject,
                    System.Collections.Generic.List<SkillObject>> sets, TOR_Core.CharacterDevelopment.CareerSystem.CareerObject career,
                    params SkillObject[] skills)
                {
                    if (career != null && !sets.ContainsKey(career)) sets[career] = new System.Collections.Generic.List<SkillObject>(skills);
                }
            }

            private static ServeAsAHirelingCampaignBehavior Behavior =>
                Campaign.Current?.GetCampaignBehavior<ServeAsAHirelingCampaignBehavior>();

            [HarmonyPatch(typeof(ServeAsAHirelingHelpers), nameof(ServeAsAHirelingHelpers.AddHirelingWage))]
            internal static class Wage
            {
                private static bool Prefix(Hero __0, ref ExplainedNumber __1)
                {
                    var hero = __0;
                    if (hero?.Culture?.StringId != CultureId) return true;
                    var behavior = Behavior;
                    if (behavior == null || hero.PartyBelongedTo == null) return false; // TOR adds nothing then either
                    var wage = new ExplainedNumber(25 * hero.Level);
                    wage.AddFactor(0.1f * behavior.ManuallyFoughtBattles);
                    wage.AddFactor(-0.5f + behavior.DurationInDays / 20);
                    wage.LimitMax(1000f);
                    wage.AddFactor(hero.PartyBelongedTo.GetMemberHeroes().Count - 1);
                    __1.Add(wage.ResultNumber, GameTexts.FindText("tor_hireling_wage"));
                    return false;
                }
            }

            [HarmonyPatch(typeof(ServeAsAHirelingHelpers), nameof(ServeAsAHirelingHelpers.AddHirelingCustomResourceBenefits))]
            internal static class BlackshardShare
            {
                private static bool Prefix(Hero __0, ref ExplainedNumber __1)
                {
                    var hero = __0;
                    if (hero != Hero.MainHero || hero.Culture?.StringId != CultureId) return true;
                    var behavior = Behavior;
                    if (behavior == null) return false;
                    var share = new ExplainedNumber();
                    share.Add(BlackshardPerDay);
                    share.AddFactor(0.05f * behavior.ManuallyFoughtBattles);
                    __1.Add(share.ResultNumber, GameTexts.FindText("tor_custom_resource_dz_hireling"));
                    return false;
                }
            }
        }

        /// <summary>
        /// Pantheon. ReligionObjectHelper.GetPantheon maps culture ids to pantheons and sends unknown ones to Human.
        /// Shrines let a hero pray only when the hero's culture pantheon matches the shrine religion's pantheon, so a
        /// Dawi-Zharr hero could not pray at the (Chaos) Shrine of Hashut (seen 2026-12-01). The Dawi-Zharr belong to
        /// the Chaos pantheon, as their religion says (dz_religions.xml). Parameter by position (__0) so a rename in
        /// TOR does not break the patch.
        /// </summary>
        [HarmonyPatch(typeof(TOR_Core.CampaignMechanics.Religion.ReligionObjectHelper),
            nameof(TOR_Core.CampaignMechanics.Religion.ReligionObjectHelper.GetPantheon))]
        internal static class ChaosPantheon
        {
            private static void Postfix(string __0, ref TOR_Core.CampaignMechanics.Religion.Pantheon __result)
            {
                if (__0 == CultureId) __result = TOR_Core.CampaignMechanics.Religion.Pantheon.Chaos;
            }
        }

        /// <summary>
        /// Armour and Winds of Magic (Anders 2026-12-01). TORAbilityModel.GetWindsRechargeRate cuts a main-party
        /// spellcaster's regen by (armour weight - 5) / 15; TOR spares only vampire companions and players with the
        /// Arkayne or Warden of Talsyn perk (AI lords outside the player's party get a flat rate and no penalty).
        /// Dawi-Zharr casters fight in heavy armour, so they are spared too. Installed TOR (v1.3.15, built 2026-05-28)
        /// returns a plain float with no breakdown, so a postfix cannot cancel only this term: the transpiler passes
        /// the penalty (the method's only Mathf.Max call) through Adjust, which zeroes it for Dawi-Zharr characters.
        /// TOR's development branch changed the method on 2026-06-26. The code put in reads argument 1 as a CharacterObject and a float
        /// from the stack, so on any other signature it would be invalid for every caster: the patch then leaves itself out (Prepare).
        /// </summary>
        [HarmonyPatch(typeof(TORAbilityModel), nameof(TORAbilityModel.GetWindsRechargeRate))]
        internal static class ArmourNoBurden
        {
            private static bool Prepare()
            {
                var methods = typeof(TORAbilityModel).GetMethods(AccessTools.all).Where(m => m.Name == "GetWindsRechargeRate").ToList();
                if (methods.Count == 1 && Fits(methods[0])) return true;
                ModLog.Error("armour-weight exemption for Winds of Magic: TOR changed GetWindsRechargeRate, the rule is off");
                return false;
            }

            internal static bool Fits(System.Reflection.MethodInfo method) =>
                !method.IsStatic && method.ReturnType == typeof(float)
                && method.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(CharacterObject) });

            private static System.Collections.Generic.IEnumerable<CodeInstruction> Transpiler(
                System.Collections.Generic.IEnumerable<CodeInstruction> instructions)
            {
                int anchors = 0;
                foreach (var instruction in instructions)
                {
                    yield return instruction;
                    if ((instruction.opcode == System.Reflection.Emit.OpCodes.Call || instruction.opcode == System.Reflection.Emit.OpCodes.Callvirt)
                        && instruction.operand is System.Reflection.MethodInfo method
                        && method.Name == "Max" && method.DeclaringType?.Name == "Mathf" && method.ReturnType == typeof(float))
                    {
                        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_1); // baseCharacter (arg 0 is the model)
                        yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call,
                            AccessTools.Method(typeof(ArmourNoBurden), nameof(Adjust)));
                        anchors++;
                    }
                }
                if (anchors != 1)
                    ModLog.Error("armour-weight exemption for Winds of Magic: expected 1 anchor in TOR's regen, found " + anchors);
            }

            public static float Adjust(float weightPenalty, CharacterObject character)
            {
                return character?.Culture?.StringId == CultureId ? 0f : weightPenalty;
            }
        }

        /// <summary>
        /// Culture resource. TOR gives each playable culture one custom resource (Prestige, Oath Gold, Teef...) and
        /// many systems read it without a null check: the conversation screen crashed on every map conversation of a
        /// Dawi-Zharr hero (crashlog5, 2026-12-01); the map bar, companion training, skill trainers and enchanting
        /// use it too. Blackshard (Anders 2026-12-01): earned by giving prisoners to Dawi-Zharr settlements, pays the
        /// promotions into the elite lines and buys Black Orcs, engineers and thralls (Blackshard.cs, TaskmasterBehavior.cs). Icon: our black ingot
        /// (UiSprites.cs, Anders 2026-12-01), TOR's dark energy icon if it failed to load. TOR builds its list in CustomResourceManager.Initialize (InitializeGameStarter); we add ours
        /// after. Name and description: tor_custom_resource_name/_description.DzBlackshard in dz_strings.xml.
        /// </summary>
        [HarmonyPatch(typeof(TOR_Core.CampaignMechanics.CustomResources.CustomResourceManager),
            nameof(TOR_Core.CampaignMechanics.CustomResources.CustomResourceManager.Initialize))]
        internal static class CultureResource
        {
            public const string ResourceId = "DzBlackshard";
            private const string FallbackIcon = "darkenergy_icon_45"; // TOR sprite
            // TOR derives the large icon by replacing "_45" with "_100" (CustomResource), matching our two files.
            private static string Icon => UiSprites.Has(UiSprites.BlackshardSmall) ? UiSprites.BlackshardSmall : FallbackIcon;

            private static void Postfix()
            {
                var manager = TOR_Core.CampaignMechanics.CustomResources.CustomResourceManager.Instance;
                var resources = AccessTools.Field(manager?.GetType(), "_resources")?.GetValue(manager)
                    as System.Collections.Generic.Dictionary<string, TOR_Core.CampaignMechanics.CustomResources.CustomResource>;
                if (resources == null) { ModLog.Error("could not add the Dawi Zharr culture resource (conversations will crash)"); return; }
                if (!resources.ContainsKey(ResourceId))
                    resources.Add(ResourceId, new TOR_Core.CampaignMechanics.CustomResources.CustomResource(ResourceId, Icon, CultureId));
            }
        }

        /// <summary>
        /// Names. Bannerlord names a hero from his culture's name list (NameGenerator.GenerateHeroNameAndHeroFullName),
        /// so Dawi-Zharr wanderers and notables of goblin, hobgoblin or orc race got chaos dwarf names (known issue 2).
        /// They now get a name from TOR's greenskin culture list; the full name ("{FIRSTNAME} the Backstabba") is
        /// rebuilt with the game's own GenerateHeroFullName. Only heroes named from now on (existing ones keep theirs).
        /// </summary>
        [HarmonyPatch(typeof(NameGenerator), nameof(NameGenerator.GenerateHeroNameAndHeroFullName))]
        internal static class GreenskinNames
        {
            private static readonly System.Reflection.MethodInfo FullName =
                AccessTools.Method(typeof(NameGenerator), "GenerateHeroFullName");

            private static void Postfix(NameGenerator __instance, Hero hero, ref TextObject firstName, ref TextObject fullName, bool useDeterministicValues)
            {
                try
                {
                    if (hero?.Culture?.StringId != CultureId || !Careers.Greenskins.Is(hero.CharacterObject)) return;
                    var greenskin = TaleWorlds.ObjectSystem.MBObjectManager.Instance?.GetObject<CultureObject>(TORConstants.Cultures.GREENSKIN);
                    var names = greenskin == null ? null : __instance.GetNameListForCulture(greenskin, hero.IsFemale);
                    if (names == null || names.Count == 0) return;
                    var name = names[MBRandom.RandomInt(names.Count)];
                    var full = FullName?.Invoke(__instance, new object[] { hero, name, useDeterministicValues }) as TextObject;
                    firstName = name;
                    if (full != null) fullName = full;
                }
                catch (System.Exception e)
                {
                    ModLog.Error("greenskin name for " + hero?.StringId + " failed: " + e.Message);
                }
            }
        }
    }
}
