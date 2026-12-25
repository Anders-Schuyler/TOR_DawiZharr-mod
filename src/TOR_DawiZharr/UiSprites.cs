// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.IO;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.ModuleManager;
using TaleWorlds.TwoDimension;

namespace TOR_DawiZharr
{
    /// <summary>
    /// UI icons from plain PNG files in GUI/dz_icons. Gauntlet sprites normally come from sprite sheets packed with the
    /// Modding Kit; for a few icons it is simpler to load each PNG as an engine texture and add a sprite for it to the
    /// game's sprite list (UIResourceManager.SpriteData.Sprites), where everything that looks sprites up by name finds
    /// it: TOR's map bar (TORMapBarSpriteWidget), tooltips and rich text (&lt;img src="..."&gt;). Registered once the UI
    /// exists (OnBeforeInitialModuleScreenSetAsRoot). Checked against Bannerlord v1.3.15. Save the PNGs as RGBA: the
    /// career pictures saved as 3-channel RGB showed with red and blue swapped (blue Taskmaster, seen 2026-12-02).
    /// Icons: Blackshard (tools/oneoff/render_blackshard_icon.py); the culture's character creation banner and
    /// layered picture, Anders's art cut to size (tools/oneoff/cut_culture_images.py, 2026-12-05; the Blender
    /// placeholders before it). The culture stage widget
    /// (CharacterCreationCultureVisualBrushWidget) asks for "CharacterCreation\Culture\&lt;culture id&gt;" and _1 to _4
    /// (layer 4 at the back) and shows blank_culture when they are missing; sizes as TOR's empire sprites. TOR
    /// replaces the big picture's layers with its own brushes (TorCulture.Banner.Layer.1 to 4 in TOR_Core's
    /// TorBrushes.xml, used by its CharacterCreationCultureStage prefab), which pick the sprite by a style named
    /// after the culture id and know only TOR's cultures: our picture stayed blank (seen 2026-12-02) until
    /// CultureLayerStyles added a dawi_zharr style to each. The four
    /// career illustrations, 500x280 like TOR's: AI images Anders generated from docs/ART_PROMPTS.md (2026-12-02),
    /// cropped from the originals in art/careers (docs/ASSETS.md).
    /// </summary>
    internal static class UiSprites
    {
        public const string BlackshardSmall = "dz_blackshard_icon_45";  // TOR's resource icon sizes: 45 and 100 px
        public const string BlackshardLarge = "dz_blackshard_icon_100";
        private const string Folder = "GUI/dz_icons";
        private const string Culture = @"CharacterCreation\Culture\" + CultureGaps.CultureId;
        public const string CareerIllustrations = @"CareerSystem\Illustrations\";

        // sprite name, file in GUI/dz_icons, width, height
        private static readonly (string Name, string File, int Width, int Height)[] All =
        {
            (BlackshardSmall, "dz_blackshard_icon_45", 45, 45),
            (BlackshardLarge, "dz_blackshard_icon_100", 100, 100),
            (Culture, "dz_culture_banner", 358, 660),
            (Culture + "_1", "dz_culture_visual_1", 952, 876),
            (Culture + "_2", "dz_culture_visual_2", 952, 876),
            (Culture + "_3", "dz_culture_visual_3", 952, 876),
            (Culture + "_4", "dz_culture_visual_4", 952, 876),
            // career screen illustrations, by career id (Careers.CareerIllustration borrows TOR art if one fails)
            (CareerIllustrations + Careers.DawiZharrCareers.SeneschalId, "dz_career_seneschal", 500, 280),
            (CareerIllustrations + Careers.DawiZharrCareers.HellforgeEngineerId, "dz_career_engineer", 500, 280),
            (CareerIllustrations + Careers.DawiZharrCareers.DaemonsmithId, "dz_career_daemonsmith", 500, 280),
            (CareerIllustrations + Careers.DawiZharrCareers.TaskmasterId, "dz_career_taskmaster", 500, 280),
        };

        // Lore of Hashut spell icons and Killing Fire's (256x256) and the lore's symbol card (184x117), Anders 2026-12-14 (prompts in
        // docs/ART_PROMPTS.md). Each name stands in for the TOR sprite the spell borrowed until its PNG is in
        // GUI/dz_icons, so the spells can point at their own names before the pictures exist.
        public const string LoreSymbol = "dz_lore_of_hashut_symbol";
        private static readonly (string Name, string Placeholder)[] SpellIcons =
        {
            ("dz_spell_burning_wrath_icon", "boltofashqy_icon"),
            ("dz_spell_dark_subjugation_icon", "powerofdarkness_icon"),
            ("dz_spell_ash_storm_icon", "flamingstorm_icon"),
            ("dz_spell_curse_of_hashut_icon", "sear_icon"),
            ("dz_spell_flames_of_azgorh_icon", "fireball_icon"),
            ("dz_spell_hell_hammer_icon", "burninghead_icon"),
            ("dz_spell_obsidian_skin_icon", "meteriorironclad_icon"),
            ("dz_spell_hashuts_fury_icon", "swordsofrhuin_icon"),
            ("dz_career_killing_fire_icon", "cascadingfirecloak_icon"),  // the Daemonsmith's career ability
        };

        // The emblems a player can choose for the own clan (dz_banner_icons.xml, tools/oneoff/add_player_emblems.py)
        private static readonly int[] Emblems = { 17661, 17662, 17663, 17664, 17666, 17667, 17668, 17669, 17670, 17671, 17672, 17673 };

        public static bool Has(string name) => UIResourceManager.SpriteData?.SpriteExists(name) == true;

        // Register runs each time the main menu comes back. Each icon is loaded once per session and its engine
        // texture kept here: a texture loaded again replaced the sprite and left the old one to the garbage
        // collector, whose finalizer can release a native texture the engine no longer holds (access violation in
        // NativeObject.Finalize while a save loaded, 2026-12-20).
        private static readonly System.Collections.Generic.Dictionary<string, TaleWorlds.Engine.Texture> Loaded =
            new System.Collections.Generic.Dictionary<string, TaleWorlds.Engine.Texture>();

        public static void Register()
        {
            var folder = ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + Folder;
            int added = 0;
            foreach (var (name, file, width, height) in All)
            {
                try
                {
                    if (Has(name)) { added++; continue; }
                    if (!File.Exists(Path.Combine(folder, file + ".png"))) { ModLog.Error("missing icon " + Folder + "/" + file + ".png"); continue; }
                    var engineTexture = TaleWorlds.Engine.Texture.LoadTextureFromPath(file + ".png", folder);
                    if (engineTexture == null) { ModLog.Error("could not load icon " + name); continue; }
                    Loaded[name] = engineTexture;
                    engineTexture.PreloadTexture(true); // a file texture may report size 0 until it has streamed in
                    var texture = new TaleWorlds.TwoDimension.Texture(new EngineTexture(engineTexture));
                    UIResourceManager.SpriteData.Sprites[name] = new FileSprite(name, texture, width, height);
                    added++;
                }
                catch (Exception e)
                {
                    ModLog.Error("could not register icon " + name + ": " + e.Message);
                }
            }
            ModLog.Info("ui icons: " + added + "/" + All.Length + " registered");
            // the banner editor's button of an icon is the sprite named like the icon's id (BannerIconVM); without one it is empty
            int emblems = 0;
            foreach (int icon in Emblems) emblems += Load(folder, icon.ToString(), "dz_emblem_" + icon, 128, 128, "BlankWhiteSquare_9") ? 1 : 0;
            ModLog.Info("banner editor: " + emblems + "/" + Emblems.Length + " emblem pictures");
            int own = 0;
            foreach (var (name, placeholder) in SpellIcons)
                own += Load(folder, name, name, 256, 256, placeholder) ? 1 : 0;
            own += Load(folder, LoreSymbol, LoreSymbol, 184, 117, "firemagic_symbol") ? 1 : 0;
            ModLog.Info("Hashut icons: " + own + "/" + (SpellIcons.Length + 1) + " drawn for us, the rest TOR's placeholders");
            CultureLayerStyles();
            CultureButton();
        }

        /// <summary>
        /// Registers name from file.png in GUI/dz_icons if it is there (true); otherwise lets name show the placeholder
        /// TOR sprite (false), so nothing shows blank while a picture is missing.
        /// </summary>
        private static bool Load(string folder, string name, string file, int width, int height, string placeholder)
        {
            try
            {
                if (Loaded.ContainsKey(name) && Has(name)) return true; // registered earlier this session
                if (File.Exists(Path.Combine(folder, file + ".png")))
                {
                    var engineTexture = TaleWorlds.Engine.Texture.LoadTextureFromPath(file + ".png", folder);
                    if (engineTexture != null)
                    {
                        Loaded[name] = engineTexture;
                        engineTexture.PreloadTexture(true);
                        var texture = new TaleWorlds.TwoDimension.Texture(new EngineTexture(engineTexture));
                        UIResourceManager.SpriteData.Sprites[name] = new FileSprite(name, texture, width, height);
                        return true;
                    }
                    ModLog.Error("could not load icon " + name + "; using " + placeholder);
                }
            }
            catch (Exception e)
            {
                ModLog.Error("could not register icon " + name + ": " + e.Message + "; using " + placeholder);
            }
            var stand_in = UIResourceManager.SpriteData?.GetSprite(placeholder);
            if (stand_in != null) UIResourceManager.SpriteData.Sprites[name] = stand_in;
            else ModLog.Error("placeholder sprite " + placeholder + " missing for " + name);
            return false;
        }

        /// <summary>Adds a dawi_zharr style, showing our layer sprite, to each of TOR's culture picture layer brushes.</summary>
        private static void CultureLayerStyles()
        {
            int added = 0;
            for (int layer = 1; layer <= 4; layer++)
            {
                try
                {
                    var brush = UIResourceManager.BrushFactory?.GetBrush("TorCulture.Banner.Layer." + layer);
                    var sprite = UIResourceManager.SpriteData?.GetSprite(Culture + "_" + layer);
                    if (brush == null || sprite == null) { ModLog.Error("culture picture layer " + layer + ": brush or sprite missing"); continue; }
                    if (brush.GetStyle(CultureGaps.CultureId) != null) { added++; continue; }
                    // DefaultStyle: a style falls back on it for every value it does not set (font colour and the
                    // like); without it the culture screen crashed in Style.get_FontColor when the widget cloned the
                    // brush (crashlog6, 2026-12-02). Styles read from XML get it from the loader.
                    var style = new TaleWorlds.GauntletUI.Style(brush.Layers)
                    {
                        Name = CultureGaps.CultureId,
                        DefaultStyle = brush.DefaultStyle,
                    };
                    style.DefaultLayer.Sprite = sprite;
                    brush.AddStyle(style);
                    added++;
                }
                catch (Exception e)
                {
                    ModLog.Error("culture picture layer " + layer + ": " + e.Message);
                }
            }
            ModLog.Info("culture picture: " + added + "/4 layer styles");
        }

        // the game's culture buttons (custom battle): MultiplayerLobbyClassFilterFactionItemButtonWidget takes the brush
        // <base>.<Culture id, first letter upper case>
        private const string ButtonBrush = "MPLobby.ClassFilter.FactionButton.";
        private const string ButtonSprite = "dz_culture_button";
        private static readonly string OurButton = ButtonBrush + char.ToUpper(CultureGaps.CultureId[0]) + CultureGaps.CultureId.Substring(1).ToLower();

        public static bool HasCultureButton() => UIResourceManager.BrushFactory?.GetBrush(OurButton) != null;

        /// <summary>
        /// Our culture's button for the custom battle screen (2026-12-22): a copy of the Aserai's with our bull's head. The
        /// brush factory has no way to add a brush, so it goes into its own dictionary; again if the factory reloads.
        /// </summary>
        private static void CultureButton()
        {
            try
            {
                if (HasCultureButton()) return;
                var factory = UIResourceManager.BrushFactory;
                Load(ModuleHelper.GetModuleFullPath(SubModule.ModuleId) + Folder, ButtonSprite, ButtonSprite, 128, 128,
                    @"StdAssets\FactionIcons\ButtonIcons\aserai");
                var brush = MakeCultureButton(factory, UIResourceManager.SpriteData?.GetSprite(ButtonSprite));
                if (brush == null) { ModLog.Error("culture button: the game's brush is missing"); return; }
                ModLog.Info("culture button: " + OurButton);
            }
            catch (Exception e)
            {
                ModLog.Error("culture button: " + e.Message);
            }
        }

        private static TaleWorlds.GauntletUI.Brush MakeCultureButton(TaleWorlds.GauntletUI.BrushFactory factory, Sprite sprite)
        {
            var like = factory?.GetBrush(ButtonBrush + "Aserai");
            if (like == null || sprite == null) return null;
            var brush = new TaleWorlds.GauntletUI.Brush();
            brush.FillFrom(like);
            brush.Name = OurButton;
            brush.DefaultLayer.Sprite = sprite;
            HarmonyLib.AccessTools.FieldRefAccess<TaleWorlds.GauntletUI.BrushFactory, System.Collections.Generic.Dictionary<string, TaleWorlds.GauntletUI.Brush>>(factory, "_brushes")[OurButton] = brush;
            return brush;
        }

        /// <summary>A sprite showing a whole texture (TaleWorlds' own sprites are parts of sprite sheets).</summary>
        private sealed class FileSprite : Sprite
        {
            private readonly TaleWorlds.TwoDimension.Texture _texture;

            public FileSprite(string name, TaleWorlds.TwoDimension.Texture texture, int width, int height)
                : base(name, width, height, new SpriteNinePatchParameters(0, 0, 0, 0))
            {
                _texture = texture;
            }

            public override TaleWorlds.TwoDimension.Texture Texture => _texture;
            public override Vec2 GetMinUvs() => new Vec2(0f, 0f);
            public override Vec2 GetMaxUvs() => new Vec2(1f, 1f);
        }
    }
}
