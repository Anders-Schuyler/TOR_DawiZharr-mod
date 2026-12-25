// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.Artillery;

namespace TOR_DawiZharr
{
    /// <summary>
    /// A gentler recoil for the Dreadquake Mortar (HANDOFF open issue 1, Anders 2026-12-15). TOR's field guns slide
    /// their body 0.6 m back along the barrel (DoSlideBack: frame.Advance(0.6f)) and bump it 0.2 m up for the first
    /// tenth of a second (UpdateRecoilEffect), which suits a cannon on wheels; on the mortar, which sits in a fixed
    /// cradle on its platform, it lifted the barrel out of its bearings. For the Dreadquake only (told apart by
    /// OurGuns.Of), the slide is SlideBack and the upward bump is gone: a short
    /// kick and settle. Other guns, ours and TOR's, recoil as TOR made them. Checked against TOR's
    /// ArtilleryRangedSiegeWeapon at 2af0872 (fields _body, _currentSlideBackFrameOrig, _currentSlideBackFrame,
    /// _currentRecoilTimer; methods DoSlideBack, UpdateRecoilEffect).
    /// </summary>
    internal static class MortarRecoil
    {
        private const float SlideBack = 0.12f;

        private static bool IsMortar(ArtilleryRangedSiegeWeapon gun) => OurGuns.Of(gun) == OurGuns.Dreadquake;

        // At game start, never while modules load (2026-12-17): patching runs ArtilleryRangedSiegeWeapon's static
        // constructor, whose ActionIndexCache.Create calls then ran before the game's actions existed, and every face
        // screen (character creation, barber) showed its character lying flat in bind pose, every race.
        [PatchAtGameStart]
        [HarmonyPatch(typeof(ArtilleryRangedSiegeWeapon), "DoSlideBack")]
        public static class SlidePatch
        {
            public static void Postfix(ArtilleryRangedSiegeWeapon __instance)
            {
                try
                {
                    if (!IsMortar(__instance)) return;
                    var tr = Traverse.Create(__instance);
                    var orig = tr.Field("_currentSlideBackFrameOrig").GetValue<MatrixFrame>();
                    tr.Field("_currentSlideBackFrame").SetValue(orig.Advance(SlideBack));
                }
                catch (Exception e)
                {
                    ModLog.Error("mortar recoil: slide: " + e.Message);
                }
            }
        }

        [PatchAtGameStart]
        [HarmonyPatch(typeof(ArtilleryRangedSiegeWeapon), "UpdateRecoilEffect")]
        public static class BumpPatch
        {
            // TOR's first phase lerps to the slide-back frame and adds the bump; redo the lerp without it
            public static void Postfix(ArtilleryRangedSiegeWeapon __instance)
            {
                try
                {
                    if (!IsMortar(__instance) || __instance.State != RangedSiegeWeapon.WeaponState.WaitingAfterShooting) return;
                    var tr = Traverse.Create(__instance);
                    float timer = tr.Field("_currentRecoilTimer").GetValue<float>();
                    if (timer >= __instance.RecoilDuration) return;
                    var body = tr.Field("_body").GetValue<SynchedMissionObject>();
                    if (body?.GameEntity == null) return;
                    var frame = MatrixFrame.Lerp(tr.Field("_currentSlideBackFrameOrig").GetValue<MatrixFrame>(),
                        tr.Field("_currentSlideBackFrame").GetValue<MatrixFrame>(), timer / __instance.RecoilDuration);
                    body.GameEntity.SetFrame(ref frame);
                }
                catch (Exception e)
                {
                    ModLog.Error("mortar recoil: bump: " + e.Message);
                }
            }
        }
    }
}
