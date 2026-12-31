using System;
using System.Collections.Generic;
using ModuleWheels;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>The driven wheels of a craft: which way they take it, how fast, and how much it leans on them.</summary>
    public sealed class Rover
    {
        public readonly List<ModuleWheelMotor> Motors = new List<ModuleWheelMotor>(); public readonly List<ModuleWheelBase> Wheels = new List<ModuleWheelBase>(); public readonly List<ModuleWheelSteering> Steers = new List<ModuleWheelSteering>();
        /// <summary>From its foremost wheel to its last, between its sides, and its middle over the ground, metres.</summary>
        public double Base = 2, Track = 2, Tall = 1, Before = 1, Behind = 1;
        /// <summary>The fastest its wheels turn, metres a second; what they push it with at a walk, kN.</summary>
        public double Top = 10, Push;
        /// <summary>The motors came out the other way about than they were taken for.</summary>
        public int Way = 1;

        /// <summary>The craft as something to drive; none: it has not two motors that work.</summary>
        public static Rover Of(Vessel v)
        {
            var r = new Rover(); double top = double.MaxValue;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (m is ModuleWheelMotor q) { if (!q.motorEnabled || Broken(p)) continue; r.Motors.Add(q); top = Math.Min(top, Math.Min(q.wheelSpeedMax, q.torqueCurve != null && q.torqueCurve.maxTime > 1f ? q.torqueCurve.maxTime : 1e6)); }
                    else if (m is ModuleWheelBase w && w.wheelType != WheelType.LEG) r.Wheels.Add(w);
                    else if (m is ModuleWheelSteering s && s.steeringEnabled) r.Steers.Add(s);
                }
            if (r.Motors.Count < 2) return null; r.Top = top; r.Measure(v); return r;
        }
        static bool Broken(Part p) { foreach (PartModule m in p.Modules) if (m is ModuleWheelDamage d && d.isDamaged) return true; return false; }

        /// <summary>The way it goes with the stick forward, in the world.</summary>
        public Vector3d Ahead()
        {
            Vector3 a = Vector3.zero; foreach (ModuleWheelMotor m in Motors) if (m != null && m.part != null) a += m.part.partTransform.forward * (m.GetMotorOrientationSign() * (m.motorInverted ? -1f : 1f));
            return a.sqrMagnitude < 0.01f ? Vector3d.zero : (Vector3d)a.normalized * Way;
        }

        public void Measure(Vessel v)
        {
            Vector3d on = Ahead(), up = Where.Up(v), side = Vector3d.Cross(up, on); if (on.sqrMagnitude < 0.5) return; double f0 = 1e9, f1 = -1e9, s0 = 1e9, s1 = -1e9, low = 1e9; Push = 0;
            foreach (ModuleWheelBase w in Wheels) { if (w == null || w.part == null) continue; Vector3d d = (Vector3d)w.part.transform.position - v.CoMD; double f = Vector3d.Dot(d, on), s = Vector3d.Dot(d, side), h = Vector3d.Dot(d, up) - w.radius; f0 = Math.Min(f0, f); f1 = Math.Max(f1, f); s0 = Math.Min(s0, s); s1 = Math.Max(s1, s); low = Math.Min(low, h); }
            foreach (ModuleWheelMotor m in Motors) { ModuleWheelBase w = m?.part?.FindModuleImplementing<ModuleWheelBase>(); if (w != null && m.torqueCurve != null) Push += m.torqueCurve.Evaluate(1f) / Math.Max(0.05, w.radius); }
            if (f1 - f0 > 0.2) { Base = f1 - f0; Before = f1; Behind = -f0; } if (s1 - s0 > 0.2) Track = s1 - s0; if (low < -0.05 && low > -50) Tall = -low;
        }

        /// <summary>It stands on its wheels, on ground: upright, and not on its tail like a rocket that has wheels on its side.</summary>
        public bool Stands(Vessel v)
        {
            if (!v.LandedOrSplashed || v.Splashed) return false; Vector3d on = Ahead(); if (on.sqrMagnitude < 0.5 || Math.Abs(Vector3d.Dot(on, Where.Up(v))) > 0.64) return false;
            int down = 0; foreach (ModuleWheelBase w in Wheels) if (w != null && w.isGrounded) down++; return down >= 2;
        }
        public int Down() { int down = 0; foreach (ModuleWheelBase w in Wheels) if (w != null && w.isGrounded) down++; return down; }

        /// <summary>How far its front wheels turn at a speed, radians (0: it has none that turn, and is turned by its motors).</summary>
        public double Turns(double fast) { double most = 0; foreach (ModuleWheelSteering s in Steers) if (s != null) most = Math.Max(most, s.steeringCurve != null && s.steeringCurve.maxTime > 0.1f ? s.steeringCurve.Evaluate((float)Math.Abs(fast)) : s.steeringRange); return most * Math.PI / 180; }
    }

    /// <summary>
    /// Over the ground on driven wheels to a place: along a way that goes round what is too steep or wet (Trail.cs), as fast as its wheels,
    /// its width and the bumps ahead allow, round whatever stands in the way, and to a stop there.
    /// </summary>
    public sealed class Drive : Program
    {
        public override string Name => "Driving";
        readonly World at; readonly double lat, lon; readonly string place;
        /// <summary>It stands where it was to go.</summary>
        public bool There { get; private set; }
        Rover rover; Trail far, near; List<double[]> main, way, ahead1; readonly List<double[]> walls = new List<double[]>(); double[] nearTo; int on; bool begun, braked, resting, lit, last, calm;
        double now, before, since, want, gas, hold, steer, sum, left = double.NaN, slow = 1e9, looked = -10, seen = -10, moved, back, tested = -1, charge = 1, charged, wait, steepest = 0.35, off = double.NaN, tipped = double.NaN, dodge, dodges = -10, held, was, strong = 3.2; int stuck, blocked;
        Vector3 top; const double Deg = 180 / Math.PI;

        public Drive(World at, double lat, double lon, string place) { this.at = at; this.lat = lat; this.lon = lon; this.place = place; }
        static double Cut(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;
        double High(double la, double lo) => SkyNow.GroundAt(at, la, lo);
        /// <summary>The same with what it has run up against standing on it.</summary>
        double Ground(double la, double lo) { double h = High(la, lo); foreach (double[] w in walls) if (at.Apart(la, lo, w[0], w[1]) < 13) return h + 500; return h; }

        public override void Fly(Pilot p, Vessel v)
        {
            now = Planetarium.GetUniversalTime(); if (!begun) Begin(v); double dt = Math.Max(0.005, TimeWarp.fixedDeltaTime);
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            if (rover == null || rover.Motors.Count < 2) { GiveUp("No wheels to drive on"); return; }
            Vector3d up = Where.Up(v), ahead = rover.Ahead(); if (ahead.sqrMagnitude < 0.5) { GiveUp("No wheels to drive on"); return; }
            ahead = Vector3d.Exclude(up, ahead).normalized; double fast = Vector3d.Dot(v.srf_velocity, ahead), pull = Ship.Pull(v), far = at.Apart(v.latitude, v.longitude, lat, lon);
            if (now - seen > 0.5) { seen = now; v.GetConnectedResourceTotals(PartResourceLibrary.ElectricityHashcode, out double has, out double most); charge = most > 0 ? has / most : 1; rover.Measure(v); Lamps(v); }
            // ---- in the air for a moment, or on its side
            Vector3d mine = v.ReferenceTransform.TransformDirection(top); double tilt = Vector3d.Angle(mine, up);
            if (rover.Down() == 0) { if (double.IsNaN(off)) off = now; if (now - off > 0.25) { p.Wheels(0, 0); Level(p, v, up, ahead); Says = "In the air"; if (now - off > 40) GiveUp("It isn't on its wheels"); return; } } else if (!double.IsNaN(off)) { off = double.NaN; p.PointNowhere(); p.RollFrom = p.RollTo = null; }
            if (tilt > 62) { if (double.IsNaN(tipped)) tipped = now; if (now - tipped > 6 && v.srfSpeed < 0.5) { GiveUp("It tipped over"); return; } } else tipped = double.NaN;
            // ---- the battery
            if (resting) { Rest(p, v); return; }
            if (charge < 0.07 && Math.Abs(fast) < 60) { resting = true; wait = now; charged = charge; Say.Log("drive: the battery is empty"); return; }
            // ---- which way
            if (!Route(v, far)) { Brakes(v, true); p.Wheels(0, 0); if (!Done) Says = "Looking for a way"; moved = now; return; }
            double goes = Follow(v, fast, out double bend, out double end);
            if (now - looked > 0.15) { looked = now; slow = Bumps(v, fast, pull, goes); dodge = Clear(v, up, fast, goes); }
            if (double.IsNaN(dodge)) { slow = Math.Min(slow, Math.Max(0, 0.5 * (blocks - 4))); } else if (Math.Abs(dodge) > 1) { goes = World.Wrap(goes + dodge); double l = Math.Max(5, 1.2 * Math.Abs(fast)); bend = 2 * Math.Sin(Cut(World.Wrap(goes - Heading(v, ahead)), -90, 90) / Deg) / l; dodges = now; }
            // ---- how fast
            double lean = pull * 0.5 * rover.Track / Math.Max(0.2, rover.Tall), side = Math.Min(0.45 * pull, 0.42 * lean), stops = Math.Min(3.2, 0.33 * pull), top1 = Math.Min(0.92 * rover.Top, 26);
            // (how well its brakes hold it, as they showed so far)
            if (braked && Math.Abs(fast) > 2.5) { held += dt; if (held > 0.4) strong += (Cut((was - fast) / dt, 0.4, 6) - strong) * Math.Min(1, dt / 0.6); } else held = 0; was = fast; stops = Math.Min(stops, 0.95 * strong);
            want = Math.Min(top1, Math.Min(slow, Math.Sqrt(side / Math.Max(1e-4, Math.Abs(bend))))); double ends = Math.Sqrt(2 * 0.7 * stops * Math.Max(0, end - 1.2 - 0.3 * Math.Abs(fast))) + 0.4; want = Math.Min(want, ends); double turned = World.Wrap(goes - Heading(v, ahead)); if (Math.Abs(turned) > 35) want = Math.Min(want, Math.Max(2, 5 - Math.Abs(turned) / 45)); if (now - dodges < 2) want = Math.Min(want, 7);
            if (now < back) { want = -2.2; bend = -bend; }
            // (there, or as near as it gets)
            if (far < 2 || far < 6 && (Math.Abs(turned) > 50 || fast > 5) || last && end < 1.5 && far < 60) { p.Wheels(0, 0); Brakes(v, true); Says = "Stopping"; if (v.srfSpeed < 0.3) { There = true; Finish(Say.Far(far) + " from the spot"); } return; }
            // ---- the wheels
            double needs = Cut(0.9 * (want - fast), -2 * stops, 0.45 * pull), slope = Vector3d.Dot(v.srf_velocity, up) / Math.Max(1, Math.Abs(fast)) * Math.Sign(fast), can = Math.Max(0.3, rover.Push / Math.Max(0.01, v.totalMass));
            hold = Cut(hold + 0.35 * dt * (want - fast), -0.7, 0.9); if (want < 0.3) hold = 0; double asks = (needs + pull * Cut(slope, -0.6, 0.6)) / can + hold; gas += Cut(Cut(asks, -1, 1) - gas, -3 * dt, 1.6 * dt);
            bool stop = want < 0.3 || fast > want + (want == ends ? 0.8 : 2.5) || braked && fast > want + (want == ends ? 0.2 : 0.7) && want < fast; Brakes(v, stop && fast > -0.5, 1.6 * Math.Min(3.2, 0.33 * pull) + 1.5 * Math.Max(0, fast - want - 1));
            // (turning to the right over 0: the front wheels as far as the bend asks, put right by how it turns in fact)
            double spin = Vector3d.Dot((Vector3d)v.ReferenceTransform.TransformDirection(Where.Turns(v)), up), has1 = spin, most1 = rover.Turns(fast);
            // (a swing from side to side that does not die down: steered more softly)
            if (turned * swung <= 0) { if (swung != 0 && Math.Abs(has1) > 0.12 && Math.Abs(fast) > 4 && now - dodges > 3) soft = Math.Max(0.35, 0.82 * soft); swung = turned; } soft = Math.Min(1, soft + 0.02 * dt); bend *= soft; double wantSpin = bend * fast;
            sum = Cut(sum + 0.5 / Late(v) * dt * (wantSpin - has1) * (fast >= 0 ? 1 : -1), -0.35, 0.35); double ask = most1 > 0.01 ? 0.8 * Math.Atan(bend * Math.Max(1, rover.Base)) / most1 + (Math.Abs(fast) > 1 ? 1.1 * (wantSpin - has1) * rover.Base / Math.Max(2, Math.Abs(fast)) / most1 * (fast >= 0 ? 1 : -1) + sum : 0) : 1.2 * (wantSpin - has1) + 0.4 * Math.Sign(turned) * (Math.Abs(turned) > 25 ? 1 : 0) + sum;
            ask = Cut(ask, -1, 1); steer += Cut(ask - steer, -4 * dt, 4 * dt); p.Wheels(stop ? 0 : gas, -steer);
            Test(v, fast); Says = Say.Far(Rest(end)) + " to go";
            // ---- not getting on
            bool shut = double.IsNaN(dodge); if (Math.Abs(fast) > 0.6 || want < 0.3 && !shut) moved = now;
            else if (now - moved > (shut ? 2.5 : 6)) { moved = now; stuck++; Say.Log("drive: " + (shut ? "something in the way" : "doesn't move") + " (" + stuck + ")"); if (stuck > 7) { Fail("Stuck"); return; } back = now + 4; hold = 0; if (shut) { Strip.Go(at.Radius, v.latitude, v.longitude, goes, Math.Min(blocks, 40) + 2, out double la, out double lo); walls.Add(new[] { la, lo }); } if (shut || stuck > 1) { way = null; near = null; ahead1 = null; } }
            if (now - before > 60) { before = now; if (!double.IsNaN(left) && left - far > 60) stuck = 0; left = far; }
            bool easy = Math.Abs(turned) < 6 && Math.Abs(fast - want) < 1.5 && now - dodges > 4 && end > 150 && tilt < 14 && now - since > 8 && stuck == 0; if (easy != calm) { calm = easy; Warp.Quick(easy ? 1 : 0); }
#if DEV
            Trace(v, fast, far, end, goes, bend, turned, has1, wantSpin, tilt, slope, asks);
#endif
        }

        void Begin(Vessel v)
        {
            begun = true; since = before = moved = now; rover = Rover.Of(v); if (rover == null) return; Ship.Power(v); Vector3 up = v.ReferenceTransform.InverseTransformDirection((Vector3)Where.Up(v)); top = up.normalized;
            foreach (ModuleWheelBase w in rover.Wheels) { ModuleWheelDeployment d = w.part.FindModuleImplementing<ModuleWheelDeployment>(); if (d != null) { Ship.Gear(v, true); break; } }
            // (as steep as its motors climb with something to spare, and as it stands without tipping)
            double pull = Ship.Pull(v); steepest = Cut(Math.Min(0.62 * rover.Push / Math.Max(0.01, v.totalMass * pull), 0.5 * 0.5 * rover.Track / Math.Max(0.2, rover.Tall)), 0.12, 0.36);
            Say.Log("drive: " + rover.Motors.Count + " motors, " + rover.Steers.Count + " that steer, " + rover.Base.ToString("F1") + " by " + rover.Track.ToString("F1") + " m, middle " + rover.Tall.ToString("F1") + " up, " + v.totalMass.ToString("F1") + " t, pushes " + rover.Push.ToString("F1") + " kN, top " + rover.Top.ToString("F0") + " m/s, slopes to " + (Math.Atan(steepest) * Deg).ToString("F0") + " degrees; " + Say.Far(at.Apart(v.latitude, v.longitude, lat, lon)) + " to go");
        }

        // ---------------------------------------------------------------- the way

        const double Reach = 3000;
        /// <summary>A way to drive on, now; false: it stands and looks for one.</summary>
        bool Route(Vessel v, double far1)
        {
            if (main == null)
            {
                if (far1 < 1.3 * Reach) main = new List<double[]> { new[] { v.latitude, v.longitude }, new[] { lat, lon } };
                else
                {
                    if (far == null) far = new Trail(at.Radius, v.latitude, v.longitude, lat, lon, steepest, at.Sea, false, Ground, 60);
                    if (!far.Step(7)) return false; if (far.Way == null) { GiveUp("Couldn't find a way over land"); return false; } main = far.Way; Say.Log("drive: a way of " + Say.Far(far.Long) + ", " + (main.Count - 1) + " pieces, " + far.Asked + " heights");
                }
            }
            if (way != null)
            {
                // (the next stretch is looked for well before this one ends)
                if (!last && near == null && Rest1(v) < 1200) Next(v);
                if (near != null && near.Step(1.2)) { if (near.Way != null) { ahead1 = near.Way; last = nearLast; } near = null; }
                if (ahead1 != null) { way = ahead1; ahead1 = null; on = 0; } return true;
            }
            if (near == null) Next(v); if (!near.Step(7)) return false;
            if (near.Way == null) { near = null; if (++blocked > 3) { GiveUp("Couldn't find a way over land"); return false; } steepest *= 1.15; return false; }
            way = near.Way; last = nearLast; near = null; on = 0; Say.Log("drive: the first " + Say.Far(Long(way)) + ", " + (way.Count - 1) + " pieces"); return true;
        }
        bool nearLast;

        /// <summary>A fine way to a place some three kilometres on along the great one.</summary>
        void Next(Vessel v)
        {
            int best = 1; double least = double.MaxValue, at0 = 0; for (int i = 1; i < main.Count; i++) { var s = Piece(main, i); s.Place(v.latitude, v.longitude, out double x, out double y); double d = x < 0 ? Math.Sqrt(x * x + y * y) : x > s.Long ? Math.Sqrt((x - s.Long) * (x - s.Long) + y * y) : Math.Abs(y); if (d < least) { least = d; best = i; at0 = Cut(x, 0, s.Long); } }
            double go = Reach; nearTo = main[main.Count - 1]; nearLast = true; for (int i = best; i < main.Count; i++) { var s = Piece(main, i); if (at0 + go < s.Long) { s.Spot(at0 + go, 0, out double la, out double lo); nearTo = new[] { la, lo }; nearLast = false; break; } go -= s.Long - at0; at0 = 0; }
            // (nearly there: all the way at once)
            if (!nearLast && at.Apart(nearTo[0], nearTo[1], lat, lon) < 900) { nearTo = new[] { lat, lon }; nearLast = true; }
            near = new Trail(at.Radius, v.latitude, v.longitude, nearTo[0], nearTo[1], steepest, at.Sea, false, Ground, 18, 130);
        }
        Strip Piece(List<double[]> w, int i) => new Strip(at.Radius, w[i - 1][0], w[i - 1][1], 0, w[i][0], w[i][1], 0);
        double Long(List<double[]> w) { double d = 0; for (int i = 1; i < w.Count; i++) d += at.Apart(w[i - 1][0], w[i - 1][1], w[i][0], w[i][1]); return d; }
        double Rest1(Vessel v) { double d = 0; for (int i = Math.Max(1, on + 1); i < way.Count; i++) d += i == Math.Max(1, on + 1) ? at.Apart(v.latitude, v.longitude, way[i][0], way[i][1]) : at.Apart(way[i - 1][0], way[i - 1][1], way[i][0], way[i][1]); return d; }
        double Rest(double end) => last || nearTo == null ? end : end + at.Apart(way[way.Count - 1][0], way[way.Count - 1][1], lat, lon);

        double Heading(Vessel v, Vector3d d) => Helm.HeadingOf(v, d);

        /// <summary>The heading to go: to a point some way ahead on the line; how sharply that turns (1/m, right over 0), and how much of the way is left.</summary>
        /// <summary>How much later its wheels answer than on Kerbin.</summary>
        static double Late(Vessel v) => Math.Sqrt(Cut(9.81 / Math.Max(0.1, Ship.Pull(v)), 1, 8));
        double Follow(Vessel v, double fast, out double bend, out double end)
        {
            double x, y; Strip s; while (true) { s = Piece(way, on + 1); s.Place(v.latitude, v.longitude, out x, out y); if (x > s.Long - Math.Max(3, 0.35 * Math.Abs(fast)) && on + 2 < way.Count) { on++; continue; } break; }
            // (where its wheels are pressed down less they answer later: further ahead, or it weaves)
            double look = Cut(1.8 * Late(v) * Math.Abs(fast) + 0.8 * rover.Base, 6, 60), go = Math.Max(0, x) + look; end = s.Long - x; for (int i = on + 2; i < way.Count; i++) end += Piece(way, i).Long;
            int k = on + 1; Strip q = s; while (go > q.Long && k + 1 < way.Count) { go -= q.Long; q = Piece(way, ++k); } q.Spot(Math.Min(go, q.Long), 0, out double la, out double lo);
            double to = Strip.Toward(at.Radius, v.latitude, v.longitude, la, lo, out double d), a = World.Wrap(to - Heading(v, rover.Ahead())); bend = 2 * Math.Sin(Cut(a, -90, 90) / Deg) / Math.Max(4, d);
            // (a corner ahead: slowly enough to take it within a few metres of the line)
            slowAt = 1e9; double run = s.Long - x; for (int i = on + 1; i + 1 < way.Count && run < 160; i++) { double c = Math.Abs(World.Wrap(Piece(way, i + 1).Heading(0) - Piece(way, i).Heading(Piece(way, i).Long))) / Deg; if (c > 0.12) { double r = 9 / Math.Max(0.01, 1 / Math.Cos(Math.Min(1.2, c / 2)) - 1); corner = Math.Sqrt(0.3 * Ship.Pull(v) * Math.Min(r, 400)); slowAt = Math.Min(slowAt, Math.Sqrt(corner * corner + 2 * 0.2 * Ship.Pull(v) * Math.Max(0, run - 6))); } run += Piece(way, i + 1).Long; }
            return to;
        }
        double slowAt = 1e9, corner, soft = 1, swung;

        /// <summary>The fastest it can go over what is coming: no faster than its wheels stay on the ground over a crest, nor into a hollow or down a slope than it can bear.</summary>
        double Bumps(Vessel v, double fast, double pull, double goes)
        {
            double u = Math.Max(3, Math.Abs(fast)), step = Math.Max(4, 0.22 * u), brakes = 0.22 * pull, reach = Math.Min(160, 14 + 1.2 * u + u * u / (2 * brakes)), best = slowAt; Strip s = Piece(way, on + 1); s.Place(v.latitude, v.longitude, out double x, out _); int k = on + 1; double had = double.NaN, had2 = double.NaN; x = Math.Max(0, x);
            Strip.Go(at.Radius, v.latitude, v.longitude, goes, step, out _, out _);
            for (double d = 0; d <= reach; d += step)
            {
                double go = x + d; Strip q = s; k = on + 1; while (go > q.Long && k + 1 < way.Count) { go -= q.Long; q = Piece(way, ++k); } if (go > q.Long + step) break; q.Spot(go, 0, out double la, out double lo); double h = High(la, lo);
                if (!double.IsNaN(had2))
                {
                    double c = (h - 2 * had + had2) / (step * step), slope = Math.Abs(h - had2) / (2 * step), most = 1e9; if (c < -1e-5) most = Math.Sqrt(0.42 * pull / -c); else if (c > 1e-5) most = Math.Sqrt(0.75 * pull / c);
                    if (slope > 0.16) most = Math.Min(most, 4 + 60 * Math.Max(0, 0.36 - slope)); most = Math.Max(2.5, most); double to = Math.Max(0, d - step - 0.6 * u); best = Math.Min(best, Math.Sqrt(most * most + 2 * brakes * to));
                }
                had2 = had; had = h;
            }
            return best;
        }

        // ---------------------------------------------------------------- what stands in the way

        static readonly RaycastHit[] hits = new RaycastHit[24]; double blocks;
        /// <summary>How far it has to turn from its heading to go clear of what stands ahead, degrees (0: nothing does); none: no way past, and how far that is.</summary>
        double Clear(Vessel v, Vector3d up, double fast, double goes)
        {
            blocks = 1e9; double reach = Cut(3.2 * Math.Abs(fast), 14, 70), half = 0.5 * rover.Track + 0.9; Vector3d north = Where.North(v), east = Where.East(v), from = v.CoMD + up * (0.35 - 0.45 * rover.Tall); double best = double.NaN, free = 0;
            // (the ground's own slope here: the rays go along it)
            Vector3d face = up; if (Physics.Raycast((Vector3)(v.CoMD + up * 0.5), -(Vector3)up, out RaycastHit under, 30f, 1 << 15, QueryTriggerInteraction.Ignore)) face = under.normal;
            for (int n = 0; n < 15; n++)
            {
                double turn = (n + 1) / 2 * 11 * ((n & 1) == 1 ? 1 : -1) * (dodge >= 0 || double.IsNaN(dodge) ? 1 : -1), a = (goes + turn) / Deg; Vector3d on = Vector3d.Exclude(face, Math.Cos(a) * north + Math.Sin(a) * east).normalized, side = Vector3d.Cross(face, on).normalized; double clear = reach;
                for (int k = -1; k <= 1; k++) clear = Math.Min(clear, Free(v, from + side * (k * half), on, up, reach));
                if (n == 0) { blocks = clear; if (clear >= reach) return 0; } if (clear >= reach) return turn; if (clear > free) { free = clear; best = turn; }
            }
            return free > Math.Max(11, 1.6 * blocks) ? best : double.NaN;
        }
        double Free(Vessel v, Vector3d from, Vector3d on, Vector3d up, double reach)
        {
            int n = Physics.RaycastNonAlloc((Vector3)from, (Vector3)on, hits, (float)reach, (1 << 15) | 1 | (1 << 17) | (1 << 19), QueryTriggerInteraction.Ignore); double least = reach;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = hits[i]; if (h.distance >= least || h.collider == null) continue; if (Vector3.Dot(h.normal, (Vector3)up) > 0.80f) continue; Part q = h.collider.GetComponentInParent<Part>(); if (q != null && q.vessel == v) continue;
                // (the land itself was looked over already, but for a wall of it)
                if (h.collider.GetComponentInParent<PQ>() != null && Vector3.Dot(h.normal, (Vector3)up) > 0.62f) continue; least = h.distance;
            }
            return least;
        }

        // ---------------------------------------------------------------- the rest

        /// <summary>The motors' way found out: the first metres show it.</summary>
        void Test(Vessel v, double fast)
        {
            if (tested < 0) { if (gas > 0.08 && now > back) tested = now; return; } if (tested > 1e17) return;
            if (now - tested > 0.8 && fast < -0.35 && gas > 0.05) { rover.Way = -rover.Way; tested = now; gas = hold = 0; Say.Log("drive: its motors go the other way about"); } else if (fast > 1.5) tested = 1e18;
        }

        /// <summary>The battery let fill up, standing.</summary>
        void Rest(Pilot p, Vessel v)
        {
            p.Wheels(0, 0); Brakes(v, true); Says = "Charging, " + (100 * charge).ToString("F0") + "%"; moved = now; if (calm) { calm = false; Warp.Quick(0); } if (v.srfSpeed > 0.1) { wait = now; charged = charge; return; }
            if (charge > 0.85) { resting = false; Warp.Stop(); return; } if (charge > charged + 0.02) { charged = charge; wait = now; }
            if (now - wait > 1.3 * Math.Max(21600, Math.Abs(at.Day))) { GiveUp("Out of power"); return; } if (now - wait > 3 || Warp.On) Warp.To(now + 600);
        }

        /// <summary>Off the ground: kept level with it, so that it comes down on its wheels.</summary>
        void Level(Pilot p, Vessel v, Vector3d up, Vector3d ahead)
        {
            Vector3d face = up; if (Physics.Raycast((Vector3)v.CoMD, -(Vector3)up, out RaycastHit hit, 300f, 1 << 15, QueryTriggerInteraction.Ignore)) face = hit.normal;
            Transform t = v.ReferenceTransform; Quaternion turn = Quaternion.FromToRotation(t.TransformDirection(top), (Vector3)face); p.Point((Vector3d)(turn * t.up)); Vector3 side = Mathf.Abs(Vector3.Dot(top, Vector3.up)) > 0.7f ? t.forward : t.TransformDirection(top); p.RollFrom = side; p.RollTo = turn * side;
        }

        void Lamps(Vessel v) { bool dark = !v.directSunlight; if (dark && !lit) { lit = true; if (!v.ActionGroups[KSPActionGroup.Light]) v.ActionGroups.SetGroup(KSPActionGroup.Light, true); } else if (!dark && lit) { lit = false; if (v.ActionGroups[KSPActionGroup.Light]) v.ActionGroups.SetGroup(KSPActionGroup.Light, false); } }
        /// <summary>The brakes: as hard as it can take without going over, or no more than asked for.</summary>
        void Brakes(Vessel v, bool on1, double most = 1e9)
        {
            braked = on1; if (!on1) { brake.Off(v); return; } if (v.srfSpeed < 0.8 || rover == null) { brake.Full(v); return; }
            Vector3d ahead = rover.Ahead(); bool rolls = Vector3d.Dot(v.srf_velocity, ahead) >= 0; double falls = -v.verticalSpeed / Math.Max(1, v.srfSpeed);
            brake.Press(v, Math.Min(0.6 * WheelBrakes.Tips(v, rolls ? rover.Before : rover.Behind, rover.Tall, falls), most));
        }
        readonly WheelBrakes brake = new WheelBrakes();

        public override void Ended(Pilot p, Vessel v)
        {
            Warp.Quick(0); p.Wheels(double.NaN, 0); p.RollFrom = p.RollTo = null; if (v != null && v.LandedOrSplashed) Brakes(v, true);
#if DEV
            sheet?.Dispose(); sheet = null;
#endif
        }

#if DEV
        System.IO.StreamWriter sheet; double wrote;
        void Trace(Vessel v, double fast, double far1, double end, double goes, double bend, double turned, double spin, double wantSpin, double tilt, double slope, double asks)
        {
            if (now - wrote < 0.2) return; wrote = now;
            if (sheet == null) { System.IO.Directory.CreateDirectory(KSPUtil.ApplicationRootPath + "Logs/autopilot"); sheet = new System.IO.StreamWriter(new System.IO.FileStream(KSPUtil.ApplicationRootPath + "Logs/autopilot/drive.csv", System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete)) { AutoFlush = true }; sheet.WriteLine("t,lat,lon,fast,want,far,end,goes,turned,bend,spin,wantSpin,steer,gas,brake,slow,corner,dodge,blocks,tilt,slope,asks,hold,charge,down"); }
            sheet.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1},{1:F6},{2:F6},{3:F2},{4:F2},{5:F1},{6:F1},{7:F1},{8:F1},{9:F4},{10:F3},{11:F3},{12:F2},{13:F2},{14},{15:F1},{16:F1},{17:F0},{18:F0},{19:F1},{20:F3},{21:F2},{22:F2},{23:F2},{24}", now, v.latitude, v.longitude, fast, want, far1, end, goes, turned, bend, spin, wantSpin, steer, gas, braked ? 1 : 0, Math.Min(999, slow), Math.Min(999, slowAt), dodge, Math.Min(999, blocks), tilt, slope, asks, hold, charge, rover.Down()));
        }
#endif
    }
}
