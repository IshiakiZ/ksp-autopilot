using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>One part as the heat of a fall through the air finds it.</summary>
    public sealed class Warm
    {
        public string Name;
        /// <summary>What its skin and what is inside stand, K; how warm they are now, the skin toward the flow and the rest of it.</summary>
        public double SkinMost, Most, Skin, Back, Inside;
        /// <summary>The area it shines from, m2; how much heat a degree takes in its skin and inside, kJ.</summary>
        public double Round, SkinMass, Mass;
        /// <summary>How well it shines and takes heat from the air; how well it conducts, along its skin and in through it.</summary>
        public double Shines, Takes, Leads, Joint, Along, Through;
        /// <summary>At each of the angles of the table: the area toward the flow, m2, and how much of the heated air's warmth and of its grip is felt there behind the parts before it.</summary>
        public readonly double[] Front = new double[HeatTable.Angles.Length], Air = new double[HeatTable.Angles.Length], Grip = new double[HeatTable.Angles.Length];
        /// <summary>The parts it is joined to (each pair once), and how widely, m2: when this one is the cooler of the two, and when the other is (the game has two figures for one joint).</summary>
        public readonly List<int> To = new List<int>(); public readonly List<double> Wide = new List<double>(), Wide2 = new List<double>();
        /// <summary>Its skin burns away by design (a heat shield): only what is inside counts.</summary>
        public bool Shield;
    }

    /// <summary>
    /// How hot a craft gets on a way down: the game's own sums of its parts' heat (the air heated by the shock, what the skin takes from it
    /// and shines away, what goes in through it and on to the parts beside it), gone through on paper along the way.
    /// </summary>
    public class HeatTable
    {
        public static readonly double[] Angles = { 2, 11, 20, 32 };
        public readonly List<Warm> Parts = new List<Warm>();
        /// <summary>The air's own figures (sound's speed squared to its warmth, how it is pressed together), and the game's factors.</summary>
        public double Sound = 401.9, Index = 1.4, Shock = 1, Grips = 1, Space = 4, Sigma = 5.670373e-8, Slow = 0.63, SlowHeat = 1, FastHeat = 21, FastPower = 0.75, From = 2, Full = 5, Curve = 3, Base = 8.14, Total = 4, ThinSlow = 0.5, Power = 1, Fast = 7, ThinFast = 0.5, Cube = 3, SkinSkin = 0.003, SkinIn = 0.005;

        /// <summary>How hot the air before it is, how well it hands that on, and how warm what is round it shines, at a speed in air of a density and a warmth.</summary>
        void Air(double fast, double thick, double warm, double mach, out double hot, out double grip, out double before, out double behind)
        {
            double k = Math.Pow(Math.Max(0, Math.Min(1, (mach - From) / (Full - From))), Curve), slow = fast * SlowHeat; hot = Math.Max(warm, (slow + (FastHeat * Math.Pow(fast, FastPower) - slow) * k) * Shock);
            double a = Math.Pow(thick, ThinSlow) * (Base + Math.Pow(fast, Power)) * Total, b = 1e-7 * Fast * Math.Pow(thick, ThinFast) * Math.Pow(fast, Cube); grip = (a + (b - a) * k) * Grips;
            double d = thick; if (mach > 1) { double m = mach * mach; d = (Index + 1) * m / (2 + (Index - 1) * m) * thick; }
            double clear = d < 0.0625 ? 1 - Math.Sqrt(Math.Sqrt(d)) : d < 0.25 ? 0.75 - Math.Sqrt(d) : 0.0625 / d; before = hot + (Space - hot) * clear; behind = warm + (Space - warm) * clear;
        }

        /// <summary>The most that any part gets to on the way, as a share of what it stands, and which. The way as Glide.Fly tells it: seconds, height, speed, against sound's, kPa, the nose over the flow. Before that it rests in space for some seconds, and cools.</summary>
        public double Most(List<double[]> way, double rests, out string which, out bool skin)
        {
            int n = Parts.Count; which = ""; skin = false; double most = 0; if (n == 0 || way == null || way.Count < 2) return 0;
            double[] s = new double[n], u = new double[n], t = new double[n], area = new double[n], part = new double[n], warmth = new double[n], hold = new double[n], ds = new double[n], du = new double[n], dt = new double[n];
            double left = Math.Exp(-Math.Max(0, rests) / 1500); double Cools(double x) => x > 230 ? 230 + (x - 230) * left : x; for (int i = 0; i < n; i++) { s[i] = Cools(Parts[i].Skin); u[i] = Cools(Parts[i].Back); t[i] = Cools(Parts[i].Inside); }
            for (int k = 1; k < way.Count; k++)
            {
                double[] p = way[k - 1], q = way[k]; double over = q[0] - p[0], fast = 0.5 * (p[2] + q[2]), mach = 0.5 * (p[3] + q[3]), press = 0.5 * (p[4] + q[4]), angle = 0.5 * (p[5] + q[5]); if (over <= 0 || fast < 100) continue;
                double thick = 2000 * press / (fast * fast), warm = Math.Pow(fast / Math.Max(0.05, mach), 2) / Sound; Air(fast, thick, warm, mach, out double hot, out double grip, out double before, out double behind);
                int m = 0; while (m < Angles.Length - 2 && Angles[m + 1] < angle) m++; double f = Math.Max(0, Math.Min(1, (angle - Angles[m]) / (Angles[m + 1] - Angles[m])));
                for (int i = 0; i < n; i++)
                {
                    Warm w = Parts[i]; double full = w.Round, front = w.Front[m] + (w.Front[m + 1] - w.Front[m]) * f, wide = Math.Max(0, Math.Min(1, (mach - 0.8) / 0.7 - 0.2)); area[i] = full + (front - full) * wide;
                    part[i] = area[i] / full; if (part[i] < 0.001) part[i] = 0; else if (part[i] > 0.999) part[i] = 1; warmth[i] = w.Air[m] + (w.Air[m + 1] - w.Air[m]) * f; hold[i] = Math.Min(grip * area[i] * 0.001 * w.Takes * (w.Grip[m] + (w.Grip[m + 1] - w.Grip[m]) * f), w.SkinMass * part[i]);
                }
                int steps = Math.Max(1, (int)Math.Ceiling(over / 0.1)); double h = over / steps;
                for (int step = 0; step < steps; step++)
                {
                    for (int i = 0; i < n; i++) { ds[i] = du[i] = dt[i] = 0; }
                    // (what goes from part to part, skin to skin and inside to inside: never more than brings the two level)
                    for (int i = 0; i < n; i++)
                    {
                        Warm w = Parts[i]; double x = part[i], mine = x * s[i] + (1 - x) * u[i];
                        for (int j = 0; j < w.To.Count; j++)
                        {
                            int o = w.To[j]; Warm r = Parts[o]; double y = part[o], his = y * s[o] + (1 - y) * u[o], c = w.Leads * r.Joint, side = 0.5 * c * w.Along * r.Along * SkinSkin * Math.Sqrt(his > mine ? w.Wide[j] : w.Wide2[j]) * 200 * (his - mine) * h * Slow, limit = 0.5 * Math.Abs(his - mine) * w.SkinMass * r.SkinMass / (w.SkinMass + r.SkinMass);
                            if (Math.Abs(side) > limit) side = Math.Sign(side) * limit; ds[i] += side; ds[o] -= side; double inner = (t[o] > t[i] ? w.Wide[j] : w.Wide2[j]) * c * (t[o] - t[i]) * h * Slow, stop = 0.5 * Math.Abs(t[o] - t[i]) * w.Mass * r.Mass / (w.Mass + r.Mass); if (Math.Abs(inner) > stop) inner = Math.Sign(inner) * stop; dt[i] += inner; dt[o] -= inner;
                        }
                    }
                    for (int i = 0; i < n; i++)
                    {
                        Warm w = Parts[i]; double x = part[i], shine = w.Shines * 0.001 * Sigma, lead = 0.5 * w.Leads, all = ds[i] / w.SkinMass, exposed = 0, rest = 0, into = 0;
                        if (x > 0)
                        {
                            double air = warm + (hot - warm) * warmth[i], glow = behind + (before - behind) * warmth[i], in1 = Limit(w.Round * x * lead * SkinIn * w.Through * h * Slow, w.SkinMass * x, w.Mass) * (s[i] - t[i]);
                            exposed = (air - s[i]) * hold[i] * h * Slow - (Four(s[i]) - Four(glow)) * shine * w.Round * x * h - in1; into += in1;
                        }
                        if (x < 1)
                        {
                            double in2 = Limit(w.Round * (1 - x) * lead * SkinIn * w.Through * h * Slow, w.SkinMass * (1 - x), w.Mass) * (u[i] - t[i]); rest = -(Four(u[i]) - Four(behind)) * shine * w.Round * (1 - x) * h - in2; into += in2;
                            if (x > 0) { double turn = Limit(lead * w.Along * SkinSkin * Math.Min(x, 1 - x) * 2 * Math.Sqrt(w.Round) * h * Slow, w.SkinMass * x, w.SkinMass * (1 - x)) * (s[i] - u[i]); exposed -= turn; rest += turn; }
                        }
                        if (x > 0) s[i] = Math.Max(Space, s[i] + all + exposed / (w.SkinMass * x)); if (x < 1) u[i] = Math.Max(Space, u[i] + all + rest / (w.SkinMass * (1 - x))); if (x <= 0) s[i] = u[i]; if (x >= 1) u[i] = s[i];
                        t[i] = Math.Max(Space, t[i] + (into + dt[i]) / w.Mass);
                    }
                }
                for (int i = 0; i < n; i++)
                {
                    Warm w = Parts[i]; double a = t[i] / w.Most, b = w.Shield ? 0 : s[i] / w.SkinMost; if (Math.Max(a, b) > most) { most = Math.Max(a, b); which = w.Name; skin = b > a; }
                    if (Told != null) Told(k, i, s[i], u[i], t[i]);
                }
            }
            return most;
        }
        /// <summary>For tests: each part's warmth at each step.</summary>
        public Action<int, int, double, double, double> Told;
        static double Four(double x) { x *= x; return x * x; }
        /// <summary>So much for each degree between two masses, and no more than brings them level.</summary>
        static double Limit(double each, double a, double b) => Math.Min(each, a * b / Math.Max(1e-9, a + b));
    }
}
