using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>
    /// The way over the ground from one place to another, for wheels or for a boat: looked for square by square on a grid laid along the
    /// straight line between the two, always on from where the way there and the rest of it are shortest together (A*). A slope costs way
    /// by how steep it is, one too steep is never crossed, and neither is water (or land, for a boat). Each height has to be worked out by
    /// the game, so only those are asked for that the search comes by, a few thousandths of a second at a time.
    /// </summary>
    public sealed class Trail
    {
        /// <summary>What it found: places from the start to the end, latitude and longitude; none while it looks, or when there is no way.</summary>
        public List<double[]> Way; public bool Done;
        /// <summary>How long the way is, metres, and the steepest piece of it (metres up for each one along).</summary>
        public double Long, Steep; public int Asked;
        readonly Strip line; readonly double cell, steep, lat1, lon1; readonly bool wet; readonly Func<double, double, double> high; readonly bool sea; readonly IEnumerator<int> goes;
        readonly Dictionary<long, float> heights = new Dictionary<long, float>();
        const double Off = 1e9;

        /// <param name="steep">The steepest it can go, metres up for each one along.</param>
        /// <param name="wet">A boat: water at least so deep, and never land.</param>
        /// <param name="high">The ground's height over the sea at a place, the bottom's under water.</param>
        public Trail(double round, double lat0, double lon0, double lat1, double lon1, double steep, bool sea, bool wet, Func<double, double, double> high, double least = 40, int across = 150)
        {
            this.steep = steep; this.sea = sea; this.wet = wet; this.high = high; this.lat1 = lat1; this.lon1 = lon1; Strip.Toward(round, lat0, lon0, lat1, lon1, out double far);
            cell = Math.Max(least, far / across); line = far < 1 ? Strip.From(round, lat0, lon0, 0, 100, (a, b) => 0) : new Strip(round, lat0, lon0, 0, lat1, lon1, 0); goes = Look().GetEnumerator();
        }
        /// <summary>Goes on for so many thousandths of a second; true: it is done.</summary>
        public bool Step(double ms)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!Done && clock.Elapsed.TotalMilliseconds < ms) if (!goes.MoveNext()) Done = true;
            return Done;
        }

        /// <summary>The height at a place told in half squares along the line and to its right.</summary>
        double High(int x2, int y2)
        {
            long key = ((long)x2 << 32) ^ (uint)y2; if (heights.TryGetValue(key, out float h)) return h;
            line.Spot(x2 * 0.5 * cell, y2 * 0.5 * cell, out double la, out double lo); h = (float)high(la, lo); Asked++; heights[key] = h; return h;
        }

        /// <summary>What it costs to go from one square to the next, metres; over 1e8: it can't be done.</summary>
        double Cost(int x0, int y0, int x1, int y1)
        {
            double far = cell * Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)), a = High(2 * x0, 2 * y0), m = High(x0 + x1, y0 + y1), b = High(2 * x1, 2 * y1);
            if (wet) { double deep = -Math.Max(a, Math.Max(m, b)); return deep < 3 ? Off : far * (1 + 6 / deep); }
            if (sea && Math.Min(a, Math.Min(m, b)) < 0.7) return Off;
            // (along the way, on both halves of it; and across, felt by the squares on either side)
            double s = Math.Max(Math.Abs(m - a), Math.Abs(b - m)) / (0.5 * far); if (s > steep) return Off; double q = s / steep; return far * (1 + 2.5 * q * q);
        }

        IEnumerable<int> Look()
        {
            int gx = (int)Math.Round(line.Long / cell), wide = (int)Math.Max(12, gx * 0.6 + 8); var from = new Dictionary<long, long>(); var cost = new Dictionary<long, double>(); var shut = new HashSet<long>(); var open = new Heap();
            long Key(int x, int y) => ((long)x << 32) ^ (uint)y; double Left(int x, int y) => cell * Math.Sqrt((x - gx) * (x - gx) + y * y);
            cost[Key(0, 0)] = 0; open.Push(Left(0, 0), Key(0, 0)); bool there = false; int n = 0;
            while (open.Count > 0)
            {
                long k = open.Pop(); if (!shut.Add(k)) continue; int x = (int)(k >> 32), y = (int)(uint)k; if (x == gx && y == 0) { there = true; break; } if (shut.Count > 60000) break;
                double c0 = cost[k];
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (dx == 0 && dy == 0) continue; int xn = x + dx, yn = y + dy; if (xn < -wide || xn > gx + wide || Math.Abs(yn) > wide) continue; long kn = Key(xn, yn); if (shut.Contains(kn)) continue;
                        double c = Cost(x, y, xn, yn); if ((++n & 7) == 0) yield return 0;
                        // (off the square it stands on and onto the last one it always may: the start and the end are given)
                        if (c >= 1e8) { if (!(x == 0 && y == 0 && Math.Max(Math.Abs(xn), Math.Abs(yn)) == 1 || xn == gx && yn == 0)) continue; if (!wet && sea && High(2 * xn, 2 * yn) < 0.7) continue; c = 12 * cell; }
                        c += c0; if (cost.TryGetValue(kn, out double had) && had <= c) continue; cost[kn] = c; from[kn] = k; open.Push(c + Left(xn, yn), kn);
                    }
            }
            if (!there) yield break;
            var way = new List<int[]>(); for (long k = Key(gx, 0); ;) { way.Add(new[] { (int)(k >> 32), (int)(uint)k }); if (!from.TryGetValue(k, out k)) break; } way.Reverse();
            // drawn straight wherever a straight piece does as well as the corners
            var few = new List<int[]> { way[0] }; int at = 0;
            while (at < way.Count - 1)
            {
                int to = at + 1; for (int j = Math.Min(way.Count - 1, at + 24); j > at + 1; j--) { if (Straight(way[at], way[j], way, at, j)) { to = j; break; } yield return 0; }
                few.Add(way[to]); at = to;
            }
            var found = new List<double[]>(); Long = Steep = 0; for (int i = 0; i < few.Count; i++) { line.Spot(few[i][0] * cell, few[i][1] * cell, out double la, out double lo); if (i == few.Count - 1) { la = lat1; lo = lon1; } found.Add(new[] { la, lo }); if (i > 0) { double d = cell * Math.Sqrt(Math.Pow(few[i][0] - few[i - 1][0], 2) + Math.Pow(few[i][1] - few[i - 1][1], 2)); Long += d; } }
            for (int i = 1; i < way.Count; i++) { double d = cell * Math.Sqrt(Math.Pow(way[i][0] - way[i - 1][0], 2) + Math.Pow(way[i][1] - way[i - 1][1], 2)); Steep = Math.Max(Steep, Math.Abs(High(2 * way[i][0], 2 * way[i][1]) - High(2 * way[i - 1][0], 2 * way[i - 1][1])) / d); }
            Way = found;
        }

        /// <summary>Whether a straight piece between two squares costs no more than the way found between them.</summary>
        bool Straight(int[] a, int[] b, List<int[]> way, int i, int j)
        {
            double had = 0; for (int k = i; k < j; k++) had += Math.Min(1e7, Cost(way[k][0], way[k][1], way[k + 1][0], way[k + 1][1]));
            double dx = b[0] - a[0], dy = b[1] - a[1], far = Math.Sqrt(dx * dx + dy * dy), sum = 0; int n = (int)Math.Ceiling(far * 2); double last = double.NaN;
            for (int k = 0; k <= n; k++)
            {
                double x = a[0] + dx * k / n, y = a[1] + dy * k / n; line.Spot(x * cell, y * cell, out double la, out double lo); double h = high(la, lo); Asked++; if (wet ? h > -3 : sea && h < 0.7) return false;
                if (k > 0) { double d = far * cell / n; if (wet) sum += d; else { double s = Math.Abs(h - last) / d; if (s > steep) return false; double q = s / steep; sum += d * (1 + 2.5 * q * q); } } last = h;
            }
            return sum <= had * 1.02 + 1;
        }

        sealed class Heap
        {
            double[] key = new double[256]; long[] of = new long[256]; public int Count;
            public void Push(double k, long v)
            {
                if (Count == key.Length) { Array.Resize(ref key, 2 * Count); Array.Resize(ref of, 2 * Count); } int i = Count++;
                while (i > 0) { int p = (i - 1) / 2; if (key[p] <= k) break; key[i] = key[p]; of[i] = of[p]; i = p; } key[i] = k; of[i] = v;
            }
            public long Pop()
            {
                long top = of[0]; double k = key[--Count]; long v = of[Count]; int i = 0;
                while (true) { int c = 2 * i + 1; if (c >= Count) break; if (c + 1 < Count && key[c + 1] < key[c]) c++; if (key[c] >= k) break; key[i] = key[c]; of[i] = of[c]; i = c; }
                key[i] = k; of[i] = v; return top;
            }
        }
    }
}
