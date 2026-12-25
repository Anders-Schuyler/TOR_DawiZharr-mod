// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Places on an agent's body in the world. Whether the game gives the bones of an agent scaled up by its race (the walker's
    /// 1.25x) with that scale or without it is not documented, and may differ between the rest pose and the moving one, so it is
    /// measured once for each agent: the head bone's height against the race's standing eye height, which is always in full size.
    /// </summary>
    internal struct BodySpace
    {
        private const float HeadShare = 0.925f;     // the human head bone's height, 1.573 m, of his eyes' 1.70

        /// <summary>What the bones' places must still be multiplied with, about his feet: 1, or his scale.</summary>
        public float Grow;
        /// <summary>The moving bones' size against the rest pose's: 1, or his scale.</summary>
        public float Stretch;
        /// <summary>What a distance on the 1x model must be multiplied with in a bone's own space.</summary>
        public float Offset;

        public static BodySpace Of(Agent agent)
        {
            var space = new BodySpace { Grow = 1f, Stretch = 1f, Offset = 1f };
            var visuals = agent.AgentVisuals;
            var skeleton = visuals?.GetSkeleton();
            sbyte head = agent.Monster.HeadLookDirectionBoneIndex, neck = agent.Monster.NeckRootBoneIndex;
            float eyes = agent.Monster.StandingEyeHeight * agent.AgentScale;
            if (skeleton == null || head < 0 || neck < 0 || eyes < 0.1f || agent.AgentScale < 1.1f) return space;
            var rest = skeleton.GetBoneEntitialRestFrame(head, false).origin;
            // from neck to head is the same length in every pose
            float still = rest.Distance(skeleton.GetBoneEntitialRestFrame(neck, false).origin);
            float moving = visuals.GetBoneEntitialFrame(head, false).origin.Distance(visuals.GetBoneEntitialFrame(neck, false).origin);
            if (still < 0.01f || moving < 0.01f) return space;
            space.Stretch = moving / still;
            float body = visuals.GetGlobalFrame().rotation.u.Length;
            // his head as the moving bones have it: nearer to the 1x height than to the full one?
            if (rest.z * space.Stretch * body < eyes * HeadShare * (1f + 1f / agent.AgentScale) * 0.5f) space.Grow = agent.AgentScale;
            float bone = body * visuals.GetBoneEntitialFrame(head, false).rotation.u.Length;
            if (bone > 0.1f) space.Offset = agent.AgentScale / (space.Grow * bone);
            return space;
        }

        /// <summary>A place given in a bone's own space, in the 1x model's metres.</summary>
        public Vec3 At(Agent agent, sbyte bone, Vec3 local)
        {
            var visuals = agent.AgentVisuals;
            var body = visuals.GetGlobalFrame();
            var at = body.TransformToParent(visuals.GetBoneEntitialFrame(bone, false).TransformToParent(local * Offset));
            return body.origin + (at - body.origin) * Grow;
        }

        public override string ToString() => "grown by " + Grow.ToString("0.00") + ", bones " + Stretch.ToString("0.00") + ", offsets " + Offset.ToString("0.00");
    }
}
