using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AutopilotMod
{
    /// <summary>
    /// A star, planet or moon as numbers: how hard it pulls and how far, how large it is, its air, how it turns and the path it
    /// keeps round the one it belongs to. Taken from the game once (SkyNow.cs), so whatever worlds a planet pack brings are here
    /// too, and read by the planner on threads of its own.
    /// </summary>
    public sealed class World
    {
        /// <summary>The game's own name (one of a kind) and the one it shows.</summary>
        public string Name = "", Shown = "";
        /// <summary>Its name in a list ("Mun") and in a sentence ("the Mun").</summary>
        public string Short => Shown.StartsWith("The ", StringComparison.Ordinal) ? Shown.Substring(4) : Shown;
        public string Told => Shown.StartsWith("The ", StringComparison.Ordinal) ? "the " + Shown.Substring(4) : Shown;
        public int Index;
        /// <summary>Pull (m3/s2), radius, reach of its pull, depth of its air (0: none), all in metres.</summary>
        public double Mu, Radius, Reach = double.PositiveInfinity, Air;
        /// <summary>Seconds a turn takes (0: it does not turn; under 0: the other way), and how far it stands turned at time 0, radians.</summary>
        public double Day, Turned;
        /// <summary>Its highest hill, metres; whether there is ground to stand on, and a sea.</summary>
        public double Hills;
        public bool Ground = true, Sea;
        /// <summary>Pressure at the ground in Kerbin's atmospheres, and the height over which the air thins to a third.</summary>
        public double Pressure, Scale = 5600;
        public World Over;
        public readonly List<World> Moons = new List<World>();
        /// <summary>Its path round the world it belongs to (none for the one at the middle).</summary>
        public Conic Path;

        public static readonly V3 Axis = new V3(0, 0, 1);

        /// <summary>A star: the one at the middle, or one of a planet pack's.</summary>
        public bool Star => Over == null || Reach > 5e11;
        /// <summary>A craft (or an asteroid) taken for a world with no pull at all, so that the way to it is looked for like the way to any other.</summary>
        public static World Craft(string name, World over, Conic path) => new World { Name = "@" + name, Shown = name, Mu = 0, Radius = 1, Reach = 0, Ground = false, Over = over, Path = path };
        /// <summary>From when till when such a one keeps to its path: a planet it passes throws it onto another.</summary>
        public double Since = double.NegativeInfinity, Until = double.PositiveInfinity;

        /// <summary>The surface pull, m/s2.</summary>
        public double Gravity => Mu / (Radius * Radius);
        /// <summary>The lowest a craft may pass: over the air or the hills.</summary>
        public double Clear => Radius + (Air > 0 ? Air : Hills + 1000);

        /// <summary>A good low orbit's height over the sea: over the air by an eighth, or well over the hills.</summary>
        public double Low
        {
            get
            {
                double h = Air > 0 ? Air * 1.12 : Math.Max(Hills * 1.25 + 4000, Math.Min(0.06 * Radius, 40000));
                if (h + Radius > 0.6 * Reach) h = Math.Max(Clear - Radius + 500, 0.45 * Reach - Radius);
                double to = h > 20000 ? 5000 : 1000;
                return Math.Ceiling(h / to) * to;
            }
        }

        public void At(double t, out V3 r, out V3 v) { if (Path != null) Path.At(t, out r, out v); else r = v = new V3(); }

        /// <summary>How far down the tree it is: 0 for the one at the middle.</summary>
        public int Depth { get { int n = 0; for (World w = Over; w != null; w = w.Over) n++; return n; } }

        /// <summary>Whether it is (round) another: a moon of its, or a moon's moon, or itself.</summary>
        public bool Under(World other) { for (World w = this; w != null; w = w.Over) if (w == other) return true; return false; }

        /// <summary>The angular speed of its turn, radians a second.</summary>
        public double Spin => Day == 0 ? 0 : 2 * Math.PI / Day;
        /// <summary>How fast the ground (and still air) goes at a place.</summary>
        public V3 GroundSpeed(V3 r) => V3.Cross(Axis, r) * Spin;

        /// <summary>Which way a place on it lies from its middle at a time (one long), latitude and longitude in degrees.</summary>
        public V3 Spot(double lat, double lon, double t)
        {
            const double D = Math.PI / 180;
            double a = lon * D + Turned + TurnBy(t), c = Math.Cos(lat * D);
            return new V3(c * Math.Cos(a), c * Math.Sin(a), Math.Sin(lat * D));
        }

        double TurnBy(double t) { if (Day == 0) return 0; double n = t / Day; return (n - Math.Floor(n)) * 2 * Math.PI; }

        /// <summary>The latitude and longitude under a place at a time, degrees.</summary>
        public void Under(V3 r, double t, out double lat, out double lon)
        {
            const double D = 180 / Math.PI;
            lat = Math.Asin(Math.Max(-1, Math.Min(1, r.Z / r.Size))) * D;
            lon = Wrap((Math.Atan2(r.Y, r.X) - Turned - TurnBy(t)) * D);
        }

        public static double Wrap(double deg) { deg %= 360; return deg > 180 ? deg - 360 : deg <= -180 ? deg + 360 : deg; }

        /// <summary>How high the sun stands over a place at a time, degrees; under the horizon less than nothing.</summary>
        public double SunOver(double lat, double lon, double t)
        {
            if (Over == null) return 90;
            Noon(t, out double la, out double lo); const double rad = Math.PI / 180;
            return Math.Asin(Math.Max(-1, Math.Min(1, Math.Sin(lat * rad) * Math.Sin(la * rad) + Math.Cos(lat * rad) * Math.Cos(la * rad) * Math.Cos((lon - lo) * rad)))) / rad;
        }
        /// <summary>The place the sun stands straight over at a time, degrees.</summary>
        public void Noon(double t, out double lat, out double lon) { var at = new V3(0, 0, 0); for (World o = this; o.Over != null; o = o.Over) at = at + o.Path.PlaceAt(t); Under(at * -1, t, out lat, out lon); }
        /// <summary>Metres over the ground between two places.</summary>
        public double Apart(double lat1, double lon1, double lat2, double lon2) => V3.Angle(Spot(lat1, lon1, 0), Spot(lat2, lon2, 0)) * Radius;

        public override string ToString() => Name;
    }

    /// <summary>All the worlds there are, the one at the middle first.</summary>
    public sealed class Sky
    {
        public readonly List<World> All = new List<World>();
        public World Middle => All.Count > 0 ? All[0] : null;
        public World Named(string name) => All.Find(w => w.Name == name) ?? All.Find(w => string.Equals(w.Shown, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The nearest world both belong to.</summary>
        public static World Common(World a, World b) { for (World w = a; w != null; w = w.Over) if (b.Under(w)) return w; return null; }

        /// <summary>The world right under <paramref name="over"/> on the way down to <paramref name="to"/>.</summary>
        public static World Toward(World over, World to) { for (World w = to; w != null; w = w.Over) if (w.Over == over) return w; return null; }

        // ---- told as text, a world a line, for the tests outside the game

        public string Write()
        {
            var s = new StringBuilder();
            foreach (World w in All)
            {
                s.Append(w.Name).Append('|').Append(w.Over != null ? w.Over.Name : "").Append('|');
                foreach (double d in new[] { w.Mu, w.Radius, w.Reach, w.Air, w.Day, w.Turned, w.Hills, w.Ground ? 1 : 0, w.Sea ? 1 : 0, w.Pressure, w.Scale }) s.Append(d.ToString("R", CultureInfo.InvariantCulture)).Append('|');
                if (w.Path != null)
                    foreach (double d in new[] { w.Path.T0, w.Path.R0.X, w.Path.R0.Y, w.Path.R0.Z, w.Path.V0.X, w.Path.V0.Y, w.Path.V0.Z }) s.Append(d.ToString("R", CultureInfo.InvariantCulture)).Append('|');
                s.Append('\n');
            }
            return s.ToString();
        }

        public static Sky Read(string text)
        {
            var sky = new Sky();
            foreach (string line in text.Split('\n'))
            {
                string[] f = line.Trim().Split('|');
                if (f.Length < 13) continue;
                double N(int i) => double.Parse(f[i], CultureInfo.InvariantCulture);
                var w = new World
                {
                    Name = f[0], Shown = f[0], Index = sky.All.Count, Mu = N(2), Radius = N(3), Reach = N(4), Air = N(5), Day = N(6), Turned = N(7), Hills = N(8), Ground = N(9) > 0, Sea = N(10) > 0,
                    Pressure = N(11), Scale = N(12), Over = f[1].Length > 0 ? sky.All.Find(o => o.Name == f[1]) : null
                };
                if (w.Over != null) { w.Path = new Conic(w.Over.Mu, new V3(N(14), N(15), N(16)), new V3(N(17), N(18), N(19)), N(13)); w.Over.Moons.Add(w); }
                sky.All.Add(w);
            }
            return sky;
        }
    }

    /// <summary>What ends a stretch of a path.</summary>
    public enum Ends { Time, Leaves, Enters, Air, Ground }

    /// <summary>A stretch of a path round one world.</summary>
    public sealed class Stretch
    {
        public World At, Next;
        public Conic Path;
        public double From, To;
        public Ends End;
    }

    /// <summary>
    /// Where a craft will drift with its engines off: from world to world, the pull of one at a time, just as the game flies it. A
    /// moon's reach is found by never stepping further than the craft and the moon can close on one another, so none is jumped over.
    /// </summary>
    public static class Drift
    {
        /// <param name="until">Look no further than this time.</param>
        /// <param name="through">Go on through air as though there were none (only the ground ends it).</param>
        public static List<Stretch> From(World at, V3 r, V3 v, double t, double until, int most = 8, bool through = false)
        {
            var all = new List<Stretch>();
            World came = null;
            for (int n = 0; n < most; n++)
            {
                var path = new Conic(at.Mu, r, v, t);
                var s = new Stretch { At = at, Path = path, From = t, To = until, End = Ends.Time };
                all.Add(s);
                bool rising = V3.Dot(r, v) > 0;
                double floor = at.Radius + (at.Air > 0 && !through ? at.Air : 0);
                if (path.PeR < floor && at.Ground | at.Air > 0)
                {
                    double hit = r.Size <= floor ? (rising ? path.WhenAt(floor, false, path.WhenAt(Math.Min(floor, path.ApR), true, t)) : t) : path.WhenAt(floor, false, t);
                    if (hit < s.To) { s.To = hit; s.End = at.Air > 0 && !through ? Ends.Air : Ends.Ground; }
                }
                if (at.Over != null && path.ApR > at.Reach)
                {
                    double leaves = path.WhenAt(at.Reach, true, t);
                    if (leaves < s.To) { s.To = leaves; s.End = Ends.Leaves; }
                }
                foreach (World m in at.Moons)
                {
                    double enters = Meets(path, m, m == came ? Later(path, m, t) : t, s.To);
                    if (enters < s.To) { s.To = enters; s.End = Ends.Enters; s.Next = m; }
                }
                if (s.End == Ends.Leaves)
                {
                    s.Next = at.Over;
                    path.At(s.To, out V3 r1, out V3 v1);
                    at.At(s.To, out V3 ro, out V3 vo);
                    came = at; r = r1 + ro; v = v1 + vo; at = at.Over; t = s.To;
                }
                else if (s.End == Ends.Enters)
                {
                    path.At(s.To, out V3 r1, out V3 v1);
                    s.Next.At(s.To, out V3 ro, out V3 vo);
                    came = null; r = r1 - ro; v = v1 - vo; at = s.Next; t = s.To;
                }
                else break;
            }
            return all;
        }

        /// <summary>
        /// A craft or an asteroid as it will go round the star: a goal for each path it will be on there, one after the other. (The
        /// game finds nearly all its asteroids on their way past Kerbin, which bends them onto another path; with none it stays where it is.)
        /// </summary>
        public static List<World> Rounds(string name, World at, Conic path, double now)
        {
            var all = new List<World>(); if (!at.Star && path.Alpha > 0 && path.ApR <= at.Reach) return all;
            path.At(now, out V3 r, out V3 v);
            foreach (Stretch s in From(at, r, v, now, now + 8e7, 8, true))
                if (s.At.Star) { World w = World.Craft(name, s.At, s.Path); if (s.From > now) w.Since = s.From; if (s.End != Ends.Time) w.Until = s.To; all.Add(w); }
            return all;
        }

        /// <summary>Having just left a moon, the craft stands on the edge of its reach: a little later, so that the leaving is not taken for a coming.</summary>
        static double Later(Conic path, World m, double t)
        {
            for (double step = m.Reach / 2e5; ; step *= 2)
            {
                path.At(t + step, out V3 r, out _);
                m.At(t + step, out V3 rm, out _);
                if ((r - rm).Size > m.Reach * 1.0001 || step > m.Reach) return t + step;
            }
        }

        /// <summary>When a path first comes within a moon's reach (infinite: not before <paramref name="end"/>).</summary>
        static double Meets(Conic path, World m, double t, double end)
        {
            Conic other = m.Path;
            double near = other.PeR - m.Reach, far = other.ApR + m.Reach;
            if (path.ApR < near || path.PeR > far) return double.PositiveInfinity;
            double most = other.SpeedAtRadius(other.PeR);
            for (int n = 0; n < 4000 && t < end; n++)
            {
                V3 r = path.PlaceAt(t);
                double size = r.Size;
                // (below or above the ring the moon keeps to: straight on to where the path comes into it)
                if (size < near * 0.999)
                {
                    double into = path.WhenAt(near * 0.9995, true, t);
                    if (double.IsNaN(into)) return double.PositiveInfinity;
                    if (into > t) { t = into; continue; }
                }
                else if (size > far * 1.001)
                {
                    double into = path.WhenAt(far * 1.0005, false, t);
                    if (double.IsNaN(into)) return double.PositiveInfinity;
                    if (into > t) { t = into; continue; }
                }
                double gap = (r - other.PlaceAt(t)).Size - m.Reach;
                if (gap <= 1 + 1e-9 * m.Reach) return t;
                double fast = path.SpeedAtRadius(Math.Max(path.PeR, size - gap)) + most;
                t += Math.Max(gap / fast, 1e-3);
            }
            return double.PositiveInfinity;
        }
    }
}
