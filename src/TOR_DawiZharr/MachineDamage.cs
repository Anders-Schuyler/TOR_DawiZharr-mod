// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TOR_Core.AbilitySystem;
using TOR_Core.BattleMechanics.DamageSystem;
using TOR_Core.BattleMechanics.TriggeredEffect;
using TOR_Core.Extensions;
using TOR_Core.Extensions.ExtendedInfoSystem;
using TOR_Core.Models;

namespace TOR_DawiZharr
{
    /// <summary>
    /// What hurts the Iron Daemon and the Daemon's Tongue (Anders 2026-12-24: "review the iron daemon damage model. to ensure they aren't invincible"). Their
    /// hit points are the hidden horse's. Until then they were nearly so: the game cuts a piercing hit on any object to a tenth before our share was taken,
    /// blasts and spells passed the machine by (TOR harms only men), and a blade counted only if it found the hidden horse. Now:
    /// - A missile on the hull: Share of its true damage (ArmourHit), the same on the hidden horse (HitsOnTheHiddenMount).
    /// - A blast: in full on the hull, less by the distance to its plates (Blast).
    /// - A spell that reaches its plates or its driver: by its kind, fire half, lightning half as much again, others in full (Spell).
    /// - A blade on the hidden horse: MeleeShare. A swing at the drawn hull which finds no one: the same (WatchSwings, DealSwings).
    /// - A Hellbound machine: a quarter less of everything, its ward save (Hurt, WardOnMount).
    /// - Burning and poison: nothing, iron does not burn; the driver does, and his crew take his place as after a blow.
    /// - Its own side's shots: nothing, but for guns and the player's own.
    /// </summary>
    internal sealed partial class IronDaemonMissionLogic
    {
        private const float ArrowShare = 0.05f, BulletShare = 0.2f, ScatterShare = 0.05f, FlameShare = 0.05f, ThrownShare = 0.25f,
                            GrapeShare = 0.25f, BallistaShare = 0.5f, HeavyShare = 1f;
        internal const float MeleeShare = 0.4f;

        /// <summary>By the item first: grapeshot is a Boulder to the game, a ballista's bolt an Arrow, and flames, buckshot and torpedoes are Cartridges.</summary>
        internal static float Share(ItemObject item, WeaponComponentData use)
        {
            string id = item?.StringId ?? "";
            if (id == HellPellet || id.StartsWith("grapeshot", StringComparison.Ordinal)) return GrapeShare;
            if (id.StartsWith("ballista", StringComparison.Ordinal)) return BallistaShare;
            if (id.Contains("torpedo") || id.Contains("grenade")) return HeavyShare;
            if (id.Contains("canister")) return FlameShare;
            if (id.Contains("scatter") || id.Contains("buckshot")) return ScatterShare;
            if (id == "AmberSpear" || id == "TheGreenEye") return HeavyShare;   // TOR's spell missiles
            if (use == null) return ThrownShare;
            switch (use.WeaponClass)
            {
                case WeaponClass.Arrow: case WeaponClass.Bolt: return ArrowShare;
                case WeaponClass.Cartridge: case WeaponClass.Musket: case WeaponClass.Pistol: return BulletShare;
                case WeaponClass.Stone: return (use.WeaponFlags & (WeaponFlags.AffectsArea | WeaponFlags.AffectsAreaBig)) != 0 ? HeavyShare : ThrownShare; // a bomb, or a pebble
                case WeaponClass.Boulder: case WeaponClass.BallistaStone: case WeaponClass.BallistaBoulder: return HeavyShare;
                default: return ThrownShare;
            }
        }

        /// <summary>The damage before the game's cut for objects (MissionCombatMechanicsHelper.GetEntityDamageMultiplier: Pierce 0.1, Cut 0.8), which
        /// also dropped the fraction: half of one is given back.</summary>
        private static float TrueDamage(int cut, WeaponComponentData use)
        {
            if (use == null) return cut;
            var type = use.WeaponClass == WeaponClass.ThrowingAxe ? use.SwingDamageType : use.ThrustDamageType;
            return type == DamageTypes.Pierce ? (cut + 0.5f) * 10f : type == DamageTypes.Cut ? (cut + 0.5f) / 0.8f : cut;
        }

        /// <summary>A shot on the armour. Returns what it did to the machine, 0 if nothing.</summary>
        internal static float ArmourHit(TaleWorlds.Engine.WeakGameEntity entity, Agent attacker, int damage, Vec3 at, Vec3 dir, MissionWeapon weapon, int missile)
        {
            var self = Mission.Current?.GetMissionBehavior<IronDaemonMissionLogic>();
            if (self == null) return 0f;
            foreach (var kv in self._hulls)
            {
                if (kv.Value.Entity == null || kv.Value.Entity.Pointer != entity.Pointer) continue;
                var mount = kv.Key;
                if (!mount.IsActive()) return 0f;
                self._struck = mount; self._struckItem = weapon.IsEmpty ? null : weapon.Item?.StringId; self._struckBy = missile; self._struckAt = self.Mission.CurrentTime;
                var use = weapon.IsEmpty ? null : weapon.CurrentUsageItem;
                if (SparedBy(attacker, mount, kv.Value, use)) return 0f;
                float share = Share(weapon.IsEmpty ? null : weapon.Item, use), whole = TrueDamage(damage, use) * WeaponMagic(attacker, true, false), dealt = whole * share;
                if (attacker != null && attacker.IsMainAgent || mount.RiderAgent != null && mount.RiderAgent.IsMainAgent)
                    ModLog.Info("iron daemon: armour hit by " + (use == null ? "nothing known" : use.WeaponClass.ToString()) + ", " + damage + " by the game, " + whole.ToString("0")
                                + " x " + share.ToString("0.00") + " = " + dealt.ToString("0.0") + Warded(kv.Value) + ", " + Math.Max(0f, mount.Health - AfterWard(kv.Value, dealt)).ToString("0") + " left");
                Hurt(mount, kv.Value, attacker, dealt, at, dir); // may take the machine out of _hulls: the loop ends here
                return AfterWard(kv.Value, dealt);
            }
            return 0f;
        }

        /// <summary>Takes hit points from a machine; at none the mount dies and the hull stays where it stopped, a smoking wreck. Agent.Health only
        /// holds whole numbers, rounded up, so the fractions are kept for the next hit.</summary>
        private static void Hurt(Agent mount, Hull h, Agent by, float dealt, Vec3 at, Vec3 dir)
        {
            if (dealt <= 0f || h.Wrecked || !mount.IsActive()) return;
            dealt = AfterWard(h, dealt);
            h.Owed += dealt;
            float whole = (float)Math.Floor(h.Owed);
            if (whole < 1f) return;
            h.Owed -= whole;
            float left = mount.Health - whole;
            if (left >= 1f) { mount.Health = left; return; }
            h.Wrecked = true;
            var blow = new Blow(by?.Index ?? -1)
            {
                DamageType = DamageTypes.Blunt,
                InflictedDamage = (int)whole,
                BaseMagnitude = whole,
                GlobalPosition = at,
                Direction = dir,
                BoneIndex = 0,
                VictimBodyPart = BoneBodyPartType.Chest,
                NoIgnore = true,
                DamageCalculated = true,
            };
            ModLog.Info("iron daemon: wrecked");
            mount.Health = 0f;
            mount.Die(blow);
        }

        /// <summary>Of the machine's side: its rider's, or that of the driver it came with if nobody rides.</summary>
        private static bool Friendly(Agent who, Agent mount, Hull h)
        {
            var owner = mount.RiderAgent ?? h.First;
            var side = mount.RiderAgent?.Team ?? h.Side ?? h.First?.Team; // a cleared body has no team any more
            return who != null && (who == owner || who.Team != null && side != null && who.Team.IsFriendOf(side));
        }

        /// <summary>As the game does for men and horses: an AI's shot does not hurt its own side, unless it is a gun's. The player's own does.</summary>
        private static bool SparedBy(Agent attacker, Agent mount, Hull h, WeaponComponentData use)
        {
            if (attacker == null || !Friendly(attacker, mount, h)) return false;
            if (attacker == mount.RiderAgent) return true; // its own guns
            return attacker.IsAIControlled && (use == null || (use.WeaponFlags & WeaponFlags.MissileWithPhysics) == 0);
        }

        private Agent _struck;          // the machine last shot on its hull, by which missile, and when
        private int _struckBy = -1;
        private float _struckAt = -1f;

        /// <summary>A shot that does nothing to the hidden horse: its area hit after it has struck the hull, or one of the machine's own side.</summary>
        internal static bool NoShotOnMount(Agent attacker, Agent mount, int missile, WeaponComponentData use)
        {
            var self = Mission.Current?.GetMissionBehavior<IronDaemonMissionLogic>();
            if (self == null || mount == null || !self._hulls.TryGetValue(mount, out var h)) return false;
            return mount == self._struck && missile == self._struckBy && self.Mission.CurrentTime - self._struckAt < 0.05f || SparedBy(attacker, mount, h, use);
        }

        // ---- blasts ----

        /// <summary>A blast near a machine: in full on its hull, less by the distance from its plates (falloff: DawiZharrShellMissionLogic's Shell).</summary>
        internal static void Blast(Agent by, Vec3 at, float radius, float damage, bool sparesFriends, float falloff = 1f)
        {
            var self = Mission.Current?.GetMissionBehavior<IronDaemonMissionLogic>();
            if (self == null || self._hulls.Count == 0 || by == null || !by.IsActive() || radius <= 0f) return;
            foreach (var kv in new List<KeyValuePair<Agent, Hull>>(self._hulls)) // a wreck leaves _hulls
            {
                var mount = kv.Key;
                var h = kv.Value;
                if (!mount.IsActive() || !h.Fitted || h.Entity == null || sparesFriends && Friendly(by, mount, h)) continue;
                float d = FromPlates(h, at, out _);
                float share = (radius - d) / radius;
                if (share <= 0f) continue; // out of reach; squared it would count
                float dealt = damage * (float)Math.Pow(share, falloff);
                if (dealt < 1f) continue;
                ModLog.Info("iron daemon: a blast " + d.ToString("0.0") + " m from the hull does " + dealt.ToString("0") + Warded(h) + ", " + Math.Max(0f, mount.Health - AfterWard(h, dealt)).ToString("0") + " left");
                Hurt(mount, h, by, dealt, at, Vec3.Up);
            }
        }

        /// <summary>A machine of the gunner's side stands in a shot's way, or will by the time it passes (HoldFire.cs). way: a point every step seconds.
        /// Asked a few times a second, so where the machine will be up to a second from now counts as well.</summary>
        internal static bool OwnMachineInWay(Agent gunner, List<Vec3> way, float step)
        {
            const float Beside = 0.7f, Top = 4.6f;   // the ball's half and the gunner's error; the chimneys
            var self = Mission.Current?.GetMissionBehavior<IronDaemonMissionLogic>();
            if (self == null || gunner == null || way.Count < 2) return false;
            foreach (var kv in self._hulls)
            {
                var h = kv.Value;
                if (!kv.Key.IsActive() || !h.Fitted || h.Entity == null || !Friendly(gunner, kv.Key, h)) continue;
                var frame = h.Entity.GetGlobalFrame();
                var least = new Vec3(-h.HalfWidth - Beside, -h.HalfLength - Beside, -0.5f);
                var most = new Vec3(h.HalfWidth + Beside, h.HalfLength + Beside, Top);
                var speed = kv.Key.GetAverageRealGlobalVelocity();
                bool drives = speed.LengthSquared > 0.25f;
                if (Passes(way, step, frame, least, most, Vec3.Zero, 0f)) return true;
                for (float later = 0f; drives && later <= 1f; later += 0.5f)
                    if (Passes(way, step, frame, least, most, speed, later)) return true;
            }
            return false;
        }

        /// <summary>The way, seen from a box that moves at a speed and has done so for some seconds, goes through that box.</summary>
        private static bool Passes(List<Vec3> way, float step, MatrixFrame frame, Vec3 least, Vec3 most, Vec3 speed, float since)
        {
            var from = frame.TransformToLocal(way[0] - speed * since);
            for (int i = 1; i < way.Count; i++)
            {
                var to = frame.TransformToLocal(way[i] - speed * (since + i * step));
                float enter = 0f, leave = 1f;
                if (Within(from.x, to.x, least.x, most.x, ref enter, ref leave) && Within(from.y, to.y, least.y, most.y, ref enter, ref leave)
                    && Within(from.z, to.z, least.z, most.z, ref enter, ref leave)) return true;
                from = to;
            }
            return false;
        }

        // the part of the way from a to b that lies between least and most, along one side of the box
        private static bool Within(float a, float b, float least, float most, ref float enter, ref float leave)
        {
            float d = b - a;
            if (Math.Abs(d) < 0.00001f) return a >= least && a <= most;
            float t = (least - a) / d, u = (most - a) / d;
            enter = Math.Max(enter, Math.Min(t, u));
            leave = Math.Min(leave, Math.Max(t, u));
            return enter <= leave;
        }

        /// <summary>How far a point is from the hull's box, and the box's nearest point to it.</summary>
        private static float FromPlates(Hull h, Vec3 at, out Vec3 nearest)
        {
            var frame = h.Entity.GetGlobalFrame();
            var p = frame.TransformToLocal(at);
            nearest = frame.TransformToParent(new Vec3(MBMath.ClampFloat(p.x, -h.HalfWidth, h.HalfWidth), MBMath.ClampFloat(p.y, -h.HalfLength, h.HalfLength), MBMath.ClampFloat(p.z, 0f, 3f)));
            return nearest.Distance(at);
        }

        // ---- magic (Anders 2026-12-24: "magic should be able to hurt the crew and machine. machine should take bonus damage from lightning") ----

        /// <summary>What a spell of each kind does to the iron: fire half, lightning half as much again, all others in full.</summary>
        private static float SpellShare(DamageType type) => type == DamageType.Fire ? 0.5f : type == DamageType.Lightning ? LightningShare : 1f;
        private const float LightningShare = 1.5f;

        /// <summary>True while a TOR effect runs whose targets were named by its spell: it strikes those, not all within its radius.</summary>
        internal static bool TargetsNamed;

        /// <summary>The reach of one of our own scripts' spells, which have no TOR effect to tell it: set right before DamageAgents, taken by Spell.</summary>
        internal static float ScriptReach;

        private int _spells;
        private string _struckItem;   // what struck _struck

        /// <summary>A damaging spell, before TOR deals it to men. A machine is struck if any of its plates is within the spell's reach, or if its driver is
        /// among those struck. So are the crew of an AI's machine, who are figures: if one stands within reach, the driver, whose lives they are, is struck
        /// for him. In a custom battle TOR counts no damage types and no bonuses for men; for the machine the type counts there too.</summary>
        internal static void Spell(ref IEnumerable<Agent> agents, int least, int most, Agent by, TargetType targets, TriggeredEffectTemplate effect, DamageType type, bool falls, Vec3 at, AbilityTemplate spell)
        {
            float script = ScriptReach;
            ScriptReach = 0f;
            var self = Mission.Current?.GetMissionBehavior<IronDaemonMissionLogic>();
            if (self == null || self._hulls.Count == 0 || agents == null || by == null || !by.IsActive() || most <= 0 && least <= 0) return;
            var struck = new MBList<Agent>(agents);
            agents = struck;
            falls &= effect != null;
            bool placed = (effect != null || script > 0f) && at != default(Vec3);
            float reach = !placed ? 0f : effect != null ? effect.Radius : script;
            if (placed && effect != null && spell != null && Campaign.Current != null && by.Character is CharacterObject caster)
                reach = Campaign.Current.Models.GetAbilityModel()?.CalculateRadiusForAbility(caster, spell, reach) ?? reach;
            foreach (var kv in new List<KeyValuePair<Agent, Hull>>(self._hulls)) // a wreck leaves _hulls
            {
                var mount = kv.Key;
                var h = kv.Value;
                if (!mount.IsActive() || !h.Fitted || h.Entity == null || h.Wrecked) continue;
                var driver = h.Rider != null && h.Rider.IsActive() ? h.Rider : null;
                bool friend = Friendly(by, mount, h), named = driver != null && struck.Contains(driver) || TargetsNamed && struck.Contains(mount);
                if (!named && (friend ? targets != TargetType.All : targets != TargetType.All && targets != TargetType.Enemy)) continue;
                var frame = h.Entity.GetGlobalFrame();
                float d = placed ? FromPlates(h, new Vec3(at.x, at.y, frame.origin.z + 1f), out _) : 0f;
                // TOR sets a spell missile's effect off where it was a tick before, up to 2.5 m short: one that has just struck these plates is on them
                if (placed && spell != null && mount == self._struck && spell.StringID == self._struckItem && self.Mission.CurrentTime - self._struckAt < 0.25f) d = 0f;
                bool within = placed && (script > 0f || !TargetsNamed) && d <= reach;
                if (!named && !within) continue;
                if (within && !named && driver != null && driver != by && h.OwnCrew)
                    for (int i = 0; i < Seats; i++)
                    {
                        if (!h.Own[i]) continue;
                        float off = frame.TransformToParent(Stands[i]).AsVec2.Distance(at.AsVec2);
                        if (off > reach) continue;
                        // TOR takes a shock wave off by the driver's own distance, which may be past its end
                        if (!falls || driver.Position.Distance(at) < effect.Radius) struck.Add(driver);
                        else if (off < effect.Radius)
                        {
                            int hurt = (int)(Roll(least, most) * (effect.Radius - off) / effect.Radius);
                            if (hurt > 0) hurt = Campaign.Current?.Models.GetAbilityModel()?.CalculateAbilityDamage(by, driver, hurt, type, spell) ?? hurt;
                            if (hurt > 0) driver.ApplyDamage(hurt, at, by, true, true, spell != null);
                        }
                        break;
                    }
                float dealt = Roll(least, most) * SpellShare(type) * Strength(by, driver ?? mount, type, spell);
                if (falls && placed) dealt *= Math.Max(0f, (effect.Radius - d) / effect.Radius);
                if (friend && by.IsAIControlled) dealt *= 0.1f; // as TOR for men
                if (dealt < 1f) continue;
                if (self._spells++ < 5 || by.IsMainAgent || driver != null && driver.IsMainAgent)
                    ModLog.Info("iron daemon: a spell (" + (effect?.StringID ?? spell?.StringID ?? "?") + ", " + type + ") does " + dealt.ToString("0") + Warded(h)
                                + ", " + mount.Health.ToString("0") + " before it");
                Hurt(mount, h, by, dealt, at, Vec3.Up);
            }
        }

        private static float Roll(int least, int most) => most <= least ? least : MBRandom.RandomInt(least, most);

        /// <summary>The caster's own bonus to this kind of damage, his perks' as well. Campaign only, as TOR's damage model is.</summary>
        private static float Strength(Agent by, Agent victim, DamageType type, AbilityTemplate spell)
        {
            try
            {
                if (!by.IsHuman || !(MissionGameModels.Current?.AgentApplyDamageModel is TORAgentApplyDamageModel model)) return 1f;
                var c = model.CreateAgentPropertyContainer(by, PropertyMask.Attack, AttackTypeMask.Spell);
                float bonus = c.DamagePercentages[(int)type] + c.AdditionalDamagePercentages[(int)type], perks = 1f;
                if (spell != null && by.IsHero && by.GetHero() is Hero hero && Campaign.Current?.Models.GetAbilityModel() is TORAbilityModel magic)
                {
                    perks = magic.GetPerkEffectsOnAbilityDamage(hero.CharacterObject, victim, spell);
                    if (by.HasAttribute("Arcane_Dmg")) bonus += 0.3f;
                }
                return Math.Max(0f, 1f + bonus) * perks;
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: a caster's strength: " + ex.Message);
                return 1f;
            }
        }

        /// <summary>What a weapon's magic adds on the hull, which TOR's damage model never sees: its bonuses by type, and lightning's own half more.
        /// lightningOnly: for a hit on the hidden horse, where TOR has added the bonuses. Campaign only.</summary>
        internal static float WeaponMagic(Agent by, bool shot, bool lightningOnly)
        {
            try
            {
                if (by == null || !by.IsHuman || !(MissionGameModels.Current?.AgentApplyDamageModel is TORAgentApplyDamageModel model)) return 1f;
                var c = model.CreateAgentPropertyContainer(by, PropertyMask.Attack, shot ? AttackTypeMask.Ranged : AttackTypeMask.Melee);
                float raw = 0f, tor = 0f, sum = 0f;
                for (int i = (int)DamageType.Physical; i < (int)DamageType.All; i++)
                {
                    raw += c.DamageProportions[i];
                    float part = c.DamageProportions[i] + c.AdditionalDamagePercentages[i];   // as TORDamageHelper.CalculateDamageWithProportions: an enchantment adds to its type
                    if (part <= 0f) continue;
                    part *= Math.Max(0f, 1f + c.DamagePercentages[i]);
                    tor += part;
                    sum += part * (i == (int)DamageType.Lightning ? LightningShare : 1f);
                }
                return raw <= 0f ? 1f : !lightningOnly ? sum : tor > 0f ? sum / tor : 1f;
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: a weapon's magic: " + ex.Message);
                return 1f;
            }
        }

        /// <summary>A Hellbound machine's ward save, on everything that harms it. Its driver has the same from dz_extendedunitproperties.xml.</summary>
        private const float HellboundWard = 0.25f;

        private static float AfterWard(Hull h, float dealt) => h.Hellbound ? dealt * (1f - HellboundWard) : dealt;
        private static string Warded(Hull h) => h.Hellbound ? " less its ward" : "";   // for the log

        /// <summary>The ward on a hit on the hidden horse. TOR has already taken off the rider's own there, which is the same one if the Hellbound driver rides.</summary>
        internal static float WardOnMount(Agent mount, Agent by)
        {
            if (!IsHellboundItem(mount?.SpawnEquipment?[EquipmentIndex.Horse].Item)) return 1f;
            if (by != null && by.IsMount) by = by.RiderAgent;   // TOR counts a charging horse as its rider
            bool taken = MissionGameModels.Current?.AgentApplyDamageModel is TORAgentApplyDamageModel && by != null && by.IsHuman && IsHellboundTroop(mount.RiderAgent?.Character);
            return taken ? 1f : 1f - HellboundWard;
        }

        // the skull's eye sockets, and between them
        private static readonly Vec3[] Eyes = { new Vec3(-0.155f, 2.5f, 1.47f), new Vec3(0.155f, 2.5f, 1.47f) };

        /// <summary>What shows that a daemon is bound in it: fire in the skull's eyes and a red light before it.</summary>
        private static void LightDaemon(Hull h)
        {
            try
            {
                foreach (var at in Eyes)
                {
                    var frame = new MatrixFrame(Mat3.Identity, at);
                    frame.rotation.ApplyScaleLocal(0.4f);
                    h.DaemonFires.Add(ParticleSystem.CreateParticleSystemAttachedToEntity(PilotFlame, h.Entity, ref frame));
                }
                var light = h.DaemonLight = Light.CreatePointLight(7f);
                var middle = MatrixFrame.Identity;
                middle.origin = new Vec3(0f, 2.9f, 1.5f);
                light.Frame = middle;
                light.LightColor = new Vec3(1f, 0.25f, 0.05f);
                light.Intensity = 90f;
                light.SetLightFlicker(0.25f, 0.15f);
                light.SetVisibility(true);
                h.Entity.AddLight(light);
            }
            catch (Exception ex) { ModLog.Error("iron daemon: the daemon's fire: " + ex.Message); }
        }

        /// <summary>The daemon has left the wreck.</summary>
        private static void QuenchDaemon(Hull h)
        {
            foreach (var fire in h.DaemonFires) fire?.SetEnable(false);
            h.DaemonFires.Clear();
            h.DaemonLight?.SetVisibility(false);
        }

        /// <summary>TOR's damage to a driver at the controls. Burning that would kill him takes a crewman first, as a blow does (CrewTakesBlow; TOR kills
        /// outright there, with no blow to see). False: TOR need do nothing more.</summary>
        internal bool DriverDamaged(Agent driver, int damage, bool doBlow)
        {
            if (doBlow || !driver.IsActive()) return true;
            foreach (var h in _hulls.Values)
            {
                if (h.Rider != driver) continue;
                if (driver.Health > damage || !h.OwnCrew || !(h.Own[LoaderSeat] || h.Own[StokerSeat])) return true;
                driver.Health = 0f;
                CrewTakesBlow(driver);
                return false;
            }
            return true;
        }

        // ---- blades on the drawn hull ----

        private const float BladeOut = 0.35f, BladePast = 0.6f;     // how far a release has run while the blade can hit
        private const float ArmReach = 0.9f;        // m, besides the weapon's length
        private const float BareHands = 20f;

        private sealed class Swinger { internal bool Struck; internal float Far; internal Agent Mount; }   // one release under way

        private readonly Dictionary<Agent, Swinger> _swingers = new Dictionary<Agent, Swinger>();
        private readonly MBList<Agent> _beside = new MBList<Agent>();

        /// <summary>The hull stops only missiles, so a blade that meets its plates and not the hidden horse inside would do nothing: an enemy's swing or thrust
        /// that has the plates within its reach while the blade is out is noted here. (A couched lance has no such stage: it counts if it finds the horse.)</summary>
        private void WatchSwings(Agent mount, Hull h)
        {
            if (h.Wrecked || !h.Fitted) return;
            _beside.Clear();
            Mission.GetNearbyAgents(h.Entity.GetGlobalFrame().origin.AsVec2, h.HalfLength + 4f, _beside);
            foreach (var a in _beside)
            {
                if (!a.IsActive() || !a.IsHuman || a == h.Rider || Friendly(a, mount, h)) continue;
                if (a.GetCurrentActionStage(1) != Agent.ActionStage.AttackRelease) continue;
                if (!_swingers.TryGetValue(a, out var s)) _swingers[a] = s = new Swinger();
                if (s.Struck || s.Mount != null) continue;
                float p = a.GetCurrentActionProgress(1);
                if (p < BladeOut || p > BladePast) continue;
                var use = a.WieldedWeapon.IsEmpty ? null : a.WieldedWeapon.CurrentUsageItem;
                if (use != null && !use.IsMeleeWeapon) continue;
                float d = FromPlates(h, a.Position + Vec3.Up, out var plate);
                if (d > ArmReach + (use == null ? 0f : use.WeaponLength * 0.01f)) continue;
                var to = (plate - a.Position).AsVec2;
                if (to.LengthSquared > 0.01f && Vec2.DotProduct(to.Normalized(), a.LookDirection.AsVec2.Normalized()) < 0.5f) continue;
                s.Mount = mount;
            }
        }

        /// <summary>After the machines' loop, as a wreck leaves _hulls: the swings that are over and have struck nobody count on the plates.</summary>
        private void DealSwings()
        {
            if (_swingers.Count == 0) return;
            foreach (var kv in new List<KeyValuePair<Agent, Swinger>>(_swingers))
            {
                var a = kv.Key;
                var s = kv.Value;
                if (!a.IsActive()) { _swingers.Remove(a); continue; }
                if (a.GetCurrentActionStage(1) == Agent.ActionStage.AttackRelease) { s.Far = Math.Max(s.Far, a.GetCurrentActionProgress(1)); continue; }
                _swingers.Remove(a);   // a flail's second clip is still the same swing
                if (s.Struck || s.Far < 0.5f || s.Mount == null || !s.Mount.IsActive() || !_hulls.TryGetValue(s.Mount, out var h)) continue;
                var w = a.WieldedWeapon;
                float whole = w.IsEmpty || w.CurrentUsageItem == null ? BareHands
                    : Math.Max(w.GetModifiedSwingDamageForCurrentUsage(), w.GetModifiedThrustDamageForCurrentUsage());
                float dealt = whole * WeaponMagic(a, false, false) * MeleeShare;
                _plateStrikes++;
                if (_plateStrikes <= 3 || a.IsMainAgent || h.Rider != null && h.Rider.IsMainAgent)
                    ModLog.Info("iron daemon: " + a.Name + " strikes the plates, " + whole.ToString("0") + " x " + MeleeShare.ToString("0.00") + Warded(h) + ", " + Math.Max(0f, s.Mount.Health - AfterWard(h, dealt)).ToString("0") + " left");
                Hurt(s.Mount, h, a, dealt, a.Position, Vec3.Up);
                if (a.IsMainAgent)
                    InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=dz_plates_struck}You strike the plates for {N} damage.")
                        .SetTextVariable("N", (int)Math.Round(AfterWard(h, dealt))).ToString()));
            }
        }

        private int _plateStrikes;

        /// <summary>His swing has struck someone, the hidden horse perhaps: it does not strike the plates as well.</summary>
        private void SwingFound(Agent attacker)
        {
            if (attacker == null || _hulls.Count == 0) return;
            if (!_swingers.TryGetValue(attacker, out var s)) _swingers[attacker] = s = new Swinger();   // some thrusts hit before the first tick has seen them
            s.Struck = true;
        }

        /// <summary>For a friend, a block, a parry and a hit alike.</summary>
        public override void OnMeleeHit(Agent attacker, Agent victim, bool isCanceled, AttackCollisionData collisionData)
        {
            if (victim != null) SwingFound(attacker);
        }
    }

    /// <summary>A blow or shot on the hidden horse is one on the machine's iron: the same shares as on the hull. The last step of a hit's damage.</summary>
    [PatchAtGameStart]
    [HarmonyPatch]
    internal static class HitsOnTheHiddenMount
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var model in new[] { typeof(TOR_Core.Models.TORAgentApplyDamageModel), typeof(CustomAgentApplyDamageModel) })
                yield return AccessTools.DeclaredMethod(model, "ApplyGeneralDamageModifiers");
        }

        private static void Postfix(ref AttackInformation __0, ref AttackCollisionData __1, ref float __result)
        {
            if (__result <= 0f || !__0.IsVictimAgentMount || __1.IsFallDamage) return;
            if (!IronDaemonMissionLogic.IsMachineItem(__0.VictimAgent?.SpawnEquipment?[EquipmentIndex.Horse].Item)) return;
            var weapon = __0.AttackerWeapon;
            if (__1.IsMissile && IronDaemonMissionLogic.NoShotOnMount(__0.AttackerAgent, __0.VictimAgent, __1.AffectorWeaponSlotOrMissileIndex, weapon.IsEmpty ? null : weapon.CurrentUsageItem))
            {
                __result = 0f;
                return;
            }
            __result = Math.Max(1f, __result * IronDaemonMissionLogic.WardOnMount(__0.VictimAgent, __0.AttackerAgent)
                * IronDaemonMissionLogic.WeaponMagic(__0.AttackerAgent, __1.IsMissile, __0.VictimAgent.RiderAgent != null) * (!__1.IsMissile ? IronDaemonMissionLogic.MeleeShare
                : IronDaemonMissionLogic.Share(weapon.IsEmpty ? null : weapon.Item, weapon.IsEmpty ? null : weapon.CurrentUsageItem)));
        }
    }

    /// <summary>The Hellbound machine's shot is part magic whoever drives: TOR goes by a hero's drawn weapon (the player's is sheathed) or by the troop.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TORAgentApplyDamageModel), nameof(TORAgentApplyDamageModel.CreateAgentPropertyContainer))]
    internal static class HellboundShotIsMagic
    {
        private static void Postfix(Agent __0, PropertyMask __1, AttackTypeMask __2, ref AgentPropertyContainer __result)
        {
            if (__1 != PropertyMask.Attack || __2 != AttackTypeMask.Ranged || __0?.MountAgent == null) return;
            if (!IronDaemonMissionLogic.IsHellboundItem(__0.MountAgent.SpawnEquipment?[EquipmentIndex.Horse].Item)) return;
            var parts = __result.DamageProportions;
            Array.Clear(parts, 0, parts.Length);
            parts[(int)DamageType.Physical] = 0.6f;
            parts[(int)DamageType.Magical] = 0.4f;
        }
    }

    /// <summary>TOR's cannonball and torpedo blasts reach the machines as well.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TOR_Core.BattleMechanics.Firearms.FirearmsMissionLogic), "ApplySplashDamage")]
    internal static class BlastsOnMachines
    {
        private static void Postfix(Agent __0, Vec3 __1, float __2, int __3)
        {
            try { IronDaemonMissionLogic.Blast(__0, __1, __2, __3, false); }
            catch (Exception ex) { ModLog.Error("iron daemon: a blast: " + ex.Message); }
        }
    }

    /// <summary>TOR's damaging spells reach the machines and their crews (Spell). Everything but men is left out where TOR deals them.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TOR_Core.Utilities.TORMissionHelper), nameof(TOR_Core.Utilities.TORMissionHelper.DamageAgents))]
    internal static class SpellsOnMachines
    {
        // agents, minDamage, maxDamage, damager, targetType, triggeredeffectTemplate, damageType, hasShockWave, impactPosition, originSpellTemplate, castId
        private static void Prefix(ref IEnumerable<Agent> __0, int __1, int __2, Agent __3, TargetType __4, TriggeredEffectTemplate __5, DamageType __6, bool __7, Vec3 __8, AbilityTemplate __9)
        {
            try { IronDaemonMissionLogic.Spell(ref __0, __1, __2, __3, __4, __5, __6, __7, __8, __9); }
            catch (Exception ex) { ModLog.Error("iron daemon: a spell: " + ex.Message); }
        }
    }

    /// <summary>Whether a spell names its targets: a machine beside one it names is not struck.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TriggeredEffect), nameof(TriggeredEffect.Trigger))]
    internal static class SpellsWithNamedTargets
    {
        private static void Prefix(MBList<Agent> __4) => IronDaemonMissionLogic.TargetsNamed = __4 != null;

        private static void Finalizer() => IronDaemonMissionLogic.TargetsNamed = false;
    }

    /// <summary>TOR's burning on a machine's driver (DriverDamaged).</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(TOR_Core.Extensions.AgentExtensions), nameof(TOR_Core.Extensions.AgentExtensions.ApplyDamage))]
    internal static class DamageToDrivers
    {
        // agent, damageAmount, impactPosition, damager, doBlow, hasShockWave, originatesFromAbility
        private static bool Prefix(Agent __0, int __1, bool __4)
        {
            try
            {
                if (__0 == null || !__0.IsHuman || __0.MountAgent == null) return true;
                return Mission.Current?.GetMissionBehavior<IronDaemonMissionLogic>()?.DriverDamaged(__0, __1, __4) != false;
            }
            catch (Exception ex)
            {
                ModLog.Error("iron daemon: damage to a driver: " + ex.Message);
                return true;
            }
        }
    }

    /// <summary>No blow throws a driver from his machine: he stands inside it.</summary>
    [PatchAtGameStart]
    [HarmonyPatch(typeof(Agent), nameof(Agent.RegisterBlow))]
    internal static class DriversKeepTheirSeat
    {
        private static void Prefix(Agent __instance, ref Blow __0)
        {
            if ((__0.BlowFlag & BlowFlags.CanDismount) == 0 || !__instance.IsHuman) return;
            if (IronDaemonMissionLogic.IsMachineItem(__instance.MountAgent?.SpawnEquipment?[EquipmentIndex.Horse].Item)) __0.BlowFlag &= ~BlowFlags.CanDismount;
        }
    }
}
