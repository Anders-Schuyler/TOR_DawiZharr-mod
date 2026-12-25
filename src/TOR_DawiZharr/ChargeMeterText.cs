// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TOR_Core.AbilitySystem;
using TOR_Core.Utilities;

namespace TOR_DawiZharr
{
    /// <summary>
    /// TOR's career ability HUD prints the charge in the message log every time its whole percentage changes
    /// (CareerAbilityHUD_VM.ChargeLevel setter: TORCommon.Say(level + "%")), so a charging meter fills the log. This
    /// prints it only when the meter reaches a new multiple of 5% (Anders 2026-12-04: "only show every 5%"), as that
    /// multiple. The bar itself still updates on every change. Applies to every career, TOR's too. For our own career
    /// abilities (ids DZ...) the bar also waits for the cooldown and reaches 100% only when the ability can be used
    /// (2026-12-24); TOR's careers keep their bar. Checked against
    /// TOR_Core's development branch for v1.3.15 (setter, private _chargeLevel, public OnPropertyChangedWithValue).
    /// </summary>
    [HarmonyPatch(typeof(CareerAbilityHUD_VM), nameof(CareerAbilityHUD_VM.ChargeLevel), MethodType.Setter)]
    internal static class ChargeMeterText
    {
        private const int Step = 5;

        private static bool Prefix(CareerAbilityHUD_VM __instance, int value, ref int ____chargeLevel)
        {
            value = CapByCooldown(__instance.CareerAbility, value);
            if (value == ____chargeLevel) return false;
            bool newStep = value / Step != ____chargeLevel / Step;
            ____chargeLevel = value;
            if (newStep) TORCommon.Say(value / Step * Step + "%");
            __instance.OnPropertyChangedWithValue(value, nameof(CareerAbilityHUD_VM.ChargeLevel));
            return false;
        }

        private static int CapByCooldown(CareerAbility ability, int value)
        {
            if (ability?.Template == null || !ability.StringID.StartsWith("DZ", StringComparison.Ordinal)) return value;
            int left = ability.GetCoolDownLeft();
            if (left <= 0) return value;
            int total = Math.Max(1, ability.Template.CoolDown + 1); // TOR adds 0.8 s and rounds up
            return Math.Min(value, Math.Max(0, 99 * (total - left) / total));
        }
    }
}
