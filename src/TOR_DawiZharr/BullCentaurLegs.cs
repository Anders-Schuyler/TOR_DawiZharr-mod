// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Sits on a Bull Centaur's own entity. The engine calls it on its animation threads when a clip's pose is finished and before it is drawn
    /// (EnableScriptDrivenPostIntegrateCallback; the naval expansion bends its sails this way), and what is set here is what is seen.
    /// SetBoneLocalFrame, with whatever call after it, never did anything (runs 3 and 4): the clip is worked out again over it.
    /// </summary>
    public sealed class DzBullCentaurLegs : ScriptComponentBehavior
    {
        internal Gait Gait;
        internal Skeleton Skeleton;
        internal Hand Main, Off;                 // the two item bones as this script leaves them
        internal Vec3 Hips;
        internal volatile bool Active;
        internal int Calls;
        internal string Error;

        internal struct Hand
        {
            public Mat3 Turn;
            public Vec3 At;
        }

        private struct Finished : IPose
        {
            public AnimResult Result;
            public Skeleton Skeleton;

            public void Get(sbyte bone, out Mat3 turn, out Vec3 at)
            {
                var t = Result.GetEntitialOutTransform(bone, Skeleton);
                turn = t.Rotation;
                at = t.Origin;
            }

            public void Set(sbyte bone, Mat3 local) => Result.SetOutQuat(bone, local, Skeleton);

            public void Place(Vec3 hips) => Result.SetOutBoneDisplacement(0, hips, Skeleton);
        }

        protected override bool SkeletonPostIntegrateCallback(AnimResult result)
        {
            if (!Active || Gait == null || Skeleton == null) return false;
            try
            {
                var pose = new Finished { Result = result, Skeleton = Skeleton };
                Gait.Apply(ref pose);
                pose.Get(BullCentaurLegsMissionLogic.MainBone, out Main.Turn, out Main.At);
                pose.Get(BullCentaurLegsMissionLogic.OffBone, out Off.Turn, out Off.At);
                pose.Get(0, out _, out Hips);
                Calls++;
                return true;
            }
            catch (Exception e)
            {
                Active = false;                  // an error here comes back every frame on every one of them
                Error = e.ToString();
                return false;
            }
        }
    }

    /// <summary>
    /// Puts the script on every Bull Centaur and tells his gait each tick how fast he goes.
    /// With the script on, the engine no longer moves weapons and shields with the hands: they stay, seen from the figure, where the hand was when the script
    /// began (runs 5 and 6). A weapon's entity has the figure's own frame, the hand's place is inside it. So the first two seconds go without the script, to
    /// learn how the game holds his weapon; after that each frame the weapon's entity gets the turn and way the hand has gone since.
    /// One line in the log at the end: did the engine call the script, do the legs stand as asked, how fast, how many blows.
    /// </summary>
    internal sealed class BullCentaurLegsMissionLogic : MissionLogic
    {
        internal const sbyte MainBone = 27, OffBone = 18;       // r_finger0; a shield goes by the forearm (ForceAttachOffHandSecondaryItemBone)
        private const float Quiet = 2f;

        private sealed class One
        {
            public DzBullCentaurLegs Script;
            public bool Tried;
            public Vec3 Last;
            public bool HasLast, Sideways;
            public int SeenCalls;
            public float Age, RunTime;
            public Vec3 RunFrom;
            public Held Main = new(), Off = new();
        }

        /// <summary>One hand's weapon: how it lies on the bone when the game does it alone, and which weapon that was.</summary>
        private sealed class Held
        {
            public MatrixFrame OnBone;
            public int Slot = -1;
        }

        private readonly Dictionary<Agent, One> _all = new();
        private Rest _rest;
        private bool _failed, _wrong;
        private int _seen, _reads, _calls, _blows, _blocked;
        private double _off;
        private float _top, _blowSum;

        /// <summary>The skeleton at rest, read once from the first of them; false if the game did not take his skeleton.</summary>
        private bool Learn(Agent agent, Skeleton skeleton)
        {
            if (_rest != null) return true;
            if (_wrong) return false;
            int count = skeleton.GetBoneCount();
            var rest = new Rest { Turn = new Mat3[count], At = new Vec3[count], Parent = new sbyte[count] };
            for (sbyte i = 0; i < count; i++)
            {
                var f = skeleton.GetBoneEntitialRestFrame(i, false);
                f.rotation.Orthonormalize();
                rest.Index[skeleton.GetBoneName(i)] = i;
                rest.Turn[i] = f.rotation;
                rest.At[i] = f.origin;
                rest.Parent[i] = skeleton.GetParentBoneIndex(i);
            }
            if (!rest.IsBullCentaur || rest.Index["c_level"] != 28)
            {
                _wrong = true;
                ModLog.Error("bull centaurs: " + agent.Character.StringId + " stands on \"" + skeleton.GetName() + "\" with " + count + " bones, not on his own skeleton; his hind legs stay stiff");
                return false;
            }
            _rest = rest;
            return true;
        }

        private void PutScript(Agent agent, One one)
        {
            one.Tried = true;
            var entity = agent.AgentVisuals.GetEntity();
            entity.CreateAndAddScriptComponent(nameof(DzBullCentaurLegs), true);
            one.Script = entity.GetFirstScriptOfType<DzBullCentaurLegs>();
            if (one.Script == null) { ModLog.Error("bull centaurs: the engine did not make the script of his legs"); return; }
            one.Script.Gait = new Gait(_rest) { Phase = agent.Index * 0.37f % 1f, Time = agent.Index * 1.3f % 7f, Alternate = agent.Index * 0.9f };
        }

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            base.OnAgentBuild(agent, banner);
            if (!BullCentaur.Is(agent) || _all.ContainsKey(agent)) return;
            _all[agent] = new One();
            _seen++;
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (_failed || dt <= 0f || _all.Count == 0) return;
            try
            {
                foreach (var pair in _all) Step(pair.Key, pair.Value, dt);
            }
            catch (Exception e)
            {
                _failed = true;
                ModLog.Error("bull centaurs, the legs stop: " + e);
            }
        }

        private void Step(Agent agent, One one, float dt)
        {
            if (!agent.IsActive()) return;
            var skeleton = agent.AgentVisuals?.GetSkeleton();
            if (skeleton == null || !Learn(agent, skeleton)) return;
            if (!one.Tried) PutScript(agent, one);
            var script = one.Script;
            if (script == null) return;
            if (script.Error != null) { ModLog.Error("bull centaurs, in the animation: " + script.Error); script.Error = null; }
            one.Age += dt;
            if (one.Age < Quiet || one.Main.Slot < 0 && one.Age < 15f) { PaceOf(agent, one, dt); return; }     // his weapon not learned yet
            if (script.Skeleton == null || script.Skeleton.Pointer != skeleton.Pointer)      // new clothes can mean a new skeleton
            {
                script.Skeleton = skeleton;
                skeleton.EnableScriptDrivenPostIntegrateCallback();
                script.Active = true;
            }
            ReadBack(one, skeleton);
            float pace = PaceOf(agent, one, dt);
            var gait = script.Gait;
            gait.Sideways = one.Sideways;
            gait.TwoHands = agent.GetOffhandWieldedItemIndex() == EquipmentIndex.None && !agent.WieldedWeapon.IsEmpty
                && agent.WieldedWeapon.CurrentUsageItem.WeaponFlags.HasAnyFlag(WeaponFlags.NotUsableWithOneHand);
            string arms = gait.TwoHands ? agent.WieldedWeapon.Item?.StringId ?? "" : "";
            gait.Highest = arms.Contains("great_axe") ? 0.52f : arms.Contains("halberd") ? 0.665f : 9f;     // clear of the head
            gait.Slide = arms.Contains("great_axe") ? 0.36f : arms.Contains("halberd") ? 0.46f : 0f;         // his hands on the leather (build_centaur_weapons.py)
            var does = agent.GetCurrentActionType(1);
            gait.Busy = does != Agent.ActionCodeType.Other && does != Agent.ActionCodeType.Idle;      // striking, parrying, reeling, drawing: the arms are the clip's
            gait.Step(pace / agent.AgentScale, dt);                      // his legs know only his own size
        }

        private float PaceOf(Agent agent, One one, float dt)
        {
            var at = agent.Position;
            float along = 0f, all = 0f;
            if (one.HasLast)
            {
                var ahead = agent.AgentVisuals.GetGlobalFrame().rotation.f;
                var gone = at - one.Last;
                gone.z = 0f;
                all = gone.Length / dt;
                along = (gone.x * ahead.x + gone.y * ahead.y) / dt / Math.Max(0.01f, new Vec2(ahead.x, ahead.y).Length);
                if (all > 20f) all = along = 0f;         // set down somewhere else, not walked
            }
            one.Last = at;
            one.HasLast = true;
            one.RunTime += dt;
            if (one.RunTime >= 1f)                       // for the log, over a whole second: a man thrown about is not a gallop
            {
                float run = (at.AsVec2 - one.RunFrom.AsVec2).Length / one.RunTime;
                if (run > _top && run < 20f && one.RunFrom.IsNonZero) _top = run;
                one.RunFrom = at;
                one.RunTime = 0f;
            }
            one.Sideways = all > 0.3f && Math.Abs(along) < 0.6f * all;
            return Math.Abs(along) > 0.3f * all ? along : all * 0.6f;      // sideways: he steps too
        }

        /// <summary>Did what the script asked for last time reach the skeleton?</summary>
        private void ReadBack(One one, Skeleton skeleton)
        {
            if (one.Script.Calls == one.SeenCalls) return;
            _calls += one.Script.Calls - one.SeenCalls;
            one.SeenCalls = one.Script.Calls;
            var f = skeleton.GetBoneEntitialFrame(_rest.Index["c_l_femur"]).rotation.f;
            _off += Math.Abs((float)Math.Atan2(f.z, f.y) - one.Script.Gait.AskedHind);
            _reads++;
        }

        /// <summary>Last thing before the picture is drawn: the weapons into his hands.</summary>
        public override void OnPreDisplayMissionTick(float dt)
        {
            base.OnPreDisplayMissionTick(dt);
            if (_failed || _rest == null) return;
            try
            {
                foreach (var pair in _all)
                {
                    var agent = pair.Key;
                    var one = pair.Value;
                    if (one.Script == null || !agent.IsActive()) continue;
                    var skeleton = agent.AgentVisuals?.GetSkeleton();
                    if (skeleton == null) continue;
                    var figure = agent.AgentVisuals.GetGlobalFrame();
                    Hold(agent, one, skeleton, figure, one.Main, (int)agent.GetPrimaryWieldedItemIndex(), MainBone, one.Script.Main, one.Script.Gait.Slid);
                    Hold(agent, one, skeleton, figure, one.Off, (int)agent.GetOffhandWieldedItemIndex(), OffBone, one.Script.Off, 0f);
                }
            }
            catch (Exception e)
            {
                _failed = true;
                foreach (var one in _all.Values) if (one.Script != null) one.Script.Active = false;      // back to the clips, weapons in hand
                ModLog.Error("bull centaurs, their weapons: " + e);
            }
        }

        private static void Hold(Agent agent, One one, Skeleton skeleton, MatrixFrame figure, Held held, int slot, sbyte bone, DzBullCentaurLegs.Hand hand, float slid)
        {
            if (slot < 0) return;
            var entity = agent.GetWeaponEntityFromEquipmentSlot((EquipmentIndex)slot);
            if (!entity.IsValid) return;
            bool alone = one.Script.Calls == 0;                              // the game still does it by itself
            if (alone && one.Age < 0.5f) return;                             // still drawing it
            if (alone || held.Slot != slot)                                  // another weapon: taken to stand still from where the hand is now
            {
                var onSkeleton = skeleton.GetBoneEntitialFrame(bone);
                onSkeleton.rotation.Orthonormalize();
                held.OnBone = onSkeleton.TransformToLocalNonOrthogonal(figure.TransformToLocalNonOrthogonal(entity.GetGlobalFrame()));
                held.Slot = slot;
                return;
            }
            float size = skeleton.GetBoneEntitialFrame(0).origin.z / Math.Max(0.1f, one.Script.Hips.z);
            float scale = Math.Abs(size - agent.AgentScale) < 0.06f ? agent.AgentScale : 1f;      // the script's numbers may be without his size
            var palm = new MatrixFrame(hand.Turn, hand.At * scale);
            palm.rotation.Orthonormalize();
            palm.origin += palm.rotation.u * (slid * scale);                 // standing, he holds it further down the haft
            var place = figure.TransformToParent(palm.TransformToParent(held.OnBone));
            entity.SetGlobalFrame(in place, true);
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            base.OnAgentHit(affectedAgent, affectorAgent, affectorWeapon, blow, attackCollisionData);
            if (_seen == 0 || affectorAgent == null || affectorAgent == affectedAgent || affectorWeapon.IsEmpty || !BullCentaur.Is(affectorAgent)) return;
            if (attackCollisionData.AttackBlockedWithShield) { _blocked++; return; }
            _blows++;
            _blowSum += blow.InflictedDamage;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
            if (affectedAgent == null || !_all.TryGetValue(affectedAgent, out var one)) return;
            if (one.Script != null) one.Script.Active = false;             // from here on his body falls by itself
            _all.Remove(affectedAgent);
        }

        protected override void OnEndMission()
        {
            if (_seen == 0) return;
            ModLog.Info("bull centaurs: " + _seen + " took part, " + _all.Keys.Count(a => a.IsActive()) + " standing at the end; fastest " + _top.ToString("0.0") + " m/s; the legs' script was called " + _calls
                + " times, left hind thigh off by " + (_reads > 0 ? _off / _reads * 180.0 / Math.PI : 0.0).ToString("0.0") + " deg; blows " + _blows + ", " + (_blows > 0 ? _blowSum / _blows : 0f).ToString("0")
                + " damage on average, " + _blocked + " on shields");
        }
    }
}
