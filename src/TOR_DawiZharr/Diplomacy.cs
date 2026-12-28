// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TOR_Core.Models;
using TOR_Core.Utilities;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Diplomacy (Anders 2026-12-06). TOR's diplomacy (TORDiplomacyModel, TORAllianceModel at 9df5442) already treats
    /// the Dawi-Zharr as Chaos: the Cult of Hashut has the Chaos pantheon and CultureGaps.ChaosPantheon maps the
    /// culture to it, so Order kingdoms score them as enemies, they cannot ally, and greenskins claim the Red Eye
    /// towns. What TOR lacks is the grudge between the Dawi and the Dawi-Zharr, since its list of lore rivalries
    /// (DiplomacyHelpers.GetLoreRivalryLevel) does not know our culture.
    /// Deliberately not added (Anders: "I'm not sure their strong enough to survive"): TOR's anti-Chaos war bonus,
    /// which only counts TOR's own Chaos culture, and its karak reclamation, which only counts karaks held by
    /// greenskins. Either would be a far heavier push on the Dawi-Zharr than the grudge.
    /// </summary>
    internal static class Diplomacy
    {
        // TOR's levels: 1.5 major (the War of the Beard, Ulric against Sigmar), 1.0 standard. The grudge between the
        // Dawi and their fallen kin is as old and as bitter as the War of the Beard.
        public const float GrudgeLevel = 1.5f;

        /// <summary>
        /// The Dawi and the Dawi-Zharr are lore rivals. TOR reads the level for war scoring (+5000 x level, more for
        /// brave lords), peace (-50 x level), alliances (-80 x level, and Chaos cannot ally anyway) and trade.
        /// </summary>
        [HarmonyPatch(typeof(DiplomacyHelpers), nameof(DiplomacyHelpers.GetLoreRivalryLevel))]
        internal static class DawiGrudge
        {
            // parameters by position (__0, __1), so a rename in TOR does not break the patch
            private static void Postfix(Kingdom __0, Kingdom __1, ref float __result)
            {
                var culture1 = __0?.Culture?.StringId;
                var culture2 = __1?.Culture?.StringId;
                if ((culture1 == TORConstants.Cultures.DAWI && culture2 == CultureGaps.CultureId) ||
                    (culture1 == CultureGaps.CultureId && culture2 == TORConstants.Cultures.DAWI))
                    __result = Math.Max(__result, GrudgeLevel);
            }
        }
    }

    /// <summary>
    /// Once the third hunt of the slave revolt is handed in, the Dawi Zharr realm and the Red Eye tribe do not go to war again
    /// (SlaveRevoltBehavior.BreakRedEye): TOR's score for declaring that war is pushed far below any vote. Parameters by position, so a rename in
    /// TOR does not break the patch. The player, in his own kingdom, decides for himself as before.
    /// </summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TOR_Core.Models.TORDiplomacyModel), nameof(TOR_Core.Models.TORDiplomacyModel.GetScoreOfDeclaringWar))]
    internal static class RedEyePeace
    {
        private static void Postfix(IFaction __0, IFaction __1, ref float __result)
        {
            if (SlaveRevoltBehavior.IsRedEyeAndRealm(__0, __1) && SlaveRevoltBehavior.RedEyeBroken()) __result = Math.Min(__result, -1000000f);
        }
    }

    /// <summary>
    /// Who may join whose battles (Anders 2026-12-06: "dawi-zharr should be able to help chaos & beastmen factions").
    /// TOR's TORReinforcementRestrictionModel lets each listed culture help only its friends (Chaos helps Chaos, the
    /// Dawi help the Empire and Bretonnia) and lets any culture it does not list join anyone, both ways. The
    /// Dawi-Zharr were unlisted, so an Empire lord could join a Dawi-Zharr battle and the Dawi-Zharr could join the
    /// Dawi's. Now they help only themselves, TOR's Chaos culture and the Beastmen, and of TOR's restricted cultures
    /// only Chaos may help them (Claude's call: TOR's Chaos would otherwise help no one but Chaos, and the alliance
    /// should work both ways; the Beastmen are unrestricted in TOR and can join anyone already).
    /// TOR looks the model up as the last of its type (GameModelsExtensions.GetReinforcementRestrictionModel), so this
    /// subclass, added after TOR's, replaces it.
    /// </summary>
    internal sealed class DawiZharrReinforcementModel : TORReinforcementRestrictionModel
    {
        protected override bool IsRestrictedCulture(string cultureId) =>
            cultureId == CultureGaps.CultureId || base.IsRestrictedCulture(cultureId);

        protected override bool CanCultureHelpCulture(string helperCultureId, string targetCultureId)
        {
            if (helperCultureId == CultureGaps.CultureId)
                return targetCultureId == CultureGaps.CultureId
                    || targetCultureId == TORConstants.Cultures.CHAOS
                    || targetCultureId == TORConstants.Cultures.BEASTMEN;
            if (targetCultureId == CultureGaps.CultureId)
                return helperCultureId == TORConstants.Cultures.CHAOS;
            return base.CanCultureHelpCulture(helperCultureId, targetCultureId);
        }
    }
}
