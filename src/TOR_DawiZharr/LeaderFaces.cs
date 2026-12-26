// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// The clan leaders' own faces (Anders 2026-12-22): each wears his own beard ("all three clan leaders should have
    /// their own custom beard"), and Zhatan the Black's hair and beard are grey-white, as on his concept sheet. Their
    /// faces are drawn at random between TOR's dwarf_old keys, hair colour included, so neither can be plain data.
    /// Runs when a campaign starts or loads, after the beard guard (DawiZharrRace.DwarfHeroesBehavior). Astragoth's beard
    /// is part of his walker's crown (AstragothWalker), so he has no line here. A beard is given only once dz_skins.xml
    /// has one with the leader's tag, which gen_dawi_zharr_race.py adds after the mesh is published. A leader the player
    /// plays keeps his face.
    /// Zhatan also has a broad face of his own (Anders 2026-12-22, in game: "zhatan's head and helmet are too narrow"): his
    /// was drawn narrow, and the game scales a helmet with the face under it (helmet_scaling_factor in dz_skins.xml), so
    /// his hat shrank by about a tenth as well. Drazhoath keeps the face he drew,
    /// but not the hair: under his helm only a hairstyle with covers shows, and some are shaved (Anders's picture, 2026-12-25).
    /// </summary>
    internal static class LeaderFaces
    {
        // hero, his beard's tag, his hair's tag (null: what he drew), whether his hair is grey-white
        private static readonly (string Hero, string BeardTag, string HairTag, bool GreyWhite)[] Faces =
        {
            ("tor_cd_lord_drazhoath", "DawiZharrDrazhoathBeard", "OldDwarfHair", false),
            ("tor_cd_lord_zhatan", "DawiZharrZhatanBeard", null, true),
        };
        private static readonly Vec3 GreyWhite = new Vec3(0.84f, 0.84f, 0.81f);

        // slider places 0 to 1, by the key's key_time_point in dz_skins.xml (as the face editor stores them)
        private static readonly (int Key, float Place)[] ZhatanShape =
        {
            (1, 1.0f),    // face width
            (13, 0.85f),  // temple width
            (4, 0.85f),   // face weight
            (6, 0.8f),    // cheekbone width
            (11, 0.9f),   // jaw line
        };
        private const float Step = 0.07f; // the key keeps a slider in sixteen steps

        public static void Apply()
        {
            int race = DawiZharrRace.Index;
            if (race <= 0) return;
            foreach (var own in Faces)
            {
                try
                {
                    var hero = Hero.FindFirst(h => h.StringId == own.Hero);
                    if (hero?.CharacterObject == null || hero == Hero.MainHero || hero.CharacterObject.Race != race) continue;
                    Fix(hero, race, own.BeardTag, own.HairTag, own.GreyWhite, own.Hero == "tor_cd_lord_zhatan" ? ZhatanShape : null);
                }
                catch (Exception e)
                {
                    ModLog.Error("leader faces: " + own.Hero + ": " + e.Message);
                }
            }
        }

        private static void Fix(Hero hero, int race, string beardTag, string hairTag, bool greyWhite, (int Key, float Place)[] shape)
        {
            var face = hero.BodyProperties;
            var p = FaceGenerationParams.Create();
            p.CurrentRace = race;
            p.CurrentGender = 0;
            p.CurrentAge = face.Age;
            MBBodyProperties.GetParamsFromKey(ref p, face, false, false);
            int beardWas = p.CurrentBeard;
            float hairWas = p.CurrentHairColorOffset;

            // slot 0 shows no beard in game (BlazingBeards.Drawn)
            var beards = MBBodyProperties.GetFacialIndicesByTag(race, 0, face.Age, beardTag)?.Where(b => b != 0).ToArray();
            if (beards != null && beards.Length > 0 && !beards.Contains(p.CurrentBeard)) p.CurrentBeard = beards[0];
            int styleWas = p.CurrentHair;
            if (hairTag != null)
            {
                var styles = MBBodyProperties.GetHairIndicesByTag(race, 0, face.Age, hairTag);
                if (styles != null && styles.Length > 0 && !styles.Contains(p.CurrentHair)) p.CurrentHair = styles[0];
            }
            if (greyWhite)
            {
                float? place = HairPlace(race, face.Age, GreyWhite);
                if (place.HasValue) p.CurrentHairColorOffset = place.Value;
            }
            string shapeWas = "";
            if (shape != null && shape.Any(s => Math.Abs(p.KeyWeights[s.Key] - s.Place) > Step))
            {
                shapeWas = ", face shape " + string.Join(" ", shape.Select(s => s.Key + ":" + p.KeyWeights[s.Key].ToString("0.00") + ">" + s.Place.ToString("0.00")));
                foreach (var s in shape) p.KeyWeights[s.Key] = s.Place;
            }
            if (p.CurrentBeard == beardWas && p.CurrentHair == styleWas && p.CurrentHairColorOffset == hairWas && shapeWas == "") return;

            var made = face;
            MBBodyProperties.ProduceNumericKeyWithParams(p, false, false, ref made);
            // the key keeps the colour in coarse steps: the same key means it was already set
            if (made.StaticProperties.Equals(face.StaticProperties)) return;
            hero.StaticBodyProperties = made.StaticProperties;
            ModLog.Info("leader faces: " + hero.StringId + " beard " + beardWas + " to " + p.CurrentBeard
                + ", hair " + styleWas + " to " + p.CurrentHair + ", hair colour " + hairWas.ToString("0.000") + " to " + p.CurrentHairColorOffset.ToString("0.000") + shapeWas);
        }

        /// <summary>
        /// Where on the race's list of hair colours the wanted colour lies, 0 to 1. The game counts the place as number
        /// over (count - 1) and blends between neighbours (the face editor, FaceGenVM.OnSelectHairColor). Between two
        /// equal answers the one amid like colours wins: beside a dark colour, a small error would show.
        /// </summary>
        private static float? HairPlace(int race, float age, Vec3 want)
        {
            var points = MBBodyProperties.GetHairColorGradientPoints(race, 0, (int)age);
            if (points == null || points.Count < 2) return null;
            var colours = points.Select(c => Color.FromUint(c)).Select(c => new Vec3(c.Red, c.Green, c.Blue)).ToArray();
            float best = float.MaxValue, place = 0f;
            for (int i = 0; i < colours.Length - 1; i++)
            {
                var step = colours[i + 1] - colours[i];
                for (int k = 0; k <= 20; k++)
                {
                    float score = (colours[i] + step * (k / 20f) - want).Length + 0.1f * step.Length;
                    if (score >= best) continue;
                    best = score;
                    place = (i + k / 20f) / (colours.Length - 1);
                }
            }
            return place;
        }
    }
}
