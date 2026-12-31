using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// Over the water to a place, for a craft that floats and has engines that push it along: round the land (Trail.cs), the nose held along
    /// the way, the throttle by the speed. A place on land is taken to the nearest water on this side of it.
    /// </summary>
    public sealed class Sail : Program
    {
        public override string Name => "Sailing";
        readonly World at; double lat, lon; readonly string place;
        /// <summary>It lies where it was to go.</summary>
        public bool There { get; private set; }
        Trail trail; List<double[]> way; int on, fired; bool begun, calm; double now, since, lit, hold, gas, was, gains, flown, lifts = double.NaN, moved, least = double.MaxValue, leastAt; const double Deg = 180 / Math.PI;
        /// <summary>The most it is driven at, metres a second: the game's water breaks what hits it faster.</summary>
        const double Most = 22;

        public Sail(World at, double lat, double lon, string place) { this.at = at; this.lat = lat; this.lon = lon; this.place = place; }
        static double Cut(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;
        double Bottom(double la, double lo) => SkyNow.BottomAt(at, la, lo);

        /// <summary>Which way its engines would push it, in the world: along the water, or (nothing) not so.</summary>
        public static Vector3d Ahead(Vessel v)
        {
            Vector3d push = Vector3d.zero, up = Where.Up(v);
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleEngines e && e.isEnabled && e.thrustTransforms != null && e.maxThrust > 0 && !e.throttleLocked) foreach (Transform t in e.thrustTransforms) if (t != null) push -= (Vector3d)t.forward * (e.maxThrust / e.thrustTransforms.Count);
            if (push.sqrMagnitude < 1e-6 || Math.Abs(Vector3d.Dot(push.normalized, up)) > 0.5) return Vector3d.zero; return Vector3d.Exclude(up, push).normalized;
        }

        public override void Fly(Pilot p, Vessel v)
        {
            now = Planetarium.GetUniversalTime(); Vector3d up = Where.Up(v), ahead = Ahead(v); if (!begun) { begun = true; since = moved = now; p.Stager.On = false; Shore(v); Say.Log("sail: " + Say.Far(at.Apart(v.latitude, v.longitude, lat, lon)) + " to go"); }
            if (!v.IsControllable) { Fail("No control of the craft"); return; } if (ahead.sqrMagnitude < 0.5) { GiveUp("No engine that pushes it along the water"); return; }
            Ship.Engines(v, out double most, out _, out _, out int burning, out _);
            if (burning == 0)
            {
                p.Throttle(0); Says = "Lighting the engines"; if (now - lit < 2.5) return; lit = now;
                if (fired == 0 && Stager.Relight(v) > 0) { } else if (fired < 4 && KSP.UI.Screens.StageManager.CanSeparate && v.currentStage > 0 && Burn.EngineLeft(v)) p.Stager.Fire("to sail"); else if (fired > 1) { Fail("No engine lit"); return; } fired++; return;
            }
            if (trail == null) trail = new Trail(at.Radius, v.latitude, v.longitude, lat, lon, 9, true, true, Bottom, 60);
            if (way == null) { p.Throttle(0); Says = "Looking for a way"; moved = now; if (!trail.Step(7)) return; if (trail.Way == null) { GiveUp("Found no way over water"); return; } way = trail.Way; Say.Log("sail: a way of " + Say.Far(trail.Long) + ", " + (way.Count - 1) + " pieces"); }
            // ---- along the way, the nose toward a point well ahead on it
            double x, y; Strip s; while (true) { s = new Strip(at.Radius, way[on][0], way[on][1], 0, way[on + 1][0], way[on + 1][1], 0); s.Place(v.latitude, v.longitude, out x, out y); if (x > s.Long - 40 && on + 2 < way.Count) { on++; continue; } break; }
            double fast = Vector3d.Dot(v.srf_velocity, ahead), look = Cut(6 * Math.Abs(fast), 40, 160); s.Spot(Math.Min(s.Long + 30, Math.Max(0, x) + look), 0, out double la, out double lo); double to = Strip.Toward(at.Radius, v.latitude, v.longitude, la, lo, out _), off = World.Wrap(to - Helm.HeadingOf(v, ahead));
            double left = s.Long - x; for (int i = on + 2; i < way.Count; i++) left += at.Apart(way[i - 1][0], way[i - 1][1], way[i][0], way[i][1]); double far = at.Apart(v.latitude, v.longitude, lat, lon);
            Vector3d nose = v.ReferenceTransform.up; double turn = Cut(off, -35, 35); Vector3d want = Quaternion.AngleAxis((float)turn, (Vector3)up) * (Vector3)Vector3d.Exclude(up, ahead).normalized;
            if (Vector3d.Dot(nose, ahead) > 0.7) { p.Point(Where.Between(want, up, 0.02)); p.Bank = 0; } else p.Point(Quaternion.FromToRotation((Vector3)ahead, (Vector3)want) * (Vector3)nose);
            // ---- how fast
            // (one with wings no faster than it stays on the water at; and one that came off it all the same flies on)
            if (double.IsNaN(lifts)) { Kind k = Kind.Of(v); lifts = k?.Wings != null ? k.Low : double.PositiveInfinity; }
            double go = Math.Min(Math.Min(Most, 0.55 * lifts), Math.Max(1.5, 0.06 * left)); if (Math.Abs(off) > 25) go = Math.Min(go, 6); double pull = Math.Max(0.1, most / Math.Max(1e-6, v.totalMass)), dt = Math.Max(0.005, TimeWarp.fixedDeltaTime);
            if (!v.LandedOrSplashed && v.altitude > 12 && lifts < 135) { flown += dt; if (flown > 1.5) { Fail("Came off the water"); return; } } else flown = 0;
            // (the water lets go of it all at once: what held it there is not what it needs then)
            gains += ((fast - was) / dt - gains) * Math.Min(1, dt / 0.8); was = fast; hold = Cut(hold + (go < fast ? 0.35 : gains > 0.6 ? 0 : 0.06) * dt * (go - fast), 0, 1); gas += Cut(Cut(hold + 0.5 * (go - fast) / pull, 0, 1) - gas, -0.8 * dt, 0.5 * dt); p.Throttle(gas); Says = Say.Far(left) + " to go";
            if (far < least - 1) { least = far; leastAt = now; }
            if (far < 25 || left < 60 && now - leastAt > 6) { p.Throttle(0); There = true; Finish(Say.Far(far) + " from the spot"); return; }
            if (Math.Abs(fast) > 0.5) moved = now; else if (now - moved > 25) { GiveUp("Can't get moving"); return; } if (!v.Splashed && v.Landed && now - since > 20 && Math.Abs(fast) < 0.3) { GiveUp("Has run aground"); return; }
            bool easy = Math.Abs(off) < 5 && Math.Abs(go - fast) < 2 && left > 1500 && now - since > 20; if (easy != calm) { calm = easy; Warp.Quick(easy ? 2 : 0); }
        }

        /// <summary>A place on land: the first deep water from there toward the craft.</summary>
        void Shore(Vessel v)
        {
            if (Bottom(lat, lon) < -4) return; double to = Strip.Toward(at.Radius, lat, lon, v.latitude, v.longitude, out double far); int deep = 0;
            for (double d = 50; d < far; d += Math.Max(50, far / 2000)) { Strip.Go(at.Radius, lat, lon, to, d, out double la, out double lo); deep = Bottom(la, lo) < -4 ? deep + 1 : 0; if (deep >= 2) { lat = la; lon = lo; return; } }
        }

        public override void Ended(Pilot p, Vessel v) { Warp.Quick(0); p.Bank = null; }
    }
}
