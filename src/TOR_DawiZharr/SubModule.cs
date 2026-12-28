// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Entry point. TOR_Core loads first (SubModule.xml dependency), so by the time OnSubModuleLoad runs here TOR has
    /// already read its own custom XMLs and ours can be merged on top.
    /// </summary>
    public class SubModule : MBSubModuleBase
    {
        public const string ModuleId = "TOR_DawiZharr";
        private const string HarmonyId = "mod.harmony.tor_dawizharr";
        private static Harmony _harmony;
        private static readonly System.Collections.Generic.List<System.Type> Deferred = new();

        // Debug switch (2026-12-17, the face screen bug): patch classes named in <module>/dz_skip_patches.txt, one per
        // line (class name or full name, '*' for all, '#' starts a comment), are left unpatched. No file, no effect.
        private static System.Collections.Generic.HashSet<string> _skip;

        private static bool Skipped(System.Type type)
        {
            if (_skip == null)
            {
                _skip = new System.Collections.Generic.HashSet<string>();
                try
                {
                    var file = System.IO.Path.Combine(TaleWorlds.ModuleManager.ModuleHelper.GetModuleFullPath(ModuleId), "dz_skip_patches.txt");
                    if (System.IO.File.Exists(file))
                        foreach (var line in System.IO.File.ReadAllLines(file))
                        {
                            var s = line.Split('#')[0].Trim();
                            if (s.Length > 0) _skip.Add(s);
                        }
                    if (_skip.Count > 0) ModLog.Info("Harmony: debug skip list: " + string.Join(", ", _skip));
                }
                catch (System.Exception e)
                {
                    ModLog.Error("Harmony: skip list: " + e.Message);
                }
            }
            if (_skip.Count == 0) return false;
            bool skip = _skip.Contains("*") || _skip.Contains(type.Name) || _skip.Contains(type.FullName)
                || (type.DeclaringType != null && (_skip.Contains(type.DeclaringType.Name) || _skip.Contains(type.DeclaringType.Name + "." + type.Name)));
            if (skip) ModLog.Info("Harmony: skipped " + type.FullName + " (debug skip list)");
            return skip;
        }

        private static bool Patch(System.Type type)
        {
            if (Skipped(type)) return false;
            try
            {
                _harmony.CreateClassProcessor(type).Patch();
                return true;
            }
            catch (System.Exception e)
            {
                ModLog.Error("Harmony patch " + type.FullName + " failed: " + (e.InnerException?.Message ?? e.Message));
                return false;
            }
        }

        /// <summary>
        /// One step of the loader. Whatever it throws (a constructor, a static initialiser, a type that TOR or the game no longer
        /// has) costs that step only, not the ones after it. The step must be a lambda that creates its object itself: the
        /// runtime looks a lambda's types up when it runs, so inside this try. The compiler hands its text over for the log.
        /// </summary>
        private static void Try(System.Action step, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(step))] string text = "")
        {
            try
            {
                step();
            }
            catch (System.Exception e)
            {
                var cause = e.GetBaseException();
                ModLog.Error(StepName(text) + " left out: " + cause.GetType().Name + ": " + cause.Message);
            }
        }

        /// <summary>"() => starter.AddBehavior(new EdictsBehavior())" as "EdictsBehavior", "() => Daemonbinding.LoadTraits()" as "Daemonbinding.LoadTraits".</summary>
        private static string StepName(string text)
        {
            int start = text.LastIndexOf("new ", System.StringComparison.Ordinal);
            start = start >= 0 ? start + 4 : text.IndexOf("=>", System.StringComparison.Ordinal) + 2;
            int end = text.IndexOf('(', start);
            return (end > start ? text.Substring(start, end - start) : text).Trim();
        }

        /// <summary>
        /// Patch classes marked [PatchAtGameStart], once, after TOR_Core's own OnGameStart (TOR loads first, so its
        /// models exist and their static constructors have run by now).
        /// </summary>
        public override void OnGameInitializationFinished(Game game)
        {
            base.OnGameInitializationFinished(game);
            if (Deferred.Count == 0) return;
            int patched = Deferred.Count(Patch);
            ModLog.Info("Harmony: " + patched + " of " + Deferred.Count + " game-start patch classes applied");
            Deferred.Clear();
        }

        /// <summary>
        /// The first line of ours in every log: which build of the mod ran on which game and TOR, so an attached crash
        /// log names its versions (crash reports: github.com/Anders-Schuyler/TOR_DawiZharr-issues, 2026-12-18).
        /// </summary>
        private static void LogVersions()
        {
            try
            {
                string V(string id) => TaleWorlds.ModuleManager.ModuleHelper.GetModuleInfo(id)?.Version.ToString() ?? "absent";
                ModLog.Info("version " + V(ModuleId) + " (assets " + V("TOR_DawiZharr_Assets") + "), game " + V("Native")
                            + ", TOR_Core " + V("TOR_Core") + ", TOR_Armory " + V("TOR_Armory"));
            }
            catch (System.Exception e) { ModLog.Info("version: unknown (" + e.Message + ")"); }
        }

        private static (string Wanted, string Found)? _torMismatch;

        /// <summary>
        /// Compares the TOR_Core installed with the one this build was made for: the DependentVersion in our SubModule.xml, so
        /// there is one place to raise. The change set, a fourth number the game fills in itself, does not count (ApplicationVersion's ==).
        /// TOR's DLL says 1.0.0.0 in every version, so its SubModule.xml is all there is to compare; a TOR changed under the same
        /// number is left to the patches' own checks (e.g. BlackshardIron.NoBurden).
        /// </summary>
        private static void CheckTorVersion()
        {
            try
            {
                var installed = TaleWorlds.ModuleManager.ModuleHelper.GetModuleInfo("TOR_Core");
                var ours = TaleWorlds.ModuleManager.ModuleHelper.GetModuleInfo(ModuleId);
                if (installed == null || ours == null) return;
                var wanted = ours.DependedModules.Where(m => m.ModuleId == "TOR_Core").Select(m => m.Version).DefaultIfEmpty(ApplicationVersion.Empty).First();
                if (wanted == ApplicationVersion.Empty || wanted == installed.Version) return;
                ModLog.Info("version: built for TOR_Core " + wanted + ", found " + installed.Version);
                string Short(ApplicationVersion v) => v.Major + "." + v.Minor + "." + v.Revision;
                _torMismatch = (Short(wanted), Short(installed.Version));
            }
            catch (System.Exception e) { ModLog.Info("version: not compared (" + e.Message + ")"); }
        }

        /// <summary>The message about another TOR version, once, when the main menu stands (or the map, if the game went straight there).</summary>
        private static void ShowTorMismatch()
        {
            if (_torMismatch == null || TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive || InformationManager.IsAnyInquiryActive()) return;
            if (!(GameStateManager.Current?.ActiveState is InitialState or TaleWorlds.CampaignSystem.GameState.MapState)) return;
            var (wanted, found) = _torMismatch.Value;
            _torMismatch = null;
            var text = new TextObject("{=dz_tor_mismatch}This version of the Dawi Zharr mod was made for The Old Realms {WANTED}, but {FOUND} is installed. Some of its features may be off or not work as they should. Look for an update of the mod, or install The Old Realms {WANTED}, before you go on with a campaign.");
            text.SetTextVariable("WANTED", wanted);
            text.SetTextVariable("FOUND", found);
            InformationManager.ShowInquiry(new InquiryData(new TextObject("{=dz_tor_mismatch_title}The Old Realms - Dawi Zharr").ToString(), text.ToString(),
                true, false, new TextObject("{=dz_forge_reward_ok}Done").ToString(), "", null, null));
        }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            DzSettings.Touch(); // reads the settings file now, so that its log line stands at the top
            LogVersions();
            CheckTorVersion();
            // One patch class at a time: Harmony's PatchAll stops at the first failure, and a single bad patch
            // (TOR's character creation constructor, 2026-12-01) once switched off every hook after it.
            _harmony = new Harmony(HarmonyId);
            int patched = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(SubModule).Assembly))
            {
                bool atGameStart;
                try
                {
                    // reading the attributes throws when one of them names a class (typeof) that TOR or the game no longer has
                    if (!type.GetCustomAttributes(typeof(HarmonyAttribute), false).Any()) continue;
                    atGameStart = type.GetCustomAttributes(typeof(PatchAtGameStartAttribute), false).Any();
                }
                catch (System.Exception e)
                {
                    ModLog.Error("Harmony patch " + type.FullName + " failed: " + e.Message);
                    continue;
                }
                if (atGameStart)
                {
                    Deferred.Add(type);
                    continue;
                }
                if (Patch(type)) patched++;
            }
            ModLog.Info("Harmony: " + patched + " patch classes applied, " + Deferred.Count + " wait for the game start");
            Try(() => TorDataMerge.LoadItemProperties());
            Try(() => BlackshardIron.Load());
            Try(() => Spells.LoreOfHashut.Load());
            Try(() => Holdings.HearthScaling.Register());
            Try(() => Daemonbinding.LoadTraits()); // after TOR loaded its item traits
            Try(() => SlaveForges.Register());
            Try(() => CultureFlavour.ShieldPatterns.Register()); // after TOR loaded its own patterns
            Try(() => CultureFlavour.Regiment.Register()); // after TOR loaded its regiments
        }

        protected override void InitializeGameStarter(Game game, IGameStarter starterObject)
        {
            base.InitializeGameStarter(game, starterObject);
            if (game.GameType is Campaign && starterObject is CampaignGameStarter starter)
            {
                Try(() => starter.AddBehavior(new TaskmasterBehavior()));
                // 2026-12-27 (Anders, design review 3.1 and 3.2): the weekly Tower tribute is gone (the Iron Tithe Edict does the same), and so is the mine gang:
                // slaves handed back at the Forge are the town's labour, and it is they who meet the Mine Quota Edict (TaskmasterBehavior.TradeDone).
                Try(() => starter.AddBehavior(new AiBlackshardBehavior())); // AI and companion parties pay Blackshard to promote
                Try(() => starter.AddBehavior(new RebelArmiesBehavior())); // slave armies for risings against Dawi-Zharr clans
                Try(() => starter.AddBehavior(new SkillFloorsBehavior())); // lords and wanderers: some Athletics, Gunpowder, One-Handed
                Try(() => starter.AddBehavior(new Careers.CareerTierSyncBehavior())); // career tiers open without the career screen
                Try(() => starter.AddBehavior(new Careers.SorcerersCurseBehavior())); // Daemonsmith: the curse of stone, kept between battles
                Try(() => starter.AddBehavior(new SlaveRevoltBehavior())); // Standing and the slave revolt quest line (docs/UNLOCKS.md)
                Try(() => starter.AddBehavior(new HellForgeConvoyBehavior()));
                Try(() => starter.AddBehavior(new ForgeRestockBehavior())); // AI lords buy Black Orcs and engineers in their towns
                Try(() => starter.AddBehavior(new DawiZharrMapVisuals()));
                Try(() => starter.AddBehavior(new DawiZharrArtilleryBehavior()));
                Try(() => starter.AddBehavior(new DaemonsmithTrainerBehavior()));
                Try(() => starter.AddBehavior(new DawiZharrMinesBehavior())); // extra iron and wolves from Dawi-Zharr villages
                Try(() => starter.AddBehavior(new PrisonerTitheBehavior())); // prisoners sold in Dawi-Zharr towns raise their labour
                Try(() => starter.AddBehavior(new EdictsBehavior())); // the Tower's seasonal demands on the player's clan
                Try(() => starter.AddBehavior(new SacrificeBehavior())); // prisoners burned to Hashut for devotion and blessings
                Try(() => starter.AddBehavior(new EscapesBehavior())); // Black Orcs and slaves escape at low morale; hobgoblins hold them
                Try(() => starter.AddBehavior(new SlaveRaidsBehavior())); // "round up captives" at a village (SlaveRaids.cs)
                Try(() => starter.AddBehavior(new LedgerBehavior())); // Hashut's Ledger at the Forge
                Try(() => starter.AddBehavior(new SlaveRiskBehavior())); // restless slaves in Dawi-Zharr towns: loyalty and risings
                Try(() => starter.AddBehavior(new TributariesBehavior())); // greenskin kingdoms paying tribute send slaves and Black Orcs
                Try(() => starter.AddBehavior(new KeptCampsBehavior())); // orc raider camps 66 and 67 in our lands, always filled
                Try(() => starter.AddModel(new DawiZharrReinforcementModel())); // who joins whose battles; replaces TOR's
                Try(() => starter.AddBehavior(new ClanLeaderSetupBehavior())); // Drazhoath's K'daai
                Try(() => starter.AddBehavior(new MachineCampaignBehavior())); // Iron Daemons: the clan leaders' first, places, who may hold one
                Try(() => starter.AddBehavior(new ZharrNaggrundBehavior())); // the kingdom outlives its fiefs; the Tower resupplies it
                Try(() => starter.AddBehavior(new DawiZharrRace.DwarfHeroesBehavior())); // our heroes' beards, the clan leaders' own faces
            }
        }

        public override void BeginGameStart(Game game)
        {
            base.BeginGameStart(game);
            if (game.GameType is Campaign)
            {
                Try(() => TorDataMerge.LoadReligions()); // TOR registers the Religion type for campaigns only
                Try(() => Careers.DawiZharrCareers.Register()); // after TOR built its careers (its BeginGameStart runs first)
            }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);
            Try(() => mission.AddMissionBehavior(new DawiZharrShellMissionLogic())); // Dreadquake Shell and Deathshrieker Rocket blasts
            Try(() => mission.AddMissionBehavior(new PlacedGunsMissionLogic())); // our three guns: the loaded shot shown, chimney smoke, Guns to the Front
            Try(() => mission.AddMissionBehavior(new EscapeFlightLogic())); // a beaten side's Black Orcs and slaves break first
            Try(() => mission.AddMissionBehavior(new DeckCrewMissionLogic())); // crew climb onto our guns' decks
            Try(() => mission.AddMissionBehavior(new CrewStrengthMissionLogic())); // our guns reload at full speed only with a full crew
            Try(() => mission.AddMissionBehavior(new GunCrewPosesMissionLogic())); // work poses for our guns' waiting and support crew
            Try(() => mission.AddMissionBehavior(new GunSlaveMissionLogic())); // Orc Gun-Slaves load our guns, never fire them
            Try(() => mission.AddMissionBehavior(new AimGuideMissionLogic())); // the player gunner sees where the shot will land
            Try(() => mission.AddMissionBehavior(new PlayerGunnerViewMissionLogic())); // the player can aim and fire a gun he mans
            Try(() => { if (IronDaemonMissionLogic.Fits(mission)) mission.AddMissionBehavior(new IronDaemonMissionLogic()); }); // the Iron Daemon and the Daemon's Tongue: hull, crew, guns, driver
            Try(() => mission.AddMissionBehavior(new AstragothWalker.WalkerLogMissionLogic())); // Astragoth's walker: his size and speed to the log
            Try(() => mission.AddMissionBehavior(new WalkerEffectsMissionLogic())); // and his smoke, footfalls and steam
            Try(() => { if (IronDaemonMissionLogic.Published) mission.AddMissionBehavior(new MachineSlotsMissionLogic()); }); // Iron Daemons take the guns' places
            Try(() => mission.AddMissionBehavior(new Careers.KillingFirePassiveCharge())); // Daemonsmith: Killing Fire refills over time
            Try(() => mission.AddMissionBehavior(new Careers.CareerKeystoneMissionLogic())); // Iron Will head start, Avatar of Hashut eruption
            Try(() => mission.AddMissionBehavior(new Careers.SorcerersCurseMissionLogic())); // Daemonsmith: each spell costs hitpoints and speed
            Try(() => mission.AddMissionBehavior(new KdaaiMissionLogic())); // K'daai Fireborn: flames
            Try(() => mission.AddMissionBehavior(new BullCentaurLegsMissionLogic())); // Bull Centaurs: four legs, weapons in their hands
            Try(() => mission.AddMissionBehavior(new BullCentaurTrampleMissionLogic())); // and the men they run down
            Try(() => mission.AddMissionBehavior(new SiegeBreachMissionLogic())); // Bull Centaurs and K'daai go on through a fallen gate
            Try(() => mission.AddMissionBehavior(new FireArrowsMissionLogic())); // hobgoblin bowmen: burning arrows
            Try(() => mission.AddMissionBehavior(new RegimentsMissionLogic())); // Granite Guard: Suppressed!, Dig in!; Immortals: Undying Will
            Try(() => mission.AddMissionBehavior(new BannerAurasMissionLogic())); // standards: Lammasu's Beard ward and magic resistance, Molten Bull fire
            Try(() => mission.AddMissionBehavior(new MalignAuthorityMissionLogic())); // greenskins +8 morale near Contempt troops
            Try(() => mission.AddMissionBehavior(new LeaderWardsMissionLogic())); // clan leaders: fire and missile wards
            Try(() => mission.AddMissionBehavior(new LeaderAbilitiesMissionLogic())); // clan leaders: Killing Fire (Astragoth, Drazhoath), Boundless Cruelty and Sadistic Snare (Zhatan)
            Try(() => mission.AddMissionBehavior(new LeaderWargearMissionLogic())); // clan leaders' unique wargear: abilities, Hellshard ward, Runeshield immunity
            Try(() => mission.AddMissionBehavior(new FlamethrowerMissionLogic())); // Kiln's Breath, Astragoth's flamethrower on his left arm
            Try(() => mission.AddMissionBehavior(new EncourageMissionLogic())); // Astragoth and Drazhoath: morale for troops near them
            Try(() => mission.AddMissionBehavior(new GlowingArmourMissionLogic())); // molten helmet: glow strength if the editor left none
            if (Campaign.Current != null)
            {
                Try(() => mission.AddMissionBehavior(new ForgeHallSpotMissionLogic())); // the Taskmaster in the middle of the Forge
                Try(() => mission.AddMissionBehavior(new DarkStoneMissionLogic())); // black stone in our fiefs' dwarf scenes
            }
        }

        protected override void OnApplicationTick(float dt)
        {
            TaskmasterBehavior.ShowPendingReward();
            ModLog.ShowInPlay();
            ShowTorMismatch();
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            Try(() => UiSprites.Register()); // the UI exists from here on
            Try(() => BannerIcons.FixMaterial()); // alpha settings of our banner material, before any banner is drawn
            Try(() => UntintedBeardParts.Apply()); // tusks and braid bands keep their colour whatever the hair colour
            Try(() => HobgoblinCloth.Apply()); // the hobgoblins' cloth is lit in the shade
            ModLog.ShowPending();
        }
    }

    /// <summary>
    /// Marks a Harmony patch class that must wait for a game to start. Patching a method makes Harmony run its class's
    /// static constructor; some of TOR's classes read game texts there (TORCustomResourceModel: GameTexts.FindText),
    /// which do not exist while modules load. The constructor then fails, the runtime remembers the failure, and
    /// TOR's own OnGameStart crashes on it (crashlog8, 2026-12-07: "The type initializer for
    /// 'TOR_Core.Models.TORCustomResourceModel' threw an exception").
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Class)]
    internal sealed class PatchAtGameStartAttribute : System.Attribute
    {
    }

    /// <summary>
    /// Writes to the game's rgl log, and keeps errors to show on screen: in full once the main menu is up (messages cannot be
    /// displayed during OnSubModuleLoad), or as one short line each as soon as a campaign or a battle runs.
    /// A fault in a patch that runs on every hit would write thousands of lines (design review 2026-12-24), so a kind of error,
    /// the place it is logged from and its text up to the first colon, is written in full once (up to TextsPerKind times when
    /// its message differs) and then only counted: a line at 10, 100, 1000 and so on. Any thread may call this.
    /// </summary>
    internal static class ModLog
    {
        private const int MaxPending = 20;
        private const int KindsPerPlace = 200;   // names of heroes and items stand in some texts; past this a place's new kinds count as one
        private const int TextsPerKind = 5;
        private const int LinesInPlay = 5;

        private sealed class Kind
        {
            public long Count;
            public readonly System.Collections.Generic.HashSet<string> Texts = new();
        }

        private static readonly object Lock = new();
        private static readonly System.Collections.Generic.Dictionary<string, Kind> Kinds = new();
        private static readonly System.Collections.Generic.Dictionary<string, int> KindsAt = new();   // place -> its kinds so far
        private static readonly System.Collections.Generic.HashSet<string> Told = new();
        private static readonly System.Collections.Generic.List<(string What, string Message)> Pending = new();

        public static void Info(string message)
        {
            Debug.Print("[TOR_DawiZharr] " + message);
        }

        public static void Error(string message, [System.Runtime.CompilerServices.CallerFilePath] string file = "",
            [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            message ??= "";
            var what = What(message);
            var place = " (" + System.IO.Path.GetFileName(file) + ":" + line + "): ";
            string print = null;
            lock (Lock)
            {
                KindsAt.TryGetValue(place, out int kinds);
                bool full = kinds >= KindsPerPlace && !Kinds.ContainsKey(place + what);
                var key = full ? place : place + what;
                if (!Kinds.TryGetValue(key, out var kind))
                {
                    Kinds[key] = kind = new Kind();
                    KindsAt[place] = kinds + 1;
                }
                kind.Count++;
                if (kind.Texts.Count < TextsPerKind && kind.Texts.Add(message)) print = message;
                else if (IsPowerOfTen(kind.Count)) print = what + place + kind.Count + " times by now";
                if (!full && Pending.Count < MaxPending && Told.Add(what)) Pending.Add((what, message));
            }
            if (print != null) Debug.Print("[TOR_DawiZharr] [error] " + print);
        }

        private static string What(string message)
        {
            int colon = message.IndexOf(": ", System.StringComparison.Ordinal);
            var what = colon > 0 ? message.Substring(0, colon) : message;
            return what.Length > 100 ? what.Substring(0, 100) + "..." : what;
        }

        private static bool IsPowerOfTen(long n)
        {
            while (n >= 10 && n % 10 == 0) n /= 10;
            return n == 1;
        }

        private static (string What, string Message)[] TakePending()
        {
            lock (Lock)
            {
                var taken = Pending.ToArray();
                Pending.Clear();
                return taken;
            }
        }

        /// <summary>At the main menu: the messages in full.</summary>
        public static void ShowPending()
        {
            foreach (var (_, message) in TakePending())
            {
                InformationManager.DisplayMessage(new InformationMessage("TOR Dawi Zharr: " + message, Colors.Red));
            }
        }

        /// <summary>Every frame: the first error of each kind as a short line, once the map or a battle is on screen.</summary>
        public static void ShowInPlay()
        {
            if (Pending.Count == 0 || TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive) return;
            if (Mission.Current != null
                    ? Mission.Current.CurrentState != Mission.State.Continuing
                    : !(Game.Current?.GameStateManager?.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)) return;
            var taken = TakePending();
            foreach (var (what, _) in taken.Take(LinesInPlay))
                Say(new TextObject("{=dz_error_in_play}Dawi Zharr mod: something went wrong ({WHAT}). The game's log has the details.").SetTextVariable("WHAT", what));
            if (taken.Length > LinesInPlay)
                Say(new TextObject("{=dz_error_in_play_more}Dawi Zharr mod: {COUNT} more faults like this, all in the game's log.").SetTextVariable("COUNT", taken.Length - LinesInPlay));
        }

        private static void Say(TextObject text) => InformationManager.DisplayMessage(new InformationMessage(text.ToString(), Colors.Red));
    }
}
