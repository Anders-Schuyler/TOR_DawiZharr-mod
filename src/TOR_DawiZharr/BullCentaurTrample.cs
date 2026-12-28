// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// A Bull Centaur at a run knocks down and hurts the enemies he runs into (Anders 2026-12-27: "Yes, trample"). The engine does this for mounts only, and he
    /// is a man to it. So: the game's own rule for a horse (MissionCombatMechanicsHelper.ComputeBlowMagnitudeFromHorseCharge and DecideAgentKnockedDownByBlow):
    /// speed against the man, squared, times how squarely he is hit, times the charge value; blunt, so armour takes its part; thrown down if the damage is enough
    /// for his toughness, else pushed back. Riders and their mounts are left alone, as horses do; so are friends.
    /// </summary>
    internal sealed class BullCentaurTrampleMissionLogic : MissionLogic
    {
        private static float Charge => DzSettings.BullCentaurCharge;     // as an item's charge_damage in TOR: horses 10 to 30, the greenskins' boar 55, demigryphs 70
        // The game's own factor from an item's value to the horse's, as its custom battles have it. Its campaign has 0.004, and there he did next to nothing: 232 men
        // run down, 2.8 damage on average, 12 thrown, against 11.4 and 38 of 40 in a custom battle (rgl_log_34944, 2026-12-28). So one factor for both.
        private const float PerCharge = 0.01f;
        private const float MinSpeed = 4.2f;                    // where his gallop begins: walking into a man does nothing
        private const float Ahead = 1.25f, Aside = 0.62f, Again = 1.0f, HeavyMan = 150f;

        private struct Hit { public Agent By, On; public float Speed, Square; public Vec3 Way; }

        private readonly List<Agent> _bulls = new List<Agent>();
        private readonly MBList<Agent> _near = new MBList<Agent>();
        private readonly List<Hit> _hits = new List<Hit>();
        private readonly Dictionary<long, float> _last = new Dictionary<long, float>();
        private int _count, _down, _killed;
        private float _damage, _most;
        private bool _failed;

        private static float Magnitude(float speed, float square) => speed * square * speed * square * square * Charge * PerCharge;

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            base.OnAgentBuild(agent, banner);
            if (BullCentaur.Is(agent) && !_bulls.Contains(agent)) _bulls.Add(agent);
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
            _bulls.Remove(affectedAgent);
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (_failed || dt <= 0f || _bulls.Count == 0) return;
            try
            {
                _hits.Clear();
                foreach (var agent in _bulls)
                    if (agent.IsActive() && agent.Team != null) Look(agent);
                // only now: a man killed leaves the list walked through above
                foreach (var hit in _hits) Strike(hit);
            }
            catch (Exception e)
            {
                _failed = true;
                ModLog.Error("bull centaurs, no more trampling: " + e);
            }
        }

        private void Look(Agent bull)
        {
            var going = bull.GetRealGlobalVelocity().AsVec2;
            float speed = going.Length;
            if (speed < MinSpeed || speed > 25f) return;
            var way = going * (1f / speed);
            _near.Clear();
            float size = bull.AgentScale;
            Mission.GetNearbyEnemyAgents(bull.Position.AsVec2, Ahead * size + 0.3f, bull.Team, _near);
            foreach (var man in _near)
            {
                if (man == null || !man.IsHuman || man.HasMount || !man.IsActive() || man.CurrentMortalityState == Agent.MortalityState.Invulnerable) continue;
                var to = man.Position - bull.Position;
                if (Math.Abs(to.z) > 1.2f) continue;
                float ahead = to.x * way.x + to.y * way.y, aside = Math.Abs(to.x * way.y - to.y * way.x);
                if (ahead < 0.1f || ahead > Ahead * size || aside > Aside * size) continue;
                long pair = bull.Index * 100000L + man.Index;
                if (_last.TryGetValue(pair, out float at) && Mission.CurrentTime - at < Again) continue;
                var his = man.GetRealGlobalVelocity();
                float against = speed - (his.x * way.x + his.y * way.y);      // a man running away is hit less hard
                if (against < MinSpeed) continue;
                _last[pair] = Mission.CurrentTime;
                _hits.Add(new Hit { By = bull, On = man, Speed = Math.Min(against, 18f), Square = ahead / (float)Math.Sqrt(ahead * ahead + aside * aside), Way = new Vec3(way.x, way.y, 0f) });
            }
        }

        private void Strike(Hit hit)
        {
            var man = hit.On;
            if (!man.IsActive() || !hit.By.IsActive()) return;              // another one got him in the same tick
            var models = MissionGameModels.Current;
            float magnitude = Magnitude(hit.Speed, hit.Square), armour = man.GetBaseArmorEffectivenessForBodyPart(BoneBodyPartType.Chest);
            float raw = models.StrikeMagnitudeModel.ComputeRawDamage(DamageTypes.Blunt, magnitude, armour, 1f);
            int damage = (int)Math.Round(raw);
            if (damage < 1) return;
            bool heavy = man.Monster != null && man.Monster.Weight >= HeavyMan;     // ogres and trolls are not thrown about
            float needed = man.HealthLimit * Math.Max(0f, models.AgentStatCalculateModel.GetKnockDownResistance(man) - models.AgentApplyDamageModel.GetHorseChargePenetration());
            bool down = !heavy && damage >= needed;
            var chest = man.GetChestGlobalPosition();
            var blow = new Blow(hit.By.Index)
            {
                DamageType = DamageTypes.Blunt,
                StrikeType = StrikeType.Thrust,
                AttackType = AgentAttackType.Standard,
                BoneIndex = man.Monster.SpineLowerBoneIndex,
                VictimBodyPart = BoneBodyPartType.Chest,
                GlobalPosition = chest,
                Direction = hit.Way,
                SwingDirection = hit.Way,
                BaseMagnitude = magnitude,
                InflictedDamage = damage,
                AbsorbedByArmor = Math.Max(0f, magnitude - raw),
                DamageCalculated = true,
                BlowFlag = heavy ? BlowFlags.None : down ? BlowFlags.KnockDown | BlowFlags.KnockBack : BlowFlags.KnockBack,
            };
            blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
            blow.WeaponRecord.Velocity = hit.Way * hit.Speed;
            var data = AttackCollisionData.GetAttackCollisionDataForDebugPurpose(false, false, false, true, false, false, false, false, false, false, false, false,
                CombatCollisionResult.StrikeAgent, -1, (int)StrikeType.Thrust, (int)DamageTypes.Blunt, blow.BoneIndex, blow.VictimBodyPart, -1, Agent.UsageDirection.AttackLeft, -1,
                CombatHitResultFlags.NormalHit, 0.5f, 1f, 0f, 0f, 0f, 0f, hit.Speed, 0f, Vec3.Up, hit.Way, chest, Vec3.Zero, Vec3.Zero, man.Velocity, Vec3.Up);
            man.RegisterBlow(blow, data);
            _count++;
            _damage += damage;
            if (damage > _most) _most = damage;
            if (down) _down++;
            if (!man.IsActive()) _killed++;
        }

        protected override void OnEndMission()
        {
            if (_count > 0)
                ModLog.Info("bull centaurs ran down " + _count + " men, " + _down + " of them thrown to the ground, " + _killed + " killed by it; " + (_damage / _count).ToString("0.0") + " damage on average, " + _most.ToString("0") + " at most");
        }
    }
}
