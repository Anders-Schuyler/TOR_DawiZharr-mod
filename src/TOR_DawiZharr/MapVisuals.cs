// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Campaign map visuals of the Dawi-Zharr holdings (Anders, 2026-12-01): the former Red Eye fiefs show TOR's dwarf
    /// hold and castle models, tinted ash black, instead of orc camps. Villages keep TOR's orc huts (Anders, 2026-12-01:
    /// TOR has no dwarf village model, its dwarf villages show only a rock), tinted ash black as well since 2026-12-05
    /// so they read as the Dawi-Zharr's.
    /// The models live in TOR_Environment's map scene, which we must not edit, so the swap
    /// happens at runtime once per loaded campaign: hide the orc "visuals_root", then add the dwarf prefab's
    /// "visuals_root" in place. Gate, siege, collision and selection circle entities are left alone. Stays as is if a
    /// fief changes hands.
    /// The Shrine of Hashut (TOR's mork_shrine_01, retargeted in dz_settlements.xslt) shows the Shrine of Grimnir's
    /// model tinted dark grey (Anders, 2026-12-02). TOR has no prefab for it: the model is the meta mesh
    /// "cm_grimnir_shrine" on the grimnir_shrine_01 entity of the map scene, so it replaces the Mork idol's meta mesh
    /// on the shrine's own entity, with the offset and size it has there.
    /// </summary>
    public class DawiZharrMapVisuals : CampaignBehaviorBase
    {
        // settlement id -> TOR_Environment campaign-map prefab (Prefabs/TOR_cm_dwarf.xml)
        private static readonly Dictionary<string, string> Fortresses = new()
        {
            { "town_RE1", "tor_cm_dwarf_town_01" },   // Red Eye Mountain (orc town)
            { "town_RE2", "tor_cm_dwarf_town_01" },   // The Thousand Woes (orc-held dwarf hold)
            { "castle_RE1", "tor_cm_dwarf_castle_01" }, // The Veldt (orc-held dwarf castle)
        };

        // The 8 villages of the three fiefs: their orc huts are only tinted.
        private static readonly string[] Villages =
        {
            "village_RE1_1", "village_RE1_2", "village_RE1_3", "village_RE2_1", "village_RE2_2",
            "castle_village_RE1_1", "castle_village_RE1_2", "castle_village_RE1_3",
        };


        // Multiplies the dwarf granite grey towards ash black (ARGB). Tune after seeing it in game.
        private const uint AshBlack = 0xFF3C3836;

        // Shrine of Hashut: settlement entity and the model it gets, as TOR's Grimnir shrines place it (Main_map scene:
        // entity scale 0.4, mesh 0.4 below the origin). The Mork shrine's entity is scaled 0.5, so the mesh is scaled
        // 0.8 to keep the Grimnir shrine's size, then by ShrineEnlarge: at its own size it stood hidden in the trees
        // round the old Mork idol (Anders 2026-12-02).
        private const string HashutShrine = "mork_shrine_01";
        private const string GrimnirShrineMesh = "cm_grimnir_shrine";
        private const float ShrineEnlarge = 1.6f;
        private const float GrimnirShrineScale = 0.4f / 0.5f * ShrineEnlarge;
        private const float GrimnirShrineDrop = 0.4f * GrimnirShrineScale;
        // Multiplies the shrine's stone and metal towards dark grey (ARGB). Tune after seeing it in game.
        private const uint DarkGrey = 0xFF5A5A5A;

        private bool _applied;
        // The shrine is tried on the first tick and again every ShrineRetryTicks ticks, ShrineTries times in all, in
        // case its entity appears later; the search is logged in full on the first and last try.
        private const int ShrineTries = 10, ShrineRetryTicks = 60;
        private int _shrineTries, _ticksSinceShrineTry = ShrineRetryTicks;
        private bool _shrineDone;

        public override void RegisterEvents()
        {
            CampaignEvents.TickEvent.AddNonSerializedListener(this, _ =>
            {
                if (!_applied) Apply();
                if (_applied && !_shrineDone && _shrineTries < ShrineTries && ++_ticksSinceShrineTry >= ShrineRetryTicks) TryShrine();
            });
        }

        private void TryShrine()
        {
            _ticksSinceShrineTry = 0;
            _shrineTries++;
            bool verbose = _shrineTries == 1 || _shrineTries == ShrineTries;
            try
            {
                var scene = MapScene();
                if (scene == null) return;
                _shrineDone = SwapShrine(scene, verbose);
                if (_shrineDone) ModLog.Info("map visuals: Shrine of Hashut now shows the Grimnir shrine (try " + _shrineTries + ")");
                else if (_shrineTries == ShrineTries) ModLog.Info("map visuals: gave up on the Shrine of Hashut after " + ShrineTries + " tries");
            }
            catch (System.Exception e)
            {
                _shrineDone = true;
                ModLog.Error("map visuals: shrine failed: " + e.Message);
            }
        }

        public override void SyncData(IDataStore dataStore) { }

        private static Scene MapScene()
        {
            var wrapper = Campaign.Current?.MapSceneWrapper; // SandBox.MapScene; read its Scene without referencing SandBox
            return wrapper?.GetType().GetProperty("Scene")?.GetValue(wrapper) as Scene;
        }

        private void Apply()
        {
            var scene = MapScene();
            if (scene == null) return; // not ready yet; try again next tick
            _applied = true;
            int fortresses = 0;
            try
            {
                foreach (var pair in Fortresses)
                    if (SwapFortress(scene, pair.Key, pair.Value)) fortresses++;
                ModLog.Info($"map visuals: {fortresses}/{Fortresses.Count} fortresses now dwarf");
                int villages = Villages.Count(id => TintVillage(scene, id));
                ModLog.Info($"map visuals: {villages}/{Villages.Length} villages tinted ash black");
            }
            catch (System.Exception e)
            {
                ModLog.Error("map visuals failed: " + e.Message);
            }
        }

        private static bool SwapFortress(Scene scene, string settlementId, string prefabName)
        {
            var settlement = scene.GetCampaignEntityWithName(settlementId);
            if (settlement == null) { ModLog.Info("map visuals: no entity " + settlementId); return false; }
            var orcVisuals = settlement.GetChildren().FirstOrDefault(c => c.Name == "visuals_root");
            if (orcVisuals == null) { ModLog.Info("map visuals: " + settlementId + " has no visuals_root"); return false; }

            var dwarf = GameEntity.Instantiate(scene, prefabName, settlement.GetGlobalFrame(), false, ""); // no script callbacks: models only
            if (dwarf == null) { ModLog.Info("map visuals: prefab " + prefabName + " not found"); return false; }
            orcVisuals.SetVisibilityExcludeParents(false);
            // Keep only the dwarf models: the prefab's own gate, siege, banner and circle entities stay hidden.
            foreach (var child in dwarf.GetChildren().ToList())
            {
                if (child.Name == "visuals_root") Tint(child);
                else child.SetVisibilityExcludeParents(false);
            }
            return true;
        }


        private static bool TintVillage(Scene scene, string settlementId)
        {
            var village = scene.GetCampaignEntityWithName(settlementId);
            if (village == null) { ModLog.Info("map visuals: no entity " + settlementId); return false; }
            // TOR's orc villages have their huts right under the settlement, no visuals_root as the towns do (its map scene,
            // log 2026-12-25: 0/8 tinted)
            var huts = village.GetChildren().Where(c => c.Name.StartsWith("tor_cm_orc_hut", System.StringComparison.Ordinal)).ToList();
            if (huts.Count == 0) { ModLog.Info("map visuals: " + settlementId + " has no orc huts"); return false; }
            foreach (var hut in huts) Tint(hut);
            return true;
        }

        private const string MorkIdolMesh = "cm_greenskins_shrine_mork_001";
        private const float NearShrine = 6f; // map units; TOR's scene puts the idol on the settlement's spot

        private static string Meshes(GameEntity entity)
        {
            var names = new List<string>();
            for (int i = 0; i < entity.MultiMeshComponentCount; i++) names.Add(entity.GetMetaMesh(i)?.GetName() ?? "?");
            return string.Join("+", names);
        }

        /// <summary>
        /// The entity drawing the Mork idol at the shrine. Two lookups by its editor name failed in game, and so did a
        /// search of the scene's entities for the idol mesh ("0 Mork idols", 2026-12-02): the engine may fold plain
        /// decoration into the map's static geometry at load, or create the settlement visuals after our first tick.
        /// So: the scene's entities near the shrine (logged when verbose), then a ray straight down onto the idol's
        /// collider (bo_sphere_collider, raycast only), and the caller retries on later ticks.
        /// </summary>
        private static GameEntity FindMorkIdol(Scene scene, bool verbose)
        {
            var settlement = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(HashutShrine);
            if (settlement == null) return null;
            var at = settlement.GetPosition2D;
            var entities = new List<GameEntity>();
            scene.GetEntities(ref entities);
            GameEntity best = null;
            float bestDistance = float.MaxValue;
            var near = new List<string>();
            int morks = 0;
            foreach (var entity in entities)
            {
                var meshes = Meshes(entity);
                if (meshes.Contains("mork") || (entity.Name ?? "").Contains("mork")) morks++;
                var distance = entity.GlobalPosition.AsVec2.Distance(at);
                if (distance > NearShrine) continue;
                if (near.Count < 12) near.Add((entity.Name ?? "") + "[" + meshes + "]@" + distance.ToString("0.0"));
                if (meshes.Contains(MorkIdolMesh) && distance < bestDistance) { best = entity; bestDistance = distance; }
            }
            if (verbose)
                ModLog.Info("map visuals: shrine search: " + entities.Count + " entities (" + scene.RootEntityCount + " roots), "
                            + morks + " with mork in name or mesh; near " + HashutShrine + ": " + (near.Count == 0 ? "none" : string.Join(", ", near)));
            if (best != null) return best;

            var top = new Vec3(at.x, at.y, 500f);
            var bottom = new Vec3(at.x, at.y, -100f);
            if (scene.RayCastForClosestEntityOrTerrain(top, bottom, out float hitDistance, out WeakGameEntity hit, 0.3f, BodyFlags.None)
                && hit.IsValid)
            {
                var entity = GameEntity.CreateFromWeakEntity(hit);
                var meshes = Meshes(entity);
                if (verbose) ModLog.Info("map visuals: ray down onto " + HashutShrine + " hit " + entity.Name + " [" + meshes + "] at height " + (500f - hitDistance).ToString("0.0"));
                if (meshes.Contains(MorkIdolMesh)) return entity;
            }
            else if (verbose) ModLog.Info("map visuals: ray down onto " + HashutShrine + " hit no entity");
            return null;
        }

        private static bool SwapShrine(Scene scene, bool verbose)
        {
            var shrine = scene.GetCampaignEntityWithName(HashutShrine) ?? FindMorkIdol(scene, verbose);
            if (shrine == null) return false;
            var model = MetaMesh.GetCopy(GrimnirShrineMesh, false, true);
            if (model == null) { ModLog.Info("map visuals: meta mesh " + GrimnirShrineMesh + " not found"); return false; }
            var old = new List<MetaMesh>();
            for (int i = 0; i < shrine.MultiMeshComponentCount; i++) old.Add(shrine.GetMetaMesh(i));
            foreach (var metaMesh in old) if (metaMesh != null) shrine.RemoveMultiMesh(metaMesh);
            var frame = MatrixFrame.Identity;
            frame.Scale(new Vec3(GrimnirShrineScale, GrimnirShrineScale, GrimnirShrineScale));
            frame.origin = new Vec3(0f, 0f, -GrimnirShrineDrop);
            model.Frame = frame;
            shrine.AddMultiMesh(model, true);
            Tint(shrine, DarkGrey);
            return true;
        }

        private static void Tint(GameEntity entity) => Tint(entity, AshBlack);

        private static void Tint(GameEntity entity, uint colour)
        {
            for (int i = 0; i < entity.MultiMeshComponentCount; i++)
            {
                var metaMesh = entity.GetMetaMesh(i);
                if (metaMesh == null) continue;
                for (int m = 0; m < metaMesh.MeshCount; m++)
                {
                    var mesh = metaMesh.GetMeshAtIndex(m);
                    if (mesh != null) mesh.Color = colour;
                }
            }
            foreach (var child in entity.GetChildren()) Tint(child, colour);
        }
    }
}
