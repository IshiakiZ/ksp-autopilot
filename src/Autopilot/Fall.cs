using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>A world's air as numbers, taken from the game (FallNow.cs), by height: how thick it is and how fast sound goes in it, and how the sun warms it by place and hour.</summary>
    public sealed class AirTable
    {
        const double Step = 250;
        public readonly double Top;
        /// <summary>The game's own step in the air, s: while the fall is calm enough to be sped up (Calm), and else (0 for no steps).</summary>
        public double Quick, Plain;
        /// <summary>Whether a fall is calm enough for the game's faster physics: pressure of the flow, kPa, and what it feels, m/s².</summary>
        public static bool Calm(double press, double felt) => press < 4 && felt < 24.5;
        readonly double[] thick, sound;
        public AirTable(double top, Func<double, double> density, Func<double, double> soundSpeed)
        {
            Top = top;
            int n = (int)Math.Ceiling(top / Step) + 1;
            thick = new double[n]; sound = new double[n];
            for (int i = 0; i < n; i++)
            {
                double h = Math.Min(i * Step, top - 1), d = density(h);
                thick[i] = Math.Log(Math.Max(d, 1e-14)); sound[i] = Math.Max(1, soundSpeed(h));
            }
        }
        public double Density(double h) { if (h >= Top) return 0; Find(h, out int i, out double f); return Math.Exp(thick[i] + (thick[i + 1] - thick[i]) * f); }
        public double Sound(double h) { Find(h, out int i, out double f); return sound[i] + (sound[i + 1] - sound[i]) * f; }

        // ---- the sun: the air is thinner where it is warmer, by a few parts in a hundred, which is kilometres at the end of a long fall

        World about; double[] plain, share, still, swing, tilts; Func<double, double> lean, near; double sunAt = double.NaN, leans, nears; V3 sun;
        /// <param name="warmth">The game's plain temperature by height, for which the tables were made, and how much of the sun's warmth reaches that height.</param>
        /// <param name="always">The warmth by latitude: what is always there, what the hour adds, and what the season does; the season and the way to the sun by the time.</param>
        public AirTable Under(World w, Func<double, double> warmth, Func<double, double> reach, Func<double, double> always, Func<double, double> hour, Func<double, double> season, Func<double, double> seasons, Func<double, double> distance)
        {
            int n = thick.Length; plain = new double[n]; share = new double[n]; still = new double[92]; swing = new double[92]; tilts = new double[92];
            for (int i = 0; i < n; i++) { double h = Math.Min(i * Step, Top - 1); plain[i] = warmth(h); share[i] = reach(h); }
            for (int i = 0; i < 92; i++) { double a = Math.Min(i, 90); still[i] = always(a); swing[i] = hour(a); tilts[i] = season(a); }
            lean = seasons; near = distance; about = w; return this;
        }
        static double By(double[] t, double x) { int i = Math.Max(0, Math.Min(t.Length - 2, (int)x)); return t[i] + (t[i + 1] - t[i]) * (x - i); }

        /// <summary>How much warmer than plain it is over a place (still axes) at a time, before the height's share: the game's own rule, warmest at three in the afternoon.</summary>
        public double Warmer(V3 r, double t)
        {
            if (!(Math.Abs(t - sunAt) < 200))
            {
                sunAt = t; var at = new V3(0, 0, 0); for (World o = about; o.Over != null; o = o.Over) at = at + o.Path.PlaceAt(t);
                sun = at.Size > 0 ? (at * -1).Unit : new V3(1, 0, 0); leans = lean(t); nears = near(t);
            }
            const double deg = 180 / Math.PI; V3 up = r.Unit; double a = Math.Acos(Math.Max(-1, Math.Min(1, up.Z))), s = Math.Acos(Math.Max(-1, Math.Min(1, sun.Z)));
            double c = Math.Sqrt(0.5), turn = about.Day >= 0 ? -c : c; var late = new V3(c * up.X - turn * up.Y, turn * up.X + c * up.Y, up.Z);
            double most = (1 + Math.Cos(s - a)) / 2, least = (1 + Math.Cos(s + a)) / 2, now = (1 + V3.Dot(sun, late)) / 2, lat = Math.Min(90, Math.Abs(90 - a * deg));
            double part = most - least > 0.001 ? (now - least) / (most - least) : least + (most - least) / 2;
            return By(still, lat) + By(swing, lat) * part + By(tilts, lat) * leans + nears;
        }

        /// <summary>The air at a height over a place at a time.</summary>
        public void At(double h, V3 r, double t, out double density, out double fast)
        {
            density = Density(h); fast = Sound(h); if (about == null || density <= 0) return;
            Find(h, out int i, out double f); double warm = plain[i] + (plain[i + 1] - plain[i]) * f, x = Math.Max(0.2, 1 + (share[i] + (share[i + 1] - share[i]) * f) * Warmer(r, t) / Math.Max(1, warm));
            density /= x; fast *= Math.Sqrt(x);
        }

        // ---- the wind on the way down, by height, where a weather mod tells it

        double[] high, east, north;
        /// <param name="winds">Height, and the wind to the east and to the north there, m/s; from the ground up.</param>
        public void Blow(List<double[]> winds) { high = winds.ConvertAll(x => x[0]).ToArray(); east = winds.ConvertAll(x => x[1]).ToArray(); north = winds.ConvertAll(x => x[2]).ToArray(); }
        public bool Windy => high != null && high.Length > 1;
        public void Wind(double h, out double e, out double n)
        {
            int i = Array.BinarySearch(high, h); if (i < 0) i = ~i; i = Math.Max(1, Math.Min(high.Length - 1, i));
            double f = Math.Max(0, Math.Min(1, (h - high[i - 1]) / Math.Max(1, high[i] - high[i - 1]))); e = east[i - 1] + (east[i] - east[i - 1]) * f; n = north[i - 1] + (north[i] - north[i - 1]) * f;
        }

        void Find(double h, out int i, out double f) { double x = Math.Max(0, h) / Step; i = Math.Min((int)x, thick.Length - 2); f = Math.Min(1, x - i); }
    }

    /// <summary>What the air does to a craft coming down tail first: its drag by its speed against sound's, from the game's own figures for its parts.</summary>
    public sealed class DragTable
    {
        /// <summary>The speeds it is known at, in speeds of sound: close together where the drag leaps (near the speed of sound itself it doubles and halves within a tenth), a quarter apart above twice it.</summary>
        public static double Mach(int n) => n < Fine ? n * 0.025 : 2 + (n - Fine) * 0.25;
        const int Fine = 80;
        public double Mass = 1;
        public int Parts;
        /// <summary>What there is on it that burns away in the heat, t, and the game's two figures for how fast it goes.</summary>
        public double Shield, Loss = 0.1, Slow = -7500;
        /// <summary>
        /// The share of the shield that goes in a second. The game reckons it from the skin's heat; how hot that gets by how thick and
        /// fast the flow is was read off an entry from the Mun's distance (session 625: within a tenth of the loss).
        /// </summary>
        public double Burns(double density, double speed)
        {
            if (Shield <= 0 || speed < 900 || density <= 0) return 0;
            double hot = Math.Exp(1.273 + 0.1174 * Math.Log(density) + 0.9094 * Math.Log(speed));
            return hot < 500 ? 0 : Loss * Math.Exp(Slow / hot);
        }
        /// <summary>Drag area at each of those speeds, up to 26 times that of sound (the game's drag grows again above 5), and the game's correction by how thick and fast the flow is (by its logarithm, from -5, twenty to a power of ten).</summary>
        public double[] Area = new double[Fine + 97], Flow = new double[201];
        /// <summary>Its parachutes: how high over the ground they are wide open, m (none: 0), and the drag area it has then.</summary>
        public double Chute, Hung;
        /// <summary>The same with no parachutes, for a fall the engine ends.</summary>
        public DragTable Bare() { var d = (DragTable)MemberwiseClone(); d.Chute = 0; return d; }
        /// <summary>How fast it sinks under them, m/s.</summary>
        public double Sinks(double density, double gravity, double mass)
        {
            double v = 8; for (int n = 0; n < 4; n++) v = Math.Sqrt(mass * gravity / Math.Max(1e-9, 0.0005 * density * Hung * Slowed(density, v))); return Math.Max(1, v);
        }
        double Slowed(double density, double speed) { double y = (Math.Log10(Math.Max(1e-5, density * speed)) + 5) * 20; int k = Math.Max(0, Math.Min((int)y, Flow.Length - 2)); double g = Math.Max(0, Math.Min(1, y - k)); return Flow[k] + (Flow[k + 1] - Flow[k]) * g; }
        /// <summary>The push of the air, kN.</summary>
        public double Force(double density, double speed, double sound)
        {
            double mach = speed / sound, x = mach < 2 ? mach / 0.025 : Fine + (mach - 2) / 0.25; int i = Math.Min((int)x, Area.Length - 2); double f = Math.Min(1, x - i), area = Area[i] + (Area[i + 1] - Area[i]) * f;
            return 0.0005 * density * speed * speed * area * Slowed(density, speed);
        }
    }

    /// <summary>How a fall through the air ends.</summary>
    public sealed class Fallen
    {
        /// <summary>Down at the height asked for; or, if not, out of the air again.</summary>
        public bool Down;
        public V3 R, V;
        public double T, Lat, Lon, Speed, Gs;
    }

    /// <summary>A burn out of orbit toward a spot, and where and how it ends.</summary>
    public sealed class Drop
    {
        public Push Burn;
        public double Lands, Miss, Gs, Speed, Tilt, Low;
        /// <summary>The engine does the last of the slowing.</summary>
        public bool Powered;
        /// <summary>On wings: how much of the lift points up on that way; the most any part gets to of the heat it stands, which part, and whether it is its skin.</summary>
        public double Share, Heat; public string Hottest = ""; public bool Skin;
    }

    /// <summary>The way down told in plain numbers: through air by the game's own drag, or over a world with none; and the burn that ends it over a spot.</summary>
    public static class Fall
    {
        /// <summary>
        /// Flies it down on paper: the pull and the drag, in air that turns with the ground, in steps short enough for how fast it
        /// comes down. From space it first drifts to the air; under its parachutes it goes with the wind.
        /// </summary>
        /// <param name="way">Where given: height, latitude, longitude and time every kilometre or so of the way down.</param>
        public static Fallen Through(World w, AirTable air, DragTable drag, V3 r, V3 v, double t, double ground, List<double[]> way = null)
        {
            double top = w.Radius + air.Top, floor = w.Radius + ground + drag.Chute, noted = double.MaxValue, mu = w.Mu, gs = 0;
            if (r.Size > top)
            {
                var c = new Conic(mu, r, v, t);
                if (c.PeR > top - 500) return null;
                double into = c.WhenAt(top - 1, false, t);
                if (double.IsNaN(into)) return null;
                c.At(into, out r, out v); t = into;
            }
            V3 spin = World.Axis * w.Spin, slip = new V3(0, 0, 0); double mass = drag.Mass, shield = drag.Shield, goes = 0;
            V3 Pull(V3 p, V3 u, double when, out double felt)
            {
                double d = p.Size, h = d - w.Radius; V3 a = p * (-mu / (d * d * d)); felt = goes = 0; slip = new V3(0, 0, 0);
                air.At(h, p, when, out double thick, out double hears);
                if (thick <= 0) return a;
                V3 over = u - V3.Cross(spin, p), flow = over;
                if (air.Windy) { air.Wind(h, out double e, out double n); V3 to = V3.Cross(World.Axis, p).Unit; flow = over - to * e - V3.Cross(p.Unit, to) * n; }
                double speed = flow.Size;
                if (speed < 0.01) return a;
                felt = drag.Force(thick, speed, hears) / mass; goes = drag.Burns(thick, speed); a = a - flow * (felt / speed);
                // (the game steps the speed first and then goes the whole step at the new one: half a step's change of speed too far, and that adds up to
                // a hundred metres down by the end; in its frame, which turns with the ground)
                double step = AirTable.Calm(0.0005 * thick * speed * speed, felt) ? air.Quick : air.Plain;
                if (step > 0) slip = (a - V3.Cross(spin, over) * 2 - V3.Cross(spin, V3.Cross(spin, p))) * (0.5 * step);
                return a;
            }
            for (int n = 0; n < 60000; n++)
            {
                double d = r.Size, h = d - w.Radius;
                if (d <= floor) break;
                double up = V3.Dot(r, v) / d;
                if (way != null && h < noted - (h < 6000 ? 300 : 1500)) { noted = h; w.Under(r, t, out double la, out double lo); way.Add(new[] { h, la, lo, t }); }
                if (d > top && up > 0) return new Fallen { Down = false, R = r, V = v, T = t, Gs = gs / 9.80665 };
                double dt = Math.Max(0.2, Math.Min(2, 0.1 * w.Scale / Math.Max(20, Math.Abs(up))));
                if (h < 0.64 * air.Top) dt = Math.Min(dt, h < 3000 ? 0.25 : 0.5);
                V3 a1 = Pull(r, v, t, out _), rm = r + v * (0.5 * dt), vm = v + a1 * (0.5 * dt), a2 = Pull(rm, vm, t + 0.5 * dt, out double felt);
                if (felt > gs) gs = felt;
                r += (vm + slip) * dt; v += a2 * dt; t += dt;
                if (goes > 0) { double lost = shield * Math.Min(1, goes * dt); shield -= lost; mass -= lost; }
            }
            var f = new Fallen { Down = true, R = r, V = v, T = t, Speed = (v - V3.Cross(spin, r)).Size, Gs = gs / 9.80665 };
            w.Under(r, t, out f.Lat, out f.Lon);
            if (drag.Chute > 0)
            {
                const int slices = 8; double g = w.Mu / (floor * floor), k = 180 / Math.PI / w.Radius, left = Math.Max(0, Math.Min(drag.Chute, r.Size - w.Radius - ground));
                for (int n = 0; n < slices; n++)
                {
                    double h = ground + left * (slices - n - 0.5) / slices; air.At(h, r, f.T, out double thick, out _); double wait = left / slices / drag.Sinks(thick, g, mass);
                    way?.Add(new[] { h, f.Lat, f.Lon, f.T }); f.T += wait;
                    if (air.Windy) { air.Wind(h, out double e, out double m); f.Lat += m * wait * k; f.Lon = World.Wrap(f.Lon + e * wait * k / Math.Max(0.02, Math.Cos(f.Lat * Math.PI / 180))); }
                }
                f.R = w.Spot(f.Lat, f.Lon, f.T) * (w.Radius + ground);
            }
            return f;
        }

        /// <summary>The speed after a burn that leaves the craft flying level toward a new low point opposite, in a plane turned by some degrees about the way up.</summary>
        public static V3 Level(Conic orbit, double t, double low, double tilt, out V3 r)
        {
            orbit.At(t, out r, out V3 v);
            V3 up = r.Unit, along = v.Off(up).Unit, n = orbit.H.Unit; double a = tilt * Math.PI / 180;
            return (along * Math.Cos(a) + n * Math.Sin(a)) * Astro.SpeedBetween(orbit.Mu, r.Size, low);
        }

        static Push PushOf(World w, Conic orbit, double t, double low, double tilt)
        {
            V3 u = Level(orbit, t, low, tilt, out V3 r);
            return new Push { At = w, When = t, Before = orbit, After = new Conic(w.Mu, r, u, t) };
        }

        /// <summary>How far round the way from one place to another is, seen along the swing of an orbit: 0 to a whole turn.</summary>
        public static double Round(V3 from, V3 to, V3 n)
        {
            V3 a = from.Off(n), b = to.Off(n);
            double x = Math.Atan2(V3.Dot(V3.Cross(a, b), n), V3.Dot(a, b));
            return x < 0 ? x + 2 * Math.PI : x;
        }

        /// <summary>
        /// The rounds of the orbit in which it goes over a spot, the cheapest to wait for first: the ground turns under the orbit, and a
        /// spot far off its track now may lie under it some rounds later.
        /// </summary>
        public static List<double> Passes(World w, Conic orbit, double lat, double lon, double t0, double most)
        {
            var all = new List<KeyValuePair<double, double>>();
            V3 n = orbit.H.Unit; double fast = Astro.Round(w.Mu, orbit.PeR), day = Math.Abs(w.Day);
            double span = day > 0 ? Math.Min(most, day * 1.05) : 0; int rounds = (int)Math.Max(1, Math.Min(200, span / orbit.Period + 1));
            for (int k = 0; k < rounds; k++)
            {
                double t = t0 + k * orbit.Period;
                for (int i = 0; i < 3; i++)
                {
                    // (when it passes over the spot's bearing in this round, the ground's own turn meanwhile taken along)
                    double ahead = Round(orbit.PlaceAt(t), w.Spot(lat, lon, t), n);
                    if (i > 0 && ahead > Math.PI) ahead -= 2 * Math.PI;
                    t += ahead / (2 * Math.PI) * orbit.Period;
                }
                double off = Math.Abs(Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(w.Spot(lat, lon, t), n)))));
                all.Add(new KeyValuePair<double, double>(fast * off + (t - t0) / 3600 * 2, t));
            }
            all.Sort((a, b) => a.Key.CompareTo(b.Key));
            return all.ConvertAll(x => x.Value);
        }

        // ---------------------------------------------------------------- with air

        /// <summary>
        /// The burn after which the fall through the air ends on a spot: its moment (which slides the landing along the ground) and a
        /// small turn of the plane (which moves it sideways) corrected by what the fall on paper says, until it lands there.
        /// </summary>
        /// <param name="low">The lowest point aimed for, from the middle; deep in the air.</param>
        public static Drop Into(World w, Conic orbit, AirTable air, DragTable drag, double lat, double lon, double low, double ground, double t0, double wait, Func<bool> quit = null)
        {
            V3 n = orbit.H.Unit;
            Fallen Try(double t, double tilt) { V3 u = Level(orbit, t, low, tilt, out V3 r); Fallen f = Through(w, air, drag, r, u, t, ground); return f != null && f.Down ? f : null; }
            // (metres along the way and to the left of it that the spot lies from where it comes down)
            void Miss(Fallen f, out double along, out double left)
            {
                V3 p = f.R.Unit, s = w.Spot(lat, lon, f.T); double a = Round(p, s, n); if (a > Math.PI) a -= 2 * Math.PI;
                along = a * w.Radius; left = (Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(s, n)))) - Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(p, n))))) * w.Radius;
            }
            Fallen first = Try(t0, 0);
            if (first == null) return null;
            double fly = first.T - t0, bestCost = double.MaxValue, when = t0, turn = 0;
            Drop best = null;
            double rate = 2 * Math.PI / orbit.Period * w.Radius;
            int tried = 0;
            foreach (double pass in Passes(w, orbit, lat, lon, t0 + fly, wait))
            {
                if (tried++ >= 3 || quit != null && quit()) break;
                double t = Math.Max(t0, pass - fly), tilt = 0;
                Fallen f = Try(t, 0); if (f == null) continue;
                Miss(f, out double a, out double l);
                t += a / rate; if (t < t0) t += orbit.Period;
                f = Try(t, 0); if (f == null) continue;
                Miss(f, out a, out l);
                for (int k = 0; k < 12 && Math.Sqrt(a * a + l * l) > 60; k++)
                {
                    Fallen ft = Try(t + 4, tilt), fn = Try(t, tilt + 0.4);
                    if (ft == null || fn == null) break;
                    Miss(ft, out double at, out double lt); Miss(fn, out double an, out double ln);
                    double p = (at - a) / 4, q = (an - a) / 0.4, x = (lt - l) / 4, y = (ln - l) / 0.4, det = p * y - q * x;
                    if (Math.Abs(det) < 1e-9) break;
                    double dt = Math.Max(-600, Math.Min(600, (-a * y + l * q) / det)), dn = Math.Max(-6, Math.Min(6, (-l * p + a * x) / det));
                    double t2 = Math.Max(t0, t + dt), tilt2 = Math.Max(-35, Math.Min(35, tilt + dn));
                    Fallen g = Try(t2, tilt2); if (g == null) break;
                    Miss(g, out double a2, out double l2);
                    if (a2 * a2 + l2 * l2 > 4 * (a * a + l * l)) { t2 = Math.Max(t0, t + 0.3 * dt); tilt2 = tilt + 0.3 * dn; g = Try(t2, tilt2); if (g == null) break; Miss(g, out a2, out l2); }
                    t = t2; tilt = tilt2; f = g; a = a2; l = l2;
                }
                Push b = PushOf(w, orbit, t, low, tilt);
                double miss = Math.Sqrt(a * a + l * l), cost = miss / 10 + b.Size + (t - t0) / 3600 * 2;
                if (cost < bestCost) { bestCost = cost; when = t; turn = tilt; best = new Drop { Burn = b, Lands = f.T, Miss = miss, Gs = f.Gs, Speed = f.Speed, Tilt = tilt, Low = low }; }
                if (miss < 2000 && Math.Abs(tilt) < 4) break;
            }
            return best;
        }

        /// <summary>
        /// Home from a moon, straight down through the air onto a spot: on which round of its orbit to leave, and how much sooner or
        /// later to come, so that the spot has come round under the fall. A little speed toward the planet does it at next to no cost,
        /// spent so low over the moon.
        /// </summary>
        /// <param name="worth">What a second is worth, m/s.</param>
        public static Push Home(World at, Conic orbit, AirTable air, DragTable drag, double lat, double lon, double low, double ground, double t0, double worth, Func<bool> quit = null)
        {
            World over = at.Over; Push best = null; double least = double.MaxValue, fast = at.Path.V0.Size;
            for (int n = 0; n < 14; n++)
            {
                if (quit != null && quit()) break;
                // (degrees east and north of the spot, by the speed inward and aside it leaves with)
                Push p = null;
                bool Off(double x, double y, out double east, out double north)
                {
                    east = north = double.NaN;
                    Push q = Ways.Up(at, orbit, low, t0 + n * orbit.Period, 1.1 * orbit.Period, x, y); if (q == null) return false;
                    Stretch last = Drift.From(at, q.After.R0, q.After.V0, q.When, q.When + 40 * at.Path.Period, 2).Find(s => s.At == over); if (last == null) return false;
                    Fallen f = Through(over, air, drag, last.Path.R0, last.Path.V0, last.Path.T0, ground); if (f == null || !f.Down) return false;
                    p = q; east = World.Wrap(f.Lon - lon); north = f.Lat - lat; return true;
                }
                double inward = 0, aside = 0, step = 0.03 * fast; if (!Off(0, 0, out double e, out double m)) continue;
                Push got = p; double off = Math.Abs(e) + Math.Abs(m);
                for (int k = 0; k < 9 && off > 0.1; k++)
                {
                    if (!Off(inward + step, aside, out double e1, out double m1) || !Off(inward, aside + step, out double e2, out double m2)) break;
                    double a = World.Wrap(e1 - e) / step, b = World.Wrap(e2 - e) / step, c = (m1 - m) / step, d = (m2 - m) / step, det = a * d - b * c, dx, dy;
                    if (Math.Abs(a) < 1e-9) break;
                    // (aside only where that moves it aside: from right opposite the spot nothing does)
                    if (Math.Abs(d) < 0.004 || Math.Abs(det) < 0.2 * Math.Abs(a * d)) { dx = -e / a; dy = 0; } else { dx = (-e * d + m * b) / det; dy = (-m * a + e * c) / det; }
                    double most = Math.Max(Math.Abs(dx), Math.Abs(dy)) / (0.25 * fast); if (most > 1) { dx /= most; dy /= most; }
                    double x2 = Math.Max(-0.6 * fast, Math.Min(0.6 * fast, inward + dx)), y2 = Math.Max(-0.35 * fast, Math.Min(0.35 * fast, aside + dy));
                    if (!Off(x2, y2, out double e3, out double m3)) break;
                    double now = Math.Abs(e3) + Math.Abs(m3); if (now >= off && k > 2) break;
                    inward = x2; aside = y2; e = e3; m = m3; off = now; got = p;
                }
                double cost = got.Size + worth * (got.When - t0) + 6 * off;
                if (cost < least) { least = cost; best = got; }
            }
            return best;
        }

        /// <summary>
        /// On the way in from far out: the least change of speed after which the fall ends on a spot. Coming sooner or later slides the
        /// landing along, for the ground turns meanwhile; a turn of the plane moves it aside; the low point is kept at a height.
        /// </summary>
        public static Push Steer(World w, Conic path, AirTable air, DragTable drag, double lat, double lon, double low, double ground, double when, double spare = 0)
        {
            path.At(when, out V3 r, out V3 v); double k = Math.PI / 180 * w.Radius, c = Math.Max(0.1, Math.Cos(lat * Math.PI / 180));
            V3 up = r.Unit, on = V3.Cross(path.H.Unit, up); double level = v.Off(up).Size;
            // (its speed changed upward and along, then the whole of it turned about the way up: what comes sooner or later, the low
            // point, and what lies aside each answer to one of them)
            V3 Made(double[] x) => V3.Turned(v + up * x[0] + on * x[1], up, x[2] / level);
            double[] Off(double[] x)
            {
                V3 u = Made(x); Fallen f = Through(w, air, drag, r, u, when, ground); if (f == null || !f.Down) return null;
                return new[] { World.Wrap(f.Lon - lon) * k * c / 250, (new Conic(w.Mu, r, u, when).PeR - low) / 1500, (f.Lat - lat) * k / 250 };
            }
            // Newton's way, over some of the three
            bool Solve(double[] x, params int[] parts)
            {
                double Sum(double[] a) { double s = 0; foreach (int i in parts) s += a[i] * a[i]; return s; }
                double[] m = Off(x); if (m == null) return false;
                for (int turn = 0; turn < 40; turn++)
                {
                    bool near = true; foreach (int i in parts) near &= Math.Abs(m[i]) < 1; if (near) return true;
                    var rows = new double[3, 3]; for (int i = 0; i < 3; i++) rows[i, i] = 1;
                    foreach (int j in parts)
                    {
                        double was = x[j]; x[j] = was + 0.1; double[] a = Off(x); x[j] = was - 0.1; double[] b = Off(x); x[j] = was; if (a == null || b == null) return false;
                        foreach (int i in parts) rows[i, j] = (a[i] - b[i]) / 0.2;
                    }
                    double M(int i) => Array.IndexOf(parts, i) >= 0 ? m[i] : 0;
                    if (!Astro.Solve(new V3(rows[0, 0], rows[1, 0], rows[2, 0]), new V3(rows[0, 1], rows[1, 1], rows[2, 1]), new V3(rows[0, 2], rows[1, 2], rows[2, 2]), new V3(M(0), M(1), M(2)), out V3 d)) return false;
                    double far = d.Size / 15; if (far > 1) d = d / far;
                    double[] next = null, y = null;
                    for (int half = 0; half < 7; half++) { y = new[] { x[0] - d.X, x[1] - d.Y, x[2] - d.Z }; next = Off(y); if (next != null && Sum(next) < Sum(m)) break; next = null; d = d * 0.5; }
                    if (next == null) return false;
                    x[0] = y[0]; x[1] = y[1]; x[2] = y[2]; m = next;
                }
                return false;
            }
            // Four things can be done: nothing, only sooner or later (at the same low point), only aside, or all of it. Each is worth what
            // it brings the landing nearer. (From right opposite the spot nothing moves it aside; and some way in, coming sooner turns the
            // way as much as the ground: there it answers to neither.)
            V3 to = v; double[] now = Off(new double[3]); if (now == null) return null;
            double Worth(double[] m, double size) => size + (spare > 0 ? 5 : 2) * Math.Sqrt(m[0] * m[0] + m[2] * m[2]) * 0.25;
            double least = Worth(now, 0);
            foreach (int[] parts in new[] { new[] { 0, 1 }, new[] { 2 }, new[] { 0, 1, 2 } })
            {
                var x = new double[3]; if (!Solve(x, parts)) continue;
                double[] m = Off(x); V3 u = Made(x); double size = (u - v).Size, worthy = Worth(m, size);
                if (size < Math.Max(30, spare) && worthy < least) { least = worthy; to = u; }
            }
            return new Push { At = w, When = when, Before = path, After = new Conic(w.Mu, r, to, when) };
        }

        // ---------------------------------------------------------------- without

        /// <summary>
        /// Over a world with no air: the burn that lowers the path to pass just above the spot, level, with the ground's turning allowed
        /// for. Many burns reach it; the one that costs the least in all (the burn, and the height and climb left to lose at the
        /// spot) is looked for over a round, for a few turns of the plane each.
        /// </summary>
        public static Drop Over(World w, Conic orbit, double lat, double lon, double low, double t0, double wait, Func<bool> quit = null)
        {
            double P = orbit.Period;
            double Miss(Conic c, double t, out double at)
            {
                double lo = t + 0.25 * c.Period, hi = t + 0.75 * c.Period;
                double Apart(double x) => V3.Angle(c.PlaceAt(x), w.Spot(lat, lon, x));
                at = Ways.Scan(Apart, lo, hi, 30, 22);
                return Apart(at) * w.Radius;
            }
            double Cost(double t, double tilt, out Conic after, out double miss, out double at)
            {
                V3 u = Level(orbit, t, low, tilt, out V3 r); orbit.At(t, out _, out V3 v);
                after = new Conic(w.Mu, r, u, t); miss = 1e9; at = t;
                if (after.Alpha <= 0) return 1e9;
                miss = Miss(after, t, out at);
                after.At(at, out V3 p, out V3 q);
                double high = Math.Max(0, p.Size - low), climbs = Math.Max(0, V3.Dot(p.Unit, q));
                return miss + 3 * ((u - v).Size + Math.Sqrt(2 * w.Mu / (low * low) * high) + 2 * climbs) + Math.Max(0, t - t0) / 3600 * 6;
            }
            double best = double.MaxValue, when = t0, turn = 0; int tried = 0;
            foreach (double pass in Passes(w, orbit, lat, lon, t0 + 0.4 * P, wait))
            {
                if (tried++ >= 2) break;
                foreach (double start in new[] { 0.0, -5, 5, -12, 12, -25, 25, -45, 45 })
                {
                    if (quit != null && quit()) return null;
                    double c0 = double.MaxValue, t1 = t0, tilt = start, from = Math.Max(t0, pass - 0.75 * P), to = Math.Max(from + 0.2 * P, pass - 0.2 * P);
                    for (int i = 0; i <= 28; i++) { double t = from + (to - from) * i / 28, c = Cost(t, start, out _, out _, out _); if (c < c0) { c0 = c; t1 = t; } }
                    if (start != 0 && c0 > best * 6 + 5000) continue;
                    double[] x = Astro.Least(y => y[0] < t0 ? 1e9 : Cost(y[0], y[1], out _, out _, out _), new[] { t1, tilt }, new[] { P / 60, 2.0 }, 90, 1e-7);
                    double f = Cost(x[0], x[1], out _, out _, out _);
                    if (f < best) { best = f; when = x[0]; turn = x[1]; }
                }
                if (best < 3 * 200 + 300) break;
            }
            if (best >= 1e8) return null;
            Cost(when, turn, out _, out double off, out double over);
            return new Drop { Burn = PushOf(w, orbit, when, low, turn), Lands = over, Miss = off, Tilt = turn, Low = low };
        }
    }
}
