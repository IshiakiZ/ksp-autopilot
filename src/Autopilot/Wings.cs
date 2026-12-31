using System;
using System.Collections.Generic;
using System.Reflection;
using ModuleWheels;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// What the air does to a craft that flies nose first, worked out from its parts by the game's own sums without flying it: its lift and
    /// its drag at any speed and any angle to the flow, how they turn it, and how far its flaps can hold it against that. From these come
    /// the speed it leaves the ground at, the one it can land at, how far it glides, and how high and fast it goes best.
    /// </summary>
    public sealed class Wings : WingTable
    {
        int row; public bool Ready { get; private set; }
        /// <summary>Its flaps, and whether they are to be taken as out: read for both, whichever way they stand.</summary>
        public Flaps Faces; public bool Out;

        // ---------------------------------------------------------------- read from the game

        static readonly FieldInfo hinge = typeof(ModuleLiftingSurface).GetField("baseTransform", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>One speed's worth of it; true: that was the last.</summary>
        public bool Read(Vessel v)
        {
            if (row == 0) { Mass = v.totalMass; Parts = v.parts.Count; Holds = Turns(v); Flow = FallNow.Slowed(); }
            Transform t = v.ReferenceTransform; Vector3 nose = t.up, top = -t.forward, right = t.right, middle = v.CurrentCoM; float mach = (float)Machs[row];
            double cube = PhysicsGlobals.DragCubeMultiplier * PhysicsGlobals.DragMultiplier, body = PhysicsGlobals.BodyLiftMultiplier * PhysicsGlobals.BodyLiftCurve.liftMachCurve.Evaluate(mach);
            var lifts = new List<KeyValuePair<Part, ModuleLiftingSurface>>(); var solid = new List<Part>();
            foreach (Part p in v.parts)
            {
                if (p == null || p.ShieldedFromAirstream) continue;
                foreach (PartModule m in p.Modules) if (m is ModuleLiftingSurface s && s.moduleIsEnabled && !(s is ModuleControlSurface c && c.displaceVelocity)) lifts.Add(new KeyValuePair<Part, ModuleLiftingSurface>(p, s));
                if (p.dragModel == Part.DragModel.CUBE && p.DragCubes != null && !p.DragCubes.None) solid.Add(p);
            }
            for (int n = 0; n < Many; n++)
            {
                double a = (First + n * Step) * Math.PI / 180; Vector3 way = nose * (float)Math.Cos(a) - top * (float)Math.Sin(a), up = top * (float)Math.Cos(a) + nose * (float)Math.Sin(a);
                Vector3 all = Vector3.zero, turn = Vector3.zero; double rise = 0, sink = 0, bodies = 0, risen = 0, sunk = 0;
                foreach (Part p in solid)
                {
                    p.DragCubes.SetDrag(-p.partTransform.InverseTransformDirection(way), mach);
                    Vector3 f = -way * (float)(p.DragCubes.AreaDrag * cube); all += f; bodies += p.DragCubes.AreaDrag * cube; turn += Vector3.Cross(p.partTransform.TransformPoint(p.CoPOffset) - middle, f);
                    if (p.hasLiftModule || p.bodyLiftOnlyUnattachedLiftActual && p.bodyLiftOnlyProvider != null && p.bodyLiftOnlyProvider.IsLifting) continue;
                    Vector3 l = p.transform.rotation * ((float)(p.bodyLiftMultiplier * body) * p.DragCubes.LiftForce); l = Vector3.ProjectOnPlane(l, way);
                    if (float.IsNaN(l.x + l.y + l.z)) continue; all += l; turn += Vector3.Cross(p.partTransform.TransformPoint(p.CoLOffset) - middle, l);
                }
                foreach (KeyValuePair<Part, ModuleLiftingSurface> q in lifts)
                {
                    ModuleLiftingSurface s = q.Value; Part p = q.Key;
                    try
                    {
                        s.SetupCoefficients(way, out Vector3 flow, out Vector3 face, out float dot, out float size); ModuleControlSurface c = s as ModuleControlSurface; Transform h = c == null ? null : hinge?.GetValue(s) as Transform ?? p.partTransform; float share = c == null ? 0 : c.ctrlSurfaceArea;
                        Vector3 l = s.GetLiftVector(face, dot, size, 1000, mach), d = s.useInternalDragModel ? s.GetDragVector(flow, size, 1000, mach) : Vector3.zero, set = l, arm = p.partTransform.TransformPoint(p.CoLOffset) - middle;
                        // (let out: that part of it stands at an angle)
                        float stands = c != null && (Faces != null && Faces.Has(c) ? Out : c.deploy) ? Flaps.Angle(c, v) : 0;
                        if (stands != 0) { Vector3 f = Quaternion.AngleAxis(stands, h.right) * face; float e = Vector3.Dot(flow, f), wide = Mathf.Abs(e); set = s.GetLiftVector(f, e, wide, 1000, mach); l = l * (1 - share) + set * share; if (s.useInternalDragModel) d = d * (1 - share) + s.GetDragVector(flow, wide, 1000, mach) * share; }
                        all += l + d; turn += Vector3.Cross(arm, l) + Vector3.Cross(p.partTransform.TransformPoint(p.CoPOffset) - middle, d);
                        if (c != null && !c.ignorePitch && c.ctrlSurfaceRange != 0)
                        {
                            float wide = c.ctrlSurfaceRange * c.authorityLimiter * 0.01f, end = 1.5f * Mathf.Abs(c.ctrlSurfaceRange); double one = 0, two = 0, one1 = 0, two1 = 0;
                            for (int k = -1; k <= 1; k += 2)
                            {
                                Vector3 bent = Quaternion.AngleAxis(Mathf.Clamp(stands + k * wide, -end, end), h.right) * face; float e = Vector3.Dot(flow, bent);
                                Vector3 more = (s.GetLiftVector(bent, e, Mathf.Abs(e), 1000, mach) - set) * share; double x = -Vector3.Dot(Vector3.Cross(arm, more), right), y = Vector3.Dot(more, up); if (k < 0) { one = x; one1 = y; } else { two = x; two1 = y; }
                            }
                            rise += Math.Max(0, Math.Max(one, two)); sink += Math.Min(0, Math.Min(one, two)); if (Math.Max(one, two) > 0) risen += one > two ? one1 : two1; if (Math.Min(one, two) < 0) sunk += one < two ? one1 : two1;
                        }
                    }
                    catch (Exception) { }
                }
                // (a turn about the right wing takes the nose down: told the other way round)
                Lift[row, n] = Vector3.Dot(all, up); Drag[row, n] = -Vector3.Dot(all, way); Turn[row, n] = -Vector3.Dot(turn, right); Up[row, n] = rise; Down[row, n] = sink; UpLift[row, n] = risen; DownLift[row, n] = sunk; Body[row, n] = bodies;
            }
            // (the game's own reading put back as it was)
            foreach (Part p in solid) if (p.dragVectorDirLocal.sqrMagnitude > 0.5f) p.DragCubes.SetDrag(p.dragVectorDirLocal, (float)p.machNumber);
            if (++row < Machs.Length) return false; row = 0; return Ready = true;
        }

        /// <summary>What its wheels turn it with in the pitch, kN m, most of it.</summary>
        static double Turns(Vessel v)
        {
            double sum = 0; foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleReactionWheel w && w.State == ModuleReactionWheel.WheelState.Active) sum += w.PitchTorque * w.authorityLimiter * 0.01;
            return 0.7 * sum;
        }

        /// <summary>All of it at once.</summary>
        public static Wings Of(Vessel v, Flaps faces = null, bool on = false) { var w = new Wings { Faces = faces, Out = on }; while (!w.Read(v)) { } return w; }
    }

    /// <summary>The flaps of a craft: faces that its builder gave a key of their own to be let out by, and that lift it more when they are.</summary>
    public sealed class Flaps
    {
        const KSPActionGroup keys = KSPActionGroup.Custom01 | KSPActionGroup.Custom02 | KSPActionGroup.Custom03 | KSPActionGroup.Custom04 | KSPActionGroup.Custom05 | KSPActionGroup.Custom06 | KSPActionGroup.Custom07 | KSPActionGroup.Custom08 | KSPActionGroup.Custom09 | KSPActionGroup.Custom10, stops = KSPActionGroup.Brakes | KSPActionGroup.Abort;
        static readonly FieldInfo hinge = typeof(ModuleLiftingSurface).GetField("baseTransform", BindingFlags.Instance | BindingFlags.NonPublic), about = typeof(ModuleControlSurface).GetField("deflectionDirection", BindingFlags.Instance | BindingFlags.NonPublic);
        readonly List<ModuleControlSurface> all = new List<ModuleControlSurface>(); public bool Out { get; private set; } public int Count => all.Count;
        /// <summary>The ones it let out itself: they are still its own when a flight is begun afresh in the air. (One its flyer let out stays out.)</summary>
        static readonly HashSet<uint> mine = new HashSet<uint>();
        public bool Has(ModuleControlSurface s) => all.Contains(s);

        public static Flaps Of(Vessel v)
        {
            var f = new Flaps(); Transform t = v.ReferenceTransform; Vector3 way = t.up * Mathf.Cos(0.14f) + t.forward * Mathf.Sin(0.14f), up = -t.forward * Mathf.Cos(0.14f) + t.up * Mathf.Sin(0.14f);
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules)
            {
                if (!(m is ModuleControlSurface s) || s.displaceVelocity || !s.moduleIsEnabled || s.deploy && !mine.Contains(p.flightID) || p.ShieldedFromAirstream) continue; bool key = false, stop = false;
                foreach (BaseAction a in s.Actions) if (a.name == "ActionToggle" || a.name == "ActionExtend") { key |= (a.actionGroup & keys) != 0; stop |= (a.actionGroup & stops) != 0; } if (!key || stop) continue;
                try
                {
                    s.SetupCoefficients(way, out Vector3 flow, out Vector3 face, out float dot, out float size); Transform h = hinge?.GetValue(s) as Transform ?? p.partTransform; Vector3 bent = Quaternion.AngleAxis(Angle(s, v), h.right) * face; float e = Vector3.Dot(flow, bent);
                    if (Vector3.Dot(s.GetLiftVector(bent, e, Mathf.Abs(e), 1000, 0.2f) - s.GetLiftVector(face, dot, size, 1000, 0.2f), up) * s.ctrlSurfaceArea > 0.02f) f.all.Add(s);
                }
                catch (Exception) { }
            }
            foreach (ModuleControlSurface s in f.all) f.Out |= s.deploy; return f;
        }

        public void Let(bool on) { Out = on; foreach (ModuleControlSurface s in all) if (s != null) { s.deploy = on; if (on) mine.Add(s.part.flightID); else mine.Remove(s.part.flightID); } }

#if DEV
        /// <summary>Every face its builder put on a key: the angle worked out for it, what it lifts more by that, and how it really stands now.</summary>
        public static string Told(Vessel v, string let)
        {
            var b = new System.Text.StringBuilder(); Transform t = v.ReferenceTransform; Vector3 way = t.up * Mathf.Cos(0.14f) + t.forward * Mathf.Sin(0.14f), up = -t.forward * Mathf.Cos(0.14f) + t.up * Mathf.Sin(0.14f);
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules)
            {
                if (!(m is ModuleControlSurface s)) continue; string key = ""; foreach (BaseAction a in s.Actions) if ((a.actionGroup & keys) != 0) key += a.name + " " + a.actionGroup + " "; if (key.Length == 0) continue; if (let == "1") s.deploy = true; if (let == "0") s.deploy = false;
                s.SetupCoefficients(way, out Vector3 flow, out Vector3 face, out float dot, out float size); Transform h = hinge?.GetValue(s) as Transform ?? p.partTransform; Vector3 bent = Quaternion.AngleAxis(Angle(s, v), h.right) * face; float e = Vector3.Dot(flow, bent);
                float gain = Vector3.Dot(s.GetLiftVector(bent, e, Mathf.Abs(e), 1000, 0.2f) - s.GetLiftVector(face, dot, size, 1000, 0.2f), up) * s.ctrlSurfaceArea; Transform real = p.FindModelTransform(s.transformName); Vector3 at = p.transform.position - v.CurrentCoM;
                b.Append(p.partInfo.name + " [" + key.Trim() + "] at " + Vector3.Dot(at, t.right).ToString("F1") + " right, " + Vector3.Dot(at, t.up).ToString("F1") + " ahead: worked out " + Angle(s, v).ToString("F0") + ", lifts " + gain.ToString("F3") + "; deploy " + s.deploy + ", stands " + (real != null ? real.localEulerAngles.ToString("F0") + " nose of it " + Vector3.Dot(real.up, t.up).ToString("F2") + "/" + Vector3.Dot(real.up, -t.forward).ToString("F2") + " face up " + Vector3.Dot(real.forward, -t.forward).ToString("F2") + "/" + Vector3.Dot(real.forward, t.up).ToString("F2") : "?") + "\n");
            }
            return b.ToString();
        }
#endif

        /// <summary>The angle a face stands at when it is let out, by the game's own rule.</summary>
        public static float Angle(ModuleControlSurface s, Vessel v)
        {
            float most = 1.5f * Mathf.Abs(s.ctrlSurfaceRange), by = float.IsNaN(s.deployAngle) ? s.ctrlSurfaceRange : s.deployAngle, way = about != null ? (float)about.GetValue(s) : 1f, turned = s.deployInvert ? -1f : 1f;
            if (s.usesMirrorDeploy) turned *= (s.partDeployInvert ? -1f : 1f) * (s.mirrorDeploy ? -1f : 1f); else { Transform h = hinge?.GetValue(s) as Transform ?? s.part.partTransform; turned *= Mathf.Sign((Quaternion.Inverse(v.ReferenceTransform.rotation) * (h.position - v.CurrentCoM)).x); }
            return Mathf.Clamp(-turned * by, -most, most) * way;
        }
    }

    /// <summary>What a craft's engines push with at any height and speed, by the game's own sums, and what they burn for it.</summary>
    public static class Engines
    {
        /// <summary>One that burns the air it flies through.</summary>
        public static bool Breathes(ModuleEngines e) { foreach (Propellant p in e.propellants) if (p.name == "IntakeAir") return true; return false; }

        /// <summary>Full throttle, kN, and tonnes a second for it.</summary>
        public static double Push(ModuleEngines e, double pressure, double density, double mach, out double burns)
        {
            double m = 1; burns = 0; float thick = (float)(density * 0.8163265147242933);
            if (e.atmChangeFlow) m = e.useAtmCurve ? e.atmCurve.Evaluate(thick) : thick;
            if (e.useVelCurve) m *= e.velCurve.Evaluate((float)mach);
            if (m > e.flowMultCap) { double over = m - e.flowMultCap; m = e.flowMultCap + over / (e.flowMultCapSharpness + over / e.flowMultCap); }
            if (m < e.flameoutBar || mach > e.machLimit * 1.15) return 0;
            double isp = e.atmosphereCurve.Evaluate((float)pressure); if (e.useAtmCurveIsp) isp *= e.atmCurveIsp.Evaluate(thick); if (e.useVelCurveIsp) isp *= e.velCurveIsp.Evaluate((float)mach);
            if (!(isp > 0)) return 0; burns = e.maxFuelFlow * e.thrustPercentage / 100.0 * m; return burns * isp * Ways.G0;
        }

        /// <summary>All of a craft's that burn now (or, of those that breathe air or of the others, every one that could): kN, and tonnes a second.</summary>
        public static double Push(Vessel v, double pressure, double density, double mach, out double burns, bool? breathes = null)
        {
            double sum = 0; burns = 0;
            foreach (ModuleEngines e in Of(v))
            {
                if (breathes.HasValue ? Breathes(e) != breathes.Value || e.throttleLocked : !e.EngineIgnited || e.flameout) continue;
                sum += Push(e, pressure, density, mach, out double b); burns += b;
            }
            return sum;
        }

        /// <summary>Every engine that works (of one with two ways of burning: the way it is set to).</summary>
        public static List<ModuleEngines> Of(Vessel v)
        {
            var all = new List<ModuleEngines>();
            foreach (Part p in v.parts)
            {
                MultiModeEngine two = p.FindModuleImplementing<MultiModeEngine>();
                foreach (PartModule m in p.Modules) if (m is ModuleEngines e && e.isEnabled && e.maxFuelFlow > 0 && (two == null || (two.runningPrimary ? two.PrimaryEngine : two.SecondaryEngine) == e)) all.Add(e);
            }
            return all;
        }

        /// <summary>What they give this moment, kN, along the nose (all of them, or those that breathe air).</summary>
        public static double Now(Vessel v, bool breathing = false)
        {
            double sum = 0; Vector3 nose = v.ReferenceTransform.up;
            foreach (ModuleEngines e in Of(v)) if ((!breathing || Breathes(e)) && e.EngineIgnited && e.finalThrust > 0 && e.thrustTransforms != null && e.thrustTransforms.Count > 0 && e.thrustTransforms[0] != null) sum += e.finalThrust * Vector3.Dot(-e.thrustTransforms[0].forward, nose);
            return sum;
        }

        /// <summary>An engine that breathes air or burns what it carries (the RAPIER) has gone over to the second by itself, as it does when its air runs out.</summary>
        public static bool Turned(Vessel v)
        {
            foreach (Part p in v.parts) { MultiModeEngine two = p.FindModuleImplementing<MultiModeEngine>(); if (two != null && !two.runningPrimary && Breathes(two.PrimaryEngine) && !Breathes(two.SecondaryEngine)) return true; }
            return false;
        }

        /// <summary>Jets that have as good as no push left are shut: they would go out one before the other, and turn the craft.</summary>
        public static void Dim(Vessel v)
        {
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleEngines e && e.EngineIgnited && e.isEnabled && Breathes(e) && (e.flameout || e.finalThrust < 0.06f * e.maxThrust)) { try { e.Shutdown(); } catch (Exception) { } }
        }

        /// <summary>The fuel the engines that breathe can reach, tonnes.</summary>
        public static double Fuel(Vessel v)
        {
            var kinds = new HashSet<int>(); double sum = 0;
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleEngines e && Breathes(e)) foreach (Propellant q in e.propellants) if (!q.ignoreForIsp && q.name != "IntakeAir") kinds.Add(q.id);
            foreach (Part p in v.parts) foreach (PartResource r in p.Resources) if (kinds.Contains(r.info.id) && r.flowState) sum += r.amount * r.info.density;
            return sum;
        }
    }

    /// <summary>What sort of craft it is: whether it leaves the ground and comes down on wings and wheels, and what its engines need. Worked out once for a craft as it is.</summary>
    public sealed class Kind
    {
        static Guid whose; static int parts; static double mass; static bool swims; static Kind last;
        public Wings Wings;
        /// <summary>The speed its wings carry it at near the sea at home, metres a second; how many wheels it has (no legs); whether it has engines that breathe, and others.</summary>
        public double Low = double.PositiveInfinity; public int Wheels; public bool Breathes, Rockets, Spins;

        public static Kind Of(Vessel v)
        {
            if (last != null && whose == v.id && parts == v.parts.Count && swims == Where.Afloat(v) && Math.Abs(v.totalMass - mass) < 0.25 * mass) return last;
            var k = new Kind(); int faces = 0;
            foreach (Part p in v.parts)
            {
                bool wheel = false;
                foreach (PartModule m in p.Modules)
                {
                    if (m is ModuleWheelBase w && w.wheelType != WheelType.LEG) wheel = true; else if (m is ModuleLiftingSurface) faces++;
                    else if (m is ModuleEngines e && e.maxFuelFlow > 0 && !e.throttleLocked) { if (Engines.Breathes(e)) k.Breathes = true; else k.Rockets = true; }
                }
                if (wheel) k.Wheels++;
            }
            if ((k.Wheels > 0 || Where.Afloat(v)) && faces > 1) { k.Wings = Wings.Of(v); k.Low = k.Wings.Slowest(v.totalMass * PhysicsGlobals.GravitationalAcceleration, 1.2, 335, 12); k.Spins = Props.Of(v) != null; }
            whose = v.id; parts = v.parts.Count; mass = v.totalMass; swims = Where.Afloat(v); return last = k;
        }

        /// <summary>The same on another world: how thick the air is at its ground, and how hard it pulls.</summary>
        public double LowOn(CelestialBody b, World w) { if (b == null || !b.atmosphere || w.Air <= 0 || !w.Ground) return double.PositiveInfinity; double thick = b.GetDensity(b.GetPressure(0), b.GetTemperature(0)); return Low * Math.Sqrt(w.Mu / (w.Radius * w.Radius) / PhysicsGlobals.GravitationalAcceleration * 1.2 / Math.Max(1e-6, thick)); }
        /// <summary>It has the wings and the wheels to land on a strip.</summary>
        public bool Lands => Wings != null && Wheels >= 2 && Low < 135;
        /// <summary>It stands on its wheels (or floats) with its nose to the horizon, and can take off by rolling (or over the water).</summary>
        public bool Rolls(Vessel v) => (Lands || Where.Afloat(v) && Wings != null && Low < 135) && (Breathes || Rockets || Spins) && v.LandedOrSplashed && Vector3d.Angle(v.ReferenceTransform.up, Where.Up(v)) > 60;
    }
}
