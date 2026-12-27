// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem.ViewModelCollection.Inventory;
using TaleWorlds.Core;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The inventory warns "No Saddle!" under any mount without a harness, with a tenth off its speed and turning named. An Iron Daemon
    /// has no saddle and takes none: the warning is hidden when the mount in the slot is one of our four machines (Anders 2026-12-26:
    /// "hide the saddle warning. I saw it previously when testing the iron daemon as a player mount"). No saddle item was made: it would
    /// need an unseen model of its own, and the machines' speed was set without one. Troops' machines never show the warning; this is
    /// for a hero who rides one (tests, a machine taken in battle).
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch]
    internal static class MachineSaddle
    {
        private static bool _missing, _failed, _told;

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(SPInventoryVM), "RefreshInformationValues");

        private static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            if (!_missing) ModLog.Error("machine saddle: the inventory's RefreshInformationValues is gone, the No Saddle warning shows under the machines");
            _missing = true;
            return false;
        }

        private static void Postfix(SPInventoryVM __instance)
        {
            try
            {
                if (__instance == null || !__instance.NoSaddleWarned) return;
                // by name: SPItemVM's base class lies in an assembly this project does not reference
                object slot = AccessTools.Property(typeof(SPInventoryVM), "CharacterMountSlot")?.GetValue(__instance);
                object held = slot == null ? null : AccessTools.Field(slot.GetType(), "ItemRosterElement")?.GetValue(slot);   // a field of ItemVM
                var mount = held is ItemRosterElement element ? element.EquipmentElement.Item : null;
                if (!IronDaemonMissionLogic.IsMachineItem(mount)) return;
                __instance.NoSaddleWarned = false;
                if (_told) return;
                _told = true;
                ModLog.Info("machine saddle: No Saddle warning hidden for the " + mount.Name);
            }
            catch (Exception e)
            {
                if (!_failed) ModLog.Error("machine saddle: " + e.Message);
                _failed = true;
            }
        }
    }
}
