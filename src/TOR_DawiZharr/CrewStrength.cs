// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.Artillery;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// A full crew for a full rate of fire (Anders 2026-12-24: "dawi zharr artillery should be by far the most powerful artillery in
    /// TOR so a requirement to have more crew to operate at full efficiency is a good balancing mechanic"). TOR's guns need two men,
    /// the gunner and the loader, and their reload (ArtilleryRangedSiegeWeapon.SetWaitingTimer) asks after no one else. Ours have
    /// helpers' places besides (dz_support..., gen_artillery_prefabs.py: standing points without a tag of TOR's). While a gun reloads,
    /// its clock runs at its share of the crew: with 3 of 4 men at work three quarters as fast. A helper who falls or runs counts from
    /// that moment on. The loader always counts (he is let go and called back as every reload starts).
    /// Since the design review of 2026-12-24 (2.2):
    /// - below its least crew (OurGuns, MinCrew: the Dreadquake 3, the others 2) the clock stands still; a loaded shot may still be fired;
    /// - an unskilled helper counts half (Weight): a Forge-Thrall, Ogre Loader or Gun-Slave. Gunner and loader count in full, for their
    ///   skill is in the reload time already (GunReload.cs).
    /// The helpers never cost a gun its gunner or loader (review 2026-12-24). The game fills a gun's places in their order and lets the
    /// loader go after every shot, so an open helper's place would draw him there instead of to the shells. Therefore:
    /// - an EMPTY helper's place is open only while its gun stands loaded or reloads, has gunner and loader, and no gun of the same crew
    ///   formation is short of either or between its shot and its loader's return (a gun short for GiveUp seconds, for which no one is
    ///   left, no longer counts: it must not cost the others their helpers);
    /// - when a gun has been short for CallAway seconds, one man is let go to fill it: its own helper, else a helper of another gun of the
    ///   formation that keeps its least crew without him (Spares). Gun-Slaves may not aim: if no dwarf helps anywhere, the gun's own waiting
    ///   loader is let go to aim, and the slave loads;
    /// - a gun with gunner and loader but below its least crew, whose open place no one walks to, is sent such a helper, else a man of a gun
    ///   that is silent itself;
    /// - when no gun yields a man, an engineer who stands idle elsewhere in an AI lord's army is called to the crew (IdleMan): once the last
    ///   gun is down, TOR's gun tactic ends and moves every engineer not at a gun to the archers, whom no gun may call;
    /// - the player is never sent from a place;
    /// - a place that stays empty for OwnMen seconds while the crew formation has idle engineers is filled from there (Anders 2026-12-28:
    ///   "engineers are not moving to the dreadquake"). The game sends no one before it has scored every man of that formation
    ///   (DetachmentData.IsPrecalculated); in two battles that took 51 s and more than two and a half minutes. The log says what it saw.
    /// Nothing here is patched: the class has static ActionIndexCache fields (CLAUDE.md), so its timer is read in battle only.
    /// </summary>
    internal sealed class CrewStrengthMissionLogic : MissionLogic
    {
        private const float ScanInterval = 0.5f;
        private const float CallAway = 5f;      // longer than the loader's walk between his places leaves them empty
        private const float GiveUp = 30f;
        private const float CallRange = 80f;    // an idle engineer farther from the gun is left where he is, as in GunSlaves.cs
        private const float Overrun = 15f;      // no one is called to a gun with enemies this near
        private const float OwnMen = 4f;        // the game's own choice comes within two
        private const float OwnMenNext = 1f;    // then one man a second
        private const float Unserved = 10f;
        private const int TorCrew = 2;          // gunner and loader
        private static readonly string[] TorTags = { "Pilot", "Wait", "ammoload", "ammopickup" };

        private sealed class Gun
        {
            public ArtilleryRangedSiegeWeapon Weapon;
            public GunSpec Spec;
            public readonly List<StandingPoint> Own = new();      // TOR's places
            public readonly List<StandingPoint> Helpers = new();
            public bool Gunner, Loader;   // someone is at the place, or on his way to it
            public float Short;      // seconds without a gunner, or without a loader it cannot do without
            public bool IsThin;      // gunner and loader are there, but fewer men than the least crew
            public float Thin;       // seconds of it with an open place no one is walking to
            public float SinceCall;  // seconds of these since a man was last let go for it
            public float Empty;      // seconds with a place open that an idle man of the crew formation could take
            public int Told = -1;    // the crew last told to the player: its men and their work
        }

        private readonly HashSet<ArtilleryRangedSiegeWeapon> _seen = new();
        private readonly List<Gun> _guns = new();
        private readonly HashSet<string> _logged = new();
        private AccessTools.FieldRef<ArtilleryRangedSiegeWeapon, Timer> _timer;
        private AccessTools.FieldRef<ArtilleryRangedSiegeWeapon, Agent> _lastLoader;
        private bool _timerSought;
        private float _sinceScan = ScanInterval;
        private bool _failed;
        private int _ownSent;

        public override void OnMissionTick(float dt)
        {
            if (_failed || Mission.MissionEnded) return;   // the game lets every crew go then
            try
            {
                _sinceScan += dt;
                bool scan = _sinceScan >= ScanInterval;
                if (scan) FindGuns();
                for (int i = _guns.Count - 1; i >= 0; i--)
                {
                    var gun = _guns[i];
                    if (gun.Weapon == null || !gun.Weapon.GameEntity.IsValid || gun.Weapon.IsDisabled || gun.Weapon.IsDestroyed)
                    {
                        _guns.RemoveAt(i);
                        continue;
                    }
                    if (scan) Look(gun, _sinceScan);
                    SlowReload(gun, dt);
                }
                if (!scan) return;
                foreach (var gun in _guns) SendOwn(gun, _sinceScan);
                _sinceScan = 0f;
                foreach (var gun in _guns) CallHelp(gun);
                foreach (var gun in _guns) OpenOrClose(gun);
            }
            catch (Exception e)
            {
                _failed = true;
                foreach (var gun in _guns) foreach (var sp in gun.Helpers) sp.SetIsDeactivatedSynched(false);
                ModLog.Error("crew strength: " + e.Message + " (off for this battle)");
            }
        }

        private void FindGuns()
        {
            foreach (var obj in Mission.MissionObjects)
            {
                if (!(obj is ArtilleryRangedSiegeWeapon weapon) || !_seen.Add(weapon)) continue;
                var spec = OurGuns.Of(weapon);
                if (spec == null || weapon.StandingPoints == null) continue;
                var gun = new Gun { Weapon = weapon, Spec = spec };
                foreach (var sp in weapon.StandingPoints)
                    if (sp != null && sp.GameEntity.IsValid)
                        (IsHelperPlace(sp) ? gun.Helpers : gun.Own).Add(sp);
                GunnerOnlyForPlayer(weapon);
                if (_logged.Add(spec.Name)) ModLog.Info("crew strength: " + spec.Name + " wants a crew of " + (TorCrew + gun.Helpers.Count) + ", at least " + spec.MinCrew);
                if (gun.Helpers.Count > 0) _guns.Add(gun);
            }
        }

        /// <summary>The player is the gunner or nothing (Anders 2026-12-28): shells, loading, waiting and helping are his men's work. The
        /// game's own switch: it shuts out the player alone, and all these places alike, so the order in which AI men choose them stays.</summary>
        private static void GunnerOnlyForPlayer(ArtilleryRangedSiegeWeapon weapon)
        {
            var pilot = weapon.PilotStandingPoint;
            if (pilot == null) return;
            int shut = 0;
            foreach (var sp in weapon.StandingPoints)
            {
                if (sp == null || sp == pilot) continue;
                sp.SetIsDisabledForPlayersSynched(true);
                shut++;
            }
            if (!_shutTold) ModLog.Info("crew strength: the player may take the gunner's place only; " + shut + " other places of the " + weapon.DisplayName + " are shut to him");
            _shutTold = true;
        }

        private static bool _shutTold;

        internal static bool IsHelperPlace(StandingPoint sp) => !TorTags.Any(t => sp.GameEntity.HasTag(t));

        private static bool Manned(StandingPoint sp) => sp.UserAgent != null && sp.UserAgent.IsActive();

        /// <summary>The man at the place or on his way to it.</summary>
        private static Agent ManOf(StandingPoint sp) =>
            Manned(sp) ? sp.UserAgent : sp.HasAIMovingTo && sp.MovingAgent.IsActive() ? sp.MovingAgent : null;

        /// <summary>What a helper's hands are worth: a skilled one's (a hero, or an engineer from the Boiler-Wright up) in full, others' half.</summary>
        private static float Weight(Agent man) =>
            man.IsHero || man.Character?.Level >= 16 || man.HasAttribute("CrewII") || man.HasAttribute("CrewIII") ? 1f : 0.5f;

        private static int Heads(Gun gun) => (gun.Gunner ? 1 : 0) + (gun.Loader ? 1 : 0) + gun.Helpers.Count(sp => ManOf(sp) != null);

        /// <summary>Another gun may have one of its helpers.</summary>
        private static bool Spares(Gun gun) => gun.Short <= 0f && !gun.IsThin && Heads(gun) > gun.Spec.MinCrew;

        private void SlowReload(Gun gun, float dt)
        {
            if (gun.Weapon.State != RangedSiegeWeapon.WeaponState.WaitingBeforeIdle) return;
            if (!_timerSought)
            {
                _timerSought = true;
                _timer = Lookup.Find("crew strength, slower reload", () => AccessTools.FieldRefAccess<ArtilleryRangedSiegeWeapon, Timer>("_timer"));
                _lastLoader = Lookup.Find("crew strength, a man alone at a gun", () => AccessTools.FieldRefAccess<ArtilleryRangedSiegeWeapon, Agent>("_lastLoaderAgent"));
            }
            if (_timer == null) return;   // the helpers' places and the calls for a man still work
            var timer = _timer(gun.Weapon);
            if (timer == null) return;
            int full = TorCrew + gun.Helpers.Count, heads = gun.Gunner ? TorCrew : TorCrew - 1;
            float work = heads;
            foreach (var sp in gun.Helpers)
            {
                if (!Manned(sp)) continue;
                heads++;
                work += Weight(sp.UserAgent);
            }
            float share = Share(heads, work, full, gun.Spec.MinCrew);
            if (share < 1f) timer.AdjustStartTime(dt * (1f - share));   // at 0 the clock stands still
            if (!gun.Gunner && gun.Short < CallAway) return;            // a man alone, on his way from the shells to the seat: tell nothing
            // the clock takes a gunner for two men, also when he loaded the shell himself or his loader fell; the player is told who is there
            int men = gun.Gunner && !gun.Loader && !HasLoader(gun) ? heads - 1 : heads;
            int told = men * 10 + (int)(work * 2f);
            if (told == gun.Told) return;
            Tell(gun, men, work, full, share);
            gun.Told = told;
        }

        /// <summary>The man who brought the last shell lives and is not the gunner himself: between his places no one stands at one.</summary>
        private bool HasLoader(Gun gun)
        {
            if (_lastLoader == null) return true;
            var man = _lastLoader(gun.Weapon);
            return man != null && man.IsActive() && man != gun.Weapon.PilotAgent;
        }

        /// <summary>The rate at which a gun's clock runs, of its full one.</summary>
        internal static float Share(int heads, float work, int full, int least) => heads < least ? 0f : work / full;

        /// <summary>The player hears of it when a gun of the player's side reloads with a changed crew, and only while it is or was short.</summary>
        private void Tell(Gun gun, int heads, float work, int full, float share)
        {
            if (work >= full && gun.Told < 0) return;
            if (!gun.Gunner && !gun.Loader && !gun.Helpers.Any(Manned)) return;   // no one left at it
            if (_logged.Add(gun.Spec.Name + heads + work))
                ModLog.Info("crew strength: " + gun.Spec.Name + (share <= 0f ? " stands still, " + heads + " of " + full + " crew"
                            : " reloads with " + heads + " of " + full + " crew, share " + share.ToString("0.00")));
            if (Mission.PlayerTeam == null || gun.Weapon.Side != Mission.PlayerTeam.Side) return;
            var text = share <= 0f ? new TextObject("{=str_dz_crew_few}{GUN}: only {CREW} of {FULL} crew at work. It takes {MIN} to load it.")
                : heads < full ? new TextObject("{=str_dz_crew_short}{GUN}: {CREW} of {FULL} crew at work, it reloads more slowly.")
                : work < full ? new TextObject("{=str_dz_crew_thralls}{GUN}: every place is manned, but unskilled hands slow the reload.")
                : new TextObject("{=str_dz_crew_full}{GUN}: full crew, full rate of fire.");
            text.SetTextVariable("GUN", gun.Spec.Name);
            text.SetTextVariable("CREW", heads);
            text.SetTextVariable("FULL", full);
            text.SetTextVariable("MIN", gun.Spec.MinCrew);
            InformationManager.DisplayMessage(new InformationMessage(text.ToString()));
        }

        /// <summary>Who is at the gun. The loader has several places, one after the other; he is missed only while the gun waits for its
        /// shell, or stands still for want of men. A gun no formation serves (the player's own, not handed over) misses no one.</summary>
        private static void Look(Gun gun, float dt)
        {
            gun.Gunner = gun.Loader = false;
            foreach (var sp in gun.Own)
            {
                if (ManOf(sp) == null) continue;
                if (sp.GameEntity.HasTag("Pilot")) gun.Gunner = true;
                else gun.Loader = true;
            }
            var crews = gun.Weapon.UserFormations;
            bool served = crews != null && crews.Count > 0;
            var state = gun.Weapon.State;
            bool waits = state == RangedSiegeWeapon.WeaponState.LoadingAmmo || state == RangedSiegeWeapon.WeaponState.WaitingBeforeIdle
                && TorCrew + gun.Helpers.Count(Manned) < gun.Spec.MinCrew;   // as SlowReload counts
            bool missing = served && !(gun.Gunner && (gun.Loader || !waits));
            gun.Short = missing ? gun.Short + dt : 0f;
            gun.IsThin = served && gun.Gunner && gun.Loader && state == RangedSiegeWeapon.WeaponState.WaitingBeforeIdle && Heads(gun) < gun.Spec.MinCrew;
            if (!gun.IsThin) gun.Thin = 0f;
            else if (OpenPlace(gun) != null) gun.Thin += dt;   // not while a silent gun beside it keeps its places shut
            gun.SinceCall = missing || gun.IsThin ? gun.SinceCall + dt : 0f;
        }

        private static StandingPoint OpenPlace(Gun gun) => gun.Helpers.FirstOrDefault(sp => !sp.IsDeactivated && ManOf(sp) == null);

        private static bool SameCrew(Gun a, Gun b)
        {
            if (a == b) return true;
            var one = a.Weapon.UserFormations;
            var other = b.Weapon.UserFormations;
            return one != null && other != null && one.Any(f => other.Contains(f));
        }

        /// <summary>The place the crew formation should fill now: gunner, then loader, then helpers.</summary>
        private static StandingPoint EmptyPlace(Gun gun)
        {
            StandingPoint Free(string tag) => gun.Own.FirstOrDefault(sp => sp.GameEntity.HasTag(tag) && !sp.IsDeactivated && ManOf(sp) == null);
            if (!gun.Gunner) return Free("Pilot");
            if (gun.Loader) return OpenPlace(gun);
            return gun.Weapon.State == RangedSiegeWeapon.WeaponState.LoadingAmmo ? Free("ammopickup") : Free("Wait");
        }

        private void SendOwn(Gun gun, float dt)
        {
            var crew = gun.Weapon.UserFormations?.FirstOrDefault();
            var place = EmptyPlace(gun);
            gun.Empty = place == null ? 0f : gun.Empty + dt;
            if (crew == null)
            {
                if (gun.Empty > Unserved && _logged.Add(gun.Spec.Name + " unserved")) ModLog.Info("crew strength: no formation serves the " + gun.Spec.Name);
                return;
            }
            if (gun.Empty < OwnMen || crew.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Retreat) return;
            gun.Empty = OwnMen - OwnMenNext;
            var at = gun.Weapon.GameEntity.GlobalPosition;
            if (Mission.GetNearbyEnemyAgentCount(crew.Team, at.AsVec2, Overrun) > 0) return;
            var engineers = crew.Arrangement.GetAllUnits().OfType<Agent>().Where(a => a.HasAttribute(DawiZharrArtilleryBehavior.CrewAttribute)).ToList();
            var man = engineers
                .Where(a => !a.IsHero && a.CanBeAssignedForScriptedMovement() && CanHelp(a, gun) && !place.IsDisabledForAgent(a)
                    && a.Position.DistanceSquared(at) < CallRange * CallRange)
                .OrderByDescending(Weight).ThenBy(a => a.Position.DistanceSquared(at)).FirstOrDefault();
            if (_logged.Add(gun.Spec.Name + " own" + (man == null)))
                ModLog.Info("crew strength: the game sent no one to the " + gun.Spec.Name + "; " + (man == null ? "no idle man to send either" : "a man of its crew formation sent")
                    + " (" + crew.FormationIndex + ", " + crew.CountOfUnits + " men, " + engineers.Count + " gun crew in the ranks, " + Scored(gun, crew) + ")");
            if (man == null) return;
            gun.Weapon.AddAgentAtSlotIndex(man, gun.Weapon.StandingPoints.IndexOf(place));
            gun.SinceCall = 0f;
            _ownSent++;
        }

        /// <summary>For the log: how many men the game has scored for this gun, and how many it waits for before it sends anyone.</summary>
        private static string Scored(Gun gun, Formation crew)
        {
            try
            {
                var all = (System.Collections.IDictionary)AccessTools.Field(typeof(DetachmentManager), "_detachmentDataDictionary").GetValue(crew.Team.DetachmentManager);
                var data = all[gun.Weapon];
                if (data == null) return "not known to the game as a place for them";
                var scores = (System.Collections.ICollection)AccessTools.Field(data.GetType(), "agentScores").GetValue(data);
                return scores.Count + " scored of " + AccessTools.Property(data.GetType(), "AgentCount").GetValue(data);
            }
            catch (Exception e)
            {
                return "scores not read: " + e.Message;
            }
        }

        private void CallHelp(Gun gun)
        {
            if (gun.IsThin)
            {
                SendHelper(gun);
                return;
            }
            if (gun.SinceCall < (gun.Short > GiveUp ? GiveUp : CallAway)) return;   // given up, it still asks now and then
            gun.SinceCall = 0f;
            var place = HelperFor(gun, gun);
            for (int i = 0; place == null && i < _guns.Count; i++)
                if (_guns[i] != gun && Spares(_guns[i]) && SameCrew(gun, _guns[i])) place = HelperFor(gun, _guns[i]);
            var idle = place == null ? IdleMan(gun) : null;
            if (place != null)
            {
                place.SetIsDeactivatedSynched(true);   // lets him go; OpenOrClose opens it again
            }
            else if (idle != null)
            {
                Enlist(idle, gun);   // the game sends him to the open place
            }
            else
            {
                if (!gun.Gunner) place = gun.Own.FirstOrDefault(sp => sp.GameEntity.HasTag("Wait") && CanHelp(ManOf(sp), gun));
                if (place == null) return;
                ManOf(place).StopUsingGameObject();
            }
            gun.Short = ScanInterval;   // the helpers' places stay shut while he walks
            if (_logged.Add(gun.Spec.Name + " called"))
                ModLog.Info("crew strength: " + gun.Spec.Name + " short of its " + (gun.Gunner ? "loader" : "gunner") + ", a man called to it");
        }

        /// <summary>For a gun below its least crew whose places no one takes: a helper another gun can spare, else a man of a gun that is short of its
        /// gunner or loader and silent anyway, else an idle engineer. He goes straight to the place: let go, he would take any gun's.</summary>
        private void SendHelper(Gun gun)
        {
            if (gun.SinceCall < CallAway) return;
            var open = OpenPlace(gun);
            if (open == null) return;
            gun.SinceCall = 0f;
            var others = _guns.Where(g => g != gun && gun.Thin <= GiveUp && SameCrew(gun, g)).ToList();   // later only idle men
            var man = others.Where(Spares).SelectMany(g => g.Helpers).Select(ManOf).FirstOrDefault(a => a != null && a.IsAIControlled)
                      ?? others.Where(g => g.Short > CallAway).SelectMany(g => g.Own.Concat(g.Helpers)).Select(ManOf).FirstOrDefault(a => a != null && a.IsAIControlled);
            if (man != null) man.StopUsingGameObject();   // back in his formation, then assigned once, as GunSlaves.Send does
            else if ((man = IdleMan(gun)) != null) Enlist(man, gun);
            else return;
            gun.Weapon.AddAgentAtSlotIndex(man, gun.Weapon.StandingPoints.IndexOf(open));
            if (_logged.Add(gun.Spec.Name + " helper")) ModLog.Info("crew strength: " + gun.Spec.Name + " below its least crew, a man sent to it");
        }

        /// <summary>The best and nearest engineer of an AI lord's army who serves no gun and stands in another formation than the gun's crew (the
        /// game sends the crew's own idle men). The player's formations are his own business.</summary>
        private Agent IdleMan(Gun gun)
        {
            var crew = gun.Weapon.UserFormations?.FirstOrDefault();
            if (crew == null || !crew.IsAIControlled) return null;
            var at = gun.Weapon.GameEntity.GlobalPosition;
            if (Mission.GetNearbyEnemyAgentCount(crew.Team, at.AsVec2, Overrun) > 0) return null;
            return crew.Team.ActiveAgents
                .Where(a => a.Formation != crew && a.Formation?.IsAIControlled != false && !a.IsHero && a.CanBeAssignedForScriptedMovement()
                    && a.HasAttribute(DawiZharrArtilleryBehavior.CrewAttribute) && CanHelp(a, gun) && a.Position.DistanceSquared(at) < CallRange * CallRange)
                .OrderByDescending(Weight).ThenBy(a => a.Position.DistanceSquared(at)).FirstOrDefault();
        }

        private void Enlist(Agent man, Gun gun)
        {
            man.Formation = gun.Weapon.UserFormations[0];
            if (_logged.Add(gun.Spec.Name + " idle")) ModLog.Info("crew strength: an idle engineer called to the " + gun.Spec.Name);
        }

        /// <summary>A helper's place of one gun whose man can do what the other lacks; to load, an Ogre Loader or Gun-Slave first.</summary>
        private static StandingPoint HelperFor(Gun needy, Gun from) =>
            from.Helpers.Where(sp => CanHelp(ManOf(sp), needy))
                .OrderByDescending(sp => GunSlaveMissionLogic.IsGunSlave(ManOf(sp))).FirstOrDefault();

        /// <summary>Gun-Slaves may not aim where the gunner's place is closed to them (GunSlaves.cs; the slave revolt's cannon is theirs).</summary>
        private static bool CanHelp(Agent man, Gun needy) =>
            man != null && man.IsAIControlled && (needy.Gunner || !GunSlaveMissionLogic.IsGunSlave(man)
                || !GunSlaveMissionLogic.Spots.ContainsKey(needy.Weapon.PilotStandingPoint));

        /// <summary>Between its shot and its loader's return to the waiting place, when he is let go twice and would take any open place; or
        /// short of a man, and not given up.</summary>
        private static bool NeedsItsMen(Gun gun)
        {
            if (gun.Short > GiveUp) return false;
            var state = gun.Weapon.State;
            return gun.Short > 0f || (state != RangedSiegeWeapon.WeaponState.Idle
                && (state != RangedSiegeWeapon.WeaponState.WaitingBeforeIdle || !gun.Loader));
        }

        private void OpenOrClose(Gun gun)
        {
            var state = gun.Weapon.State;
            bool open = gun.Gunner && gun.Loader
                && (state == RangedSiegeWeapon.WeaponState.Idle || state == RangedSiegeWeapon.WeaponState.WaitingBeforeIdle)
                && !_guns.Any(g => NeedsItsMen(g) && SameCrew(g, gun));
            foreach (var sp in gun.Helpers)
                if (sp.IsDeactivated == open && (open || ManOf(sp) == null)) sp.SetIsDeactivatedSynched(!open);
        }

        protected override void OnEndMission()
        {
            if (_ownSent > 0) ModLog.Info("crew strength: " + _ownSent + " men sent to guns the game left waiting");
            _guns.Clear();
            _seen.Clear();
        }
    }
}
