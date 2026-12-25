// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.MountAndBlade.ViewModelCollection.HUD;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The Iron Daemon in battle (Anders 2026-12-16 to 2026-12-24), and the Daemon's Tongue, which differs only in its guns (DaemonTongue.cs). Both are troops,
    /// never anyone's own mount (Anders 2026-12-23): one troop is one machine with driver, loader and stoker. The troop's horse item is the machine:
    /// - A separate, rigid hull follows the item's hidden horse over the ground. Rigged to the horse skeleton it bobbed with every stride (no horse
    ///   bone stays level). The horse and its rider are hidden; the horse still does the moving, colliding and charging.
    /// - Two fixed steam cannons fire a shrapnel burst forward: the base game's grapeshot pieces with TOR's cannon flash. Each shot fires one, left
    ///   then right, then both reload. The player fires with the attack key while he drives, his own weapons sheathed; an AI driver fires when an
    ///   enemy stands ahead and in range, and drives by MachineTactics.cs (MachineDriver.cs).
    /// - Crew: the stoker keeps its speed (UnstokedSpeed without him), the loader its reload (UnmannedReload without him). An AI's machine brings its
    ///   own two (MachineCrew.cs); to the player's come engineers of our line (tor_cd_infernal_engineer_*) who stand near and man no gun.
    /// - Below half its hit points it loses speed, turning and reload with every hit (Wear; Anders 2026-12-24).
    /// - Who is seen aboard is a figure (MakeFigure): the rider must stay in the hidden saddle to steer, and agents cannot stand on the hull.
    /// - Places on the hull are the model's at full size, game space, +y forward (tools/oneoff/build_iron_daemon_v3.py). It is drawn at full size.
    /// Where it is added: Fits. A machine appears in field battles, custom battles, raids and among a sally's defenders; where the game gives no mounts
    /// (siege assaults, hideouts, fights in towns) it stays in the camp (MachinesInCamp.cs). No hull is made for a driver without a horse agent.
    /// </summary>
    internal sealed partial class IronDaemonMissionLogic : MissionLogic, IPlayerInputEffector
    {
        internal const string IronDaemonTroop = "tor_cd_iron_daemon", DaemonsTongueTroop = "tor_cd_daemons_tongue";
        internal const string HellboundTroop = "tor_cd_iron_daemon_hellbound", HellboundTongueTroop = "tor_cd_daemons_tongue_hellbound"; // their promotions (Anders 2026-12-24)
        internal const string IronDaemonItem = "tor_cd_mount_iron_daemon", DaemonsTongueItem = "tor_cd_mount_daemons_tongue";
        internal const string HellboundItem = "tor_cd_mount_iron_daemon_hellbound", HellboundTongueItem = "tor_cd_mount_daemons_tongue_hellbound";
        private const string HullMesh = "dz_iron_daemon_hull";

        internal static bool IsMachineTroop(BasicCharacterObject c) => c != null && (c.StringId == IronDaemonTroop || c.StringId == DaemonsTongueTroop || IsHellboundTroop(c));
        internal static bool IsMachineItem(ItemObject i) => i != null && (i.StringId == IronDaemonItem || i.StringId == DaemonsTongueItem || IsHellboundItem(i));
        internal static bool IsHellboundTroop(BasicCharacterObject c) => c != null && (c.StringId == HellboundTroop || c.StringId == HellboundTongueTroop);
        internal static bool IsHellboundItem(ItemObject i) => i != null && (i.StringId == HellboundItem || i.StringId == HellboundTongueItem);

        /// <summary>Every model of both machines is in the game, asked once. False until the Modding Kit publish: then nobody gets one (custom battle hides
        /// them, the campaign grants and sells none) and no hull is drawn.</summary>
        internal static bool Published
        {
            get
            {
                if (_published.HasValue) return _published.Value;
                try
                {
                    var missing = new List<string>();
                    foreach (var name in new[] { HullMesh, "dz_iron_daemon_ride", WheelMesh + "front", WheelMesh + "mid", WheelMesh + "rear",
                                                 TongueHullMesh, TongueGunsMesh, "dz_daemons_tongue_ride" })
                        if (MetaMesh.GetCopy(name, false, true) == null) missing.Add(name);
                    _published = missing.Count == 0;
                    ModLog.Info("iron daemon: " + (missing.Count == 0 ? "all models found" : "not published yet, no machines: " + string.Join(", ", missing) + " missing"));
                }
                catch (Exception ex)
                {
                    _published = false;
                    ModLog.Error("iron daemon: looking for its models: " + ex.Message);
                }
                return _published.Value;
            }
        }

        private static bool? _published;

        /// <summary>The missions it belongs in: those that spawn both sides' troops with MissionAgentSpawnLogic (field and custom battles, raids, sieges, sallies).
        /// The other missions have none: towns, conversations, arenas, hideouts. Asked in OnMissionBehaviorInitialize, when the
        /// mission's own behaviours are all there. In a siege assault it finds no machine and does nothing.</summary>
        internal static bool Fits(Mission mission) => Published && mission?.GetMissionBehavior<MissionAgentSpawnLogic>() != null;

        private const float TurnRate = 6f;      // how fast the hull's heading follows the mount's (per second)
        private const float LiftRate = 8f;      // how fast its height follows the ground
        private const float TiltRate = 5f;      // how fast its pitch and roll follow the slope (per second)
        private const float MaxTiltCos = 0.8f;  // steeper than about 37 degrees is a wall or a rock, not a slope: ignored
        private const float SlopeProbe = 0.8f;  // the slope is read this far toward the hull's ends and sides

        // the model's places, full size, game space (+y forward): the chimney stands on the left, outside the cannon (Anders 2026-12-24)
        private static readonly Vec3 Stack = new Vec3(-0.84f, 0.115f, 4.45f);
        private static readonly Vec3 TongueStack = new Vec3(-0.885f, 0.115f, 4.45f);    // the Daemon's Tongue's stands further out, clear of its guns
        private static readonly Vec3[] Muzzles = { new Vec3(-0.42f, 2.05f, 2.34f), new Vec3(0.42f, 2.05f, 2.34f) };
        // the chimneys' smoke, also the Dreadquake's (Artillery.cs). Native's psys_flue_smoke_tall drew its whole
        // flipbook sheet as tinted squares in battle (Anders 2026-12-19, screenshot); TOR's burnt-body smoke (pack6.tpac)
        // is one TOR shows in battles. To try another without a rebuild: put its name on the first line of
        // <module>/dz_chimney_smoke.txt (read at each battle's first chimney).
        private const string DefaultChimneySmoke = "psys_burnt_limb_smoke";
        private const int ChimneyPlumes = 5;
        private static string _chimneySmoke;
        private static Mission _chimneySmokeMission;
        internal static string ChimneySmoke
        {
            get
            {
                if (_chimneySmoke != null && _chimneySmokeMission == Mission.Current) return _chimneySmoke;
                _chimneySmoke = DefaultChimneySmoke;
                _chimneySmokeMission = Mission.Current;
                try
                {
                    var file = System.IO.Path.Combine(TaleWorlds.ModuleManager.ModuleHelper.GetModuleFullPath("TOR_DawiZharr"), "dz_chimney_smoke.txt");
                    if (System.IO.File.Exists(file))
                    {
                        foreach (var line in System.IO.File.ReadAllLines(file))
                        {
                            var name = line.Trim();
                            if (name.Length == 0 || name.StartsWith("#")) continue;
                            _chimneySmoke = name;
                            ModLog.Info("chimney smoke from dz_chimney_smoke.txt: " + name);
                            break;
                        }
                    }
                }
                catch (Exception ex) { ModLog.Error("chimney smoke file: " + ex.Message); }
                return _chimneySmoke;
            }
        }
        private const string FlashParticle = "psys_cannon_shot_1";     // TOR's cannon
        private const string ShotSound = "mortar_explosion_1";         // TOR's
        private const string Pellet = "grapeshot_projectile";          // SandBoxCore, as the siege engines' grapeshot
        private const int PelletsPerMuzzle = 16;    // Anders 2026-12-18: 12 to 20 per steam cannon (TOR's blunderbuss fires 6)
        // each pellet's share of a hit's Gunpowder experience (Anders 2026-12-19: "scale down the gunpowder xp"; 179 for
        // one pellet's kill, 16 pellets a shot): a shot whose every pellet hits earns about two full hits
        private const float PelletXpShare = 2f / PelletsPerMuzzle;
        // m/s; 65 lobbed the burst like a mortar's (Anders 2026-12-19: "flatter ... more like a giant shotgun"); speed
        // and base speed are the same, so the damage stays the pellet's own
        private const float PelletSpeed = 180f;
        private const float Spread = 0.09f;         // the burst's half cone (radians, about 5 degrees)
        private const float Lift = 0f;              // level: from 2.3 m up the flat burst lands about 100 m out
        private const float ReloadSeconds = 10f;    // after both rounds
        private const float ShotGap = 0.6f;         // between the two rounds
        private const int Rounds = 2;               // one per cannon
        private const float AiRange = 45f;          // an AI driver fires at an enemy this near
        private const float AiCone = 0.96f;         // and this far ahead (cosine: about 16 degrees either side)

        private const string CrewPrefix = "tor_cd_infernal_engineer_";
        private const int Seats = 2;
        // where they stand aboard: the loader beside the driver at the controls (z 1.11), the stoker on the coal (its top is z 1.68)
        private static readonly Vec3[] Stands = { new Vec3(-0.42f, -1.85f, 1.11f), new Vec3(-0.2f, -2.95f, 1.68f) };
        private static readonly string[] StandNames = { "controls beside the driver", "coal box" };
        private static readonly Vec3 DriverStand = new Vec3(0.42f, -1.85f, 1.11f);
        private const float CallRange = 30f;        // engineers this near come to ride it
        private const float BoardReach = 2.5f;      // and board within this of their place
        private const float CallGiveUp = 20f;       // seconds walking without getting there: let go
        private const int LoaderSeat = 0, StokerSeat = 1;
        private const float UnstokedSpeed = 0.6f;   // top speed without the stoker, a share of the mount item's
        private const float UnmannedReload = 2f;    // reload without the loader, times ReloadSeconds
        // damage (Anders 2026-12-24: "the iron daemons should have reduced performance as they are damaged starting at 50% health"): from WearFrom of its
        // hit points down to none, its speed, turning and rate of fire fall evenly from all to WornOut of them
        private const float WearFrom = 0.5f, WornOut = 0.5f;
        private const float BadlyDamaged = 0.25f;   // of its hit points: more smoke, and the player is told again
        // where a damaged machine smokes besides: its left side, under the chimney and out of the driver's view; the first from WearFrom, the others from BadlyDamaged
        private static readonly Vec3[] Leaks = { new Vec3(-1.2f, 0.5f, 1.75f), new Vec3(-1.2f, -0.7f, 1.75f), new Vec3(-0.7f, 0.9f, 2.5f) };
        private const float ScanEvery = 1f;
        private const float CameraBack = 3.2f;      // the driving camera: this far behind the driver's head (m)
        private const float CameraSide = 0.46f;     // to his right: the chimney is on the left, and stood in the middle of the view from there
        private const float CameraUp = 0.9f;        // above it
        private const float CameraAhead = 14f;      // looking at a point this far ahead of him
        private const float CameraFov = 1.15f;      // vertical, radians (about 65 degrees)
        private const float CameraZoomFov = 0.5f;   // held right mouse button (Defend): about 29 degrees, 2.3 times closer
        private const float ZoomRate = 10f;         // how fast the view closes in and opens out, per second
        private static float _fov = CameraFov;      // the driving camera's field of view now
        // aiming (Anders 2026-12-19: "a targeting reticle that has a slight ability to adjust/aim it", then "the bannerlord
        // standard reticle"): the mouse turns the guns a little off the hull's heading and raises or lowers them; the
        // camera looks at where the burst lands, and the game's own crosshair sits there, in the middle of the screen
        private const float AimYawMax = 0.2f;       // either side of the heading (radians, about 11 degrees)
        private const float AimPitchMin = -0.06f;   // down: the burst lands about 40 m out
        private const float AimPitchMax = 0.06f;    // up: further (the flat burst carries far)
        private const float AimSensitivity = 0.0015f; // radians per pixel of mouse movement
        private const string CrosshairMovie = "Crosshair";  // Native GUI/Prefabs/Mission/Crosshair.xml, as MissionGauntletCrosshair
        private const float CameraTurnRate = 10f;   // how fast the camera follows the aim point (per second)
        private const float Gravity = 9.806f;
        private const float RingStep = 0.02f;       // seconds per step of the predicted flight
        private const float RingMaxFlight = 4f;     // seconds; a burst still flying after this shows the ring at its end

        private sealed class Hull
        {
            internal GameEntity Entity;
            internal Agent Rider;
            internal Vec2 Heading;
            internal float Z;
            internal bool Fitted;        // its smoke, armour and wheels are on (the first tick)
            internal float Ready;        // mission time when the guns can fire again
            internal int Loaded = Rounds; // rounds left before reloading; the next cannon is Rounds - Loaded
            internal bool Reloading;
            internal readonly Agent[] Crew = new Agent[Seats];
            internal readonly bool[] Aboard = new bool[Seats];
            internal readonly float[] Called = new float[Seats];  // mission time each was called
            internal float BaseSpeed = -1f, SetSpeed = -1f;       // the machine's top speed with a stoker, and what we last set
            internal int Boost = -1;                              // crew aboard when the speed was last set
            internal float BaseManeuver;                          // as BaseSpeed, for its turning
            internal float Condition = 1f, SetCondition = 1f;     // the share of its speed, turning and rate of fire that damage leaves it; and when they were last set
            internal float Owed;                                  // damage below one hit point, for the next hit (MachineDamage.cs)
            internal int Faults;                                  // ticks that failed
            internal int Damage;                                  // 0 sound, 1 below WearFrom, 2 below BadlyDamaged: what has been shown
            internal float HalfLength = 2.4f, HalfWidth = 1f;
            internal AgentVisuals StandIn;  // the visible driver, a figure
            internal readonly AgentVisuals[] Figures = new AgentVisuals[Seats];  // the crew aboard as seen
            internal Agent StandInFor;   // the rider it stands in for
            internal bool Wrecked;       // killed through its armour: the hull stays as a wreck
            internal readonly List<Wheel> Wheels = new List<Wheel>();
            internal Vec3 LastPos;       // where the hull was last tick, for the wheels
            internal bool HasLastPos;
            internal float AimYaw, AimPitch;  // the guns' turn off the heading (left is plus) and their raise above Lift
            internal float Wanted;       // the raise the player steered to, before the slope's limits
            internal bool Hellbound;     // a daemon bound in it: magic in its shot, a ward save, fire in its eyes (MachineDamage.cs)
            internal readonly List<ParticleSystem> DaemonFires = new List<ParticleSystem>();
            internal Light DaemonLight;
            internal bool Tongue;        // the Daemon's Tongue: two flame guns for the cannons (DaemonTongue.cs)
            internal Flames Burst;       // its burst, while one burns
            internal Drive Pilot;        // an AI driver's tactics (MachineDriver.cs)
            // the three places (MachineCrew.cs)
            internal Agent First;        // the driver it came with
            internal Agent Last;         // who drove it last
            internal bool OwnCrew;       // he is an AI: crew of its own, figures only
            internal readonly bool[] Own = new bool[Seats];       // which of them still live
            internal bool Vacant;        // the driver was killed: his place is to be filled first
            internal float VacantAt;
            internal Team Side;          // the dead driver's
            internal Agent Climber;      // the engineer taking the controls now
            internal float ClimbFrom, ClimbAsk;
            internal bool ClimbByAi;
            internal int ClimbTries;
            internal float LastShot = -1f;  // mission time of its last shot or burst
            internal Vec3 Up = Vec3.Up;  // the hull's up, eased toward the ground's slope under it
        }

        private sealed class Wheel
        {
            internal GameEntity Entity;
            internal Vec3 Axle;          // on the hull
            internal float Radius;
            internal bool Right;
            internal float Angle;
        }

        // the wheel meshes: axle on the left (+x) side, and radius
        private const string WheelMesh = "dz_iron_daemon_wheel_";
        private static readonly (string name, Vec3 axle, float radius)[] Wheels =
        {
            ("front", new Vec3(1.325f, 1.182f, 0.86f), 0.886f),
            ("mid", new Vec3(1.325f, -0.718f, 0.86f), 0.886f),
            ("rear", new Vec3(1.28f, -2.878f, 0.62f), 0.638f),
        };

        private float _nextScan;
        private const string HellPellet = "tor_cd_weapon_ammo_hellbound_grapeshot"; // the same shot, part of its damage magic
        private static ItemObject _pellet, _hellPellet;
        private static bool IsPellet(ItemObject item) => item != null && (item == _pellet || item == _hellPellet);
        internal static bool IsPellet(WeaponComponentData use) => use != null && (use == _pellet?.PrimaryWeapon || use == _hellPellet?.PrimaryWeapon);
        private static int _shotSound = -2;

        private readonly Dictionary<Agent, Hull> _hulls = new Dictionary<Agent, Hull>();
        private bool _failed;

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (_failed || agent == null || !agent.IsMount) return;
            try
            {
                var item = agent.SpawnEquipment[EquipmentIndex.Horse].Item;
                if (!IsMachineItem(item)) return;
                bool tongue = item.StringId == DaemonsTongueItem || item.StringId == HellboundTongueItem;
                var meta = MetaMesh.GetCopy(tongue ? TongueHullMesh : HullMesh, false, true);
                if (meta == null) return;   // Published has said so in the log
                var e = GameEntity.CreateEmpty(Mission.Scene, false, false, false);
                e.AddMultiMesh(meta, true);
                var dir = Facing(agent);
                var h = new Hull { Entity = e, Heading = dir.Normalized(), Z = agent.Position.z, Tongue = tongue, Hellbound = IsHellboundItem(item), Loaded = tongue ? TongueBursts : Rounds };
                _hulls[agent] = h;
                Place(agent, h, 0f);
                if (tongue) AddTongueGuns(h);
                if (h.Hellbound) LightDaemon(h);
                ModLog.Info("iron daemon: drawing " + item.StringId);
            }
            catch (Exception ex)
            {
                _failed = true;
                ModLog.Error("iron daemon: " + ex.Message);
            }
        }

        public override void OnMissionTick(float dt)
        {
            _tickDt = dt;
            if (_climber != null)
            {
                TraceClimb();
                if (!_climber.IsActive() || _climber.MountAgent != null || Mission.CurrentTime > _climbUntil)
                {
                    ModLog.Info("iron daemon: remount " + (_climber.MountAgent != null ? "done" : "timed out") + ", the hull's body back on");
                    Solid(_climbHorse, true);
                    _climber = null; _climbHorse = null;
                }
            }
            ExpireFlames();
            KeepRiding();
            if (_hulls.Count == 0) { DropCamera(); DropCrosshair(); return; }
            List<Agent> gone = null;
            foreach (var kv in _hulls)
            {
                var mount = kv.Key; var h = kv.Value;
                try
                {
                    if (!mount.IsActive()) { (gone ??= new List<Agent>()).Add(mount); continue; }
                    // the horse body and whoever rides it stay hidden; whoever got off is shown again
                    mount.AgentVisuals?.SetVisible(false);
                    var rider = mount.RiderAgent;
                    if (h.Rider != null && h.Rider != rider && h.Rider.IsActive()) { h.Rider.AgentVisuals?.SetVisible(true); SetDown(h, h.Rider); }
                    h.Rider = rider;
                    if (rider != null) h.Last = rider;
                    rider?.AgentVisuals?.SetVisible(false);

                    var want = Facing(mount);
                    if (want.LengthSquared > 1e-4f)
                    {
                        want = want.Normalized();
                        float k = Math.Min(1f, TurnRate * dt);
                        var nh = new Vec2(h.Heading.x + (want.x - h.Heading.x) * k, h.Heading.y + (want.y - h.Heading.y) * k);
                        if (nh.LengthSquared > 1e-4f) h.Heading = nh.Normalized();
                    }
                    h.Z += (mount.Position.z - h.Z) * Math.Min(1f, LiftRate * dt);
                    Place(mount, h, dt);
                    if (!h.Fitted)
                    {
                        Fit(h);
                        ModLog.Info("iron daemon: hidden mount scale " + mount.AgentScale.ToString("0.00") + ", the driver's eyes "
                                    + (rider == null ? "none" : (rider.GetEyeGlobalPosition().z - mount.Position.z).ToString("0.00")) + " m up");
                    }
                    var pos = h.Entity.GetGlobalFrame().origin;
                    if (h.HasLastPos && h.Wheels.Count > 0)
                        TurnWheels(h, (pos.x - h.LastPos.x) * h.Heading.x + (pos.y - h.LastPos.y) * h.Heading.y);
                    h.LastPos = pos; h.HasLastPos = true;
                    Wear(mount, h, rider);
                    FillDriver(mount, h, rider);
                    KeepCrew(mount, h, rider);
                    KeepDriver(h, rider);
                    DriveMachine(h, rider);
                    // a load begun and left standing for as long as a reload takes is made full as well
                    if (Mission.CurrentTime >= h.Ready && (h.Reloading || h.Loaded < FullLoad(h) && Mission.CurrentTime - h.LastShot >= Reload(h) + (h.Tongue ? BurstSeconds : 0f)))
                    {
                        h.Reloading = false;
                        h.Loaded = FullLoad(h);
                        if (rider != null && rider.IsMainAgent) ModLog.Info("iron daemon: reloaded");
                    }
                    if (rider != null && rider.IsActive())
                    {
                        bool ability = rider.IsMainAgent && InAbilityMode();
                        // the click that picks a spell on TOR's Q wheel must not fire the guns too (Anders 2026-12-19):
                        // no fire while the wheel or ability mode is up, nor for NoFireAfterMenu after; nor for the click that gives an order
                        if (rider.IsMainAgent && (ability || MenuOpen() || Mission.IsOrderMenuOpen || ScreenManager.GetMouseVisibility())) _noFireUntil = Mission.CurrentTime + NoFireAfterMenu;
                        bool held = rider.IsMainAgent && Mission.CurrentTime < _noFireUntil;
                        if (rider.IsMainAgent && !ability) { KeepSheathed(rider); SteerAim(h); }
                        if (!ability && !held && !h.Reloading && Mission.CurrentTime >= h.Ready && WantsToFire(rider, h))
                        {
                            h.LastShot = Mission.CurrentTime;
                            if (!rider.IsMainAgent) _aiShots++;
                            if (h.Tongue) Ignite(rider, h); else Fire(rider, h);
                        }
                    }
                    if (h.Burst != null) Burn(rider, h);
                    WatchSwings(mount, h);
                }
                catch (Exception ex)
                {
                    if (h.Faults++ == 0) ModLog.Error("iron daemon: tick: " + ex.Message);
                    if (h.Faults > 100) (gone ??= new List<Agent>()).Add(mount); // no passing fault: let it go
                }
            }
            if (gone != null) foreach (var a in gone) Drop(a);
            DealSwings();
            // TOR hides its ability HUD and Q wheel while a custom camera is on (AbilityHUDMissionView): ours steps
            // aside while its ability mode is on (Anders 2026-12-19: "the Q ability wheel doesn't work")
            if (InAbilityMode()) { DropCrosshair(); DropCamera(); return; }
            // not on the battle's first frames (Anders 2026-12-19: "WASD controls are broken, F dismount doesn't work",
            // then "WASD control now work after casting spell", which takes both away and back): made on the first
            // frame, the crosshair layer left the keyboard dead for the whole battle (rgl_log_19848)
            WatchControls();
            // rgl_log_32008: battles open in Mission.Mode Deployment, which disables the player's controller; the game
            // enables it again in MissionScreen.UpdateCamera, but only with no custom camera set, and ours was. So ours
            // waits until deployment is over, and WatchControls frees a controller left disabled
            if (Mission.CurrentTime < ViewDelay || Mission.Mode == MissionMode.Deployment) return;
            KeepFocus();
            if (!_ringFailed) KeepAim();
            if (!_cameraFailed) KeepCamera(dt);
            if (Mission.CurrentTime >= _nextScan)
            {
                _nextScan = Mission.CurrentTime + ScanEvery;
                foreach (var kv in _hulls) CallCrew(kv.Key, kv.Value);
            }
        }

        /// <summary>TOR's ability mode (Q wheel, targeting, casting) is on for the player.</summary>
        private bool InAbilityMode()
        {
            if (_abilityFailed) return false;
            try
            {
                _abilityLogic ??= Mission.GetMissionBehavior<TOR_Core.AbilitySystem.AbilityManagerMissionLogic>();
                return _abilityLogic != null && _abilityLogic.CurrentState != TOR_Core.AbilitySystem.AbilityModeState.Off;
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: ability mode: " + ex.Message);
                _abilityFailed = true;
                return false;
            }
        }

        private TOR_Core.AbilitySystem.AbilityManagerMissionLogic _abilityLogic;
        private bool _abilityFailed;
        private const float NoFireAfterMenu = 0.5f;   // s
        private float _noFireUntil;

        /// <summary>A radial menu (TOR's Q wheel) is open on the mission screen, or the player controller is off for
        /// one.</summary>
        private bool MenuOpen()
        {
            try
            {
                if (!(ScreenManager.TopScreen is MissionScreen screen)) return false;
                if (_radialField?.GetValue(screen) is System.Collections.IList radial && radial.Count > 0) return true;
                _controller ??= Mission.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.MissionMainAgentController>();
                return _controller != null && _controller.IsDisabled && Mission.Mode != MissionMode.Deployment;
            }
            catch { return false; }
        }

        /// <summary>F (the action key) dismounts from the Iron Daemon wherever the player looks: on a horse the game
        /// dismounts only when the player looks down at it, which the cannon camera cannot (Anders 2026-12-19). Asked
        /// through IPlayerInputEffector: the player controller resets the agent's event flags in its ControlTick
        /// (OnPreMissionTick) every frame and adds what each effector returns, so a flag set in OnMissionTick was
        /// mostly wiped before the game read it (one dismount in three presses, then none in eight: rgl_log_30560).
        /// On foot, F next to a free machine mounts it (Anders, same day: "cant remount the iron daemon"): the hidden
        /// horse cannot be looked at to get the game's own mount prompt.</summary>
        public Agent.EventControlFlag OnCollectPlayerEventControlFlags()
        {
            if (_dismountFailed) return 0;
            try
            {
                var me = Mission?.MainAgent;
                if (me == null || !me.IsActive() || _hulls.Count == 0 || InAbilityMode()) return 0;
                var input = Mission.InputManager;
                if (input == null || !input.IsGameKeyPressed(CombatHotKeyCategory.Action)) return 0;
                var mount = me.MountAgent;
                if (mount != null)
                {
                    if (!_hulls.ContainsKey(mount)) return 0;
                    ModLog.Info("iron daemon: action key: dismount asked");
                    return Agent.EventControlFlag.Dismount;
                }
                var best = FreeHullNear(me, out float bestD);
                if (best == null || Mission.CurrentTime < _mountAskedAt + 2f) return 0;   // not again mid-climb
                _mountAskedAt = Mission.CurrentTime;
                // The game mounts only within reach of the horse (CanReachAgent, about 1.5 m), and the hidden horse is
                // inside the hull, where the player cannot stand: twenty presses at 1.7 to 3.4 m from the hull did
                // nothing (Anders 2026-12-19, rgl_log_20968). Put him at the horse's left side first, with his physics
                // off while he climbs: the horse's capsule, which fills the hull, pushed him straight back out to 1.7 m
                // (eight presses, rgl_log_24824). The capsule is the Monster's (radius 1.3, the hull's width). With the
                // player's physics off he stayed at the side but hung in the air and still did not mount (Anders
                // 2026-12-19: "stuck floating in air", rgl_log_31380). Now the horse's body is off while he climbs and
                // his own stays on, as the game's mount animation expects; on again once mounted or after ClimbTime.
                float toHorse = (me.Position.AsVec2 - best.Position.AsVec2).Length;
                var side = best.Frame.rotation.s; side.z = 0f; side.Normalize();
                var at = best.Position - side * MountSide;
                at.z = Mission.Scene.GetGroundHeightAtPosition(at);
                Solid(best, false);
                if (_climber != null && _climber != me) Float(_climber, false);
                _climber = me; _climbHorse = best; _climbUntil = Mission.CurrentTime + ClimbTime; _climbTrace = "";
                Float(me, false);
                me.TeleportToPosition(at);
                LetRide(me);
                me.Mount(best);
                ModLog.Info("iron daemon: action key: mount asked, " + bestD.ToString("0.0") + " m from the hull, "
                    + toHorse.ToString("0.0") + " m from the hidden horse, moved to its side; taken: "
                    + ((me.EventControlFlags & Agent.EventControlFlag.Mount) != 0) + ", skill ok " + me.CheckSkillForMounting(best)
                    + ", own action " + me.GetCurrentActionType(0) + ", horse action " + best.GetCurrentActionType(0));
                return Agent.EventControlFlag.Mount;
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: mount or dismount: " + ex.Message);
                _dismountFailed = true;
                return 0;
            }
        }

        private const float RemountReach = 2.5f;  // m beyond the hull's half length
        private float _mountAskedAt = -10f;

        /// <summary>The hidden horse of the nearest free, whole Iron Daemon within reach of an agent on foot, or
        /// null. Also asked by IronDaemonMountFocus, which makes that horse the game's focused object.</summary>
        internal Agent FreeHullNear(Agent me, out float distance)
        {
            Agent best = null; distance = float.MaxValue;
            if (me == null || !me.IsActive() || me.MountAgent != null) return null;
            foreach (var kv in _hulls)
            {
                var m = kv.Key; var h = kv.Value;
                if (!m.IsActive() || m.RiderAgent != null || h.Wrecked || h.Entity == null) continue;
                float d = (me.Position.AsVec2 - h.Entity.GetGlobalFrame().origin.AsVec2).Length;
                if (d <= h.HalfLength + RemountReach && d < distance) { best = m; distance = d; }
            }
            return best;
        }
        private const float ClimbTime = 3f;      // s the player's physics stay off while he mounts
        private Agent _climber, _climbHorse;
        private string _climbTrace = "";

        /// <summary>The climber's action and distance each time they change, to see where the game's mount stops.</summary>
        private void TraceClimb()
        {
            try
            {
                if (!_climber.IsActive()) return;
                string now = _climber.GetCurrentActionType(0) + " / " + _climber.GetCurrentActionType(1) + ", mount " + (_climber.MountAgent != null)
                    + (_climbHorse != null ? ", " + (_climber.Position.AsVec2 - _climbHorse.Position.AsVec2).Length.ToString("0.0") + " m" : "");
                if (now == _climbTrace) return;
                _climbTrace = now;
                ModLog.Info("iron daemon: climbing: " + now);
            }
            catch { }
        }

        /// <summary>The hidden horse's body on or off: off while the player climbs on, so its capsule, which fills the
        /// hull, does not push him away from its side.</summary>
        private static void Solid(Agent horse, bool on)
        {
            try { if (horse != null && horse.IsActive()) horse.SetIsPhysicsForceClosed(!on); }
            catch (Exception ex) { ModLog.Error("iron daemon: horse body: " + ex.Message); }
        }
        private float _climbUntil;
        private const float MountSide = 0.6f;     // m to the hidden horse's left where the player is put to mount

        /// <summary>Whoever got off is set on the ground beside the driver's place, on the left: the hidden horse's body
        /// fills the hull and the rider was left standing in the air on it (Anders 2026-12-19: "dismount worked, but
        /// now floating above ground").</summary>
        private void SetDown(Hull h, Agent a)
        {
            try
            {
                if (a.MountAgent != null || !h.Fitted) return;
                var f = new Vec3(h.Heading.x, h.Heading.y, 0f);
                var s = Vec3.CrossProduct(f, Vec3.Up);
                var c = h.Entity.GetGlobalFrame().origin;
                var p = new Vec3(c.x, c.y, a.Position.z) + f * DriverStand.y - s * (h.HalfWidth + 1f);
                p.z = Mission.Scene.GetGroundHeightAtPosition(p);
                float drop = a.Position.z - p.z;
                a.TeleportToPosition(p);
                ModLog.Info("iron daemon: " + a.Name + " set down beside the hull, " + drop.ToString("0.0") + " m above the ground");
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: set down: " + ex.Message);
            }
        }

        private bool _dismountFailed;

        /// <summary>Gunpowder and Engineering experience for the hero whose cannons hit an enemy (Anders 2026-12-19;
        /// "iron daemon combat xp should be mainly engineering and gunpowder not riding"). The pellets are the siege
        /// engines' grapeshot, which teaches no skill: the game gave their hits to Athletics (TOR's GetSkillForWeapon)
        /// and half to Riding (mounted), which IronDaemonHitXp now stops. The amount follows the game's own combat
        /// formula in shape: 0.4 x (victim's power + 0.5) x (damage, plus his full health on a kill), times
        /// PelletXpShare, to each of the two skills.</summary>
        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            try { CrewTakesBlow(affectedAgent); }
            catch (Exception ex)
            {
                if (!_takeoverFailed) ModLog.Error("iron daemon: crew takeover: " + ex.Message);
                _takeoverFailed = true;
            }
            try
            {
                if (affectedAgent == null || affectorAgent == null || !affectedAgent.IsHuman) return;
                bool flame = _fuel != null && affectorWeapon.Item == _fuel;
                if ((!flame && !IsPellet(affectorWeapon.Item)) || !affectorAgent.IsEnemyOf(affectedAgent)) return;
                bool ours = false;
                foreach (var h in _hulls.Values) if (h.Rider == affectorAgent) { ours = true; break; }
                if (!ours) return;
                if (flame) FlameHit(affectedAgent, affectorAgent, blow);
                var hero = (affectorAgent.Character as TaleWorlds.CampaignSystem.CharacterObject)?.HeroObject;
                if (hero == null) return;
                bool fatal = affectedAgent.Health <= 0f;
                float dealt = Math.Min(blow.InflictedDamage, affectedAgent.HealthLimit) + (fatal ? affectedAgent.HealthLimit : 0f);
                float xp = 0.4f * (affectedAgent.Character.GetPower() + 0.5f) * dealt * (flame ? FlameXpShare : PelletXpShare);
                if (xp < 1f) return;
                hero.AddSkillXp(TOR_Core.CharacterDevelopment.TORSkills.GunPowder, xp);
                hero.AddSkillXp(DefaultSkills.Engineering, xp);
                if (!_xpLogged) { _xpLogged = true; ModLog.Info("iron daemon: " + hero.Name + " gains Gunpowder and Engineering from cannon hits (" + xp.ToString("0") + " each for the first)"); }
            }
            catch (Exception ex)
            {
                if (!_xpFailed) ModLog.Error("iron daemon: gunpowder xp: " + ex.Message);
                _xpFailed = true;
            }
        }

        private bool _xpLogged, _xpFailed, _takeoverFailed;

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent != null && affectedAgent.IsHuman)
            {
                DriverRemoved(affectedAgent, agentState);
                if (agentState == AgentState.Killed) MachineLost(affectedAgent, false);
                if (IsMachineTroop(affectedAgent.Character))
                {
                    // as the game's BattleAgentLogic: who leaves with his morale intact (an ordered retreat) stays in the roster, unhurt
                    if (agentState == AgentState.Unconscious) _wounded.Add(affectedAgent);
                    else if (agentState == AgentState.Killed || affectedAgent.GetMorale() < 0.01f) _offRoster.Add(affectedAgent);
                }
            }
            if (affectedAgent == null || !_hulls.TryGetValue(affectedAgent, out var h)) return;
            if (agentState == AgentState.Killed && !Mission.MissionEnded) h.Wrecked = true;
            if (h.Wrecked)
            {
                MachineLost(h.First, true);
                InformationManager.DisplayMessage(new InformationMessage((h.Tongue && h.Hellbound ? new TextObject("{=dz_hellbound_tongue_wrecked}A Hellbound Daemon's Tongue is wrecked.")
                    : h.Tongue ? new TextObject("{=dz_tongue_wrecked}A Daemon's Tongue is wrecked.")
                    : h.Hellbound ? new TextObject("{=dz_hellbound_wrecked}A Hellbound Iron Daemon is wrecked.")
                    : new TextObject("{=dz_daemon_wrecked}An Iron Daemon is wrecked.")).ToString()));
            }
            Drop(affectedAgent);
        }

        private readonly HashSet<Agent> _lost = new HashSet<Agent>();   // drivers whose machine has been counted
        private readonly HashSet<Agent> _walkedAway = new HashSet<Agent>();   // drivers of wrecks
        private readonly HashSet<Agent> _offRoster = new HashSet<Agent>();   // machine drivers the game took off their party's roster
        private readonly HashSet<Agent> _wounded = new HashSet<Agent>();   // machine drivers it counts as wounded

        /// <summary>The campaign counts a troop by its driver, so a wreck whose driver walked away would stand whole in the next battle. Its party is
        /// told here, once a machine: after the battle he is an engineer (MachineCampaign.cs).</summary>
        private void MachineLost(Agent driver, bool wrecked)
        {
            try
            {
                if (driver == null || !IsMachineTroop(driver.Character) || !_lost.Add(driver)) return;
                var party = (driver.Origin?.BattleCombatant as TaleWorlds.CampaignSystem.Party.PartyBase)?.MobileParty;
                if (party != null) MachineCampaignBehavior.Current?.Lost(party, driver.Character.StringId, wrecked);
                if (party != null && wrecked) _walkedAway.Add(driver);
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: a machine lost: " + ex.Message);
            }
        }

        protected override void OnEndMission()
        {
            // the battle may be fought on after a retreat: the driver of a wreck would then come back with a whole machine, so he sits out as wounded
            foreach (var d in _walkedAway)
            {
                if (_offRoster.Contains(d)) continue; // killed or fled in panic: the game took him off the roster
                var party = (d.Origin?.BattleCombatant as TaleWorlds.CampaignSystem.Party.PartyBase)?.MobileParty;
                if (party == null) continue;
                MachineCampaignBehavior.Current?.Scrap(party, d.Character.StringId);
                if (!_wounded.Contains(d)) MachineCampaignBehavior.HoldWreck(party, d.Character.StringId);
            }
            _walkedAway.Clear();
            _offRoster.Clear();
            _wounded.Clear();
            _swingers.Clear();
            if (_plateStrikes > 0) ModLog.Info("iron daemon: " + _plateStrikes + " swings struck a machine's plates");
            foreach (var a in new List<Agent>(_hulls.Keys)) Drop(a);
            LogTongue();
            LogDrivers();
            DropCamera();
            DropCrosshair();
            Working.Clear();
        }

        /// <summary>The hull's length and width, the chimney smoke at its stack, its armour and wheels.</summary>
        private void Fit(Hull h)
        {
            h.Fitted = true;
            try
            {
                var box = h.Entity.GetLocalBoundingBox();
                if (box.max.y - box.min.y > 1f) { h.HalfLength = (box.max.y - box.min.y) / 2f; h.HalfWidth = (box.max.x - box.min.x) / 2f; }
                // one plume is a light mist (Anders 2026-12-19, his screenshot), so ChimneyPlumes of them, stacked up the top of the
                // stack and a little apart, thicken it
                for (int i = 0; i < ChimneyPlumes; i++)
                {
                    var local = MatrixFrame.Identity;
                    float a = (float)(2 * Math.PI * i / ChimneyPlumes);
                    local.origin = (h.Tongue ? TongueStack : Stack) + new Vec3((float)Math.Cos(a) * 0.12f, (float)Math.Sin(a) * 0.12f, 0.1f * i);
                    ParticleSystem.CreateParticleSystemAttachedToEntity(ChimneySmoke, h.Entity, ref local);
                }
                ModLog.Info("iron daemon: hull " + (box.max.z - box.min.z).ToString("0.00") + " m tall, chimney smoke on (" + ChimneyPlumes + " x " + ChimneySmoke + ")");
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: smoke: " + ex.Message);
            }
            AddArmour(h);
            AddWheels(h);
        }

        /// <summary>The six wheels as their own entities on the hull, turned as it rolls (Anders 2026-12-19: "the
        /// wheels don't move").</summary>
        private void AddWheels(Hull h)
        {
            try
            {
                foreach (var w in Wheels)
                {
                    var name = WheelMesh + w.name;
                    for (int side = 0; side < 2; side++)
                    {
                        var e = GameEntity.CreateEmpty(Mission.Current.Scene, false, false, false);
                        e.AddMultiMesh(MetaMesh.GetCopy(name, false, true), true);
                        h.Entity.AddChild(e, false);
                        h.Wheels.Add(new Wheel { Entity = e, Axle = new Vec3(side == 0 ? w.axle.x : -w.axle.x, w.axle.y, w.axle.z),
                                                 Radius = w.radius, Right = side == 1 });
                    }
                }
                TurnWheels(h, 0f);
                ModLog.Info("iron daemon: " + h.Wheels.Count + " wheels on");
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: wheels: " + ex.Message);
            }
        }

        /// <summary>Each wheel rolls by the distance travelled along the hull's heading: forward, the tops turn
        /// forward. The left wheels turn about +x, the right ones are the same mesh turned half round.</summary>
        private static void TurnWheels(Hull h, float travelled)
        {
            foreach (var w in h.Wheels)
            {
                w.Angle += travelled / Math.Max(0.1f, w.Radius);
                var rot = Mat3.Identity;
                if (w.Right) rot.RotateAboutUp((float)Math.PI);
                rot.RotateAboutSide(w.Right ? w.Angle : -w.Angle);
                var frame = new MatrixFrame(rot, w.Axle);
                w.Entity.SetFrame(ref frame);
            }
        }

        private bool WantsToFire(Agent rider, Hull h)
        {
            if (rider.IsMainAgent)
            {
                var input = Mission.InputManager;
                return input != null && input.IsGameKeyPressed(CombatHotKeyCategory.Attack);
            }
            if (h.Tongue) return rider.IsAIControlled && TongueSeesTarget(rider, h);
            return rider.IsAIControlled && CannonsSeeTarget(rider, h);
        }

        /// <summary>The player's weapons stay sheathed while he drives it: the attack key is the guns'.</summary>
        private static void KeepSheathed(Agent rider)
        {
            try
            {
                if (rider.GetPrimaryWieldedItemIndex() != EquipmentIndex.None)
                    rider.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.Instant);
                if (rider.GetOffhandWieldedItemIndex() != EquipmentIndex.None)
                    rider.TryToSheathWeaponInHand(Agent.HandIndex.OffHand, Agent.WeaponWieldActionType.Instant);
            }
            catch (Exception ex)
            {
                if (!_sheathFailed) ModLog.Error("iron daemon: sheath: " + ex.Message);
                _sheathFailed = true;
            }
        }

        private static bool _sheathFailed;

        /// <summary>One round: a shrapnel burst from the next cannon along the hull's heading.</summary>
        private void Fire(Agent rider, Hull h)
        {
            var muzzle = Muzzles[(Rounds - h.Loaded) % Muzzles.Length];
            h.Loaded--;
            h.Reloading = h.Loaded <= 0;
            h.Ready = Mission.CurrentTime + (h.Reloading ? Reload(h) : ShotGap);
            try
            {
                _pellet ??= MBObjectManager.Instance.GetObject<ItemObject>(Pellet);
                _hellPellet ??= MBObjectManager.Instance.GetObject<ItemObject>(HellPellet);
                var pellet = h.Hellbound && _hellPellet != null ? _hellPellet : _pellet;
                if (pellet == null) { ModLog.Error("iron daemon: no item " + Pellet); return; }
                if (_shotSound == -2) _shotSound = SoundEvent.GetEventIdFromString(ShotSound);
                var frame = h.Entity.GetGlobalFrame();
                var forward = AimDirection(h);
                var side = Vec3.CrossProduct(forward, Vec3.Up).NormalizedCopy();
                int shot = 0;
                {
                    var at = frame.TransformToParent(muzzle) + forward * 0.3f;
                    var orient = Mat3.CreateMat3WithForward(forward);
                    Mission.AddParticleSystemBurstByName(FlashParticle, new MatrixFrame(orient, at), false);
                    for (int i = 0; i < PelletsPerMuzzle; i++)
                    {
                        var dir = forward + side * Rand(Spread) + Vec3.Up * Rand(Spread * 0.6f);
                        dir.Normalize();
                        Mission.AddCustomMissile(rider, new MissionWeapon(pellet, null, null), at, dir,
                            Mat3.CreateMat3WithForward(dir), PelletSpeed, PelletSpeed, false, null, -1);
                        shot++;
                    }
                }
                if (_shotSound >= 0) Mission.MakeSound(_shotSound, frame.origin, false, false, -1, -1);
                ModLog.Info("iron daemon: " + (rider.IsMainAgent ? "player" : "AI") + " fired the "
                            + (muzzle.x < 0 ? "left" : "right") + " cannon, " + shot + " pellets"
                            + (h.Reloading ? "; reloading " + Reload(h).ToString("0.0") + " s" + (h.Aboard[LoaderSeat] ? "" : ", no loader")
                                           : "; one round left"));
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: fire: " + ex.Message);
            }
        }

        private static readonly Random Rng = new Random();
        private static float Rand(float half) => (float)(Rng.NextDouble() * 2 - 1) * half;

        private static int AboardCount(Hull h)
        {
            int n = 0;
            for (int i = 0; i < Seats; i++) if (h.Aboard[i]) n++;
            return n;
        }

        private static int FullLoad(Hull h) => h.Tongue ? TongueBursts : Rounds;

        private static float Reload(Hull h) => (h.Tongue ? TongueReload : ReloadSeconds) * (h.Aboard[LoaderSeat] ? 1f : UnmannedReload) / h.Condition;

        /// <summary>Where a crewman walks to and boards: on the ground behind the back, left (0) and right (1).</summary>
        private static Vec3 Seat(Hull h, int i)
        {
            var f = new Vec3(h.Heading.x, h.Heading.y, 0f);
            var s = Vec3.CrossProduct(f, Vec3.Up);
            var c = h.Entity.GetGlobalFrame().origin;
            var p = new Vec3(c.x, c.y, h.Z) - f * (h.HalfLength + 0.45f) + s * ((i == 0 ? -0.55f : 0.55f) * h.HalfWidth);
            try { p.z = Mission.Current.Scene.GetGroundHeightAtPosition(p); } catch { } // the ground there, not under the mount
            return p;
        }

        /// <summary>Engineers of the driver's side near it, not manning anything, are called to the free places.</summary>
        private void CallCrew(Agent mount, Hull h)
        {
            try
            {
                var driver = mount.RiderAgent;
                bool driven = driver != null && driver.IsActive();
                var side = driven ? driver.Team : h.Vacant && h.Climber == null ? h.Side : null;
                if (side == null || h.Entity == null) return;
                // no driver: one man first, and he takes the controls once aboard
                if (!driven && (h.Crew[LoaderSeat] != null || h.Crew[StokerSeat] != null)) return;
                for (int i = 0; i < Seats; i++)
                {
                    if (h.Crew[i] != null || h.Own[i]) continue;
                    Agent best = null; float bestD = CallRange;
                    var at = Seat(h, i);
                    foreach (var a in Mission.GetNearbyAgents(at.AsVec2, CallRange, new MBList<Agent>()))
                    {
                        if (!a.IsActive() || !a.IsHuman || a.IsMainAgent || a.HasMount || a.Team != side) continue;
                        if (a.IsUsingGameObject || a.Character?.StringId == null || !a.Character.StringId.StartsWith(CrewPrefix, StringComparison.Ordinal)) continue;
                        if (Crewing(a)) continue;
                        float d = a.Position.AsVec2.Distance(at.AsVec2);
                        if (d < bestD) { bestD = d; best = a; }
                    }
                    if (best == null) continue;
                    h.Crew[i] = best; h.Aboard[i] = false; h.Called[i] = Mission.CurrentTime;
                    ModLog.Info("iron daemon: " + best.Name + " called to the " + (driven ? StandNames[i] : "driver's place") + ", " + bestD.ToString("0") + " m away");
                    if (!driven) return;
                }
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: call crew: " + ex.Message);
            }
        }

        private bool Crewing(Agent a)
        {
            foreach (var h in _hulls.Values)
            {
                if (h.Climber == a) return true;
                for (int i = 0; i < Seats; i++) if (h.Crew[i] == a) return true;
            }
            return false;
        }

        /// <summary>Each tick: called crew walk to their place and board there; crew aboard are put on it; the speed
        /// follows how many are aboard.</summary>
        private void KeepCrew(Agent mount, Hull h, Agent driver)
        {
            if (!h.Fitted) return;
            KeepOwnCrew(h, driver);
            for (int i = 0; i < Seats; i++)
            {
                var a = h.Crew[i];
                if (a == null) continue;
                try
                {
                    if (!a.IsActive() || a.HasMount || a.IsUsingGameObject) { Release(h, i); continue; }
                    var at = Seat(h, i);
                    if (!h.Aboard[i])
                    {
                        if (a.Position.AsVec2.Distance(at.AsVec2) <= BoardReach)
                        {
                            h.Aboard[i] = true;
                            // aboard he only rides: no walk back to the seat (2026-12-19: they stood beside the hull)
                            a.DisableScriptedMovement();
                            a.SetIsAIPaused(true);
                            Still(a);
                            Float(a, true);
                            ModLog.Info("iron daemon: " + a.Name + " aboard on the " + StandNames[i] + " (" + AboardCount(h) + " crew)");
                        }
                        else if (Mission.CurrentTime - h.Called[i] > CallGiveUp) { Release(h, i); continue; }
                    }
                    if (!h.Aboard[i])
                    {
                        var wp = new WorldPosition(Mission.Scene, at);
                        a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.None);
                    }
                    else
                    {
                        var stand = h.Entity.GetGlobalFrame().TransformToParent(Stands[i]);
                        var below = stand;
                        try { below.z = Mission.Scene.GetGroundHeightAtPosition(stand); } catch { }
                        a.TeleportToPosition(below);
                        a.LookDirection = new Vec3(h.Heading.x, h.Heading.y, 0f);
                        Still(a);
                        a.AgentVisuals?.SetVisible(false);
                        if (h.Figures[i] == null && !_figureFailed)
                        {
                            h.Figures[i] = MakeFigure(a, FigureFrame(stand, h, SeatTurns[i]), SeatActions[i], SeatProps[i]);
                            if (h.Figures[i] != null) ModLog.Info("iron daemon: " + a.Name + " shown on the " + StandNames[i] + " as a figure");
                        }
                        MoveFigure(h.Figures[i], FigureFrame(stand, h, SeatTurns[i]));
                    }
                }
                catch (Exception ex)
                {
                    ModLog.Error("iron daemon: crew: " + ex.Message);
                    Release(h, i);
                }
            }
            SetSpeed(mount, h);
        }

        /// <summary>The visible driver: a figure with the rider's face, body and armour (no weapons) at the driver's
        /// place, made when a rider takes the machine, moved with it every tick, removed when he leaves it.</summary>
        private void KeepDriver(Hull h, Agent rider)
        {
            if (!h.Fitted) return;
            if (h.StandIn != null && (h.StandInFor != rider || rider == null || !rider.IsActive())) RemoveStandIn(h);
            if (rider == null || !rider.IsActive() || _figureFailed) return;
            var frame = FigureFrame(h.Entity.GetGlobalFrame().TransformToParent(DriverStand), h);
            if (h.StandIn == null)
            {
                h.StandIn = MakeFigure(rider, frame, DriverAction, null);
                h.StandInFor = rider;
                if (h.StandIn == null) return;
                ModLog.Info("iron daemon: " + rider.Name + " drives, shown at the driver's place as a figure");
            }
            MoveFigure(h.StandIn, frame);
        }

        /// <summary>
        /// Who is seen aboard (the driver and the crew) are figures, agent visuals with no agent: an agent stands only
        /// where the scene's navigation mesh is, and the hull has none, so crew and the old stand-in driver put on the
        /// deck every tick sank to the ground through it (Anders 2026-12-19: "falling through the floor", his
        /// screenshot: heads at deck height). The crew's agents stay, hidden, on the ground below their places.
        /// </summary>
        private static AgentVisuals MakeFigure(Agent a, MatrixFrame frame, string work, string prop)
        {
            try
            {
                var eq = new Equipment(a.SpawnEquipment);
                for (var i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) eq[i] = EquipmentElement.Invalid;
                eq[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                eq[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                // the seat's work if the set has it (a duration above nought), else the standing idle
                // the race's hideout bandit set: it has the warrior's siege engine actions and the townsfolk's work
                // (as_human_hideout_bandit), where the agent's own warrior set has no town work
                var set = MBGlobals.GetActionSetWithSuffix(a.Monster, a.IsFemale, FigureSetSuffix);
                if (!set.IsValid) set = a.ActionSet;
                var idle = ActionIndexCache.Create(work);
                if (MBActionSet.GetActionAnimationDuration(set, ref idle) <= 0f)
                {
                    ModLog.Info("iron daemon: " + work + " not in " + a.Name + "'s action set, standing instead");
                    idle = ActionIndexCache.Create(FigureAction);
                }
                var data = new AgentVisualsData()
                    .Equipment(eq)
                    .BodyProperties(a.BodyPropertiesValue)
                    .Race(a.Character.Race)
                    .Monster(a.Monster)
                    .ActionSet(set)
                    .SkeletonType(a.IsFemale ? SkeletonType.Female : SkeletonType.Male)
                    .ClothColor1(a.ClothingColor1)
                    .ClothColor2(a.ClothingColor2)
                    .Frame(frame)
                    .Scene(Mission.Current.Scene)
                    .ActionCode(ref idle)
                    .UseMorphAnims(true)
                    .PrepareImmediately(true);
                if (a.Origin?.Banner != null) data = data.Banner(a.Origin.Banner);
                var v = AgentVisuals.Create(data, "dz_iron_daemon_figure", false, false, false);
                v.SetAction(ref idle, 0f, true);
                // as the game's CharacterSpawner: the skeleton is set to the action and its animation ticked by hand;
                // without it they lay flat in bind pose (Anders 2026-12-19: "skeletons are broken", his screenshot)
                var sk = v.GetVisuals().GetSkeleton();
                sk.SetAgentActionChannel(0, ref idle, 0f, -0.2f, true, 0f);
                sk.TickAnimationsAndForceUpdate(0.01f, frame, true);
                if (prop != null) v.AddPrefabToAgentVisualBoneByBoneType(prop, HumanBone.ItemR);
                Working[v] = idle;
                return v;
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: figure: " + ex.Message);
                _figureFailed = true;
                return null;
            }
        }

        // Anders 2026-12-19: "is there an idle working animation that would better match being at controls?". The
        // base game's siege engine animations: the driver at the ballista's grips, the loader cranking as at a
        // ballista reload (the stoker first heaved as at a trebuchet's winch).
        // Anders, same day: "check the animations that the dawi zharr trainer notables use as well". The Daemonsmith
        // trainer stands on the hall's sp_npc_idle point, act_stand_1, a plain stand. The town spawn points
        // (SandBox sp_editor_spawnpoints.xml) have the work: a villager shovelling with the game's shovel prop
        // (sp_npc_villager_shoveling) is the stoker; the siege engine actions stay for the controls and the guns
        private const string DriverAction = "act_usage_ballista_idle_attacker";
        private static readonly string[] SeatActions = { "act_usage_ballista_reload_attacker", "act_npc_villager_shoveling" };  // LoaderSeat, StokerSeat
        private static readonly string[] SeatProps = { null, "shovel" };
        // the stoker faces the hull's right side, a quarter turn right (Anders 2026-12-19: "the coal box loader should
        // be rotated 90 degrees to the right so he's facing to the right of the iron daemon")
        private static readonly float[] SeatTurns = { 0f, -(float)Math.PI / 2f };  // Native/Prefabs/props_agent_carry_items.xml
        private const string FigureSetSuffix = "_hideout_bandit";
        private static readonly Dictionary<AgentVisuals, ActionIndexCache> Working = new Dictionary<AgentVisuals, ActionIndexCache>();
        private const string FigureAction = "act_walk_idle_unarmed";  // the unarmed standing idle; as_dawi_zharr_warrior (as_human_warrior's) has no act_stand_1 (rgl_log_8356)
        private static bool _figureFailed;

        /// <summary>Standing at a place on the hull, facing along it, turned by turn (radians, left positive).</summary>
        private static MatrixFrame FigureFrame(Vec3 at, Hull h, float turn = 0f)
        {
            var rot = Mat3.Identity;
            var d = turn == 0f ? h.Heading : Turn(h.Heading, turn);
            rot.f = new Vec3(d.x, d.y, 0f);
            rot.u = Vec3.Up;
            rot.s = Vec3.CrossProduct(rot.f, rot.u);
            return new MatrixFrame(rot, at);
        }

        private static void MoveFigure(AgentVisuals v, MatrixFrame frame)
        {
            if (v == null) return;
            try
            {
                var visuals = v.GetVisuals();
                visuals.SetFrame(ref frame);
                // the work actions do not all loop: started again at their end
                if (Working.TryGetValue(v, out var work) && v.GetAnimationParameterAtChannel(0) >= 0.98f)
                    visuals.GetSkeleton().SetAgentActionChannel(0, ref work, 0f, 0.2f, false, 0f);
                visuals.GetSkeleton().TickAnimationsAndForceUpdate(Math.Max(0.001f, _tickDt), frame, true);
            }
            catch (Exception ex)
            {
                if (!_figureMoveFailed) ModLog.Error("iron daemon: figure move: " + ex.Message);
                _figureMoveFailed = true;
            }
        }

        private static bool _figureMoveFailed;
        private static float _tickDt = 0.016f;  // this tick's dt, for the figures' animation

        private static void DropFigure(ref AgentVisuals v)
        {
            var f = v;
            v = null;
            if (f == null) return;
            Working.Remove(f);
            try { f.SetVisible(false); f.Reset(); }
            catch (Exception ex) { ModLog.Error("iron daemon: figure removal: " + ex.Message); }
        }

        private void RemoveStandIn(Hull h)
        {
            DropFigure(ref h.StandIn);
            h.StandInFor = null;
        }

        /// <summary>Gravity and physics off while aboard, so a crewman put on the hull does not drop between ticks, and
        /// the hidden mount's capsule, which fills the hull, does not push him off it (2026-12-19: crew and stand-in
        /// stood beside the hull); both on again when he leaves.</summary>
        private static void Float(Agent a, bool on)
        {
            try
            {
                if (a == null || !a.IsActive()) return;
                a.SetExcludedFromGravity(on, false);
                a.SetIsPhysicsForceClosed(on);
                if (!_floatLogged && on) { ModLog.Info("iron daemon: gravity and physics off for " + a.Name + " aboard"); _floatLogged = true; }
            }
            catch (Exception ex)
            {
                if (!_floatFailed) ModLog.Error("iron daemon: gravity: " + ex.Message);
                _floatFailed = true;
            }
        }

        private static bool _floatLogged, _floatFailed;

        /// <summary>No movement input: paused AI keeps its last walk, so crew aboard walked in place (Anders
        /// 2026-12-19: "they are staying put, but trying to walk").</summary>
        private static void Still(Agent a)
        {
            a.MovementInputVector = Vec2.Zero;
            a.MovementFlags = 0;
        }

        /// <summary>The player's view while driving: fixed over the driver's right shoulder, looking along the hull
        /// (Anders 2026-12-19: "it should be a fixed over shoulder camera view"; the mount's own camera sat high above
        /// the hidden horse). The mission screen's custom camera, as the game's siege weapon view uses; given back
        /// when he gets off.</summary>
        private void KeepCamera(float dt)
        {
            try
            {
                Hull hull = null;
                foreach (var h in _hulls.Values) if (h.Rider != null && h.Rider.IsMainAgent && h.Rider.IsActive() && h.Fitted) hull = h;
                var screen = ScreenManager.TopScreen as MissionScreen;
                if (hull == null || screen == null || screen.Mission != Mission) { DropCamera(); return; }
                if (_camera == null)
                {
                    _camera = Camera.CreateCamera();
                    _fov = CameraFov;
                    ModLog.Info("iron daemon: over-the-shoulder camera on");
                }
                // holding right mouse (the Defend key; the driver's hands are empty) zooms in (Anders 2026-12-19:
                // "while mounted on the iron daemon holding right click should zoom in")
                bool zoom = !screen.MouseVisible && Mission.InputManager != null
                            && Mission.InputManager.IsGameKeyDown(CombatHotKeyCategory.Defend);
                _fov += ((zoom ? CameraZoomFov : CameraFov) - _fov) * Math.Min(1f, ZoomRate * dt);
                _camera.SetFovVertical(_fov, Screen.AspectRatio, 0.1f, 1500f);
                var frame = hull.Entity.GetGlobalFrame();
                var aimed = Turn(hull.Heading, hull.AimYaw);
                var f = new Vec3(aimed.x, aimed.y, 0f);
                var s = Vec3.CrossProduct(f, Vec3.Up);
                var head = frame.TransformToParent(DriverStand) + Vec3.Up * 1.3f;
                var eye = head - f * CameraBack + s * CameraSide + Vec3.Up * CameraUp;
                // the middle of the screen on where the burst lands, so the crosshair there is true
                var target = _hasAimPoint ? _aimPoint : head + f * CameraAhead;
                var want = (target - eye).NormalizedCopy();
                _cameraDir = _cameraDir.LengthSquared < 0.5f ? want
                    : (_cameraDir + (want - _cameraDir) * Math.Min(1f, CameraTurnRate * dt)).NormalizedCopy();
                // a camera looks along minus its u, with f as the screen's up (as the game's own cameras: identity
                // turned a quarter about s); LookAt pointed it at the sky (2026-12-19)
                var d = _cameraDir;
                var rot = Mat3.Identity;
                rot.s = Vec3.CrossProduct(d, Vec3.Up).NormalizedCopy();
                rot.u = -d;
                rot.f = Vec3.CrossProduct(rot.u, rot.s).NormalizedCopy();
                _camera.Frame = new MatrixFrame(rot, eye);
                screen.CustomCamera = _camera;
            }
            catch (Exception ex)
            {
                if (!_cameraFailed) ModLog.Error("iron daemon: camera: " + ex.Message);
                _cameraFailed = true;
                DropCamera();
            }
        }

        /// <summary>
        /// Shots stop at the hull (Anders 2026-12-19: "the iron daemon should act to block shots"): capsules over its
        /// chassis and wheels, ram, boiler, controls, guns and chimney, measured on the model, as a body only
        /// missiles hit (BodyFlags.MissileOnly: agents, the crew and the hidden mount pass through, so nothing
        /// snags), of metal, which missiles do not stick in. Kept clear of the crew's places and the muzzles' path.
        /// </summary>
        private static void AddArmour(Hull h)
        {
            try
            {
                const BodyFlags flags = BodyFlags.MissileOnly | BodyFlags.Moveable | BodyFlags.DontCollideWithCamera;
                var guns = h.Tongue ? TongueArmour : CannonArmour;
                foreach (var c in Armour) h.Entity.AddCapsuleAsBody(Local(c.a), Local(c.b), c.r, flags, "metal");
                foreach (var c in guns) h.Entity.AddCapsuleAsBody(Local(c.a), Local(c.b), c.r, flags, "metal");
                h.Entity.CreateAndAddScriptComponent(nameof(IronDaemonArmourHit), true);
                ModLog.Info("iron daemon: armour on, " + (Armour.Length + guns.Length) + " capsules that stop missiles");
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: armour: " + ex.Message);
            }
        }

        // the model's drawing (its blend) stands half a metre further forward than the hull's entity
        private static Vec3 Local(Vec3 blend) => new Vec3(blend.x, blend.y - 0.5f, blend.z);

        // (end, end, radius) in the drawing's coordinates, measured on the model 2026-12-24: what both machines share
        private static readonly (Vec3 a, Vec3 b, float r)[] Armour =
        {
            (new Vec3(-1.15f, -2.9f, 0.6f), new Vec3(-1.15f, 2.05f, 0.6f), 0.55f),  // chassis and wheels, left
            (new Vec3(0f, -2.9f, 0.6f), new Vec3(0f, 2.05f, 0.6f), 0.55f),          // chassis, middle
            (new Vec3(1.15f, -2.9f, 0.6f), new Vec3(1.15f, 2.05f, 0.6f), 0.55f),    // chassis and wheels, right
            (new Vec3(-0.49f, 2.5f, 0.55f), new Vec3(-0.50f, 2.9f, 0.46f), 0.36f),  // ram: two blades, open between
            (new Vec3(-0.51f, 3.1f, 0.40f), new Vec3(-0.54f, 4.25f, 0.36f), 0.18f),
            (new Vec3(0.49f, 2.5f, 0.55f), new Vec3(0.50f, 2.9f, 0.46f), 0.36f),  // ram: two blades, open between
            (new Vec3(0.51f, 3.1f, 0.40f), new Vec3(0.54f, 4.25f, 0.36f), 0.18f),
            (new Vec3(0f, 0.62f, 1.62f), new Vec3(0f, 1.74f, 1.62f), 0.8f),         // boiler
            (new Vec3(-0.3f, 0.2f, 1.85f), new Vec3(0.3f, 0.2f, 1.85f), 0.75f),     // backhead
            (new Vec3(-0.33f, -0.40f, 1.62f), new Vec3(0.33f, -0.40f, 1.62f), 0.42f), // control chest
            (new Vec3(-1.18f, -0.75f, 1.5f), new Vec3(-1.18f, 0.35f, 1.5f), 0.3f),  // fenders
            (new Vec3(1.18f, -0.75f, 1.5f), new Vec3(1.18f, 0.35f, 1.5f), 0.3f),
            (new Vec3(-1.15f, 1.4f, 1.4f), new Vec3(-1.15f, 1.96f, 1.4f), 0.28f),    // front wheels, over the chassis
            (new Vec3(1.15f, 1.4f, 1.4f), new Vec3(1.15f, 1.96f, 1.4f), 0.28f),
            (new Vec3(-0.56f, -2.74f, 1.28f), new Vec3(0.56f, -2.74f, 1.28f), 0.4f), // tender, under the stoker's feet
            (new Vec3(-0.56f, -2.2f, 1.28f), new Vec3(0.56f, -2.2f, 1.28f), 0.4f),
        };

        private static readonly (Vec3 a, Vec3 b, float r)[] CannonArmour =
        {
            (new Vec3(-0.40f, 0.6f, 2.34f), new Vec3(-0.40f, 2.05f, 2.34f), 0.28f),  // the cannons, short of the muzzles
            (new Vec3(0.40f, 0.6f, 2.34f), new Vec3(0.40f, 2.05f, 2.34f), 0.28f),
            (new Vec3(-0.42f, 1.05f, 2.85f), new Vec3(-0.42f, 1.05f, 3.05f), 0.3f),  // the hoppers on them
            (new Vec3(0.42f, 1.05f, 2.85f), new Vec3(0.42f, 1.05f, 3.05f), 0.3f),
            (new Vec3(-0.84f, 0.615f, 2.4f), new Vec3(-0.84f, 0.615f, 4.2f), 0.35f), // chimney
        };

        // the Daemon's Tongue: no hoppers, but the guns' pressure bottles, further back
        private static readonly (Vec3 a, Vec3 b, float r)[] TongueArmour =
        {
            (new Vec3(-0.40f, 0.6f, 2.34f), new Vec3(-0.40f, 2.05f, 2.34f), 0.28f),  // the flame guns, short of the mouths
            (new Vec3(0.40f, 0.6f, 2.34f), new Vec3(0.40f, 2.05f, 2.34f), 0.28f),
            (new Vec3(-0.42f, 0.37f, 2.76f), new Vec3(-0.42f, 0.37f, 3.20f), 0.25f), // the bottles
            (new Vec3(0.42f, 0.37f, 2.76f), new Vec3(0.42f, 0.37f, 3.20f), 0.25f),
            (new Vec3(-0.885f, 0.615f, 2.4f), new Vec3(-0.885f, 0.615f, 4.2f), 0.35f), // chimney
        };

        private void DropCamera()
        {
            if (_camera == null) return;
            try
            {
                if (ScreenManager.TopScreen is MissionScreen screen && screen.CustomCamera == _camera) screen.CustomCamera = null;
                _camera.ReleaseCamera();
            }
            catch (Exception ex) { ModLog.Error("iron daemon: camera release: " + ex.Message); }
            _camera = null;
            _cameraDir = Vec3.Zero;
            _fov = CameraFov;
            ModLog.Info("iron daemon: over-the-shoulder camera off");
        }

        private Camera _camera;
        private bool _cameraFailed;

        private Vec3 _cameraDir;
        private Vec3 _aimPoint;
        private bool _hasAimPoint;
        private bool _ringFailed, _aimLogged;
        private static ItemObject _pelletForRing;
        private GauntletLayer _crosshairLayer;
        private CrosshairVM _crosshair;
        private MissionScreen _crosshairScreen;

        /// <summary>The mouse turns the guns a little (moving it right turns them right) and raises or lowers them,
        /// within AimYawMax and AimPitchMin..Max; not while the cursor is shown (menus, the order screen).</summary>
        private static void SteerAim(Hull h)
        {
            if (ScreenManager.TopScreen is MissionScreen screen && screen.MouseVisible) return;
            float dx = Input.MouseMoveX, dy = Input.MouseMoveY;
            float k = AimSensitivity * _fov / CameraFov;  // finer while zoomed
            h.AimYaw = Math.Max(-AimYawMax, Math.Min(AimYawMax, h.AimYaw - dx * k));
            float slope = (float)Math.Asin(MBMath.ClampFloat(h.Entity.GetGlobalFrame().rotation.f.z, -1f, 1f));   // the guns lean with the hull
            float low = slope + (h.Tongue ? TonguePitchMin : AimPitchMin), high = slope + AimPitchMax;
            if (dy != 0f) h.Wanted = Math.Max(low, Math.Min(high, h.AimPitch - dy * k));
            h.AimPitch = Math.Max(low, Math.Min(high, h.Wanted));   // a hill moves the guns only while the hull is on it
        }

        private static Vec2 Turn(Vec2 v, float angle)
        {
            float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
            return new Vec2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        /// <summary>Where the guns point: the heading turned by the aim, raised by Lift and the aim's pitch.</summary>
        private static Vec3 AimDirection(Hull h)
        {
            var d = Turn(h.Heading, h.AimYaw);
            var v = new Vec3(d.x, d.y, (float)Math.Tan(Lift + h.AimPitch));
            v.Normalize();
            return v;
        }

        /// <summary>Where the player's next burst lands, from between the muzzles, with the pellets' speed, gravity and
        /// air friction (as AimGuide.Predict); the camera looks there and the game's crosshair shows it, its arrows as
        /// wide as the burst's spread, red while the guns reload.</summary>
        private void KeepAim()
        {
            try
            {
                Hull hull = null;
                foreach (var h in _hulls.Values) if (h.Rider != null && h.Rider.IsMainAgent && h.Rider.IsActive() && h.Fitted) hull = h;
                if (hull == null) { _hasAimPoint = false; DropCrosshair(); return; }
                _pelletForRing ??= MBObjectManager.Instance.GetObject<ItemObject>(Pellet);
                float friction = 0f;
                var weapon = (hull.Tongue ? TongueFuel() : _pelletForRing)?.PrimaryWeapon;
                if (weapon != null) friction = ItemObject.GetAirFrictionConstant(weapon.WeaponClass, weapon.WeaponFlags);
                var frame = hull.Entity.GetGlobalFrame();
                var mid = (Muzzles[0] + Muzzles[1]) * 0.5f;
                var start = frame.TransformToParent(mid);
                var pos = start;
                var vel = AimDirection(hull) * (hull.Tongue ? FlameSpeed : PelletSpeed);
                var scene = Mission.Scene;
                var landing = pos;
                for (float t = 0f; t < (hull.Tongue ? FlameLife : RingMaxFlight); t += RingStep)
                {
                    var next = pos + vel * RingStep;
                    vel += (new Vec3(0f, 0f, -Gravity) - vel * (vel.Length * friction)) * RingStep;
                    float ground = scene.GetGroundHeightAtPosition(next);
                    landing = next;
                    if (next.z <= ground && vel.z < 0f) { landing.z = ground; break; }
                    pos = next;
                }
                _aimPoint = landing;
                _hasAimPoint = true;
                ShowCrosshair(hull);
                if (!_aimLogged)
                {
                    _aimLogged = true;
                    ModLog.Info("iron daemon: crosshair on, aimed " + landing.AsVec2.Distance(start.AsVec2).ToString("0") + " m ahead");
                }
            }
            catch (Exception ex)
            {
                if (!_ringFailed) ModLog.Error("iron daemon: aiming: " + ex.Message);
                _ringFailed = true;
                _hasAimPoint = false;
                DropCrosshair();
            }
        }

        /// <summary>Anders 2026-12-19, after the delay and focus change: "on game start, WASD keys do not work", "once I
        /// engage the Q ability menu controls work" (rgl_log_9236: the scene layer had the focus). What TOR's Q menu
        /// changes: our camera off and on, and a radial menu registered and unregistered on the MissionScreen. The
        /// game's MissionMainAgentController reads neither keys nor movement while IsDisabled (which MissionScreen.
        /// UpdateCamera sets each frame from Mission.Mode and IsCameraAttachable) or while IsRadialMenuActive. This logs
        /// that state when it changes, and while the player drives, with TOR's ability mode off, takes a disabled
        /// controller back (logged once).</summary>
        private void WatchControls()
        {
            if (_watchFailed) return;
            try
            {
                var me = Mission.MainAgent;
                var screen = ScreenManager.TopScreen as MissionScreen;
                if (me == null || screen == null || me.MountAgent == null || !_hulls.ContainsKey(me.MountAgent)) return;
                _controller ??= Mission.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.MissionMainAgentController>();
                var radial = _radialField?.GetValue(screen) as System.Collections.IList;
                var who = new List<string>();
                if (radial != null) foreach (var o in radial) who.Add(o?.GetType().Name ?? "null");
                string state = "mode " + Mission.Mode + ", controller disabled " + (_controller?.IsDisabled.ToString() ?? "none")
                    + ", radial menus " + (who.Count == 0 ? "none" : string.Join("+", who))
                    + ", custom camera " + (screen.CustomCamera != null)
                    + ", controller " + me.Controller + ", attachable " + me.IsCameraAttachable();
                if (state != _lastControls && Mission.CurrentTime >= _nextControlsLog)
                {
                    _lastControls = state;
                    _nextControlsLog = Mission.CurrentTime + 0.5f;
                    ModLog.Info("iron daemon: controls at " + Mission.CurrentTime.ToString("0.0") + " s: " + state);
                }
                if (_controller != null && _controller.IsDisabled && !InAbilityMode() && Mission.Mode != MissionMode.Deployment)
                {
                    _controller.IsDisabled = false;
                    if (!_controllerFreed) { _controllerFreed = true; ModLog.Info("iron daemon: the player's controller was disabled, enabled again"); }
                }
            }
            catch (Exception ex)
            {
                _watchFailed = true;
                ModLog.Error("iron daemon: controls watch: " + ex.Message);
            }
        }

        private TaleWorlds.MountAndBlade.View.MissionViews.MissionMainAgentController _controller;
        private static readonly System.Reflection.FieldInfo _radialField = typeof(MissionScreen).GetField("_objectsWithActiveRadialMenu",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private string _lastControls;
        private float _nextControlsLog;
        private bool _watchFailed, _controllerFreed;

        private const float ViewDelay = 2f;  // s into the battle before the camera and crosshair take over
        private bool _focusLogged;

        /// <summary>The keyboard stays with the battle: if our crosshair layer has the focus, it gives it up.</summary>
        private void KeepFocus()
        {
            try
            {
                if (_crosshairLayer == null || ScreenManager.FocusedLayer != _crosshairLayer) return;
                ScreenManager.TryLoseFocus(_crosshairLayer);
                if (!_focusLogged)
                {
                    _focusLogged = true;
                    ModLog.Info("iron daemon: the crosshair layer had the keyboard focus, given up; now "
                        + (ScreenManager.FocusedLayer?.Name ?? "none"));
                }
            }
            catch (Exception ex) { ModLog.Error("iron daemon: focus: " + ex.Message); }
        }

        private void ShowCrosshair(Hull hull)
        {
            var screen = ScreenManager.TopScreen as MissionScreen;
            if (screen == null) return;
            if (_crosshairLayer == null)
            {
                _crosshair = new CrosshairVM();
                _crosshairLayer = new GauntletLayer("DZIronDaemonCrosshair", 1, false);
                _crosshairLayer.LoadMovie(CrosshairMovie, _crosshair);
                // drawn only: no input, no focus (Anders 2026-12-19: with the crosshair WASD, dismount and the Q
                // wheel stopped working, while the mouse still fired; suspected: the layer took the keyboard)
                var before = _crosshairLayer.InputRestrictions.InputUsageMask + ", focus " + _crosshairLayer.IsFocusLayer;
                _crosshairLayer.InputRestrictions.ResetInputRestrictions();
                _crosshairLayer.IsFocusLayer = false;
                screen.AddLayer(_crosshairLayer);
                ModLog.Info("iron daemon: crosshair layer input " + before + " -> " + _crosshairLayer.InputRestrictions.InputUsageMask
                    + ", focus " + _crosshairLayer.IsFocusLayer + "; scene layer input " + screen.SceneLayer.InputRestrictions.InputUsageMask
                    + "; focused layer " + (ScreenManager.FocusedLayer?.Name ?? "none"));
                _crosshairScreen = screen;
            }
            _crosshair.IsVisible = !screen.MouseVisible;
            _crosshair.CrosshairType = 0;
            // the arrows' spread: the burst's half cone against half the camera's view (CrosshairWidget offsets them by it)
            _crosshair.SetProperties((hull.Tongue ? FlameSpread : Spread) / (_fov * 0.5f), 1.0);
            _crosshair.IsTargetInvalid = hull.Reloading && hull.Burst == null;
        }

        private void DropCrosshair()
        {
            if (_crosshairLayer == null) return;
            try
            {
                _crosshairScreen?.RemoveLayer(_crosshairLayer);
                _crosshair?.OnFinalize();
            }
            catch (Exception ex) { ModLog.Error("iron daemon: crosshair release: " + ex.Message); }
            _crosshairLayer = null;
            _crosshair = null;
            _crosshairScreen = null;
        }

        private static void Release(Hull h, int i)
        {
            var a = h.Crew[i];
            h.Crew[i] = null;
            bool was = h.Aboard[i];
            h.Aboard[i] = false;
            DropFigure(ref h.Figures[i]);
            if (a == null) return;
            if (was) Float(a, false);
            try { if (a.IsActive()) { if (was) { a.SetIsAIPaused(false); a.AgentVisuals?.SetVisible(true); } a.DisableScriptedMovement(); } }
            catch (Exception ex) { ModLog.Error("iron daemon: release: " + ex.Message); }
        }

        /// <summary>What its wounds cost the machine, and their smoke and words.</summary>
        private void Wear(Agent mount, Hull h, Agent rider)
        {
            float life = mount.HealthLimit > 0f ? Math.Max(0f, Math.Min(1f, mount.Health / mount.HealthLimit)) : 1f;
            h.Condition = life >= WearFrom ? 1f : WornOut + (1f - WornOut) * life / WearFrom;
            int damage = life >= WearFrom ? 0 : life >= BadlyDamaged ? 1 : 2;
            if (damage <= h.Damage) return; // smoke once lit stays
            for (int i = h.Damage == 0 ? 0 : 1; i < (damage == 1 ? 1 : Leaks.Length); i++)
            {
                var local = MatrixFrame.Identity;
                local.origin = Leaks[i];
                ParticleSystem.CreateParticleSystemAttachedToEntity(ChimneySmoke, h.Entity, ref local);
            }
            h.Damage = damage;
            ModLog.Info("iron daemon: " + (life * 100f).ToString("0") + "% of its hit points left: speed, turning and rate of fire x" + h.Condition.ToString("0.00"));
            if (rider != null && rider.IsMainAgent)
                InformationManager.DisplayMessage(new InformationMessage((damage == 1
                    ? new TextObject("{=dz_machine_damaged}Your machine is damaged: it drives and reloads more slowly.")
                    : new TextObject("{=dz_machine_failing}Your machine is failing. A few more hits will wreck it.")).ToString()));
        }

        /// <summary>Full speed with the stoker aboard, UnstokedSpeed of it without, less what damage takes, which its turning loses as well. Set again when the game or TOR has worked the horse's
        /// numbers out anew (a wound, a spell), which gives the full speed back.</summary>
        private static void SetSpeed(Agent mount, Hull h)
        {
            int n = (h.Aboard[StokerSeat] ? 1 : 0) + (h.Aboard[LoaderSeat] ? 2 : 0);
            try
            {
                var props = mount.AgentDrivenProperties;
                bool anew = h.SetSpeed < 0f || Math.Abs(props.MountSpeed - h.SetSpeed) > 0.001f;
                if (n == h.Boost && !anew && Math.Abs(h.Condition - h.SetCondition) < 0.01f) return;
                if (anew) { h.BaseSpeed = props.MountSpeed; h.BaseManeuver = props.MountManeuver; }
                float share = (h.Aboard[StokerSeat] ? 1f : UnstokedSpeed) * h.Condition;
                h.SetCondition = h.Condition;
                h.SetSpeed = h.BaseSpeed * share;
                if (Math.Abs(props.MountSpeed - h.SetSpeed) > 0.001f)
                {
                    props.MountSpeed = h.SetSpeed;
                    props.MountManeuver = h.BaseManeuver * h.Condition;
                    mount.UpdateCustomDrivenProperties();
                }
                if (n != h.Boost)
                    ModLog.Info("iron daemon: " + (h.Aboard[StokerSeat] ? "stoker" : "no stoker") + ", "
                                + (h.Aboard[LoaderSeat] ? "loader" : "no loader") + ": top speed x" + share.ToString("0.00")
                                + ", reload " + Reload(h).ToString("0.0") + " s");
            }
            catch (Exception ex)
            {
                if (n != h.Boost) ModLog.Error("iron daemon: speed: " + ex.Message);
            }
            h.Boost = n;
        }

        // the mount's body facing; its LookDirection does not follow the body (2026-12-17: the hull never turned)
        private static Vec2 Facing(Agent mount)
        {
            var f = mount.Frame.rotation.f.AsVec2;
            if (f.LengthSquared < 1e-4f) f = mount.GetMovementDirection();
            return f;
        }

        // the hull leans with the ground under it, pitch and roll (Anders 2026-12-19: "does not adjust to the slope");
        // dt 0 (the first placing) takes the slope at once
        private static void Place(Agent mount, Hull h, float dt)
        {
            var p = mount.Position;
            var f = new Vec3(h.Heading.x, h.Heading.y, 0f);
            var c = new Vec3(p.x, p.y, h.Z);
            var want = GroundUp(h, c, f, Vec3.CrossProduct(f, Vec3.Up));
            float k = dt <= 0f ? 1f : Math.Min(1f, TiltRate * dt);
            h.Up = (h.Up + (want - h.Up) * k).NormalizedCopy();
            var rot = Mat3.Identity;
            rot.u = h.Up;
            rot.s = Vec3.CrossProduct(f, h.Up).NormalizedCopy();
            rot.f = Vec3.CrossProduct(h.Up, rot.s);
            rot.Orthonormalize();
            h.Entity.SetGlobalFrame(new MatrixFrame(rot, c), true);
        }

        /// <summary>The ground's up under the hull, from its height ahead, behind and to each side; the hull's own
        /// shot-stopping body is left out. A reading that would tip it past MaxTiltCos keeps the last slope.</summary>
        private static Vec3 GroundUp(Hull h, Vec3 c, Vec3 f, Vec3 s)
        {
            try
            {
                var scene = Mission.Current.Scene;
                const BodyFlags skip = BodyFlags.CommonCollisionExcludeFlags | BodyFlags.MissileOnly;
                float l = h.HalfLength * SlopeProbe, w = h.HalfWidth * SlopeProbe;
                var above = new Vec3(0f, 0f, l + 1f);  // read from above, so ground higher than the middle is found
                float Height(Vec3 at) => scene.GetGroundHeightAtPosition(at + above, skip);
                float zf = Height(c + f * l), zb = Height(c - f * l), zr = Height(c + s * w), zl = Height(c - s * w);
                if (Math.Abs(zf - zb) > 2f * l || Math.Abs(zr - zl) > 2f * w) return h.Up;
                var along = f * (2f * l); along.z = zf - zb;
                var across = s * (2f * w); across.z = zr - zl;
                var n = Vec3.CrossProduct(across, along);
                if (n.z <= 0f) return h.Up;
                n = n.NormalizedCopy();
                return n.z < MaxTiltCos ? h.Up : n;
            }
            catch { return h.Up; }
        }

        private void Drop(Agent mount)
        {
            if (!_hulls.TryGetValue(mount, out var h)) return;
            _hulls.Remove(mount);
            try
            {
                Quench(h);
                if (h.Wrecked) QuenchDaemon(h);
                LetDrive(h.Pilot);
                if (h.Climber != null) { h.ClimbTries = 0; EndClimb(mount, h, false); }
                // a killed machine stays where it stopped, smoking, and still stops shots; the scene goes with the battle
                if (h.Wrecked && h.Entity != null) ModLog.Info("iron daemon: the wreck stays");
                else h.Entity?.Remove(0);
                if (h.Rider != null && h.Rider.IsActive()) h.Rider.AgentVisuals?.SetVisible(true);
                if (!h.Wrecked && mount.IsActive()) mount.AgentVisuals?.SetVisible(true);
                for (int i = 0; i < Seats; i++) Release(h, i);
                RemoveStandIn(h);
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: letting a machine go: " + ex.Message);
            }
        }
    }

    /// <summary>On the hull's entity: missiles that hit its armour capsules come here, and the mission
    /// logic turns them into damage to the machine.</summary>
    public sealed class IronDaemonArmourHit : MissionObject
    {
        public override TextObject HitObjectName => new TextObject("{=dz_machine_armour}Machine's armour");

        protected override bool OnHit(Agent attackerAgent, int damage, Vec3 impactPosition, Vec3 impactDirection,
            in MissionWeapon weapon, int affectorWeaponSlotOrMissileIndex, ScriptComponentBehavior attackerScriptComponentBehavior,
            out bool reportDamage, out float finalDamage)
        {
            finalDamage = 0f;
            try
            {
                finalDamage = IronDaemonMissionLogic.ArmourHit(GameEntity, attackerAgent, damage, impactPosition, impactDirection, weapon, affectorWeaponSlotOrMissileIndex);
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: armour hit: " + ex.Message);
            }
            reportDamage = finalDamage > 0f; // the game shows it for the player's own shots; without it a machine that suffers looks untouched
            return reportDamage;
        }
    }

    /// <summary>
    /// Remounting the Iron Daemon (Anders 2026-12-19, third time: "approached press F warped inside it, but no option
    /// to mount it"). The game mounts the horse the player is focused on, which its FocusTick finds by looking at it;
    /// the hidden horse inside the hull is never looked at, so there was no "Mount" prompt and F did nothing, wherever
    /// the player stood (rgl_log_27444: nine presses at 0.6 m). After FocusTick, an Iron Daemon in reach becomes the
    /// focused object (unless the player looks at a machine or an item), so the prompt shows and F mounts it as any
    /// horse. Each frame runs FocusTick, then ControlTick, then FocusStateCheckTick (MissionMainAgentController's
    /// OnPreMissionTick), so the focus holds for the frame's F. Patched at game start.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyLib.HarmonyPatch(typeof(TaleWorlds.MountAndBlade.View.MissionViews.MissionMainAgentInteractionComponent), "FocusTick")]
    internal static class IronDaemonMountFocus
    {
        private static bool _logged, _failed;

        private static void Postfix(TaleWorlds.MountAndBlade.View.MissionViews.MissionMainAgentInteractionComponent __instance)
        {
            if (_failed) return;
            try
            {
                var me = Agent.Main;
                var self = Mission.Current?.GetMissionBehavior<IronDaemonMissionLogic>();
                if (me == null || self == null) return;
                var horse = self.FreeHullNear(me, out float d);
                if (horse == null) return;
                var cur = __instance.CurrentFocusedObject;
                if (cur != null && !(cur is Agent)) return;   // a machine, door or item the player looks at wins
                if (ReferenceEquals(cur, horse)) return;
                __instance.SetCurrentFocusedObject(horse, null, -1, true);
                if (!_logged) { ModLog.Info("iron daemon: the hull in reach (" + d.ToString("0.0") + " m) is the focused mount"); _logged = true; }
            }
            catch (Exception ex)
            {
                _failed = true;
                ModLog.Error("iron daemon: mount focus: " + ex.Message);
            }
        }
    }

    /// <summary>No game experience for the cannons' pellet hits: TOR sends a weapon without a skill to Athletics, and a
    /// mounted hit gives half to Riding (Anders 2026-12-19: "iron daemon combat xp should be mainly engineering and
    /// gunpowder not riding"). IronDaemonMissionLogic.OnAgentHit gives Gunpowder and Engineering instead.</summary>
    [PatchAtGameStart]
    [HarmonyLib.HarmonyPatch(typeof(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultSkillLevelingManager), "OnCombatHit")]
    internal static class IronDaemonHitXp
    {
        private static bool Prefix(WeaponComponentData affectorWeapon, object[] __args)
        {
            if (affectorWeapon == null) return true;
            return !IronDaemonMissionLogic.IsPellet(affectorWeapon) && !IronDaemonMissionLogic.IsTongueHit(affectorWeapon, __args);
        }
    }
}
