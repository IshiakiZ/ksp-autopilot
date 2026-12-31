using System;
using System.Collections.Generic;
using System.Reflection;
using Expansions.Serenity;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// What the player tied to the throttle or to a key: a rotor's speed, a blade's angle. The game would go on setting it by them, against the
    /// autopilot; so it is taken out of the game's list of such ties while the autopilot has the craft, and the list made anew after.
    /// </summary>
    static class Ties
    {
        public static void Off(Vessel v, List<ModuleRoboticServoRotor> rotors, List<ModuleControlSurface> blades)
        {
            AxisGroupsModule g = v.FindVesselModuleImplementing<AxisGroupsModule>(); if (g == null || g.AxisGroups == null) return;
            foreach (KeyValuePair<int, BaseAxisFieldList> k in g.AxisGroups)
                for (int i = k.Value.Count - 1; i >= 0; i--) { object of = k.Value[i].host; if (of is ModuleRoboticServoRotor r && rotors.Contains(r) || of is ModuleControlSurface s && blades.Contains(s)) k.Value.RemoveAt(i); }
        }
        public static void On(Vessel v) { if (v != null && v.loaded) v.FindVesselModuleImplementing<AxisGroupsModule>()?.BuildAxisGroups(); }
        static readonly FieldInfo braking = typeof(BaseServo).GetField("servoIsBraking", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        /// <summary>The craft's controllers (KAL-1000) that move any of these, which would set the blades again and again; all others go on.</summary>
        public static void Players(Vessel v, List<ModuleRoboticServoRotor> rotors, List<ModuleControlSurface> blades, List<ModuleRoboticController> into)
        {
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules)
            {
                if (!(m is ModuleRoboticController c) || !c.controllerEnabled) continue; bool ours = false; foreach (ModuleRoboticServoRotor r in rotors) if (r != null && c.HasPart(r.part)) { ours = true; break; }
                if (!ours) foreach (ModuleControlSurface s in blades) if (s != null && c.HasPart(s.part)) { ours = true; break; } if (ours) { into.Add(c); c.controllerEnabled = false; }
            }
        }
        /// <summary>
        /// A motor held to what it has to give: the game takes current or fuel by the most it may turn with, not by what it does. Half as much again as
        /// the blades hold against it; all of it as soon as it falls behind.
        /// </summary>
        public static double Motor(ModuleRoboticServoRotor t, double load, double share, double dt)
        {
            double most = Math.Max(1e-3, t.maxTorque), want = Math.Abs(t.normalizedOutput) < 0.95 ? 1 : Math.Max(0.06, Math.Min(1, 1.6 * load / most + 0.02)); share = want > share ? Math.Min(want, share + 4 * dt) : Math.Max(want, share - 0.4 * dt);
            if (Math.Abs(t.servoMotorLimit - 100 * share) > (share > 0.99 ? 0.5 : 2)) t.Fields["servoMotorLimit"].SetValue((float)(100 * share), t); return share;
        }
        /// <summary>How far from its rotor's axis a blade's lift takes hold, and its drag.</summary>
        public static void Arms(ModuleControlSurface s, Vector3 hub, Vector3 axis, out double lift, out double drag)
        {
            Transform t = s.part.partTransform; lift = Vector3.ProjectOnPlane(t.TransformPoint(s.part.CoLOffset) - hub, axis).magnitude; drag = Vector3.ProjectOnPlane(t.TransformPoint(s.part.CoPOffset) - hub, axis).magnitude;
        }
        /// <summary>How hard a blade holds against its rotor's turning (or turns it), kN m about the axis.</summary>
        public static double Load(ModuleControlSurface s, Vector3 hub, Vector3 axis)
        {
            Transform t = s.part.partTransform; float l = Vector3.Dot(Vector3.Cross(t.TransformPoint(s.part.CoLOffset) - hub, s.liftForce) + Vector3.Cross(t.TransformPoint(s.part.CoPOffset) - hub, s.dragForce), axis); return float.IsNaN(l) ? 0 : l;
        }
        /// <summary>A rotor's own brake let go: the game puts it on the same key as the wheels' brakes.</summary>
        public static void Loose(ModuleRoboticServoRotor t) { if (braking?.GetValue(t) is bool b && b) t.BrakeAction(new KSPActionParam(KSPActionGroup.None, KSPActionType.Deactivate)); }
    }

    /// <summary>
    /// Rotors that hold a craft up: their motors at full, their blades as steep as the lift asked for needs, each rotor by where it sits, so that
    /// a craft whose middle is not in the middle of its rotors hangs level all the same. The stick tips and turns it: the game gives it to each
    /// blade as it comes round, and here the rotors on one side are stood steeper than those on the other. Turned to the side, steeper are those
    /// that go one way round: the craft turns against what their motors have to hold; or a tail rotor's blades do it, if there is one.
    /// </summary>
    public sealed class Rotors
    {
        sealed class One { public ModuleRoboticServoRotor Rotor; public readonly List<ModuleControlSurface> Blades = new List<ModuleControlSurface>(); public double Most = 460, Reach, Arm, Held, Load, Motor = 1, Lifts, Slope, Drag, Peak = 12, Share = 1; public Vector3 Stick; }
        readonly List<One> all = new List<One>(); readonly List<One> sides = new List<One>(); readonly List<ModuleRoboticController> players = new List<ModuleRoboticController>();
        bool lay, even; double evenAt = double.NaN, bite, cap = 5, peak = 12, looked = -10, idle = double.NaN, weak = double.NaN, turn = 1, start = 1, mild, mixed = -10, slowest; const double Deg = 180 / Math.PI;
        static readonly FieldInfo hinge = typeof(ModuleLiftingSurface).GetField("baseTransform", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>The way they push, in the craft's own frame.</summary>
        public Vector3 Axis { get; private set; }
        /// <summary>What they lift with this moment, kN; the slowest one's share of its full speed; how steep the blades bite, degrees.</summary>
        public double Now { get; private set; } public double Turning { get; private set; } public double Bite => bite;
        /// <summary>They get no more current or fuel; they give all they have, and it is not enough.</summary>
        public bool Dry { get; private set; } public bool Short { get; private set; }
        public int Count => all.Count;
        /// <summary>How hard the whole stick turns the craft about each of its axes by its rotors, kN m.</summary>
        public Vector3 Can { get; private set; }
        /// <summary>What holds against its turning, kN m for each radian a second: a rotor that is tipped has its blades meet the air steeper on the side that goes down. And the twist that its rotors' drag puts on the craft about their axis, kN m.</summary>
        public Vector3 Holds { get; private set; } public double Twist { get; private set; }
        /// <summary>How fast the ends of its blades go at full speed, m/s (the slowest rotor's).</summary>
        public double Tips { get; private set; } = 1000;

        /// <summary>The rotors of a craft that stand upright as it stands or flies now; none: nothing.</summary>
        public static Rotors Of(Vessel v)
        {
            var r = new Rotors(); Vector3 up = Where.Up(v), right = v.ReferenceTransform.right, sum = Vector3.zero;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleRoboticServoRotor t) || !t.servoIsMotorized) continue; Vector3 a = p.partTransform.TransformDirection(t.GetMainAxis()).normalized; float d = Vector3.Dot(a, up); var o = new One { Rotor = t };
                    // (across the craft, upright: a tail rotor, which the stick turns it with)
                    bool tail = Mathf.Abs(d) < 0.8f; if (tail && Mathf.Abs(Vector3.Dot(a, right)) < 0.8f) continue;
                    Below(p, o.Blades, 3); if (o.Blades.Count < 2) continue; if (t.Fields["rpmLimit"] is BaseAxisField f && f.maxValue > 10) o.Most = f.maxValue; if (tail) r.sides.Add(o); else { r.all.Add(o); sum += a * Mathf.Sign(d) * o.Blades.Count; }
                    foreach (ModuleControlSurface s in o.Blades) { o.Reach = Math.Max(o.Reach, Vector3.ProjectOnPlane(s.part.partTransform.TransformPoint(s.velocityOffset) - p.partTransform.position, a).magnitude); o.Lifts += Math.Max(0.01, s.deflectionLiftCoeff); Ties.Arms(s, p.partTransform.position, a, out double arm, out double held); o.Arm = Math.Max(o.Arm, arm); o.Held = Math.Max(o.Held, held); } o.Lifts *= Math.Pow(o.Most / 460 * Math.Max(0.1, o.Reach), 2); o.Peak = PeakOf(o.Blades[0]); if (tail) continue; r.peak = Math.Min(r.peak, o.Peak);
                    if (o.Reach > 0.1) r.Tips = Math.Min(r.Tips, o.Most * Math.PI / 30 * o.Reach);
                }
            if (r.all.Count == 0 || sum.sqrMagnitude < 0.01f) return null; r.Axis = v.ReferenceTransform.InverseTransformDirection(sum.normalized); return r;
        }
        static void Below(Part p, List<ModuleControlSurface> into, int deep)
        {
            foreach (Part c in p.children)
            {
                bool more = deep > 1; foreach (PartModule m in c.Modules) { if (m is ModuleControlSurface s && s.displaceVelocity) into.Add(s); if (m is BaseServo) more = false; }
                if (more) Below(c, into, deep - 1);
            }
        }

        void Free(Vessel v) { freed = Planetarium.GetUniversalTime(); if (mine.Count == 0) { foreach (One o in all) { mine.Add(o.Rotor); its.AddRange(o.Blades); } foreach (One o in sides) { mine.Add(o.Rotor); its.AddRange(o.Blades); } } Ties.Off(v, mine, its); }
        readonly List<ModuleRoboticServoRotor> mine = new List<ModuleRoboticServoRotor>(); readonly List<ModuleControlSurface> its = new List<ModuleControlSurface>(); double freed;
        /// <summary>The craft's own sequences put off (they would set the blades too) and its fuel cells lit.</summary>
        public void Take(Vessel v) { Free(v); Ties.Players(v, mine, its, players); Ship.Power(v); Tail(true);
            // (turned as fast as it takes to hang with the blades at a third of what they can: big rotors at full speed would only twist a small craft round)
            double lifts = 0, turns = 1; foreach (One o in all) { foreach (ModuleControlSurface s in o.Blades) if (s != null) lifts += Slope(s, v, Math.Pow(o.Most * Math.PI / 30 * o.Reach, 2), 2); if (o.Rotor != null) turns = Math.Min(turns, Math.Abs(o.Rotor.normalizedOutput) * o.Rotor.rpmLimit / Math.Max(1, o.Most)); }
            start = lifts <= 0 ? 1 : Math.Max(0.45, Math.Min(1, Math.Sqrt(1.15 * v.totalMass * Ship.Pull(v) / (0.35 * peak * lifts)))); turn = v.LandedOrSplashed ? 0.08 : Math.Max(0.45, turns);
        }
        /// <summary>
        /// Rotors that go round the same way would spin the craft like a top, unless a tail rotor holds it: so, still slow, as many of them are turned
        /// about as evens them out, across from each other where there are four.
        /// </summary>
        void Even(Vessel v, double now)
        {
            if (even) return; if (double.IsNaN(evenAt)) evenAt = now; int n = all.Count; if (n < 2 || n > 12 || sides.Count > 0 || !v.LandedOrSplashed || now - evenAt > 8) { even = true; return; }
            Transform t = v.ReferenceTransform; Vector3 a = t.TransformDirection(Axis), x = Vector3.ProjectOnPlane(t.right, a).normalized, y = Vector3.Cross(a, x); double[] spin = new double[n], right = new double[n], ahead = new double[n]; double sum = 0, whole = 0, wide = 0.1;
            for (int i = 0; i < n; i++)
            {
                One o = all[i]; if (o.Rotor == null || o.Blades[0] == null || o.Blades[0].part == null || o.Blades[0].part.rb == null) { even = true; return; }
                double w = Vector3.Dot(o.Blades[0].part.rb.angularVelocity - v.rootPart.rb.angularVelocity, a); if (Math.Abs(w) < 0.8) return; Vector3 at = o.Rotor.part.partTransform.position - v.CoM;
                spin[i] = Math.Sign(w) * o.Lifts; sum += spin[i]; whole += o.Lifts; right[i] = Vector3.Dot(at, x); ahead[i] = Vector3.Dot(at, y); wide = Math.Max(wide, at.magnitude);
            }
            even = true; if (Math.Abs(sum) < 0.3 * whole) return; int best = 0; double least = double.MaxValue;
            for (int k = 0; k < 1 << n; k++)
            {
                double left = 0, l = 0, m = 0, turned = 0; for (int i = 0; i < n; i++) { double s = (k >> i & 1) != 0 ? -spin[i] : spin[i]; left += s; l += s * right[i]; m += s * ahead[i]; if ((k >> i & 1) != 0) turned += all[i].Lifts; }
                double cost = Math.Abs(left) + 0.1 * (Math.Abs(l) + Math.Abs(m)) / wide + 0.01 * turned; if (cost < least) { least = cost; best = k; }
            }
            int about = 0; for (int i = 0; i < n; i++) if ((best >> i & 1) != 0) { all[i].Rotor.ToggleMotorDirection(); about++; } Say.Log("hover: all its rotors go round one way, " + about + " of " + n + " turned about");
        }
        /// <summary>Its blades stand so far on edge that they cannot be stood flat.</summary>
        public bool OnEdge()
        {
            int bad = 0, n = 0; foreach (One o in all) foreach (ModuleControlSurface s in o.Blades)
            {
                if (s == null || o.Rotor == null || o.Rotor.vessel == null) continue; n++; Transform h = hinge?.GetValue(s) as Transform ?? s.part.partTransform; double e = Math.Acos(Math.Min(1, Math.Abs(Vector3.Dot(h.forward, o.Rotor.vessel.ReferenceTransform.TransformDirection(Axis))))) * Deg;
                if (e > Math.Max(Math.Abs(s.deployAngleLimits.x), Math.Abs(s.deployAngleLimits.y)) + 20) bad++;
            }
            return n > 0 && 2 * bad > n;
        }
        /// <summary>They turn fast enough to lift off with.</summary>
        public bool Ready => turn > start - 0.01 && Turning > 0.8;
        void Tail(bool on)
        {
            foreach (One o in sides)
            {
                ModuleRoboticServoRotor t = o.Rotor; if (t == null) continue; if (on) Ties.Loose(t); if (!on) { t.Fields["servoMotorLimit"].SetValue(0f, t); continue; } if (t.servoIsLocked) t.Fields["servoIsLocked"].SetValue(false, t); if (!t.servoMotorIsEngaged) t.Fields["servoMotorIsEngaged"].SetValue(true, t);
                if (t.servoMotorLimit < 99) t.Fields["servoMotorLimit"].SetValue(100f, t); if (t.Fields["rpmLimit"] is BaseAxisField f && f.maxValue > 10 && t.rpmLimit < 0.9f * f.maxValue) f.SetValue(f.maxValue, t);
            }
        }
        /// <summary>The blades flat and the motors off, until Run is asked again.</summary>
        public void Rest() { turn = 0.08; bite = 0; Can = Holds = Vector3.zero; Twist = 0; Tail(false); foreach (One o in all) { if (o.Rotor == null) continue; o.Rotor.Fields["servoMotorLimit"].SetValue(0f, o.Rotor); foreach (ModuleControlSurface s in o.Blades) if (s != null) s.deployAngle = 0f; } }
        /// <summary>The blades flat, the motors off (landed), and the craft's sequences on again.</summary>
        public void Leave(bool off)
        {
            foreach (ModuleRoboticController c in players) if (c != null) c.controllerEnabled = true; players.Clear(); if (off) Rest(); foreach (One o in all) if (o.Rotor != null) { Ties.On(o.Rotor.vessel); break; }
        }

        /// <summary>Each step: so much lift, kN, along the axis; not a number: turning, and the blades flat. Thrifty: as slow as holds it up with something in hand (on the way; by the ground at full speed, which answers the stick best).</summary>
        public void Run(Vessel v, double wanted, bool thrifty = false, Vector3 stick = default)
        {
            double now = Planetarium.GetUniversalTime(), dt = Math.Max(0.005, TimeWarp.fixedDeltaTime), pulls = 0, share = 1; bool look = now - looked > 0.035; if (look) looked = now; bool flat = double.IsNaN(wanted);
            Vector3 axis = v.ReferenceTransform.TransformDirection(Axis); Rigidbody body = v.rootPart != null ? v.rootPart.rb : null; if (body == null) return; Vector3 through = axis * Vector3.Dot(Where.AirSpeed(v), axis);
            if (now - freed > 1) Free(v); if (now - mixed > 0.1) { Mix(v, flat || lay || now - mixed > 5, flat); mixed = now; } lay = flat;
            double over = Vector3.ProjectOnPlane(Where.AirSpeed(v), axis).sqrMagnitude / 2, all1 = 0, most1 = 0, twist = 0;
            foreach (One o in all)
            {
                ModuleRoboticServoRotor t = o.Rotor; if (t == null || t.part == null || t.part.vessel != v) continue; double slope = 0, drag = 0, load = 0; Vector3 hub = t.part.partTransform.position;
                if (look)
                {
                    Ties.Loose(t); if (t.servoIsLocked) t.Fields["servoIsLocked"].SetValue(false, t); if (!t.servoMotorIsEngaged) t.Fields["servoMotorIsEngaged"].SetValue(true, t);
                    if (Math.Abs(t.rpmLimit - turn * o.Most) > 2) t.Fields["rpmLimit"].SetValue((float)(turn * o.Most), t);
                }
                share = Math.Min(share, Math.Abs(t.normalizedOutput)); most1 = Math.Max(most1, o.Share); double steep = flat ? bite : Math.Max(-o.Peak, Math.Min(o.Peak, bite * o.Share - Vector3.Dot(stick, o.Stick)));
                foreach (ModuleControlSurface s in o.Blades)
                {
                    if (s == null || s.part == null || s.part.rb == null) continue; Vector3 f = s.liftForce + s.dragForce; if (!float.IsNaN(f.x + f.y + f.z)) { pulls += Vector3.Dot(f, axis); load += Ties.Load(s, hub, axis); } if (!look) continue;
                    double fast = Set(s, axis, through, body, steep) + over, lifts1 = Slope(s, v, fast, bite * o.Share); slope += lifts1;
                    // (what holds against its turning: the blades' drag, and their lift, which leans back where the air comes down through the rotor)
                    drag += Brake(s, v, fast, bite * o.Share) * o.Held + lifts1 * o.Arm * Vector3.Dot(through, axis) / Math.Sqrt(Math.Max(25, fast));
                }
                twist += load; load = Math.Abs(load); o.Load = Math.Max(load, o.Load + (load - o.Load) * Math.Min(1, dt / 1.5)); if (look) o.Motor = Ties.Motor(t, o.Load, o.Motor, 0.04);
                if (look) { o.Slope = o.Slope <= 0 ? slope : o.Slope + 0.25 * (slope - o.Slope); o.Drag = o.Drag <= 0 ? drag : o.Drag + 0.25 * (drag - o.Drag); } all1 += o.Slope * o.Share;
            }
            // (a tail rotor: its blades stand as the stick asks, the one way or the other)
            if (look) foreach (One o in sides)
            {
                ModuleRoboticServoRotor t = o.Rotor; if (t == null || t.part == null || t.part.vessel != v) continue; Ties.Loose(t); Vector3 a = t.part.partTransform.TransformDirection(t.GetMainAxis()).normalized, past = a * Vector3.Dot(Where.AirSpeed(v), a), hub = t.part.partTransform.position; double slope = 0, load = 0, steep = -Vector3.Dot(stick, o.Stick);
                foreach (ModuleControlSurface s in o.Blades) if (s != null && s.part != null && s.part.rb != null) { slope += Slope(s, v, Set(s, a, past, body, steep), steep); load += Ties.Load(s, hub, a); } load = Math.Abs(load); o.Load = Math.Max(load, o.Load + 0.03 * (load - o.Load)); o.Motor = Ties.Motor(t, o.Load, o.Motor, 0.04); o.Slope = o.Slope <= 0 ? slope : o.Slope + 0.25 * (slope - o.Slope);
            }
            Now += (pulls - Now) * Math.Min(1, 10 * dt); Twist += (twist - Twist) * Math.Min(1, 4 * dt); Turning = share; double weight = v.totalMass * Ship.Pull(v);
            // (steeper as long as the motors keep their speed, flatter when they labour)
            cap = share < 0.78 ? Math.Max(1.5, Math.Min(cap, Math.Max(bite, 1.5)) - 10 * dt * Math.Min(1, (0.78 - share) / 0.1)) : Math.Min(peak / Math.Max(1, most1), cap + 2 * dt);
            if (flat) { bite += Math.Max(-20 * dt, Math.Min(20 * dt, 0 - bite)); Short = false; weak = double.NaN; Even(v, now); turn = !even ? 0.08 : turn < start ? Math.Min(start, turn + 0.12 * dt) : Math.Max(start, turn - 0.1 * dt); }
            else
            {
                double each = Math.Max(all1, weight / 16); bite += Math.Max(-16 * dt, Math.Min(16 * dt, 3.5 * dt * (wanted - Now) / each)); bite = Math.Max(-3, Math.Min(cap, bite));
                if (bite > cap - 0.05 * peak && Now < 0.93 * wanted) { if (double.IsNaN(weak)) weak = now; } else weak = double.NaN; Short = !double.IsNaN(weak) && now - weak > 0.8;
                // (slower with steeper blades holds the same weight on a fraction of the power; near the ground with more in hand; and as fast as it takes for the air that comes from ahead)
                // (how slow is too slow shows when the blades must stand ever steeper: a good deal faster then, and never that slow again on this flight)
                double ahead = Vector3.ProjectOnPlane(Where.AirSpeed(v), axis).magnitude, least = Math.Max(Math.Max(0.45, slowest), Math.Min(1, (1.3 * ahead + 14) / Tips)); double full = bite * most1 / peak; mild += (full - mild) * Math.Min(1, 0.7 * dt);
                if (turn < 0.98 && (Short || full > 0.85 && mild > 0.5)) slowest = Math.Min(1, Math.Max(slowest, turn + 0.15));
                // (never sped up in a rush but for need: two motors that don't pull alike would swing the whole craft round)
                turn = Math.Max(Math.Min(least, turn + 0.4 * dt), Math.Min(1, turn + (mild < (thrifty ? 0.5 : 0.25) ? -0.03 * dt : mild > (thrifty ? 0.7 : 0.42) ? 0.08 * dt : 0)));
            }
            if (share < 0.15) { if (double.IsNaN(idle)) idle = now; Dry = now - idle > 7; } else { idle = double.NaN; Dry = false; }
        }

        /// <summary>One blade stood so many degrees steep against the air as its turning brings it, and what comes through the rotor (not what flying along adds on one side and takes on the other); how fast that air is, squared.</summary>
        static double Set(ModuleControlSurface s, Vector3 axis, Vector3 through, Rigidbody body, double steep)
        {
            Transform h = hinge?.GetValue(s) as Transform ?? s.part.partTransform; Vector3 at = h.TransformPoint(s.velocityOffset), flow = s.part.rb.GetPointVelocity(at) - body.GetPointVelocity(at) + through, along = h.right, u = Vector3.ProjectOnPlane(flow, along); double fast = u.sqrMagnitude;
            if (fast < 25) return fast; u.Normalize(); Vector3 up = Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(axis, along), u); if (up.sqrMagnitude < 1e-4f) return fast; up.Normalize();
            float a = (float)(steep / Deg); Vector3 face = up * Mathf.Cos(a) - u * Mathf.Sin(a); double d = Vector3.SignedAngle(h.forward, face, along); if (d > 90) d -= 180; else if (d < -90) d += 180;
            if (!s.deploy) s.Fields["deploy"].SetValue(true, s); if (Math.Abs(s.deployAngle) < 0.5f && Math.Abs(s.currentDeployAngle) < 1e-4f) { s.deployAngle = 1f; return fast; }
            double k = Math.Sign(s.currentDeployAngle / (Math.Abs(s.deployAngle) < 1e-3f ? 1e-3f : s.deployAngle)); if (k == 0) return fast; double set = Math.Max(s.deployAngleLimits.x, Math.Min(s.deployAngleLimits.y, k * d)); if (Math.Abs(set) < 0.05) set = 0.05; s.deployAngle = (float)set; return fast;
        }

        /// <summary>
        /// Which rotor does how much, by where each of them sits: its share of the common bite, so that together they push through the craft's
        /// middle; what the whole stick about each of the craft's axes adds to it; and how hard that turns the craft.
        /// </summary>
        void Mix(Vessel v, bool fresh, bool flat)
        {
            Transform t = v.ReferenceTransform; Vector3 a = Axis; int n = all.Count, yaw = Mathf.Abs(a.x) > 0.7f ? 0 : Mathf.Abs(a.y) > 0.7f ? 1 : 2, p = yaw == 0 ? 1 : 0, q = yaw == 2 ? 1 : 2; double reach = 0.05, sum = 0;
            double[] w = new double[n], one = new double[n], spins = new double[n]; var c = new[] { new double[n], new double[n], new double[n] };
            for (int i = 0; i < n; i++)
            {
                One o = all[i]; if (o.Rotor == null || o.Rotor.part == null || o.Rotor.part.vessel != v || o.Blades[0] == null || o.Blades[0].part == null || o.Blades[0].part.rb == null) continue; w[i] = Math.Max(1e-6, o.Slope > 0 ? o.Slope : 1e-3 * o.Lifts); sum += w[i]; reach = Math.Max(reach, o.Reach);
                Vector3 by = Vector3.Cross(t.InverseTransformDirection(o.Rotor.part.partTransform.position - v.CoM), a), turns = t.InverseTransformDirection(o.Blades[0].part.rb.angularVelocity - v.rootPart.rb.angularVelocity); spins[i] = Math.Max(4, Math.Abs(turns[yaw])); for (int k = 0; k < 3; k++) c[k][i] = k == yaw ? -Math.Sign(turns[k]) : by[k];
            }
            Vector3 can = Vector3.zero, holds = Vector3.zero; if (flat) foreach (One o in all) { o.Share = 1; o.Stick = Vector3.zero; } if (!flat && sum > 0) Lots(v, t, n, yaw, p, q, sum, reach, w, one, spins, c, ref can, ref holds);
            Tails(v, t, yaw, ref can); Can = fresh ? can : Vector3.Lerp(Can, can, 0.2f); Holds = fresh ? holds : Vector3.Lerp(Holds, holds, 0.2f);
        }
        void Lots(Vessel v, Transform t, int n, int yaw, int p, int q, double sum, double reach, double[] w, double[] one, double[] spins, double[][] c, ref Vector3 can, ref Vector3 holds)
        {
            for (int i = 0; i < n; i++) one[i] = w[i] > 0 ? reach : 0;
            // (level: steeper on the side the middle lies nearer to)
            double[] level = Rest(one, w, reach, c[p], c[q]); double all1 = 0, least = double.MaxValue; for (int i = 0; i < n; i++) all1 += w[i] * level[i]; for (int i = 0; i < n; i++) if (w[i] > 0) least = Math.Min(least, level[i] * sum / Math.Max(1e-9, all1));
            for (int i = 0; i < n; i++) all[i].Share = all1 > 1e-6 && least > 0.1 && w[i] > 0 ? level[i] * sum / all1 : 1;
            // (tipped: more on one side, less on the other, the same lift in all; turned: more on those that go one way round)
            // (the whole stick takes away or adds about half of what a rotor bears)
            double shared = 0, bears = Math.Max(Now, 0.5 * v.totalMass * Ship.Pull(v)); for (int i = 0; i < n; i++) shared += w[i] * all[i].Share; bears /= Math.Max(1e-9, shared); double steep = Math.Max(0.3, Math.Min(0.55 * bears, 0.7 * (peak - bears))), swing = Math.Max(0.6, Math.Min(1.2 * bears + 0.5, 0.8 * (peak - bears)));
            // (flying along, a rotor lifts more on the side where its blades meet the air: steeper on one than on the other would roll the craft over instead of turning it; the fins hold it then)
            swing *= Math.Max(0, 1 - 2.5 * Vector3.ProjectOnPlane(Where.AirSpeed(v), t.TransformDirection(Axis)).magnitude / Math.Max(20, turn * Tips));
            double[] tips = Rest(c[p], w, reach, one, c[q]), rolls = Rest(c[q], w, reach, one, c[p]), swings = Rest(c[yaw], w, reach, one, c[p], c[q]); double x = Most(tips), y = Most(rolls), z = Most(swings);
            for (int i = 0; i < n; i++)
            {
                One o = all[i]; if (w[i] <= 0) { o.Stick = Vector3.zero; continue; } Vector3 by = Vector3.zero; if (x > 0.15 * reach) by[p] = (float)(steep * tips[i] / x); if (y > 0.15 * reach) by[q] = (float)(steep * rolls[i] / y); if (z > 0.2) by[yaw] = (float)(swing * swings[i] / z);
                o.Stick = by; double each = w[i]; can[p] += (float)(each * by[p] * c[p][i]); can[q] += (float)(each * by[q] * c[q][i]); can[yaw] += (float)(o.Drag * by[yaw] * c[yaw][i]);
                foreach (int k in new[] { p, q }) holds[k] += (float)(each * Deg * (0.5 * o.Reach * o.Arm + c[k][i] * c[k][i]) / (spins[i] * Math.Max(0.1, o.Reach)));
                // (and what the game makes of the stick, blade by blade: half of it where a blade takes it up only on one side of its round)
                foreach (ModuleControlSurface s in o.Blades)
                {
                    if (s == null) continue; double more = each / o.Blades.Count * Math.Min(0.8 * peak, s.ctrlSurfaceRange * s.authorityLimiter * 0.01);
                    for (int k = 0; k < 3; k++) if (k != yaw && !(k == 0 ? s.ignorePitch : k == 1 ? s.ignoreRoll : s.ignoreYaw)) can[k] += (float)(more * (o.Reach > Math.Abs(c[k][i]) ? 0.5 * o.Arm : Math.Abs(c[k][i])));
                }
            }
        }
        /// <summary>The tail rotors: which way the stick stands their blades, and how hard they turn the craft round.</summary>
        void Tails(Vessel v, Transform t, int yaw, ref Vector3 can)
        {
            foreach (One o in sides)
            {
                ModuleRoboticServoRotor r = o.Rotor; if (r == null || r.part == null || r.part.vessel != v) continue; Vector3 b = t.InverseTransformDirection(r.part.partTransform.TransformDirection(r.GetMainAxis())).normalized; float lever = Vector3.Cross(t.InverseTransformDirection(r.part.partTransform.position - v.CoM), b)[yaw];
                Vector3 by = Vector3.zero; if (Mathf.Abs(lever) > 0.3f) by[yaw] = (float)(0.8 * o.Peak) * Mathf.Sign(lever); o.Stick = by; can[yaw] += (float)(o.Slope * by[yaw] * lever);
                foreach (ModuleControlSurface s in o.Blades) if (s != null && !s.ignoreYaw) can[yaw] += (float)(o.Slope / o.Blades.Count * Math.Min(0.8 * o.Peak, s.ctrlSurfaceRange * s.authorityLimiter * 0.01) * Math.Abs(lever));
            }
        }
#if DEV
        /// <summary>Every blade as it stands and what it gives.</summary>
        public string Blades(Vessel v)
        {
            var b = new System.Text.StringBuilder(); Vector3 axis = v.ReferenceTransform.TransformDirection(Axis); Rigidbody body = v.rootPart.rb;
            foreach (List<One> l in new[] { all, sides }) foreach (One o in l)
            {
                b.Append("rotor on " + (o.Rotor.part.parent != null ? o.Rotor.part.parent.partInfo.name : "") + ": reach " + o.Reach.ToString("F2") + ", most " + o.Most + ", peak " + o.Peak.ToString("F1") + ", slope " + o.Slope.ToString("F2") + ", share " + o.Share.ToString("F2") + ", counter " + o.Rotor.rotateCounterClockwise + ", inverted " + o.Rotor.inverted + ", out " + o.Rotor.normalizedOutput.ToString("F2") + "\n");
                foreach (ModuleControlSurface s in o.Blades)
                {
                    Transform h = hinge?.GetValue(s) as Transform ?? s.part.partTransform; Vector3 at = h.TransformPoint(s.velocityOffset), at2 = s.part.partTransform.TransformPoint(s.velocityOffset), flow = s.part.rb.GetPointVelocity(at) - body.GetPointVelocity(at), n = flow.normalized;
                    b.Append("   " + h.name + (h == s.part.partTransform ? " (part)" : "") + " flow " + flow.magnitude.ToString("F1") + ", deploy " + s.deploy + " " + s.deployAngle.ToString("F2") + " is " + s.currentDeployAngle.ToString("F2") + " of " + s.deployAngleLimits + " inverted " + s.deployInvert + ", face up " + Vector3.Dot(h.forward, axis).ToString("F3") + ", face flow " + (Math.Asin(Vector3.Dot(h.forward, n)) * Deg).ToString("F2") + ", right flow " + Vector3.Dot(h.right, n).ToString("F2") + ", right up " + Vector3.Dot(h.right, axis).ToString("F2")
                        + ", up up " + Vector3.Dot(h.up, axis).ToString("F2") + ", lifts " + Vector3.Dot(s.liftForce, axis).ToString("F2") + ", all " + s.liftForce.magnitude.ToString("F2") + ", drag " + s.dragForce.magnitude.ToString("F2") + ", dot " + s.liftDot.ToString("F3") + ", mirrored " + s.mirrorDeploy + ", at apart " + (at - at2).magnitude.ToString("F2") + ", out " + Vector3.ProjectOnPlane(at - o.Rotor.part.partTransform.position, axis).magnitude.ToString("F2") + "\n");
                }
            }
            return b.ToString();
        }
#endif
        /// <summary>What a blade lifts for each degree it stands steeper, kN, by its own curves; its speed through the air squared, and how steep it stands.</summary>
        static double Slope(ModuleControlSurface s, Vessel v, double speed2, double at)
        {
            double a = Math.Min(Math.Abs(at), 25), low = Math.Max(0, a - 0.7), rise = (s.liftCurve.Evaluate((float)Math.Sin((low + 1.4) / Deg)) - s.liftCurve.Evaluate((float)Math.Sin(low / Deg))) / 1.4, first = s.liftCurve.Evaluate((float)Math.Sin(1.4 / Deg)) / 1.4;
            return 0.5 * v.atmDensity * speed2 * s.deflectionLiftCoeff * PhysicsGlobals.LiftMultiplier * Math.Max(0.25 * first, rise) * s.liftMachCurve.Evaluate((float)(Math.Sqrt(speed2) / Math.Max(100, v.speedOfSound)));
        }
        /// <summary>What a blade is held back by for each degree it stands steeper, kN.</summary>
        static double Brake(ModuleControlSurface s, Vessel v, double speed2, double at)
        {
            double low = Math.Max(0, Math.Min(Math.Abs(at), 25) - 0.7), more = (s.dragCurve.Evaluate((float)Math.Sin((low + 1.4) / Deg)) - s.dragCurve.Evaluate((float)Math.Sin(low / Deg))) / 1.4;
            return 0.5 * v.atmDensity * speed2 * s.deflectionLiftCoeff * PhysicsGlobals.LiftDragMultiplier * Math.Max(0, more) * s.dragMachCurve.Evaluate((float)(Math.Sqrt(speed2) / Math.Max(100, v.speedOfSound)));
        }
        /// <summary>How steep a blade stands for such a share of what it lifts at the most it may be stood.</summary>
        public static double At(ModuleControlSurface s, double share, double most)
        {
            if (share >= 1) return most; double full = share * s.liftCurve.Evaluate((float)Math.Sin(most / Deg)), lo = 0, hi = most; for (int i = 0; i < 8; i++) { double m = 0.5 * (lo + hi); if (s.liftCurve.Evaluate((float)Math.Sin(m / Deg)) < full) lo = m; else hi = m; } return hi;
        }
        /// <summary>How steep a blade lifts most, degrees: any steeper, and it lifts less and only brakes.</summary>
        public static double PeakOf(ModuleControlSurface s) { double best = 0, at = 12; for (double a = 1; a <= 12; a += 0.25) { double l = s.liftCurve.Evaluate((float)Math.Sin(a / Deg)); if (l > best + 1e-4) { best = l; at = a; } } return Math.Max(3, at); }
        static double Most(double[] of) { double m = 0; foreach (double x in of) m = Math.Max(m, Math.Abs(x)); return m; }
        /// <summary>What is left of these figures, one for each rotor, when all is taken out that those others make up between them.</summary>
        static double[] Rest(double[] f, double[] w, double reach, params double[][] of)
        {
            var found = new List<double[]>(); double sum = 0; foreach (double x in w) sum += x;
            double[] Less(double[] g) { g = (double[])g.Clone(); foreach (double[] e in found) { double d = 0; for (int i = 0; i < g.Length; i++) d += w[i] * g[i] * e[i]; for (int i = 0; i < g.Length; i++) g[i] -= d * e[i]; } return g; }
            foreach (double[] g in of) { double[] e = Less(g); double s = 0; for (int i = 0; i < e.Length; i++) s += w[i] * e[i] * e[i]; if (s < 0.0025 * reach * reach * sum) continue; s = Math.Sqrt(s); for (int i = 0; i < e.Length; i++) e[i] /= s; found.Add(e); }
            return Less(f);
        }

        /// <summary>For a log.</summary>
        public string Told() => all.Count + " rotors at " + (100 * Turning).ToString("F0") + " % of " + (100 * turn).ToString("F0") + ", bite " + bite.ToString("F1") + " of " + cap.ToString("F1") + ", " + Now.ToString("F0") + " kN, turns it with " + Can.ToString("F0") + ", holds " + Holds.ToString("F0") + ", twist " + Twist.ToString("F1") + Shares();
        string Shares() { string s = ""; foreach (One o in all) s += (s == "" ? ", shares " : "/") + o.Share.ToString("F2"); return s; }
    }
}
