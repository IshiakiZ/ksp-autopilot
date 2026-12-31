using System;
using System.Collections.Generic;
using KSP.UI.Screens;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>The game's time warp, asked for in one place: what the player does with it by hand is left alone until the next part of the trip.</summary>
    public static class Warp
    {
        static double goal = double.NaN;
        static float asked = -100f, dropped = -1f, touched = -100f, wanted = -100f;
        static bool instead;
        /// <summary>The player has taken the warp in hand (or an alarm of theirs stopped it): no more of it until the next part of the trip, or until they say so.</summary>
        public static bool Hands { get; private set; }
        /// <summary>When the next thing has to be done, by whoever is warping toward it.</summary>
        static double due = double.NaN;
        public static bool Allowed = true, Fast = true;

        public static bool On => TimeWarp.fetch != null && TimeWarp.CurrentRateIndex != 0;
        static bool Rails => TimeWarp.WarpMode == TimeWarp.Modes.HIGH;

        /// <summary>Each drawn frame: whether the player has just used the warp keys or clicked.</summary>
        public static void Watch()
        {
            if (GameSettings.TIME_WARP_STOP.GetKeyDown() || GameSettings.TIME_WARP_DECREASE.GetKeyDown() || GameSettings.TIME_WARP_INCREASE.GetKeyDown() || Input.GetMouseButtonDown(0) && OnButtons()) touched = Time.realtimeSinceStartup;
            if (instead)
            {
                if (GameSettings.TIME_WARP_STOP.GetKeyDown() || GameSettings.TIME_WARP_DECREASE.GetKeyDown()) { Hands = true; instead = false; Say.Log("warp left to the player"); }
                else if (Time.realtimeSinceStartup - wanted > 0.6f) { instead = false; Quick(0); }
            }
            if (double.IsNaN(goal)) return;
            if (On) { dropped = -1f; return; }
            if (dropped < 0f && Time.realtimeSinceStartup - asked > 1.5f)
            {
                dropped = Time.realtimeSinceStartup;
                if (dropped - touched < 1.5f && goal - Planetarium.GetUniversalTime() > 20) { Hands = true; goal = double.NaN; Say.Log("warp left to the player"); }
            }
        }

        public static void NewPart() { Hands = false; goal = due = double.NaN; dropped = -1f; }
        public static void GoOn() { Hands = false; }
        /// <summary>(The game's own warp buttons, in the corner at the top left.)</summary>
        static bool OnButtons() { float k = Mathf.Clamp(GameSettings.UI_SCALE, 0.5f, 2.5f); return Input.mousePosition.x < 330f * k && Input.mousePosition.y > Screen.height - 80f * k; }
        /// <summary>One of the player's alarms has gone off: it is theirs to say when time runs on.</summary>
        public static void Alarm() { Hands = true; goal = double.NaN; Quick(0); Say.Log("an alarm: warp left to the player"); }

        /// <summary>While the player warps by hand: slower as the next thing to do comes near, and out of it in time.</summary>
        public static void Before()
        {
            if (double.IsNaN(due) || !On || !Rails || TimeWarp.fetch.warpRates == null || InputLockManager.GetControlLock("TimeWarpTo") != ControlTypes.None) return;
            double left = Math.Max(0, due - Planetarium.GetUniversalTime()); int now = Math.Min(TimeWarp.CurrentRateIndex, TimeWarp.fetch.warpRates.Length - 1), i = now;
            while (i > 0 && TimeWarp.fetch.warpRates[i] * 1.5 > left) i--;
            if (i < now) TimeWarp.SetRate(i, true, false);
        }

        /// <summary>On to a time, asked for again where the game itself has dropped out of it (at the edge of a world's pull, say).</summary>
        public static void To(double ut)
        {
            due = ut;
            if (TimeWarp.fetch == null || Hands || !Allowed) return;
            double now = Planetarium.GetUniversalTime(); Vessel v = FlightGlobals.ActiveVessel;
            // (too low over the ground for the game's own warp, which would only say no again and again: the physics run faster instead)
            if (v != null && !Rides(v))
            {
                if (ut - now > 12) { instead = true; wanted = Time.realtimeSinceStartup; Quick(3); } else if (instead) { instead = false; Quick(0); }
                return;
            }
            if (instead) { instead = false; Quick(0); return; }
            // (it has to end sooner than it was told)
            if (On && !double.IsNaN(goal) && goal - ut > 3 && Time.realtimeSinceStartup - asked > 1f) { double was = goal; Stop(); goal = was; return; }
            if (ut - now < 5 || On) return;
            if (Time.realtimeSinceStartup - asked < 2.5f) return;
            goal = ut; asked = Time.realtimeSinceStartup; dropped = -1f;
            // (straight out of the other kind of warp the game would go on in that one, at three times and no more)
            if (v != null && v.staticPressurekPa <= 0 && !Rails) TimeWarp.fetch.Mode = TimeWarp.Modes.HIGH;
            TimeWarp.fetch.WarpTo(ut);
        }

        /// <summary>Whether the game would warp from here at all: out of the air, on an orbit clear of the ground or high enough over it.</summary>
        static bool Rides(Vessel v)
        {
            if (v.LandedOrSplashed || v.orbit == null) return true;
            CelestialBody b = v.mainBody; double clear = b.atmosphere ? b.atmosphereDepth : 0;
            if (v.altitude < clear) return true;    // (in the air the pilot asks for no such warp, or waits for the edge of it)
            if (b.hasSolidSurface && b.pqsController != null) clear = Math.Max(clear, Math.Max(b.pqsController.radiusMax - b.pqsController.radius, b.pqsController.meshVertMax));
            if (GameSettings.ORBIT_WARP_MAXRATE_MODE == TimeWarp.MaxRailsRateMode.PeAltitude && v.orbit.PeA > clear + GameSettings.ORBIT_WARP_PEMODE_SURFACE_MARGIN) return true;
            return TimeWarp.fetch.GetMaxRateForAltitude(v.altitude, b) > 0;
        }

        public static void Stop()
        {
            goal = due = double.NaN; instead = false;
            if (!On) return;
            TimeWarp.fetch.CancelAutoWarp();
            TimeWarp.SetRate(0, true, false);
        }

        /// <summary>How many times as fast that runs it, by the game's own list; once where it is turned off.</summary>
        public static double QuickRate(int step) => Fast && TimeWarp.fetch != null && TimeWarp.fetch.physicsWarpRates != null && TimeWarp.fetch.physicsWarpRates.Length > step ? TimeWarp.fetch.physicsWarpRates[step] : 1;

        /// <summary>The game run two to four times as fast with its physics on (0: as life), for long burns and falls.</summary>
        public static void Quick(int step)
        {
            if (TimeWarp.fetch == null || !Fast && step > 0 || Hands && step > 0) return;
            // (out in space the game's warp is the other kind, until it is told; it goes back to that by itself)
            if (Rails) { if (step <= 0 || On) return; TimeWarp.fetch.Mode = TimeWarp.Modes.LOW; }
            if (TimeWarp.CurrentRateIndex != step) TimeWarp.SetRate(step, true, false);
        }
    }

    /// <summary>Drifts to a time, warping, with nothing to do but keep the lights on.</summary>
    public sealed class Coast : Program
    {
        public readonly string What; public readonly double Until;
        public Coast(string what, double until) { What = what; Until = until; }
        public override string Name => What;
        double settled = double.NaN;

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime(), left = Until - now;
            Says = left > 0 ? Say.Long(left) + " to go" : "";
            p.Throttle(0);
            if (left <= 0.5) { Finish(); return; }
            if (double.IsNaN(settled)) settled = now;
            // (a craft still turning as the warp begins would go on turning after it)
            if (!v.LandedOrSplashed && Where.Turns(v).magnitude > 0.02f && now - settled < 8) { p.Point(v.ReferenceTransform.up); return; }
            if (v.LandedOrSplashed && v.srfSpeed > 0.3 && now - settled < 30) return;
            Warp.To(Until);
        }
        public override void Ended(Pilot p, Vessel v) => Warp.Stop();
    }

    /// <summary>
    /// A burn flown to a speed, not for a time: what is still missing (the speed it should have at this place and moment, less the one
    /// it has) is worked out afresh as it burns, for the middle of the time still to burn, and the nose follows it. So a long burn,
    /// a late one, or one a spent stage breaks in two comes out where it should.
    /// </summary>
    public sealed class Burn : Program
    {
        readonly string what;
        /// <summary>The speed to have at a place (from the world's middle, still axes) and a time.</summary>
        readonly Func<V3, double, V3> need;
        /// <summary>The middle of the burn.</summary>
        public readonly double When;
        public double Fine = 0.08;
        /// <summary>Goes no further than this, metres a second, even if more is missing (a long burn made in several rounds).</summary>
        public double Most = double.PositiveInfinity;
        public override string Name => what;
        /// <summary>The world it was worked out for: under another's pull its figures mean nothing.</summary>
        readonly World about = FlightGlobals.ActiveVessel != null ? SkyNow.Of(FlightGlobals.ActiveVessel.mainBody) : null;

        enum Doing { Wait, Turn, Fire }
        Doing doing = Doing.Wait;
        double total = double.NaN, least = double.MaxValue, dry = double.NaN, began = double.NaN, turning = double.NaN, spent;
        Vector3d way; bool still;
        int relit;

        public Burn(string what, double when, Func<V3, double, V3> need) { this.what = what; When = when; this.need = need; }

        /// <summary>For a burn worked out beforehand: the speed over what it leaves, or the way to a place at a time, or the path after it.</summary>
        public static Burn Of(string what, Push push)
        {
            double mu = push.At.Mu;
            if (push.Left.HasValue) { V3 left = push.Left.Value; double edge = push.Edge; return new Burn(what, push.When, (r, t) => Astro.LeaveWith(mu, r, left, edge)); }
            if (push.Toward.HasValue)
            {
                V3 to = push.Toward.Value, round = push.After.H; double there = push.ThereAt;
                return new Burn(what, push.When, (r, t) => Astro.Lambert(mu, r, to, there - t, Astro.LongWay(r, to, round), out V3 v, out _) ? v : push.After.SpeedAt(t));
            }
            return new Burn(what, push.When, (r, t) => push.After.SpeedAt(t));
        }

        V3 Missing(Vessel v, double at)
        {
            Conic path = SkyNow.PathOf(v);
            path.At(at, out V3 r, out V3 u);
            return need(r, at) - u;
        }

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime();
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            if (about != null && SkyNow.Of(v.mainBody) != about) { p.Throttle(0); Fail("Lost the way"); return; }
            Ship.Engines(v, out double most, out _, out _, out int burning, out _);

            if (doing != Doing.Fire)
            {
                V3 d = Missing(v, Math.Max(now, When));
                if (!d.Good) { Fail("Lost the way"); return; }
                double size = Math.Min(d.Size, Most);
                if (double.IsNaN(total)) total = size;
                if (size < Fine) { Finish("nothing to burn"); return; }
                double time = Ship.BurnTime(v, size, out _);
                if (double.IsNaN(time))
                {
                    // (nothing lit: the engines of stages already fired first, then the next stage)
                    if (double.IsNaN(dry)) dry = now;
                    p.Throttle(0); p.Drive(SkyNow.Real(d));
                    Says = "Lighting an engine";
                    if (now - dry > 1 && relit < 1) { relit++; if (Stager.Relight(v) > 0) { dry = now; return; } }
                    if (now - dry > 2 && StageManager.CanSeparate && v.currentStage > 0 && EngineLeft(v)) { p.Stager.Fire("an engine"); dry = now; return; }
                    if (now - dry > 6) Fail("No engine with fuel left");
                    return;
                }
                dry = double.NaN;
                double start = When - time / 2, turn = p.TurnTime(), wait = start - now;
                p.Throttle(0);
                Says = wait > 0 ? Say.Fast(size) + " in " + Say.Long(wait) : Say.Fast(size);
                if (doing == Doing.Wait)
                {
                    // (a long wait is warped through first; the nose is laid along the burn in the last minute or two)
                    double lead = Math.Max(30, turn + 15);
                    if (wait > lead + 40 && Where.Turns(v).magnitude < 0.05f) { Warp.To(start - lead); if (Warp.On) return; if (!Warp.Hands && Warp.Allowed) return; }
                    if (wait > lead + 40) { p.Point(v.ReferenceTransform.up); return; }
                    Warp.Stop(); doing = Doing.Turn; turning = now; Ship.Nose(v);
                }
                p.Drive(SkyNow.Real(d));
                if (wait > 0)
                {
                    // (once it points there, the rest of the wait; the nose keeps its way among the stars while the game runs fast)
                    if (p.Off < 1.5 && Where.Turns(v).magnitude < 0.02f && wait > 25) Warp.To(start - 8);
                    else if (wait < 6) Warp.Stop();
                    return;
                }
                Warp.Stop();
                if (p.Off > 12 && now - turning < 2 * turn + 20) return;
                // (far more than it was to be: the path is not the one it was worked out on)
                if (size > 1.3 * total + 30) { Fail("Lost the way"); return; }
                doing = Doing.Fire; began = now; p.Stager.On = true; way = SkyNow.Real(d).normalized;
                return;
            }

            // ---- burning
            double acc = most / Math.Max(1e-6, v.totalMass);
            V3 gap = Missing(v, now);
            double left = gap.Size;
            if (left > 1 && most > 0)
            {
                double time = Ship.BurnTime(v, left, out _);
                if (!double.IsNaN(time) && time > 2) { V3 mid = Missing(v, now + time / 2); if (mid.Good) { gap = mid; left = mid.Size; } }
            }
            if (!gap.Good) { p.Throttle(0); Fail("Lost the way"); return; }
            double stop = Math.Max(Fine, 0);
            if (!double.IsInfinity(Most)) left = Math.Max(0, Most - spent);
            spent += acc * p.Throttled * (p.Off < 60 ? 1 : 0) * TimeWarp.fixedDeltaTime;
            Vector3d to = SkyNow.Real(gap);
            // (at the very end what is missing swings about: the nose stays as it is)
            if (!still && left < Math.Max(1.0, Math.Min(total * 0.01, 8))) { still = true; way = to.normalized; }
            if (!still) way = to.normalized;
            p.Drive(way);
            Says = Say.Fast(left) + " to go";
            least = Math.Min(least, left);
            bool past = double.IsInfinity(Most) ? Vector3d.Dot(to, way) <= 0 || left > least + Math.Max(0.5, total * 0.02) && left < 0.2 * total : left <= 0;
            if (left <= stop || still && past) { p.Throttle(0); Finish(Say.Fast(total) + ", " + left.ToString("F2") + " m/s off"); return; }

            bool can = Ship.Throttled(v, out double floor);
            double low = Where.Clamp(0.2 / Math.Max(0.1, acc), 0.002, 0.02), share = Where.Clamp(left / Math.Max(0.05, acc * 0.9), low, 1.0);
            if (!can && burning > 0) share = 1;
            double close = left > 20 ? 25 : 50;
            p.Throttle(p.Off < close ? share : p.Off < 60 && now - began > 2 ? share * 0.2 : 0);
            // (long burns with little push are run quicker, while there is a good while left of them)
            double last = Ship.BurnTime(v, left, out _);
            Warp.Quick(!double.IsNaN(last) && last > 60 && p.Off < 3 && acc < 12 && v.staticPressurekPa <= 0 ? (last > 240 && acc < 4 ? 3 : last > 120 ? 2 : 1) : 0);
            if (burning == 0)
            {
                if (double.IsNaN(dry)) dry = now;
                if (now - dry > 3 && !EngineLeft(v) || now - dry > 9) { p.Throttle(0); Fail("Out of fuel, " + Say.Fast(left) + " short"); }
            }
            else dry = double.NaN;
        }

        public static bool EngineLeft(Vessel v)
        {
            foreach (Part q in v.parts)
            {
                ModuleEngines e = q.FindModuleImplementing<ModuleEngines>();
                if (e != null && !e.EngineIgnited && e.maxThrust > 0 && !Stager.Dry(e)) return true;
            }
            return false;
        }

        public override void Ended(Pilot p, Vessel v) { Warp.Stop(); }
    }
}
