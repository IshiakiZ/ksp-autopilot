using System;
using KSP.UI.Screens;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// From the ground into a round orbit in a given plane: straight up, over into the turn while staying near the flow of the air,
    /// engines off as the high point comes to the height wanted, then the burn that rounds it. The heading is steered all the way by
    /// what is missing of the speed in that plane, so the orbit lies where it should whatever the ground turned under the launch.
    /// </summary>
    public sealed class Launch : Program
    {
        public override string Name => "Launch";
        readonly World at;
        /// <summary>The orbit's height over the sea, and its swing (one long, still axes) or, without one, its tilt in degrees.</summary>
        readonly double height; V3? plane; readonly double tilt;
        public Launch(World at, double height, V3? plane, double tilt) { this.at = at; this.height = height; this.plane = plane; this.tilt = tilt; }

        enum Doing { Pad, Up, Turn, Rise, Air, Coast, Round }
        Doing doing = Doing.Pad;
        double since, turnFrom, turnTo, turnSpeed = 60, lastHigh, lastAt = -1, climb, dry = double.NaN, rise, roseAt = -100, stages, clear = 35;
        bool begun, open, geared, unfolded, weighed;
        const double Lean = 5, Press = 45, MostLean = 18;
        /// <summary>How far the nose may stand out of the flow in thick air, degrees: more for one that would else sink, as long as it goes where it is told.</summary>
        double lean = Lean, leanAt = double.NaN; int upright;
        /// <summary>Begun in the air (let go of by what carried it up): it stands further out of the flow as long as it does what it is told, or it falls into thick air before it climbs.</summary>
        bool dropped, lit;
        Track hills; V3 start;

        /// <summary>The swing of the orbit that goes up from here with a tilt, northward or southward; the least the place allows where that is more.</summary>
        public static V3 Swing(V3 up, double tilt, bool south = false)
        {
            V3 east = V3.Cross(World.Axis, up);
            if (east.Size < 1e-6) east = new V3(0, 1, 0);
            east = east.Unit;
            V3 north = V3.Cross(up, east);
            double lat = Math.Asin(Where.Clamp(up.Z, -1, 1)), s = Where.Clamp(Math.Cos(tilt * Math.PI / 180) / Math.Max(1e-6, Math.Cos(lat)), -1, 1), c = Math.Sqrt(1 - s * s) * (south ? -1 : 1);
            // (heading a: sin a eastward, cos a northward; its swing is up x way)
            return V3.Cross(up, east * s + north * c).Unit;
        }

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime(), alt = v.altitude;
            Vector3d upW = Where.Up(v);
            V3 r = SkyNow.Still(v.CoMD - v.mainBody.position), u = SkyNow.Still(v.obt_velocity), up = r.Unit;
            if (!begun) Begin(p, v, now, up);
            V3 n = plane.Value;
            bool air = at.Air > 0 && alt < at.Air;
            Orbit o = v.orbit;
            if (lastAt < 0) { lastAt = now; lastHigh = o.ApA; }
            if (now - lastAt > 0.25) { climb = 0.5 * climb + 0.5 * (o.ApA - lastHigh) / (now - lastAt); lastHigh = o.ApA; lastAt = now; }
            if (doing != Doing.Pad && v.LandedOrSplashed && now - Began > 10) { Fail("Came back down"); return; }
            if (doing != Doing.Pad && !v.IsControllable) { Fail("No control of the craft"); return; }

            // which way along the ground: toward the speed that is missing in the plane wanted
            Ship.Engines(v, out double most, out _, out _, out int burning, out _);
            double acc = most / Math.Max(1e-6, v.totalMass), round = Astro.Round(at.Mu, at.Radius + height);
            V3 along = V3.Cross(n, up).Unit, level = u.Off(up);
            // (and back into the plane where it has drifted out of it: less and less of that toward the end, or the speed across is what is left, and tilts the
            // orbit far more than the few kilometres would have)
            double togo = Math.Max(0, (round - level.Size) / Math.Max(3, acc)), back = Where.Clamp(-V3.Dot(r, n) * 1.67 * togo / (togo * togo + 1600), -0.12 * round, 0.12 * round);
            V3 miss = along * round + n * back - level;
            if (V3.Dot(miss, along) < 0.05 * round) miss = along;
            double swing = V3.Angle(miss, along), can = level.Size > 0.35 * round ? 0.35 : 1.2;
            if (swing > can) miss = along * Math.Cos(can) + miss.Off(along).Unit * Math.Sin(can);
            Vector3d toward = Where.Level(v, SkyNow.Real(miss));

            if (dropped && doing != Doing.Turn) p.Hangs = false;
            switch (doing)
            {
                case Doing.Pad:
                    Says = "Lighting the engines";
                    // (before anything is lit or let go: off its clamps it would drop onto its own engines)
                    if (!weighed) { weighed = true; if (burning == 0 && Ship.Of(v).LiftOff(at) < 0.93) { p.Throttle(0); Fail("Too heavy for its engines"); break; } }
                    p.Point(upW); p.Throttle(Hop(v, acc));
                    if (v.srfSpeed > 1.0 && v.verticalSpeed > 0.5) { Go(Doing.Up, now); break; }
                    // (engines lit that can lift it, and nothing that holds it: it is only slow to start, and no stage is thrown away for that)
                    if (burning > 0 && acc > 1.02 * Ship.Pull(v) && now - since < 15 && !Clamped(v)) break;
                    // (nothing holds it, it can't lift itself, and the next stage would only throw away the engines that burn)
                    if (burning > 0 && acc < Ship.Pull(v) && !Clamped(v) && Stager.Throws(v)) { if (now - since > 2.5) { p.Throttle(0); Fail("Too heavy for its engines"); } break; }
                    if (now - since > 1.0 + stages * 3.0)
                    {
                        if (stages == 0 && v.situation != Vessel.Situations.PRELAUNCH && Stager.Relight(v) > 0) { stages = 1; break; }
                        if (stages >= 4 || v.currentStage <= 0 || acc > 0.1 && acc < Ship.Pull(v) && !Burn.EngineLeft(v)) { Fail(acc > 0.1 ? "Too heavy for its engines" : "No engine lit"); break; }
                        if (StageManager.CanSeparate) { p.Stager.Fire("launch"); stages++; }
                    }
                    break;

                case Doing.Up:
                    Says = "Climbing, " + Say.Far(alt) + " up";
                    p.Point(upW); p.Throttle(Held(v, acc, Hop(v, acc)));
                    Legs(v);
                    if (at.Air <= 0) { if (alt - turnFrom > clear) { Go(Doing.Rise, now); if (!geared) { geared = true; Ship.Gear(v, false); } } }
                    else if (v.srfSpeed >= turnSpeed) { turnFrom = alt; Go(Doing.Turn, now); }
                    break;

                case Doing.Turn:
                {
                    Says = "Climbing, " + Say.Far(alt) + " up"; Legs(v);
                    double part = Where.Clamp((alt - turnFrom) / Math.Max(1, turnTo - turnFrom), 0, 1), pitch = 90 * (1 - Math.Pow(part, 0.45));
                    // (a weak upper stage falling behind its own high point is held up)
                    if (alt > (at.Air > 0 ? 0.35 * at.Air : turnTo * 0.5) && o.timeToAp < 40 && o.timeToAp > 0 || v.verticalSpeed < 0 && part > 0.2)
                        pitch = Math.Max(pitch, Where.Clamp(v.verticalSpeed < 0 ? 30 : (40 - o.timeToAp) * 0.9, 0, 32));
                    // (one that can hardly carry itself once its boosters are gone, a big shuttle: the nose up as far as keeps the climb it has. Told to keep
                    // to the flow it lay down at fourteen kilometres and flew on level, through thick air, till its fuel was gone.)
                    // (past its high point already: so many seconds past it)
                    double tops = v.verticalSpeed < 0 ? -Math.Min(40, Math.Max(0, o.period - o.timeToAp)) : o.timeToAp; bool behind = at.Air > 0 && alt > 3000 && tops < 32 && acc > 0;
                    if (behind) pitch = Math.Max(pitch, Math.Min(70, Math.Asin(Where.Clamp((at.Mu / r.Size2 - level.Size2 / r.Size + (32 - tops) * 0.08) / acc, 0, 1)) * 180 / Math.PI));
                    // (let go of in the air: its nose up first, while it is slow and clear of what carried it, and lit then. Lit at once, a booster had it at a
                    // thousand metres a second flat along the ground before the nose came up, and then nothing turned it any more.)
                    if (dropped && !lit)
                    {
                        lit = burning > 0 || now - since > 8; pitch = Math.Max(pitch, 50); double nosed = Math.Asin(Where.Clamp(Vector3d.Dot(v.ReferenceTransform.up, upW), -1, 1)) * 180 / Math.PI;
                        p.Stager.On = lit || now - since > 1.8 && (nosed > pitch - 10 || now - since > 5.5);
                    }
                    if (now - roseAt > 0.5) { roseAt = now; rise = Hill(v, toward); }
                    if (rise > 0) pitch = Math.Min(88, pitch + rise);
                    double cos = Math.Cos(pitch * Math.PI / 180), sin = Math.Sin(pitch * Math.PI / 180); Vector3d want = toward * cos + upW * sin;
                    // (a shuttle: its slant in the plane it climbs in; and allowed for once the air is thin)
                    p.Upright(upW * cos - toward * sin, ref upright);
                    Vector3d nose = p.Nose(want); double thin = air ? Where.Clamp((6 - v.dynamicPressurekPa) / 4, 0, 1) : 1; if (thin > 0) want = Where.Between(want, nose, thin);
                    bool lets = false;
                    if (air && v.srfSpeed > 40 && v.dynamicPressurekPa > 0.5)
                    {
                        // near the flow while the air is thick, or the rocket tumbles; dead into it as boosters are let go
                        Vector3d flow = Where.AirSpeed(v).normalized;
                        double off = Vector3d.Angle(want, flow), step = double.IsNaN(leanAt) ? 0 : Where.Clamp(now - leanAt, 0, 0.2), stick = v.ctrlState == null ? 0 : Math.Max(Math.Abs(v.ctrlState.pitch), Math.Abs(v.ctrlState.yaw)); leanAt = now;
                        if (dropped && !lit) lean = Math.Min(38, lean + step * (stick < 0.9 ? 14 : 0));
                        else lean = Where.Clamp(lean + step * (behind && off > lean && Vector3d.Dot(want - flow, upW) > 0 ? stick < 0.8 && p.Off < 4 ? dropped ? 8 : 1.2 : -2 : -0.6), Lean, dropped ? 38 : MostLean);
                        double limit = Math.Min(60, lean * Where.Clamp(15.0 / v.dynamicPressurekPa, 1, 9));
                        lets = v.dynamicPressurekPa > 3 && (p.Stager.Soon || p.Stager.Since < 1.5 || Ship.RunsDry(v) < 1.5);
                        if (lets) want = flow; else if (off > limit) want = Where.Between(flow, want, limit / off);
                    }
                    // (what the air turns it back with is found out and held against)
                    p.Hangs = dropped && air; p.Point(want);
#if DEV
                    if (dropped) Trace(p, v, now, pitch, tops, acc);
#endif
                    if (air) Open(v, alt);
                    if (o.ApA >= height) { p.Throttle(0); Go(air ? Doing.Air : Doing.Coast, now); break; }
                    double share = Where.Clamp((height - o.ApA) / Math.Max(climb, 1) / 2.5, 0.05, 1);
                    p.Throttle(lets ? share : Held(v, acc, share));
                    Fuel(v, burning, now);
                    break;
                }

                case Doing.Rise:
                {
                    // No air to get out of: level as soon as it is off the ground, climbing only as fast as the hills ahead ask for.
                    // (Going up first and gathering speed at the top costs a sixth more.)
                    Says = "Climbing, " + Say.Far(alt) + " up"; Legs(v);
                    double size = r.Size, weight = at.Mu / (size * size) - level.Size2 / size, rises = V3.Dot(u, up), share = Math.Min(1, round / 12 / Math.Max(0.1, acc)), push = acc * share;
                    if (hills == null) Ahead(r, up, n, now + 25, 0.8 * round);
                    double on = Along(up, n); if (now - roseAt > 0.5) { roseAt = now; rise = hills.Climb(on, alt, rises, level.Size, Math.Max(0.1, 0.95 * push), height); }
                    double lift = Track.Lift(weight, rise, rises, push), flat = Math.Sqrt(Math.Max(0, push * push - lift * lift));
                    p.Point(toward * flat + upW * lift);
                    if (o.ApA >= height)
                    {
                        if (hills.Free(on, alt, rises, level.Size, 1)) { p.Throttle(0); Go(Doing.Coast, now); break; }
                        // (high enough at the far end, and a mountain still in between: pushed straight up until it is clear of that too)
                        p.Point(upW); p.Throttle(p.Off < 25 ? Where.Clamp(Math.Max(1.5, 2 * weight) / Math.Max(0.1, acc), 0.02, 1) : 0); Fuel(v, burning, now); break;
                    }
                    // (while it still turns over toward the way it goes, no more than carries it)
                    if (p.Off > 30 && rises > rise && level.Size < 0.2 * round) share = Math.Min(share, Math.Max(0.01, 1.1 * weight / Math.Max(0.1, acc)));
                    p.Throttle(Math.Min(share, Where.Clamp((height - o.ApA) / Math.Max(climb, 1) / 2.5, 0.05, 1)));
                    Fuel(v, burning, now);
                    break;
                }

                case Doing.Air:
                    Says = "Out of the air in " + Say.Long(Math.Max(0, Leaves(v, at.Air))); p.RollFrom = p.RollTo = null;
                    Open(v, alt);
                    p.Point(alt > 0.6 * at.Air ? v.obt_velocity : Where.AirSpeed(v));
                    if (o.ApA < height - 300)
                    {
                        // (the air has pulled the high point down: a nudge)
                        p.Point(v.obt_velocity); p.Throttle(p.Off < 10 ? Where.Clamp((height - o.ApA) / 4000, 0.05, 0.5) : 0); Fuel(v, burning, now);
                    }
                    else if (o.ApA > height + 100) p.Throttle(0);
                    Warp.Quick(alt > 0.55 * at.Air && p.Throttled <= 0 && o.timeToAp > 25 ? 2 : 0);
                    if (alt >= at.Air) { Warp.Quick(0); p.Throttle(0); Go(Doing.Coast, now); }
                    else if (v.verticalSpeed < 0 && o.ApA < at.Air) Fail("Fell back before reaching space");
                    break;

                case Doing.Coast:
                {
                    if (!unfolded) { unfolded = true; Ship.DropFairings(v); Ship.Unfold(v, true); }
                    double speed = Math.Sqrt(Math.Max(0, at.Mu * (2 / o.ApR - 1 / o.semiMajorAxis))), left = Math.Max(0, Astro.Round(at.Mu, o.ApR) - speed), time = Ship.BurnTime(v, left, out _);
                    p.RollFrom = p.RollTo = null; p.Throttle(0); p.Drive(SkyNow.Real(V3.Cross(n, PlaceAhead(v, o.timeToAp)).Unit));
                    if (double.IsNaN(time))
                    {
                        Says = "Lighting the next stage";
                        if (double.IsNaN(dry)) dry = now;
                        if (now - dry > 1.5 && Stager.Relight(v) == 0 && StageManager.CanSeparate && v.currentStage > 0 && Burn.EngineLeft(v)) { p.Stager.Fire("upper stage"); dry = now; }
                        if (now - dry > 7) Fail("No engine with fuel left");
                        break;
                    }
                    dry = double.NaN;
                    if (at.Air <= 0 && at.Ground && v.verticalSpeed > 0 && now - roseAt > 1)
                    {
                        roseAt = now; if (hills == null) Ahead(r, up, n, now, Math.Max(1, level.Size));
                        if (!hills.Free(Along(up, n), alt, V3.Dot(u, up), level.Size, 0.35)) { Say.Log("a hill in the way: climbs over it"); Warp.Stop(); Go(Doing.Rise, now); break; }
                    }
                    double wait = o.timeToAp - time / 2 - 1; bool past = v.verticalSpeed < 0 && o.timeToAp > o.period / 2;
                    Says = "Rounding the orbit in " + Say.Long(Math.Max(0, wait));
                    if (wait <= 0 || past) { Warp.Stop(); Go(Doing.Round, now); break; }
                    if (wait > 35 && p.Off < 4) Warp.To(now + wait - 12);
                    break;
                }

                case Doing.Round:
                {
                    if (!unfolded) { unfolded = true; Ship.DropFairings(v); }
                    double size = r.Size, fast = Astro.Round(at.Mu, size);
                    V3 want = along * fast + n * Where.Clamp(-V3.Dot(r, n) / 60, -20, 20) - level;
                    double left = want.Size, time = Ship.BurnTime(v, left, out _), pull = at.Mu / (size * size), weight = pull - level.Size2 / size, fall = V3.Dot(u, up);
                    Says = "Rounding the orbit, " + Say.Fast(left) + " to go";
                    // How hard to push upward: so that at the end of the burn it neither climbs nor falls, and is at the height wanted
                    // (the weight still to carry shrinks to nothing meanwhile, as the speed along the ground comes to a round orbit's).
                    double lift = 0;
                    if (!double.IsNaN(time) && time > 6)
                    {
                        double T = Math.Max(10, time), to = height - alt;
                        if (time < 60 && Math.Abs(to) < 3000) to = 0.5 * fall * T;      // (a short burn: at whatever height it is by then)
                        double B = -12 / (T * T * T) * (to - 0.5 * fall * T + weight * T * T / 12), A = 0.5 * weight - fall / T - 0.5 * B * T;
                        lift = Where.Clamp(A, -0.45 * acc, 0.75 * acc);
                    }
                    else lift = Where.Clamp(weight - fall / 5, -0.3 * acc, 0.5 * acc);
                    double flat = Math.Sqrt(Math.Max(0.01, acc * acc - lift * lift));
                    p.Drive(SkyNow.Real(want.Unit * flat + up * lift));
                    p.Throttle(p.Off < 15 || now - since > 3 && p.Off < 40 ? Where.Clamp(left / Math.Max(0.1, acc * 1.1), 0.02, 1) : 0);
                    if (left <= 0.4 || V3.Dot(want, along) <= 0 || o.PeR > at.Clear && o.eccentricity < 0.002) { p.Throttle(0); Finish(Say.Far(o.PeA) + " by " + Say.Far(o.ApA) + ", " + o.inclination.ToString("F2") + " degrees"); break; }
                    if (air && fall < 0 && alt < 0.9 * at.Air) { Fail("Fell back before reaching orbit"); break; }
                    Fuel(v, burning, now);
                    break;
                }
            }
        }

        void Begin(Pilot p, Vessel v, double now, V3 up)
        {
            begun = true; since = now; turnFrom = v.altitude;
            turnTo = at.Air > 0 ? 0.72 * at.Air : Math.Min(0.6 * height, Math.Max(6000, 0.04 * at.Radius));
            if (at.Air <= 0) { turnSpeed = 15; clear = Where.Clamp(8 + 1.6 * Touchdown.Lowest(v), 12, 60); }
            if (!plane.HasValue) plane = Swing(up, tilt);
            p.Stager.On = true; p.MostTurn = 0.25;
            if (!v.LandedOrSplashed && v.situation != Vessel.Situations.PRELAUNCH)
            {
                turnFrom = 0; dropped = at.Air > 0 && v.altitude < 0.6 * at.Air; if (dropped) p.Stager.On = false;
                doing = v.orbit.ApA >= height - 500 && (at.Air <= 0 || v.altitude > at.Air) ? Doing.Coast : at.Air > 0 ? Doing.Turn : Doing.Rise;
            }
        }

#if DEV
        System.IO.StreamWriter sheet; double told;
        void Trace(Pilot p, Vessel v, double now, double pitch, double tops, double acc)
        {
            if (now - told < 0.2) return; told = now; if (sheet == null) { System.IO.Directory.CreateDirectory(KSPUtil.ApplicationRootPath + "Logs/autopilot"); sheet = new System.IO.StreamWriter(new System.IO.FileStream(KSPUtil.ApplicationRootPath + "Logs/autopilot/launch.csv", System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite)) { AutoFlush = true }; sheet.WriteLine("t,alt,speed,up,q,mach,asked,nose,flow,lean,off,pitch,yaw,acc,tops,torque,moi"); }
            double Rise(Vector3d d) => Math.Asin(Where.Clamp(Vector3d.Dot(d.normalized, Where.Up(v)), -1, 1)) * 180 / Math.PI; Vector3 q = Pilot.TorqueOf(v);
            sheet.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1},{1:F0},{2:F0},{3:F0},{4:F1},{5:F2},{6:F1},{7:F1},{8:F1},{9:F1},{10:F1},{11:F2},{12:F2},{13:F1},{14:F0},{15:F2},{16:F2}", now, v.altitude, v.srfSpeed, v.verticalSpeed, v.dynamicPressurekPa, v.mach, pitch, Rise(v.ReferenceTransform.up), Rise(Where.AirSpeed(v)), lean, p.Off, v.ctrlState.pitch, v.ctrlState.yaw, acc, tops, q.x, v.MOI.x));
        }
        public override void Ended(Pilot p, Vessel v) { sheet?.Dispose(); sheet = null; }
#endif

        /// <summary>The ground ahead under the way up, read once from where that begins; and how far along it the craft is by now.</summary>
        void Ahead(V3 r, V3 up, V3 n, double from, double fast) { start = up; hills = new Track(at, (la, lo) => SkyNow.GroundAt(at, la, lo), r, n, 2.4 * at.Radius, x => from + x / fast, Math.Max(20, at.Radius / 2000), 1.015); }
        double Along(V3 up, V3 n) => Math.Atan2(V3.Dot(V3.Cross(start, up), n), V3.Dot(start, up)) * at.Radius;

        void Go(Doing next, double now) { doing = next; since = now; dry = double.NaN; }

        static bool Clamped(Vessel v) { foreach (Part q in v.parts) if (q.FindModuleImplementing<LaunchClamp>() != null) return true; return false; }

        /// <summary>Off the ground with no air to get out of: two and a half times what carries it, no more. (At full throttle a lander jumped off Minmus at forty metres a second, and had it all to undo.)</summary>
        double Hop(Vessel v, double acc) => at.Air > 0 || acc <= 0 ? 1 : Where.Clamp(Math.Max(2.5 * Ship.Pull(v), Ship.Pull(v) + 1) / acc, 0.02, 1);

        /// <summary>The way up from the world's middle that the craft will have come to in some seconds.</summary>
        static V3 PlaceAhead(Vessel v, double seconds) => SkyNow.PathOf(v).PlaceAt(Planetarium.GetUniversalTime() + Math.Max(0, seconds)).Unit;

        /// <summary>Less throttle where the air presses hard, and where a light rocket would run away with itself in thick air.</summary>
        double Held(Vessel v, double acc, double share)
        {
            if (v.dynamicPressurekPa > Press) share = Math.Min(share, Where.Clamp(1 - (v.dynamicPressurekPa - Press) / (0.35 * Press), 0.35, 1));
            if (at.Air > 0 && v.altitude < 0.4 * at.Air) { double g = Ship.Pull(v); if (acc > 2.6 * g) share = Math.Min(share, Math.Max(0.3, 2.6 * g / acc)); }
            return share;
        }

        void Legs(Vessel v) { if (!geared && v.radarAltitude > 40) { geared = true; Ship.Gear(v, false); } }

        /// <summary>The fairings thrown off once the air is too thin to matter.</summary>
        void Open(Vessel v, double alt) { if (!open && alt > 0.6 * at.Air && v.dynamicPressurekPa < 0.4) { open = true; Ship.DropFairings(v); } }

        static double Leaves(Vessel v, double air) { double t = SkyNow.PathOf(v).WhenAt(v.mainBody.Radius + air, true, Planetarium.GetUniversalTime()); return double.IsNaN(t) ? 0 : t - Planetarium.GetUniversalTime(); }

        void Fuel(Vessel v, int burning, double now)
        {
            if (burning > 0) { dry = double.NaN; return; }
            if (double.IsNaN(dry)) { dry = now; return; }
            if (now - dry > 6) Fail("Out of fuel");
        }

        /// <summary>How many degrees more to climb so as to clear the hills ahead in the next minute (none: clear of them).</summary>
        double Hill(Vessel v, Vector3d toward)
        {
            if (!at.Ground || v.altitude > at.Hills + 3000 || at.Air > 0 && v.altitude < 3000 && v.srfSpeed < 150) return 0;
            double fast = Vector3d.Dot(v.srf_velocity, toward); if (fast < 20) return 0;
            V3 r = SkyNow.Still(v.CoMD - v.mainBody.position), d = SkyNow.Still(toward); double now = Planetarium.GetUniversalTime(), need = 0;
            for (int s = 5; s <= 60; s += 5)
            {
                double far = fast * s; at.Under(r + d * far, now, out double lat, out double lon);
                double ground = SkyNow.GroundAt(at, lat, lon), there = v.altitude + v.verticalSpeed * s, gap = ground + 250 - there;
                if (gap > 0) need = Math.Max(need, Math.Atan2(gap, far) * 180 / Math.PI + 8);
            }
            return Math.Min(60, need * 1.5);
        }
    }
}
