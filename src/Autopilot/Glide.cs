using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>A way down on wings as it came out on paper.</summary>
    public sealed class Soared
    {
        public V3 R, V;
        /// <summary>When, where, how high and how fast it ended; the most it felt (in weights at home) and the most the flow pressed, kPa.</summary>
        public double T, Lat, Lon, High, Speed, Gs, Press;
        /// <summary>How far it was from the place wanted then: metres still to go (under 0: gone past), and metres beside the way there.</summary>
        public double Short, Aside, Bank; public int Side, Turns;
        /// <summary>It went out of the air again.</summary>
        public bool Away;
    }

    /// <summary>
    /// How a craft is brought down from space on its wings. The nose is held high where it is fast (that slows it while the air is still
    /// thin) and at its best glide further down. How far it goes is set by how much of its lift points up: it banks, first to one side and
    /// then to the other, so that it neither strays from the way there nor comes down short of it or beyond.
    /// </summary>
    public sealed class Law
    {
        readonly double[,] angles = new double[WingTable.Machs.Length, Rows]; readonly double[] best = new double[WingTable.Machs.Length]; public readonly WingTable Wing;
        const int Rows = 15; const double Least = 0.01, Deg = 180 / Math.PI;
        /// <summary>The nose over the flow at the start, degrees.</summary>
        public const double Nose = 30;
        /// <summary>So much of the lift points up on the way that is planned, where the heat asks for nothing else.</summary>
        public const double Share = 0.72;

        public Law(WingTable w)
        {
            Wing = w;
            for (int m = 0; m < WingTable.Machs.Length; m++)
            {
                double mach = WingTable.Machs[m]; w.Glide(mach, out double glide); best[m] = glide;
                for (int i = 0; i < Rows; i++)
                {
                    double press = Least * Math.Pow(2, i), hold = w.Widest(mach, w.Holds / press, Nose + 2) - 1.5, far = Math.Max(0, Math.Min(1, (mach - 2) / 3));
                    angles[m, i] = Math.Max(2, Math.Min(hold, glide + 1 + Math.Max(0, Nose - glide - 1) * far));
                }
            }
        }

        /// <summary>The nose over the flow at a speed (against sound's) and a pressure of the flow, kPa; stretched: nearer to the best glide, for one that would else come down short.</summary>
        public double Angle(double mach, double press, double stretch)
        {
            double[] k = WingTable.Machs; int m = 0; while (m < k.Length - 2 && k[m + 1] < mach) m++; double f = Math.Max(0, Math.Min(1, (mach - k[m]) / (k[m + 1] - k[m])));
            double x = Math.Max(0, Math.Min(Rows - 1.0001, Math.Log(Math.Max(Least, press) / Least, 2))); int i = (int)x; x -= i;
            double a = (angles[m, i] * (1 - x) + angles[m, i + 1] * x) * (1 - f) + (angles[m + 1, i] * (1 - x) + angles[m + 1, i + 1] * x) * f, b = best[m] * (1 - f) + best[m + 1] * f;
            return a > b ? a + (b - a) * stretch : a;
        }

        /// <summary>The bank, degrees (right over 0): so much of the lift upward, less while it climbs (it would skip out again); to the side the place lies on, changed as that is some degrees off its course.</summary>
        public static double Bank(double share, double climbs, double high, double off, double mach, ref int side)
        {
            double c = Math.Max(-0.2, Math.Min(0.97, share - (high > 25000 ? 0.012 * Math.Max(0, climbs + 25) : 0.02 * Math.Max(0, climbs - 5)))), wide = mach > 4 ? 9 : 6;
            if (side == 0) side = off >= 0 ? 1 : -1; else if (side * off < -wide) side = -side;
            return side * Math.Acos(c) * Deg;
        }
        /// <summary>How fast it rolls from one side to the other, degrees a second.</summary>
        public const double Rolls = 12;
    }

    /// <summary>Flights down from space on wings, on paper: the pull, the drag and the lift in air that turns with the ground.</summary>
    public static class Glide
    {
        const double Deg = 180 / Math.PI;

        /// <param name="energy">It ends where its height and what its speed is worth in height come to this, metres over the sea.</param>
        public static Soared Fly(World w, AirTable air, Law law, V3 r, V3 v, double t, double lat, double lon, double share, double stretch, double energy, double bank, int side, List<double[]> way = null, double until = double.MaxValue)
        {
            WingTable wing = law.Wing; double top = w.Radius + air.Top, mu = w.Mu, mass = wing.Mass, noted = double.MaxValue; var s = new Soared { Side = side };
            if (r.Size > top)
            {
                var c = new Conic(mu, r, v, t); if (c.PeR > top - 500) return null; double into = c.WhenAt(top - 1, false, t); if (double.IsNaN(into)) return null;
                c.At(into, out r, out v); t = into;
            }
            V3 Lies(double la, double lo) => new V3(Math.Cos(la / Deg) * Math.Cos(lo / Deg), Math.Cos(la / Deg) * Math.Sin(lo / Deg), Math.Sin(la / Deg));
            w.Under(r, t, out double lat0, out double lon0); V3 from = Lies(lat0, lon0), goal = Lies(lat, lon);
            V3 spin = World.Axis * w.Spin; double angle = 0, press = 0, mach = 0, feel = 0; V3 course = new V3(0, 0, 0); double fast = 0;
            V3 Pull(V3 p, V3 u, double when, double tilt)
            {
                double d = p.Size, h = d - w.Radius; V3 a = p * (-mu / (d * d * d)), up = p / d; air.At(h, p, when, out double thick, out double hears); course = u - V3.Cross(spin, p);
                V3 flow = course; if (air.Windy && thick > 0) { air.Wind(h, out double e, out double n); V3 to = V3.Cross(World.Axis, p).Unit; flow = flow - to * e - V3.Cross(up, to) * n; }
                fast = flow.Size; press = mach = feel = 0; if (thick <= 0 || fast < 1) return a;
                V3 on = flow / fast, high = up.Off(on).Unit, right = V3.Cross(on, high); press = 0.0005 * thick * fast * fast; mach = fast / hears; angle = law.Angle(mach, press, stretch);
                double lift = press * WingTable.At(wing.Lift, mach, angle) / mass, drag = press * wing.Dragged(mach, angle, thick * fast) / mass; feel = Math.Sqrt(lift * lift + drag * drag);
                return a - on * drag + (high * Math.Cos(tilt / Deg) + right * Math.Sin(tilt / Deg)) * lift;
            }
            for (int n = 0; n < 20000; n++)
            {
                double d = r.Size, h = d - w.Radius, up = V3.Dot(r, v) / d; V3 a1 = Pull(r, v, t, bank); double g = mu / (d * d);
                if (way != null && t - noted >= 5 || way != null && noted == double.MaxValue) { noted = t; w.Under(r, t, out double la, out double lo); way.Add(new[] { t, h, fast, mach, press, angle, bank, la, lo, up, feel / 9.80665 }); }
                if (press > s.Press) s.Press = press; if (feel > s.Gs) s.Gs = feel;
                if (h + fast * fast / (2 * g) <= energy || h < 300 || t >= until) break; if (d > top && up > 0) { s.Away = true; break; }
                double dt = h > 50000 ? 2 : h > 25000 ? 1 : 0.6;
                // (where the place lies from here, against the way it goes)
                w.Under(r, t, out double lt, out double ln); V3 east = V3.Cross(World.Axis, r).Unit, north = V3.Cross(r, east).Unit; double head = Math.Atan2(V3.Dot(course, east), V3.Dot(course, north)) * Deg, to = Strip.Toward(w.Radius, lt, ln, lat, lon, out _);
                int had = side; double want = Law.Bank(share, up, h, World.Wrap(to - head), mach, ref side); if (side != had && had != 0) s.Turns++; bank += Math.Max(-Law.Rolls * dt, Math.Min(Law.Rolls * dt, want - bank));
                V3 rm = r + v * (0.5 * dt), vm = v + a1 * (0.5 * dt), a2 = Pull(rm, vm, t + 0.5 * dt, bank); r += vm * dt; v += a2 * dt; t += dt;
            }
            s.R = r; s.V = v; s.T = t; s.High = r.Size - w.Radius; s.Speed = fast; s.Gs /= 9.80665; s.Bank = bank; s.Side = side; w.Under(r, t, out s.Lat, out s.Lon);
            // (told along the way from where it began to the place, whichever way it goes at the end: one that has gone past and turned back is still past it)
            V3 plane = V3.Cross(from, goal), end = Lies(s.Lat, s.Lon); if (plane.Size < 1e-5) plane = V3.Cross(from, V3.Cross(World.Axis, from)); plane = plane.Unit; V3 along = end - plane * V3.Dot(end, plane);
            s.Short = Math.Atan2(V3.Dot(V3.Cross(along, goal), plane), V3.Dot(along, goal)) * w.Radius; s.Aside = Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(end, plane)))) * w.Radius; return s;
        }

        /// <summary>
        /// How much of the lift has to point upward so that it comes out over the place: found by flying it down again and again on paper. Where all of it is not enough, how far the nose
        /// has to go down to the best glide besides.
        /// </summary>
        public static Soared Find(World w, AirTable air, Law law, V3 r, V3 v, double t, double lat, double lon, double energy, double bank, int side, ref double share, ref double stretch)
        {
            double Miss(Soared s) => s == null || s.Away ? -4e6 : s.Short;
            const double low = -0.2, high = 0.97; Soared best = null; double s0 = Math.Max(low, Math.Min(high, share)), st = stretch;
            Soared Try(double x, double y) => Fly(w, air, law, r, v, t, lat, lon, x, y, energy, bank, side);
            if (stretch > 0) { Soared most = Try(high, 0); if (Miss(most) <= 0) stretch = 0; }
            if (stretch <= 0)
            {
                double a = double.NaN, b = double.NaN, ma = 0, mb = 0, x = s0, step = 0.08;       // (a: comes down short, b: beyond)
                for (int n = 0; n < 16; n++)
                {
                    Soared f = Try(x, 0); double m = Miss(f); if (best == null || Math.Abs(m) < Math.Abs(Miss(best))) { best = f; share = x; } if (Math.Abs(m) < 1200) return best;
                    if (m > 0) { a = x; ma = m; } else { b = x; mb = m; }
                    if (!double.IsNaN(a) && !double.IsNaN(b)) { if (Math.Abs(b - a) < 0.002) return best; double k = ma / (ma - mb); x = a + (b - a) * Math.Max(0.12, Math.Min(0.88, k)); }
                    else { if (m > 0 && x >= high || m <= 0 && x <= low) break; x = Math.Max(low, Math.Min(high, x + (m > 0 ? step : -step))); step *= 2; }
                }
                if (best == null || Miss(best) <= 0) return best;
            }
            // (all of the lift upward and still short)
            share = high; double lo = 0, hi = 1; Soared far = Try(high, 1); stretch = 1; if (Miss(far) > 0) return far;
            for (int n = 0; n < 9; n++) { double y = 0.5 * (lo + hi); Soared f = Try(high, y); double m = Miss(f); stretch = y; far = f; if (Math.Abs(m) < 1500) break; if (m > 0) lo = y; else hi = y; }
            return far;
        }

        /// <summary>
        /// The burn out of orbit after which it glides down to a place: its moment slides the end along the way, a small turn of the plane helps the wings where the place lies too far aside.
        /// Flown with only a share of the lift upward: there is some to spare on either side, for what the paper does not know.
        /// </summary>
        public static Drop Into(World w, Conic orbit, AirTable air, Law law, double lat, double lon, double low, double energy, double t0, double wait, Func<bool> quit = null, double share = Law.Share)
        {
            Drop best = null; double cheapest = double.MaxValue, rate = 2 * Math.PI / orbit.Period * w.Radius; int tried = 0;
            Soared Try(double t, double tilt) { V3 u = Fall.Level(orbit, t, low, tilt, out V3 r); Soared f = Fly(w, air, law, r, u, t, lat, lon, share, 0, energy, 0, 0); return f == null || f.Away ? null : f; }
            Soared first = Try(t0, 0); if (first == null) return null; double fly = first.T - t0; V3 n = orbit.H.Unit;
            // (how far the end lies along the way from the place, whichever way it goes there; what is aside the wings see to)
            double Along(Soared f) { V3 p = f.R.Unit, s = w.Spot(lat, lon, f.T); double a = Fall.Round(p, s, n); if (a > Math.PI) a -= 2 * Math.PI; return a * w.Radius; }
            double Left(Soared f) { V3 p = f.R.Unit, s = w.Spot(lat, lon, f.T); return (Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(s, n)))) - Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(p, n))))) * w.Radius; }
            foreach (double pass in Fall.Passes(w, orbit, lat, lon, t0 + fly, wait))
            {
                if (tried++ >= 4 || quit != null && quit()) break;
                double t = Math.Max(t0, pass - fly), tilt = 0; Soared f = Try(t, 0); if (f == null) continue; double a = Along(f), miss = double.MaxValue; Soared kept = f; double keptT = t, keptTilt = 0;
                for (int k = 0; k < 14; k++)
                {
                    double l = Left(f), m = Math.Sqrt(a * a + l * l); if (m < miss) { miss = m; kept = f; keptT = t; keptTilt = tilt; } if (m < 2500) break;
                    t += 0.9 * a / rate; if (t < t0) t += orbit.Period; if (Math.Abs(l) > 4000 && k > 1) tilt = Math.Max(-20, Math.Min(20, tilt + Math.Max(-3, Math.Min(3, l / 25000))));
                    f = Try(t, tilt); if (f == null) break; a = Along(f);
                }
                V3 u = Fall.Level(orbit, keptT, low, keptTilt, out V3 r); var burn = new Push { At = w, When = keptT, Before = orbit, After = new Conic(w.Mu, r, u, keptT) }; double cost = miss / 10 + burn.Size + (keptT - t0) / 3600 * 2;
                if (cost < cheapest) { cheapest = cost; best = new Drop { Burn = burn, Lands = kept.T, Miss = miss, Gs = kept.Gs, Speed = kept.Speed, Tilt = keptTilt, Low = low }; }
                if (miss < 6000 && Math.Abs(keptTilt) < 3) break;
            }
            return best;
        }

        // (how deep the way that is burned for would go, as a share of the air's height, and how much of the lift points up on it: the cheapest first. A shallow one soaks what is inside; a steep one is over sooner and gets the skin hotter, less so the more of its lift points up)
        internal static readonly double[][] Steeps = { new[] { 0.42, Law.Share }, new[] { 0.42, 0.45 }, new[] { 0.0, 0.45 }, new[] { -0.5, 0.45 }, new[] { -0.5, 0.72 }, new[] { -1.0, 0.6 }, new[] { -1.0, 0.8 }, new[] { -1.5, 0.72 }, new[] { -2.0, 0.72 }, new[] { -2.0, 0.85 }, new[] { -3.0, 0.85 }, new[] { -4.5, 0.85 } };
        /// <summary>What no part may get past on the way down, as a share of what it stands.</summary>
        public const double Warm = 0.88;

        /// <summary>The same, on a way that no part gets too hot on: the cheapest of them, or else the coolest that it can burn for (has: metres a second).</summary>
        public static Drop Cool(World w, Conic orbit, AirTable air, Law law, HeatTable heat, double lat, double lon, double energy, double t0, double wait, double has, Func<bool> quit = null)
        {
            Drop best = null;
            foreach (double[] steep in Steeps)
            {
                if (quit != null && quit()) break; Drop d = Into(w, orbit, air, law, lat, lon, w.Radius + steep[0] * w.Air, energy, t0, wait, quit, steep[1]); if (d == null || best != null && d.Burn.Size > has) continue;
                d.Burn.After.At(d.Burn.When, out V3 r, out V3 v); var way = new List<double[]>(); Fly(w, air, law, r, v, d.Burn.When, lat, lon, steep[1], 0, energy, 0, 0, way); d.Share = steep[1]; d.Heat = heat.Most(way, d.Burn.When - t0, out d.Hottest, out d.Skin);
                if (best == null || d.Heat < best.Heat - 0.01) best = d; if (d.Heat <= Warm) break;
            }
            return best;
        }
    }
}
