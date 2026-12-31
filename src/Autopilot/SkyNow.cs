using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// The game's worlds and craft told as the planner's numbers, and the planner's directions turned back into the game's. Everything
    /// of the planner's is told in one set of axes, still among the stars (Sky.cs); the game's own turn with the ground when a craft
    /// is low, and have Y and Z the other way about.
    /// </summary>
    public static class SkyNow
    {
        static Sky sky;
        static int made;

        /// <summary>All the worlds of this game, taken over once (again when a pack has changed them, or a save with others is loaded).</summary>
        public static Sky All
        {
            get
            {
                List<CelestialBody> bodies = FlightGlobals.Bodies;
                if (bodies == null || bodies.Count == 0) return sky ?? new Sky();
                int now = bodies.Count * 7919;
                foreach (CelestialBody b in bodies) now = now * 31 + b.GetInstanceID() + (b.orbit != null ? b.orbit.semiMajorAxis.GetHashCode() : 0);
                if (sky == null || now != made) { sky = Make(bodies); made = now; }
                return sky;
            }
        }

        static Sky Make(List<CelestialBody> bodies)
        {
            var s = new Sky();
            CelestialBody middle = Planetarium.fetch != null ? Planetarium.fetch.Sun : bodies[0];
            // (each after the one it goes round, so that its path can be told at once; the numbers of the game's own list are kept)
            var todo = new List<CelestialBody>(bodies);
            var done = new Dictionary<CelestialBody, World>();
            todo.Remove(middle); todo.Insert(0, middle);
            for (int round = 0; round < 12 && todo.Count > 0; round++)
                for (int n = 0; n < todo.Count; n++)
                {
                    CelestialBody b = todo[n];
                    bool root = b == middle || b.referenceBody == null || b.referenceBody == b || b.orbit == null;
                    World over = null;
                    if (!root && !done.TryGetValue(b.referenceBody, out over)) continue;
                    World w = One(b, bodies.IndexOf(b));
                    if (!root) { w.Over = over; w.Path = PathOf(b.orbit); over.Moons.Add(w); }
                    s.All.Add(w); done[b] = w; todo.RemoveAt(n--);
                }
            foreach (World w in s.All) w.Moons.Sort((a, b) => a.Path.PeR.CompareTo(b.Path.PeR));
            return s;
        }

        static World One(CelestialBody b, int index)
        {
            var w = new World
            {
                Name = b.bodyName, Shown = Called(b), Index = index, Mu = b.gravParameter, Radius = b.Radius, Reach = b.sphereOfInfluence > 0 ? b.sphereOfInfluence : double.PositiveInfinity,
                Air = b.atmosphere ? b.atmosphereDepth : 0, Ground = b.hasSolidSurface, Sea = b.ocean,
                Day = b.rotates && b.rotationPeriod != 0 && !double.IsInfinity(b.rotationPeriod) ? b.rotationPeriod : 0, Turned = b.initialRotation * Math.PI / 180
            };
            try { if (b.pqsController != null) w.Hills = Math.Max(0, b.pqsController.radiusMax - b.pqsController.radius); } catch (Exception) { }
            if (w.Hills <= 0 && b.hasSolidSurface) w.Hills = Math.Min(0.05 * b.Radius, 8000);
            if (b.atmosphere)
            {
                try
                {
                    w.Pressure = b.GetPressure(0) * PhysicsGlobals.KpaToAtmospheres;
                    double p0 = b.GetPressure(0), h = 0;
                    while (h < b.atmosphereDepth && b.GetPressure(h) > p0 / Math.E) h += 200;
                    if (h > 0) w.Scale = h;
                }
                catch (Exception) { }
            }
            return w;
        }

        /// <summary>A world's name as the game shows it, without the marks its languages use.</summary>
        public static string Called(CelestialBody b)
        {
            if (b == null) return "";
            string s = b.displayName ?? b.bodyName;
            try { s = KSP.Localization.Localizer.Format("<<1>>", s); } catch (Exception) { }
            int cut = s.IndexOf('^');
            return cut > 0 ? s.Substring(0, cut) : s;
        }

        public static World Of(CelestialBody b) { if (b == null) return null; int n = FlightGlobals.Bodies.IndexOf(b); return All.All.Find(w => w.Index == n); }
        public static CelestialBody Body(World w) => w == null || w.Index < 0 || w.Index >= FlightGlobals.Bodies.Count ? null : FlightGlobals.Bodies[w.Index];

        // ---------------------------------------------------------------- directions

        /// <summary>A direction or distance of the game's, told in the planner's still axes.</summary>
        public static V3 Still(Vector3d world) { Vector3d v = Planetarium.Zup.LocalToWorld(world.xzy); return new V3(v.x, v.y, v.z); }
        /// <summary>And back.</summary>
        public static Vector3d Real(V3 v) => Planetarium.Zup.WorldToLocal(new Vector3d(v.X, v.Y, v.Z)).xzy;

        // ---------------------------------------------------------------- paths

        public static Conic PathOf(Orbit o)
        {
            // (from its place and speed at a time near now: an orbit's six numbers lose figures where it is round or flat)
            double t = Planetarium.GetUniversalTime();
            if (double.IsNaN(t) || o.eccentricity >= 1) t = o.epoch;
            return PathOf(o, t);
        }

        public static Conic PathOf(Orbit o, double t)
        {
            Vector3d r = Planetarium.Zup.LocalToWorld(o.getRelativePositionAtUT(t)), v = Planetarium.Zup.LocalToWorld(o.getOrbitalVelocityAtUT(t));
            return new Conic(o.referenceBody.gravParameter, new V3(r.x, r.y, r.z), new V3(v.x, v.y, v.z), t);
        }

        /// <summary>The path a craft is on now: from how it moves itself while it is flown, from its orbit while it is on rails.</summary>
        public static Conic PathOf(Vessel v)
        {
            double t = Planetarium.GetUniversalTime();
            if (v.loaded && !v.packed && v.orbit != null && !v.LandedOrSplashed)
                return new Conic(v.mainBody.gravParameter, Still(v.CoMD - v.mainBody.position), Still(v.obt_velocity), t);
            return PathOf(v.orbit, t);
        }

        /// <summary>The ground's height over the sea at a spot, metres (0 over a sea).</summary>
        public static double GroundAt(World w, double lat, double lon)
        {
            CelestialBody b = Body(w);
            if (b == null || !b.hasSolidSurface) return 0;
            try { double h = b.TerrainAltitude(lat, lon, true); return b.ocean ? Math.Max(0, h) : h; } catch (Exception) { return 0; }
        }

        /// <summary>The same with the sea's bottom under the water: below nothing by how deep it is.</summary>
        public static double BottomAt(World w, double lat, double lon)
        {
            CelestialBody b = Body(w); if (b == null || !b.hasSolidSurface) return 0; try { return b.TerrainAltitude(lat, lon, true); } catch (Exception) { return 0; }
        }

        /// <summary>The steepest the ground falls within some metres round a spot, degrees.</summary>
        public static double SlopeAt(World w, double lat, double lon, double reach = 60)
        {
            CelestialBody b = Body(w);
            if (b == null || !b.hasSolidSurface) return 0;
            double d = reach / b.Radius * 180 / Math.PI, c = Math.Max(0.05, Math.Cos(lat * Math.PI / 180));
            double n = GroundAt(w, lat + d, lon), s = GroundAt(w, lat - d, lon), e = GroundAt(w, lat, lon + d / c), o = GroundAt(w, lat, lon - d / c);
            return Math.Atan(Math.Sqrt((n - s) * (n - s) + (e - o) * (e - o)) / (2 * reach)) * 180 / Math.PI;
        }

        /// <summary>
        /// The flattest dry ground near a spot: looked for in rings round it, further out only where nothing nearer will do. A lander
        /// that comes down on a slope falls over however softly it lands.
        /// </summary>
        public static void Flat(World w, ref double lat, ref double lon, double within)
        {
            double best = SlopeAt(w, lat, lon) + (w.Sea && GroundAt(w, lat, lon) <= 0 ? 90 : 0), la = lat, lo = lon, c = Math.Max(0.05, Math.Cos(lat * Math.PI / 180));
            for (int ring = 1; ring <= 12 && best > 3; ring++)
            {
                double far = within * ring / 12.0, d = far / w.Radius * 180 / Math.PI;
                for (int k = 0; k < 8 + ring; k++)
                {
                    double a = 2 * Math.PI * k / (8 + ring), y = lat + d * Math.Cos(a), x = lon + d * Math.Sin(a) / c;
                    if (Math.Abs(y) > 89) continue;
                    double s = SlopeAt(w, y, x) + (w.Sea && GroundAt(w, y, x) <= 0 ? 90 : 0);
                    if (s < best - 0.5) { best = s; la = y; lo = x; }
                }
            }
            lat = la; lon = World.Wrap(lo);
        }
    }
}
