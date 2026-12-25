// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The three clan leaders after Total War: Warhammer III (docs/BACKLOG.md, built 2026-12-05): Astragoth Ironhand
    /// (tor_cd_lord_khezdrak), Drazhoath the Ashen and Zhatan the Black. Their spells and traits are data
    /// (dz_extendedunitproperties.xml: abilities, Contempt, Stubborn, Piercing, Tough). Two things cannot be data:
    /// TOR gives a hero resistances and damage proportions only from items and status effects
    /// (TORAgentApplyDamageModel.AssignCharacterProperties, at 9df5442), so the unit properties' Resistances and
    /// DamageProportions never reach a lord. Instead the leaders carry marker attributes, read here:
    /// DzFireWard / DzFireWardLesser / DzMissileWard / DzWardSaveLeader keep a resistance status on them through the battle
    /// (dz_statuseffects.xml), and DzFlamingAttacks / DzMagicalAttacks add fire or magic damage to their hits
    /// (LeaderAttackDamage). Any hero or troop given these attributes gets the same.
    /// </summary>
    internal sealed class LeaderWardsMissionLogic : MissionLogic
    {
        // attribute, status it keeps up
        private static readonly (string Attribute, string Status)[] Wards =
        {
            ("DzFireWard", "dz_ward_fire_major"),        // 35% fire
            ("DzFireWardLesser", "dz_ward_fire_minor"),  // 25% fire
            ("DzMissileWard", "dz_ward_missile"),        // 15% physical from ranged hits
            (LeaderSave, "dz_ward_save_leader"),         // 25% of everything: the three clan leaders
        };
        private const string LeaderSave = "DzWardSaveLeader";
        private const float WardSeconds = 12f;
        private const float RenewEvery = 8f;

        private readonly List<(Agent Agent, string Status)> _warded = new();
        private float _sinceRenew;
        private bool _loggedError, _loggedRace, _loggedWardSave;

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            try
            {
                if (agent?.Character == null || !agent.IsHuman) return;
                // Every hero of our race resists fire, and only fire (Anders 2026-12-15, BALANCE.md finding 4: "our
                // dawi-zharr should have fire resistance only"): TOR's 35%, the same as DzFireWard. Troops have it in
                // their unit properties; heroes cannot (see above), so it is kept up here for lords, wanderers,
                // companions and the player. It takes the place of a lesser ward rather than adding to it.
                bool racialFire = agent.IsHero && DawiZharrRace.Is(agent.Character);
                if (racialFire)
                {
                    _warded.Add((agent, "dz_ward_fire_major"));
                    Ward(agent, "dz_ward_fire_major");
                    if (!_loggedRace)
                    {
                        _loggedRace = true;
                        ModLog.Info("clan leaders: Dawi Zharr heroes resist fire 35% (first: " + agent.Name + ")");
                    }
                }
                // Dawi-Zharr AI lords also keep a 15% ward save (Anders 2026-12-15, "the AI lords should have a ward
                // save"): every lord of our race but the player, whatever clan they serve. The three clan leaders have
                // 25% instead (Anders 2026-12-23, "clan leaders should have ward saves"), by attribute, so also in
                // custom battles.
                var hero = (agent.Character as CharacterObject)?.HeroObject;
                if (racialFire && hero != null && hero.IsLord && hero != Hero.MainHero && !agent.HasAttribute(LeaderSave))
                {
                    _warded.Add((agent, "dz_ward_save_lord"));
                    Ward(agent, "dz_ward_save_lord");
                    if (!_loggedWardSave)
                    {
                        _loggedWardSave = true;
                        ModLog.Info("clan leaders: Dawi Zharr lords keep a 15% ward save (first: " + agent.Name + ")");
                    }
                }
                int kept = 0;
                foreach (var (attribute, status) in Wards)
                {
                    if (!agent.HasAttribute(attribute)) continue;
                    if (racialFire && status.StartsWith("dz_ward_fire")) continue;
                    _warded.Add((agent, status));
                    Ward(agent, status);
                    kept++;
                }
                if (kept > 0) ModLog.Info("clan leaders: " + kept + " wards kept on " + agent.Name);
            }
            catch (System.Exception e)
            {
                if (!_loggedError) ModLog.Error("clan leaders: " + e);
                _loggedError = true;
            }
        }

        public override void OnMissionTick(float dt)
        {
            _sinceRenew += dt;
            if (_sinceRenew < RenewEvery || _warded.Count == 0) return;
            _sinceRenew = 0;
            _warded.RemoveAll(w => w.Agent == null || !w.Agent.IsActive());
            foreach (var (agent, status) in _warded) Ward(agent, status);
        }

        private void Ward(Agent agent, string status)
        {
            try
            {
                agent.ApplyStatusEffect(status, agent, WardSeconds, false);
            }
            catch (System.Exception e)
            {
                if (!_loggedError) ModLog.Error("clan leaders: ward " + status + ": " + e.Message);
                _loggedError = true;
            }
        }
    }

    /// <summary>
    /// Fire and magic damage on the clan leaders' hits (see LeaderWardsMissionLogic): melee and ranged hits by an
    /// agent with DzFlamingAttacks carry an extra 20% of their damage as fire, with DzMagicalAttacks an extra 10% as
    /// magic. Same route as Daemon Shot (DaemonShotMagicDamage): TOR's additional damage array, passed through
    /// TORDamageHelper.ApplyCareerPassives for every melee and ranged hit.
    /// </summary>
    [HarmonyPatch(typeof(TORDamageHelper), nameof(TORDamageHelper.ApplyCareerPassives))]
    internal static class LeaderAttackDamage
    {
        private const float FireShare = 0.20f;
        private const float MagicShare = 0.10f;

        private static void Postfix(Agent __0, AttackTypeMask __2, float[] __3)
        {
            if (__0 == null || __3 == null || (__2 != AttackTypeMask.Melee && __2 != AttackTypeMask.Ranged)) return;
            if (__0.HasAttribute("DzFlamingAttacks")) __3[(int)DamageType.Fire] += FireShare;
            if (__0.HasAttribute("DzMagicalAttacks")) __3[(int)DamageType.Magical] += MagicShare;
        }
    }

    /// <summary>
    /// The clan leaders' battle abilities from the TW:WH3 reference (docs/BACKLOG.md, built 2026-12-05) that TOR's
    /// spell AI would not cast: Zhatan is no spellcaster, and Killing Fire is the Daemonsmith career's ability, which
    /// runs on the player's career charge. Each fires by itself when the leader is in the thick of it, on a cooldown,
    /// for an agent with the marker attribute (dz_extendedunitproperties.xml), never for the player's own agent:
    /// - DzKillingFire (Astragoth, Drazhoath): with FireMinEnemies enemies within KillingFireScript.Radius, fire pulses
    ///   from him every second for FireSeconds, as the career ability does (KillingFireScript: damage grows with his
    ///   Winds regeneration, the low sparks look).
    /// - DzBoundlessCruelty (Zhatan, and Castellan Dhurzan since 2026-12-24; our own version, TW:WH3 names it only): an enemy within CrueltyReach: for
    ///   CrueltySeconds he deals 25% more melee damage and attacks 15% faster (dz_cruelty_dmg, dz_cruelty_ats), and
    ///   enemies within CrueltyTerrorRadius lose CrueltyMoraleLoss morale at the sight.
    /// - DzSadisticSnare (Zhatan; Anders 2026-12-21, TW:WH3's hex: one enemy within 20 m, cannot move, melee defence
    ///   -24, 33 s, 2 uses, 120 s cooldown; then "all enemies in a targeted small area, 4m?"): once an enemy is
    ///   within SnareRadius, he aims at one of them, an enemy hero first, else the highest tier, nearest first, and
    ///   every enemy within SnareArea of that one cannot move (dz_sadistic_snare) and takes 25% more melee damage
    ///   (dz_sadistic_snare_def, TOR's Hawk Eye melee value) for SnareSeconds; SnareUses a battle, SnareCooldown
    ///   apart. Before 2026-12-21: every enemy within 6 m of him, 50% slower for 5 s, every 30 s.
    /// Passives, also for an agent the player controls (TW:WH3 numbers from its wiki, scaled to Bannerlord):
    /// - DzKindleflame (Astragoth): every enemy he hits, with a weapon or a spell, burns more easily for KindleSeconds
    ///   (dz_kindleflame: -15% fire resistance), so his fire and his army's fire bite deeper.
    /// - DzMechanicalOverdrive (Astragoth): his iron body runs hotter with each kill: every OverdriveKillsPerStack kills
    ///   he deals 3% more melee damage and attacks 2% faster (dz_overdrive_dmg, dz_overdrive_ats, stacked), up to
    ///   OverdriveMaxStacks (+15%, +10%) for the rest of the battle. TW:WH3: up to +15% weapon damage, +8 melee attack.
    /// - DzDarkRenown (Drazhoath): friendly troops with Contempt within RenownRadius, him included, deal 10% more melee
    ///   damage (dz_dark_renown, renewed while they stay). TW:WH3: +8 melee attack for allies with Contempt, 55 m.
    /// The first use of each ability in a battle is logged ("clan leaders: ...").
    /// </summary>
    internal sealed class LeaderAbilitiesMissionLogic : MissionLogic
    {
        private const float Scan = 0.5f;
        private const float FirstUse = 8f;             // s into the battle before anything fires
        private const float FireCooldown = 45f;
        private const float FireSeconds = 10f;
        private const int FireMinEnemies = 3;
        private const float CrueltyCooldown = 40f;
        private const float CrueltySeconds = 15f;
        private const float CrueltyReach = 3f;
        private const float CrueltyTerrorRadius = 10f;
        private const float CrueltyMoraleLoss = 8f;
        private const float SnareCooldown = 120f;
        private const float SnareSeconds = 33f;
        private const float SnareRadius = 20f;
        private const float SnareArea = 4f;
        private const int SnareUses = 2;
        private const float KindleSeconds = 8f;
        private const int OverdriveKillsPerStack = 2;
        private const int OverdriveMaxStacks = 5;
        private const float OverdriveSeconds = 3600f;  // the rest of the battle
        private const float RenownRadius = 30f;
        private const float RenownInterval = 2f;
        private const float RenownSeconds = 3f;        // renewed every RenownInterval while in range

        private sealed class Leader
        {
            public bool Fire, Cruelty, Snare, Kindle, Overdrive, Renown;
            public float FireReady, CrueltyReady, SnareReady, RenownNext;
            public float FireUntil = -1f, NextPulse;
            public int Kills, Stacks, SnaresUsed;
        }

        private readonly Dictionary<Agent, Leader> _leaders = new();
        private readonly HashSet<string> _logged = new();
        private float _sinceScan;
        private bool _failed;

        /// <summary>For the walker's smoke (WalkerEffects.cs).</summary>
        public int OverdriveStacks(Agent agent) => _leaders.TryGetValue(agent, out var l) ? l.Stacks : 0;

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (agent?.Character == null || !agent.IsHuman) return;
            var l = new Leader
            {
                Fire = agent.HasAttribute("DzKillingFire"),
                Cruelty = agent.HasAttribute("DzBoundlessCruelty"),
                Snare = agent.HasAttribute("DzSadisticSnare"),
                Kindle = agent.HasAttribute("DzKindleflame"),
                Overdrive = agent.HasAttribute("DzMechanicalOverdrive"),
                Renown = agent.HasAttribute("DzDarkRenown"),
            };
            if (!l.Fire && !l.Cruelty && !l.Snare && !l.Kindle && !l.Overdrive && !l.Renown) return;
            float now = Mission.CurrentTime;
            l.FireReady = l.CrueltyReady = l.SnareReady = now + FirstUse;
            _leaders[agent] = l;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            _leaders.Remove(affectedAgent);
            if (_failed || affectorAgent == null || affectedAgent == null || !affectedAgent.IsHuman) return;
            if (agentState != AgentState.Killed && agentState != AgentState.Unconscious) return;
            if (!_leaders.TryGetValue(affectorAgent, out var l) || !l.Overdrive || !affectorAgent.IsActive()) return;
            if (affectedAgent.Team == null || !affectedAgent.Team.IsEnemyOf(affectorAgent.Team)) return;
            try
            {
                l.Kills++;
                if (l.Stacks >= OverdriveMaxStacks || l.Kills % OverdriveKillsPerStack != 0) return;
                bool stack = l.Stacks > 0;  // TOR adds a second copy only when one is already running
                affectorAgent.ApplyStatusEffect("dz_overdrive_dmg", affectorAgent, OverdriveSeconds, false, false, stack);
                affectorAgent.ApplyStatusEffect("dz_overdrive_ats", affectorAgent, OverdriveSeconds, false, false, stack);
                l.Stacks++;
                Log(affectorAgent, "Mechanical Overdrive");
                if (l.Stacks == OverdriveMaxStacks) ModLog.Info("clan leaders: " + affectorAgent.Name + " at full Mechanical Overdrive after " + l.Kills + " kills");
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("clan leaders: Mechanical Overdrive: " + e);
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_failed || affectorAgent == null || affectedAgent == null || affectedAgent == affectorAgent) return;
            if (!affectedAgent.IsActive() || !_leaders.TryGetValue(affectorAgent, out var l) || !l.Kindle) return;
            if (affectedAgent.Team == null || !affectedAgent.Team.IsEnemyOf(affectorAgent.Team)) return;
            try
            {
                affectedAgent.ApplyStatusEffect("dz_kindleflame", affectorAgent, KindleSeconds, false);
                Log(affectorAgent, "Kindleflame");
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("clan leaders: Kindleflame: " + e);
            }
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed || _leaders.Count == 0) return;
            float now = Mission.CurrentTime;
            try
            {
                // a copy: a pulse can kill another leader, whose removal would break the loop (2026-12-10)
                foreach (var pair in _leaders.ToList())  // Killing Fire pulses on the second, between scans too
                {
                    var l = pair.Value;
                    if (l.FireUntil < 0f || now < l.NextPulse) continue;
                    if (!pair.Key.IsActive() || now > l.FireUntil) { l.FireUntil = -1f; continue; }
                    new Careers.KillingFireScript().OnTrigger(pair.Key.Position, pair.Key, null, 1f);
                    l.NextPulse += 1f;
                }
                _sinceScan += dt;
                if (_sinceScan < Scan) return;
                _sinceScan = 0f;
                foreach (var pair in _leaders.ToList())
                {
                    var agent = pair.Key;
                    var l = pair.Value;
                    if (l.Renown && now >= l.RenownNext && agent.IsActive() && agent.Team != null)
                    {
                        l.RenownNext = now + RenownInterval;
                        float r2 = RenownRadius * RenownRadius;
                        var p = agent.Position;
                        int n = 0;
                        foreach (var ally in agent.Team.ActiveAgents)
                        {
                            if (!ally.IsHuman || !ally.IsActive() || ally.Position.DistanceSquared(p) > r2) continue;
                            if (!Stubborn.Has(ally, Stubborn.Contempt)) continue; // heroes have Contempt by rule (review 2026-12-10)
                            ally.ApplyStatusEffect("dz_dark_renown", agent, RenownSeconds, false);
                            n++;
                        }
                        if (n > 0) Log(agent, "Dark Renown on " + n);
                    }
                    if (!agent.IsActive() || agent.IsMainAgent || agent.IsPlayerControlled || agent.IsRunningAway) continue;
                    if (l.Fire && now >= l.FireReady
                        && Careers.Keystones.EnemiesNear(agent, Careers.KillingFireScript.Radius).Count >= FireMinEnemies)
                    {
                        l.FireReady = now + FireCooldown;
                        l.FireUntil = now + FireSeconds;
                        l.NextPulse = now;
                        Log(agent, "Killing Fire");
                    }
                    if (l.Cruelty && now >= l.CrueltyReady && Careers.Keystones.EnemiesNear(agent, CrueltyReach).Count > 0)
                    {
                        l.CrueltyReady = now + CrueltyCooldown;
                        agent.ApplyStatusEffect("dz_cruelty_dmg", agent, CrueltySeconds, false);
                        agent.ApplyStatusEffect("dz_cruelty_ats", agent, CrueltySeconds, false);
                        foreach (var enemy in Careers.Keystones.EnemiesNear(agent, CrueltyTerrorRadius))
                            enemy.SetMorale(System.Math.Max(0f, enemy.GetMorale() - CrueltyMoraleLoss));
                        Log(agent, "Boundless Cruelty");
                    }
                    if (l.Snare && l.SnaresUsed < SnareUses && now >= l.SnareReady)
                    {
                        var at = agent.Position;
                        var target = Careers.Keystones.EnemiesNear(agent, SnareRadius)
                            .OrderByDescending(e => e.IsHero)
                            .ThenByDescending(e => e.Character is CharacterObject c ? c.Tier : 0)
                            .ThenBy(e => e.Position.DistanceSquared(at))
                            .FirstOrDefault();
                        if (target != null)
                        {
                            l.SnareReady = now + SnareCooldown;
                            l.SnaresUsed++;
                            var centre = target.Position;
                            var caught = Careers.Keystones.EnemiesNear(agent, SnareRadius + SnareArea)
                                .Where(e => e.Position.DistanceSquared(centre) <= SnareArea * SnareArea).ToList();
                            foreach (var enemy in caught)
                            {
                                enemy.ApplyStatusEffect("dz_sadistic_snare", agent, SnareSeconds, false);
                                enemy.ApplyStatusEffect("dz_sadistic_snare_def", agent, SnareSeconds, false);
                            }
                            Log(agent, "Sadistic Snare on " + caught.Count + " around " + target.Character?.StringId);
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("clan leaders: abilities: " + e);
            }
        }

        private void Log(Agent agent, string what)
        {
            var key = agent.Character.StringId + what.Split(' ')[0] + what.Split(' ').ElementAtOrDefault(1);
            if (_logged.Add(key)) ModLog.Info("clan leaders: " + agent.Name + " uses " + what);
        }
    }

    /// <summary>
    /// Encourage (TW:WH3; built 2026-12-05): friendly troops within Radius of an agent with the DzEncourage attribute
    /// (Astragoth and Drazhoath; Zhatan has Malign Authority through his Contempt instead) fight with Bonus more morale while they stay near him, given once and taken back when
    /// they leave (as MalignAuthorityMissionLogic, which it does not stack with: each keeps its own count).
    /// </summary>
    internal sealed class EncourageMissionLogic : MissionLogic
    {
        public const string Attribute = "DzEncourage";
        private const float Radius = 20f;
        private const float Bonus = 10f;
        private const float Interval = 1f;

        private readonly Dictionary<Agent, float> _given = new();
        private float _sinceScan = Interval;
        private bool _failed;
        private bool _logged;

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            _given.Remove(affectedAgent);
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed) return;
            _sinceScan += dt;
            if (_sinceScan < Interval) return;
            _sinceScan = 0f;
            try
            {
                float r2 = Radius * Radius;
                int buffed = 0;
                foreach (var team in Mission.Teams)
                {
                    var leaders = team.ActiveAgents.Where(a => a.IsHuman && a.IsActive() && a.HasAttribute(Attribute))
                        .Select(a => (a, a.Position)).ToList();
                    if (leaders.Count == 0 && _given.Count == 0) continue;
                    foreach (var agent in team.ActiveAgents)
                    {
                        if (!agent.IsHuman || !agent.IsActive() || agent.IsRunningAway) continue;
                        var p = agent.Position;
                        bool inRange = leaders.Any(l => l.a != agent && l.Position.DistanceSquared(p) <= r2);
                        bool has = _given.TryGetValue(agent, out var given);
                        if (inRange && !has)
                        {
                            float before = agent.GetMorale();
                            float after = System.Math.Min(100f, before + Bonus);
                            agent.SetMorale(after);
                            _given[agent] = after - before;
                        }
                        else if (!inRange && has)
                        {
                            agent.SetMorale(System.Math.Max(0f, agent.GetMorale() - given));
                            _given.Remove(agent);
                        }
                        if (inRange) buffed++;
                    }
                }
                if (buffed > 0 && !_logged)
                {
                    _logged = true;
                    ModLog.Info("clan leaders: Encourage, " + buffed + " troops near a leader");
                }
            }
            catch (System.Exception e)
            {
                _failed = true;
                ModLog.Error("clan leaders: Encourage: " + e.Message);
            }
        }

        protected override void OnEndMission()
        {
            _given.Clear();
        }
    }

    /// <summary>
    /// Drazhoath's starting party (Anders 2026-12-06: "drazhoath's starting party should have k-daai fireborn in it"):
    /// it gets KdaaiForDrazhoath K'daai Fireborn, once per campaign. A party he raises later is a normal one.
    /// The rest of the clan leaders' starting state is data: skills in their skill sets (tor_skills_cd_leader_*: Engineering
    /// 250, Zhatan 300; Astragoth +50 Medicine, Drazhoath +50 Scouting, Zhatan +50 Roguery, Anders 2026-12-21), wargear in their
    /// rosters (tor_cd_leader_*_template). Their guns (Zhatan two Deathshriekers and two Magma Cannons, Astragoth one of each great gun,
    /// Drazhoath two Deathshriekers and a Magma Cannon) are in DawiZharrArtillery.LeaderGuns; the Iron Daemon each starts with besides (Drazhoath the
    /// Daemon's Tongue) comes from MachineCampaignBehavior.
    /// </summary>
    internal sealed class ClanLeaderSetupBehavior : TaleWorlds.CampaignSystem.CampaignBehaviorBase
    {
        public const string Drazhoath = "tor_cd_lord_drazhoath";
        public const string KdaaiId = "tor_cd_kdaai_fireborn";
        public const int KdaaiForDrazhoath = 4;

        private bool _kdaaiGiven;

        public override void RegisterEvents()
        {
            TaleWorlds.CampaignSystem.CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => Apply());
        }

        public override void SyncData(TaleWorlds.CampaignSystem.IDataStore dataStore)
        {
            dataStore.SyncData("dz_drazhoath_kdaai_given", ref _kdaaiGiven);
        }

        private void Apply()
        {
            try
            {
                if (_kdaaiGiven) return;
                var drazhoath = TaleWorlds.CampaignSystem.Hero.FindFirst(h => h.StringId == Drazhoath);
                var party = drazhoath?.PartyBelongedTo;
                var kdaai = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<TaleWorlds.CampaignSystem.CharacterObject>(KdaaiId);
                if (party == null || party.LeaderHero != drazhoath || kdaai == null) return; // try again next load
                party.MemberRoster.AddToCounts(kdaai, KdaaiForDrazhoath);
                _kdaaiGiven = true;
                ModLog.Info("clan leaders: " + KdaaiForDrazhoath + " K'daai Fireborn join Drazhoath's party");
            }
            catch (System.Exception e)
            {
                ModLog.Error("clan leaders setup: " + e.Message);
            }
        }
    }
}
