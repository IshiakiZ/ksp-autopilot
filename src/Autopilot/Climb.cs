using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// From a runway into orbit, on wings: off the ground like any plane, up and faster on the engines that breathe air as long as they add
    /// anything, then on the rockets, the nose along a line worked out on paper from where it is; the orbit is rounded as after any launch.
    /// </summary>
    public sealed class Climb : Program
    {
        public override string Name => doing == Doing.Off ? off?.Name ?? "Taking off" : doing == Doing.Last ? last.Name : "Climbing";
        readonly World at; readonly double height, tilt; V3? plane;
        public Climb(World at, double height, V3? plane, double tilt) { this.at = at; this.height = height; this.plane = plane; this.tilt = tilt; }

        enum Doing { Off, Jets, Rockets, Last }
        Doing doing = Doing.Off; Flight off; Launch last; Helm helm; Wings wings, next; PushTable push; AirTable sky; bool begun, carries, lit;
        double now, since, read, looked = -10, wantHigh, energy, gathers = 50, was, wasAt = double.NaN, slow = double.NaN, rise = double.NaN, falls, from, thought = -100, dry = double.NaN, hot, told, tight; Task<Found> thinking; Risen paper; int stages; double stagedAt = -10;
        sealed class Found { public double Rise, Falls, At; public Risen How; }
        /// <summary>A rocket it carries up: an engine of that one, and one of those that carry it.</summary>
        Part keeps, carrier; double letAt = double.NaN; int lets;
        /// <summary>(Let go, the rocket may be another craft by the game's count.)</summary>
        public override bool GoesOn(Vessel now) => keeps != null && !double.IsNaN(letAt) && keeps.vessel == now;
        const double Deg = 180 / Math.PI;
        static double Cut(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;
        void Go(Doing d) { doing = d; since = now; Say.Log("spaceplane: " + d); }

        public override void Fly(Pilot p, Vessel v)
        {
            now = Planetarium.GetUniversalTime();
            if (last != null) { last.Fly(p, v); Says = last.Says; if (last.Done) { if (last.Failed) Fail(last.Why); else Finish(last.Why); } return; }
            if (!begun) Begin(p, v);
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            if (doing == Doing.Off)
            {
                off.Fly(p, v); Says = off.Says; if (off.Done) { Fail(off.Why); return; } if (!off.Away) return;
                helm = off.Hand; wings = Wings.Of(v); helm.Wings = wings; read = now; Go(push.Jet[0, 3] > 0.05 * v.totalMass * 9.81 ? Doing.Jets : Doing.Rockets);
            }
            if (v.LandedOrSplashed) { Fail("Came back down"); return; }
            if (now - read > 40 && Math.Abs(v.totalMass - wings.Mass) > 0.05 * wings.Mass || v.parts.Count != wings.Parts) { read = now; next = new Wings(); }
            if (next != null && next.Read(v)) { wings = next; helm.Wings = wings; next = null; }
            // which way: into the plane wanted, as in any launch
            V3 r = SkyNow.Still(v.CoMD - v.mainBody.position), u = SkyNow.Still(v.obt_velocity), up = r.Unit; if (!plane.HasValue) plane = Launch.Swing(up, tilt); V3 n = plane.Value;
            double round = Astro.Round(at.Mu, at.Radius + height); V3 along = V3.Cross(n, up).Unit, level = u.Off(up), miss = along * round + n * Cut(-V3.Dot(r, n) * 0.012, -0.1 * round, 0.1 * round) - level; double swing = V3.Angle(miss, along); if (swing > 0.5) miss = along * Math.Cos(0.5) + miss.Off(along).Unit * Math.Sin(0.5);
            helm.Course = Helm.HeadingOf(v, SkyNow.Real(miss)); Heat(v);
            double fast = Where.AirSpeed(v).magnitude, g = Ship.Pull(v); energy = v.altitude + fast * fast / (2 * g); if (double.IsNaN(wasAt)) { wasAt = now; was = energy; }
            if (now - wasAt >= 1) { gathers += 0.12 * ((energy - was) / (now - wasAt) - gathers); was = energy; wasAt = now; }
            if (doing == Doing.Jets) Jets(p, v, fast, g); else Rockets(p, v, r, u, fast, g);
#if DEV
            if (now - told > 0.5) { told = now; Trace(v, fast); }
#endif
        }

        void Begin(Pilot p, Vessel v)
        {
            begun = true; since = now; p.Stager.On = false; sky = FallNow.AirOver(v.mainBody); Wet(v); push = Pushes(v, v.mainBody, out keeps, out carrier); carries = keeps != null;
            if (v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH) off = new Flight(at, null) { Only = true };
            else { helm = new Helm(); wings = Wings.Of(v); helm.Wings = wings; read = now; p.Wing(helm); doing = push.Jet[(int)Cut(v.altitude / 1000, 0, 40), (int)Cut(v.mach * 10, 3, 60)] > 0.05 * v.totalMass * 9.81 ? Doing.Jets : Doing.Rockets; }
            Say.Log("spaceplane: " + v.totalMass.ToString("F1") + " t, jets " + push.Jet[0, 0].ToString("F0") + " kN standing, " + push.Jet[10, 20].ToString("F0") + " at 10 km and mach 2, " + push.Jet[20, 40].ToString("F0") + " at 20 and 4; rockets " + push.Rocket[45].ToString("F0") + " kN, " + Fuel(v).ToString("F1") + " t for them" + (carries ? "; carries a rocket" : ""));
        }

        // ---------------------------------------------------------------- on its jets

        void Jets(Pilot p, Vessel v, double fast, double g)
        {
            Says = "Mach " + v.mach.ToString("F1") + ", " + Say.Far(v.altitude) + " up"; helm.Holds = helm.Still = false; helm.MostBank = 30; helm.MostPull = 2.5; helm.Eager = 0.4; p.Throttle(1); double mach = Math.Max(0.05, v.mach), q = Math.Max(0.5, v.dynamicPressurekPa), widest = Cut(wings.Widest(mach, wings.Holds / q) - 1, 4, 16); helm.Widest = widest;
            if (now - looked > 1)
            {
                looked = now; double ahead = energy + Cut(gathers * 12, 300, 5000), ground = Math.Max(0, SkyNow.GroundAt(at, v.latitude, v.longitude)), floor = Math.Max(ground + 800, 1500);
                if (!Ascent.Best(at, sky, wings, push, v.totalMass, ahead, v.altitude, hot > 0.85 ? 25 : 48, floor, Math.Min(widest, 12), out wantHigh, out _)) wantHigh = Math.Min(v.altitude + 500, ahead);
                // (with a rocket to let go of: no higher than its wings can still pull it up)
                if (carries) { double weight = v.totalMass * g, high = floor; while (high < 24000 && fast > 1.6 * wings.Slowest(weight, sky.Density(high + 500), sky.Sound(high + 500), Math.Min(widest, 12))) high += 500; wantHigh = Math.Min(wantHigh, high); }
            }
            double slowest = wings.Slowest(v.totalMass * g, Math.Max(1e-6, v.atmDensity), Math.Max(100, v.speedOfSound), widest), most = fast < 1.25 * slowest ? 1 : 28;
            helm.Climb = Math.Asin(Cut((wantHigh - v.altitude) / (11 * Math.Max(60, fast)), -0.2, Math.Sin(most / Deg))) * Deg;
            // (nothing more to be had from them)
            bool done = now - since > 40 && gathers < 14 && Math.Abs(wantHigh - v.altitude) < 2500; if (!done) slow = double.NaN; else if (double.IsNaN(slow)) slow = now;
            bool none = Engines.Now(v, true) < 0.02 * v.totalMass * g && now - since > 4, turned = now - since > 4 && Engines.Turned(v); if (none && double.IsNaN(dry)) dry = now; else if (!none) dry = double.NaN;
            if (v.orbit.ApA >= height) { p.Throttle(0); Hand(p, v); return; }
            if (turned || done && now - slow > 6 || none && now - dry > 3) { if (Fuel(v) <= 0 && !carries) { Fail("Its jets can't take it any higher, and it doesn't have any rockets"); return; } Say.Log("spaceplane: jets done at mach " + v.mach.ToString("F2") + ", " + Say.Far(v.altitude) + ", " + Say.Fast(fast)); Go(Doing.Rockets); }
        }

        // ---------------------------------------------------------------- on its rockets

        void Rockets(Pilot p, Vessel v, V3 r, V3 u, double fast, double g)
        {
            Says = "Rockets, " + Say.Far(v.altitude) + " up"; p.Throttle(1);
            if (carries) { Carried(p, v, fast, g); return; }
            if (!lit && now - stagedAt > 1.2)
            {
                stagedAt = now; bool any = false, more = false;
                foreach (Part q in v.parts)
                {
                    MultiModeEngine two = q.FindModuleImplementing<MultiModeEngine>(); if (two != null && two.runningPrimary && Engines.Breathes(two.PrimaryEngine) && !Engines.Breathes(two.SecondaryEngine)) { two.ModeEvent(); any = true; continue; }
                    foreach (PartModule m in q.Modules) if (m is ModuleEngines e && e.isEnabled && !Engines.Breathes(e) && !e.throttleLocked && e.maxFuelFlow > 0) { if (e.EngineIgnited) any = true; else if (q.inverseStage < v.currentStage && stages < 3 && two == null) more = true; else { e.Activate(); any = true; } }
                }
                if (more && stages < 3 && !Chute(v)) { stages++; p.Stager.Fire("rockets"); } else if (more) { foreach (Part q in v.parts) foreach (PartModule m in q.Modules) if (m is ModuleEngines e && e.isEnabled && !Engines.Breathes(e) && !e.throttleLocked && !e.EngineIgnited) e.Activate(); lit = true; } else lit = any;
                if (!lit && !more) { Fail("No rocket engine"); return; }
            }
            Engines.Dim(v); double fuel = Fuel(v), mass = v.totalMass; Think(v, r, u, mass, fuel); double t = now - from, asked = double.IsNaN(rise) ? 20 : Math.Atan(rise - falls * t) * Deg, q1 = Math.Max(1e-4, Where.Press(v)), mach = Math.Max(0.05, v.mach);
            double most = q1 > 0.05 ? Math.Max(2, Math.Min(wings.Widest(mach, wings.Holds / q1, 24) - 1, 8 + 40 / Math.Max(1, q1))) : 70, flow = Where.AirSpeed(v).sqrMagnitude > 1 ? Math.Asin(Cut(Vector3d.Dot(Where.AirSpeed(v).normalized, Where.Up(v)), -1, 1)) * Deg : 0;
            helm.Holds = true; helm.Nose = Cut(asked - flow, -0.6 * most, most); helm.Tip = v.altitude < 45000 ? Cut(1.5 * World.Wrap(helm.Course - helm.Heading), -20, 20) : 0;
            Ship.Engines(v, out _, out _, out _, out int burning, out _);
            if (v.orbit.ApA >= height) { p.Throttle(0); Hand(p, v); return; }
            double left = height - v.orbit.ApA; if (left < 6000) p.Throttle(Cut(left / 6000, 0.08, 1));
            if (lit && now - stagedAt > 3 && burning == 0) { if (double.IsNaN(dry)) dry = now; if (now - dry > 4) Fail("Out of fuel"); } else dry = double.NaN;
            if (v.verticalSpeed < -30 && v.altitude < 15000 && now - since > 30) Fail("Came back down");
        }

        /// <summary>A rocket under it or on its back: pulled up with it as steep as the wings can, its jets shut, let go of, and launched from there; the plane is left to itself.</summary>
        void Carried(Pilot p, Vessel v, double fast, double g)
        {
            if (keeps == null) { Fail("The rocket is gone"); return; }
            helm.Holds = false; helm.Course = helm.Heading;
            if (double.IsNaN(letAt))
            {
                Says = "Pulling up, " + Say.Far(v.altitude) + " up"; helm.Climb = 32; helm.MostPull = 3; bool slow = fast < 1.12 * wings.Slowest(v.totalMass * g, Math.Max(1e-6, v.atmDensity), Math.Max(100, v.speedOfSound), 12);
                if (helm.Rises < 24 && now - since < 20 && !(slow && now - since > 2)) return;
                letAt = now; foreach (Part q in v.parts) foreach (PartModule m in q.Modules) if (m is ModuleEngines e && e.EngineIgnited && Engines.Breathes(e)) { try { e.Shutdown(); } catch (Exception) { } }
                Say.Log("spaceplane: lets its rocket go at " + Say.Far(v.altitude) + ", " + Say.Fast(fast) + ", climbing at " + helm.Rises.ToString("F0") + " degrees");
            }
            // (on its back: the nose over first, or the wings would lift the plane into it)
            Says = "Letting the rocket go"; bool above = carrier != null && carrier.vessel == keeps.vessel && Vector3.Dot(keeps.transform.position - carrier.transform.position, -v.ReferenceTransform.forward) > 0.5f; helm.Climb = above ? helm.Rises - 30 : helm.Rises; p.Throttle(1);
            if (above && now - letAt < 1.2) return;
            if (carrier != null && carrier.vessel == keeps.vessel)
            {
                if (lets > 5 || v.currentStage <= 0) { Fail("The rocket didn't come off"); return; }
                if (p.Stager.Since < 1) return; lets++; p.Stager.Fire("lets go"); if (carrier != null && carrier.vessel == keeps.vessel) return;
            }
            // (the trip goes with the rocket, wherever the part is; and so does the view)
            Vessel w = keeps.vessel; if (w == null) { Fail("The rocket is gone"); return; }
            Box b = Captain.I.Box; Part its = b?.Part; if (its != null && its.vessel != w) b.Stay(w);
            if (w != v) { if (FlightGlobals.ActiveVessel != w) FlightGlobals.ForceSetActiveVessel(w); return; }
            Hand(p, v);
        }

        static bool Chute(Vessel v) { foreach (Part q in v.parts) if (q.inverseStage == v.currentStage - 1 && q.FindModuleImplementing<ModuleParachute>() != null) return true; return false; }

        void Think(Vessel v, V3 r, V3 u, double mass, double fuel)
        {
            if (thinking != null)
            {
                if (!thinking.IsCompleted) return; Task<Found> t = thinking; thinking = null;
                if (t.IsFaulted) Say.Warn(t.Exception.ToString());
                else if (t.Result.How != null) { bool firstOne = paper == null; rise = t.Result.Rise; falls = t.Result.Falls; from = t.Result.At; paper = t.Result.How; if (firstOne) Say.Log("spaceplane: on paper " + (paper.There ? "in orbit with " + paper.Left.ToString("F0") + " m/s left" : "short of orbit") + ", nose at " + (Math.Atan(rise) * Deg).ToString("F0") + ", " + paper.Burns.ToString("F0") + " s"); }
            }
            if (now - thought < 3) return; thought = now; double a = double.IsNaN(rise) ? rise : rise - falls * (now - from), b = falls, begins = now; Wings w = wings; PushTable k = push; double up = height;
            thinking = Task.Run(() => { var f = new Found { Rise = a, Falls = b, At = begins }; f.How = Ascent.Find(at, sky, w, k, r, u, begins, mass, fuel, up, ref f.Rise, ref f.Falls); return f; });
        }

        void Hand(Pilot p, Vessel v) { p.Wing(null); last = new Launch(at, height, plane, tilt) { Began = Began }; doing = Doing.Last; Say.Log("spaceplane: on as a launch, high point " + Say.Far(v.orbit.ApA)); last.Fly(p, v); }

        /// <summary>The hottest of its parts, as a share of what they stand.</summary>
        void Heat(Vessel v)
        {
            double most = 0; Part which = null; foreach (Part q in v.parts) { double h = Math.Max(q.skinTemperature / Math.Max(1, q.skinMaxTemp), q.temperature / Math.Max(1, q.maxTemp)); if (h > most) { most = h; which = q; } }
            if (most > tight + 0.05 && most > 0.7) { tight = most; Say.Log("hot: " + which.partInfo.title + " at " + (100 * most).ToString("F0") + "%"); }
            hot = most;
        }

        // ---------------------------------------------------------------- its engines

        /// <summary>Engines with two ways of breathing are set to the stronger.</summary>
        static void Wet(Vessel v)
        {
            foreach (Part q in v.parts) { MultiModeEngine two = q.FindModuleImplementing<MultiModeEngine>(); if (two == null || !Engines.Breathes(two.PrimaryEngine)) continue; bool both = Engines.Breathes(two.SecondaryEngine); if (both ? two.runningPrimary : !two.runningPrimary) two.ModeEvent(); }
        }

        /// <summary>The fuel its rockets can burn, tonnes.</summary>
        double Fuel(Vessel v)
        {
            var need = new Dictionary<int, double>(); double flow = 0, seconds = double.MaxValue;
            foreach (Part q in v.parts) foreach (PartModule m in q.Modules)
            {
                if (!(m is ModuleEngines e) || Engines.Breathes(e) || e.throttleLocked || !(e.maxFuelFlow > 0)) continue; double all = 0; foreach (Propellant k in e.propellants) if (k.name != "ElectricCharge") all += k.ratio * k.resourceDef.density; if (all <= 0) continue; double f = e.maxFuelFlow * e.thrustPercentage / 100.0; flow += f;
                foreach (Propellant k in e.propellants) { double x = k.ratio * k.resourceDef.density; if (x <= 0 || k.name == "ElectricCharge") continue; need.TryGetValue(k.id, out double had); need[k.id] = had + f * x / all; }
            }
            if (flow <= 0) return 0;
            foreach (KeyValuePair<int, double> k in need) { double has = 0; foreach (Part q in v.parts) foreach (PartResource s in q.Resources) if (s.info.id == k.Key && s.flowState) has += s.amount * s.info.density; seconds = Math.Min(seconds, has / k.Value); }
            return seconds > 1e8 ? 0 : flow * seconds;
        }

        /// <summary>What all of its engines give, by height and speed; and, where its rockets sit on something it lets go of (or that lets go of it), one of those and one of the jets.</summary>
        static PushTable Pushes(Vessel v, CelestialBody b, out Part keeps, out Part carrier)
        {
            var t = new PushTable(); var jets = new List<ModuleEngines>(); var rockets = new List<ModuleEngines>(); keeps = carrier = null;
            foreach (Part q in v.parts)
            {
                MultiModeEngine two = q.FindModuleImplementing<MultiModeEngine>();
                foreach (PartModule m in q.Modules)
                {
                    if (!(m is ModuleEngines e) || !(e.maxFuelFlow > 0) || e.throttleLocked) continue;
                    // (of two ways of breathing, the stronger: the way it is set now)
                    if (Engines.Breathes(e)) { if (two == null || !Engines.Breathes(two.SecondaryEngine) || e == (two.runningPrimary ? two.PrimaryEngine : two.SecondaryEngine)) jets.Add(e); } else rockets.Add(e);
                }
            }
            foreach (ModuleEngines e in rockets) foreach (ModuleEngines j in jets) if (keeps == null && e.part != j.part && Parted(e.part, j.part)) { keeps = e.part; carrier = j.part; }
            for (int i = 0; i < PushTable.Highs; i++)
            {
                double h = i * 1000, press = b.GetPressure(h) * PhysicsGlobals.KpaToAtmospheres, thick = b.GetDensity(b.GetPressure(h), b.GetTemperature(h));
                foreach (ModuleEngines e in rockets) { t.Rocket[i] += Engines.Push(e, press, thick, 0, out double f); if (i == PushTable.Highs - 1) t.Flow += f; }
                for (int j = 0; j < PushTable.Machs; j++) foreach (ModuleEngines e in jets) { t.Jet[i, j] += Engines.Push(e, press, thick, j * 0.1, out double f); t.Burn[i, j] += f; }
            }
            return t;
        }

        /// <summary>Whether a stage that is still to come parts one of two parts from the other.</summary>
        static bool Parted(Part a, Part b)
        {
            var up = new HashSet<Part>(); for (Part q = a; q != null; q = q.parent) up.Add(q); Part meets = b; while (meets != null && !up.Contains(meets)) meets = meets.parent;
            bool Cuts(Part from) { for (Part q = from; q != null && q != meets; q = q.parent) { ModuleDecouplerBase d = q.FindModuleImplementing<ModuleDecouplerBase>(); if (d != null && d.stagingEnabled && !d.isDecoupled) return true; } return false; }
            ModuleDecouplerBase m = meets != null ? meets.FindModuleImplementing<ModuleDecouplerBase>() : null; return Cuts(a) || Cuts(b) || m != null && m.stagingEnabled && !m.isDecoupled;
        }

        public override void Ended(Pilot p, Vessel v)
        {
            off?.Ended(p, v); last?.Ended(p, v); p.Wing(null); p.Wheel = 0;
#if DEV
            sheet?.Dispose(); sheet = null; told = double.MaxValue;
#endif
        }

#if DEV
        System.IO.StreamWriter sheet;
        void Trace(Vessel v, double fast)
        {
            if (sheet == null) { System.IO.Directory.CreateDirectory(KSPUtil.ApplicationRootPath + "Logs/autopilot"); sheet = new System.IO.StreamWriter(new System.IO.FileStream(KSPUtil.ApplicationRootPath + "Logs/autopilot/climb.csv", System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete)) { AutoFlush = true }; sheet.WriteLine("t,doing,high,want,fast,mach,q,rises,climb,angle,nose,side,bank,gathers,gains,lifts,paperpush,paperdrag,paperlift,push,mass,fuel,ap,left,hot,sp,sr,sy,pitch"); }
            double q = v.dynamicPressurekPa, m = v.mach; Vector3 k = helm.Stick; double pitch = Math.Asin(Cut(Vector3d.Dot(v.ReferenceTransform.up, Where.Up(v)), -1, 1)) * Deg;
            sheet.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1},{1},{2:F0},{3:F0},{4:F1},{5:F2},{6:F2},{7:F2},{8:F2},{9:F2},{10:F2},{11:F2},{12:F1},{13:F1},{14:F2},{15:F2},{16:F1},{17:F1},{18:F1},{19:F1},{20:F2},{21:F2},{22:F0},{23:F0},{24:F2},{25:F2},{26:F2},{27:F2},{28:F1}",
                now, doing, v.altitude, wantHigh, fast, m, q, helm.Rises, helm.Climb, helm.Angle, helm.Nose, helm.Side, helm.Banked, gathers, helm.Gains, helm.Lifts, doing == Doing.Jets ? push.Jets(v.altitude, m) : push.Rockets(v.altitude), q * wings.Dragged(m, helm.Angle, v.atmDensity * fast), q * WingTable.At(wings.Lift, m, helm.Angle), Engines.Now(v), v.totalMass, Fuel(v), v.orbit.ApA, paper?.Left ?? 0, hot, k.x, k.y, k.z, pitch));
        }
#endif
    }
}
