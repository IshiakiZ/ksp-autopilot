using System;

namespace AutopilotMod
{
    /// <summary>What a craft's engines give by height and speed, as numbers: the ones that breathe air, and the others.</summary>
    public sealed class PushTable
    {
        /// <summary>Heights a kilometre apart, speeds a tenth of sound's apart.</summary>
        public const int Highs = 46, Machs = 71;
        /// <summary>The breathing ones at full throttle: kN, and tonnes of fuel a second.</summary>
        public readonly double[,] Jet = new double[Highs, Machs], Burn = new double[Highs, Machs];
        /// <summary>The others: kN by height, and tonnes a second.</summary>
        public readonly double[] Rocket = new double[Highs]; public double Flow;

        static double Look(double[,] t, double high, double mach)
        {
            double x = Math.Max(0, Math.Min(Highs - 1.0001, high / 1000)), y = Math.Max(0, Math.Min(Machs - 1.0001, mach * 10)); int i = (int)x, j = (int)y; x -= i; y -= j;
            return (t[i, j] * (1 - y) + t[i, j + 1] * y) * (1 - x) + (t[i + 1, j] * (1 - y) + t[i + 1, j + 1] * y) * x;
        }
        public double Jets(double high, double mach) => high > (Highs - 1) * 1000 ? 0 : Look(Jet, high, mach);
        public double Burns(double high, double mach) => high > (Highs - 1) * 1000 ? 0 : Look(Burn, high, mach);
        public double Rockets(double high) { double x = Math.Max(0, Math.Min(Highs - 1.0001, high / 1000)); int i = (int)x; x -= i; return Rocket[i] * (1 - x) + Rocket[i + 1] * x; }
    }

    /// <summary>A way up on the rockets as it came out on paper.</summary>
    public sealed class Risen
    {
        /// <summary>What is left in the tanks once the orbit is round, metres a second (under 0: so much is missing).</summary>
        public double Left = double.NegativeInfinity;
        /// <summary>The high point it came to, metres; seconds of burning; the most the flow pressed, kPa.</summary>
        public double Top, Burns, Press; public bool There;
        /// <summary>The nose over level and over the flow at the very beginning, degrees.</summary>
        public double Pitch, Angle;
    }

    /// <summary>
    /// The way up of a craft with wings, on paper. On its jets: for all the height and speed it has gathered, the height at which it gathers
    /// more the fastest. On its rockets: the nose over level by a line that falls with time, the one that leaves the most fuel in orbit.
    /// </summary>
    public static class Ascent
    {
        const double Deg = 180 / Math.PI;

        /// <summary>The best height for so much energy (height, and what the speed is worth in height): where the push over the drag, times the speed, is greatest; the one near where it is now, unless another is clearly better.</summary>
        /// <param name="press">The most the flow may press, kPa.</param>
        /// <param name="gains">How fast it gathers energy there: metres of height a second.</param>
        public static bool Best(World w, AirTable air, WingTable wing, PushTable push, double mass, double energy, double now, double press, double floor, double widest, out double high, out double gains)
        {
            high = double.NaN; gains = double.NegativeInfinity; double near = double.NaN, nears = double.NegativeInfinity;
            for (double h = floor; h < Math.Min(energy - 40, 40000); h += 250)
            {
                double k = Power(w, air, wing, push, mass, energy, h, press, widest); if (double.IsNaN(k)) continue;
                if (k > gains) { gains = k; high = h; } if (Math.Abs(h - now) < 1500 && k > nears) { nears = k; near = h; }
            }
            if (double.IsNaN(high)) return false; if (!double.IsNaN(near) && nears > 0 && nears > 0.88 * gains) { high = near; gains = nears; }
            return true;
        }

        /// <summary>How fast it gathers energy at a height with so much energy, m/s; not a number: it can't be flown so.</summary>
        public static double Power(World w, AirTable air, WingTable wing, PushTable push, double mass, double energy, double h, double press, double widest)
        {
            double r = w.Radius + h, g = w.Mu / (r * r), v = Math.Sqrt(Math.Max(0, 2 * g * (energy - h))), thick = air.Density(h), mach = v / air.Sound(h), q = 0.0005 * thick * v * v; if (q > press || q <= 0) return double.NaN;
            double over = v + w.Spin * r, lift = mass * Math.Max(0.05 * g, g - over * over / r), a = wing.Angle(mach, lift / q, widest); if (double.IsNaN(a)) return double.NaN;
            return (push.Jets(h, mach) * Math.Cos(a / Deg) - q * wing.Dragged(mach, a, thick * v)) * v / (mass * g);
        }

        /// <summary>On its rockets from where it is, till its high point is at the height wanted: the nose over level by tan = rise - falls x seconds, as far out of the flow as it can be held.</summary>
        public static Risen Fly(World w, AirTable air, WingTable wing, PushTable push, V3 r, V3 v, double t, double mass, double fuel, double height, double rise, double falls)
        {
            var u = new Risen(); double mu = w.Mu, burned = 0, dt = 1, t0 = t, isp = push.Flow > 0 ? push.Rockets(45000) / push.Flow : 0, goal = w.Radius + height; if (push.Flow <= 0) return u; V3 spin = World.Axis * w.Spin, n = V3.Cross(r, v).Unit; bool first = true;
            V3 Pull(V3 p, V3 s, double m, double when, bool lit)
            {
                double d = p.Size, h = d - w.Radius; V3 up = p / d, a = up * (-mu / (d * d)), flow = s - V3.Cross(spin, p); double fast = flow.Size; air.At(h, p, when, out double thick, out double hears); double q = 0.0005 * thick * fast * fast, mach = fast / Math.Max(1, hears);
                V3 on = V3.Cross(n, up); double pitch = Math.Atan(rise - falls * (when - t0)), path = Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(flow, up) / Math.Max(1, fast)))), out1 = pitch - path;
                // (no further out of the flow than it can be held, nor than its wings like)
                double most = q > 0.05 ? Math.Min(wing.Widest(mach, wing.Holds / q, 24) - 1, 8 + 40 / Math.Max(1, q)) / Deg : 1.2; most = Math.Max(0.03, most); out1 = Math.Max(-0.6 * most, Math.Min(most, out1)); pitch = path + out1;
                if (first) { u.Pitch = pitch * Deg; u.Angle = out1 * Deg; first = false; }
                if (lit) a = a + (on * Math.Cos(pitch) + up * Math.Sin(pitch)) * ((push.Rockets(h) + push.Jets(h, mach) * 0.7) / m);
                if (q > 1e-6) { V3 along = flow / fast, top = V3.Cross(along, n).Unit; if (V3.Dot(top, up) < 0) top = top * -1; double deg = out1 * Deg; a = a - along * (q * wing.Dragged(mach, deg, thick * fast) / m) + top * (q * WingTable.At(wing.Lift, mach, deg) / m); if (q > u.Press) u.Press = q; }
                return a;
            }
            for (int i = 0; i < 900; i++)
            {
                double d = r.Size, e = V3.Dot(v, v) / 2 - mu / d, sma = -mu / (2 * e), h2 = V3.Cross(r, v).Size2, ecc = Math.Sqrt(Math.Max(0, 1 - h2 / (mu * sma))), ap = e < 0 ? sma * (1 + ecc) : double.MaxValue; u.Top = ap - w.Radius;
                if (ap >= goal) { u.There = true; double va = Math.Sqrt(Math.Max(0, mu * (2 / ap - 1 / sma))), round = Math.Sqrt(mu / ap), left = Math.Max(0, fuel - burned), can = isp * Math.Log(mass / Math.Max(1e-6, mass - left)), loss = d < w.Radius + w.Air ? 25 : 0; u.Left = can - (round - va) - loss; break; }
                if (d < w.Radius + 200 || V3.Dot(r, v) < 0 && i > 60 && d < w.Radius + 12000) { u.Left = -9000 + ap / 1e5; break; }
                if (burned >= fuel) { u.Left = -400 - (goal - ap) / 40 - (Math.Sqrt(mu / goal) - Math.Sqrt(2 * mu / d - mu / Math.Max(1, sma))); break; }
                double step = Math.Min(dt, Math.Max(0.02, (fuel - burned) / push.Flow)); V3 a1 = Pull(r, v, mass, t, true), rm = r + v * (0.5 * step), vm = v + a1 * (0.5 * step), a2 = Pull(rm, vm, mass - 0.5 * step * push.Flow, t + 0.5 * step, true);
                r += vm * step; v += a2 * step; t += step; burned += step * push.Flow; mass -= step * push.Flow; u.Burns = t - t0;
            }
            return u;
        }

        /// <summary>The line of the nose that leaves the most: looked for all over at first, then round the one it had.</summary>
        public static Risen Find(World w, AirTable air, WingTable wing, PushTable push, V3 r, V3 v, double t, double mass, double fuel, double height, ref double rise, ref double falls)
        {
            Risen best = null; double r0 = rise, f0 = falls; bool fresh = double.IsNaN(rise); double x = rise, y = falls;
            void Try(double a, double b) { Risen u = Fly(w, air, wing, push, r, v, t, mass, fuel, height, a, b); if (best == null || u.Left > best.Left) { best = u; x = a; y = b; } }
            if (fresh) { foreach (double p in new[] { 6.0, 12, 18, 25, 33, 42, 55 }) foreach (double s in new[] { 60.0, 110, 170, 260, 500, 1500 }) { double a = Math.Tan(p / Deg); Try(a, a / s); } }
            else Try(r0, f0);
            double da = fresh ? 0.08 : 0.03, db = fresh ? 0.0012 : 0.0004;
            for (int n = 0; n < (fresh ? 7 : 3); n++) { double a = x, b = y, was = best.Left; Try(a + da, b); Try(a - da, b); Try(a, b + db); Try(a, b - db); Try(a + da, b + db); Try(a - da, b - db); if (best.Left <= was + 0.01) { da *= 0.5; db *= 0.5; } }
            rise = x; falls = y; return best;
        }
    }
}
