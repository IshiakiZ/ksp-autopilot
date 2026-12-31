using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>
    /// The ground along a way over a world with no air, its heights looked up once; and how slowly a craft may climb, or how fast it
    /// may sink, and still clear every hill of it. Speed gathered level costs the least, so both keep as low as the hills let them.
    /// </summary>
    public sealed class Track
    {
        readonly World at;
        readonly List<double> far = new List<double>(), high = new List<double>();

        /// <param name="ground">The ground's height over the sea by latitude and longitude.</param>
        /// <param name="from">Where the way begins, from the world's middle, still axes; it goes round <paramref name="n"/>, one long.</param>
        /// <param name="when">When it is so many metres along: the ground turns under the way.</param>
        /// <param name="grow">How much longer each step is than the one before it, once past the first thirty.</param>
        public Track(World at, Func<double, double, double> ground, V3 from, V3 n, double length, Func<double, double> when, double step, double grow)
        {
            this.at = at; V3 up = from.Off(n).Unit, on = V3.Cross(n, up); double x = 0, d = step;
            for (int i = 0; i < 2000; i++)
            {
                double a = x / at.Radius; at.Under(up * Math.Cos(a) + on * Math.Sin(a), when(x), out double lat, out double lon);
                far.Add(x); high.Add(ground(lat, lon));
                if (x >= length) break;
                if (i >= 30) d *= grow;
                x = Math.Min(length, x + d);
            }
        }

        public int Count => far.Count;
        public double Far(int i) => far[i];
        public double High(int i) => high[i];

        /// <summary>The ground's height so many metres along.</summary>
        public double At(double x)
        {
            if (x <= far[0]) return high[0];
            int n = far.Count - 1; if (x >= far[n]) return high[n];
            int lo = 0, hi = n; while (hi - lo > 1) { int m = (lo + hi) / 2; if (far[m] <= x) lo = m; else hi = m; }
            return high[lo] + (high[hi] - high[lo]) * (x - far[lo]) / (far[hi] - far[lo]);
        }

        static readonly double[] climbs = { 0.010, 0.017, 0.026, 0.038, 0.052, 0.070, 0.092, 0.12, 0.155, 0.20, 0.26, 0.34, 0.45, 0.60 };

        /// <summary>The push upward, of all there is, that holds a wanted climb while it gathers speed along the ground.</summary>
        public static double Lift(double weight, double wants, double rises, double push) => Math.Max(-0.2 * push, Math.Min(0.98 * push, weight + (wants - rises) / 3));

        /// <summary>
        /// The slowest climb, metres a second, held while the speed along the ground is gathered, that keeps clear of the ground all
        /// the way to a high point at a height. Flown on paper from here for one climb after the other; the steepest where none does.
        /// </summary>
        public double Climb(double x, double h, double rises, double level, double push, double height)
        {
            double round = Astro.Round(at.Mu, at.Radius + height);
            foreach (double c in climbs) if (Clears(c * round, x, h, rises, level, push, height)) return c * round;
            return climbs[climbs.Length - 1] * round;
        }

        bool Clears(double climb, double x, double h, double vs, double vh, double push, double height)
        {
            double R = at.Radius, t = 0;
            for (int i = 0; i < 700; i++)
            {
                double r = R + h, energy = 0.5 * (vh * vh + vs * vs) - at.Mu / r, swing = r * vh;
                if (energy >= 0) return true;
                double a = -at.Mu / (2 * energy), e = Math.Sqrt(Math.Max(0, 1 + 2 * energy * swing * swing / (at.Mu * at.Mu)));
                if (a * (1 + e) - R >= height)
                {
                    // the engine off: up to the high point by itself
                    return Free(x, h, vs, vh, 1);
                }
                if (h < At(x) + Over(x)) return false;
                double weight = at.Mu / (r * r) - vh * vh / r, lift = Lift(weight, climb, vs, push), flat = Math.Sqrt(Math.Max(0, push * push - lift * lift)), dt = t < 20 ? 0.5 : t < 60 ? 1 : 2;
                vh += (flat - vs * vh / r) * dt; vs += (lift - weight) * dt; h += vs * dt; x += vh * R / r * dt; t += dt;
            }
            return false;
        }

        /// <summary>
        /// Whether it clears the ground with the engine off, all the way up to its high point, by a share of the room it should have.
        /// Looked at each place the ground was: with sixty steps to the high point a whole mountain of Minmus fitted between two, and
        /// was flown into.
        /// </summary>
        public bool Free(double x, double h, double vs, double vh, double share)
        {
            double R = at.Radius, r = R + h, energy = 0.5 * (vh * vh + vs * vs) - at.Mu / r, swing = r * vh, p = swing * swing / at.Mu, e = Math.Sqrt(Math.Max(0, 1 + 2 * energy * swing * swing / (at.Mu * at.Mu)));
            double nu = Math.Atan2(vs * swing, swing * swing / r - at.Mu); if (nu < 0) nu += 2 * Math.PI;
            if (nu > Math.PI) return true;
            for (int k = 0; k < far.Count; k++)
            {
                double on = (far[k] - x) / R; if (on <= 0) continue; if (on > Math.PI - nu) break;
                double c = 1 + e * Math.Cos(nu + on); if (c <= 0) break;
                if (p / c - R < high[k] + share * Over(on * R + 500)) return false;
            }
            return true;
        }

        /// <summary>How far over the ground it must be, by how far along: little where it starts, two hundred metres and more later.</summary>
        static double Over(double x) => Math.Min(300, 8 + 0.12 * Math.Max(0, x));

        /// <summary>
        /// How fast to sink while braking toward the end of the way: so that it comes down over the end at a height, and passes over
        /// each hill on the way with some room (under 0: it has to climb).
        /// </summary>
        /// <param name="along">The speed along the ground, and <paramref name="brake"/> how fast it is shed.</param>
        public double Sinks(double x, double h, double along, double brake, double over)
        {
            double end = far[far.Count - 1], best = double.MaxValue; brake = Math.Max(0.05, brake); along = Math.Max(1, along);
            double Time(double d) { double k = along * along - 2 * brake * d; return k > 0 ? (along - Math.Sqrt(k)) / brake : along / brake + (d - along * along / (2 * brake)) / 15; }
            for (int i = 0; i < far.Count; i++)
            {
                double d = far[i] - x; if (d < 150 && end - x > 300) continue;
                double room = Math.Min(over, 120 + 0.03 * (end - far[i])) + (i == far.Count - 1 ? over - 120 : 0);
                best = Math.Min(best, (h - high[i] - room) / Math.Max(3, Time(Math.Max(0, d))));
            }
            return best;
        }
    }
}
