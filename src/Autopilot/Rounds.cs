using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>The burns within one world's pull, in plain numbers: one orbit made into another, and two craft brought together.</summary>
    public static class Rounds
    {
        /// <summary>A burn at a place that leaves the craft flying level, with the other end of its orbit at a given distance.</summary>
        public sealed class Turn
        {
            public string What; public double When, Other, Size;
            /// <summary>The swing of the orbit after it (one long).</summary>
            public V3 Plane;
        }

        /// <summary>The speed for that at a place: level, in the plane, so fast that the other end lies there.</summary>
        public static V3 Level(double mu, V3 r, V3 plane, double other) => V3.Cross(plane, r).Unit * Astro.SpeedBetween(mu, r.Size, Math.Max(other, 1));

        /// <summary>When a path next crosses the plane of another swing, at the crossing that costs least to turn at (waiting counted).</summary>
        public static double Crossing(Conic path, V3 plane, double after, out double size)
        {
            V3 h = path.H.Unit, line = V3.Cross(h, plane); size = 0;
            double angle = V3.Angle(h, plane);
            if (line.Size < 1e-9 || double.IsInfinity(path.Period)) return after;
            line = line.Unit;
            double best = double.MaxValue, when = after;
            foreach (double side in new[] { 1.0, -1.0 })
            {
                // (the angle from its low point to the crossing, then the time it takes)
                V3 to = line * side; double nu = Math.Atan2(V3.Dot(V3.Cross(path.Low, to), h), V3.Dot(path.Low, to));
                double big = 2 * Math.Atan2(Math.Sqrt(1 - path.E) * Math.Sin(nu / 2), Math.Sqrt(1 + path.E) * Math.Cos(nu / 2));
                double t = path.PeT + (big - path.E * Math.Sin(big)) / (2 * Math.PI) * path.Period;
                t += Math.Ceiling((after - t) / path.Period) * path.Period;
                double across = path.H.Size / path.PlaceAt(t).Size, cost = 2 * across * Math.Sin(angle / 2);
                double score = cost + (t - after) / path.Period * 4;
                if (score < best) { best = score; when = t; size = cost; }
            }
            return when;
        }

        /// <summary>
        /// The next burn on the way from one closed orbit to another (lowest and highest distance, and a plane where one is wanted);
        /// none when it is near enough. The plane is turned where the craft is slowest; the heights are set in the order that costs less.
        /// </summary>
        /// <param name="worth">What a second saved is worth in speed: on a round of eighteen days a few metres a second are not worth waiting for its other end.</param>
        public static Turn Next(World w, Conic now, double low, double high, V3? plane, double after, double near, double nearTilt = 0.6, double worth = 0.3 / 21600)
        {
            double mu = w.Mu; V3 h = now.H.Unit;
            double P = now.Period;
            if (plane.HasValue && V3.Angle(h, plane.Value) * 180 / Math.PI > nearTilt)
            {
                double t = Crossing(now, plane.Value, after, out double size);
                V3 r = now.PlaceAt(t); V3 v = now.SpeedAt(t);
                double turning = V3.Angle(h, plane.Value) * 180 / Math.PI;
                // (a great turn far down costs more than going up for it: the high point first raised, where that pays)
                double far = Math.Min(0.8 * w.Reach, 12 * now.PeR), fast = now.SpeedAtRadius(now.PeR);
                if (turning > 40 && now.ApR < 0.7 * far)
                {
                    double up = Astro.SpeedBetween(mu, now.PeR, far) - fast, there = Astro.SpeedBetween(mu, far, now.PeR), by = 2 * up + 2 * there * Math.Sin(turning * Math.PI / 360);
                    if (by < 0.9 * size)
                    {
                        // (raised at the crossing, so that the high point stands over the other crossing)
                        return new Turn { What = "Going up to turn", When = t, Other = far, Plane = h, Size = Math.Abs(Astro.SpeedBetween(mu, r.Size, far) - v.Size) };
                    }
                }
                double across = v.Off(r.Unit).Size, climb = V3.Dot(v, r.Unit);
                // (keeps its shape: the speed along the ground turned, the climb left)
                double other = r.Size * r.Size * across * across / (2 * mu * r.Size - r.Size * r.Size * v.Size2) * r.Size;
                return new Turn { What = "Turning the orbit", When = t, Other = double.NaN, Plane = plane.Value, Size = size };
            }
            double a = now.PeR, b = now.ApR;
            if (Math.Abs(a - low) < near && Math.Abs(b - high) < near) return null;
            double tLow = now.NextLow(after), tHigh = now.NextHigh(after);
            Turn best = null; double least = double.MaxValue;
            void Try(double t, double r, double first, double second)
            {
                // from distance r (an end of the orbit) the other end moved to first; there, this end moved to second
                if (Math.Min(r, first) < w.Clear || Math.Max(r, first) > 0.95 * w.Reach) return;
                // (what it still climbs or falls there has to go too: nothing at an end, but not nothing beside it)
                now.At(t, out V3 there, out V3 fast); double one = (Level(mu, there, h, first) - fast).Size, two = Math.Abs(Astro.SpeedBetween(mu, first, second) - Astro.SpeedBetween(mu, first, r));
                double score = one + two + (t - after) * (1.5 / P + 6 * worth);
                if (one < 0.02) return;
                if (score < least) { least = score; best = new Turn { What = Math.Abs(second - r) < near || two < 0.5 ? "Setting the orbit" : "Changing the orbit", When = t, Other = first, Plane = h, Size = one }; }
            }
            double ra = now.PlaceAt(tLow).Size, rb = now.PlaceAt(tHigh).Size;
            Try(tLow, ra, high, low); Try(tLow, ra, low, high);
            Try(tHigh, rb, low, high); Try(tHigh, rb, high, low);
            // (an orbit as good as round has its ends anywhere: why wait. But with one end right already the other is set from that one,
            // and from nowhere else: burns at once, wherever it was, went on for ever)
            if (now.E < 0.004 && Math.Abs(a - low) >= near && Math.Abs(b - high) >= near && Math.Abs(a - high) >= near && Math.Abs(b - low) >= near) { double r = now.PlaceAt(after).Size; Try(after, r, high, low); Try(after, r, low, high); }
            return best;
        }

        // ---------------------------------------------------------------- two craft

        /// <summary>The next time two paths come nearest, and how near.</summary>
        public static double Nearest(Conic a, Conic b, double from, double to, out double when)
        {
            int n = (int)Math.Max(60, Math.Min(2000, (to - from) / Math.Min(a.Period, b.Period) * 90));
            when = Ways.Scan(t => (a.PlaceAt(t) - b.PlaceAt(t)).Size, from, to, n, 45);
            return (a.PlaceAt(when) - b.PlaceAt(when)).Size;
        }

        /// <summary>On the way to another craft: the burn at a time after which the two are at one place at another. <paramref name="stop"/>: how fast they then pass.</summary>
        public static Push Toward(World w, Conic path, Conic them, double at, double there, out double stop)
        {
            stop = 0; if (!(there > at) || there - at > 0.95 * path.Period) return null;
            V3 r = path.PlaceAt(at), to = them.PlaceAt(there);
            if (!Astro.Lambert(w.Mu, r, to, there - at, Astro.LongWay(r, to, path.H), out V3 go, out V3 come)) return null;
            stop = (come - them.SpeedAt(there)).Size;
            return new Push { At = w, When = at, Before = path, After = new Conic(w.Mu, r, go, at), Toward = to, ThereAt = there };
        }

        /// <summary>
        /// The same where the way has still to be turned into the other's plane: when best to do it, and when to be there. Begins from
        /// the times planned; what is planned from the middle of a world it leaves is a little off once it is out of its reach.
        /// </summary>
        public static bool Turning(World w, Conic path, Conic them, double now, ref double at, ref double there)
        {
            double left = there - now, a0 = Math.Max(at, now + 100), b0 = there, soon = now + 100;
            double Cost(double[] x) { if (x[0] < soon || x[1] < x[0] + 0.02 * left) return 1e9; Push p = Toward(w, path, them, x[0], x[1], out double stop); return p == null ? 1e9 : p.Size + stop; }
            double[] best = null; double least = 1e9;
            foreach (double share in new[] { 0.0, 0.12, 0.3, 0.45, 0.6, 0.75 })
            {
                double[] x = Astro.Least(Cost, new[] { share == 0 ? a0 : now + share * left, b0 }, new[] { 0.05 * left, 0.02 * left }, 120, 1e-6); double c = Cost(x);
                if (c < least) { least = c; best = x; }
            }
            if (best == null || least >= 1e9) return false;
            at = best[0]; there = best[1]; return true;
        }

        /// <summary>
        /// How to come to another craft: straight over by Lambert's way, or once to eight times round an orbit a little quicker or
        /// slower than its, back to where the burn was as it comes by, whichever is the cheapest with waiting counted.
        /// </summary>
        /// <param name="there">When the two are together.</param>
        /// <param name="since">Not before this: the other is on that path only from then on.</param>
        public static Push ToMeet(World w, Conic mine, Conic other, double after, double worth, out double there, out double stop, double since = 0)
        {
            there = after; stop = 0;
            double P = mine.Period, Q = other.Period, floor = Math.Min(w.Clear + 3000, Math.Min(mine.PeR, other.PeR));
            double best = double.MaxValue; Push push = null; double bestThere = after, bestStop = 0;
            void Take(double when, V3 v1, double t2, double size, double end)
            {
                double score = size + end + (t2 - after) * worth + (when - after) / Math.Max(P, 1) * 0.5;
                if (score >= best || t2 < since) return;
                V3 r = mine.PlaceAt(when);
                var c = new Conic(w.Mu, r, v1, when);
                if (c.PeR < floor || c.ApR > 0.95 * w.Reach) return;
                best = score; bestThere = t2; bestStop = end; push = new Push { At = w, When = when, Before = mine, After = c, Toward = other.PlaceAt(t2), ThereAt = t2 };
            }
            // straight over
            double span = Math.Min(Ways.Again(mine, other), 14 * Math.Max(P, Q));
            // (never down into the air or the hills on the way)
            double Leave(double t, V3 dv) { mine.At(t, out V3 r, out V3 v); double under = floor - Ways.LowOf(w.Mu, r, v + dv); return dv.Size + (under > 0 ? 3000 + under * 0.1 : 0); }
            Way way = Ways.Find(mine, other, after, span, (int)Math.Max(40, Math.Min(300, span / Math.Min(P, Q) * 26)), Leave, dv => dv.Size, worth, 6000, 0.35, 1.7, null, false, since);
            if (way != null) Take(way.Leaves, way.Start, way.There, way.Out, way.In);
            // round and round, at the ends of the orbit or soon
            foreach (double when in new[] { after, mine.NextLow(after), mine.NextHigh(after) })
            {
                mine.At(when, out V3 r, out V3 v);
                V3 n = mine.H.Unit, u = r.Unit, along = V3.Cross(n, u);
                // (where on its path the other craft passes nearest this place: how long until it does)
                for (int m = 0; m <= 9; m++)
                {
                    double lo = when + Math.Max(0.4 * Math.Min(P, Q), (m - 0.5) * Q), hi = when + (m + 0.5) * Q;
                    if (hi <= lo) continue;
                    double meets = Ways.Scan(t => (other.PlaceAt(t) - r).Size, lo, hi, 40, 40);
                    V3 at = other.PlaceAt(meets);
                    if ((at - r).Size > 0.15 * r.Size) continue;
                    for (int k = Math.Max(1, m - 1); k <= Math.Min(8, m + 1); k++)
                    {
                        // (k rounds in that time, then the place itself, a little off this one, met exactly)
                        double T = (meets - when) / k, a = Math.Pow(w.Mu * (T / (2 * Math.PI)) * (T / (2 * Math.PI)), 1.0 / 3), v2 = w.Mu * (2 / r.Size - 1 / a);
                        if (v2 <= 0) continue;
                        V3 go = along * Math.Sqrt(v2) * Math.Sqrt(Math.Max(0, 1 - Math.Pow(V3.Dot(v.Unit, u), 2))) + u * (Math.Sqrt(v2) * V3.Dot(v.Unit, u));
                        double[] Miss(V3 q) { var c = new Conic(w.Mu, r, q, when); if (c.Alpha <= 0) return null; V3 d = c.PlaceAt(meets) - at; return new[] { d.X, d.Y, d.Z }; }
                        Ways.Nudge(Miss, ref go, 0.02, 30, new[] { 50.0, 50.0, 50.0 }, 12);
                        var path = new Conic(w.Mu, r, go, when);
                        if (path.Alpha <= 0 || (path.PlaceAt(meets) - at).Size > 5000) continue;
                        Take(when, go, meets, (go - v).Size, (path.SpeedAt(meets) - other.SpeedAt(meets)).Size);
                    }
                }
            }
            there = bestThere; stop = bestStop;
            return push;
        }

        // ---------------------------------------------------------------- when to launch

        /// <summary>
        /// When the ground at a spot next turns through a plane (its swing given), within some time: launched then, the craft goes up in it.
        /// Where it never does, when it comes nearest. <paramref name="off"/>: how far off the plane it then is, degrees.
        /// </summary>
        public static double Under(World w, double lat, double lon, V3 plane, double from, double within, out double off)
        {
            double day = Math.Abs(w.Day), span = day > 0 ? Math.Min(within, day * 1.02) : 0;
            double Off(double t) => Math.Abs(Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(w.Spot(lat, lon, t), plane)))));
            if (span <= 0) { off = Off(from) * 180 / Math.PI; return from; }
            double best = double.MaxValue, when = from; int n = 360;
            for (int i = 0; i <= n; i++) { double t = from + span * i / n, o = Off(t) + 1e-3 * i / n; if (o < best) { best = o; when = t; } }
            when = Ways.Golden(Off, Math.Max(from, when - span / n), when + span / n, 40);
            // (the first of the day's two crossings, when it is as good)
            for (int i = 0; i < n; i++)
            {
                double t = from + span * i / n, u = t + span / n;
                double a = V3.Dot(w.Spot(lat, lon, t), plane), b = V3.Dot(w.Spot(lat, lon, u), plane);
                if (a * b <= 0) { double at = Ways.Golden(Off, t, u, 40); if (Off(at) < Off(when) + 0.002) { when = at; break; } }
            }
            off = Off(when) * 180 / Math.PI;
            return when;
        }

        /// <summary>
        /// When to launch, within some time, and into which plane, for an orbit that holds a given way out (the direction left over after
        /// the burn that leaves): the launch most nearly eastward, whose push the ground's own turning helps most.
        /// </summary>
        public static double Holding(World w, double lat, double lon, V3 way, double from, double to, out V3 plane)
        {
            V3 s = way.Unit; double best = double.NegativeInfinity, when = from; plane = World.Axis;
            int n = to > from ? 480 : 0;
            for (int i = 0; i <= n; i++)
            {
                double t = n == 0 ? from : from + (to - from) * i / n; V3 up = w.Spot(lat, lon, t), h = V3.Cross(up, s);
                if (h.Size < 0.02) continue;
                h = h.Unit; if (h.Z * (w.Day < 0 ? -1 : 1) < 0) h = -h;
                double good = h.Z * (w.Day < 0 ? -1 : 1) + 1e-4 * i / Math.Max(1, n);
                if (good > best) { best = good; when = t; plane = h; }
            }
            return when;
        }
    }
}
