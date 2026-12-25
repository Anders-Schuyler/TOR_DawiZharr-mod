// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TOR_Core.Extensions;
using TOR_Core.Items;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Our standards' own effects, on top of the game's banner effect each item carries (dz_items/dz_banners.xml).
    /// Every second each living soldier carrying one gives every member of his formation within 25 m of him, himself
    /// too, its effect for 2 s, so it ends within 2 s of leaving the standard or of its bearer's death. In battle a
    /// formation's banner is carried by one of its soldiers, never a hero (TOR's TORBattleBannerBearersModel), so the
    /// bearer is found by the item in his weapon slots. Anders 2026-12-21: "bearers formation within 25m".
    /// - Lammasu's Beard ("a ward save and magic resistance"): dz_lammasu_ward (15% less damage of every kind) and
    ///   dz_lammasu_magic (30% less Magical damage), TOR status effects.
    /// - Molten Bull of Hashut ("additional fire damage as well as Melee damage"; the melee damage is the item's game
    ///   effect): the item trait dz_banner_molten_fire (20% extra fire damage) on the weapon in hand. TOR's status
    ///   effects can only raise fire damage a weapon already deals, so this is a timed weapon trait, as TOR's Flaming
    ///   Weapon spell gives. Adding a trait the weapon has lengthens it by the time given, so it is topped up to 2 s
    ///   from now, never added again whole.
    /// - Hobgoblin Standard (TW:WH3: hobgoblins +5 melee defence; the +10 leadership is the item's game effect):
    ///   dz_hobgoblin_standard_def (10% less melee damage) on hobgoblins only, the bearer's formation within 25 m.
    /// - Banner of the Khanate (TW:WH3: hobgoblins +4 melee attack and Frenzy; more melee damage for all is the item's game
    ///   effect): dz_khanate_frenzy_dmg and _ats (10% more melee damage, 10% faster blows), hobgoblins only (2026-12-22).
    /// - Shroud of the Ancestor (Anders 2026-12-21: "gain hatred dawi (bonus melee attack against Dawi npcs)"; the
    ///   melee damage is the item's game effect): the bearer's formation within 25 m deals 20% more melee damage to
    ///   TOR's dwarfs (race "dwarf", never ours). No status effect can pick its victims, so the soldiers are marked
    ///   (ShroudUntil, 2 s) and ShroudHatred adds the damage to their hits, as Regiments' anti-infantry. Dormant until
    ///   the item exists (it waits for its model's publish).
    /// </summary>
    internal sealed class BannerAurasMissionLogic : MissionLogic
    {
        public const string LammasuBanner = "tor_cd_banner_lammasu_001";
        public const string MoltenBullBanner = "tor_cd_banner_bull_molten_001";
        public const string MoltenFireTrait = "dz_banner_molten_fire";
        public const string HobgoblinBanner = "tor_cd_banner_hobgoblin_001";
        public const string KhanateBanner = "tor_cd_banner_khanate_001";
        public const string ShroudBanner = "tor_cd_banner_shroud_001";
        public const float ShroudBonus = 0.20f;

        /// <summary> Soldiers near a Shroud of the Ancestor, with the mission time it wears off. </summary>
        internal static readonly Dictionary<Agent, float> ShroudUntil = new();
        internal static int DwarfRace = -1;
        internal static bool ShroudHitLogged;
        private const float Interval = 1f;
        private const float Seconds = 2f;
        private const float RadiusSquared = 625f; // 25 m

        private readonly Dictionary<Agent, float> _fireUntil = new();
        private ItemTrait _fire;
        private float _since;
        private bool _lammasuFailed, _fireFailed, _lammasuLogged, _fireLogged, _hobFailed, _hobLogged, _khanFailed, _khanLogged, _shroudFailed, _shroudLogged;
        private int _hobgoblinRace = -1;

        public override void AfterStart()
        {
            _fire = ItemTraitManager.Instance?.GetItemTraitByStringId(MoltenFireTrait);
            if (_fire == null) ModLog.Error("banners: item trait " + MoltenFireTrait + " missing, the Molten Bull gives no fire");
            int race = TaleWorlds.Core.FaceGen.GetRaceOrDefault("hobgoblin");
            _hobgoblinRace = race > 0 ? race : -1; // 0 is human: the race did not load
            if (_hobgoblinRace < 0) ModLog.Error("banners: hobgoblin race not loaded, the Hobgoblin Standard and the Banner of the Khanate give their hobgoblins nothing");
            int dwarf = TaleWorlds.Core.FaceGen.GetRaceOrDefault("dwarf");
            DwarfRace = dwarf > 0 ? dwarf : -1;
            ShroudUntil.Clear();
            ShroudHitLogged = false;
        }

        protected override void OnEndMission()
        {
            _fireUntil.Clear();
            ShroudUntil.Clear();
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            _fireUntil.Remove(affectedAgent);
            ShroudUntil.Remove(affectedAgent);
        }

        public override void OnMissionTick(float dt)
        {
            _since += dt;
            if (_since < Interval) return;
            _since = 0f;
            List<Agent> lammasu = null, molten = null, hob = null, shroud = null, khan = null;
            foreach (var agent in Mission.Agents)
            {
                if (!agent.IsActive() || !agent.IsHuman || agent.Formation == null) continue;
                var banner = BannerOf(agent);
                if (banner == LammasuBanner) (lammasu ??= new List<Agent>()).Add(agent);
                else if (banner == MoltenBullBanner) (molten ??= new List<Agent>()).Add(agent);
                else if (banner == HobgoblinBanner) (hob ??= new List<Agent>()).Add(agent);
                else if (banner == KhanateBanner) (khan ??= new List<Agent>()).Add(agent);
                else if (banner == ShroudBanner) (shroud ??= new List<Agent>()).Add(agent);
            }
            if (lammasu != null && !_lammasuFailed) Lammasu(lammasu);
            if (molten != null && !_fireFailed && _fire != null) MoltenBull(molten);
            if (hob != null && !_hobFailed && _hobgoblinRace > 0) HobgoblinStandard(hob);
            if (khan != null && !_khanFailed && _hobgoblinRace > 0) Khanate(khan);
            if (shroud != null && !_shroudFailed && DwarfRace > 0) Shroud(shroud);
        }

        private void Shroud(List<Agent> bearers)
        {
            try
            {
                var near = Near(bearers);
                var until = Mission.CurrentTime + Seconds;
                foreach (var agent in near.Keys) ShroudUntil[agent] = until;
                if (!_shroudLogged && near.Count > 0)
                {
                    _shroudLogged = true;
                    ModLog.Info("banners: Shroud of the Ancestor stirs hatred in " + near.Count + " soldiers (" + bearers.Count + " bearer(s))");
                }
            }
            catch (System.Exception e)
            {
                _shroudFailed = true;
                ModLog.Error("banners: Shroud of the Ancestor: " + e.Message);
            }
        }

        /// <summary> Shroud of the Ancestor's hatred: a melee hit by a marked soldier on one of TOR's dwarfs gets 20%
        /// more physical damage (TOR's extra damage array, as Regiments.AntiInfantry). Parameters by position. </summary>
        [PatchAtGameStart]
        [HarmonyPatch(typeof(TORDamageHelper), nameof(TORDamageHelper.ApplyCareerPassives))]
        internal static class ShroudHatred
        {
            private static void Postfix(Agent __0, Agent __1, AttackTypeMask __2, float[] __3)
            {
                if (ShroudUntil.Count == 0 || __3 == null || __2 != AttackTypeMask.Melee || __0 == null || __1 == null) return;
                if (__1.Character == null || __1.Character.Race != DwarfRace) return;
                if (!ShroudUntil.TryGetValue(__0, out var until) || Mission.Current == null || Mission.Current.CurrentTime > until) return;
                __3[(int)DamageType.Physical] += ShroudBonus;
                if (ShroudHitLogged) return;
                ShroudHitLogged = true;
                ModLog.Info("banners: Shroud of the Ancestor: +" + (int)(ShroudBonus * 100) + "% on " + __0.Character?.StringId + " hitting " + __1.Character.StringId);
            }
        }

        private void HobgoblinStandard(List<Agent> bearers)
        {
            try
            {
                int n = 0;
                foreach (var pair in Near(bearers))
                {
                    if (pair.Key.Character?.Race != _hobgoblinRace) continue;
                    pair.Key.ApplyStatusEffect("dz_hobgoblin_standard_def", pair.Value, Seconds, false);
                    n++;
                }
                if (!_hobLogged && n > 0)
                {
                    _hobLogged = true;
                    ModLog.Info("banners: Hobgoblin Standard steadies " + n + " hobgoblins (" + bearers.Count + " bearer(s))");
                }
            }
            catch (System.Exception e)
            {
                _hobFailed = true;
                ModLog.Error("banners: Hobgoblin Standard: " + e.Message);
            }
        }

        private void Khanate(List<Agent> bearers)
        {
            try
            {
                int n = 0;
                foreach (var pair in Near(bearers))
                {
                    if (pair.Key.Character?.Race != _hobgoblinRace) continue;
                    pair.Key.ApplyStatusEffect("dz_khanate_frenzy_dmg", pair.Value, Seconds, false);
                    pair.Key.ApplyStatusEffect("dz_khanate_frenzy_ats", pair.Value, Seconds, false);
                    n++;
                }
                if (!_khanLogged && n > 0)
                {
                    _khanLogged = true;
                    ModLog.Info("banners: Banner of the Khanate drives " + n + " hobgoblins to frenzy (" + bearers.Count + " bearer(s))");
                }
            }
            catch (System.Exception e)
            {
                _khanFailed = true;
                ModLog.Error("banners: Banner of the Khanate: " + e.Message);
            }
        }

        private void Lammasu(List<Agent> bearers)
        {
            try
            {
                var warded = Near(bearers);
                foreach (var pair in warded)
                {
                    pair.Key.ApplyStatusEffect("dz_lammasu_ward", pair.Value, Seconds, false);
                    pair.Key.ApplyStatusEffect("dz_lammasu_magic", pair.Value, Seconds, false);
                }
                if (!_lammasuLogged && warded.Count > 0)
                {
                    _lammasuLogged = true;
                    ModLog.Info("banners: Lammasu's Beard wards " + warded.Count + " soldiers (" + bearers.Count + " bearer(s))");
                }
            }
            catch (System.Exception e)
            {
                _lammasuFailed = true;
                ModLog.Error("banners: Lammasu's Beard: " + e.Message);
            }
        }

        private void MoltenBull(List<Agent> bearers)
        {
            try
            {
                var now = Mission.CurrentTime;
                var until = now + Seconds;
                int lit = 0;
                foreach (var agent in Near(bearers).Keys)
                {
                    var comp = agent.GetComponent<ItemTraitAgentComponent>();
                    if (comp == null) continue;
                    // the trait still on the weapon runs out at _fireUntil[agent]: add only the time up to 2 s from now
                    float add = _fireUntil.TryGetValue(agent, out var left) && left > now ? until - left : Seconds;
                    if (add <= 0.01f) continue;
                    comp.AddTraitToWieldedWeapon(_fire, add);
                    _fireUntil[agent] = until;
                    lit++;
                }
                if (!_fireLogged && lit > 0)
                {
                    _fireLogged = true;
                    ModLog.Info("banners: Molten Bull sets " + lit + " soldiers' weapons alight (" + bearers.Count + " bearer(s))");
                }
            }
            catch (System.Exception e)
            {
                _fireFailed = true;
                ModLog.Error("banners: Molten Bull: " + e.Message);
            }
        }

        /// <summary> Each soldier within 25 m of a bearer of his own formation, once, with the bearer who reaches him. </summary>
        private Dictionary<Agent, Agent> Near(List<Agent> bearers)
        {
            var near = new Dictionary<Agent, Agent>();
            foreach (var bearer in bearers)
            {
                var at = bearer.Position;
                foreach (var agent in Mission.Agents)
                {
                    if (agent.Formation != bearer.Formation || !agent.IsActive() || !agent.IsHuman || near.ContainsKey(agent)) continue;
                    if (agent.Position.DistanceSquared(at) <= RadiusSquared) near[agent] = bearer;
                }
            }
            return near;
        }

        /// <summary> The id of the first of our aura standards in the agent's weapon slots (a bearer holds it in his
        /// off hand), or null. </summary>
        private static string BannerOf(Agent agent)
        {
            for (var slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumAllWeaponSlots; slot++)
            {
                var id = agent.Equipment[slot].Item?.StringId;
                if (id == LammasuBanner || id == MoltenBullBanner || id == HobgoblinBanner || id == KhanateBanner || id == ShroudBanner) return id;
            }
            return null;
        }
    }

    /// <summary>
    /// The wolf totems (dz_banners.xml) only speed up mounts. The game deals a lord a banner of his culture and level at random
    /// (DefaultBannerItemModel), so without this one Dawi Zharr lord in six would carry one over a host on foot. A totem goes only
    /// to a lord whose party is at least a third riders; anyone else picks among the rest.
    /// </summary>
    [HarmonyPatch(typeof(DefaultBannerItemModel), nameof(DefaultBannerItemModel.GetPossibleRewardBannerItemsForHero))]
    internal static class WolfTotems
    {
        private const string Totem = "tor_cd_banner_wolf_";
        private const float RiderShare = 1f / 3f;
        private static bool _errorLogged;

        private static void Postfix(Hero hero, ref IEnumerable<ItemObject> __result)
        {
            try
            {
                if (__result == null || hero?.Culture?.StringId != CultureGaps.CultureId || Rides(hero)) return;
                __result = __result.Where(i => !i.StringId.StartsWith(Totem, System.StringComparison.Ordinal)).ToList();
            }
            catch (System.Exception e)
            {
                if (!_errorLogged) ModLog.Error("banners: wolf totems: " + e.Message);
                _errorLogged = true;
            }
        }

        private static bool Rides(Hero hero)
        {
            var roster = hero.PartyBelongedTo?.LeaderHero == hero ? hero.PartyBelongedTo.MemberRoster : null;
            if (roster == null || roster.TotalManCount == 0) return false;
            int riders = roster.GetTroopRoster().Where(e => e.Character != null && e.Character.IsMounted).Sum(e => e.Number);
            return riders >= roster.TotalManCount * RiderShare;
        }
    }
}
