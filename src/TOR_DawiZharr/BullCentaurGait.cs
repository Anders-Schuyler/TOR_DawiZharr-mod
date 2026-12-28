// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;
using System.Collections.Generic;
using TaleWorlds.Library;

namespace TOR_DawiZharr
{
    /// <summary>A pose to read and change: the game's finished clip in battle, a list of numbers in the check outside the game (tools/oneoff/bull_centaur/gait_check).</summary>
    internal interface IPose
    {
        void Get(sbyte bone, out Mat3 turn, out Vec3 at);   // in the figure's space
        void Set(sbyte bone, Mat3 local);                   // the turn on its parent
        void Place(Vec3 hips);                              // where the hips are, in the figure's space
    }

    /// <summary>The skeleton at rest: every bone's frame in the figure's space, found by name.</summary>
    internal sealed class Rest
    {
        public readonly Dictionary<string, sbyte> Index = new Dictionary<string, sbyte>();
        public Mat3[] Turn;
        public Vec3[] At;
        public sbyte[] Parent;

        public bool IsBullCentaur => Index.ContainsKey("c_level") && Index.ContainsKey("c_l_hoof") && Index.ContainsKey("c_r_hoof");
    }

    /// <summary>
    /// How a Bull Centaur goes: walk, trot and gallop on four legs, set over the man's clip after the engine has finished it. The rhythm, the order of the hooves, how high and
    /// far they swing and how the body rocks were measured on the game's own horse (tpacx --clip, 2026-12-27) and made to his size. From a slow walk on nothing of the man's
    /// run is left: his legs are all ours, his hips no longer bob to a man's steps, and unless he strikes or parries his arms and back hold still instead of pumping (a slow
    /// average of the clip). Each hoof's place comes first, then the angles that bring it there. Pure maths, no engine calls: it runs on the animation's threads.
    /// </summary>
    internal sealed class Gait
    {
        private const int Man = 28;             // the bones the man's clips move

        // written by the mission's tick, read by the animation
        public float Phase, Pace, Swing, Time;
        public bool Busy;                        // striking, parrying, reeling: the clip has his arms
        public bool TwoHands;                    // a weapon in the right hand that the left should hold too
        public float Highest = 9f;               // how far up the haft the left hand may go, metres at his own size from the right hand: below the weapon's head
        public float Slide;                      // how far the weapon goes up through his hands while he stands, so that he holds it further down (Anders 2026-12-28)
        public float Slid;                       // how far it is now: whoever places the weapon adds it along the haft
        public float HeldAt;                     // how far up it holds
        public bool Sideways;                    // the man's steps fit better there
        public bool Rises = true;                // false once the log shows that the engine does not take the hips' place
        public float Miss, Missed;               // the left fist from the haft: as the clip has it, as we leave it
        public float AskedHind, AskedFront, AskedRise;      // the left thighs' turns and the hips' way up, for the log

        public Rest Rest => _rest;
        private readonly Rest _rest;
        private readonly sbyte _level, _barrel, _loin, _croup, _tail, _tail1, _tail2;
        private readonly sbyte[][] _hind = new sbyte[2][], _front = new sbyte[2][];
        private readonly sbyte[] _carry;         // back and arms, without neck and head: he looks where the game has him look
        private readonly Mat3[] _turn = new Mat3[Man], _mean = new Mat3[Man], _local = new Mat3[Man], _now = new Mat3[Man];
        private readonly Vec3[] _place = new Vec3[Man];
        private readonly sbyte _elbow, _shoulder, _hand, _item, _other, _otherElbow, _otherHand;
        private static readonly Vec3 Fist = new Vec3(0.0489f, 0.0335f, -0.0233f);      // the middle of his closed left fist, in the hand bone's frame (haft.py)
        private static readonly Vec3 FistAxis = new Vec3(0.4508f, -0.0710f, -0.8898f);   // and the way a haft lies in it
        private readonly Vec3[] _at = new Vec3[Man];
        private Vec3 _meanHips;
        private bool _seeded;
        private float _since, _calm, _own, _ease;

        public Gait(Rest rest)
        {
            _rest = rest;
            var i = rest.Index;
            _level = i["c_level"]; _barrel = i["c_barrel"]; _loin = i["c_loin"]; _croup = i["c_croup"];
            _tail = i["c_tail"]; _tail1 = i["c_tail1"]; _tail2 = i["c_tail2"];
            for (int s = 0; s < 2; s++)
            {
                string side = s == 0 ? "l" : "r";
                _hind[s] = new[] { i["c_" + side + "_femur"], i["c_" + side + "_tibia"], i["c_" + side + "_cannon"], i["c_" + side + "_hoof"] };
                _front[s] = new[] { i[side + "_thigh"], i[side + "_calf"], i[side + "_foot"] };
            }
            var carry = new List<sbyte>();
            foreach (var n in new[] { "spine", "spine1", "spine2", "l_clavicle", "l_upperarm_twist", "l_upperarm_twist1", "l_foretwist", "l_foretwist1", "l_hand",
                                      "r_clavicle", "r_upperarm_twist", "r_upperarm_twist1", "r_foretwist", "r_foretwist1", "r_hand" }) carry.Add(i[n]);
            _carry = carry.ToArray();
            _shoulder = i["l_upperarm_twist"]; _other = i["r_upperarm_twist"]; _otherElbow = i["r_foretwist"]; _otherHand = i["r_hand"]; _elbow = i["l_foretwist"]; _hand = i["l_hand"]; _item = i["r_finger0"];
        }

        // paces in metres a second at the size of his skeleton (in battle he is 1.28 times that)
        public static float Trot(float pace) => Smooth((Math.Abs(pace) - 1.3f) / 0.8f);
        public float Gallops => Gallop(Pace) * _own;
        public static float Gallop(float pace) => Smooth((pace - 2.8f) / 1.2f);

        /// <summary>A value that goes with the pace, between the paces of <see cref="Paces"/>.</summary>
        private static float Along(float v, float[] at)
        {
            for (int k = 1; k < Paces.Length; k++)
                if (v < Paces[k]) return Lerp(at[k - 1], at[k], (v - Paces[k - 1]) / (Paces[k] - Paces[k - 1]));
            return at[at.Length - 1];
        }

        //                                              stand  walk   trot   canter gallop full
        private static readonly float[] Paces =       { 0f,    1.4f,  2.6f,  4.0f,  6.5f,  8.5f };
        private static readonly float[] Grounded =    { 0.66f, 0.60f, 0.45f, 0.33f, 0.24f, 0.20f };   // the share of a stride a hoof is on the ground
        private static readonly float[] Reach =       { 0.14f, 0.27f, 0.32f, 0.34f, 0.35f, 0.36f };   // half the way it goes back there
        private static readonly float[] Height =      { 0.04f, 0.08f, 0.14f, 0.24f, 0.30f, 0.32f };   // how high it swings forward
        private static readonly float[] Fold =        { 0.35f, 0.55f, 0.75f, 1.00f, 1.20f, 1.25f };   // and how far it is folded up

        /// <summary>One tick further: pace in metres a second along the way he faces (backwards negative).</summary>
        public void Step(float pace, float dt)
        {
            Time += dt;
            if (Time > 1000f) Time -= 1000f;
            _since += dt;
            Pace += (pace - Pace) * Math.Min(1f, dt * 5f);
            float v = Math.Abs(Pace);
            Swing += ((v < 0.12f ? 0f : Along(v, Reach)) - Swing) * Math.Min(1f, dt * 6f);
            _calm = Clamp01(_calm + dt * (Busy ? -10f : 2.5f));
            _ease = Clamp01(_ease + dt * (Busy ? -5f : 2f));                   // slower than _calm: the weapon runs through his hands, it does not jump
            _own += ((Sideways ? 0f : Smooth((v - 0.25f) / 0.6f)) - _own) * Math.Min(1f, dt * 8f);
            Phase += pace * dt / Stride(v);
            Phase -= (float)Math.Floor(Phase);
        }

        public float Stride(float v) => Math.Max(0.45f, 2f * Math.Max(Swing, 0.14f) / Along(v, Grounded));      // so long that a hoof on the ground does not slide

        public void Apply<T>(ref T pose) where T : IPose
        {
            float v = Math.Abs(Pace), g = Gallop(Pace), trot = Trot(Pace) * (1f - g), own = _own, down = Along(v, Grounded), high = Along(v, Height), fold = Along(v, Fold);
            const double Turn = 2.0 * Math.PI;
            float Wave(double late, int times = 1) => (float)Math.Cos(Turn * times * (Phase - late));

            // the man's pose, and its slow average: a run comes and goes three times a second, how he carries himself stays
            for (sbyte b = 0; b < Man; b++) { pose.Get(b, out _turn[b], out _at[b]); _turn[b].Orthonormalize(); }
            float k = _seeded ? Math.Min(1f, _since / 0.45f) : 1f;
            _since = 0f;
            _seeded = true;
            _meanHips = _meanHips + (_at[0] - _meanHips) * k;
            _mean[0] = k >= 1f ? _turn[0] : Mix(_mean[0], _turn[0], k);
            for (sbyte b = 1; b < Man; b++) _local[b] = _turn[_rest.Parent[b]].TransformToLocal(_turn[b]);
            foreach (var b in _carry)
            {
                var now = _local[b];
                _mean[b] = k >= 1f ? now : Mix(_mean[b], now, k);
                if (own * _calm > 0.01f) pose.Set(b, _local[b] = Mix(now, _mean[b], own * _calm));
            }

            // the body: in the gallop the forehand is highest as the hind hooves land, and dips as the front ones carry him; the back bends as the hind legs reach under him
            float rise = Rises ? own * (g * (-0.045f + 0.05f * Wave(0.02)) + trot * (-0.02f + 0.018f * Wave(0.40, 2))) : 0f;
            float barrel = own * (g * (0.03f + 0.13f * Wave(0.02)) + trot * 0.012f * Wave(0.3, 2)), bend = own * g * 0.20f * Wave(-0.06);
            float loin = barrel + bend * 0.45f, croup = loin + bend * 0.55f;
            var hips = Mix(_turn[0], Pitch(g * 0.05f * Wave(0.08)).TransformToParent(_mean[0]), own);
            var hipsAt = _at[0] + (_meanHips - _at[0]) * (Rises ? own : 0f) + new Vec3(0f, 0f, rise);
            AskedRise = hipsAt.z - _at[0].z;
            if (own > 0.01f)
            {
                pose.Set(0, hips);
                if (Rises) pose.Place(hipsAt);
            }
            pose.Set(_level, hips.TransformToLocal(Mat3.Identity));      // must be set: a bone left alone takes no turns for those that hang on it (run 5)
            pose.Set(_barrel, Pitch(barrel));
            pose.Set(_loin, Pitch(loin - barrel));
            pose.Set(_croup, Pitch(croup - loin));
            var levelAt = hipsAt + hips.TransformToParent(Off(_level, 0, true));
            var croupAt = levelAt + Off(_barrel, _level) + Turned(barrel, Off(_loin, _barrel)) + Turned(loin, Off(_croup, _loin));

            for (int s = 0; s < 2; s++)
            {
                // walk: left hind, left front, right hind, right front; trot: crosswise in pairs; gallop: left hind, right hind, left front, right front, then all in the air
                Hoof(Frac(Phase + (s == 0 ? 0f : Lerp(0.5f, 0.875f, g))), down, high, fold, out float fore, out float lift, out float curl);
                var b = _hind[s];
                Vec3 shin = Off(b[1], b[0]), hock = Off(b[2], b[1]), foot = Off(b[3], b[2]), hip = croupAt + Turned(croup, Off(b[0], _croup));
                float cannon = 0.9f * fore - curl;
                Vec3 want = _rest.At[b[3]] + new Vec3(0f, fore, lift) - Turned(cannon, foot) - hip;
                Bend(shin, hock, want.y, want.z, out float a1, out float a2);
                pose.Set(b[0], Pitch(a1 - croup));
                pose.Set(b[1], Pitch(a2 - a1));
                pose.Set(b[2], Pitch(cannon - a2));
                pose.Set(b[3], Pitch(-0.8f * curl - cannon));
                if (s == 0) AskedHind = a1;
            }
            for (int s = 0; s < 2 && own > 0.01f; s++)
            {
                float off = s == 0 ? Lerp(Lerp(0.75f, 0.5f, Trot(Pace)), 0.64f, g) : Lerp(Lerp(0.25f, 0f, Trot(Pace)), 0.51f, g);
                Hoof(Frac(Phase + off), down, high * 1.05f, fold, out float fore, out float lift, out float curl);
                var b = _front[s];
                Mat3 thigh = _turn[b[0]], calf = _turn[b[1]], hoof = _turn[b[2]];
                Vec3 want = _rest.At[b[2]] + new Vec3(0f, fore, lift) - hipsAt - hips.TransformToParent(Off(b[0], 0, true));
                Bend(_rest.At[b[1]] - _rest.At[b[0]], _rest.At[b[2]] - _rest.At[b[1]], want.y, want.z, out float a1, out float a2);
                Mat3 t1 = Mix(thigh, Pitched(a1, b[0]), own), t2 = Mix(calf, Pitched(a2, b[1]), own), t3 = Mix(hoof, Pitched(-1.1f * curl, b[2]), own);
                pose.Set(b[0], hips.TransformToLocal(t1));
                pose.Set(b[1], t1.TransformToLocal(t2));
                pose.Set(b[2], t2.TransformToLocal(t3));
                if (s == 0) AskedFront = a1;
            }

            Miss = Missed = Slid = 0f;
            if (TwoHands) Grasp(ref pose, hips, hipsAt);

            // the tail: hanging and swishing when he stands, out behind him when he runs
            float back = -0.10f - 0.75f * Clamp01(v / 7f), sway = 0.16f * (float)Math.Sin(Time * 1.7 + Alternate) * (1f - 0.6f * g), wave = 0.12f * g * Wave(0.25);
            pose.Set(_tail, Swung(back + wave - croup, sway));
            pose.Set(_tail1, Swung(0.10f + wave, sway * 1.3f));
            pose.Set(_tail2, Swung(0.10f + wave, sway * 1.5f));
        }

        /// <summary>
        /// The man's clips bring the left hand near the haft, not onto it, and as far up as a man's long spear allows: on a great axe that is inside the head. The haft goes
        /// through the right hand's item bone along its third axis. The fist goes onto it, as far from the right hand as
        /// <see cref="Spread"/> says and no higher than <see cref="Highest"/>; the hand
        /// turns until the haft lies through the fist. Where the clip has the hand well away from
        /// the haft, it means it: then it is left alone.
        /// </summary>
        private void Grasp<T>(ref T pose, Mat3 hips, Vec3 hipsAt) where T : IPose
        {
            for (sbyte b = 0; b < Man; b++)
            {
                sbyte p = _rest.Parent[b];
                _now[b] = p < 0 ? hips : _now[p].TransformToParent(_local[b]);
                _place[b] = p < 0 ? hipsAt : _place[p] + _now[p].TransformToParent(_turn[p].TransformToLocal(_at[b] - _at[p]));
            }
            Vec3 along = _now[_item].u, fist = _place[_hand] + _now[_hand].TransformToParent(Fist);
            along.Normalize();
            float up = Vec3.DotProduct(fist - _place[_item], along);
            Vec3 near = _place[_item] + along * up;
            Miss = Missed = (near - fist).Length;
            HeldAt = up;
            float w = 1f - Smooth((Miss - 0.18f) / 0.12f);
            if (w < 0.01f) return;
            Slid = Slide * Smooth(up / 0.45f) * Smooth(_ease) * w;
            float want = Math.Min(Spread(up), Highest + Slid);

            // how far along the haft the left arm reaches without going straight; what it lacks the right hand goes up the haft, weapon and all (not in a blow: that is the clip's)
            Vec3 grip = _now[_hand].TransformToParent(FistAxis), haft = Vec3.DotProduct(grip, along) < 0f ? along * -1f : along;
            Vec3 held = Product(Between(grip, haft), _now[_hand]).TransformToParent(Fist);
            float at = Within(want, _place[_item] - held - _place[_shoulder], along, Length(_shoulder, _elbow, _hand), up), lift = 0f;
            if (up < 0f && at > want)
            {
                lift = Math.Min(at - want, 0.20f) * _calm * w;
                lift = Math.Max(0f, Within(lift, _place[_otherHand] - _place[_other], along, Length(_other, _otherElbow, _otherHand), 0f));
                if (lift > 0.002f)
                {
                    Bring(ref pose, _other, _otherElbow, _otherHand, _place[_otherHand] + along * lift, _now[_otherHand], new Vec3(0f, 0f, 0f));
                    _place[_item] += along * lift;
                }
            }
            HeldAt = up + (at - up) * w - lift;
            Vec3 aim = fist + (_place[_item] + along * (at - lift) - fist) * w, apart = _place[_shoulder] - _place[_other];
            apart.Normalize();
            apart *= Math.Max(0f, Math.Min(1.5f, 6f * (Math.Abs(up) - Math.Abs(HeldAt))));      // hands closer together than the clip has them: the elbow goes out, not into his chest
            Mat3 hand = Product(Between(grip, grip + (haft - grip) * w), _now[_hand]);
            Bring(ref pose, _shoulder, _elbow, _hand, aim - hand.TransformToParent(Fist), hand, apart);
            Missed = (aim - _place[_hand] - _now[_hand].TransformToParent(Fist)).Length;
        }

        private float Length(sbyte shoulder, sbyte elbow, sbyte hand) => (_place[elbow] - _place[shoulder]).Length + (_place[hand] - _place[elbow]).Length;

        /// <summary>The place on a line (from a shoulder: start, direction) nearest the wanted one that an arm of this length reaches with the elbow still a little bent.</summary>
        private static float Within(float want, Vec3 start, Vec3 along, float arm, float otherwise)
        {
            float middle = -Vec3.DotProduct(start, along), reach = 0.965f * arm, half = reach * reach - (start + along * middle).LengthSquared;
            if (half <= 0f) return otherwise;
            half = (float)Math.Sqrt(half);
            return Math.Max(middle - half, Math.Min(middle + half, want));
        }

        /// <summary>
        /// Brings a wrist to a place: upper arm and forearm bend for it as an arm does, the elbow on the side where the clip has it, pushed further to one side if asked; the
        /// hand is turned as given.
        /// </summary>
        private void Bring<T>(ref T pose, sbyte first, sbyte second, sbyte last, Vec3 target, Mat3 hand, Vec3 aside) where T : IPose
        {
            Vec3 shoulder = _place[first], elbow = _place[second], wrist = _place[last], to = target - shoulder;
            float upper = (elbow - shoulder).Length, fore = (wrist - elbow).Length;
            float far = Math.Max(Math.Abs(upper - fore) + 0.02f, Math.Min(upper + fore - 0.002f, to.Length));
            to.Normalize();
            Vec3 side = Between(wrist - shoulder, to).TransformToParent(elbow - shoulder);
            side -= to * Vec3.DotProduct(side, to);
            if (side.Length < 0.005f) side = new Vec3(0f, 0f, -1f) - to * -to.z;                // an arm quite straight: down
            side.Normalize();
            side += aside;
            side -= to * Vec3.DotProduct(side, to);
            side.Normalize();
            float cos = (upper * upper + far * far - fore * fore) / (2f * upper * far), sin = (float)Math.Sqrt(Math.Max(0f, 1f - cos * cos));
            Vec3 bent = shoulder + (to * cos + side * sin) * upper, end = shoulder + to * far;
            Mat3 armTurn = Between(elbow - shoulder, bent - shoulder), foreTurn = Product(Between(armTurn.TransformToParent(wrist - elbow), end - bent), armTurn);
            Mat3 arm = Product(armTurn, _now[first]), forearm = Product(foreTurn, _now[second]), before = Product(foreTurn, _now[_rest.Parent[last]]);
            arm.Orthonormalize(); forearm.Orthonormalize(); before.Orthonormalize(); hand.Orthonormalize();
            pose.Set(first, _now[_rest.Parent[first]].TransformToLocal(arm));
            pose.Set(second, Product(armTurn, _now[_rest.Parent[second]]).TransformToLocal(forearm));
            pose.Set(last, before.TransformToLocal(hand));
            _now[last] = hand; _place[last] = end;
        }

        /// <summary>
        /// How far from the right hand the left one holds: a man's clips keep them 0.2 m apart to run and strike and 0.5 to 0.7 m to stand, too close for a body this broad
        /// (Anders 2026-12-28). Wider apart, always on the haft's leather (0.36 below the right hand, 0.665 above, build_centaur_weapons.py; the great axe's
        /// upper leather is lower: <see cref="Highest"/>), and without a jump where a clip brings the left hand past the right.
        /// </summary>
        private static float Spread(float up)
        {
            return up < 0f ? -Math.Max(0.36f * Math.Min(1f, up / -0.13f), -up - 0.12f) : Math.Max(0.665f * Math.Min(1f, up / 0.45f), up - 0.10f);
        }

        /// <summary>First one turn, then the other: the turn b in the space of a.</summary>
        private static Mat3 Product(Mat3 a, Mat3 b) => a.TransformToParent(b);

        /// <summary>The shortest turn that brings one direction to another.</summary>
        private static Mat3 Between(Vec3 from, Vec3 to)
        {
            from.Normalize(); to.Normalize();
            var axis = Vec3.CrossProduct(from, to);
            float s = axis.Length, c = Vec3.DotProduct(from, to);
            if (s < 1e-5f) return Mat3.Identity;
            axis *= 1f / s;
            Vec3 Turned(Vec3 v) => v * c + Vec3.CrossProduct(axis, v) * s + axis * (Vec3.DotProduct(axis, v) * (1f - c));
            return new Mat3(Turned(new Vec3(1f, 0f, 0f)), Turned(new Vec3(0f, 1f, 0f)), Turned(new Vec3(0f, 0f, 1f)));
        }

        public float Alternate;                  // so that a line of them does not swish as one

        /// <summary>
        /// Where a hoof is in its stride: on the ground it goes back evenly; then it leaves the ground still going back, is folded up, swung out ahead and comes back to meet the ground.
        /// </summary>
        private void Hoof(float ph, float down, float high, float fold, out float fore, out float lift, out float curl)
        {
            lift = curl = 0f;
            if (ph < down) { fore = Swing * (1f - 2f * ph / down); return; }
            float w = (ph - down) / (1f - down), w2 = w * w, w3 = w2 * w, size = Math.Min(1f, Swing / 0.27f);
            float speed = -1.4f * Swing * (1f - down) / down, up = (float)Math.Sin(Math.PI * Math.Pow(w, 0.85)) * size;
            fore = Swing * (6f * w2 - 4f * w3 - 1f) + speed * (w3 - 2f * w2 + w + w3 - w2);
            lift = high * up;
            curl = fold * up;
        }

        /// <summary>Two bones to a place, the joint between them forward: how far each turns from rest, about the axis across him.</summary>
        private static void Bend(Vec3 upper, Vec3 lower, float y, float z, out float a1, out float a2)
        {
            double l1 = Math.Sqrt(upper.y * upper.y + upper.z * upper.z), l2 = Math.Sqrt(lower.y * lower.y + lower.z * lower.z);
            double d = Math.Max(Math.Abs(l1 - l2) + 0.02, Math.Min(l1 + l2 - 0.004, Math.Sqrt(y * y + z * z)));
            double line = Math.Atan2(z, y), open = Math.Acos(Math.Max(-1.0, Math.Min(1.0, (l1 * l1 + d * d - l2 * l2) / (2.0 * l1 * d)))), t = line + open;
            a1 = Near(t - Math.Atan2(upper.z, upper.y));
            a2 = Near(Math.Atan2(d * Math.Sin(line) - l1 * Math.Sin(t), d * Math.Cos(line) - l1 * Math.Cos(t)) - Math.Atan2(lower.z, lower.y));
        }

        private Vec3 Off(sbyte bone, sbyte parent, bool inParent = false)
        {
            var d = _rest.At[bone] - _rest.At[parent];
            return inParent ? _rest.Turn[parent].TransformToLocal(d) : d;
        }

        private Mat3 Pitched(float a, sbyte bone) => Pitch(a).TransformToParent(_rest.Turn[bone]);

        private static Mat3 Mix(Mat3 a, Mat3 b, float w)
        {
            if (w >= 0.999f) return b;
            var m = Mat3.Lerp(a, b, w);
            m.Orthonormalize();
            return m;
        }

        internal static Mat3 Pitch(float a)
        {
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            return new Mat3(new Vec3(1f, 0f, 0f), new Vec3(0f, c, s), new Vec3(0f, -s, c));
        }

        private static Mat3 Swung(float back, float side)
        {
            float c = (float)Math.Cos(side), s = (float)Math.Sin(side);
            var roll = new Mat3(new Vec3(c, 0f, s), new Vec3(0f, 1f, 0f), new Vec3(-s, 0f, c));
            return Pitch(back).TransformToParent(roll);
        }

        private static Vec3 Turned(float a, Vec3 v)
        {
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            return new Vec3(v.x, v.y * c - v.z * s, v.y * s + v.z * c);
        }

        private static float Near(double a)
        {
            while (a > Math.PI) a -= 2.0 * Math.PI;
            while (a < -Math.PI) a += 2.0 * Math.PI;
            return (float)a;
        }

        private static float Frac(float x) => x - (float)Math.Floor(x);
        private static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;
        private static float Smooth(float x) { x = Clamp01(x); return x * x * (3f - 2f * x); }
        private static float Lerp(float a, float b, float x) => a + (b - a) * Clamp01(x);
    }
}
