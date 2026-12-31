using System;

namespace AutopilotMod
{
    /// <summary>An arc from one place of a world to another: how long it flies, what it asks at both ends (m/s over the ground there), and how high over the spot it ends.</summary>
    public sealed class Arc { public double Time, Out, In, High; public double All => Out + In; }

    /// <summary>One leap over a world without air, on paper.</summary>
    public static class Leap
    {
        public static V3 Moves(World w, V3 r) => V3.Cross(World.Axis * w.Spin, r);
        /// <summary>The spot at a time, so high over the middle of the world, among the still stars.</summary>
        public static V3 Spot(World w, double lat, double lon, double high, double t) => w.Spot(lat, lon, t) * high;

        /// <summary>The cheapest arc from a place to another that clears what lies between; none: there is none worth it.</summary>
        /// <param name="acc">What its engines give, m/s for each second.</param>
        public static Arc Find(World w, double lat0, double lon0, double lat1, double lon1, double t, double acc, Func<double, double, double> ground)
        {
            double h0 = ground(lat0, lon0), h1 = ground(lat1, lon1), far = w.Apart(lat0, lon0, lat1, lon1), g = w.Gravity, first = Math.Sqrt(2 * far / g); Arc best = null; double cheapest = double.MaxValue;
            for (double k = 0.55; k < 3.2; k *= 1.09)
            {
                double T = k * first, high = 400; V3 r0 = Spot(w, lat0, lon0, w.Radius + h0 + 40, t), go = new V3(0, 0, 0), come = go, r1 = go; bool ok = false;
                for (int n = 0; n < 2; n++)
                {
                    r1 = Spot(w, lat1, lon1, w.Radius + h1 + high, t + T); ok = Astro.Lambert(w.Mu, r0, r1, T, false, out go, out come); if (!ok) break;
                    double fast = (come - Moves(w, r1)).Size; high = 400 + 0.6 * g * Math.Pow(fast / Math.Max(0.1, 0.72 * acc), 2);
                }
                if (!ok) continue; double cost = (go - Moves(w, r0)).Size, stop = (come - Moves(w, r1)).Size, all = 1.06 * cost + 1.12 * stop + 0.12 * g * T * 0.1; if (all >= cheapest) continue;
                // (clear of the hills all the way: by a little near its ends, by some hundred metres between them)
                var c = new Conic(w.Mu, r0, go, t); bool clear = true;
                for (int i = 1; i < 48 && clear; i++) { double s = T * i / 48, want = Math.Min(350, 15 + 6 * Math.Min(s, T - s)); V3 p = c.PlaceAt(t + s); if (p.Size > w.Radius + w.Hills + 400) continue; w.Under(p, t + s, out double la, out double lo); if (p.Size - w.Radius - ground(la, lo) < want) clear = false; }
                if (!clear) continue; cheapest = all; best = new Arc { Time = T, Out = cost, In = stop, High = high };
            }
            return best;
        }

        /// <summary>The push that brings it onto the arc: what is missing of the speed the arc asks for here and now, and the way to push for it (with a push of so much for each second); false: no arc goes there from here.</summary>
        public static bool Steer(World w, V3 r, V3 u, double t, V3 spot, double over, double acc, out V3 aim, out double left)
        {
            aim = u; left = 0; if (!Astro.Lambert(w.Mu, r, spot, over - t, false, out V3 need, out _)) return false;
            // (how what is missing changes by itself while nothing pushes: the push makes up for that part and spends the rest on what is missing)
            const double dt = 0.5; V3 miss = need - u, f = r * (-w.Mu / Math.Pow(r.Size, 3)), r2 = r + u * dt + f * (0.5 * dt * dt), u2 = u + f * dt, drifts = Astro.Lambert(w.Mu, r2, spot, over - t - dt, false, out V3 need2, out _) ? (need2 - u2 - miss) / dt : new V3(0, 0, 0);
            left = miss.Size; if (left < 1e-6) return true; V3 to = miss / left, across = drifts.Off(to); double rest = acc * acc - across.Size2; aim = (rest > 0 ? across + to * Math.Sqrt(rest) : miss).Unit; return true;
        }
    }
}
