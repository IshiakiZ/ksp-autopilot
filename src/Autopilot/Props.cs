using System;
using System.Collections.Generic;
using System.Reflection;
using Expansions.Serenity;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// Propellers that pull a craft along its nose: rotors with blades on them. They turn at one speed, the one that pulls most; the throttle is how
    /// steep their blades are stood against the air as it comes at them, whatever way round they were built on.
    /// </summary>
    public sealed class Props
    {
        sealed class One { public ModuleRoboticServoRotor Rotor; public readonly List<ModuleControlSurface> Blades = new List<ModuleControlSurface>(); public double Bite = 4, Most = 460, Peak = 9, Set = double.NaN, Reach, Arm, Held, Load, Motor = 1, Runs = 460; }
        readonly List<One> all = new List<One>(); double power, looked = -10, planned = -10, idle = double.NaN; const double Deg = 180 / Math.PI;
        static readonly FieldInfo hinge = typeof(ModuleLiftingSurface).GetField("baseTransform", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>What they pull with this moment along the nose, kN, and what they would at full throttle as fast as it goes now.</summary>
        public double Now { get; private set; } public double Full(double fast) => power / Math.Max(20, fast);
        /// <summary>With the throttle shut: this share of what they can pull, backward.</summary>
        public double Back;
        /// <summary>They get no more current or fuel.</summary>
        public bool Dry { get; private set; }

        /// <summary>The propellers of a craft that stand across its nose; none: it has no such.</summary>
        public static Props Of(Vessel v)
        {
            var r = new Props(); Vector3 nose = v.ReferenceTransform.up;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleRoboticServoRotor t) || !t.servoIsMotorized || Mathf.Abs(Vector3.Dot(p.partTransform.TransformDirection(t.GetMainAxis()).normalized, nose)) < 0.9f) continue;
                    var o = new One { Rotor = t }; Below(p, o.Blades, 3); if (o.Blades.Count < 2) continue; if (t.Fields["rpmLimit"] is BaseAxisField a && a.maxValue > 10) o.Most = a.maxValue; o.Runs = o.Most; o.Peak = Rotors.PeakOf(o.Blades[0]); Vector3 a1 = p.partTransform.TransformDirection(t.GetMainAxis()).normalized; foreach (ModuleControlSurface s in o.Blades) { o.Reach = Math.Max(o.Reach, Vector3.ProjectOnPlane(s.part.partTransform.TransformPoint(s.velocityOffset) - p.partTransform.position, a1).magnitude); Ties.Arms(s, p.partTransform.position, a1, out double arm, out double held); o.Arm = Math.Max(o.Arm, arm); o.Held = Math.Max(o.Held, held); } r.all.Add(o);
                }
            return r.all.Count > 0 ? r : null;
        }
        static void Below(Part p, List<ModuleControlSurface> into, int deep)
        {
            foreach (Part c in p.children)
            {
                bool more = deep > 1; foreach (PartModule m in c.Modules) { if (m is ModuleControlSurface s && s.displaceVelocity) into.Add(s); if (m is BaseServo) more = false; }
                if (more) Below(c, into, deep - 1);
            }
        }
        /// <summary>Whether a craft has any, however they stand (a helicopter's too).</summary>
        public static bool Any(Vessel v) { foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleRoboticServoRotor) { var l = new List<ModuleControlSurface>(); Below(p, l, 3); if (l.Count > 1) return true; } return false; }

        readonly List<ModuleRoboticServoRotor> mine = new List<ModuleRoboticServoRotor>(); readonly List<ModuleControlSurface> its = new List<ModuleControlSurface>(); readonly List<ModuleRoboticController> players = new List<ModuleRoboticController>(); double freed;
        /// <summary>What the craft's own controllers and keys had, given back.</summary>
        public void Leave(Vessel v) { foreach (ModuleRoboticController c in players) if (c != null) c.controllerEnabled = true; players.Clear(); if (v != null) Ties.On(v); }
        /// <summary>Each step: so much of all they can pull.</summary>
        public void Run(Vessel v, double gas)
        {
            double now = Planetarium.GetUniversalTime(), dt = Math.Max(0.005, TimeWarp.fixedDeltaTime), pulls = 0, share = 1; Vector3 nose = v.ReferenceTransform.up, frame = Where.Frame(v); bool look = now - looked > 0.1, plan = now - planned > 0.5; if (look) looked = now; if (plan) planned = now;
            if (now - freed > 1) { freed = now; if (mine.Count == 0) foreach (One o in all) { mine.Add(o.Rotor); its.AddRange(o.Blades); } Ties.Off(v, mine, its); Ties.Players(v, mine, its, players); }
            foreach (One o in all)
            {
                ModuleRoboticServoRotor t = o.Rotor; if (t == null || t.part == null || t.part.vessel != v) continue;
                if (look)
                {
                    // (the brakes' key holds a rotor too: in the air never)
                    if (gas > 0 || !v.LandedOrSplashed) Ties.Loose(t); if (t.servoIsLocked) t.Fields["servoIsLocked"].SetValue(false, t); if (!t.servoMotorIsEngaged) t.Fields["servoMotorIsEngaged"].SetValue(true, t);
                    // (no throttle on the ground: off; in the air they go on turning, their blades edge on)
                    if (gas <= 0 && v.LandedOrSplashed) { o.Motor = 0.3; if (t.servoMotorLimit > 0) t.Fields["servoMotorLimit"].SetValue(0f, t); } else o.Motor = Ties.Motor(t, o.Load, o.Motor, 0.1);
                    if (plan) { double best = Best(o, v, Math.Max(0, Vector3.Dot((Vector3)Where.AirSpeed(v), nose)), t.maxTorque); o.Runs += Math.Max(-0.12 * o.Most, Math.Min(0.12 * o.Most, best - o.Runs)); }
                    if (Math.Abs(t.rpmLimit - o.Runs) > 2) t.Fields["rpmLimit"].SetValue((float)o.Runs, t);
                }
                double turns = Math.Abs(t.normalizedOutput); share = Math.Min(share, turns * t.rpmLimit / Math.Max(1, o.Most));
                // (steeper as long as the motor keeps its speed, flatter when it labours; edge on to the air with the throttle shut, or turned past that to brake)
                o.Bite += Math.Max(-8 * dt, Math.Min(4 * dt, 12 * dt * (turns - 0.92))); o.Bite = Math.Max(0.8, Math.Min(0.92 * o.Peak, o.Bite)); double sum = 0, load = 0, stands = gas > 0.004 || Back <= 0 ? Rotors.At(o.Blades[0], Math.Max(0, gas), o.Bite) : -Rotors.At(o.Blades[0], Back, o.Bite); int many = 0; Vector3 hub = t.part.partTransform.position;
                foreach (ModuleControlSurface s in o.Blades)
                {
                    if (s == null || s.part == null || s.part.rb == null) continue; Vector3 f = s.liftForce + s.dragForce; if (!float.IsNaN(f.x + f.y + f.z)) { pulls += Vector3.Dot(f, nose); load += Ties.Load(s, hub, nose); } if (!look) continue;
                    Transform h = hinge?.GetValue(s) as Transform ?? s.part.partTransform; Vector3 flow = s.part.rb.GetPointVelocity(h.TransformPoint(s.velocityOffset)) + frame, along = h.right, u = Vector3.ProjectOnPlane(flow, along); if (u.magnitude < 6f) continue;
                    u.Normalize(); Vector3 up = Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(nose, along), u); if (up.sqrMagnitude < 1e-4f) continue; up.Normalize();
                    float a = (float)(stands / Deg); Vector3 face = up * Mathf.Cos(a) - u * Mathf.Sin(a); double d = Vector3.SignedAngle(h.forward, face, along); if (d > 90) d -= 180; else if (d < -90) d += 180;
                    // (which way its own angle counts: read off what it stands at now)
                    if (!s.deploy) s.Fields["deploy"].SetValue(true, s); if (Math.Abs(s.deployAngle) < 0.5f) { s.deployAngle = 1f; continue; } double k = Math.Sign(s.currentDeployAngle / s.deployAngle); if (k == 0) continue; s.deployAngle = (float)Math.Max(s.deployAngleLimits.x, Math.Min(s.deployAngleLimits.y, k * d)); sum += k * d; many++;
                }
                if (many > 0) o.Set = sum / many; load = Math.Abs(load); o.Load = Math.Max(load, o.Load + (load - o.Load) * Math.Min(1, dt / 1.5));
            }
            Now += (pulls - Now) * Math.Min(1, 4 * dt); double fast = Math.Max(20, Vector3d.Dot(Where.AirSpeed(v), (Vector3d)nose)); if (gas > 0.25) { double p = Math.Max(0, Now) * fast / gas; power += (p - power) * Math.Min(1, (gas > 0.9 ? 1.0 : 0.15) * dt); }
            // (told to turn and hardly turning)
            if (gas > 0.4 && share < 0.12) { if (double.IsNaN(idle)) idle = now; Dry = now - idle > 6; } else { idle = double.NaN; if (gas > 0.1) Dry = false; }
        }
        /// <summary>
        /// How fast a propeller should turn for the most pull with the twist its motor has: at full speed a weak motor can only stand the blades
        /// nearly flat, and then they brake more than they pull; so slower and steeper, by the blades' own curves.
        /// </summary>
        static double Best(One o, Vessel v, double fast, double twist)
        {
            ModuleControlSurface s = o.Blades[0]; if (s == null || twist <= 0 || o.Reach < 0.1) return o.Most; double best = o.Most, most = -1e9; int n = o.Blades.Count; var up = new double[12]; var back = new double[12];
            for (int k = 0; k < 12; k++) { float at = (float)Math.Sin(o.Peak * (k + 1) / 12 / Deg); up[k] = s.liftCurve.Evaluate(at) * PhysicsGlobals.LiftMultiplier; back[k] = s.dragCurve.Evaluate(at) * PhysicsGlobals.LiftDragMultiplier; }
            for (int i = 0; i < 15; i++)
            {
                double runs = o.Most * (1 - 0.05 * i), turns = runs * Math.PI / 30, round = turns * o.Reach, at2 = fast * fast + round * round, flat = Math.Sqrt(at2), q = 0.5 * v.atmDensity * at2 * s.deflectionLiftCoeff * n, sin = fast / flat, cos = round / flat; float mach = (float)(flat / Math.Max(100, v.speedOfSound)); double l = q * s.liftMachCurve.Evaluate(mach), d = q * s.dragMachCurve.Evaluate(mach), last = 0, pull = 0; bool any = false;
                for (int k = 0; k < 12; k++)
                {
                    double t = o.Arm * l * up[k] * sin + o.Held * d * back[k] * cos, p = l * up[k] * cos - d * back[k] * sin; if (t > twist) { if (any) pull += (p - pull) * Math.Max(0, (twist - last) / Math.Max(1e-9, t - last)); else pull = p * twist / t - d * back[0] * sin; any = true; break; }
                    any = true; last = t; pull = p;
                }
                if (pull > most * (most > 0 ? 1.01 : 0.99)) { most = pull; best = runs; }
            }
            return best;
        }
#if DEV
        /// <summary>Every blade as it stands and what it gives.</summary>
        public string Blades(Vessel v)
        {
            var b = new System.Text.StringBuilder(); Vector3 nose = v.ReferenceTransform.up, frame = Where.Frame(v);
            foreach (One o in all)
            {
                b.Append("propeller: reach " + o.Reach.ToString("F2") + ", most " + o.Most + ", peak " + o.Peak.ToString("F1") + ", runs " + o.Runs.ToString("F0") + ", twist " + o.Rotor.maxTorque.ToString("F1") + ", bite " + o.Bite.ToString("F1") + ", out " + o.Rotor.normalizedOutput.ToString("F2") + "\n");
                foreach (ModuleControlSurface s in o.Blades)
                {
                    Transform h = hinge?.GetValue(s) as Transform ?? s.part.partTransform; Vector3 at = h.TransformPoint(s.velocityOffset), hub = o.Rotor.part.partTransform.position, flow = s.part.rb.GetPointVelocity(at) + frame, n = flow.normalized; double mid = Vector3.ProjectOnPlane(s.part.rb.worldCenterOfMass - hub, nose).magnitude;
                    b.Append("   " + h.name + " flow " + flow.magnitude.ToString("F1") + ", part goes " + (s.part.rb.velocity + frame).magnitude.ToString("F1") + " q " + s.part.dynamicPressurekPa.ToString("F2") + " mach " + s.part.machNumber.ToString("F2") + ", middle out " + mid.ToString("F2") + ", tip out " + Vector3.ProjectOnPlane(at - hub, nose).magnitude.ToString("F2") + ", push out " + Vector3.ProjectOnPlane(s.part.partTransform.TransformPoint(s.part.CoLOffset) - hub, nose).magnitude.ToString("F2") + ", deploy " + s.deployAngle.ToString("F2") + " is " + s.currentDeployAngle.ToString("F2")
                        + ", face nose " + Vector3.Dot(h.forward, nose).ToString("F3") + ", dot " + s.liftDot.ToString("F3") + " scalar " + s.liftScalar.ToString("F2") + ", lifts " + s.liftForce.magnitude.ToString("F2") + " ahead " + Vector3.Dot(s.liftForce, nose).ToString("F2") + ", drag " + s.dragForce.magnitude.ToString("F2") + " ahead " + Vector3.Dot(s.dragForce, nose).ToString("F2") + "\n");
                }
            }
            return b.ToString();
        }
#endif
        /// <summary>For a log: how fast they turn, how steep they stand and bite.</summary>
        public string Told() { var s = new System.Text.StringBuilder(); foreach (One o in all) s.Append((o.Rotor != null ? (Math.Abs(o.Rotor.normalizedOutput) * o.Rotor.rpmLimit).ToString("F0") : "-") + " rpm at " + (100 * o.Motor).ToString("F0") + " %, load " + o.Load.ToString("F1") + " of " + (o.Rotor != null ? o.Rotor.maxTorque.ToString("F0") : "-") + ", bite " + o.Bite.ToString("F1") + ", set " + o.Set.ToString("F0") + "; "); return s + Now.ToString("F1") + " kN"; }
    }
}
