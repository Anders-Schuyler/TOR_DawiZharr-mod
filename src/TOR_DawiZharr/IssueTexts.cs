// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The notables' quests in a Dawi-Zharr voice (backlog 2026-12-12; Anders: "1 then 2", the second being "the
    /// notables' quest texts, starting with the five or six quests Dawi-Zharr notables give most often"). The game
    /// builds a quest's offer, title and rumour in C#, each a TextObject with a fixed text id ("{=p1buAbOQ}..."), so
    /// they cannot vary by conversation tag as town dialogue does (dz_dialogue_overrides.xml). When the quest's giver
    /// is of our culture, the getter's result is swapped for dz_issue_texts.xml's text of the same id
    /// ("dz_issue_p1buAbOQ"), with the original's variables copied over; a text we have no version of stays. Only the
    /// quest types below are patched, all kept by TOR (TORGameStarterHelper.AddVerifiedIssueBehaviors). The issue
    /// classes are the game's, but patching runs their static constructors, so this waits for the game start.
    /// </summary>
    [HarmonyPatch]
    [PatchAtGameStart]
    internal static class IssueTexts
    {
        private static readonly string[] Issues =
        {
            "HeadmanNeedsGrainIssueBehavior+HeadmanNeedsGrainIssue",
            "HeadmanVillageNeedsDraughtAnimalsIssueBehavior+HeadmanVillageNeedsDraughtAnimalsIssue",
            "VillageNeedsToolsIssueBehavior+VillageNeedsToolsIssue",
            "HeadmanNeedsToDeliverAHerdIssueBehavior+HeadmanNeedsToDeliverAHerdIssue",
            "NearbyBanditBaseIssueBehavior+NearbyBanditBaseIssue",
            "ExtortionByDesertersIssueBehavior+ExtortionByDesertersIssue",
            "GangLeaderNeedsToOffloadStolenGoodsIssueBehavior+GangLeaderNeedsToOffloadStolenGoodsIssue",
            // 2026-12-14: the rest of TOR's kept quests, notables' then lords'; the SandBox ones by full name
            "ArtisanCantSellProductsAtAFairPriceIssueBehavior+ArtisanCantSellProductsAtAFairPriceIssue",
            "ArtisanOverpricedGoodsIssueBehavior+ArtisanOverpricedGoodsIssue",
            "BettingFraudIssueBehavior+BettingFraudIssue",
            "LandLordTheArtOfTheTradeIssueBehavior+LandLordTheArtOfTheTradeIssue",
            "SandBox.Issues.FamilyFeudIssueBehavior+FamilyFeudIssue",
            "SandBox.Issues.NotableWantsDaughterFoundIssueBehavior+NotableWantsDaughterFoundIssue",
            "SandBox.Issues.ProdigalSonIssueBehavior+ProdigalSonIssue",
            "SandBox.Issues.RivalGangMovingInIssueBehavior+RivalGangMovingInIssue",
            "ArmyNeedsSuppliesIssueBehavior+ArmyNeedsSuppliesIssue",
            "LordNeedsHorsesIssueBehavior+LordNeedsHorsesIssue",
            "LordsNeedsTutorIssueBehavior+LordsNeedsTutorIssue",
            "LordWantsRivalCapturedIssueBehavior+LordWantsRivalCapturedIssue",
            "RaidAnEnemyTerritoryIssueBehavior+RaidAnEnemyTerritoryIssue",
            "ScoutEnemyGarrisonsIssueBehavior+ScoutEnemyGarrisonsIssue",
            "TheConquestOfSettlementIssueBehavior+TheConquestOfSettlementIssue",
        };

        private static readonly MethodInfo SetFromObject = AccessTools.Method(typeof(TextObject), "SetTextVariableFromObject");
        private static bool _loggedSwap, _loggedError;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            int found = 0;
            foreach (var name in Issues)
            {
                var type = AccessTools.TypeByName(name.Contains(".") ? name : "TaleWorlds.CampaignSystem.Issues." + name);
                if (type == null)
                {
                    ModLog.Error("quest texts: " + name + " not found");
                    continue;
                }
                // Every text the offer and the quest's own class ("...Issue" + "Quest") build in a property: the offer,
                // the giver's later lines, the lord's decree route, the journal entries (2026-12-14). A text we have no
                // version of stays the game's, so the player's own replies are left alone.
                foreach (var owner in new[] { type, AccessTools.TypeByName(type.FullName + "Quest") })
                {
                    if (owner == null) continue;
                    foreach (var prop in owner.GetProperties(AccessTools.allDeclared))
                    {
                        if (prop.PropertyType != typeof(TextObject) || prop.GetIndexParameters().Length > 0) continue;
                        var getter = prop.GetGetMethod(true);
                        if (getter == null || getter.IsAbstract || getter.IsStatic || getter.DeclaringType != owner) continue;
                        found++;
                        yield return getter;
                    }
                }
            }
            ModLog.Info("quest texts: " + found + " texts of " + Issues.Length + " quest types and their quests can speak Dawi Zharr");
        }

        /// <summary>Our version of a game text (dz_issue_texts.xml, "dz_issue_" + its id) with its variables copied
        /// over, or null when we have none.</summary>
        internal static TextObject Ours(TextObject text, out string id)
        {
            id = text?.GetID();
            if (text == null) return null;
            if (string.IsNullOrEmpty(id) && text.Value != null && text.Value.StartsWith("{="))
            {
                int end = text.Value.IndexOf('}');
                if (end > 2) id = text.Value.Substring(2, end - 2);
            }
            // A plain id, not "dz_issue.<id>": the game reads a dotted id as a variation of "dz_issue".
            if (string.IsNullOrEmpty(id) || !GameTexts.TryGetText("dz_issue_" + id, out var ours, null) || ours == null) return null;
            var swapped = ours.CopyTextObject();
            if (text.Attributes != null && SetFromObject != null)
                foreach (var pair in text.Attributes)
                    SetFromObject.Invoke(swapped, new[] { pair.Key, pair.Value });
            return swapped;
        }

        private static void Postfix(object __instance, ref TextObject __result)
        {
            try
            {
                var giver = (__instance as IssueBase)?.IssueOwner ?? (__instance as QuestBase)?.QuestGiver;
                if (__result == null || giver?.Culture?.StringId != CultureGaps.CultureId) return;
                var swapped = Ours(__result, out var id);
                if (swapped == null) return;
                __result = swapped;
                if (!_loggedSwap)
                {
                    _loggedSwap = true;
                    ModLog.Info("quest texts: " + __instance.GetType().Name + " given by " + giver.Name + " speaks Dawi Zharr (" + id + ")");
                }
            }
            catch (Exception e)
            {
                if (_loggedError) return;
                _loggedError = true;
                ModLog.Error("quest texts: " + e.Message);
            }
        }
    }

    /// <summary>
    /// The lines the quests' givers and the people in them speak, which the quests build inside SetDialogs as dialog
    /// flows rather than in properties (backlog item 9, Anders 2026-12-15). A quest registers each flow with itself as
    /// the related object (QuestBase.AddDialogs, and the quests' own AddDialogFlow calls), and a quest's flows belong
    /// to that one quest, so when its giver is of our culture each line's text, and each variation's, is swapped
    /// before the game turns the flow into sentences. The player's lines are left alone (ByPlayer). Same texts file
    /// and ids as IssueTexts.
    /// </summary>
    [HarmonyPatch(typeof(ConversationManager), nameof(ConversationManager.AddDialogFlow))]
    [PatchAtGameStart]
    internal static class QuestDialogueTexts
    {
        // DialogFlowLine is internal to the game: its fields through reflection.
        private static readonly Type LineType = AccessTools.TypeByName("TaleWorlds.CampaignSystem.DialogFlowLine");
        private static readonly FieldInfo LinesField = AccessTools.Field(typeof(DialogFlow), "Lines");
        private static readonly FieldInfo TextField = AccessTools.Field(LineType, "Text");
        private static readonly FieldInfo ByPlayerField = AccessTools.Field(LineType, "ByPlayer");
        private static readonly PropertyInfo VariationsProp = AccessTools.Property(LineType, "Variations");
        private static bool _loggedSwap, _loggedError;

        private static void Prefix(DialogFlow dialogFlow, object relatedObject)
        {
            try
            {
                var giver = (relatedObject as QuestBase)?.QuestGiver;
                if (dialogFlow == null || giver?.Culture?.StringId != CultureGaps.CultureId) return;
                int swapped = 0;
                if (!(LinesField?.GetValue(dialogFlow) is System.Collections.IEnumerable lines) || TextField == null) return;
                foreach (var line in lines)
                {
                    if (line == null || (ByPlayerField?.GetValue(line) as bool? ?? false)) continue;
                    var ours = IssueTexts.Ours(TextField.GetValue(line) as TextObject, out _);
                    if (ours != null) { TextField.SetValue(line, ours); swapped++; }
                    if (!(VariationsProp?.GetValue(line) is List<KeyValuePair<TextObject, List<GameTextManager.ChoiceTag>>> variations)) continue;
                    for (int i = 0; i < variations.Count; i++)
                    {
                        var v = IssueTexts.Ours(variations[i].Key, out _);
                        if (v == null) continue;
                        variations[i] = new KeyValuePair<TextObject, List<GameTextManager.ChoiceTag>>(v, variations[i].Value);
                        swapped++;
                    }
                }
                if (swapped > 0 && !_loggedSwap)
                {
                    _loggedSwap = true;
                    ModLog.Info("quest dialogue: " + relatedObject.GetType().Name + " given by " + giver.Name + ", " + swapped
                                + " lines in a Dawi Zharr voice");
                }
            }
            catch (Exception e)
            {
                if (_loggedError) return;
                _loggedError = true;
                ModLog.Error("quest dialogue: " + e.Message);
            }
        }
    }
}
