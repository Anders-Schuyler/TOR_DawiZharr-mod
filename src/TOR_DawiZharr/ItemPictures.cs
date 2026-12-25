// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.MountAndBlade.View.Tableaus.Thumbnails;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Our dwarfs' and hobgoblins' clothes were cut off in the inventory's item pictures (Anders 2026-12-24). The game takes the
    /// pictures of helmets, body armour and shoulder pieces with a fixed camera set to a man's height, and a dwarf's piece hangs
    /// lower. For our items (tor_cd_) of these three kinds the camera moves up or down to the middle of the piece, and back when
    /// the piece is larger than the picture. Nothing changes for a piece that fits already.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(ItemThumbnailCache), "GetItemPoseAndCamera")]
    internal static class ItemPictures
    {
        private const float Aspect = 256f / 120f; // the picture's width to its height (ItemThumbnailCache)
        private const float Margin = 1.1f;
        private static bool _told;
        private static int _moved;

        // __0 item, __2 camera, __3 the item's place in the picture's scene
        private static void Postfix(ItemObject __0, ref Camera __2, ref MatrixFrame __3)
        {
            try
            {
                if (__0 == null || __2 == null || !__0.StringId.StartsWith("tor_cd_", StringComparison.Ordinal)) return;
                if (__0.Type != ItemObject.ItemTypeEnum.HeadArmor && __0.Type != ItemObject.ItemTypeEnum.Cape
                    && __0.Type != ItemObject.ItemTypeEnum.BodyArmor) return;
                var mesh = new ItemRosterElement(__0).GetItemMeshForInventory();
                if (mesh == null || mesh.MeshCount == 0) return;
                var low = new Vec3(1e6f, 1e6f, 1e6f);
                var high = new Vec3(-1e6f, -1e6f, -1e6f);
                for (int i = 0; i < mesh.MeshCount; i++)
                {
                    var part = mesh.GetMeshAtIndex(i);
                    if (part == null) continue;
                    low = Vec3.Vec3Min(low, part.GetBoundingBoxMin());
                    high = Vec3.Vec3Max(high, part.GetBoundingBoxMax());
                }
                var size = high - low;
                if (size.x <= 0f || size.y <= 0f || size.z <= 0f || size.Length > 10f) return; // no box to go by

                // the box as the camera sees it: s to the right, f up, u back toward the camera
                var frame = __2.Frame;
                var centre = __3.TransformToParent((low + high) * 0.5f);
                Vec3 x = __3.rotation.s * (size.x / 2f), y = __3.rotation.f * (size.y / 2f), z = __3.rotation.u * (size.z / 2f);
                float Half(Vec3 axis) => Math.Abs(Vec3.DotProduct(x, axis)) + Math.Abs(Vec3.DotProduct(y, axis)) + Math.Abs(Vec3.DotProduct(z, axis));
                float across = Half(frame.rotation.s), up = Half(frame.rotation.f), deep = Half(frame.rotation.u);
                var toCentre = centre - frame.origin;
                float side = Vec3.DotProduct(toCentre, frame.rotation.s), rise = Vec3.DotProduct(toCentre, frame.rotation.f);
                float distance = -Vec3.DotProduct(toCentre, frame.rotation.u);
                float tan = (float)Math.Tan(__2.GetFovVertical() / 2f);
                if (float.IsNaN(tan) || tan < 0.05f || tan > 1.5f || distance <= 0f) return; // not the camera this was written for
                float seen = tan * (distance - deep); // half the height in the picture at the piece's near side
                if (Math.Abs(rise) + up <= seen && Math.Abs(side) + across <= seen * Aspect) return;

                float needed = Math.Max(up, across / Aspect) * Margin / tan + deep;
                frame.origin += frame.rotation.s * side + frame.rotation.f * rise + frame.rotation.u * Math.Max(0f, needed - distance);
                __2.Frame = frame;
                if (_moved++ == 0) ModLog.Info("item pictures: camera moved for " + __0.StringId + ", " + rise.ToString("0.00") + " up, from " + distance.ToString("0.00") + " to " + Math.Max(distance, needed).ToString("0.00"));
            }
            catch (Exception e)
            {
                if (!_told) ModLog.Error("item pictures: " + e.Message);
                _told = true;
            }
        }
    }
}
