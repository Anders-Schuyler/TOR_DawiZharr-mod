// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using Helpers;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using TOR_Core.AbilitySystem;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Phase 6, artillery for AI Dawi-Zharr lords (known issue 1; Anders 2026-12-02: "start on Dawi-Zharr artillery").
    /// TOR gives AI lords guns only in battle, by culture (AbilityComponent's constructor: Empire a Great Cannon and two
    /// Mortars, Bretonnia trebuchets, Dawi one Dwarf Cannon; checked at TOR 9df5442 and on the installed v1.3.15 DLL),
    /// and only to lords with the CanPlaceArtillery attribute; between battles those lords hire 2 crew at a time, up
    /// to 10 (TORAIRecruitmentCampaignBehavior, Empire and Dawi only). The Dawi-Zharr fell through all of it.
    /// Here: the six lords of the Warhost of Zharr (whose engines rumble with bound daemons), and since 2026-12-06 the
    /// three clan leaders with guns of their own (LeaderGuns), have CanPlaceArtillery
    /// (dz_extendedunitproperties.xml; granted at load to a lord of theirs who lacks it); in a field battle (TOR
    /// disables deployable artillery in sieges) such a lord gets the placement abilities of a Deathshrieker and two Magma Cannons (Anders
    /// 2026-12-24: "Dawi Zharr artillery should be by far the most powerful"; with one he fell below an Empire lord),
    /// the clan leaders better ones; of the Dreadquake Mortars only Astragoth starts with one, the others may buy the Forge's
    /// (DawiZharrArtilleryBehavior.LordBuys); and on entering a town or castle of their own culture they hire Infernal Engineer
    /// Adepts (CrewII) two at a time, as TOR's lords do. The player keeps TOR's rules (guns as items, Engineering).
    /// The Dreadquake Mortar and the Deathshrieker lob at 45 degrees or more (Anders 2026-12-02; the generator's notes say
    /// how). All three guns are models of our own, in Prefabs/dz_artillery.xml (tools/oneoff/gen_artillery_prefabs.py); the
    /// blasts are DawiZharrShellMissionLogic below.
    /// </summary>
    internal static class DawiZharrArtillery
    {
        public const string GunnerClanId = "dawi_zharr_clan_2"; // The Warhost of Zharr
        public const string Attribute = "CanPlaceArtillery";
        public const string CrewId = "tor_cd_infernal_engineer_adept";
        public const int CrewPerVisit = 2;
        public const int MaxCrew = 13; // the largest set, Zhatan's with a Dreadquake he bought (CrewStrength.cs); TOR's lords: 10
        // ability template (the item's prefab) -> charges per battle
        public static readonly (string Ability, int Charges)[] Guns =
        {
            (OurGuns.Deathshrieker.Ability, 1),
            (OurGuns.Magma.Ability, 2),
        };

        // The clan leaders' own guns (Anders 2026-12-24: "Astragoth & Drazhoath should have better artillery than the standard warhost lord",
        // "potentially only astragoth should start with the dreadquake"); Zhatan leads the artillery clan and has the most. Sums: docs/BALANCE.md.
        // The commanders of custom battles have all three guns. The AI sets the first gun of its list down first, so with few men the strongest has a crew.
        public const string Zhatan = "tor_cd_lord_zhatan";
        public static readonly Dictionary<string, (string Ability, int Charges)[]> LeaderGuns = new()
        {
            [Zhatan] = new[] { (OurGuns.Deathshrieker.Ability, 2), (OurGuns.Magma.Ability, 2) },
            ["tor_cd_lord_khezdrak"] = new[] { (OurGuns.Dreadquake.Ability, 1), (OurGuns.Deathshrieker.Ability, 1), (OurGuns.Magma.Ability, 1) }, // Astragoth
            ["tor_cd_lord_drazhoath"] = new[] { (OurGuns.Deathshrieker.Ability, 2), (OurGuns.Magma.Ability, 1) },
            [AstragothWalker.Commander] = new[] { (OurGuns.Dreadquake.Ability, 1), (OurGuns.Deathshrieker.Ability, 1), (OurGuns.Magma.Ability, 1) },
            ["tor_cd_custombattle_sorcerer"] = new[] { (OurGuns.Dreadquake.Ability, 1), (OurGuns.Deathshrieker.Ability, 1), (OurGuns.Magma.Ability, 1) },
            ["tor_cd_custombattle_overlord"] = new[] { (OurGuns.Dreadquake.Ability, 1), (OurGuns.Deathshrieker.Ability, 1), (OurGuns.Magma.Ability, 1) },
        };

        // The orc bands of the slave revolt (The Iron Gang, The Red Fist) drag off a Magma Cannon from the foundry, and their
        // leader places it if he has the CanPlaceArtillery attribute and the band its crew (Orc Gun-Slaves, ArtilleryCrew;
        // Anders 2026-12-06; RevoltPart.Cannons, SlaveRevolt.cs).

        public static IEnumerable<(string Ability, int Charges)> GunsFor(string characterId) =>
            GunsFor(characterId, DawiZharrArtilleryBehavior.HasBought(characterId));

        /// <summary>His guns. A Dreadquake he bought leads them in place of another gun: a clan leader's Magma Cannon, any other lord's
        /// Deathshrieker, or he would come out above Drazhoath and level with Astragoth.</summary>
        internal static IEnumerable<(string Ability, int Charges)> GunsFor(string characterId, bool bought)
        {
            bool leader = LeaderGuns.TryGetValue(characterId ?? "", out var guns);
            if (!leader) guns = Guns;
            if (!bought) return guns;
            var given = leader ? OurGuns.Magma : OurGuns.Deathshrieker;
            return new[] { (OurGuns.Dreadquake.Ability, 1) }
                .Concat(guns.Select(g => (g.Ability, g.Ability == given.Ability ? g.Charges - 1 : g.Charges)).Where(g => g.Item2 > 0));
        }

        /// <summary>War machine places his guns take: two for the Dreadquake, one for the others.</summary>
        public static int PlacesFor(string characterId) => PlacesOf(GunsFor(characterId));

        internal static int PlacesOf(IEnumerable<(string Ability, int Charges)> guns) => guns.Sum(g => g.Charges * (OurGuns.OfAbility(g.Ability)?.Places ?? 1));

        public static bool IsGunnerLord(Hero hero) =>
            hero != null && hero.IsLord && hero.IsAlive && !hero.IsChild && hero != Hero.MainHero
            && (hero.Clan?.StringId == GunnerClanId || LeaderGuns.ContainsKey(hero.StringId));
    }

    /// <summary>The Dawi-Zharr guns for an AI gunner lord, added after TOR's constructor built its abilities.</summary>
    [HarmonyPatch(typeof(AbilityComponent), MethodType.Constructor, new[] { typeof(Agent) })]
    internal static class DawiZharrArtilleryAbilities
    {
        private static readonly AccessTools.FieldRef<AbilityComponent, List<Ability>> Known =
            AccessTools.FieldRefAccess<AbilityComponent, List<Ability>>("_knownAbilitySystem");

        private static readonly AccessTools.FieldRef<AbilityComponent, Ability> Current =
            AccessTools.FieldRefAccess<AbilityComponent, Ability>("_currentAbility");

        private static int AddGuns(AbilityComponent component, Agent agent, IEnumerable<(string Ability, int Charges)> guns)
        {
            var known = Known(component);
            var onStart = AccessTools.MethodDelegate<Ability.OnCastStartHandler>(
                AccessTools.Method(typeof(AbilityComponent), "OnCastStart"), component);
            var onComplete = AccessTools.MethodDelegate<Ability.OnCastCompleteHandler>(
                AccessTools.Method(typeof(AbilityComponent), "OnCastComplete"), component);
            int added = 0;
            foreach (var (name, charges) in guns)
            {
                if (known.Any(a => a.StringID == name)) continue;
                if (!(AbilityFactory.CreateNew(name, agent) is ItemBoundAbility gun)) continue;
                gun.OnCastStart += onStart;
                gun.OnCastComplete += onComplete;
                gun.SetChargeNum(charges);
                known.Add(gun);
                added++;
            }
            if (added > 0 && Current(component) == null) Current(component) = known[0];
            return added;
        }

        private static void Postfix(AbilityComponent __instance, Agent agent)
        {
            try
            {
                if (agent?.Character == null || Mission.Current == null || Mission.Current.IsSiegeBattle) return;
                if (!agent.GetAttributes().Contains(DawiZharrArtillery.Attribute)) return;
                if (Game.Current.GameType is Campaign)
                {
                    var hero = agent.GetHero();
                    if (hero == null || hero == Hero.MainHero) return; // the player places guns from the inventory
                    int cannons = DzSlaveRevoltQuest.CannonsFor(hero);
                    if (cannons > 0)
                    {
                        if (AddGuns(__instance, agent, new[] { (OurGuns.Magma.Ability, cannons) }) > 0)
                            ModLog.Info("artillery: " + hero.Name + " drags the stolen Dawi Zharr Cannon into battle");
                        return;
                    }
                }
                if (agent.Character.Culture?.StringId != CultureGaps.CultureId) return;
                int added = AddGuns(__instance, agent, DawiZharrArtillery.GunsFor(agent.Character.StringId));
                if (added > 0) ModLog.Info("artillery: " + agent.Character.StringId + " brings " + added + " guns");
            }
            catch (System.Exception e)
            {
                ModLog.Error("artillery abilities: " + e.Message);
            }
        }
    }

    /// <summary>
    /// Blasts of the Dawi-Zharr shells, following TOR's FirearmsMissionLogic (9df5442): on a missile turning invisible,
    /// the shooter's missile is looked up and damage is spread by distance, full at the centre and nothing at the edge; the great
    /// guns' falls faster than TOR's (Falloff).
    /// TOR's own blasts skip our shells because their ids have no "cannonball" or "trollhammer_torpedo".
    /// Dreadquake Shell: 10 paces and 260 (9 and 220 until 2026-12-24; TOR's cannonball: 6 and 125), two explosion effects at once for a
    /// bigger look; everyone within 15 paces, friend or foe and horses too, moves 40% slower for 5 s (Anders 2026-12-03; 2026-12-23:
    /// "dreadquake should be the most powerful, its speed reduction effect should be larger than its damage blast").
    /// Deathshrieker Rocket: 8 paces and 180, a fire burst, enemies in the blast burning (6 a second for 6 s),
    /// and its shriek costs enemies within 14 paces 15 morale. The guns' blast damage, like TOR's, spares no one; the
    /// hand bombs and pistol shells below hurt only the thrower's enemies (systems review 2026-12-10). The two bombs' items also
    /// carry AffectsAreaBig: the game's own area hit (Mission.MissileAreaDamageCallback, 2.8 m), which spares only the thrower,
    /// as TOR's own grenades do (kept so, Anders 2026-12-24; docs/BALANCE.md).
    /// Magma Shot (2026-12-23): 7 paces and 150, a wide fire burst, enemies in the blast burning 5 s.
    /// Hand weapons since 2026-12-07 (Anders): the Ironsworn's Naptha Bomb (3.5 paces, 50, a fire burst, enemies
    /// burning 4 s; it had no blast to see) and the Darkflare pistols' shell (4 paces, 90, burning 3 s). The Blazing
    /// Beards' Blazing Bomb (2026-12-09) is a weaker Naptha Bomb: 2.5 paces, 30, burning 2 s. A shell from
    /// the Infernal Darkflare or the Ashfall Darkflare also leaves the enemies in its blast taking 25% or 40% more
    /// fire damage for 2 s (Scorch, Anders 2026-12-07); the pistol is noted as it fires (OnAgentShootMissile). The Darkflare
    /// shell bursts at the exact point of its first contact (OnContact, OnMissileHit).
    /// </summary>
    internal sealed class DawiZharrShellMissionLogic : MissionLogic
    {
        private sealed class Shell
        {
            public string Id, Name, Sound, Burn, FlightSound, Slow;
            public string[] Effects;
            public float Radius, Variance = 0.25f, BurnSeconds, ShriekRadius, MoraleLoss, SlowSeconds, SlowRadius;
            public int Damage;
            public float Falloff = 1f; // power of the fall from the centre to the edge; TOR's is 1, an even one
            public float FireRing;   // > 0: four more fire bursts, this many paces out, for a wide fire blast
            public bool Glows;       // a fire light rides with it in flight
            public string Flight;    // a prefab put on it as it is fired: an item's own prefab is in the loader's hands too
            // hand weapons spare the thrower's side (systems review 2026-12-10); the guns' blasts spare no one, as TOR's
            public bool SparesFriends;
            // bursts at the very point of its first contact, whatever that is (the Darkflare shell, Anders 2026-12-24)
            public bool OnContact;
            // launcher item id -> (status effect, seconds) put on enemies in the blast before its damage and burning
            public Dictionary<string, (string Status, float Seconds)> Scorch;
        }

        public const string DreadquakeShellId = "tor_cd_weapon_ammo_dreadquake_shell";
        public const string DeathshriekerRocketId = "tor_cd_weapon_ammo_deathshrieker_rocket";
        public const string MagmaShotId = "tor_cd_weapon_ammo_magma_shot";
        public const string NapthaBombId = "tor_cd_naptha_bomb";
        public const string BlazingBombId = "tor_cd_blazing_bomb";
        public const string DarkflareShellId = "tor_cd_weapon_ammo_darkflare_shell";

        /// <summary>Blast radius of a shell item, for the aim guide (AimGuide.cs); null if it is not one of ours.</summary>
        internal static float? RadiusOf(string id) => Find(id)?.Radius;

        // by the start of the id: TOR's enchanting and our daemon binding make copies whose ids are the original's plus a number
        // (EnchantmentHelper.CreateEnchantedItem); no shell's id is the start of another's
        private static Shell Find(string id) => id == null ? null : Shells.FirstOrDefault(s => id.StartsWith(s.Id, System.StringComparison.Ordinal));
        internal static bool IsDarkflareShell(string id) => id != null && id.StartsWith(DarkflareShellId, System.StringComparison.Ordinal);

        // The three guns against TOR's (every cannonball: 125 over 6 paces, FirearmsMissionLogic). Anders 2026-12-24: "dawi zharr
        // artillery should be by far the most powerful artillery in TOR", paid for with a bigger crew (CrewStrength.cs). Before:
        // Dreadquake 220 over 9, Deathshrieker and Magma Cannon 130 over 7. An even fall over such a radius killed 4 to 26 times as many as
        // TOR's shot, so theirs is steeper (design review 2026-12-24, 2.1): deadly at the centre, wounds toward the edge. The Magma Cannon's
        // is the gentler, or its blast alone would do less than TOR's cannonball in all.
        private static readonly Shell[] Shells =
        {
            new Shell
            {
                Id = DreadquakeShellId, Name = "Dreadquake Shell", Radius = 10f, Damage = 260, Falloff = 2f, Sound = "mortar_explosion_1",
                FlightSound = "dz_dreadquake_rumble", Slow = "dz_dreadquake_slow", SlowSeconds = 5f, SlowRadius = 15f,
                Effects = new[] { "cannonball_explosion_7", "cannonball_explosion_8" },
            },
            new Shell
            {
                Id = DeathshriekerRocketId, Name = "Deathshrieker Rocket", Radius = 8f, Damage = 180, Falloff = 2f,
                Sound = "mortar_explosion_1", Effects = new[] { "cannonball_explosion_7", "psys_fireball_explosion_1" },
                Burn = "dz_deathshrieker_burn", BurnSeconds = 6f, ShriekRadius = 14f, MoraleLoss = 15f,
                FlightSound = "dz_deathshrieker_shriek",
            },
            // the Magma Cannon's fireball (Anders 2026-12-23: "yes" to 7 paces, 130, burning 5 s): the first of the three
            // guns' tiers, so no shriek (the Deathshrieker's) and no slowing (the Dreadquake's); the sound is TOR's Fireball's
            new Shell
            {
                Id = MagmaShotId, Name = "Magma Shot", Radius = 7f, Damage = 150, Falloff = 1.5f, Sound = "mortar_explosion_1",
                Effects = new[] { "cannonball_explosion_7", "psys_fireball_explosion_1" }, FireRing = 3.5f, Glows = true,
                Flight = "dz_magma_shot", // Anders 2026-12-28: "magma cannon reload ammo is too extreme fire vfx"
                Burn = "dz_deathshrieker_burn", BurnSeconds = 5f, FlightSound = "fireball",
            },
            new Shell
            {
                Id = NapthaBombId, Name = "Naptha Bomb", Radius = 3.5f, Damage = 50, SparesFriends = true, Sound = "mortar_explosion_1",
                Effects = new[] { "psys_fireball_explosion_1" }, Burn = "dz_deathshrieker_burn", BurnSeconds = 4f,
            },
            // the Blazing Beards' grenade (Anders 2026-12-09: "should not be as powerful as the ironsworn's")
            new Shell
            {
                Id = BlazingBombId, Name = "Blazing Bomb", Radius = 2.5f, Damage = 30, SparesFriends = true, Sound = "mortar_explosion_1",
                Effects = new[] { "psys_fireball_explosion_1" }, Burn = "dz_deathshrieker_burn", BurnSeconds = 2f,
            },
            new Shell
            {
                Id = DarkflareShellId, Name = "Darkflare Shell", Radius = 4f, Damage = 90, SparesFriends = true, OnContact = true, Sound = "mortar_explosion_1",
                Effects = new[] { "cannonball_explosion_8", "psys_fireball_explosion_1" },
                Burn = "dz_deathshrieker_burn", BurnSeconds = 3f,
                Scorch = new Dictionary<string, (string, float)>
                {
                    ["tor_cd_weapon_gun_darkflare_pistol_infernal"] = ("dz_darkflare_scorch", 2f),
                    ["tor_cd_weapon_gun_darkflare_pistol_ashfall"] = ("dz_ashfall_scorch", 2f),
                },
            },
        };

        // shooter agent index -> the item id of the weapon it last fired, for Shell.Scorch
        private readonly Dictionary<int, string> _lastLauncher = new Dictionary<int, string>();

        public override void OnAgentShootMissile(Agent shooterAgent, EquipmentIndex weaponIndex, TaleWorlds.Library.Vec3 position,
            TaleWorlds.Library.Vec3 velocity, TaleWorlds.Library.Mat3 orientation, bool hasRigidBody, int forcedMissileIndex)
        {
            base.OnAgentShootMissile(shooterAgent, weaponIndex, position, velocity, orientation, hasRigidBody, forcedMissileIndex);
            try
            {
                if (shooterAgent == null || weaponIndex < EquipmentIndex.WeaponItemBeginSlot || weaponIndex >= EquipmentIndex.NumAllWeaponSlots) return;
                var id = shooterAgent.Equipment[weaponIndex].Item?.StringId;
                if (id != null) _lastLauncher[shooterAgent.Index] = id;
            }
            catch (System.Exception e)
            {
                if (_logged.Add("launcher error")) ModLog.Error("artillery launcher: " + e.Message);
            }
        }

        private readonly HashSet<string> _logged = new HashSet<string>();

        // Flight sounds (Anders 2026-12-02: a shriek for the Deathshrieker, "a deeper bass-heavy sound" for the
        // Dreadquake): ModuleSounds/*.wav from tools/oneoff/make_artillery_sounds.py, registered in dz_sounds.xml. A 3D
        // sound starts with each of our missiles, follows it every tick and stops when it lands.
        private readonly Dictionary<Mission.Missile, TaleWorlds.Engine.SoundEvent> _flying = new Dictionary<Mission.Missile, TaleWorlds.Engine.SoundEvent>();
        private readonly HashSet<Mission.Missile> _seen = new HashSet<Mission.Missile>();
        private readonly List<Mission.Missile> _landed = new List<Mission.Missile>();

        public override void OnMissionTick(float dt)
        {
            if (_effects.Count > 0) RemoveSpentEffects(false);
            try
            {
                foreach (var missile in Mission.MissilesList)
                {
                    if (missile?.Entity == null || !_seen.Add(missile)) continue;
                    var shell = Find(missile.Weapon.Item?.StringId);
                    if (shell != null && shell.Glows) Glow(missile);
                    if (shell?.Flight != null) Dress(missile, shell);
                    if (shell?.FlightSound == null) continue;
                    var index = TaleWorlds.Engine.SoundEvent.GetEventIdFromString(shell.FlightSound);
                    if (index < 0)
                    {
                        if (_logged.Add("missing " + shell.FlightSound)) ModLog.Error("artillery: sound " + shell.FlightSound + " not found");
                        continue;
                    }
                    var sound = TaleWorlds.Engine.SoundEvent.CreateEvent(index, Mission.Scene);
                    sound.PlayInPosition(missile.Entity.GlobalPosition);
                    _flying[missile] = sound;
                    if (_logged.Add("flight " + shell.Id)) ModLog.Info("artillery: " + shell.Name + " flight sound playing");
                }
                var live = new HashSet<Mission.Missile>(Mission.MissilesList);
                _seen.IntersectWith(live); // arrows and bolts too; forget them once gone
                _burst.IntersectWith(live);
                if (_flying.Count == 0) return;
                foreach (var pair in _flying)
                {
                    if (live.Contains(pair.Key) && pair.Key.Entity != null) pair.Value.SetPosition(pair.Key.Entity.GlobalPosition);
                    else _landed.Add(pair.Key);
                }
                foreach (var missile in _landed)
                {
                    StopSound(_flying[missile]);
                    _flying.Remove(missile);
                }
                _landed.Clear();
            }
            catch (System.Exception e)
            {
                if (_logged.Add("flight error")) ModLog.Error("artillery flight sound: " + e.Message);
            }
        }

        // the shot as it looks in flight, over its plain model; it goes with the missile's entity
        private void Dress(Mission.Missile missile, Shell shell)
        {
            var look = TaleWorlds.Engine.GameEntity.Instantiate(Mission.Scene, shell.Flight, false);
            if (look == null)
            {
                if (_logged.Add("no " + shell.Flight)) ModLog.Error("artillery: prefab " + shell.Flight + " not found");
                return;
            }
            missile.Entity.AddChild(look, false);
            var frame = TaleWorlds.Library.MatrixFrame.Identity;
            look.SetFrame(ref frame);
            if (_logged.Add("dressed " + shell.Id)) ModLog.Info("artillery: " + shell.Name + " burns in flight only");
        }

        // the fire's light on the ground under a shot, as TOR gives its drakefire pistol's (FirearmsMissionLogic); the missile's
        // entity takes it along when it goes
        private static void Glow(Mission.Missile missile)
        {
            var light = TaleWorlds.Engine.Light.CreatePointLight(12f);
            light.Intensity = 120f;
            light.LightColor = new TaleWorlds.Library.Vec3(1f, 0.45f, 0.1f);
            light.SetLightFlicker(0.3f, 0.1f);
            light.Frame = TaleWorlds.Library.MatrixFrame.Identity;
            light.SetVisibility(true);
            missile.Entity.AddLight(light);
        }

        private static void StopSound(TaleWorlds.Engine.SoundEvent sound)
        {
            if (sound == null || !sound.IsValid) return;
            sound.Stop();
            sound.Release();
        }

        protected override void OnEndMission()
        {
            RemoveSpentEffects(true);
            foreach (var sound in _flying.Values) StopSound(sound);
            _flying.Clear();
            _seen.Clear();
            _burst.Clear();
            _lastLauncher.Clear();
        }

        public override void OnMissileCollisionReaction(Mission.MissileCollisionReaction collisionReaction,
            Agent attackerAgent, Agent attachedAgent, sbyte attachedBoneIndex)
        {
            base.OnMissileCollisionReaction(collisionReaction, attackerAgent, attachedAgent, attachedBoneIndex);
            _lastReaction = collisionReaction; // OnMissileHit follows for the same missile
        }

        private Mission.MissileCollisionReaction _lastReaction = Mission.MissileCollisionReaction.Invalid;
        private readonly HashSet<Mission.Missile> _burst = new HashSet<Mission.Missile>(); // the game may keep a landed missile listed for a while

        /// <summary>
        /// Every shell bursts here. The game calls this for each hit, right after OnMissileCollisionReaction for the same missile
        /// (Mission.MissileHitCallback, v1.3.15), and names the missile, so nothing is guessed. Until 2026-12-24 the blast was
        /// given to whichever of the shooter's shells was nearest the ground, so an arrow, bullet or pistol shell that landed
        /// could set off a mortar shell still in the air.
        /// The Darkflare shell, a launcher's grenade (Anders 2026-12-24: "shooting a low velocity grenade that explodes on contact
        /// with npc or ground"), goes off at the first thing it touches, ground, wall, shield or body, friend or foe, at the point
        /// of contact. Only what every missile flies through (PassThrough: leaves, cloth) does not set it off; DarkflareStops
        /// keeps perks and enchantments from making it fly through shields and bodies.
        /// </summary>
        public override void OnMissileHit(Agent attacker, Agent victim, bool isCanceled, AttackCollisionData collisionData)
        {
            base.OnMissileHit(attacker, victim, isCanceled, collisionData);
            try
            {
                if (attacker == null || _lastReaction == Mission.MissileCollisionReaction.PassThrough) return;
                Mission.Missile missile = null;
                foreach (var m in Mission.MissilesList)
                    if (m != null && m.Index == collisionData.AffectorWeaponSlotOrMissileIndex) { missile = m; break; }
                var shell = Find(missile?.Weapon.Item?.StringId);
                if (shell == null) return;
                if (!shell.OnContact && (_lastReaction != Mission.MissileCollisionReaction.BecomeInvisible || missile.Entity == null)) return;
                if (!_burst.Add(missile)) return; // once each
                Burst(shell, missile, attacker, shell.OnContact ? collisionData.CollisionGlobalPosition : missile.Entity.GlobalPosition);
            }
            catch (System.Exception e)
            {
                ModLog.Error("artillery blast: " + e.Message);
            }
        }

        // sound, effects, damage and everything else a shell does where it lands
        private void Burst(Shell shell, Mission.Missile missile, Agent attackerAgent, TaleWorlds.Library.Vec3 pos)
        {
            AimGuideMissionLogic.ReportImpact(attackerAgent, pos); // how far from the aim guide's ring
            GunAim.ReportImpact(attackerAgent, pos);
            if (_flying.TryGetValue(missile, out var flight)) // the game may keep a landed missile listed for a while
            {
                StopSound(flight);
                _flying.Remove(missile);
            }
            Sound(pos, shell.Sound);
            foreach (var effect in shell.Effects) Effect(pos, effect);
            if (shell.FireRing > 0)
                for (int i = 0; i < 4; i++)
                {
                    float turn = (i + 0.5f) * (float)System.Math.PI / 2f;
                    var at = pos + new TaleWorlds.Library.Vec3(shell.FireRing * (float)System.Math.Cos(turn), shell.FireRing * (float)System.Math.Sin(turn), 0f);
                    at.z = System.Math.Max(at.z, Mission.Scene.GetGroundHeightAtPosition(at));
                    Effect(at, "psys_fireball_explosion_1");
                }
            (string Status, float Seconds) scorch = default;
            if (shell.Scorch != null && _lastLauncher.TryGetValue(attackerAgent.Index, out var launcher))
                foreach (var pair in shell.Scorch) // by the start of the id, for a pistol with a daemon bound into it
                    if (launcher.StartsWith(pair.Key, System.StringComparison.Ordinal)) scorch = pair.Value;
            int hit = Splash(shell, attackerAgent, pos, scorch.Status, scorch.Seconds);
            if (scorch.Status != null && _logged.Add("scorch " + scorch.Status))
                ModLog.Info("artillery: first " + scorch.Status + " this battle (" + hit + " in the blast)");
            int slowed = Tremor(shell, attackerAgent, pos);
            int shaken = Shriek(shell, attackerAgent, pos);
            if (_logged.Add(shell.Id))
                ModLog.Info("artillery: first " + shell.Name + " blast this battle (" + hit + " hit"
                            + (shell.SlowRadius > 0 ? ", " + slowed + " slowed" : "")
                            + (shell.ShriekRadius > 0 ? ", " + shaken + " shaken" : "") + ")");
        }

        private static int Splash(Shell shell, Agent shooter, TaleWorlds.Library.Vec3 position, string scorch = null, float scorchSeconds = 0f)
        {
            int hit = 0;
            IronDaemonMissionLogic.Blast(shooter, position, shell.Radius, shell.Damage, shell.SparesFriends, shell.Falloff); // ApplyDamage below harms only men
            var nearby = Mission.Current.GetNearbyAgents(position.AsVec2, shell.Radius, new TaleWorlds.Library.MBList<Agent>()).ToArray();
            foreach (var agent in nearby)
            {
                if (!shooter.IsActive() || shooter.Team == null || shooter.Character == null) break; // as TOR checks
                var distance = agent.Position.Distance(position);
                if (distance > shell.Radius) continue;
                if (shell.SparesFriends)
                {
                    var side = agent.IsMount ? agent.RiderAgent : agent; // a horse counts as its rider's side
                    if (side == null || side == shooter || !side.IsEnemyOf(shooter)) continue;
                }
                if (scorch != null && agent.IsActive() && agent.IsEnemyOf(shooter))
                {
                    try { agent.ApplyStatusEffect(scorch, shooter, scorchSeconds); }
                    catch (System.Exception) { } // an agent TOR gives no status effects (a horse, perhaps): skip it
                }
                var baseDamage = shell.Damage * MBRandom.RandomFloatRanged(1 - shell.Variance, 1 + shell.Variance);
                agent.ApplyDamage((int)(System.Math.Pow((shell.Radius - distance) / shell.Radius, shell.Falloff) * baseDamage), position, shooter, doBlow: true, hasShockWave: true);
                hit++;
                if (shell.Burn != null && agent.IsActive() && agent.IsEnemyOf(shooter))
                    agent.ApplyStatusEffect(shell.Burn, shooter, shell.BurnSeconds);
            }
            return hit;
        }

        // the Dreadquake's tremor: everyone still standing near the impact is slowed, friend or foe, well beyond the blast itself
        private static int Tremor(Shell shell, Agent shooter, TaleWorlds.Library.Vec3 position)
        {
            if (shell.Slow == null || shell.SlowRadius <= 0) return 0;
            int slowed = 0;
            var nearby = Mission.Current.GetNearbyAgents(position.AsVec2, shell.SlowRadius, new TaleWorlds.Library.MBList<Agent>()).ToArray();
            foreach (var agent in nearby)
            {
                if (!shooter.IsActive() || shooter.Team == null || shooter.Character == null) break; // as the blast checks
                if (!agent.IsActive() || agent.Position.Distance(position) > shell.SlowRadius) continue;
                try { agent.ApplyStatusEffect(shell.Slow, shooter, shell.SlowSeconds); slowed++; }
                catch (System.Exception) { } // an agent TOR gives no status effects (a horse, perhaps): skip it
            }
            return slowed;
        }

        // the rocket's shriek: enemies near the impact lose heart, as Dark Subjugation does (Spells.cs)
        private static int Shriek(Shell shell, Agent shooter, TaleWorlds.Library.Vec3 position)
        {
            if (shell.ShriekRadius <= 0 || shooter.Team == null) return 0;
            int shaken = 0;
            var nearby = Mission.Current.GetNearbyAgents(position.AsVec2, shell.ShriekRadius, new TaleWorlds.Library.MBList<Agent>()).ToArray();
            foreach (var agent in nearby)
            {
                if (!agent.IsActive() || !agent.IsHuman || !agent.IsEnemyOf(shooter)) continue;
                agent.SetMorale(System.Math.Max(0f, agent.GetMorale() - shell.MoraleLoss));
                shaken++;
            }
            return shaken;
        }

        /// <summary>Blast effects and when they go (review 2026-12-12: each blast left an entity in the scene for
        /// the rest of the battle; hundreds over a long one).</summary>
        private static readonly List<(TaleWorlds.Engine.GameEntity Entity, float Until)> _effects = new();
        private const float EffectSeconds = 10f;

        private static void Effect(TaleWorlds.Library.Vec3 position, string particle)
        {
            var entity = TaleWorlds.Engine.GameEntity.CreateEmpty(Mission.Current.Scene);
            var frame = TaleWorlds.Library.MatrixFrame.Identity;
            TaleWorlds.Engine.ParticleSystem.CreateParticleSystemAttachedToEntity(particle, entity, ref frame);
            entity.SetGlobalFrame(new TaleWorlds.Library.MatrixFrame(TaleWorlds.Library.Mat3.CreateMat3WithForward(TaleWorlds.Library.Vec3.Zero), position));
            _effects.Add((entity, Mission.Current.CurrentTime + EffectSeconds));
        }

        private static void RemoveSpentEffects(bool all)
        {
            float now = Mission.Current?.CurrentTime ?? float.MaxValue;
            for (int i = _effects.Count - 1; i >= 0; i--)
            {
                if (!all && _effects[i].Until > now) continue;
                try { if (_effects[i].Entity != null) _effects[i].Entity.Remove(0); } catch { }
                _effects.RemoveAt(i);
            }
        }

        private static void Sound(TaleWorlds.Library.Vec3 position, string id)
        {
            var index = TaleWorlds.Engine.SoundEvent.GetEventIdFromString(id);
            if (index >= 0) Mission.Current.MakeSound(index, position, false, false, -1, -1);
        }
    }

    /// <summary>
    /// Our guns on the field (the prefabs dz_cannon, dz_deathshrieker and dz_dreadquake_mortar, told apart from TOR's by
    /// OurGuns.Of): one on the player's side counts for the Edict Guns to the Front, the loaded shot shows while the
    /// gun is loaded, and the chimney smokes. Placed guns are picked up from the mission's objects twice a second.
    /// </summary>
    internal sealed class PlacedGunsMissionLogic : MissionLogic
    {
        private const float ScanInterval = 0.5f;

        private readonly HashSet<TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon> _seen = new();
        private readonly HashSet<string> _logged = new();
        private float _sinceScan;

        public override void OnMissionTick(float dt)
        {
            ShowLoadedShots();
            _sinceScan += dt;
            if (_sinceScan < ScanInterval) return;
            _sinceScan = 0f;
            try
            {
                foreach (var obj in Mission.MissionObjects)
                {
                    if (!(obj is TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon gun) || !_seen.Add(gun)) continue;
                    var name = OurGuns.Of(gun)?.Name;
                    if (name == null) continue;
                    if (Mission.PlayerTeam != null && gun.Side == Mission.PlayerTeam.Side) EdictsBehavior.GunOnPlayerSide(); // Guns to the Front
                    var root = gun.GameEntity.Root;
                    var shot = gun.GameEntity.IsValid ? FindByName(gun.GameEntity, LoadedShotName) : default;
                    if (shot.IsValid) _loadedShots.Add((gun, shot));
                    bool smokes = root.IsValid && Smoke(root);
                    if (_logged.Add(name))
                        ModLog.Info("guns: " + name + " placed"
                                    + (shot.IsValid ? ", loaded shot shown while loaded" : ", no loaded shot entity")
                                    + (smokes ? ", chimney smoke on (" + IronDaemonMissionLogic.ChimneySmoke + ")" : ""));
                }
            }
            catch (System.Exception e)
            {
                ModLog.Error("placed guns: " + e.Message);
                _sinceScan = -1000f; // stop scanning this battle rather than log every half second
            }
        }

        // The loaded shot (Anders 2026-12-04: "launcher has no rocket model in it"). TOR's ArtilleryRangedSiegeWeapon
        // hides the entity tagged "projectile" when the gun is set up and never shows it again, so our prefabs carry
        // the loaded rocket or shell on a sibling, dz_loaded_shot (gen_artillery_prefabs.py), shown here while the gun
        // holds a shot: from the crew's loading (WaitingBeforeIdle) until it fires (Shooting).
        private const string LoadedShotName = "dz_loaded_shot";
        private readonly List<(TOR_Core.BattleMechanics.Artillery.ArtilleryRangedSiegeWeapon Gun, TaleWorlds.Engine.WeakGameEntity Shot)> _loadedShots = new();

        private void ShowLoadedShots()
        {
            for (int i = _loadedShots.Count - 1; i >= 0; i--)
            {
                var (gun, shot) = _loadedShots[i];
                if (gun == null || gun.IsDisabled || !shot.IsValid)
                {
                    _loadedShots.RemoveAt(i);
                    continue;
                }
                bool loaded = IsLoaded(gun.State);
                if (shot.GetVisibilityExcludeParents() != loaded) shot.SetVisibilityExcludeParents(loaded);
            }
        }

        private static bool IsLoaded(RangedSiegeWeapon.WeaponState state)
        {
            return state == RangedSiegeWeapon.WeaponState.Idle
                   || state == RangedSiegeWeapon.WeaponState.WaitingBeforeIdle
                   || state == RangedSiegeWeapon.WeaponState.WaitingBeforeProjectileLeaving;
        }

        // The Dreadquake's chimney (Anders 2026-12-19: "the dreadquake doesnt have smoke either"): its prefab's
        // dz_chimney_smoke names psys_smoke_flue_short, which is in none of the game's particle packages, so the smoke
        // Native's particles.tpac does have is attached there from here.
        private static bool Smoke(TaleWorlds.Engine.WeakGameEntity root)
        {
            var at = FindByName(root, "dz_chimney_smoke");
            if (!at.IsValid) return false;
            at.RemoveAllParticleSystems();
            var local = TaleWorlds.Library.MatrixFrame.Identity;
            TaleWorlds.Engine.ParticleSystem.CreateParticleSystemAttachedToEntity(IronDaemonMissionLogic.ChimneySmoke, at, ref local);
            return true;
        }

        private static TaleWorlds.Engine.WeakGameEntity FindByName(TaleWorlds.Engine.WeakGameEntity entity, string name)
        {
            if (entity.Name == name) return entity;
            for (int i = 0; i < entity.ChildCount; i++)
            {
                var found = FindByName(entity.GetChild(i), name);
                if (found.IsValid) return found;
            }
            return default;
        }
    }

    /// <summary>Gunner lords keep CanPlaceArtillery, hire Infernal Engineer crews at the Hell-Forges and may buy a Dreadquake Mortar there.</summary>
    public class DawiZharrArtilleryBehavior : CampaignBehaviorBase
    {
        private CharacterObject _crew;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () => GrantCrewAll());
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzLordDreadquakes", ref _bought);
            dataStore.SyncData("_dzLordDreadquakeSale", ref _lastSale);
            _bought ??= new Dictionary<string, int>();
        }

        // A lord's Dreadquake (Anders 2026-12-24: "the settlements should have 1 available for a lord to purchase"), from the week's stock the
        // player buys from. Chance, spacing and gold reserve are a machine's (MachineCampaign.cs), and so is the fifth off the player's price.
        private const int LordPriceGold = 40000;
        private Dictionary<string, int> _bought = new(); // lord's id -> 1; TOR_Core registers this container type for saving
        private float _lastSale = -1000f;

        internal static bool HasBought(string id) =>
            id != null && Campaign.Current?.GetCampaignBehavior<DawiZharrArtilleryBehavior>()?._bought.ContainsKey(id) == true;

        private static bool HasDreadquake(Hero lord) => DawiZharrArtillery.GunsFor(lord.StringId).Any(g => g.Ability == OurGuns.Dreadquake.Ability);

        private static int Crew(MobileParty party) => party.MemberRoster.GetTroopRoster()
            .Where(x => x.Character.GetAttributes().Contains(CrewAttribute)).Sum(x => x.Number);

        private static bool CanPay(Hero head) => head.Gold >= LordPriceGold + MachineCampaignBehavior.LordGoldReserve;

        /// <summary>Blackshard the Warhost's promotions leave in its purse while Zhatan can pay for his Dreadquake but has none yet, or they would spend it
        /// every day: the price, and a week's fuel of his machine. Nothing once he has the gun.</summary>
        internal static int SavedByClan(PartyBase party)
        {
            var clan = party?.MobileParty?.ActualClan ?? party?.Owner?.Clan;
            var head = clan?.StringId == DawiZharrArtillery.GunnerClanId ? clan.Leader : null;
            return head != null && head.IsPartyLeader && DawiZharrArtillery.IsGunnerLord(head) && !HasDreadquake(head) && CanPay(head)
                ? OurGuns.Dreadquake.Shards + MachineCampaignBehavior.LordShardReserve : 0;
        }

        /// <summary>
        /// A gunner lord at a Forge, once per weekly restock (ForgeRestock.cs): buys the week's Dreadquake if he has none, the places for it beside
        /// his other guns and his machine, and the crew or the room for one. It is his for good, as a lord's guns are.
        /// The head of his clan pays, as the game leaves no other lord much above 10,000 denars; so the head buys first, and Zhatan does
        /// not wait for luck.
        /// </summary>
        internal void LordBuys(MobileParty party, Hero lord, Settlement town)
        {
            try
            {
                var head = lord.Clan?.Leader;
                if (head == null || !DawiZharrArtillery.IsGunnerLord(lord) || !lord.CanPlaceArtillery() || HasDreadquake(lord)) return;
                if (!TaskmasterBehavior.IsDawiZharrTown(town)) return;
                float now = (float)CampaignTime.Now.ToDays;
                if (now - _lastSale < MachineCampaignBehavior.DaysBetweenLords) return;
                if (lord != head && head.IsPartyLeader && DawiZharrArtillery.IsGunnerLord(head) && !HasDreadquake(head)) return;
                var guns = DawiZharrArtillery.GunsFor(lord.StringId, true).ToList();
                if (MachineCampaignBehavior.Places(party) < DawiZharrArtillery.PlacesOf(guns) + MachineCampaignBehavior.Machines(party.MemberRoster)) return;
                int room = System.Math.Max(0, party.Party.PartySizeLimit - party.MemberRoster.TotalManCount);
                if (Crew(party) + room < guns.Sum(g => g.Charges * OurGuns.OfAbility(g.Ability).MinCrew)) return;
                int shards = OurGuns.Dreadquake.Shards;
                if (!CanPay(head) || AiBlackshardBehavior.Purse(party.Party) < shards) return; // as for a machine, no Blackshard to spare
                if (lord.StringId != DawiZharrArtillery.Zhatan && MBRandom.RandomFloat >= MachineCampaignBehavior.LordChance) return;
                if (TaskmasterBehavior.GunsLeft(town, OurGuns.Dreadquake) <= 0) return;
                GiveGoldAction.ApplyBetweenCharacters(head, null, LordPriceGold, true);
                AiBlackshardBehavior.Spend(party.Party, shards);
                TaskmasterBehavior.TakeGun(town, OurGuns.Dreadquake, 1);
                _bought[lord.StringId] = 1;
                _lastSale = now;
                ModLog.Info("artillery: " + lord.Name + " buys the Dreadquake Mortar at " + town.Name + " for " + LordPriceGold + " denars and " + shards + " Blackshard");
            }
            catch (System.Exception e)
            {
                ModLog.Error("artillery, a lord's Dreadquake: " + e.Message);
            }
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            _crew = MBObjectManager.Instance.GetObject<CharacterObject>(DawiZharrArtillery.CrewId);
            if (_crew == null) ModLog.Error("artillery: crew troop " + DawiZharrArtillery.CrewId + " not found");
            int granted = 0;
            foreach (var hero in Hero.AllAliveHeroes.Where(DawiZharrArtillery.IsGunnerLord))
                if (Grant(hero)) granted++;
            ModLog.Info("artillery: " + granted + " Warhost of Zharr lords given " + DawiZharrArtillery.Attribute);
            int crew = GrantCrewAll();
            if (crew > 0) ModLog.Info("artillery: " + crew + " heroes who can place artillery given " + CrewAttribute);
        }

        /// <summary>TOR's crew spots take only agents with ArtilleryCrew (ArtilleryStandingPoint), which no hero has by
        /// default, so a player who places a gun could not man it (Anders 2026-12-10: "anyone who can place dawi-zharr
        /// artillery" may). Every hero who can place artillery gets it, at load and daily (careers and traits can
        /// add CanPlaceArtillery at any time).</summary>
        public const string CrewAttribute = "ArtilleryCrew";

        private static int GrantCrewAll()
        {
            int n = 0;
            foreach (var hero in Hero.AllAliveHeroes)
            {
                if (hero == null || !hero.CanPlaceArtillery() || hero.HasAttribute(CrewAttribute)) continue;
                hero.AddAttribute(CrewAttribute);
                n++;
            }
            return n;
        }

        private static bool Grant(Hero hero)
        {
            if (hero.CanPlaceArtillery()) return false;
            hero.AddAttribute(DawiZharrArtillery.Attribute);
            if (!hero.HasAttribute(CrewAttribute)) hero.AddAttribute(CrewAttribute);
            return true;
        }

        // TOR's conditions for its own lords (TORAIRecruitmentCampaignBehavior), at our towns and castle only.
        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero leaderHero)
        {
            try
            {
                var lord = party?.LeaderHero;
                if (_crew == null || lord == null || !party.IsLordParty || party.IsMainParty || party.IsDisbanding) return;
                if (!DawiZharrArtillery.IsGunnerLord(lord)) return;
                if (settlement == null || !(settlement.IsTown || settlement.IsCastle)) return;
                if (settlement.OwnerClan?.Culture?.StringId != CultureGaps.CultureId) return;
                Grant(lord); // a lord who joined the Warhost after the load
                if (party.Party.IsStarving || !party.MapFaction.IsKingdomFaction || party.IsWageLimitExceeded()) return;
                int n = DawiZharrArtillery.CrewPerVisit;
                if (party.Party.NumberOfAllMembers + n >= party.Party.PartySizeLimit) return;
                if (lord.Gold <= HeroHelper.StartRecruitingMoneyLimit(lord)) return;
                if (lord != lord.Clan.Leader && lord.Clan.Gold <= HeroHelper.StartRecruitingMoneyLimitForClanLeader(lord)) return;
                if (Crew(party) >= DawiZharrArtillery.MaxCrew) return;
                var cost = (int)(Campaign.Current.Models.PartyWageModel.GetTroopRecruitmentCost(_crew, lord).ResultNumber * n);
                if (lord.Gold <= cost) return;
                GiveGoldAction.ApplyBetweenCharacters(lord, null, cost);
                party.AddElementToMemberRoster(_crew, n);
                CampaignEventDispatcher.Instance.OnTroopRecruited(lord, settlement, settlement.Notables.FirstOrDefault(), _crew, n);
            }
            catch (System.Exception e)
            {
                ModLog.Error("artillery crew: " + e.Message);
            }
        }
    }
}
