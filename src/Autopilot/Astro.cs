using System;

namespace AutopilotMod
{
    /// <summary>
    /// Three numbers: a place or a speed. Not the game's own: the trips are worked out on threads of their own, where the game's
    /// classes must not be touched, and are tested outside the game. The axes are those a planet's orbit is told in (the game's
    /// "zup"): right-handed, Z along the planets' axes, fixed among the stars.
    /// </summary>
    public struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator -(V3 a) => new V3(-a.X, -a.Y, -a.Z);
        public static V3 operator *(V3 a, double k) => new V3(a.X * k, a.Y * k, a.Z * k);
        public static V3 operator *(double k, V3 a) => new V3(a.X * k, a.Y * k, a.Z * k);
        public static V3 operator /(V3 a, double k) => new V3(a.X / k, a.Y / k, a.Z / k);
        public static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public double Size2 => X * X + Y * Y + Z * Z;
        public double Size => Math.Sqrt(X * X + Y * Y + Z * Z);
        /// <summary>Its direction, one long (nothing for nothing).</summary>
        public V3 Unit { get { double s = Size; return s > 1e-300 ? this / s : new V3(); } }
        /// <summary>What of it is square to a direction one long.</summary>
        public V3 Off(V3 unit) => this - unit * Dot(this, unit);
        public bool Good => !double.IsNaN(X + Y + Z) && !double.IsInfinity(X + Y + Z);
        /// <summary>The angle between two directions, radians.</summary>
        public static double Angle(V3 a, V3 b) => Math.Atan2(Cross(a, b).Size, Dot(a, b));
        /// <summary>Turned about an axis one long, by the right hand, radians.</summary>
        public static V3 Turned(V3 a, V3 axis, double angle)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return a * c + Cross(axis, a) * s + axis * (Dot(axis, a) * (1 - c));
        }
        public override string ToString() => "(" + X.ToString("G7") + ", " + Y.ToString("G7") + ", " + Z.ToString("G7") + ")";
    }

    /// <summary>
    /// A free path round one body: ellipse, parabola or hyperbola, told by where the craft is and how it moves at one moment. The
    /// place at any other time is found with one set of formulas for all three (Stumpff's functions, as in Battin's and Vallado's
    /// books), so that nothing goes wrong near an escape.
    /// </summary>
    public sealed class Conic
    {
        public readonly double Mu, T0;
        public readonly V3 R0, V0;
        /// <summary>One over the half long axis: over 0 a closed orbit, under 0 one that leaves.</summary>
        public readonly double Alpha;
        /// <summary>Eccentricity, the lowest and highest distance from the body's middle, and the time once round (infinite where it never comes back).</summary>
        public readonly double E, PeR, ApR, Period;
        /// <summary>Square to the orbit (its swing r x v), and toward its low point (toward the craft where the orbit is round).</summary>
        public readonly V3 H, Low;
        /// <summary>A time at which it is at its low point.</summary>
        public readonly double PeT;

        public Conic(double mu, V3 r, V3 v, double t)
        {
            Mu = mu; R0 = r; V0 = v; T0 = t;
            double size = r.Size, v2 = v.Size2;
            Alpha = 2.0 / size - v2 / mu;
            H = V3.Cross(r, v);
            V3 e = V3.Cross(v, H) / mu - r / size;
            E = e.Size;
            double p = H.Size2 / mu;
            PeR = p / (1 + E);
            bool closed = Alpha > 0 && E < 1;
            ApR = closed ? p / (1 - E) : double.PositiveInfinity;
            Period = closed ? 2 * Math.PI / Math.Sqrt(mu * Alpha * Alpha * Alpha) : double.PositiveInfinity;
            Low = E > 1e-9 ? e.Unit : r.Unit;
            PeT = t - SinceLow(r, v);
        }

        /// <summary>From the numbers the game tells an orbit by (angles in degrees, the mean anomaly in radians).</summary>
        public static Conic Of(double mu, double sma, double e, double inclination, double lan, double argPe, double meanAtEpoch, double epoch)
        {
            const double D = Math.PI / 180.0;
            double ci = Math.Cos(inclination * D), si = Math.Sin(inclination * D), co = Math.Cos(lan * D), so = Math.Sin(lan * D), cw = Math.Cos(argPe * D), sw = Math.Sin(argPe * D);
            var toLow = new V3(co * cw - so * sw * ci, so * cw + co * sw * ci, sw * si);
            var across = new V3(-co * sw - so * cw * ci, -so * sw + co * cw * ci, cw * si);
            // (told at its low point, whose time follows from the mean anomaly: any other place comes from there)
            double n = Math.Sqrt(mu / Math.Abs(sma * sma * sma)), rp = Math.Abs(sma) * Math.Abs(1 - e), vp = Math.Sqrt(mu * (1 + e) / rp);
            return new Conic(mu, toLow * rp, across * vp, epoch - meanAtEpoch / n);
        }

        /// <summary>Seconds since the low point, for a place on this orbit (for a closed one between minus and plus half a round).</summary>
        double SinceLow(V3 r, V3 v)
        {
            double size = r.Size, rv = V3.Dot(r, v);
            if (E < 1e-9) return 0;
            if (Alpha > 1e-15 && E < 1)
            {
                double a = 1 / Alpha, ec = 1 - size * Alpha, es = rv / Math.Sqrt(Mu * a), big = Math.Atan2(es, ec);
                return (big - es) * Math.Sqrt(a * a * a / Mu);
            }
            if (Alpha < -1e-15)
            {
                double a = -1 / Alpha, sh = rv / Math.Sqrt(Mu * a) / E, f = Math.Log(sh + Math.Sqrt(sh * sh + 1));
                return (E * sh - f) * Math.Sqrt(a * a * a / Mu);
            }
            // (all but a parabola: Barker)
            double p = H.Size2 / Mu, d = rv / Math.Sqrt(Mu * p);
            return 0.5 * Math.Sqrt(p * p * p / Mu) * (d + d * d * d / 3);
        }

        static void Stumpff(double z, out double c2, out double c3)
        {
            if (z > 1e-2) { double s = Math.Sqrt(z); c2 = (1 - Math.Cos(s)) / z; c3 = (s - Math.Sin(s)) / (z * s); }
            else if (z < -1e-2) { double s = Math.Sqrt(-z); c2 = (Math.Cosh(s) - 1) / -z; c3 = (Math.Sinh(s) - s) / (-z * s); }
            else
            {
                c2 = 0.5 - z / 24 + z * z / 720 - z * z * z / 40320 + z * z * z * z / 3628800;
                c3 = 1.0 / 6 - z / 120 + z * z / 5040 - z * z * z / 362880 + z * z * z * z / 39916800;
            }
        }

        /// <summary>Where it is and how it moves at a time.</summary>
        public void At(double t, out V3 r, out V3 v)
        {
            double dt = t - T0;
            if (Period < double.PositiveInfinity) dt -= Math.Floor(dt / Period + 0.5) * Period;
            if (dt == 0) { r = R0; v = V0; return; }
            double root = Math.Sqrt(Mu), size = R0.Size, rv = V3.Dot(R0, V0) / root, want = root * dt;
            // the "anomaly" x that takes the time wanted: the time grows with it all the way, so it is held between two bounds
            // (on a way that leaves, the time grows as e to the anomaly: past Most there is no time left to be told)
            double lo, hi, x, sign = dt > 0 ? 1 : -1, most = Alpha < 0 ? 300 / Math.Sqrt(-Alpha) : double.PositiveInfinity;
            double step = Period < double.PositiveInfinity ? Math.PI / Math.Sqrt(Alpha) * 1.01 : Math.Min(most, Math.Sqrt(size));
            if (dt > 0) { lo = 0; hi = step; while (hi < most && Took(hi, size, rv) < want) { lo = hi; hi = Math.Min(most, hi * 2); if (hi > 1e30) break; } }
            else { hi = 0; lo = -step; while (lo > -most && Took(lo, size, rv) > want) { hi = lo; lo = Math.Max(-most, lo * 2); if (lo < -1e30) break; } }
            if (Period < double.PositiveInfinity) x = want * Alpha;
            else if (Alpha < -1e-15)
            {
                // (Vallado's first guess for a hyperbola: what the time grows as, far out)
                double a = 1 / Alpha;
                x = sign * Math.Sqrt(-a) * Math.Log(-2 * Mu * Alpha * dt / (rv * root + sign * Math.Sqrt(-Mu * a) * (1 - size * Alpha)));
            }
            else x = 0.5 * (lo + hi);
            if (!(x > lo && x < hi)) x = 0.5 * (lo + hi);
            double c2 = 0, c3 = 0, now = 0;
            for (int n = 0; n < 90; n++)
            {
                double z = Alpha * x * x;
                Stumpff(z, out c2, out c3);
                double f = x * x * x * c3 + rv * x * x * c2 + size * x * (1 - z * c3) - want;
                now = x * x * c2 + rv * x * (1 - z * c3) + size * (1 - z * c2);
                if (f > 0) hi = x; else lo = x;
                double next = x - f / now;
                if (!(next > lo && next < hi)) next = 0.5 * (lo + hi);
                if (Math.Abs(next - x) <= 1e-14 * Math.Max(1, Math.Abs(x))) { x = next; break; }
                x = next;
            }
            {
                double z = Alpha * x * x;
                Stumpff(z, out c2, out c3);
                double f = 1 - x * x / size * c2, g = dt - x * x * x / root * c3;
                r = R0 * f + V0 * g;
                double far = r.Size;
                double df = root / (far * size) * x * (z * c3 - 1), dg = 1 - x * x / far * c2;
                v = R0 * df + V0 * dg;
            }
        }

        double Took(double x, double size, double rv)
        {
            double z = Alpha * x * x;
            Stumpff(z, out double c2, out double c3);
            return x * x * x * c3 + rv * x * x * c2 + size * x * (1 - z * c3);
        }

        public V3 PlaceAt(double t) { At(t, out V3 r, out _); return r; }
        public V3 SpeedAt(double t) { At(t, out _, out V3 v); return v; }
        /// <summary>How fast it goes at a distance from the body's middle.</summary>
        public double SpeedAtRadius(double r) => Math.Sqrt(Math.Max(0, Mu * (2 / r - Alpha)));
        /// <summary>The speed left far away (nothing for a closed orbit).</summary>
        public double Left => Alpha < 0 ? Math.Sqrt(-Mu * Alpha) : 0;

        /// <summary>Seconds from the low point up to a distance; not a number where it never gets there.</summary>
        public double ClimbTime(double r)
        {
            if (r < PeR) return r > PeR * (1 - 1e-9) ? 0 : double.NaN;
            if (r > ApR) return double.NaN;
            double v = SpeedAtRadius(r), across = H.Size / r, up = Math.Sqrt(Math.Max(0, v * v - across * across));
            if (E < 1e-9) return 0;
            double rv = r * up;
            if (Alpha > 1e-15 && E < 1)
            {
                double a = 1 / Alpha, es = rv / Math.Sqrt(Mu * a);
                return (Math.Atan2(es, 1 - r * Alpha) - es) * Math.Sqrt(a * a * a / Mu);
            }
            if (Alpha < -1e-15)
            {
                double a = -1 / Alpha, sh = rv / Math.Sqrt(Mu * a) / E;
                return (E * sh - Math.Log(sh + Math.Sqrt(sh * sh + 1))) * Math.Sqrt(a * a * a / Mu);
            }
            double p = H.Size2 / Mu, d = rv / Math.Sqrt(Mu * p);
            return 0.5 * Math.Sqrt(p * p * p / Mu) * (d + d * d * d / 3);
        }

        /// <summary>The first time after <paramref name="t"/> that it is so far from the body's middle, going up or coming down; not a number where it never is again.</summary>
        public double WhenAt(double r, bool up, double t)
        {
            double climb = ClimbTime(r);
            if (double.IsNaN(climb)) return double.NaN;
            double when = PeT + (up ? climb : -climb);
            if (Period < double.PositiveInfinity) { when += Math.Ceiling((t - when) / Period) * Period; return when; }
            return when >= t - 1e-6 ? when : double.NaN;
        }

        /// <summary>The next time at its low point (on a way out that has passed it already: not a number).</summary>
        public double NextLow(double t)
        {
            if (Period < double.PositiveInfinity) return PeT + Math.Ceiling((t - PeT) / Period) * Period;
            return PeT >= t ? PeT : double.NaN;
        }

        /// <summary>The next time at its high point; not a number where it has none.</summary>
        public double NextHigh(double t) => Period < double.PositiveInfinity ? PeT + (Math.Ceiling((t - PeT) / Period - 0.5) + 0.5) * Period : double.NaN;

        /// <summary>The tilt of the orbit against an axis, degrees (over 90: going round the other way).</summary>
        public double Tilt(V3 axis) => V3.Angle(H, axis) * 180 / Math.PI;
    }

    /// <summary>The sums a trip is made of.</summary>
    public static class Astro
    {
        public static double Round(double mu, double r) => Math.Sqrt(mu / r);
        /// <summary>The speed at one end (<paramref name="r"/>) of an orbit whose other end is at <paramref name="other"/>.</summary>
        public static double SpeedBetween(double mu, double r, double other) => Math.Sqrt(2 * mu * other / (r * (r + other)));

        // ---------------------------------------------------------------- from here to there in so long

        /// <summary>
        /// Lambert's problem: the free path from one place to another in a given time, the short way round or the long. Solved as Dario
        /// Izzo does ("Revisiting Lambert's problem", 2014): one unknown x, the time as a smooth function of it, three or four
        /// steps of a third-order method. False where there is no plane to fly in (both places in line with the body).
        /// </summary>
        public static bool Lambert(double mu, V3 r1, V3 r2, double time, bool longWay, out V3 v1, out V3 v2)
        {
            v1 = v2 = new V3();
            double a = r1.Size, b = r2.Size, c = (r2 - r1).Size;
            if (!(time > 0) || a <= 0 || b <= 0 || c <= 0) return false;
            double s = 0.5 * (a + b + c);
            V3 i1 = r1 / a, i2 = r2 / b, up = V3.Cross(i1, i2);
            if (up.Size < 1e-9) return false;
            up = up.Unit;
            double l2 = Math.Max(0, 1 - c / s), l = Math.Sqrt(l2);
            V3 t1, t2;
            if (longWay) { l = -l; t1 = V3.Cross(i1, up); t2 = V3.Cross(i2, up); }
            else { t1 = V3.Cross(up, i1); t2 = V3.Cross(up, i2); }
            double T = Math.Sqrt(2 * mu / (s * s * s)) * time, l3 = l * l2;
            double atZero = Math.Acos(l) + l * Math.Sqrt(1 - l2), atOne = 2.0 / 3 * (1 - l3), x;
            if (T >= atZero) x = -(T - atZero) / (T - atZero + 4);
            else if (T <= atOne) x = 1 + atOne * (atOne - T) / (0.4 * (1 - l2 * l3) * T);
            else x = Math.Pow(T / atZero, Math.Log(2) / Math.Log(atOne / atZero)) - 1;
            for (int n = 0; n < 20; n++)
            {
                double t = TimeOf(x, l), y2 = 1 - l2 * (1 - x * x), y = Math.Sqrt(y2), u = 1 - x * x;
                double d1, d2, d3;
                if (Math.Abs(u) < 1e-9) { d1 = 0.4 * (l2 * l3 - 1); d2 = d3 = 0; }
                else
                {
                    d1 = (3 * t * x - 2 + 2 * l3 * x / y) / u;
                    d2 = (3 * t + 5 * x * d1 + 2 * (1 - l2) * l3 / (y2 * y)) / u;
                    d3 = (7 * x * d2 + 8 * d1 - 6 * (1 - l2) * l2 * l3 * x / (y2 * y2 * y)) / u;
                }
                double miss = t - T, q = d1 * d1 - 0.5 * miss * d2, was = x;
                x -= miss * q / (d1 * q + d3 * miss * miss / 6 - 0.5 * miss * d1 * d2);
                if (double.IsNaN(x)) return false;
                if (x <= -1) x = 0.5 * (was - 1);
                if (Math.Abs(x - was) < 1e-12 * Math.Max(1, Math.Abs(x))) break;
            }
            double yy = Math.Sqrt(1 - l2 * (1 - x * x)), g = Math.Sqrt(0.5 * mu * s), rho = (a - b) / c, sg = Math.Sqrt(Math.Max(0, 1 - rho * rho));
            double out1 = g * (l * yy - x - rho * (l * yy + x)) / a, out2 = -g * (l * yy - x + rho * (l * yy + x)) / b, round = g * sg * (yy + l * x);
            v1 = i1 * out1 + t1 * (round / a);
            v2 = i2 * out2 + t2 * (round / b);
            return v1.Good && v2.Good;
        }

        static double TimeOf(double x, double l)
        {
            double l2 = l * l, e = x * x - 1, near = Math.Abs(x - 1);
            if (near < 0.05)
            {
                // (near a parabola the closed form loses its figures: Battin's series)
                double z = Math.Sqrt(1 + l2 * e), eta = z - l * x, s1 = 0.5 * (1 - l - x * eta), term = 1, sum = 1;
                for (int n = 0; n < 200; n++)
                {
                    term *= (3.0 + n) * (1.0 + n) / (2.5 + n) * s1 / (n + 1);
                    sum += term;
                    if (Math.Abs(term) < 1e-15) break;
                }
                double q = 4.0 / 3 * sum;
                return 0.5 * (eta * eta * eta * q + 4 * l * eta);
            }
            double y = Math.Sqrt(Math.Abs(e)), zz = Math.Sqrt(1 + l2 * e), gg = x * zz - l * e, d;
            if (e < 0) d = Math.Acos(Math.Max(-1, Math.Min(1, gg)));
            else d = Math.Log(y * (zz - l * x) + gg);
            return (x - l * zz - d / y) / e;
        }

        /// <summary>Whether going from one place to another the way a body goes round (<paramref name="round"/>, its swing) is the long way.</summary>
        public static bool LongWay(V3 r1, V3 r2, V3 round) => V3.Dot(V3.Cross(r1, r2), round) < 0;

        // ---------------------------------------------------------------- out of a body's pull, and into it

        /// <summary>
        /// The speed needed at a place near a body for the craft to leave it with a given speed and direction (what is left far away):
        /// Battin's formula for a hyperbola through a point with a given way out.
        /// </summary>
        public static V3 LeaveWith(double mu, V3 at, V3 left)
        {
            double r = at.Size, w2 = left.Size2, w = Math.Sqrt(w2);
            V3 i = at / r, s = left / w, both = s + i; double m = both.Size;
            // (written so that it holds for a way out right behind it too, where the usual form divides nothing by nothing: it came out far
            // too cheap there, and the search for the cheapest way found those places)
            V3 u = m > 1e-9 ? both / m : V3.Cross(i, Math.Abs(i.Z) < 0.9 ? new V3(0, 0, 1) : new V3(1, 0, 0)).Unit;
            return (u * Math.Sqrt(m * m + 8 * mu / (r * w2)) + (s - i)) * (0.5 * w);
        }

        /// <summary>
        /// The same against what the game really does, which lets go of a body's pull all at once at a distance: the speed needed at a
        /// place for the craft to come out there with a given speed and direction. (A slow way out is an oval that only just reaches the
        /// edge: far away nothing would be left over at all.) <paramref name="edge"/> 0: as if the pull went on for ever.
        /// </summary>
        public static V3 LeaveWith(double mu, V3 at, V3 left, double edge)
        {
            double r = at.Size; if (!(edge > 1.02 * r)) return LeaveWith(mu, at, left);
            // (any slower and no path along the ground here comes out at all)
            double w2 = Math.Max(left.Size2, 1.001 * 2 * mu * r / (edge * (edge + r))), wide = edge * Math.Sqrt(w2), v = Math.Sqrt(w2 + 2 * mu * (1 / r - 1 / edge));
            V3 i = at / r, s = left.Size2 > 0 ? left.Unit : i, n = V3.Cross(i, s); if (n.Size < 1e-9) n = V3.Cross(i, Math.Abs(i.X) < 0.9 ? new V3(1, 0, 0) : new V3(0, 1, 0)); n = n.Unit;
            V3 j = V3.Cross(n, i); double turn = Math.Atan2(V3.Dot(s, j), V3.Dot(s, i)), lo = 0, hi = Math.PI;
            // (how steeply it must go from here, 0 straight up: the round it makes to the edge and the slant it comes out with there are together the turn wanted)
            for (int k = 0; k < 46; k++)
            {
                double a = 0.5 * (lo + hi), h = r * v * Math.Sin(a), up = v * Math.Cos(a), upOut = Math.Sqrt(Math.Max(0, w2 - h * h / (edge * edge)));
                double round = Math.Atan2(h * upOut / mu, h * h / (mu * edge) - 1) - Math.Atan2(h * up / mu, h * h / (mu * r) - 1);
                if (round + Math.Asin(Math.Min(1, h / wide)) < turn) lo = a; else hi = a;
            }
            double b = 0.5 * (lo + hi); return i * (v * Math.Cos(b)) + j * (v * Math.Sin(b));
        }

        /// <summary>The speed and direction left over far away on a path that leaves (nothing for one that does not).</summary>
        public static V3 GoesOff(Conic c)
        {
            if (c.Alpha >= 0) return new V3();
            double ce = -1 / c.E, se = Math.Sqrt(Math.Max(0, 1 - ce * ce));
            return (c.Low * ce + V3.Cross(c.H.Unit, c.Low) * se) * c.Left;
        }

        /// <summary>
        /// Where a craft coming in crosses the plane through the body's middle square to its way in, had the body no pull (the "B-plane"),
        /// from its place and speed anywhere on the way: what a small change of course moves in step with itself. One so slow that the
        /// body all but holds it (at Ike, most of all) has no such way in from far off: for it the plane square to its speed where it is,
        /// <paramref name="edge"/> how far out that is.
        /// </summary>
        public static V3 PassAt(double mu, V3 r, V3 v, out V3 along, out double fast, out double edge)
        {
            var c = new Conic(mu, r, v, 0); edge = double.PositiveInfinity;
            if (c.Left < 0.5 * v.Size) { along = v.Unit; fast = v.Size; edge = r.Size; return r.Off(along); }
            fast = c.Left;
            // the way in: the direction it came from, by the orbit's own shape
            V3 h = c.H.Unit, q = V3.Cross(h, c.Low);
            double ce = -1 / c.E, se = Math.Sqrt(Math.Max(0, 1 - ce * ce));
            // (far out before the low point it stands at the angle -acos(-1/e) from it, and comes from there)
            along = -(c.Low * ce - q * se);
            return V3.Cross(along, c.H) / fast;
        }

        public static V3 PassAt(double mu, V3 r, V3 v, out V3 along, out double fast) => PassAt(mu, r, v, out along, out fast, out _);

        /// <summary>
        /// Where it should cross that plane to pass the body at a given lowest distance, on an orbit with a given tilt (degrees against
        /// the body's axis; the least the way in allows where that is more). <paramref name="side"/>: past the north (1) or the south (-1).
        /// </summary>
        public static V3 PassFor(double mu, V3 along, double fast, double low, V3 axis, double tilt, int side, double edge = double.PositiveInfinity)
        {
            double far = low * Math.Sqrt(Math.Max(0, 1 + 2 * mu * (1 / low - 1 / edge) / (fast * fast)));
            V3 up = axis.Off(along);
            double lean = up.Size;
            up = lean > 1e-9 ? up / lean : V3.Cross(along, new V3(1, 0, 0)).Unit;
            double c = Math.Max(-1, Math.Min(1, Math.Cos(tilt * Math.PI / 180) / Math.Max(lean, 1e-9))), s = Math.Sqrt(1 - c * c) * (side < 0 ? -1 : 1);
            V3 h = up * c + V3.Cross(along, up) * s;
            return V3.Cross(along, h) * far;
        }

        // ---------------------------------------------------------------- looking for the least

        /// <summary>
        /// The least of a function of a few numbers near a start, by moving a simplex downhill (Nelder and Mead): needs no slopes and
        /// does not mind a kink.
        /// </summary>
        public static double[] Least(Func<double[], double> f, double[] start, double[] step, int most, double close)
        {
            int n = start.Length;
            var p = new double[n + 1][];
            var y = new double[n + 1];
            for (int i = 0; i <= n; i++) { p[i] = (double[])start.Clone(); if (i > 0) p[i][i - 1] += step[i - 1]; y[i] = Good(f(p[i])); }
            for (int turn = 0; turn < most; turn++)
            {
                Array.Sort(y, p);
                if (Math.Abs(y[n] - y[0]) <= close * (Math.Abs(y[0]) + 1e-12)) break;
                var mid = new double[n];
                for (int i = 0; i < n; i++) for (int k = 0; k < n; k++) mid[k] += p[i][k] / n;
                double[] Go(double far) { var q = new double[n]; for (int k = 0; k < n; k++) q[k] = mid[k] + far * (p[n][k] - mid[k]); return q; }
                double[] r = Go(-1); double yr = Good(f(r));
                if (yr < y[0]) { double[] e = Go(-2); double ye = Good(f(e)); if (ye < yr) { p[n] = e; y[n] = ye; } else { p[n] = r; y[n] = yr; } }
                else if (yr < y[n - 1]) { p[n] = r; y[n] = yr; }
                else
                {
                    double[] c = Go(yr < y[n] ? -0.5 : 0.5); double yc = Good(f(c));
                    if (yc < Math.Min(yr, y[n])) { p[n] = c; y[n] = yc; }
                    else for (int i = 1; i <= n; i++) { for (int k = 0; k < n; k++) p[i][k] = p[0][k] + 0.5 * (p[i][k] - p[0][k]); y[i] = Good(f(p[i])); }
                }
            }
            Array.Sort(y, p);
            return p[0];
        }

        static double Good(double v) => double.IsNaN(v) ? double.MaxValue : v;

        /// <summary>The solution of three equations in three unknowns (rows of the table); false where they do not settle it.</summary>
        public static bool Solve(V3 a, V3 b, V3 c, V3 right, out V3 x)
        {
            // (a, b, c are the columns)
            double det = V3.Dot(a, V3.Cross(b, c));
            x = new V3();
            if (Math.Abs(det) < 1e-300) return false;
            x = new V3(V3.Dot(right, V3.Cross(b, c)) / det, V3.Dot(a, V3.Cross(right, c)) / det, V3.Dot(a, V3.Cross(b, right)) / det);
            return x.Good;
        }
    }
}
