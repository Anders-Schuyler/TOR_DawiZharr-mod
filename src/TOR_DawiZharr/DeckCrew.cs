// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Crew on the decks of our guns (Anders 2026-12-10: "the crew climbs up onto the dreadquake itself to man it").
    /// A field battle has no navmesh on a gun placed mid-battle, so TOR's crew AI walks to the ground under a raised
    /// standing point and stops there (test 1: the gunner stood inside the carriage). This logic finds our guns'
    /// raised points (more than DeckHeight above the gun's foot), and when an AI crewman heading for one is close
    /// below it, plays a short climb and puts him on it. When he no longer uses or heads for any of the gun's raised
    /// points for LeaveDelay seconds, he is put down at the nearest ladder foot (entities named dz_ladder_foot_*,
    /// gen_artillery_prefabs.py). The deck collision (bo_dz_dreadquake_decks) is what he stands on; without it he
    /// drops to the ground and is lifted again, which the log counts.
    /// The player (Anders 2026-12-10: heroes who can place artillery may man it): when he uses a raised point and the
    /// game leaves him on the ground below it, he is put on it at once (no climb); he walks or drops off himself.
    /// </summary>
    internal sealed class DeckCrewMissionLogic : MissionLogic
    {
        private const float ScanInterval = 0.5f;
        private const float DeckHeight = 0.8f;      // a point this far above the gun's foot, in the gun's own frame (it leans on a slope), is on a deck
        private const float Reach = 2.2f;           // lift a crewman within this distance (on the ground plane)
        private const float Below = 0.6f;           // ... who is at least this far below the point
        private const float ClimbSeconds = 0.6f;    // the climb, before he is put on the deck
        // Blocked by the carriage (Anders 2026-12-12: "the dreadquake crew do sometimes have pathfinding issues to get
        // around the carriage to mount up"): the ground's navmesh does not know the carriage is there, so a crewman
        // bound for a deck spot walks straight at it and sticks against its side. One within BlockedReach of his
        // spot who has the gun's own collision within BlockedFeel ahead of him climbs on from where he stands.
        private const float BlockedReach = 10f;
        private const float BlockedFeel = 1.0f;
        // At a ladder's foot (the Deathshrieker's upright ladder at the back, Anders 2026-12-12: its deck has no ramp):
        // a crewman bound for a deck spot within BlockedReach who comes this close to one of the gun's ladder feet
        // climbs from there.
        private const float LadderReach = 1.3f;
        // On a slope (Anders 2026-12-28: "the engineers were having a difficult time ... mounting the artillery when placed on slopping terrain"):
        // the ground on the uphill side can be as high as the deck, so who is on the gun is asked of what lies under his feet (OnGun), not of
        // his height alone; until then a man uphill was taken for one on the deck and left pushing at the carriage. And whatever stops him,
        // one who has stood still this long on the ground within BlockedReach of his spot climbs from there.
        private const float StuckAfter = 2f;
        private const float LeaveDelay = 1.5f;      // not at or heading for a deck point this long: down he goes
        private const string LadderFoot = "dz_ladder_foot_";
        /// <summary>Deck floors not named in the gun's prefab, loaded here onto its still "dz_platform"
        /// (tools/oneoff/gen_artillery_prefabs.py OWN_FLOOR).</summary>
        private static readonly Dictionary<string, string> OwnFloors = new Dictionary<string, string>
        {
            { OurGuns.Dreadquake.Name, "dz_dreadquake_dnm" },
        };

        /// <summary>A walkable floor on a gun: its first navmesh id, the part it is attached to and how that part stood when the
        /// floor was last brought along. A gun's floor named in its prefab hangs on the part the gun turns (the game attaches it to
        /// RangedSiegeWeapon.RotationObject, TOR's "clean"); one we load ourselves (OwnFloors) on the still "dz_platform". The
        /// Dreadquake has both: its decks stand still, the gunner's stand turns with the mortar (Anders 2026-12-24).</summary>
        private sealed class Floor
        {
            public WeakGameEntity Entity;
            public int Start = -1;      // MissionObject.DynamicNavmeshIdStart for the game's own, read once
            public bool Own;
            public Vec3 At = new Vec3(float.MaxValue, 0f, 0f);
            public Vec3 Facing;
            public Vec3 LastAt, LastFacing;   // a frame ago
            public bool Has(int id) => Start > 0 && id > Start && id <= Start + 3;
        }

        private sealed class Gun
        {
            public string Name;
            /// <summary>The gun's foot: its root's height. Heights are measured from it, not the terrain, which lies
            /// below a gun placed on a rock, road or bridge mesh (review 2026-12-10).</summary>
            public float BaseZ;
            /// <summary>The gun's script entity, which carries its deck floor (NavMeshPrefabName), and where that
            /// entity stood when the floor was last brought along.</summary>
            public WeakGameEntity Weapon;
            public MissionObject Machine;
            public readonly List<Floor> Floors = new();
            public bool PointsReported;
            /// <summary>The floor was switched on since the gun last moved (once per stop, not every frame).</summary>
            public bool FloorSwitched;
            public bool FloorOffForBroken;
            /// <summary>Seconds since any of its floors last moved at all.</summary>
            public float Still;
            public int FloorOn;
            public bool FloorReported;
            public readonly List<StandingPoint> DeckPoints = new();
            public readonly List<WeakGameEntity> LadderFeet = new();
        }

        private sealed class Climber
        {
            public Gun Gun;
            public StandingPoint Point;
            public float Left;       // climb time left (> 0 while climbing)
            public float Away;       // seconds not at or heading for a deck point
            public bool OnDeck;
            public float Stopped;    // seconds standing still on deck short of a new spot
        }

        private readonly HashSet<TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon> _seen = new();
        private readonly List<Gun> _guns = new();
        private readonly Dictionary<Agent, Climber> _crew = new();
        private readonly Dictionary<Agent, float> _still = new();     // seconds a man on the ground, bound for a deck spot, has not moved
        private int _uphill, _stuck;
        private float _sinceScan;
        private int _lifts, _falls, _downs, _playerLifts, _abandoned, _reseats, _fallsLogged, _blocked, _blockedLogged;
        private readonly Dictionary<string, int> _fallsAt = new Dictionary<string, int>();
        private readonly HashSet<string> _farLogged = new HashSet<string>();
        private bool _failed;
        private static ActionIndexCache _climb;
        private static bool _climbLooked;

        public override void OnMissionTick(float dt)
        {
            if (_failed) return;
            try
            {
                _sinceScan += dt;
                if (_sinceScan >= ScanInterval)
                {
                    _sinceScan = 0f;
                    FindGuns();
                }
                if (_guns.Count == 0) return;
                foreach (var gun in _guns) KeepFloor(gun, dt);
                foreach (var gun in _guns)
                    foreach (var sp in gun.DeckPoints)
                    {
                        if (sp == null || sp.IsDisabled) continue;
                        Consider(gun, sp, sp.UserAgent, dt);
                        for (int i = 0; i < sp.GetMovingAgentCount(); i++) Consider(gun, sp, sp.GetMovingAgentWithIndex(i), dt);
                    }
                PlayerClimb();
                Update(dt);
            }
            catch (System.Exception e)
            {
                ModLog.Error("deck crew: " + e.Message + " (off for this battle)");
                _failed = true;
            }
        }

        protected override void OnEndMission()
        {
            if (_lifts > 0 || _falls > 0 || _playerLifts > 0)
                ModLog.Info("deck crew: " + _lifts + " climbs onto a deck (" + _blocked + " from against the carriage), "
                            + _falls + " fell back to the ground (" + _reseats + " put on while using the point from below), "
                            + _downs + " came down a ladder, " + _abandoned + " climbs given up (no longer bound for"
                            + " the deck), the player put up " + _playerLifts + " times; " + _uphill + " climbed from uphill ground as high as the deck, "
                            + _stuck + " after standing still on the way; falls by point: "
                            + string.Join(", ", _fallsAt.Select(kv => kv.Key + " " + kv.Value)));
        }

        private void FindGuns()
        {
            foreach (var obj in Mission.MissionObjects)
            {
                if (!(obj is TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon weapon) || !_seen.Add(weapon)) continue;
                var name = OurGuns.Of(weapon)?.Name;
                if (name == null) continue;
                var root = weapon.GameEntity.Root;
                if (!root.IsValid) continue;
                var gun = new Gun { Name = name, BaseZ = root.GlobalPosition.z, Weapon = weapon.GameEntity, Machine = weapon };
                foreach (var o in Mission.MissionObjects)
                {
                    if (!(o is StandingPoint sp) || !sp.GameEntity.IsValid || sp.GameEntity.Root != root) continue;
                    var p = sp.GameEntity.GlobalPosition;
                    if (root.GetGlobalFrame().TransformToLocal(p).z > DeckHeight) gun.DeckPoints.Add(sp);
                }
                CollectFeet(root, gun.LadderFeet);
                // the wreck's copy of the Dreadquake's mount is solid too, and stands straight ahead unseen until the gun breaks: the
                // game switches off only the loose bodies of a hidden wreck, and switches everything on when it shows it
                WeakGameEntity wreck = default, copy = default;
                Find(root, "destroyed", ref wreck);
                if (wreck.IsValid) Find(wreck, "dz_mount", ref copy);
                if (copy.IsValid && !weapon.IsDisabled && !wreck.IsVisibleIncludeParents()) copy.SetPhysicsState(false, true);
                if (gun.DeckPoints.Count == 0) continue;
                SetUpFloor(gun, weapon);
                _guns.Add(gun);
                ModLog.Info("deck crew: " + name + " has " + gun.DeckPoints.Count + " deck points and "
                            + gun.LadderFeet.Count + " ladders");
            }
        }

        private void SetUpFloor(Gun gun, TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon weapon)
        {
            var turning = (RotationObjectField?.GetValue(weapon) as SynchedMissionObject)?.GameEntity ?? default;
            gun.Floors.Add(new Floor { Entity = turning.IsValid ? turning : gun.Weapon });
            if (!OwnFloors.TryGetValue(gun.Name, out var floor)) return;
            WeakGameEntity platform = default;
            foreach (var child in gun.Weapon.GetChildren())
                if (child.Name == "dz_platform") platform = child;
            if (!platform.IsValid)
            {
                ModLog.Error("deck crew: " + gun.Name + " has no dz_platform for its floor");
                return;
            }
            int start = Mission.GetNextDynamicNavMeshIdStart();
            Mission.Scene.ImportNavigationMeshPrefab(floor, start);
            // connected as the game attaches a gun's floor: start + 1 not, + 2 and + 3 yes (AttachDynamicNavmeshToEntity)
            for (int k = 1; k <= 3; k++) platform.AttachNavigationMeshFaces(start + k, k > 1, false, false, false, true);
            platform.UpdateAttachedNavigationMeshFaces();
            gun.Floors.Add(new Floor { Entity = platform, Start = start, Own = true });
            ModLog.Info("deck crew: " + gun.Name + " floor " + floor + " loaded onto its platform (ids from " + start + ", "
                        + platform.GetAttachedNavmeshFaceCount() + " faces), so it stays still while the gun turns");
        }

        private static readonly System.Reflection.FieldInfo RotationObjectField =
            HarmonyLib.AccessTools.Field(typeof(RangedSiegeWeapon), "RotationObject");

        /// <summary>
        /// The deck floor rides on the gun's entity (MissionObject attaches it in OnInit). TOR places and moves its
        /// guns after that (deployment), and nothing in the game moves attached floor faces along (2026-12-11 test:
        /// the crew fell off 137 times with the floors deployed), so whenever the gun has moved, the floor is brought
        /// to it. Once per gun, after it stood still a scan, the log says how many floor faces it carries and whether
        /// its deck points stand on them.
        /// </summary>
        private void KeepFloor(Gun gun, float dt)
        {
            if (!gun.Weapon.IsValid) return;
            var at = gun.Weapon.GlobalPosition;
            bool moved = false;
            gun.Still += dt;
            foreach (var floor in gun.Floors)
            {
                if (!floor.Entity.IsValid) continue;
                var frame = floor.Entity.GetGlobalFrame();
                if (frame.origin.DistanceSquared(floor.LastAt) > 1e-8f || frame.rotation.f.DistanceSquared(floor.LastFacing) > 1e-8f)
                {
                    floor.LastAt = frame.origin;
                    floor.LastFacing = frame.rotation.f;
                    gun.Still = 0f;
                    gun.FloorSwitched = false;
                }
                // moved or turned (the whole Deathshrieker turns, Anders 2026-12-12)
                if (frame.origin.DistanceSquared(floor.At) <= 0.0025f && frame.rotation.f.DistanceSquared(floor.Facing) <= 0.0004f) continue;
                floor.At = frame.origin;
                floor.Facing = frame.rotation.f;
                if (floor.Entity.GetAttachedNavmeshFaceCount() > 0) floor.Entity.UpdateAttachedNavigationMeshFaces();
                moved = true;
            }
            if (moved)
            {
                foreach (var e in new[] { gun.Weapon, gun.Weapon.Root })
                    if (e.IsValid && e.GetAttachedNavmeshFaceCount() > 0) e.UpdateAttachedNavigationMeshFaces();
                return;
            }
            foreach (var floor in gun.Floors)
                if (floor.Start < 0) floor.Start = (int)(DynamicIdStart?.GetValue(gun.Machine) ?? 0);
            bool broken = gun.Machine == null || gun.Machine.IsDisabled || (gun.Machine is UsableMachine um && um.IsDestroyed);
            // A gun destroyed after it came to a stop never moves again, so the switch below would not run for it
            // (review 2026-12-12): its own floor goes off here, once.
            if (broken && !gun.FloorOffForBroken)
            {
                gun.FloorOffForBroken = true;
                foreach (var floor in gun.Floors)
                    if (floor.Own) SwitchFloor(floor, false);
                TurnWreck(gun);
            }
            // Only once it has really stopped (review 2026-12-24): a slow turn passes the threshold above every few frames, and any
            // later movement of a crew spot, however small, makes the game drop the floor face found for it below. The first time at once.
            if (gun.FloorSwitched || (gun.FloorReported && gun.Still < Settled)) return;
            gun.FloorSwitched = true;
            foreach (var floor in gun.Floors)
                if (floor.Entity.IsValid && floor.Entity.GetAttachedNavmeshFaceCount() > 0) floor.Entity.UpdateAttachedNavigationMeshFaces();
            // The game switches the floor's faces on only if the gun's physics is on when it attaches them
            // (MissionObject.AttachDynamicNavmeshToEntity: SetAbilityOfFaces(GetPhysicsState())) and never looks
            // again; TOR spawns its guns as a placement preview, so the floors stood switched off: crew lifted onto
            // them fell 299 times of 302 (2026-12-11). Once each time the gun comes to a stop, its walkable floor ids
            // are switched on; never for a gun the game has disabled or that is destroyed (the game switches those
            // floors off on purpose, and crew would path onto them and fall: review 2026-12-11).
            foreach (var floor in gun.Floors)
                if (!broken) gun.FloorOn = System.Math.Max(gun.FloorOn, SwitchFloor(floor, true));
                else if (floor.Own) SwitchFloor(floor, false);  // the game switches off only the floors it attached
            // A crew spot finds its height on the walkable floor once, when the gun is placed, before its deck floor
            // is on; the game holds a crewman with locked frames (the gunner) at that height, on the ground under his
            // platform (2026-12-11 log: put up every frame at 0.00 m sideways, 1.7 m too low). With the floor on,
            // each deck spot finds its height again.
            if (!broken) RefreshDeckPoints(gun);
            if (gun.FloorReported) return;
            gun.FloorReported = true;
            ModLog.Info("deck crew: " + gun.Name + " floor ids from " + string.Join(" and ", gun.Floors.Select(f => f.Start)) + ", switched on (" + gun.FloorOn + ")");
            // Not attached (the gun's entity carries no faces) and lying away from the gun (imported where the
            // prefab's own coordinates put them, near the map's origin): attach them to the gun here, which moves
            // them onto it, as the game does for siege engines.
            foreach (var floor in gun.Floors)
            {
                float away = floor.Start > 0 && !broken && floor.Entity.IsValid && floor.Entity.GetAttachedNavmeshFaceCount() == 0
                    ? FloorDistance(gun, floor.Start) : 0f;
                if (away <= 15f || away == float.MaxValue) continue; // MaxValue: no face carries these ids at all
                LogFloorFaces(gun, floor);
                // connected as the game attaches them: start + 1 not, + 2 and + 3 yes (AttachDynamicNavmeshToEntity)
                for (int k = 1; k <= 3; k++) floor.Entity.AttachNavigationMeshFaces(floor.Start + k, k > 1, false, false, false, true);
                floor.Entity.UpdateAttachedNavigationMeshFaces();
                SwitchFloor(floor, true);
                ModLog.Info("deck crew: " + gun.Name + " floor attached to the gun here (" + floor.Entity.GetAttachedNavmeshFaceCount() + " faces)");
            }
            string faces = string.Join(" and ", gun.Floors.Where(f => f.Entity.IsValid)
                .Select(f => f.Entity.GetAttachedNavmeshFaceCount() + " (on " + f.Entity.Name + ")"));
            int rootFaces = gun.Weapon.Root.GetAttachedNavmeshFaceCount();
            var report = new System.Text.StringBuilder();
            foreach (var sp in gun.DeckPoints)
            {
                if (sp == null || !sp.GameEntity.IsValid) continue;
                var p = sp.GameEntity.GlobalPosition;
                bool onFloor = Mission.Scene.IsPositionOnADynamicNavMesh(p);
                // a walking route from the ground beside the gun (its first ladder foot, else 4 m to its side)
                var from = gun.LadderFeet.Count > 0 && gun.LadderFeet[0].IsValid ? gun.LadderFeet[0].GlobalPosition
                    : at + gun.Weapon.GetGlobalFrame().rotation.s * 4f;
                var a = new WorldPosition(Mission.Scene, UIntPtr.Zero, from, false);
                var b = new WorldPosition(Mission.Scene, UIntPtr.Zero, p, false);
                bool route = Mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.4f, out float length);
                report.Append("; " + sp.GameEntity.Name + (onFloor ? " on floor" : " OFF floor")
                              + (route ? ", walk " + length.ToString("0.0") + " m" : ", no walking route"));
            }
            ModLog.Info("deck crew: " + gun.Name + " floor faces " + faces + " / " + rootFaces + " (root)" + report);
            foreach (var floor in gun.Floors) LogFloorFaces(gun, floor);
        }

        private const float Settled = 0.2f;   // seconds without any movement

        /// <summary>A wreck is laid out straight ahead, with still copies of what turned (the Dreadquake's dz_mount, the others'
        /// dz_carriage) and the fallen barrel: all of it takes the way the gun faced, about the carriage's pivot.</summary>
        private static void TurnWreck(Gun gun)
        {
            WeakGameEntity clean = default, wreck = default;
            Find(gun.Weapon.Root, "clean", ref clean);
            Find(gun.Weapon.Root, "destroyed", ref wreck);
            if (!clean.IsValid || !wreck.IsValid) return;
            WeakGameEntity turned = default;
            Find(wreck, "dz_mount", ref turned);
            if (!turned.IsValid) Find(wreck, "dz_carriage", ref turned);
            if (!turned.IsValid) return;
            float angle = clean.GetFrame().rotation.f.AsVec2.RotationInRadians;
            var pivot = turned.GetFrame().origin;
            foreach (var child in wreck.GetChildren())
            {
                var frame = child.GetFrame();
                var from = frame.origin - pivot;
                from.RotateAboutZ(angle);
                frame.origin = pivot + from;
                frame.rotation.s.RotateAboutZ(angle);
                frame.rotation.f.RotateAboutZ(angle);
                frame.rotation.u.RotateAboutZ(angle);
                child.SetFrame(ref frame);
            }
        }

        private static void Find(WeakGameEntity e, string name, ref WeakGameEntity found)
        {
            if (found.IsValid) return;
            if (e.Name == name) { found = e; return; }
            for (int i = 0; i < e.ChildCount; i++) Find(e.GetChild(i), name, ref found);
        }

        /// <summary>The floor's walkable faces on or off; returns what the engine says of them.</summary>
        private int SwitchFloor(Floor floor, bool on)
        {
            int most = 0;
            if (floor.Start > 0)
                for (int k = 1; k <= 3; k++) most = System.Math.Max(most, Mission.Scene.SetAbilityOfFacesWithId(floor.Start + k, on));
            return most;
        }

        private static readonly System.Reflection.FieldInfo WorldPositionField =
            HarmonyLib.AccessTools.Field(typeof(GameEntityWithWorldPosition), "_worldPosition");

        private void RefreshDeckPoints(Gun gun)
        {
            var report = gun.PointsReported ? null : new System.Text.StringBuilder();
            foreach (var sp in gun.DeckPoints)
            {
                if (sp == null || !sp.GameEntity.IsValid) continue;
                var w = sp.GameEntityWithWorldPosition;
                if (w == null) continue;
                float before = w.GetNavMeshVec3().z;
                // The spot's world position was made with the height of whatever physics lies under it
                // (GameEntityWithWorldPosition's constructor: Scene.GetGroundHeightAtPosition), and re-reading it
                // keeps that height while the spot has not moved sideways (ValidateWorldPosition). Where no deck
                // collision covers a spot (the Deathshrieker, the Dreadquake's gunner platform) that is the ground
                // under the gun, so the navmesh face found was the ground's and the gunner stood under his deck
                // (2026-12-12 log: spot 90.68, floor found 89.46). A new one at the spot's own height finds the deck.
                // A position at the spot's height alone still found the ground (2026-12-12 log: spot 22.18, floor
                // 20.36), so the deck face under the spot is looked up here and handed to the position with its
                // height marked valid; the engine then keeps the spot, and the man using it, on that face.
                var at = sp.GameEntity.GlobalPosition;
                var probe = at + new Vec3(0f, 0f, 0.1f);
                UIntPtr face = Mission.Scene.GetNavigationMeshForPosition(ref probe, out int faceId, 0.6f, false);
                bool deckFace = face != UIntPtr.Zero && gun.Floors.Any(f => f.Has(faceId));
                if (WorldPositionField != null && deckFace)
                    WorldPositionField.SetValue(w, new WorldPosition(Mission.Scene, face, at, true));
                else if (WorldPositionField != null)
                    WorldPositionField.SetValue(w, new WorldPosition(Mission.Scene, UIntPtr.Zero, at, false));
                else
                    w.InvalidateWorldPosition();
                report?.Append("; " + sp.GameEntity.Name + " face " + (face == UIntPtr.Zero ? "none" : faceId.ToString())
                               + (deckFace ? " (deck)" : ""));
                report?.Append("; " + sp.GameEntity.Name + " floor height " + before.ToString("0.00") + " -> "
                               + w.GetNavMeshVec3().z.ToString("0.00") + " (spot " + sp.GameEntity.GlobalPosition.z.ToString("0.00") + ")");
            }
            if (report == null) return;
            gun.PointsReported = true;
            ModLog.Info("deck crew: " + gun.Name + " deck spots found their height again" + report);
        }

        /// <summary>How far the nearest walkable floor face (ids start + 1 to 3) lies from the gun, on the ground plane.</summary>
        private float FloorDistance(Gun gun, int start)
        {
            var scene = Mission.Scene;
            var at = gun.Weapon.GlobalPosition.AsVec2;
            float best = float.MaxValue;
            for (int i = 0, total = scene.GetNavMeshFaceCount(); i < total; i++)
            {
                int id = scene.GetIdOfNavMeshFace(i);
                if (id <= start || id > start + 3) continue;
                var c = Vec3.Zero;
                scene.GetNavMeshCenterPosition(i, ref c);
                best = System.Math.Min(best, c.AsVec2.Distance(at));
            }
            return best;
        }

        private static readonly System.Reflection.FieldInfo DynamicIdStart =
            HarmonyLib.AccessTools.Field(typeof(MissionObject), "DynamicNavmeshIdStart");

        /// <summary>Where the deck floor really lies (2026-12-11: crew still under the platforms): every navmesh
        /// face within 7 m of the gun that is not the ground's, with its id and its centre in the gun's own frame
        /// (x across, y along, z up, metres), to compare with the drawn floor at GUN_SCALE.</summary>
        private void LogFloorFaces(Gun gun, Floor floor)
        {
            var scene = Mission.Scene;
            int start = floor.Start;
            var frame = gun.Weapon.Root.GetGlobalFrame();
            int groundId = -1;
            var ground = new WorldPosition(scene, UIntPtr.Zero, frame.origin + frame.rotation.s * 6f, false);
            if (ground.GetNavMesh() != UIntPtr.Zero) groundId = scene.GetPathFaceRecordFromNavMeshFacePointer(ground.GetNavMesh()).FaceGroupIndex;
            var lines = new System.Text.StringBuilder();
            int count = 0, total = scene.GetNavMeshFaceCount();
            for (int i = 0; i < total && count < 40; i++)
            {
                var c = Vec3.Zero;
                scene.GetNavMeshCenterPosition(i, ref c);
                if (start <= 0 && c.AsVec2.DistanceSquared(frame.origin.AsVec2) > 49f) continue;
                int id = scene.GetIdOfNavMeshFace(i);
                if (id == groundId) continue;
                if (start > 0 && (id < start || id >= start + 10)) continue;
                var l = frame.TransformToLocal(c);
                lines.Append(" | " + id + " (" + l.x.ToString("0.00") + ", " + l.y.ToString("0.00") + ", " + l.z.ToString("0.00") + ")");
                count++;
            }
            ModLog.Info("deck crew: " + gun.Name + " navmesh faces near it other than the ground's (id " + groundId + "): "
                        + count + lines);
        }

        private static void CollectFeet(WeakGameEntity e, List<WeakGameEntity> feet)
        {
            if (e.Name != null && e.Name.StartsWith(LadderFoot)) feet.Add(e);
            for (int i = 0; i < e.ChildCount; i++) CollectFeet(e.GetChild(i), feet);
        }

        private void Consider(Gun gun, StandingPoint sp, Agent a, float dt)
        {
            if (a == null || !a.IsActive() || a.HasMount) return;
            var target = sp.GameEntity.GlobalPosition;
            if (a.IsPlayerControlled)
            {
                if (sp.UserAgent != a || a.Position.z >= target.z - Below) return;
                a.TeleportToPosition(target + new Vec3(0f, 0f, 0.05f));
                if (_playerLifts++ == 0) ModLog.Info("deck crew: the player put on the " + gun.Name);
                return;
            }
            if (!a.IsAIControlled) return;
            _crew.TryGetValue(a, out var c);
            if (c != null)
            {
                c.Away = 0f;
                if (c.Left > 0f) return;                           // climbing
                if (c.Point != sp) { c.Point = sp; c.Gun = gun; c.Stopped = 0f; }   // the loader going from the shells to the gun
            }
            // A man already on the decks who changes his spot can be stopped by a cabinet or the gun's cheek, solid since
            // 2026-12-24: standing still short of it for OverAfter, he is helped over.
            if (c != null && c.OnDeck && sp.UserAgent != a && a.Position.AsVec2.Distance(target.AsVec2) > 0.6f
                && a.Velocity.AsVec2.Length < 0.2f)
            {
                c.Stopped += dt;   // called every frame
                if (c.Stopped >= OverAfter)
                {
                    c.Stopped = 0f;
                    a.TeleportToPosition(target + new Vec3(0f, 0f, 0.05f));
                    if (_overs++ == 0) ModLog.Info("deck crew: helped over to " + sp.GameEntity.Name + " on the " + gun.Name);
                    return;
                }
            }
            else if (c != null) c.Stopped = 0f;
            bool level = a.Position.z >= target.z - Below;
            if (level && (sp.UserAgent == a || c != null && c.OnDeck || OnGun(gun, a))) { _still.Remove(a); return; }
            var key = gun.Name + " " + sp.GameEntity.Name;
            float dist = a.Position.AsVec2.Distance(target.AsVec2);
            // Using the point from below it: the gunner walks to his spot and starts using it from the ground under
            // the platform, so no climb ever started for him (Anders 2026-12-11: loader and rear crewman on their
            // decks, both gunners under theirs). Put him on it at once, at any distance.
            if (sp.UserAgent == a)
            {
                a.TeleportToPosition(target + new Vec3(0f, 0f, 0.05f));
                c ??= new Climber();
                c.Gun = gun;
                c.Point = sp;
                c.OnDeck = true;
                _crew[a] = c;
                _reseats++;
                _fallsAt[key + " (using from below)"] = (_fallsAt.TryGetValue(key + " (using from below)", out int u) ? u : 0) + 1;
                if (_fallsLogged++ < 6)
                    ModLog.Info("deck crew: " + key + " used from below: at z " + a.Position.z.ToString("0.00") + ", point z "
                                + target.z.ToString("0.00") + ", 2D distance " + dist.ToString("0.00") + ", put on it");
                return;
            }
            if (c != null && c.OnDeck)
            {
                _falls++;                                           // the deck did not hold him
                _fallsAt[key] = (_fallsAt.TryGetValue(key, out int n) ? n : 0) + 1;
                c.OnDeck = false;
            }
            float still = a.Velocity.AsVec2.Length < 0.2f ? (_still.TryGetValue(a, out float s) ? s : 0f) + dt : 0f;
            _still[a] = still;
            bool against = dist > Reach && dist <= BlockedReach && (AtLadderFoot(gun, a) || AgainstCarriage(gun, a, target));
            if (!against && dist > Reach && dist <= BlockedReach && still >= StuckAfter)
            {
                if (_stuck++ < 4)
                    ModLog.Info("deck crew: " + key + ": a crewman stood still " + dist.ToString("0.00") + " m from it on the ground, " + (a.Position.z - target.z).ToString("0.00")
                                + " m above it, and climbs on from there");
            }
            else if (against)
            {
                _blocked++;
                if (_blockedLogged++ < 6)
                    ModLog.Info("deck crew: " + key + ": a crewman at a ladder foot or against the carriage "
                                + dist.ToString("0.00") + " m from it climbs on from there");
            }
            else if (dist > Reach)
            {
                if (_farLogged.Add(key))
                    ModLog.Info("deck crew: " + key + ": a crewman heading for it is " + dist.ToString("0.00")
                                + " m away on the ground, beyond the " + Reach + " m climb reach");
                return;
            }
            c ??= new Climber();
            c.Gun = gun;
            c.Point = sp;
            c.Left = ClimbSeconds;
            c.Away = 0f;
            _crew[a] = c;
            _still.Remove(a);
            if (level && _uphill++ == 0)
                ModLog.Info("deck crew: " + key + ": a crewman climbs from uphill ground " + (a.Position.z - target.z).ToString("0.00") + " m above the spot, " + dist.ToString("0.00") + " m from it");
            PlayClimb(a);
        }

        /// <summary>
        /// The player climbs a gun's ladder: at a ladder foot, below the deck, the Use or Jump key puts him on the deck
        /// beside the deck point nearest that ladder. His crew are lifted by Consider, but he is not: he must reach a
        /// point to use it, and the Dreadquake's gunner stands on a side platform about 2 m up, out of reach from the
        /// ground (Anders 2026-12-12: "player cannot use dreadquake anymore").
        /// </summary>
        private void PlayerClimb()
        {
            var a = Agent.Main;
            if (a == null || !a.IsActive() || a.HasMount || a.CurrentlyUsedGameObject != null) return;
            var input = Mission.InputManager;
            if (input == null) return;
            bool jump = input.IsGameKeyPressed(CombatHotKeyCategory.Jump);
            if (!jump && !input.IsGameKeyPressed(CombatHotKeyCategory.Action)) return;
            // Use on something in his sights (a crew point on the ground, a dropped weapon, a door) is that thing's;
            // Use on nothing, or Jump, climbs. So does Use with one of his own guns in his sights, or one of its deck points:
            // the game names the gun there but can use nothing on it from the ground, and Use did nothing at all
            // (Anders 2026-12-26, play test: "character couldn't get into firing position to operate the dreadquake").
            // He is then put beside the gunner's place, the reason he came.
            var focus = jump ? null : Mission.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.MissionMainAgentController>()
                ?.InteractionComponent?.CurrentFocusedObject;
            Gun looked = null;
            StandingPoint wanted = null;
            if (focus != null)
            {
                foreach (var g in _guns)
                {
                    if (ReferenceEquals(focus, g.Machine)) looked = g;
                    else if (focus is StandingPoint fp && g.DeckPoints.Contains(fp)) { looked = g; wanted = fp; }
                    if (looked != null) break;
                }
                if (looked == null) return;
            }
            // Anywhere at the gun, as his crew climb (2026-12-12 test: nothing at 1.3 m from a ladder foot only): within
            // PlayerClimbReach of a deck point, at a ladder foot, or against the carriage. Up beside the deck point
            // nearest him, a little toward him, so he faces it.
            // Only his own side's guns (review 2026-12-12: a jump in a melee beside an enemy gun put him on its deck),
            // and Jump only at a ladder foot or against the carriage, so an ordinary jump near a gun stays a jump.
            foreach (var gun in _guns)
            {
                if (a.Team == null || !(gun.Machine is RangedSiegeWeapon rsw) || rsw.Side != a.Team.Side) continue;
                if (looked != null && gun != looked) continue;
                var sp = gun.DeckPoints.Where(p => p != null && !p.IsDisabled)
                    .OrderBy(p => p.GameEntity.GlobalPosition.AsVec2.DistanceSquared(a.Position.AsVec2)).FirstOrDefault();
                if (sp == null) continue;
                if (looked != null)
                {
                    var pilot = rsw.PilotStandingPoint;
                    // the gunner's place is the only one he may take (CrewStrength.GunnerOnlyForPlayer)
                    if (pilot != null && !pilot.IsDisabled && gun.DeckPoints.Contains(pilot)) sp = pilot;
                    else if (wanted != null && !wanted.IsDisabled) sp = wanted;
                }
                var top = sp.GameEntity.GlobalPosition;
                float dist = top.AsVec2.Distance(a.Position.AsVec2);
                if (dist > BlockedReach || a.Position.z >= top.z - Below && OnGun(gun, a)) continue;
                bool near = looked != null || (!jump && dist <= PlayerClimbReach) || AtLadderFoot(gun, a) || AgainstCarriage(gun, a, top);
                if (!near)
                {
                    if (_playerMisses++ < 4)
                        ModLog.Info("deck crew: the player pressed climb " + dist.ToString("0.0") + " m from the " + gun.Name + "'s "
                                    + sp.GameEntity.Name + ", not at a ladder or against the carriage: no climb");
                    continue;
                }
                var back = a.Position.AsVec2 - top.AsVec2;
                var off = back.Length > 0.01f ? back.Normalized() * 0.3f : Vec2.Zero;
                a.TeleportToPosition(new Vec3(top.x + off.x, top.y + off.y, top.z + 0.05f));
                if (_playerClimbs++ < 4)
                    ModLog.Info("deck crew: the player climbed onto the " + gun.Name + " from " + dist.ToString("0.0") + " m (beside "
                                + sp.GameEntity.Name + ")");
                return;
            }
        }

        private const float OverAfter = 2f;
        private int _overs;
        private const float PlayerClimbReach = 4f;
        private int _playerMisses;

        private int _playerClimbs;

        private static bool AtLadderFoot(Gun gun, Agent a)
        {
            foreach (var foot in gun.LadderFeet)
                if (foot.IsValid && foot.GlobalPosition.AsVec2.Distance(a.Position.AsVec2) <= LadderReach) return true;
            return false;
        }

        /// <summary>He stands on the gun: on a face of its floors, or with its collision under his feet.</summary>
        private bool OnGun(Gun gun, Agent a)
        {
            var at = a.Position + new Vec3(0f, 0f, 0.1f);
            if (Mission.Scene.GetNavigationMeshForPosition(ref at, out int face, 0.6f, false) != UIntPtr.Zero && gun.Floors.Any(f => f.Has(face))) return true;
            return gun.Weapon.IsValid && Mission.Scene.RayCastForClosestEntityOrTerrain(a.Position + new Vec3(0f, 0f, 0.3f), a.Position - new Vec3(0f, 0f, 0.4f), out float _, out WeakGameEntity under, 0.05f)
                   && under.IsValid && under.Root == gun.Weapon.Root;
        }

        /// <summary>The gun's own collision lies within BlockedFeel of the crewman, toward his spot.</summary>
        private static bool AgainstCarriage(Gun gun, Agent a, Vec3 target)
        {
            try
            {
                var scene = Mission.Current?.Scene;
                if (scene == null || !gun.Weapon.IsValid) return false;
                var to = target.AsVec2 - a.Position.AsVec2;
                if (to.Length < 0.01f) return false;
                var dir = to.Normalized();
                var from = a.Position + new Vec3(0f, 0f, 0.5f);
                var ahead = from + new Vec3(dir.x * BlockedFeel, dir.y * BlockedFeel, 0f);
                if (Hits(scene, gun, from, ahead)) return true;
                // on a slope the level look meets the hillside, or passes over a gun that lies lower: look along the ground too
                ahead.z = scene.GetTerrainHeight(ahead.AsVec2) + 0.5f;
                return Math.Abs(ahead.z - from.z) > 0.1f && Math.Abs(ahead.z - from.z) < 1.2f && Hits(scene, gun, from, ahead);
            }
            catch
            {
                return false;
            }
        }

        private static bool Hits(Scene scene, Gun gun, Vec3 from, Vec3 to) =>
            scene.RayCastForClosestEntityOrTerrain(from, to, out float _, out WeakGameEntity hit, 0.15f) && hit.IsValid && hit.Root == gun.Weapon.Root;

        private void Update(float dt)
        {
            List<Agent> gone = null;
            foreach (var kv in _crew)
            {
                var a = kv.Key;
                var c = kv.Value;
                if (!a.IsActive())
                {
                    (gone ??= new List<Agent>()).Add(a);
                    continue;
                }
                if (c.Left > 0f)
                {
                    c.Left -= dt;
                    if (c.Left > 0f) continue;
                    // still bound for the deck? an order mid-climb leaves him on the ground (review 2026-12-10); TOR
                    // may have sent him to another of the gun's deck points meanwhile, which counts
                    var bound = c.Point.UserAgent == a || c.Point.IsAIMovingTo(a) ? c.Point
                        : c.Gun.DeckPoints.FirstOrDefault(sp => sp.UserAgent == a || sp.IsAIMovingTo(a));
                    EndClimb(a); // act_climb_ladder loops: left on, he hung in it under the platform (2026-12-11)
                    if (bound == null)
                    {
                        _abandoned++;
                        (gone ??= new List<Agent>()).Add(a);
                        continue;
                    }
                    c.Point = bound;
                    a.TeleportToPosition(c.Point.GameEntity.GlobalPosition + new Vec3(0f, 0f, 0.05f));
                    c.OnDeck = true;
                    if (_lifts++ == 0) ModLog.Info("deck crew: first climb onto the " + c.Gun.Name);
                    continue;
                }
                bool atDeck = c.Gun.DeckPoints.Any(sp => sp.UserAgent == a || sp.IsAIMovingTo(a));
                if (atDeck) { c.Away = 0f; continue; }
                c.Away += dt;
                if (c.Away < LeaveDelay) continue;
                (gone ??= new List<Agent>()).Add(a);
                if (c.Gun.Weapon.IsValid && c.Gun.Weapon.Root.GetGlobalFrame().TransformToLocal(a.Position).z > Below) Down(a, c.Gun);
            }
            if (gone != null) foreach (var a in gone) _crew.Remove(a);
        }

        private void Down(Agent a, Gun gun)
        {
            Vec3 best = a.Position;
            best.z = gun.BaseZ;
            float bestDist = float.MaxValue;
            foreach (var foot in gun.LadderFeet)
            {
                if (!foot.IsValid) continue;
                var p = foot.GlobalPosition;
                float d = p.AsVec2.DistanceSquared(a.Position.AsVec2);
                if (d < bestDist) { bestDist = d; best = p; }
            }
            // the ladder foot's own height (it stands on what the gun stands on); with no ladder, straight down to the gun's foot. On a slope that can be
            // inside the hill: up to the terrain then (the terrain, not the ground height, which counts the gun's own deck)
            float ground = Mission.Scene.GetTerrainHeight(best.AsVec2);
            if (ground > best.z && ground < best.z + 1.5f) best.z = ground;
            a.TeleportToPosition(best);
            EndClimb(a);
            _downs++;
        }

        private static void EndClimb(Agent a)
        {
            try { a.SetActionChannel(0, ActionIndexCache.act_none, true); }
            catch (System.Exception e) { ModLog.Error("deck crew: end climb: " + e.Message); }
        }

        private static void PlayClimb(Agent a)
        {
            if (!_climbLooked)
            {
                _climbLooked = true;
                _climb = ActionIndexCache.Create("act_climb_ladder");
            }
            if (_climb.Index < 0) return;
            try { a.SetActionChannel(0, _climb, true); }
            catch (System.Exception e) { ModLog.Error("deck crew: climb animation: " + e.Message); _climb = ActionIndexCache.act_none; }
        }

    }
}
