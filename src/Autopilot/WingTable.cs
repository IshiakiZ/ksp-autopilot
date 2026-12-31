using System;

namespace AutopilotMod
{
    /// <summary>What the air does to a craft that flies nose first, as numbers: its lift and its drag by its speed and its angle to the flow, how they turn it, and how far its flaps can hold it against that, read from its parts by Wings.cs.</summary>
    public class WingTable
    {
        public static readonly double[] Machs = { 0.05, 0.3, 0.5, 0.7, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5, 2, 2.5, 3, 4, 5, 7, 10 };
        /// <summary>The nose over the way it goes, degrees: the first, the step, how many.</summary>
        public const double First = -8, Step = 2; public const int Many = 27;

        /// <summary>For each kPa that the flow presses with: lift and drag, kN; how they turn it (nose up over 0), kN m; and the most the stick adds to that, up and down.</summary>
        public readonly double[,] Lift = New(), Drag = New(), Turn = New(), Up = New(), Down = New();
        /// <summary>The part of the drag that is its bodies', without the wings: that part grows where the air is thin or slow, by the game's correction (twenty steps to a power of ten of density times speed, from -5).</summary>
        public readonly double[,] Body = New(); public double[] Flow = new double[0];
        /// <summary>What the stick at its end, up and down, does to the lift: flaps at the tail that hold the nose up press the tail down.</summary>
        public readonly double[,] UpLift = New(), DownLift = New();
        static double[,] New() => new double[Machs.Length, Many];
        /// <summary>The craft's mass and parts when it was read; what its wheels, nozzles and thrusters turn it with besides, kN m.</summary>
        public double Mass, Holds; public int Parts;

        // ---------------------------------------------------------------- looked up

        /// <summary>One of the tables at a speed (against sound's) and an angle (degrees).</summary>
        public static double At(double[,] table, double mach, double angle)
        {
            int m = 0; while (m < Machs.Length - 2 && Machs[m + 1] < mach) m++;
            double f = Math.Max(0, Math.Min(1, (mach - Machs[m]) / (Machs[m + 1] - Machs[m]))), x = Math.Max(0, Math.Min(Many - 1.0001, (angle - First) / Step)); int n = (int)x; x -= n;
            return (table[m, n] * (1 - x) + table[m, n + 1] * x) * (1 - f) + (table[m + 1, n] * (1 - x) + table[m + 1, n + 1] * x) * f;
        }

        /// <summary>Its drag, kN for each kPa, in air so thick and fast (kg/m3 times m/s).</summary>
        public double Dragged(double mach, double angle, double thick)
        {
            double all = At(Drag, mach, angle); if (Flow.Length < 2) return all;
            double y = (Math.Log10(Math.Max(1e-5, thick)) + 5) * 20; int k = Math.Max(0, Math.Min((int)y, Flow.Length - 2)); double g = Math.Max(0, Math.Min(1, y - k)); return all + At(Body, mach, angle) * (Flow[k] + (Flow[k + 1] - Flow[k]) * g - 1);
        }

        /// <summary>What a degree more adds to the lift there, kN for each kPa.</summary>
        public double Slope(double mach, double angle) => (At(Lift, mach, angle + 1.5) - At(Lift, mach, angle - 1.5)) / 3;

        /// <summary>The widest angle it can be held at: as long as the flaps, and its wheels and nozzles by so much more (kN m for each kPa), turn it as far up as the air turns it back; and no further than where the lift stops growing.</summary>
        public double Widest(double mach, double more, double limit = 40)
        {
            double last = 2, best = At(Lift, mach, 2);
            for (double a = 3; a <= limit; a += 1)
            {
                double l = At(Lift, mach, a); if (At(Turn, mach, a) + At(Up, mach, a) + more < 0 || l < best * 1.004) break;
                best = l; last = a;
            }
            return last;
        }

        /// <summary>The angle that gives a lift (kN for each kPa); not a number where none up to the widest does.</summary>
        public double Angle(double mach, double lift, double widest)
        {
            double low = First; if (At(Lift, mach, low) >= lift) return low;
            for (double a = low + 1; ; a += 1)
            {
                if (a > widest) a = widest; double l = At(Lift, mach, a);
                if (l >= lift) { double was = At(Lift, mach, a - 1); return l - was > 1e-9 ? a - (l - lift) / (l - was) : a; }
                if (a >= widest) return double.NaN;
            }
        }

        /// <summary>Its lift with the stick where it holds it at that angle.</summary>
        public double Held(double mach, double angle)
        {
            double l = At(Lift, mach, angle), t = At(Turn, mach, angle), full = At(t < 0 ? Up : Down, mach, angle); return Math.Abs(full) > 1e-9 ? l + Math.Min(1, Math.Abs(t / full)) * At(t < 0 ? UpLift : DownLift, mach, angle) : l;
        }

        /// <summary>The slowest it can carry a weight (kN) in air of a density, metres a second, at no more than an angle (held there by its flaps).</summary>
        public double Slowest(double weight, double density, double sound, double angle, bool held = false)
        {
            double fast = 60;
            for (int i = 0; i < 12; i++) { double l = held ? Held(fast / sound, angle) : At(Lift, fast / sound, angle); if (!(l > 1e-6)) return double.PositiveInfinity; fast = 0.5 * fast + 0.5 * Math.Sqrt(2000 * weight / (l * density)); if (fast > 2000) return double.PositiveInfinity; }
            return fast;
        }

        /// <summary>How steeply it comes down at a speed with nothing to push it, metres for each one along: banked so far, and carried by its lift with its flaps where they hold it there.</summary>
        public double Falls(double weight, double thick, double hears, double fast, double bank, double widest)
        {
            double q = 0.0005 * thick * fast * fast, m = fast / hears, needs = weight / Math.Cos(bank * Math.PI / 180) / Math.Max(1e-6, q), a = First + 2;
            while (a < widest && Held(m, a) < needs) a += 0.5; return Math.Max(0.04, Math.Min(0.7, q * Dragged(m, a, thick * fast) / weight));
        }

        /// <summary>Its best glide at a speed: metres along for each one down; and the angle that gives it.</summary>
        public double Glide(double mach, out double angle)
        {
            double best = 0; angle = 5;
            for (double a = 0; a <= 24; a += 1) { double k = At(Lift, mach, a) / Math.Max(1e-9, At(Drag, mach, a)); if (k > best) { best = k; angle = a; } }
            return best;
        }
    }
}
