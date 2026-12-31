using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>One way from here to there under the world both go round: when to leave, when it is there, and what it costs.</summary>
    public sealed class Way
    {
        /// <summary>Leaves, is there, and burns once on the way (not a number: it does not), in the game's seconds.</summary>
        public double Leaves, There, MidAt = double.NaN;
        /// <summary>The speed to have at the start and the one it comes with, both against the world in the middle.</summary>
        public V3 Start, Come;
        /// <summary>The speed left over against what it starts from, and against what it comes to.</summary>
        public V3 Left, Meets;
        /// <summary>Where the first burn sends it (the target's place then, or that place laid down into the plane it starts in).</summary>
        public V3 To;
        /// <summary>Metres a second: to leave, on the way, to stop there.</summary>
        public double Out, Mid, In;
        public double Score = double.MaxValue;
        public double Cost => Out + Mid + In;
        public bool HasMid => !double.IsNaN(MidAt);
    }

    /// <summary>What is wanted of the pass by the world it comes to.</summary>
    public struct Aim
    {
        /// <summary>The lowest distance from its middle.</summary>
        public double Low;
        /// <summary>The tilt of the path against its equator, degrees (not a number: whichever side is nearest); past its north or its south.</summary>
        public double Tilt;
        public int Side;
        public Aim(double low, double tilt = double.NaN, int side = 1) { Low = low; Tilt = tilt; Side = side; }
    }

    /// <summary>A burn told as numbers: when (its middle), the path before and after, and what is left over if it leaves a world.</summary>
    public sealed class Push
    {
        public World At;
        public double When;
        public Conic Before, After;
        /// <summary>For a burn that leaves: the speed to have left over, against the world it leaves (steered by while burning).</summary>
        public V3? Left;
        /// <summary>Where that is to be left over: this far from the world's middle, at the edge of its reach (0: far away).</summary>
        public double Edge;
        /// <summary>For a burn toward a place at a time: that place, round the same world, and the time.</summary>
        public V3? Toward;
        public double ThereAt;
        public V3 Change { get { return After.SpeedAt(When) - Before.SpeedAt(When); } }
        public double Size => Change.Size;
    }

    /// <summary>The planning of a trip in plain numbers, no game in it: it runs on any thread, and is tested by itself.</summary>
    public static class Ways
    {
        /// <summary>What a second of an engine's specific push stands for (m/s²).</summary>
        public const double G0 = 9.80665;
        /// <summary>(Who listens to how the sums go: the tests.)</summary>
        public static Action<string> Talk;

        // ---------------------------------------------------------------- what things cost

        /// <summary>The speed at a lowest distance with so much left over far away.</summary>
        public static double Lowest(World w, double fast, double low) => Math.Sqrt(fast * fast + 2 * w.Mu / low);
        /// <summary>Between a pass with so much left over and an orbit from <paramref name="low"/> to <paramref name="high"/>: to leave it, or to stop into it.</summary>
        public static double Between(World w, double fast, double low, double high) => Math.Abs(Lowest(w, fast, low) - Astro.SpeedBetween(w.Mu, low, high));

        // ---------------------------------------------------------------- when to go

        /// <summary>
        /// The best way from one path to another round the same world: every time of leaving in a span and every time under way tried
        /// on a coarse grid (Lambert's problem at each), the best places of the grid then followed down to their lowest point. Where
        /// the two planes differ, a way that stays in the first plane and turns into the other on the way is tried as well.
        /// </summary>
        /// <param name="leave">What the start costs, from the time and the speed over that of the start.</param>
        /// <param name="stop">What the end costs, from the speed over that of the target.</param>
        /// <param name="worth">What a second sooner is worth, m/s.</param>
        /// <param name="budget">Ways that cost more are only taken where there is none cheaper.</param>
        /// <param name="mids">Whether a burn on the way, for the other plane, may be part of it.</param>
        /// <param name="since">Not there before this, nor after <paramref name="till"/>: the other is on that path only so long.</param>
        public static Way Find(Conic from, Conic to, double t0, double span, int steps, Func<double, V3, double> leave, Func<V3, double> stop, double worth, double budget = double.MaxValue,
                               double shortest = 0.3, double longest = 1.9, Func<bool> quit = null, bool mids = true, double since = double.NegativeInfinity, double till = double.PositiveInfinity)
        {
            double half = Half(from, to);
            const int Tof = 30;
            var at = new Way[steps + 1, Tof + 1];
            double lo = Math.Log(shortest), hi = Math.Log(longest);
            Func<double, double, Way> make = (t1, logTof) => { double tof = half * Math.Exp(logTof); return t1 + tof < since || t1 + tof > till ? null : Try(from, to, t1, tof, leave, stop, worth, budget, t0, mids); };
            for (int i = 0; i <= steps; i++)
            {
                if (quit != null && quit()) return null;
                for (int k = 0; k <= Tof; k++) at[i, k] = make(t0 + span * i / Math.Max(1, steps), lo + (hi - lo) * k / Tof);
            }
            var lows = new List<int[]>();
            for (int i = 0; i <= steps; i++)
                for (int k = 0; k <= Tof; k++)
                {
                    if (at[i, k] == null) continue;
                    bool low = true;
                    for (int a = -1; a <= 1 && low; a++)
                        for (int b = -1; b <= 1; b++)
                        {
                            int x = i + a, y = k + b;
                            if ((a == 0 && b == 0) || x < 0 || y < 0 || x > steps || y > Tof || at[x, y] == null) continue;
                            if (at[x, y].Score < at[i, k].Score) { low = false; break; }
                        }
                    if (low) lows.Add(new[] { i, k });
                }
            lows.Sort((p, q) => at[p[0], p[1]].Score.CompareTo(at[q[0], q[1]].Score));
            Way best = null;
            for (int n = 0; n < Math.Min(4, lows.Count); n++)
            {
                if (quit != null && quit()) return null;
                Way w = at[lows[n][0], lows[n][1]];
                double[] p = Astro.Least(x => { Way y = make(x[0], x[1]); return y == null ? double.MaxValue : y.Score; }, new[] { w.Leaves, lo + (hi - lo) * lows[n][1] / Tof },
                                         new[] { span / Math.Max(1, steps) * 0.4, (hi - lo) / Tof * 0.4 }, 120, 1e-9);
                Way f = make(p[0], p[1]);
                if (f == null || f.Score > w.Score) f = w;
                if (best == null || f.Score < best.Score) best = f;
            }
            return best;
        }

        /// <summary>Half the time once round an ellipse that touches both paths: about how long the cheapest way takes.</summary>
        public static double Half(Conic from, Conic to)
        {
            double a = from.Alpha > 0 ? 1 / from.Alpha : from.PeR, b = to.Alpha > 0 ? 1 / to.Alpha : to.PeR, m = 0.5 * (a + b);
            return Math.PI * Math.Sqrt(m * m * m / from.Mu);
        }

        /// <summary>How long until two paths stand to each other as they do now.</summary>
        public static double Again(Conic a, Conic b)
        {
            if (double.IsInfinity(a.Period) || double.IsInfinity(b.Period)) return 10 * Math.Min(a.Period, b.Period);
            double d = Math.Abs(1 / a.Period - 1 / b.Period);
            return d < 1e-12 ? 20 * a.Period : Math.Min(1 / d, 20 * Math.Max(a.Period, b.Period));
        }

        static readonly double[] MidShares = { 0.25, 0.4, 0.55, 0.7, 0.85 };

        static Way Try(Conic from, Conic to, double t1, double tof, Func<double, V3, double> leave, Func<V3, double> stop, double worth, double budget, double t0, bool mids)
        {
            double mu = from.Mu, t2 = t1 + tof;
            if (!(tof > 0)) return null;
            from.At(t1, out V3 r1, out V3 u1);
            to.At(t2, out V3 r2, out V3 u2);
            V3 round = V3.Cross(r1, u1), n = round.Unit;
            Way best = null;
            double early = t1 < t0 ? 1 + (t0 - t1) : 0;
            void Take(V3 v1, V3 v2, V3 aim, double mid, double midAt)
            {
                var w = new Way { Leaves = t1, There = t2, Start = v1, Come = v2, Left = v1 - u1, Meets = v2 - u2, To = aim, Mid = mid, MidAt = midAt };
                w.Out = leave(t1, w.Left); w.In = stop(w.Meets);
                double cost = w.Cost;
                w.Score = cost + worth * (t2 - t0) + early * 1000 + (cost > budget ? 20 * (cost - budget) + 5000 : 0);
                if (double.IsNaN(w.Score)) return;
                if (best == null || w.Score < best.Score) best = w;
            }
            if (Astro.Lambert(mu, r1, r2, tof, Astro.LongWay(r1, r2, round), out V3 a1, out V3 a2)) Take(a1, a2, r2, 0, double.NaN);
            double off = V3.Dot(r2, n) / r2.Size;
            if (mids && Math.Abs(off) > 0.0015 && Math.Abs(off) < 0.85)
            {
                V3 flat = r2.Off(n).Unit * r2.Size;
                if (Astro.Lambert(mu, r1, flat, tof, Astro.LongWay(r1, flat, round), out V3 p1, out _))
                {
                    var path = new Conic(mu, r1, p1, t1);
                    foreach (double share in MidShares)
                    {
                        double tm = t1 + share * tof;
                        path.At(tm, out V3 rm, out V3 vm);
                        if (Astro.Lambert(mu, rm, r2, t2 - tm, Astro.LongWay(rm, r2, round), out V3 m1, out V3 m2)) Take(p1, m2, flat, (m1 - vm).Size, tm);
                    }
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- away from a world

        /// <summary>
        /// The place on an orbit where the least push leaves the world with a given speed and direction left over, between two times.
        /// False: from none of them can it be done without going through the ground.
        /// </summary>
        public static bool LeaveFrom(World at, Conic orbit, Func<double, V3> left, double t0, double t1, out double when, out V3 need, out double cost)
        {
            double floor = at.Clear;
            double C(double t)
            {
                orbit.At(t, out V3 r, out V3 v);
                V3 w = Astro.LeaveWith(at.Mu, r, left(t));
                if (!w.Good) return double.MaxValue;
                if (V3.Dot(r, w) < 0 && new Conic(at.Mu, r, w, t).PeR < floor) return double.MaxValue;
                return (w - v).Size;
            }
            double turn = double.IsInfinity(orbit.Period) ? t1 - t0 : orbit.Period;
            int n = (int)Math.Max(24, Math.Min(6000, Math.Ceiling((t1 - t0) / turn * 72)));
            double step = (t1 - t0) / n; when = t0; cost = double.MaxValue;
            for (int i = 0; i <= n; i++) { double t = t0 + i * step, c = C(t); if (c < cost) { cost = c; when = t; } }
            need = new V3();
            if (cost >= double.MaxValue) return false;
            double a = Math.Max(t0, when - step), b = Math.Min(t1, when + step);
            when = Golden(C, a, b, 50); cost = C(when);
            orbit.At(when, out V3 r2, out _);
            need = Astro.LeaveWith(at.Mu, r2, left(when));
            return cost < double.MaxValue;
        }

        /// <summary>What it costs to leave a world out of one orbit with a given speed left over, wherever on the round that is cheapest: the orbit's plane counts.</summary>
        public static Func<V3, double> OutOf(World at, Conic orbit, int places = 40)
        {
            var r = new V3[places]; var v = new V3[places];
            double turn = double.IsInfinity(orbit.Period) ? 3600 : orbit.Period;
            for (int i = 0; i < places; i++) orbit.At(orbit.T0 + turn * i / places, out r[i], out v[i]);
            double floor = Math.Min(at.Clear, orbit.PeR);
            return left =>
            {
                if (left.Size2 < 1) return Between(at, 0, orbit.PeR, Math.Min(orbit.ApR, at.Reach));
                double best = double.MaxValue, before = 0, after = 0; int on = -1;
                double Of(V3 p, V3 u) { V3 w = Astro.LeaveWith(at.Mu, p, left); if (!w.Good || V3.Dot(p, w) < 0 && LowOf(at.Mu, p, w) < floor * 0.999) return 1e9; return (w - u).Size; }
                double C(int i) => Of(r[i], v[i]);
                for (int i = 0; i < places; i++) { double c = C(i); if (c < best) { best = c; on = i; } }
                if (on < 0 || best >= 1e9) return 1e9;
                // (between the places looked at: tried where a curve through the three has its low point. The curve's own height there is not to be
                // trusted: beside a place far dearer than the other it lay under what leaving costs at all)
                before = C((on + places - 1) % places); after = C((on + 1) % places);
                double bend = before - 2 * best + after;
                if (!(bend > 1e-9)) return best;
                orbit.At(orbit.T0 + turn * (on + Math.Max(-0.5, Math.Min(0.5, 0.5 * (before - after) / bend))) / places, out V3 p1, out V3 u1);
                return Math.Min(best, Of(p1, u1));
            };
        }

        /// <summary>The lowest distance of the path through a place with a speed.</summary>
        public static double LowOf(double mu, V3 r, V3 v)
        {
            V3 h = V3.Cross(r, v); double p = h.Size2 / mu, e2 = 1 + h.Size2 / mu * (v.Size2 - 2 * mu / r.Size) / mu;
            return p / (1 + Math.Sqrt(Math.Max(0, e2)));
        }

        /// <summary>
        /// What must be left over out of the lowest of a row of worlds (a moon, its planet ...) at a time, for a given speed to be left
        /// over out of the highest: from the moon's place the planet is left as from any other place near it.
        /// </summary>
        public static V3 LeftBelow(IList<World> chain, V3 top, double t)
        {
            V3 left = top;
            for (int i = chain.Count - 1; i > 0; i--)
            {
                chain[i - 1].At(t, out V3 r, out V3 v);
                left = Astro.LeaveWith(chain[i].Mu, r, left) - v;
            }
            return left;
        }

        /// <summary>The worlds from the one circled up to the one right under <paramref name="over"/>.</summary>
        public static List<World> Chain(World at, World over) { var c = new List<World>(); for (World w = at; w != null && w != over; w = w.Over) c.Add(w); return c; }

        /// <summary>
        /// The burn that leaves an orbit for a place under a world further up: the speed left over is corrected until the drift out of
        /// every world on the way, followed exactly, runs to the place at the time.
        /// </summary>
        /// <param name="target">Where to be at <paramref name="there"/>, round <paramref name="over"/>.</param>
        public static Push Leave(World at, Conic orbit, World over, Way way, V3 target, double there, double earliest)
        {
            // (a moon that stands in the way out bends it: gone round by leaving some rounds sooner or later)
            Push first = null;
            List<World> chain = Chain(at, over);
            for (int k = 0; k < 13; k++)
            {
                double shift = double.IsInfinity(orbit.Period) ? 0 : (k + 1) / 2 * (k % 2 == 1 ? orbit.Period : -orbit.Period);
                if (k > 0 && (shift == 0 || way.Leaves + shift < earliest)) continue;
                Push p = LeaveAt(at, orbit, over, way, target, there, earliest, shift);
                if (p == null) continue;
                List<Stretch> path = Drift.From(at, p.After.R0, p.After.V0, p.When, there, chain.Count + 5);
                int past = path.FindIndex(s => s.At == over);
                bool free = past == chain.Count;
                if (free) return p;
                if (first == null || past >= 0 && p.Size < first.Size) first = p;
            }
            return first;
        }

        /// <summary>What the path after a burn has left over: far away, or at the edge of the world's reach where far away it would be next to nothing.</summary>
        static void Over(Push p)
        {
            Conic c = p.After; double at = p.At.Reach; p.Left = null; p.Edge = 0;
            if (c.Alpha < 0 && c.Left * c.Left > 6 * p.At.Mu / at) { p.Left = Astro.GoesOff(c); return; }
            double t = c.WhenAt(at, true, p.When); if (double.IsNaN(t)) return;
            // (there may be two ways out with that: only if it is this one)
            V3 left = c.SpeedAt(t); if ((Astro.LeaveWith(p.At.Mu, c.R0, left, at) - c.V0).Size < 0.3) { p.Left = left; p.Edge = at; }
        }

        static Push LeaveAt(World at, Conic orbit, World over, Way way, V3 target, double there, double earliest, double shift)
        {
            Push p = LeaveFast(at, orbit, over, way, target, there, earliest, shift, out double off); double cost = p == null ? double.MaxValue : p.Size + off, creeps = 0;
            if (p != null) { List<World> chain = Chain(at, over); Stretch last = Drift.From(at, p.After.R0, p.After.V0, p.When, there, chain.Count + 5).Find(s => s.At == over); creeps = last == null ? 1e4 : Creeps(chain, last); }
            return cost > way.Out + 25 || creeps > 0 ? LeaveSlow(at, orbit, over, way, target, there, earliest, shift, cost + creeps) ?? p : p;
        }

        /// <summary>What a way out is marked down by for coming to the edge so slowly that a burn a hair short would not get there: from a moon, whose pull makes more of an error, sooner.</summary>
        static double Creeps(List<World> chain, Stretch last)
        {
            chain[chain.Count - 1].At(last.From, out V3 r, out V3 v); double spare = V3.Dot(last.Path.V0 - v, (last.Path.R0 - r).Unit), keeps = chain.Count == 1 ? 45 : 70; return spare < keeps ? 10 * (keeps - spare) : 0;
        }

        /// <summary>
        /// A way out so slow that what comes out at the edge of the world's reach has little to do with the push that began it: the
        /// cheapest of that push and the putting right out there together. Nothing where it is no cheaper than <paramref name="cost"/>.
        /// </summary>
        static Push LeaveSlow(World at, Conic orbit, World over, Way way, V3 target, double there, double earliest, double shift, double cost)
        {
            List<World> chain = Chain(at, over); World highest = chain[chain.Count - 1]; if (chain.Count > 2 || double.IsInfinity(orbit.Period)) return null;
            V3 n = orbit.H.Unit; int rounds = chain.Count == 1 ? 1 : 24; double month = chain.Count == 1 ? orbit.Period : at.Path.Period, begins = Math.Max(earliest, way.Leaves + shift - 0.5 * month);
            // (when, and the push: along the way it goes, up, and to the side)
            V3 After(double[] x, out V3 r) { orbit.At(x[0], out r, out V3 u); V3 f = u.Unit; return u + f * x[1] + V3.Cross(f, n) * x[2] + n * x[3]; }
            double Cost(double[] x)
            {
                if (x[0] < earliest) return 1e7;
                V3 w = After(x, out V3 r); double size = Math.Sqrt(x[1] * x[1] + x[2] * x[2] + x[3] * x[3]);
                if (size < 1) return 1e7; var c = new Conic(at.Mu, r, w, x[0]); if (c.PeR < at.Clear && V3.Dot(r, w) < 0) return 1e7;
                if (c.ApR < at.Reach) return 1e6 + 1e5 * (1 - c.ApR / at.Reach);
                Stretch last = Drift.From(at, r, w, x[0], there, chain.Count + 5).Find(s => s.At == over);
                if (last == null || !Astro.Lambert(over.Mu, last.Path.R0, target, there - last.From, Astro.LongWay(last.Path.R0, target, highest.Path.H), out V3 v, out _)) return 1e6;
                return size + (v - last.Path.V0).Size + Creeps(chain, last);
            }
            var tries = new List<KeyValuePair<double, double[]>>();
            for (int k = 0; k < rounds; k++)
                for (int i = 0; i < 24; i++)
                    foreach (double slow in new[] { 40.0, 1.0 })
                    {
                        double t = begins + month * k / rounds + orbit.Period * i / 24, comes = Math.Max(slow, 1.1 * way.Left.Size); orbit.At(t, out V3 r, out V3 u); double size = r.Size, up2 = 2 * at.Mu * (1 / size - 1 / at.Reach);
                        if (chain.Count == 2) { at.At(t, out V3 m, out V3 vm); comes = Math.Max(0, Math.Sqrt(comes * comes + 2 * highest.Mu * (1 / m.Size - 1 / highest.Reach)) - vm.Size); }
                        var x = new[] { t, Math.Sqrt(comes * comes + up2) - u.Size, 0, 0 }; double c = Cost(x); if (c < 1e6) tries.Add(new KeyValuePair<double, double[]>(c, x));
                    }
            tries.Sort((a, b) => a.Key.CompareTo(b.Key)); double[] best = null;
            for (int k = 0; k < Math.Min(3, tries.Count); k++)
            {
                double[] x = Astro.Least(Cost, tries[k].Value, new[] { orbit.Period / 40, 3, 3, 3 }, 260, 1e-6); double c = Cost(x);
                if (c < cost - 1) { cost = c; best = x; }
            }
            Talk?.Invoke("leave slow: " + tries.Count + " tries, " + (best == null ? "none cheaper" : best[1].ToString("F1") + " " + best[2].ToString("F1") + " " + best[3].ToString("F1") + " m/s, with the putting right " + cost.ToString("F1") ));
            if (best == null) return null;
            V3 go = After(best, out V3 from); var push = new Push { At = at, When = best[0], Before = orbit, After = new Conic(at.Mu, from, go, best[0]) }; Over(push); return push;
        }

        static Push LeaveFast(World at, Conic orbit, World over, Way way, V3 target, double there, double earliest, double shift, out double off)
        {
            List<World> chain = Chain(at, over); off = 0;
            World highest = chain[chain.Count - 1];
            V3 top = way.Left;
            // (from a planet's orbit the best place comes once a round; from a moon's, once in the moon's month as well)
            double span = chain.Count > 1 ? 0.5 * chain[0].Path.Period + orbit.Period : 0.75 * orbit.Period;
            if (double.IsInfinity(span) || double.IsNaN(span)) span = 3600;
            double from = Math.Max(earliest, way.Leaves + shift - span), to = Math.Max(from + Math.Min(span, orbit.Period), way.Leaves + shift + span);
            Push best = null;
            double bestMiss = double.MaxValue;
            for (int n = 0; n < 14; n++)
            {
                V3 want = top;
                if (!LeaveFrom(at, orbit, t => LeftBelow(chain, want, t), from, to, out double when, out V3 need, out _)) return best;
                orbit.At(when, out V3 r, out _);
                List<Stretch> path = Drift.From(at, r, need, when, there, chain.Count + 5);
                Stretch last = path.Find(s => s.At == over);
                if (last == null) return best;
                if (!Astro.Lambert(over.Mu, last.Path.R0, target, there - last.From, Astro.LongWay(last.Path.R0, target, highest.Path.H), out V3 v, out _)) return best;
                V3 miss = v - last.Path.V0;
                Talk?.Invoke("leave " + n + ": at " + (when / 3600).ToString("F2") + " h, off by " + miss.Size.ToString("F1") + " m/s, burn " + (need - orbit.SpeedAt(when)).Size.ToString("F1") + ", out at " + (last.From / 3600).ToString("F1") + " h");
                if (miss.Size < bestMiss)
                {
                    off = bestMiss = miss.Size;
                    best = new Push { At = at, When = when, Before = orbit, After = new Conic(at.Mu, r, need, when), Left = LeftBelow(chain, want, when) };
                }
                if (miss.Size < 0.02) break;
                top += miss * (miss.Size > 200 ? 200 / miss.Size : 1);
                // (once near, the moment stays put: only the direction and size are still to be settled)
                if (miss.Size < 20) { from = Math.Max(earliest, when - 0.1 * orbit.Period); to = when + 0.1 * orbit.Period; }
                // (where a pull reaches so far that getting out takes days, moving the aim by the miss runs in circles: below)
                if (n > 3 && miss.Size > 0.5 * bestMiss) break;
            }
            if (bestMiss < 0.05) { off = 0; return best; }
            // the moment held, the burn's three parts are settled by how the way out answers to each; then the moment moved to where that is cheapest
            V3 found = best.After.V0; double bestCost = double.MaxValue; Push exact = null;
            double Settled(double t)
            {
                orbit.At(t, out V3 r, out V3 now);
                V3 q = exact == null ? found : exact.Left.HasValue ? Astro.LeaveWith(at.Mu, r, exact.Left.Value, exact.Edge) : V3.Turned(exact.After.V0, orbit.H.Unit, Math.Atan2(V3.Dot(V3.Cross(exact.After.R0, r), orbit.H.Unit), V3.Dot(exact.After.R0, r)));
                double[] Miss(V3 w)
                {
                    Stretch last = Drift.From(at, r, w, t, there, chain.Count + 5).Find(x => x.At == over);
                    if (last == null || !Astro.Lambert(over.Mu, last.Path.R0, target, there - last.From, Astro.LongWay(last.Path.R0, target, highest.Path.H), out V3 v, out _)) return null;
                    v -= last.Path.V0;
                    return new[] { v.X, v.Y, v.Z };
                }
                if (!Nudge(Miss, ref q, 0.05, 80, new[] { 0.02, 0.02, 0.02 }, 25)) return double.MaxValue;
                double cost = (q - now).Size;
                if (cost < bestCost) { bestCost = cost; var after = new Conic(at.Mu, r, q, t); exact = new Push { At = at, When = t, Before = orbit, After = after }; Over(exact); }
                return cost;
            }
            if (Settled(best.When) < double.MaxValue) { double mid = best.When; Golden(Settled, Math.Max(earliest, mid - 0.12 * orbit.Period), mid + 0.12 * orbit.Period, 12); }
            Talk?.Invoke("leave settled: " + (exact == null ? "no" : exact.Size.ToString("F1") + " m/s at " + (exact.When / 3600).ToString("F2") + " h") + ", was off by " + bestMiss.ToString("F1"));
            if (exact != null) off = 0;
            return exact ?? best;
        }

        /// <summary>
        /// From an orbit round a moon back to the world it goes round, to pass that at a given lowest distance: thrown back along the
        /// moon's way, so that where the moon is becomes the high point. The least burn of the next orbits, made exact by following it out.
        /// </summary>
        /// <param name="inward">Speed toward the middle of the world above to leave with, m/s: it comes there sooner (later where under 0), for little more.</param>
        /// <param name="aside">Speed out of the plane the moon keeps to: it comes down further north or south.</param>
        public static Push Up(World at, Conic orbit, double other, double t0, double span, double inward = 0, double aside = 0)
        {
            World over = at.Over;
            V3 Left(double t, double to)
            {
                at.At(t, out V3 r, out V3 v);
                V3 round = V3.Cross(r, v).Unit, ahead = V3.Cross(round, r.Unit);
                if (inward == 0 && aside == 0) return ahead * Astro.SpeedBetween(over.Mu, r.Size, to) - v;
                double k = r.Size / to, along2 = (2 * over.Mu * (1 / to - 1 / r.Size) + inward * inward) / (k * k - 1);
                return ahead * Math.Sqrt(Math.Max(0, along2 - aside * aside)) + round * aside - r.Unit * inward - v;
            }
            double aim = other, wasAim = double.NaN, wasGot = 0;
            Push best = null;
            double bestMiss = double.MaxValue, from = t0, till = t0 + span;
            for (int n = 0; n < 16; n++)
            {
                double a = aim;
                if (!LeaveFrom(at, orbit, t => Left(t, a), from, till, out double when, out V3 need, out _)) return best;
                orbit.At(when, out V3 r, out _);
                Stretch last = Drift.From(at, r, need, when, when + 40 * at.Path.Period, 2).Find(s => s.At == over);
                if (last == null) return best;
                double got = other <= at.Path.PeR ? last.Path.PeR : last.Path.ApR, miss = other - got;
                if (Math.Abs(miss) < bestMiss) { bestMiss = Math.Abs(miss); best = new Push { At = at, When = when, Before = orbit, After = new Conic(at.Mu, r, need, when), Left = Left(when, a) }; }
                if (Math.Abs(miss) < 50 || double.IsInfinity(got)) break;
                // (how much the height answers to the aim, from the last two tries)
                double slope = double.IsNaN(wasAim) || Math.Abs(a - wasAim) < 1 ? 1 : (got - wasGot) / (a - wasAim);
                if (!(slope > 0.15 && slope < 12)) slope = slope >= 12 ? 12 : 1;
                wasAim = a; wasGot = got;
                aim = Math.Max(0.004 * at.Path.PeR, aim + miss / slope);
                from = Math.Max(t0, when - 0.1 * orbit.Period); till = when + 0.1 * orbit.Period;
            }
            return best;
        }

        // ---------------------------------------------------------------- to a world

        /// <summary>
        /// From a path round a world to one of its moons (or from one planet's neighbourhood to the next, once out of the first): the
        /// speed to have at a place so as to pass the target as wanted, and the time it does. The aim is moved until the drift, followed
        /// into the target's reach, passes as it should.
        /// </summary>
        public static bool Reach(World over, V3 r, double t, World target, double there, Aim aim, V3 round, out V3 v, out V3 off, out Stretch pass, V3 start = new V3())
        {
            v = new V3(); off = start; pass = null;
            double bestMiss = double.MaxValue;
            V3 bestV = v, bestOff = off; Stretch bestPass = null;
            for (int n = 0; n < 16; n++)
            {
                target.At(there, out V3 at, out _);
                V3 to = at + off;
                if (!Astro.Lambert(over.Mu, r, to, there - t, Astro.LongWay(r, to, round), out V3 w, out _)) break;
                Stretch s = Pass(over, r, w, t, target, there);
                if (s == null)
                {
                    // (gone by outside its reach: halfway back to its middle)
                    if (off.Size < 1) break;
                    off = off * 0.5;
                    continue;
                }
                V3 b = Astro.PassAt(target.Mu, s.Path.R0, s.Path.V0, out V3 along, out double fast, out double edge);
                V3 miss = Wanted(target, aim, along, fast, b, edge) - b; if (!miss.Good) break;
                if (miss.Size < bestMiss) { bestMiss = miss.Size; bestV = w; bestOff = off; bestPass = s; }
                if (miss.Size < 1 + 2e-5 * target.Radius) break;
                off += miss;
            }
            // (where that does not settle it, as with a moon whose pull reaches a third of the way: the speed itself, by how the pass answers to it)
            if (bestPass != null && bestMiss > 0.002 * aim.Low + 200)
            {
                V3 w = bestV; double fine = 5 + 1e-4 * target.Radius;
                if (Nudge(q => Misses(over, r, q, t, target, there, aim, false), ref w, 0.02, 60, new[] { fine, fine }, 24)) { Stretch s = Pass(over, r, w, t, target, there); if (s != null) { bestV = w; bestPass = s; bestMiss = 0; } }
            }
            v = bestV; off = bestOff; pass = bestPass;
            return bestPass != null && bestMiss < 0.05 * aim.Low + 1000;
        }

        /// <summary>Leaving a place with a speed: by how much the pass misses what is wanted (its lowest distance; with a tilt or a time wanted, where it crosses the plane, and when). Nothing where it does not come by.</summary>
        static double[] Misses(World over, V3 r, V3 q, double when, World target, double there, Aim aim, bool holdTime)
        {
            Stretch s = Pass(over, r, q, when, target, there); if (s == null) return null;
            V3 b = Astro.PassAt(target.Mu, s.Path.R0, s.Path.V0, out V3 along, out double fast, out double edge);
            if (double.IsNaN(aim.Tilt) && !holdTime) return new[] { s.Path.PeR - aim.Low };
            V3 miss = b - Wanted(target, aim, along, fast, b, edge), one = V3.Cross(World.Axis, along).Unit, two = V3.Cross(along, one); if (!miss.Good) return null;
            return holdTime ? new[] { V3.Dot(miss, one), V3.Dot(miss, two), (s.Path.PeT - there) * fast } : new[] { V3.Dot(miss, one), V3.Dot(miss, two) };
        }

        /// <summary>Where the way in should cross the plane through the target's middle for the pass that is wanted.</summary>
        public static V3 Wanted(World target, Aim aim, V3 along, double fast, V3 now, double edge = double.PositiveInfinity)
        {
            if (!double.IsNaN(aim.Tilt)) return Astro.PassFor(target.Mu, along, fast, aim.Low, World.Axis, aim.Tilt, aim.Side, edge);
            double far = aim.Low * Math.Sqrt(Math.Max(0, 1 + 2 * target.Mu * (1 / aim.Low - 1 / edge) / (fast * fast)));
            return (now.Size > 1 ? now.Unit : V3.Cross(World.Axis, along).Unit) * far;
        }

        /// <summary>The stretch of a drift within a target's reach (none: it does not come there by a while after <paramref name="there"/>).</summary>
        public static Stretch Pass(World over, V3 r, V3 v, double t, World target, double there)
        {
            List<Stretch> all = Drift.From(over, r, v, t, there + 0.3 * (there - t) + target.Reach / 100, 6);
            return all.Find(s => s.At == target);
        }

        /// <summary>
        /// The least change of speed at a place that makes a number of misses nothing: each miss's slope measured by small changes of
        /// the three parts of the speed, the shortest change that takes all of them away made, a few times over.
        /// </summary>
        public static bool Nudge(Func<V3, double[]> miss, ref V3 v, double little, double most, double[] close, int turns = 10)
        {
            V3 start = v, now = v;
            double[] m = miss(now);
            if (m == null) return false;
            for (int n = 0; n < turns; n++)
            {
                if (Near(m, close)) { v = now; return true; }
                var rows = new V3[m.Length];
                for (int axis = 0; axis < 3; axis++)
                {
                    V3 step = axis == 0 ? new V3(little, 0, 0) : axis == 1 ? new V3(0, little, 0) : new V3(0, 0, little);
                    double[] a = miss(now + step), b = miss(now - step);
                    if (a == null || b == null) return false;
                    for (int i = 0; i < m.Length; i++)
                    {
                        double slope = (a[i] - b[i]) / (2 * little);
                        if (axis == 0) rows[i].X = slope; else if (axis == 1) rows[i].Y = slope; else rows[i].Z = slope;
                    }
                }
                if (!Shortest(rows, m, out V3 change)) return false;
                if (change.Size > most) change = change.Unit * most;
                double[] next = null;
                V3 to = now;
                for (int half = 0; half < 6; half++)
                {
                    to = now - change;
                    next = miss(to);
                    if (next != null && Sum(next, close) < Sum(m, close)) break;
                    change = change * 0.5; next = null;
                }
                if (next == null) break;
                now = to; m = next;
                if ((now - start).Size > 20 * most) return false;
            }
            v = now;
            return Near(m, close, 5);
        }

        static bool Near(double[] m, double[] close, double times = 1) { for (int i = 0; i < m.Length; i++) if (Math.Abs(m[i]) > close[i] * times) return false; return true; }
        static double Sum(double[] m, double[] close) { double s = 0; for (int i = 0; i < m.Length; i++) s += m[i] * m[i] / (close[i] * close[i]); return s; }

        /// <summary>The shortest vector whose products with the rows are the numbers on the right (one to three of them).</summary>
        static bool Shortest(V3[] rows, double[] right, out V3 x)
        {
            x = new V3();
            int n = rows.Length;
            if (n == 1) { double s = rows[0].Size2; if (s < 1e-300) return false; x = rows[0] * (right[0] / s); return true; }
            if (n == 2)
            {
                double a = rows[0].Size2, b = V3.Dot(rows[0], rows[1]), c = rows[1].Size2, det = a * c - b * b;
                if (Math.Abs(det) < 1e-12 * a * c) return false;
                x = rows[0] * ((right[0] * c - right[1] * b) / det) + rows[1] * ((right[1] * a - right[0] * b) / det);
                return x.Good;
            }
            // (three rows: the table turned over, its columns the parts)
            return Astro.Solve(new V3(rows[0].X, rows[1].X, rows[2].X), new V3(rows[0].Y, rows[1].Y, rows[2].Y), new V3(rows[0].Z, rows[1].Z, rows[2].Z), new V3(right[0], right[1], right[2]), out x);
        }

        /// <summary>
        /// On the way to a target: the least burn at <paramref name="when"/> that makes the pass what is wanted. The time of getting
        /// there is left free unless it is held.
        /// </summary>
        public static Push Correct(World over, Conic path, double when, World target, double there, Aim aim, bool holdTime = false)
        {
            path.At(when, out V3 r, out V3 v);
            V3 round = path.H;
            // first guess: what it does now, if that comes by; else straight for it, at the best time near the one planned
            V3 w = v;
            Stretch now = Pass(over, r, v, when, target, there);
            if (now == null)
            {
                double Cost(double t2) { target.At(t2, out V3 at, out _); return Astro.Lambert(over.Mu, r, at, t2 - when, Astro.LongWay(r, at, round), out V3 q, out _) ? (q - v).Size : double.MaxValue; }
                double left = there - when, best = holdTime ? there : Scan(Cost, when + 0.7 * left, when + 1.4 * left, 60);
                there = best;
                if (!Reach(over, r, when, target, there, aim, round, out w, out _, out now)) return null;
            }
            double fine = 5 + 1e-4 * target.Radius;
            if (!Nudge(q => Misses(over, r, q, when, target, there, aim, holdTime), ref w, 0.02, 200, new[] { fine, fine, fine * 5 }, 14)) { if (now == null) return null; }
            return new Push { At = over, When = when, Before = path, After = new Conic(over.Mu, r, w, when) };
        }

        /// <summary>Within the reach of the world it has come to: the least burn that makes the lowest distance (and the tilt, where one is wanted) right.</summary>
        public static Push Trim(World at, Conic path, double when, Aim aim)
        {
            path.At(when, out V3 r, out V3 v);
            double[] Miss(V3 q)
            {
                V3 b = Astro.PassAt(at.Mu, r, q, out V3 along, out double fast, out double edge);
                if (double.IsNaN(aim.Tilt)) return new[] { new Conic(at.Mu, r, q, when).PeR - aim.Low };
                V3 miss = b - Wanted(at, aim, along, fast, b, edge), one = V3.Cross(World.Axis, along).Unit, two = V3.Cross(along, one);
                return new[] { V3.Dot(miss, one), V3.Dot(miss, two) };
            }
            V3 w = v;
            Nudge(Miss, ref w, 0.02, 100, new[] { 20.0, 20.0 }, 14);
            return new Push { At = at, When = when, Before = path, After = new Conic(at.Mu, r, w, when) };
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>The place of the least value between two bounds, for a function with one dip there.</summary>
        public static double Golden(Func<double, double> f, double a, double b, int turns)
        {
            const double G = 0.6180339887498949;
            double c = b - G * (b - a), d = a + G * (b - a), fc = f(c), fd = f(d);
            for (int n = 0; n < turns; n++)
            {
                if (fc < fd) { b = d; d = c; fd = fc; c = b - G * (b - a); fc = f(c); }
                else { a = c; c = d; fc = fd; d = a + G * (b - a); fd = f(d); }
            }
            return 0.5 * (a + b);
        }

        /// <summary>The same where there may be more dips: looked over in steps first.</summary>
        public static double Scan(Func<double, double> f, double a, double b, int steps, int turns = 40)
        {
            double best = double.MaxValue, at = a, h = (b - a) / steps;
            for (int i = 0; i <= steps; i++) { double x = a + i * h, y = f(x); if (y < best) { best = y; at = x; } }
            return Golden(f, Math.Max(a, at - h), Math.Min(b, at + h), turns);
        }
    }
}
