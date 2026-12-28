// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TOR_Core.Models;
using TOR_Core.Models.CustomBattleModels;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Bull Centaurs (Anders 2026-12-28: the troop tree, all three in the finished armour for now): one body on a skeleton of its own, man in front,
    /// bull behind, cavalry that is its own horse. Every rule goes by the troops' prefix. His race, bodies and arms are data
    /// (tools/oneoff/gen_bull_centaur_race.py, dz_bull_centaur.xml); his legs BullCentaurLegs.cs and BullCentaurGait.cs; how he runs men down BullCentaurTrample.cs.
    /// All of it was worked out in custom battles with a local test module (docs/BULL_CENTAUR_TESTS.md).
    /// </summary>
    internal static class BullCentaur
    {
        internal const string TroopPrefix = "tor_cd_bull_centaur", FirstTroop = TroopPrefix, Halberdier = TroopPrefix + "_bahal", RaceId = "dz_bull_centaur";
        internal const string ClanId = "dawi_zharr_clan_3";     // the Disciples of Hashut, Astragoth's (Anders 2026-12-24)

        internal static bool Is(BasicCharacterObject who) => who?.StringId?.StartsWith(TroopPrefix, StringComparison.Ordinal) == true;
        internal static bool Is(Agent agent) => agent != null && agent.IsHuman && Is(agent.Character);
    }

    // Anders 2026-12-27: "the bull centaurs should be cavalry units, and move at cavalry speeds not infantry". His troop's group is cavalry (dz_troops.xml),
    // which puts him into the cavalry's formation and makes his party's cavalry faster on the map. Where the game asks a man in battle, it asks whether he has
    // a horse; he is his own.

    /// <summary>The game counts him as cavalry: the room a formation gives each of its men, the enemy's and his own captain's choices. Not in a siege, where
    /// riders fight on foot and he with them.</summary>
    [HarmonyPatch]
    internal static class BullCentaurCountsAsCavalry
    {
        private static bool Prepare() => Targets().Any();

        private static IEnumerable<MethodBase> TargetMethods() => Targets();

        private static IEnumerable<MethodBase> Targets() => new[] { "IsCavalry", "IsCavalryWithoutBanner", "IsInfantry", "IsInfantryWithoutBanner" }
            .Select(n => (MethodBase)AccessTools.Method(typeof(QueryLibrary), n)).Where(m => m != null);

        private static void Postfix(Agent __0, MethodBase __originalMethod, ref bool __result)
        {
            if (!BullCentaur.Is(__0) || __0.Mission?.IsSiegeBattle == true) return;
            // he is never a marksman, so the only thing left to ask is the banner
            __result = __originalMethod.Name.StartsWith("IsCavalry", StringComparison.Ordinal)
                       && (__0.Banner == null || !__originalMethod.Name.EndsWith("WithoutBanner", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// He runs as cavalry rides. As the K'daai (KdaaiSpeed): applied where the game works a man's speed out afresh each time, before TOR's slows and boosts,
    /// so those still count. At 1 the fastest ran 5.6 m/s (2026-12-27); cavalry rides at about 10 to 11.
    /// </summary>
    [HarmonyPatch]
    internal static class BullCentaurSpeed
    {
        private static bool Prepare() => Targets().Any();

        private static IEnumerable<MethodBase> TargetMethods() => Targets();

        private static IEnumerable<MethodBase> Targets() =>
            new[] { "TaleWorlds.MountAndBlade.CustomBattleAgentStatCalculateModel", "SandBox.GameComponents.SandboxAgentStatCalculateModel" }
                .Select(AccessTools.TypeByName).Where(t => t != null)
                .Select(t => (MethodBase)AccessTools.DeclaredMethod(t, "UpdateAgentStats")).Where(m => m != null);

        private static void Postfix(Agent __0, AgentDrivenProperties __1)
        {
            if (__1 == null || !BullCentaur.Is(__0)) return;
            __1.MaxSpeedMultiplier *= DzSettings.BullCentaurSpeedFactor;
            __1.TopSpeedReachDuration /= DzSettings.BullCentaurSpeedFactor;       // his weight would have him gather speed for many seconds
        }
    }

    /// <summary>A horse dies apart from its rider; he is both, so he has more hit points than a man of his level. TOR's minotaur gets 350 this way. Two models:
    /// the campaign's asks the character, the custom battle's the man on the field.</summary>
    internal static class BullCentaurHealth
    {
        private static readonly TaleWorlds.Localization.TextObject Why = new("{=dz_bull_centaur_health}The bull's half");

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORCharacterStatsModel), nameof(TORCharacterStatsModel.MaxHitpoints))]
        internal static class InCampaign
        {
            private static void Postfix(CharacterObject __0, ref ExplainedNumber __result)
            {
                if (BullCentaur.Is(__0)) __result.Add(DzSettings.BullCentaurHitPoints, Why);
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORCustomBattleAgentStatCalculateModel), nameof(TORCustomBattleAgentStatCalculateModel.GetEffectiveMaxHealth))]
        internal static class InCustomBattle
        {
            private static void Postfix(Agent __0, ref float __result)
            {
                if (BullCentaur.Is(__0)) __result += DzSettings.BullCentaurHitPoints;
            }
        }
    }

    /// <summary>A halberd's cut goes on into the next man with 0.3 of its force, as TOR's attribute Slice has it in the campaign (dz_extendedunitproperties.xml).
    /// A custom battle has the game's plain model, which knows no attributes; there two-handed axes go on by themselves, polearms do not.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(CustomAgentApplyDamageModel), nameof(CustomAgentApplyDamageModel.CalculateRemainingMomentum))]
    internal static class BullCentaurSlice
    {
        private const float GoesOn = 0.3f;

        private static void Postfix(float __0, Agent __3, ref float __result)
        {
            if (__3?.Character?.StringId == BullCentaur.Halberdier) __result = Math.Max(__result, __0 * GoesOn);
        }
    }
}
