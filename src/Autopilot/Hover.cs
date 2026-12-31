using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// To a place through the air for a craft that hangs in it: helicopters, and craft whose engines push straight up through their belly.
    /// Up, over at a safe height, stopped above the spot and let down on it. It leans the way it should speed up, and its nose looks where
    /// it goes.
    /// </summary>
    public sealed class Hover : Program
    {
        public override string Name => "Flying";
        readonly World at; double lat, lon; readonly double endLat, endLon; readonly string place;
        /// <summary>It is down again where it was to go, or as near as it got.</summary>
        public bool Down { get; private set; }

        enum Doing { Start, Up, Go, Land, Settled, Charge }
        Doing doing = Doing.Start; Rotors rotors; Vector3 axis; bool begun, lifted, off, spares; int fired, lacks; float turned; double whirl;
        double now, since, near, aground, bears, slides, lit = -10, lat0, lon0, far, foot, footAt = -10, topAt = -10, top, raise, lean, heading = double.NaN, still = double.NaN, still0, lasts = double.PositiveInfinity, told = -10; Vector3d toward, pressed; readonly Store store = new Store();
        const double Deg = 180 / Math.PI;

        public Hover(World at, double lat, double lon, string place) { this.at = at; this.lat = endLat = lat; this.lon = endLon = lon; this.place = place; }
        static double Cut(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;

        // ---------------------------------------------------------------- which craft

        /// <summary>The way its engines push, in its own frame, and how hard (kN here): those that burn, or (none does) those the next stage with any lights.</summary>
        static Vector3 Engines(Vessel v, out double kN)
        {
            Vector3 sum = Vector3.zero; kN = 0; int stage = -1; bool burns = false; double air = v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres;
            for (int pass = 0; pass < 2; pass++)
                foreach (Part p in v.parts)
                    foreach (PartModule m in p.Modules)
                    {
                        if (!(m is ModuleEngines e) || !e.isEnabled || e.flameout || e.throttleLocked || e.maxThrust <= 0 || e.thrustTransforms == null || e.thrustTransforms.Count == 0) continue;
                        if (pass == 0) { burns |= e.EngineIgnited; stage = Math.Max(stage, p.inverseStage); continue; } if (burns ? !e.EngineIgnited : p.inverseStage != stage) continue;
                        double vac = e.atmosphereCurve.Evaluate(0f), push = e.maxThrust * (e.thrustPercentage / 100.0) * (vac > 0 ? e.atmosphereCurve.Evaluate((float)air) / vac : 1); foreach (Transform t in e.thrustTransforms) if (t != null) sum -= t.forward * (float)(push / e.thrustTransforms.Count);
                    }
            kN = sum.magnitude; return kN > 1e-3 ? v.ReferenceTransform.InverseTransformDirection(sum / (float)kN) : Vector3.zero;
        }

        /// <summary>It hangs from upright rotors; or its engines push straight up as it stands, far across its nose, and can lift it.</summary>
        public static bool Can(Vessel v)
        {
            if (v == null || v.isEVA || v.parts == null) return false; if (v.mainBody.atmosphere && v.staticPressurekPa > 3 && Rotors.Of(v) != null) return true;
            Vector3 a = Engines(v, out double kN); if (kN <= 0 || a.y > 0.77f) return false; return Vector3.Dot(v.ReferenceTransform.TransformDirection(a), Where.Up(v)) > 0.9f && kN > 1.08 * v.totalMass * Ship.Pull(v);
        }
        /// <summary>Its engines push across its nose, so that it cannot be flown up into an orbit as a rocket.</summary>
        public static bool Across(Vessel v) { Vector3 a = Engines(v, out double kN); return kN > 0 && a.y < 0.5f; }
        public static bool Turns(Vessel v) => v.mainBody.atmosphere && Rotors.Of(v) != null;
        /// <summary>The speed change its engines would spend on hanging in the air for so far.</summary>
        public static double Costs(Vessel v, double far) => Ship.Pull(v) * (far / 55 + 45);

        // ---------------------------------------------------------------- flown

        public override void Fly(Pilot p, Vessel v)
        {
            now = Planetarium.GetUniversalTime(); double dt = Math.Max(0.005, TimeWarp.fixedDeltaTime); Vector3d up = Where.Up(v); Transform t = v.ReferenceTransform;
            if (!begun) { Begin(p, v); if (Done) return; }
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            if (now - footAt > 3) { foot = Touchdown.Lowest(v); footAt = now; }
            double high = Above(v, up), rise = v.verticalSpeed, pull = Ship.Pull(v), mass = Math.Max(1e-6, v.totalMass); Vector3d flat = Vector3d.Exclude(up, v.srf_velocity); double side = flat.magnitude;
            // (its wheels held while it stands, not in the air: the same key opens air brakes)
            if (high > 3) { if (!lifted) Held(v, false); lifted = true; } Look(v, up, doing <= Doing.Up ? lat0 : lat, doing <= Doing.Up ? lon0 : lon);

            if (doing == Doing.Charge) { Fill(p, v); return; }

            // ---- what lifts it
            double most = 0;
            if (rotors == null)
            {
                Ship.Engines(v, out most, out _, out _, out int burning, out _);
                if (burning == 0 && doing != Doing.Settled)
                {
                    p.Throttle(0); Says = "Lighting the engines"; if (now - lit < 1.2) return; lit = now;
                    if (fired == 0 && Stager.Relight(v) > 0) { } else if (KSP.UI.Screens.StageManager.CanSeparate && v.currentStage > 0 && Burn.EngineLeft(v)) p.Stager.Fire("to lift off"); else if (fired > 1) { Fail("No engine lit"); return; } if (++fired > 6) Fail("No engine lit"); return;
                }
                if (doing == Doing.Start) { axis = Engines(v, out _); if (axis.sqrMagnitude < 0.5f) return; doing = Doing.Up; since = now; }
            }
            else
            {
                // (one rotor alone twists the craft round against itself)
                whirl += (Math.Abs(Vector3.Dot(Where.Turns(v), axis)) - whirl) * Math.Min(1, dt / 1.5); if (doing <= Doing.Up && high < 3 && whirl > 2 && now - since > 4) { GiveUp("It's spinning, so it needs a tail rotor or a second rotor"); return; }
                if (rotors.Dry && doing != Doing.Settled && !v.LandedOrSplashed) Says = "No power for the rotors"; if (rotors.Dry && v.LandedOrSplashed) { GiveUp("No power for the rotors"); return; }
                if (doing == Doing.Start) { Says = "Spinning up"; Lies(p, v, up); if (now - since > 2 && (rotors.Ready || now - since > 20 && rotors.Turning > 0.45)) { doing = Doing.Up; since = now; } else if (now - since > 30) GiveUp("The rotors don't turn"); return; }
            }

            // ---- down, and still
            if (lifted && doing == Doing.Land && v.LandedOrSplashed && high < 1.5) { if (double.IsNaN(still)) { still = now; Say.Log("touches down at " + (-rise).ToString("F1") + " m/s, " + side.ToString("F1") + " sideways, " + Say.Far(far) + " from the spot"); } doing = Doing.Settled; still0 = now; Held(v, true); }
            if (doing == Doing.Settled)
            {
                Says = "Down"; p.Throttle(0); Lies(p, v, up); if (!v.LandedOrSplashed && now - still0 > 0.5 && high > 1.5) { doing = Doing.Land; still = double.NaN; return; }
                if (!(v.LandedOrSplashed && now - still0 > 2.5 && v.srfSpeed < 0.5 || now - still0 > 12)) return;
                if (!stop) { off = true; Down = true; Finish(Say.Far(far) + " from the spot"); return; } double left = at.Apart(v.latitude, v.longitude, endLat, endLon); if (rotors == null || lacks != PartResourceLibrary.ElectricityHashcode) { off = true; GiveUp("Out of fuel, " + Say.Far(left) + " short"); return; }
                rotors.Rest(); p.PointNowhere(); doing = Doing.Charge; wait = now; charged = Store.Charge(v); Say.Log("charging, " + Say.Far(left) + " still to go"); return;
            }

            // ---- how high, how fast it should rise
            double climb, want; Fuel(v); if (doing == Doing.Up || !v.LandedOrSplashed || high > 1.5) aground = now; else if (now - aground > 12) { GiveUp("It can't get off the ground"); return; }
            if (doing == Doing.Up)
            {
                climb = Cut(0.35 * (30 - high) + 0.5, 0.5, 5); Says = "Climbing, " + Say.Far(Math.Max(0, high)) + " up"; want = 0;
                if (high > 22) { doing = Doing.Go; since = now; } else if (now - since > 30 && high < 1.5) { GiveUp(rotors != null ? "Too heavy for its rotors" : "Too heavy for its engines"); return; }
            }
            else if (doing == Doing.Go)
            {
                Ahead(v, up); double clear = Cut(0.2 * far + 25, 30, 70) + raise, to = top + clear - (v.altitude - foot); climb = Cut(0.3 * to, -7, 8); Says = Say.Far(far) + " to go";
                double brakes = 9.8 * Math.Tan(lean / Deg) * 0.35 * Math.Min(1, pull / 9.8) + 0.15; want = Math.Min(rotors != null ? Cut((0.8 * rotors.Tips - 14) / 1.3, 15, 38) : 65, Math.Min(Math.Sqrt(2 * brakes * far), 0.25 * far)) * Cut((high - 12) / 25, 0.1, 1); if (raise > 0) want = Math.Min(want, 3);
                if (!stop && now - since > 12 && lasts < 45 + high / 4 && lasts < 1.2 * far / Math.Max(10, side) + 30 && now > again)
                {
                    // (where it can have stopped by then, not here, where it only flies past)
                    Strip.Go(at.Radius, v.latitude, v.longitude, Helm.HeadingOf(v, flat), side * side / 4.4 + 10, out double la, out double lo); SkyNow.Flat(at, ref la, ref lo, 800); bool dry = SkyNow.GroundAt(at, la, lo) > 1 || !at.Sea; Say.Log("runs low: " + lasts.ToString("F0") + " s left, " + Say.Far(far) + " to go" + (dry ? "" : ", no ground near by"));
                    if (dry) { lat = la; lon = lo; stop = true; lacks = low; return; } again = now + 10;
                }
                if (far > 20) near = now; if (far < 5 && side < 1.5 || now - near > 15 && side < 2.5) { doing = Doing.Land; Ship.Gear(v, true); }
            }
            else
            {
                climb = -Cut(0.2 * high, 0.7, 6) * (high > 8 && far > 6 ? 0.25 : 1); want = Math.Min(3, 0.3 * far); Says = "Coming down, " + Say.Far(Math.Max(0, high)) + " up"; if (high < 1.2) want = 0;
                // (not onto the ground while it still slides: stopped first, low over it, for as long as that can take)
                if (high > 10 || side < 2.5) slides = now; else if (now - slides < 40) climb = high < 5 ? 0.8 : 0;
            }

            // ---- which way it is to be pushed: toward the speed wanted, and against what holds it back
            double leans = Math.Tan(lean / Deg) * pull; Vector3d miss = toward * want - flat, by = miss * (doing == Doing.Go && side > 8 ? 0.45 : 0.7); bool full = (by + pressed).magnitude > leans;
            if (lifted && (!full || Vector3d.Dot(miss, pressed) < 0)) pressed += miss * (0.07 * dt); if (pressed.magnitude > 0.9 * leans) pressed = pressed.normalized * (0.9 * leans); if (!lifted) pressed = Vector3d.zero; pressed = Vector3d.Exclude(up, pressed);
            Vector3d a = by + pressed; if (a.magnitude > leans) a = a.normalized * leans; if (lifted && (rotors == null || !rotors.Short)) bears = Cut(bears + 0.3 * dt * Cut(climb - rise, -2, 2), -0.25 * pull, 0.25 * pull); double lifts = pull + bears + Cut(1.3 * (climb - rise), -0.45 * pull, 0.5 * pull + 1.5); if (!lifted && high < 0.7) a *= 0.2;
            Vector3d thrust = (a + up * Math.Max(0.35 * pull, lifts)).normalized; Vector3d axisNow = t.TransformDirection(axis); double upright = Math.Max(0.55, Vector3d.Dot(axisNow, up)), kN = mass * lifts / upright;
            if (rotors != null) { rotors.Run(v, kN, spares || doing == Doing.Go && far > 400 && high > 25, p.Stick); p.More = rotors.Can; p.Holds = rotors.Holds; p.Twist = axis * (float)rotors.Twist; lean = Cut(lean + dt * (rotors.Short ? -4 : 1.5), 4, 20); p.Throttle(0); }
            else { lean = Cut(lean + dt * 3, 4, Math.Min(30, Math.Acos(Cut(1.1 * pull / Math.Max(0.1, most / mass), 0, 0.99)) * Deg)); p.Throttle(Cut(kN / Math.Max(0.1, most), 0, 1)); }
            if (double.IsNaN(heading)) heading = Helm.HeadingOf(v, Math.Abs(axis.y) < 0.9 ? t.up : -t.forward); if (doing == Doing.Go && far > 100 && Vector3d.Dot(flat, toward) > -3) heading = Helm.HeadingOf(v, toward);
            Hold(p, v, up, thrust, Where.Of(v, 0, heading));
#if DEV
            Trace(v, up, high, rise, climb, side, want, kN, a, p.Off);
#endif
            if (now - told > 5) { told = now; Say.Log("hover: " + doing + ", " + high.ToString("F0") + " m up, rises " + rise.ToString("F1") + " (" + climb.ToString("F1") + "), " + side.ToString("F1") + " m/s (" + want.ToString("F1") + "), " + far.ToString("F0") + " m to go, off " + p.Off.ToString("F1") + ", lean " + lean.ToString("F0") + ", " + (rotors != null ? rotors.Told() : "throttle " + p.Gives.ToString("F2"))); }
        }

        void Begin(Pilot p, Vessel v)
        {
            begun = true; since = now; lat0 = v.latitude; lon0 = v.longitude; lean = 8; p.Hangs = true; p.About = -1; turned = (float)p.MostTurn; p.MostTurn = 0.6; p.Stager.On = false; foot = Touchdown.Lowest(v); footAt = now;
            rotors = v.mainBody.atmosphere ? Rotors.Of(v) : null; if (rotors != null) { axis = rotors.Axis; if (rotors.OnEdge()) { GiveUp("Its rotor blades are turned on edge, so they can't lift it"); return; } rotors.Take(v); } else if (Engines(v, out double kN).sqrMagnitude < 0.5f) { GiveUp("It doesn't have anything to lift it"); return; }
            if (v.LandedOrSplashed) Held(v, true);
            if (!v.LandedOrSplashed) { doing = Doing.Go; lifted = true; axis = rotors != null ? rotors.Axis : Engines(v, out _); }
            Say.Log("hover: " + Say.Far(at.Apart(v.latitude, v.longitude, lat, lon)) + " to go, " + (rotors != null ? rotors.Count + " rotors" : "on engines") + ", they push along " + axis.ToString("F2"));
            p.About = Math.Abs(axis.x) > 0.7f ? 0 : Math.Abs(axis.y) > 0.7f ? 1 : 2;
        }

        /// <summary>On the ground, its rotors turning with their blades flat: the craft as it lies, and only kept from turning round.</summary>
        void Lies(Pilot p, Vessel v, Vector3d up)
        {
            if (rotors != null) { rotors.Run(v, double.NaN, false, p.Stick); p.More = rotors.Can; p.Holds = Vector3.zero; p.Twist = axis * (float)rotors.Twist; }
            heading = double.NaN; Hold(p, v, up, (Vector3d)v.ReferenceTransform.TransformDirection(axis), up);
        }

        static void Held(Vessel v, bool on) { if (v.ActionGroups[KSPActionGroup.Brakes] != on) v.ActionGroups.SetGroup(KSPActionGroup.Brakes, on); }

        /// <summary>Its push laid along this, and its nose as near to that way as it then can.</summary>
        void Hold(Pilot p, Vessel v, Vector3d up, Vector3d push, Vector3d look)
        {
            // (its nose led round by no more than it can follow: the lean is worked out for the way it looks now)
            Vector3d nose = Vector3d.Exclude(up, v.ReferenceTransform.up); float c = Mathf.Clamp(axis.y, -1f, 1f); if (double.IsNaN(heading)) { look = Math.Abs(c) < 0.9f ? (Vector3d)v.ReferenceTransform.up : -(Vector3d)v.ReferenceTransform.forward; }
            else if (look == up) look = Where.Of(v, 0, heading); if (Math.Abs(c) < 0.9f && nose.sqrMagnitude > 0.05) look = Vector3.RotateTowards((Vector3)nose.normalized, (Vector3)Vector3d.Exclude(up, look).normalized, 0.2f, 0f); Vector3d along = Vector3d.Exclude(push, look); if (along.sqrMagnitude < 1e-6) along = Vector3d.Exclude(push, v.ReferenceTransform.up); along = along.normalized;
            p.Point(push * c + along * Math.Sqrt(Math.Max(0, 1 - c * c))); if (Math.Abs(c) < 0.95f) { p.RollFrom = v.ReferenceTransform.TransformDirection(axis); p.RollTo = push; } else p.RollFrom = p.RollTo = null;
        }

        /// <summary>How far its lowest point is over whatever is under it: ground, water or a building.</summary>
        double Above(Vessel v, Vector3d up)
        {
            double h = Math.Min(v.altitude, v.radarAltitude); if (!v.mainBody.ocean) h = v.radarAltitude;
            if (Physics.Raycast(v.CoM, -(Vector3)up, out RaycastHit hit, 1500f, 1 << 15, QueryTriggerInteraction.Ignore)) h = v.mainBody.ocean ? Math.Min(hit.distance, v.altitude) : hit.distance; return h - foot;
        }

        void Look(Vessel v, Vector3d up, double la, double lo)
        {
            CelestialBody b = v.mainBody; Vector3d spot = (b.GetWorldSurfacePosition(la, lo, v.altitude) - b.position).normalized, l = Vector3d.Exclude(up, spot); far = Math.Acos(Cut(Vector3d.Dot(up, spot), -1, 1)) * (b.Radius + v.altitude); if (far < 40) far = l.magnitude * (b.Radius + v.altitude); toward = l.sqrMagnitude > 1e-18 ? l.normalized : Vector3d.zero;
        }

        /// <summary>The highest ground on the next stretch; and higher still as long as something stands in the way.</summary>
        void Ahead(Vessel v, Vector3d up)
        {
            if (now - topAt < 0.7) return; double gone = Math.Min(3, now - topAt); topAt = now; double to = Strip.Toward(at.Radius, v.latitude, v.longitude, lat, lon, out double all), reach = Math.Min(all, 400 + 14 * v.srfSpeed); top = Math.Max(0, v.altitude - v.radarAltitude);
            for (double d = 0; d <= reach + 1; d += Math.Max(25, reach / 24)) { Strip.Go(at.Radius, v.latitude, v.longitude, to, Math.Min(d, all), out double la, out double lo); top = Math.Max(top, SkyNow.GroundAt(at, la, lo)); }
            bool blocked = false; if (far > 15) for (int i = -1; i <= 1 && !blocked; i++) blocked = Physics.Raycast(v.CoM + (Vector3)up * (float)(i * 6 - 3), (Vector3)toward, out _, (float)Math.Min(far, 60 + 6 * v.srfSpeed), 1 << 15, QueryTriggerInteraction.Ignore);
            raise = blocked ? Math.Min(400, raise + 9 * gone + (raise <= 0 ? 15 : 0)) : raise > 0 && far > 15 ? Math.Max(0, raise - 0.5 * gone) : 0;
        }

        // ---- down on the way for current
        bool stop; double wait, charged, again = -10; int low;
        /// <summary>Standing with its rotors off until the battery is full, then on again.</summary>
        void Fill(Pilot p, Vessel v)
        {
            double full = Store.Charge(v); Says = "Charging, " + (100 * full).ToString("F0") + "%"; p.Throttle(0); p.PointNowhere(); if (v.srfSpeed > 0.3) { wait = now; charged = full; return; }
            if (full > 0.97) { Warp.Stop(); stop = false; doing = Doing.Start; since = now; lifted = false; lat0 = v.latitude; lon0 = v.longitude; lat = endLat; lon = endLon; store.Fresh(); still = double.NaN; lasts = double.PositiveInfinity; pressed = Vector3d.zero; bears = 0; lean = 8; rotors.Take(v); return; }
            if (full > charged + 0.02) { charged = full; wait = now; } if (now - wait > 1.3 * Math.Max(21600, Math.Abs(at.Day))) { GiveUp("Out of power"); return; } if (now - wait > 3 || Warp.On) Warp.To(now + 600);
        }

        /// <summary>How long what it runs on lasts, seconds.</summary>
        void Fuel(Vessel v) { if (store.Look(v, now)) spares = Store.Charge(v) < 0.35; lasts = store.Lasts; low = store.Low; }

#if DEV
        public static string Trying; public static string Blades() => (Pilot.I.Program as Hover)?.rotors?.Blades(FlightGlobals.ActiveVessel) ?? "no rotors";
        string Extra(Vessel v, Vector3d up)
        {
            Pilot p = Pilot.I; Vector3d x = (Vector3d)v.ReferenceTransform.TransformDirection(axis); Vector3 s = p.Stick, w = Where.Turns(v), d = p.Drifts, m = v.MOI, g = p.Torque + p.More; string o = "";
            foreach (double f in new[] { Math.Asin(Cut(Vector3d.Dot(x, v.north), -1, 1)) * Deg, Math.Asin(Cut(Vector3d.Dot(x, v.east), -1, 1)) * Deg, s.x, s.y, s.z, w.x, w.y, w.z, d.x, d.y, d.z, g.x / m.x, g.y / m.y, g.z / m.z }) o += "," + f.ToString("F3", System.Globalization.CultureInfo.InvariantCulture); return o;
        }
        System.IO.StreamWriter sheet; double wrote;
        void Trace(Vessel v, Vector3d up, double high, double rise, double climb, double side, double want, double kN, Vector3d a, double miss)
        {
            if (now - wrote < 0.2) return; wrote = now;
            if (sheet == null) { System.IO.Directory.CreateDirectory(KSPUtil.ApplicationRootPath + "Logs/autopilot"); sheet = new System.IO.StreamWriter(new System.IO.FileStream(KSPUtil.ApplicationRootPath + "Logs/autopilot/hover.csv", System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete)) { AutoFlush = true }; sheet.WriteLine("t,doing,high,rise,climb,side,want,far,north,east,asksN,asksE,pressN,pressE,off,lean,nose,looks,kN,gets,bite,turn,charge,leansN,leansE,sx,sy,sz,wx,wy,wz,dx,dy,dz,gx,gy,gz"); Trying = null; }
            Vector3d n = v.north, e = v.east, flat = v.srf_velocity; Transform t = v.ReferenceTransform;
            sheet.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1},{1},{2:F1},{3:F2},{4:F2},{5:F2},{6:F2},{7:F1},{8:F2},{9:F2},{10:F2},{11:F2},{12:F2},{13:F2},{14:F1},{15:F1},{16:F1},{17:F1},{18:F0},{19:F0},{20:F2},{21:F2},{22:F3}", now, doing, high, rise, climb, side, want, far, Vector3d.Dot(flat, n), Vector3d.Dot(flat, e), Vector3d.Dot(a, n), Vector3d.Dot(a, e), Vector3d.Dot(pressed, n), Vector3d.Dot(pressed, e), miss, lean, Helm.HeadingOf(v, Math.Abs(axis.y) < 0.9 ? t.up : -t.forward), heading, kN, rotors != null ? rotors.Now : 0, rotors != null ? rotors.Bite : 0, rotors != null ? rotors.Turning : 0, Store.Charge(v)) + Extra(v, up));
        }
#endif

        public override void Ended(Pilot p, Vessel v) { p.MostTurn = turned > 0 ? turned : 0.30; p.RollFrom = p.RollTo = null; rotors?.Leave(off || v != null && v.LandedOrSplashed); }
    }
}
