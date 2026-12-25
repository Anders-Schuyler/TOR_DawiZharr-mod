// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Linq;
using SandBox;
using SandBox.Missions.AgentBehaviors;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Puts the Taskmaster in the middle of the Forge (Anders 2026-12-08: "located in a corner of the forge, when he
    /// should be centrally located"). The hall (TOR_POI_dwarf_engineers_hall_001_atmo_w_night) has five sp_npc_idle
    /// points, the tag he spawns with (ForgeHall.cs), and the game picks one at random: four stand by the walls. Once
    /// he is in the scene this sends him to the point nearest Spot, the one on the open floor between the gear table
    /// and the forges, and sets it as his wander target so he stays there.
    /// </summary>
    internal sealed class ForgeHallSpotMissionLogic : MissionLogic
    {
        private const string SpawnTag = "npc_idle";
        private static readonly Vec3 Spot = new Vec3(54.33f, 22.88f, 5.63f);
        private const float GiveUpAfter = 10f;

        private bool _done;
        private static readonly System.Reflection.FieldInfo TalkTarget = typeof(SandBox.Conversation.MissionLogics.MissionConversationLogic)
            .GetField("_teleportNearCharacter", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private float _next;

        public override void OnMissionTick(float dt)
        {
            if (_done || Mission.CurrentTime < _next) return;
            _next = Mission.CurrentTime + 0.5f;
            if (Mission.CurrentTime > GiveUpAfter || CampaignMission.Current?.Location?.StringId != ForgeHall.LocationId)
            {
                _done = true;
                return;
            }
            try
            {
                var agent = Mission.Agents.FirstOrDefault(a => a.IsActive() && a.Character is TaleWorlds.CampaignSystem.CharacterObject c
                    && TaskmasterBehavior.IsTaskmaster(c.HeroObject));
                if (agent == null) return;
                _done = true;
                // come to talk to him (the town menu's notables): the game teleports him and the player together to a
                // conversation point (MissionConversationLogic.TryToTeleportBothToCertainPoints), and moving him away
                // left the player talking across the hall (Anders 2026-12-19: "I end at a position different than the
                // taskmaster")
                var talk = Mission.GetMissionBehavior<SandBox.Conversation.MissionLogics.MissionConversationLogic>();
                if (talk != null && TalkTarget?.GetValue(talk) == agent.Character)
                {
                    ModLog.Info("Forge Taskmaster: the player came to talk to him, left at the conversation point");
                    return;
                }
                var points = Mission.GetMissionBehavior<MissionAgentHandler>()?.GetAllUsablePointsWithTag(SpawnTag);
                var machine = points?.OrderBy(p => p.GameEntity.GlobalPosition.DistanceSquared(Spot)).FirstOrDefault();
                if (machine == null) return;
                var navigator = agent.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
                agent.TeleportToPosition(machine.GameEntity.GlobalPosition);
                navigator?.GetBehaviorGroup<DailyBehaviorGroup>()?.GetBehavior<WalkingBehavior>()?.SetCustomWanderTarget(machine);
                navigator?.SetTarget(machine, false, default);
                ModLog.Info("Forge Taskmaster: placed at the middle idle point " + machine.GameEntity.GlobalPosition);
            }
            catch (System.Exception e)
            {
                _done = true;
                ModLog.Error("Forge Taskmaster placement in the hall: " + e.Message);
            }
        }
    }
}
