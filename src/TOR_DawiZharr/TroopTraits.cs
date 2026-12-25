// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SandBox.GameComponents;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Source.Missions.Handlers.Logic;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Morale traits of our troops (dz_extendedunitproperties.xml), after Total War: Warhammer III's Chaos Dwarfs
    /// (Anders 2026-12-04):
    /// - Stubborn (every dwarf troop; "stubborn (not unbreakable)"): half the morale loss when allies fall or flee
    ///   around them. They can still panic, unlike TOR's Unbreakable.
    /// - Contempt (every dwarf troop): no morale loss at all when the ally who fell or fled lacks Contempt (Warhammer
    ///   III: no leadership penalty when an allied unit routs unless it also has Contempt). Hobgoblins and other
    ///   slaves dying or running do not shake the dwarfs; a fallen dwarf still does, halved by Stubborn.
    /// The game scales each soldier's share of a shock in BattleMoraleModel.CalculateMoraleChangeToCharacter, called
    /// from AgentMoraleInteractionLogic.ApplyMoraleEffectOnAgentIncapacitated(fallen or fleeing agent, ...) for both
    /// deaths (OnAgentRemoved) and flight (OnAgentFleeing); checked by reflection on v1.3.15. A patch on that method
    /// notes who fell, so the morale model can ask. TOR's campaign model (TORBattleMoraleModel) inherits the method
    /// from SandBox's, so that is patched; custom battles use the game's CustomBattleMoraleModel. Parameters by
    /// position.
    /// </summary>
    internal static class Stubborn
    {
        public const string Attribute = "Stubborn";
        public const string Contempt = "Contempt";
        public const float LossFactor = 0.5f;

        /// <summary>
        /// The trait, or a Dawi-Zharr dwarf hero: every lord, heir, companion and the player has Contempt and
        /// Stubborn (systems review 2026-12-10, "Contempt and Stubborn on all lords"), so heroes made in the
        /// campaign, who have no entry in dz_extendedunitproperties.xml, get them too.
        /// </summary>
        public static bool Has(Agent agent, string attribute)
        {
            if (agent == null) return false;
            if (agent.HasAttribute(attribute)) return true;
            if (attribute != Attribute && attribute != Contempt) return false;
            var hero = (agent.Character as CharacterObject)?.HeroObject;
            return hero != null && hero.Culture?.StringId == CultureGaps.CultureId && DawiZharrRace.IsDwarf(hero);
        }

        [System.ThreadStatic] private static Agent _fallen;
        [System.ThreadStatic] private static bool _fallenHasContempt;

        public static void BeginShock(Agent fallen)
        {
            _fallen = fallen;
            _fallenHasContempt = Has(fallen, Contempt);
        }

        public static void EndShock() => _fallen = null;

        /// <summary>The game's value is never negative: the fallen one's allies lose it, his enemies gain it
        /// (ApplyMoraleEffectOnAgentIncapacitated). So the side decides, not the sign (review 2026-12-12: with a sign
        /// test neither trait ever did anything).</summary>
        public static void Adjust(Agent agent, ref float result)
        {
            if (agent == null || _fallen == null || result <= 0f || agent.IsEnemyOf(_fallen)) return;
            if (!_fallenHasContempt && Has(agent, Contempt))
            {
                result = 0f;
                return;
            }
            if (Has(agent, Attribute)) result *= LossFactor;
        }
    }

    [HarmonyPatch(typeof(AgentMoraleInteractionLogic), "ApplyMoraleEffectOnAgentIncapacitated")]
    internal static class MoraleShockSource
    {
        private static void Prefix(Agent __0) => Stubborn.BeginShock(__0);
        private static System.Exception Finalizer(System.Exception __exception)
        {
            Stubborn.EndShock();
            return __exception;
        }
    }

    [HarmonyPatch(typeof(SandboxBattleMoraleModel), nameof(SandboxBattleMoraleModel.CalculateMoraleChangeToCharacter))]
    internal static class StubbornCampaignMorale
    {
        private static void Postfix(Agent __0, ref float __result) => Stubborn.Adjust(__0, ref __result);
    }

    [HarmonyPatch(typeof(CustomBattleMoraleModel), nameof(CustomBattleMoraleModel.CalculateMoraleChangeToCharacter))]
    internal static class StubbornCustomBattleMorale
    {
        private static void Postfix(Agent __0, ref float __result) => Stubborn.Adjust(__0, ref __result);
    }

    /// <summary>
    /// Malign Authority (Warhammer III: the Chaos Dwarfs' goblin, orc and hobgoblin units, "Leadership: +8, range 55m,
    /// enabled if friendly units with Contempt in range"): our hobgoblins, goblin and orc slaves and Black Orcs (the
    /// MalignAuthority attribute) get +Bonus morale while a friendly Contempt troop stands within Radius, and lose it
    /// again when none does. Checked once a second; the morale actually added (it stops at 100) is what is taken
    /// back. Fleeing soldiers are left alone.
    /// </summary>
    internal sealed class MalignAuthorityMissionLogic : MissionLogic
    {
        public const string Attribute = "MalignAuthority";
        public const float Radius = 55f;   // metres
        public const float Bonus = 8f;     // morale points (0 to 100)
        private const float Interval = 1f;

        private readonly Dictionary<Agent, float> _given = new();
        private float _sinceScan = Interval;
        private bool _logged;

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            _given.Remove(affectedAgent);
        }

        protected override void OnEndMission()
        {
            _given.Clear();
        }

        public override void OnMissionTick(float dt)
        {
            _sinceScan += dt;
            if (_sinceScan < Interval) return;
            _sinceScan = 0f;
            try
            {
                float r2 = Radius * Radius;
                int buffed = 0;
                foreach (var team in Mission.Teams)
                {
                    var masters = new List<Vec3>();
                    var slaves = new List<Agent>();
                    foreach (var agent in team.ActiveAgents)
                    {
                        if (!agent.IsHuman || !agent.IsActive()) continue;
                        if (Stubborn.Has(agent, Stubborn.Contempt)) masters.Add(agent.Position);
                        else if (agent.HasAttribute(Attribute)) slaves.Add(agent);
                    }
                    foreach (var slave in slaves)
                    {
                        if (slave.IsRunningAway) continue;
                        var p = slave.Position;
                        bool inRange = masters.Any(m => m.DistanceSquared(p) <= r2);
                        bool has = _given.TryGetValue(slave, out var given);
                        if (inRange && !has)
                        {
                            float before = slave.GetMorale();
                            float after = MathF.Min(100f, before + Bonus);
                            slave.SetMorale(after);
                            _given[slave] = after - before;
                        }
                        else if (!inRange && has)
                        {
                            slave.SetMorale(MathF.Max(0f, slave.GetMorale() - given));
                            _given.Remove(slave);
                        }
                        if (inRange) buffed++;
                    }
                }
                if (!_logged && buffed > 0)
                {
                    _logged = true;
                    ModLog.Info("malign authority: " + buffed + " greenskins near Contempt troops (+" + Bonus + " morale)");
                }
            }
            catch (System.Exception e)
            {
                ModLog.Error("malign authority: " + e.Message);
                _sinceScan = -1000f; // stop for this battle rather than log every second
            }
        }
    }

    /// <summary>
    /// Fire arrows (Anders 2026-12-04: hobgoblin bowmen "should have 10% fire damage and shoot arrows with fire vfx").
    /// The 10% fire is the troops' DamageProportions (TOR takes a troop's damage types from its unit properties, not
    /// its items). The look: arrows shot from a bow by a troop with the DzFireArrows attribute carry TOR's
    /// psys_flaming_weapon, the particle TOR itself puts on missiles from flaming bows
    /// (WeaponHitScriptsMissionLogic.OnAgentShootMissile), which also removes it when the arrow hits an agent. Put on
    /// the arrow, not as a bow trait, so the bow in hand does not burn.
    /// </summary>
    internal sealed class FireArrowsMissionLogic : MissionLogic
    {
        public const string Attribute = "DzFireArrows";
        private const string Particle = "psys_flaming_weapon";
        private bool _logged;

        public override void OnAgentShootMissile(Agent shooterAgent, EquipmentIndex weaponIndex, Vec3 position, Vec3 velocity,
            Mat3 orientation, bool hasRigidBody, int forcedMissileIndex)
        {
            try
            {
                if (shooterAgent == null || shooterAgent.Character == null) return;
                var weapon = shooterAgent.WieldedWeapon;
                if (weapon.IsEmpty || weapon.CurrentUsageItem == null || weapon.CurrentUsageItem.WeaponClass != WeaponClass.Bow) return;
                if (!shooterAgent.HasAttribute(Attribute)) return;
                var missile = Mission.MissilesList.LastOrDefault(m => m.ShooterAgent == shooterAgent);
                if (missile == null) return;
                missile.Entity.AddParticleSystemComponent(Particle);
                if (!_logged)
                {
                    _logged = true;
                    ModLog.Info("fire arrows: first flaming arrow this battle (" + shooterAgent.Character.StringId + ")");
                }
            }
            catch (System.Exception e)
            {
                ModLog.Error("fire arrows: " + e.Message);
            }
        }
    }
}
