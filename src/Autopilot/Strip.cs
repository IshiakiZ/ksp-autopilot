using System;

namespace AutopilotMod
{
    /// <summary>A straight piece of ground to land and take off along: a runway, or a stretch of flat land. Told from the end that is reached first.</summary>
    public sealed class Strip
    {
        public readonly double Lat0, Lon0, Lat1, Lon1, High0, High1, Round;
        public double Long { get; }
        /// <summary>Half its width, metres; whether it is a built one.</summary>
        public double Half = 12; public bool Built; public string Name = "";
        /// <summary>Only from this end, since something stands before the other; and open water instead of ground.</summary>
        public bool OneWay, Wet;
        readonly V3 a, d, side;

        static V3 At(double lat, double lon) { double p = lat * Math.PI / 180, l = lon * Math.PI / 180; return new V3(Math.Cos(p) * Math.Cos(l), Math.Cos(p) * Math.Sin(l), Math.Sin(p)); }
        const double Deg = 180 / Math.PI;

        /// <param name="round">The radius of the world, metres; the heights are those of its two ends over the sea.</param>
        public Strip(double round, double lat0, double lon0, double high0, double lat1, double lon1, double high1)
        {
            Round = round; Lat0 = lat0; Lon0 = lon0; Lat1 = lat1; Lon1 = lon1; High0 = high0; High1 = high1; a = At(lat0, lon0); V3 b = At(lat1, lon1);
            d = (b - a * V3.Dot(a, b)).Unit; side = V3.Cross(d, a); Long = Math.Atan2(V3.Dot(b, d), V3.Dot(b, a)) * round;
        }
        /// <summary>From one end so far along a heading.</summary>
        public static Strip From(double round, double lat, double lon, double heading, double length, Func<double, double, double> high)
        {
            Go(round, lat, lon, heading, length, out double la, out double lo); return new Strip(round, lat, lon, high(lat, lon), la, lo, high(la, lo));
        }
        /// <summary>The same, landed on from the other end.</summary>
        public Strip Turned() => new Strip(Round, Lat1, Lon1, High1, Lat0, Lon0, High0) { Half = Half, Built = Built, Name = Name, OneWay = OneWay, Wet = Wet };

        /// <summary>Where a place lies from its beginning: metres along it (under 0: before it), and metres to its right.</summary>
        public void Place(double lat, double lon, out double along, out double right)
        {
            V3 p = At(lat, lon); right = Math.Asin(Math.Max(-1, Math.Min(1, V3.Dot(p, side)))) * Round; along = Math.Atan2(V3.Dot(p, d), V3.Dot(p, a)) * Round;
        }
        /// <summary>The place so far along and to the right of its line.</summary>
        public void Spot(double along, double right, out double lat, out double lon)
        {
            double x = along / Round, y = right / Round; V3 p = (a * Math.Cos(x) + d * Math.Sin(x)) * Math.Cos(y) + side * Math.Sin(y);
            lat = Math.Asin(Math.Max(-1, Math.Min(1, p.Z))) * Deg; lon = Math.Atan2(p.Y, p.X) * Deg;
        }
        /// <summary>Its heading, degrees from north to the east, so far along it.</summary>
        public double Heading(double along)
        {
            double x = along / Round; V3 p = a * Math.Cos(x) + d * Math.Sin(x), on = d * Math.Cos(x) - a * Math.Sin(x), east = V3.Cross(new V3(0, 0, 1), p).Unit, north = V3.Cross(p, east);
            return Math.Atan2(V3.Dot(on, east), V3.Dot(on, north)) * Deg;
        }
        /// <summary>Its surface's height over the sea so far along it.</summary>
        public double High(double along)
        {
            // (a built one is flat, the world round under it: its middle lies a little nearer to the sea than its ends)
            double x = Math.Max(0, Math.Min(Long, along)); return High0 + (High1 - High0) * x / Math.Max(1, Long) - (Built ? x * (Long - x) / (2 * Round) : 0);
        }

        // ---------------------------------------------------------------- over the ground, from place to place

        /// <summary>The heading from one place to another, the short way, and how far that is.</summary>
        public static double Toward(double round, double lat0, double lon0, double lat1, double lon1, out double far)
        {
            V3 p = At(lat0, lon0), q = At(lat1, lon1); far = Math.Atan2(V3.Cross(p, q).Size, V3.Dot(p, q)) * round;
            V3 east = V3.Cross(new V3(0, 0, 1), p); if (east.Size < 1e-9) return 0; east = east.Unit; V3 north = V3.Cross(p, east); return Math.Atan2(V3.Dot(q, east), V3.Dot(q, north)) * Deg;
        }
        /// <summary>The place so far from another along a heading.</summary>
        public static void Go(double round, double lat, double lon, double heading, double far, out double la, out double lo)
        {
            V3 p = At(lat, lon), east = V3.Cross(new V3(0, 0, 1), p).Unit, north = V3.Cross(p, east), on = east * Math.Sin(heading / Deg) + north * Math.Cos(heading / Deg), q = p * Math.Cos(far / round) + on * Math.Sin(far / round);
            la = Math.Asin(Math.Max(-1, Math.Min(1, q.Z))) * Deg; lo = Math.Atan2(q.Y, q.X) * Deg;
        }
    }

    /// <summary>
    /// The way in to a strip: straight to one of two circles that touch its line at a point well before it, round that until the line is
    /// reached, and down the line. Told in metres along the line (under 0: before the strip) and to its right, headings against the line's.
    /// </summary>
    public sealed class WayIn
    {
        /// <summary>Where on the line the circle ends, and how wide it is.</summary>
        public double Joins, Wide;
        /// <summary>Which circle: the one to the right of the line (1) or to its left (-1); 0: not chosen yet.</summary>
        public int Side;
        /// <summary>On the line for good; round the circle now.</summary>
        public bool Line, Rounds;
        /// <summary>Round and round the circle for now: too high yet to go down the line.</summary>
        public bool Hold;
        /// <summary>So many times past the end of the circle and round it again before it goes down the line: for a glide with height to lose.</summary>
        public int Loops;
        /// <summary>For a glide: the height left over on the shortest way in there is from where this one was chosen, metres; under 0 it is out of reach.</summary>
        public double Spare;
        /// <summary>Just past the end of the circle, to go round it once more.</summary>
        public bool Past;
        bool close;
        /// <summary>A way round first, for a glide with height to lose: so many metres more at a heading (against the line's, degrees), before it turns in.</summary>
        public double Lead, Aside;
        /// <summary>The heading to go against the line's, degrees; how fast that turns, radians for each metre; what is left to the beginning of the strip, metres; and how much of the circle, degrees.</summary>
        public double Heading, Turns, Left, Arc;
        const double Deg = 180 / Math.PI;

        static double Turn(double a) { a %= 2 * Math.PI; return a < 0 ? a + 2 * Math.PI : a; }

        /// <summary>What it is by one of the circles: the heading (radians), the length left, and the turn still to make.</summary>
        void By(int s, double x, double y, out double heading, out double left, out double arc, out bool on)
        {
            double cx = -Joins - x, cy = s * Wide - y, far = Math.Sqrt(cx * cx + cy * cy), to = Math.Atan2(cy, cx); on = far < Wide * 1.03;
            // (inside it: along it, and outward by what is missing)
            heading = far >= Wide ? to - s * Math.Asin(Wide / far) : to - s * (Math.PI / 2 + Math.Min(0.7, 2.5 * (1 - far / Wide)));
            double along = to - s * Math.PI / 2; arc = Turn(on ? -s * along : -s * heading); if (arc > 2 * Math.PI - 0.06) arc = 0;
            left = Math.Sqrt(Math.Max(0, far * far - Wide * Wide)) + Wide * arc + Joins;
        }

        /// <param name="course">The way it goes now, against the line's, degrees.</param>
        /// <param name="ahead">How far ahead on the line it aims, metres.</param>
        public void Look(double x, double y, double course, double ahead)
        {
            if (!Line && Lead > 0) { Rounds = false; Turns = Arc = 0; Heading = Aside; Left = Lead + Joins; return; }
            if (!Line)
            {
                By(1, x, y, out double h1, out double l1, out double a1, out bool o1); By(-1, x, y, out double h2, out double l2, out double a2, out bool o2);
                // (turning round to it first costs way too)
                double t1 = l1 + Wide * Math.Abs(World.Wrap(h1 * Deg - course)) / Deg, t2 = l2 + Wide * Math.Abs(World.Wrap(h2 * Deg - course)) / Deg;
                if (Side == 0) Side = t1 <= t2 ? 1 : -1; else if (!(Side > 0 ? o1 : o2)) { if (Side > 0 && t2 < t1 - 1.5 * Wide) Side = -1; else if (Side < 0 && t1 < t2 - 1.5 * Wide) Side = 1; }
                bool on = Side > 0 ? o1 : o2; double arc = Side > 0 ? a1 : a2; Rounds = on; Arc = arc * Deg;
                // (past the end of the circle: once less from then on, and not onto the line until it is clear of that place)
                if (on) { if (arc < 0.35) close = true; else if (close && arc > Math.PI) { close = false; if (Loops > 0) { Loops--; Past = true; } } if (arc < 2 * Math.PI - 0.35) Past = false; }
                Heading = World.Wrap((Side > 0 ? h1 : h2) * Deg); Left = Side > 0 ? l1 : l2; Turns = on ? Side / Wide : 0;
                double off = Math.Abs(World.Wrap(course));
                // (near the strip only when it is as good as in line with it already)
                if (!Hold && Loops == 0 && !Past && x < 0 && x > -Joins - 0.6 * Wide && Math.Abs(y) < (x < -0.35 * Joins ? 0.12 * Wide + 40 : 12) && off < (x < -0.35 * Joins ? 14 : 2)) Line = true; else return;
            }
            Rounds = false; Turns = 0; Arc = 0; Heading = -Math.Atan(y / Math.Max(1, ahead)) * Deg; Left = -x;
        }

        public WayIn Copy() => (WayIn)MemberwiseClone();
        /// <summary>The way in as it will be flown from here, gone through on paper: how long it is to the strip, metres, each metre of a turn counted as so many straight on.</summary>
        /// <param name="round">How tight it turns down at the strip, metres.</param>
        /// <param name="up">How much wider here, where the air is thinner and it goes faster for that (e to the power of this), and how much of that goes with each metre flown.</param>
        /// <param name="more">What a metre of its tightest turn costs, against one straight on.</param>
        public double Flown(double x, double y, double course, double round, double up, double down, double more, double step = 150)
        {
            WayIn w = Copy(); double all = 0, went = 0;
            while (all < 120000)
            {
                w.Look(x, y, course, 500); if (w.Line) return all - x; w.Lead -= step;
                double most = step / (round * Math.Exp(Math.Max(0, up - down * went))) * Deg, by = Math.Max(-most, Math.Min(most, World.Wrap(w.Heading + 0.5 * step * w.Turns * Deg - course))), of = by / most; course = World.Wrap(course + by);
                x += step * Math.Cos(course / Deg); y += step * Math.Sin(course / Deg); all += step * (1 + (more - 1) * of * of); went += step;
            }
            return all;
        }
    }
}
