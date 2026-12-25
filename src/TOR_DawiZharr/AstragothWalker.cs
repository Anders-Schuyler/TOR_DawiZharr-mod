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
using FaceGen = TaleWorlds.Core.FaceGen;
using TOR_Core.Extensions.ExtendedInfoSystem;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Astragoth Ironhand on his iron walker (Anders 2026-12-23: "the walker will be the final goal for astragoth"; docs/BACKLOG.md
    /// "Astragoth's walker"). He is of the race dz_walker (tools/oneoff/gen_walker_race.py: human_skeleton at 1.25x a human), and the whole
    /// walker is his armour. Both are data (dz_lords.xml, his roster). This is the rest:
    /// - His sons: the game copies a son from his father's character, race included. They are dwarfs (MakeDwarf, as a hero is made).
    /// - TOR still treats him as a dwarf (DawiZharrRace.Is asks IsWalker), but no armour made for a dwarf's body fits him.
    /// - Custom battle: the commander tor_cd_custombattle_astragoth gets the lord's spells and traits.
    /// - His walking speed (Speed), and one log line about him in each battle.
    /// </summary>
    internal static class AstragothWalker
    {
        public const string RaceId = "dz_walker";
        public const string Commander = "tor_cd_custombattle_astragoth";
        public const string Hull = "tor_cd_astragoth_walker_body_001";
        private const string Astragoth = "tor_cd_lord_khezdrak";

        private static int _index = -1;

        /// <summary>The race's index, or -1 when the engine did not load it.</summary>
        public static int Index
        {
            get
            {
                if (_index < 0)
                {
                    int i = FaceGen.GetRaceOrDefault(RaceId);
                    _index = i > 0 && FaceGen.GetRaceNames().ElementAtOrDefault(i) == RaceId ? i : int.MaxValue;
                }
                return _index == int.MaxValue ? -1 : _index;
            }
        }

        public static bool IsWalker(BasicCharacterObject character) => character != null && Index > 0 && character.Race == Index;

        /// <summary>Anyone of his race but himself, so a son of his, is a dwarf.</summary>
        internal static void MakeDwarf(Hero hero)
        {
            if (hero?.CharacterObject == null || hero.StringId == Astragoth || DawiZharrRace.Index <= 0 || !IsWalker(hero.CharacterObject)) return;
            hero.CharacterObject.Race = DawiZharrRace.Index;
            ModLog.Info("walker: " + hero.StringId + ", of Astragoth's blood, is a dwarf");
        }

        /// <summary>Custom battle commander: Astragoth's own entry (TorDataMerge, each time TOR loads its units).</summary>
        public static void AddUnitProperties(Dictionary<string, CharacterExtendedInfo> infos)
        {
            if (Index > 0 && infos.TryGetValue(Astragoth, out var own)) infos[Commander] = own;
        }

        /// <summary>
        /// How much faster than a man the walker runs (Anders 2026-12-23: "between cavalry and infantry"). He reached 4.6 m/s
        /// at 1x and 10.0 at 2.2x, cavalry speed, which was too fast; this aims at about 7. Applied where the game works a man's speed out
        /// afresh each time, before TOR's slows and boosts, so those still count and nothing adds up. Only his battle
        /// monster: in halls and towns he is another one (dz_walker_settlement).
        /// </summary>
        internal const float SpeedFactor = 1.55f;

        [PatchAtGameStart]
        [HarmonyPatch]
        internal static class Speed
        {
            private static bool Prepare() => Targets().Any();

            private static IEnumerable<MethodBase> TargetMethods() => Targets();

            private static IEnumerable<MethodBase> Targets() =>
                new[] { "TaleWorlds.MountAndBlade.CustomBattleAgentStatCalculateModel", "SandBox.GameComponents.SandboxAgentStatCalculateModel" }
                    .Select(AccessTools.TypeByName).Where(t => t != null)
                    .Select(t => (MethodBase)AccessTools.DeclaredMethod(t, "UpdateAgentStats")).Where(m => m != null);

            private static void Postfix(Agent __0, AgentDrivenProperties __1)
            {
                if (__1 == null || __0?.Monster?.StringId != RaceId) return;
                __1.MaxSpeedMultiplier *= SpeedFactor;
                __1.TopSpeedReachDuration /= SpeedFactor; // his weight would have him gather speed for many seconds
            }
        }

        /// <summary>One log line per walker in battle, so his real size and speed can be read afterwards.</summary>
        internal sealed class WalkerLogMissionLogic : MissionLogic
        {
            private Agent _walker;
            private float _wait = 1f, _fastest;

            public override void OnAgentBuild(Agent agent, Banner banner)
            {
                if (_walker == null && agent.IsHuman && IsWalker(agent.Character)) _walker = agent;
            }

            public override void OnMissionTick(float dt)
            {
                if (_walker == null) return;
                if (!_walker.IsActive())
                {
                    ModLog.Info("walker: he fell; fastest " + _fastest.ToString("0.0") + " m/s");
                    _walker = null;
                    return;
                }
                _fastest = Math.Max(_fastest, _walker.Velocity.Length);
                if (_wait <= 0f || (_wait -= dt) > 0f) return;
                ModLog.Info("walker: " + _walker.Character.StringId + " scale " + _walker.AgentScale.ToString("0.00")
                            + ", eyes " + _walker.GetEyeGlobalHeight().ToString("0.00") + " m up, monster " + _walker.Monster?.StringId
                            + ", health " + _walker.Health.ToString("0") + ", speed multiplier "
                            + _walker.AgentDrivenProperties.MaxSpeedMultiplier.ToString("0.00"));
            }

            protected override void OnEndMission()
            {
                if (_walker != null) ModLog.Info("walker: battle over; fastest " + _fastest.ToString("0.0") + " m/s");
                _walker = null;
            }
        }
    }
}
