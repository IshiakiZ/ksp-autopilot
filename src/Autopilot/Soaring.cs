using System;

namespace AutopilotMod
{
    /// <summary>
    /// A glide in to a strip with nothing to push it. It is flown at one speed as the air feels it, which is a good deal faster over the ground
    /// where the air is thin; its height is counted with what its speed is worth; and the way in is the one on which that is just used up, gone
    /// through on paper beforehand and again as it goes, with what it shows of how steeply it really comes down.
    /// </summary>
    public sealed class Soaring
    {
        /// <summary>The slope over the last stretch, where it slows down.</summary>
        public const double Low = 0.052;
        const double Deg = 180 / Math.PI;
        /// <summary>The speed it lands at and the one it comes down with, both as at the strip, m/s; how far before the strip it begins to slow, and how far past its beginning it comes down, metres.</summary>
        public double Near = 60, Swift = 85, Floats = 1500, Aims = 60;
        /// <summary>Metres down for each one along, straight on; what a metre of a turn costs against one straight on; the pull, m/s2; and how much faster it goes here than at the strip for the same feel of the air.</summary>
        public double Steep = 0.25, Rounds = 1.25, Pull = 9.81, Thin = 1;
        /// <summary>The circle it comes round onto the line on, metres across from its middle.</summary>
        public double Wide = 2000;
        /// <summary>How much more steeply it comes down than on paper, straight on and in a turn.</summary>
        public double Real = 1, Bent = 1;
        /// <summary>Worked out at least once.</summary>
        public bool Ready;
        double kept = double.NaN, keptAt, asked, last; bool turns;

        public static double Faster = 1.15, Margin = 1.03, Spares = 0.2, Outs = 0.02, Moves = 60; public static bool Leads = true; public static double[] Bigs = { 1, 1.2, 1.45, 1.75, 2.1 };
        static double Cut(double x, double a, double b) => x < a ? a : x > b ? b : x;

        /// <summary>Worked out again from the craft's wings, its weight (kN), the height it has and that of the strip, metres over the sea.</summary>
        public void Numbers(WingTable w, AirTable air, double weight, double pull, double high, double ground, double near, double widest, double strip)
        {
            Ready = true; Near = near; Swift = Faster * near; Pull = pull; double thick = Math.Max(1e-6, air.Density(ground)), over = Math.Max(0, high - ground); double Fast(double h) => Swift * Math.Sqrt(thick / Math.Max(1e-6, air.Density(ground + h))); Thin = Fast(over) / Swift;
            double Falls(double h, double fast, double bank) => w.Falls(weight, Math.Max(1e-6, air.Density(ground + h)), air.Sound(ground + h), fast, bank, widest);
            double on = 0, round = 0; foreach (double h in new[] { 0.15, 0.5, 0.85 }) { on += Falls(h * over, Fast(h * over), 0) / 3; round += Falls(h * over, Fast(h * over), 33) / 3; }
            double slows = pull * (Falls(0, 0.5 * (Swift + near), 0) * Real - Low);
            Steep = Margin * on * Real; Rounds = Cut(round * Bent / Math.Max(0.02, on * Real), 1.05, 1.7); Floats = Cut((Swift * Swift - 1.1 * near * near) / (2 * Math.Max(0.4, slows)), 300, 4000); Aims = Cut(0.2 * strip, 60, 500);
            double turn = Fast(Cut(0.35 * over, 200, 2500)); Wide = Math.Max(600, turn * turn / (pull * Math.Tan(33 / Deg)));
        }

        public Soaring Copy() => (Soaring)MemberwiseClone();
        /// <summary>Its height over the strip with what its speed is worth over the one it comes down with, metres.</summary>
        public double Has(double high, double fast) => high + (fast * fast - Swift * Swift) / (2 * Pull);
        /// <summary>What of that it should have with so much way left: steep down to a point before the strip, nearly level from there.</summary>
        public double Wants(double left) { double end = Floats - 190 - Aims, first = end - (end + Aims) * Low / Math.Max(Low + 0.02, Steep); return Math.Max(Math.Max(0, left + Aims) * Low, (left - first) * Steep); }
        /// <summary>A way in as it will be flown from where it is, metres, its turns counted at what they cost: wide ones up here, where it goes faster, tighter ones further down.</summary>
        public double Way(WayIn w, double x, double y, double course, double high, double fast)
        {
            double up = 2 * Math.Log(Math.Max(1, Math.Max(Thin, fast / Swift))); return w.Flown(x, y, course, Swift * Swift / (Pull * 0.85), up, up * Steep / Math.Max(300, high), Sharps);
        }
        /// <summary>Far enough before the strip still, on the line to it, to swing out of the way once more where it is too high.</summary>
        public bool Swings(double left) => left > Floats + 1500;
        /// <summary>Under so much height left over on the shortest way in the strip is out of reach (the way as told ends some way down it, and is a little steeper than it flies).</summary>
        public double Short(double high) => -250 - 0.15 * Math.Max(0, high);
        /// <summary>The height it has to begin to pull its nose up at, falling so fast, m/s: it answers more than half a second late, and pulls a good g against that.</summary>
        public double Rises(double falls) => Math.Max(1.6 * falls, 0.6 * falls + falls * falls / (2.2 * Pull));
        /// <summary>What a metre of its tightest turn costs against one straight on.</summary>
        public double Sharps => 1 + 1.7 * (Rounds - 1);
        /// <summary>What once round the circle costs, metres.</summary>
        public double Loop(double wide) => 2 * Math.PI * wide * Steep * Rounds;
        /// <summary>The speed to go at, m/s: that of a glide in this air, a little more where it has height to lose and a little less where it lacks some.</summary>
        public double Quick(double over, double left) => Swift * Thin * Cut(1 + 0.35 * over / (0.25 * Wants(left) + 150), 0.9, 1.2);

        /// <summary>The best way in to one end of the strip from where it is (metres along the line and to its right, its heading against the line's), and what is against it.</summary>
        /// <param name="high">Its height over the strip, metres.</param>
        /// <param name="now">The way it is on, if it is one to this end: another has to be better by more than a little.</param>
        public WayIn Judge(double x, double y, double course, double high, double fast, WayIn now, out double worst)
        {
            double has = Has(high, fast), spare = double.MinValue, most = double.MinValue, least = double.MaxValue; WayIn best = null; bool past = now != null && now.Past;
            void Try(WayIn w, double more)
            {
                double way = Way(w, x, y, course, high, fast), off = has - Wants(way), loop = Loop(w.Wide); spare = Math.Max(spare, off); most = Math.Max(most, off); Weigh(w, way, off, more); if (w.Lead > 0 || off < 0.6 * loop) return;
                // (higher than that by once round the circle: round it as often as uses that up)
                int whole = (int)(off / loop); for (int n = Math.Max(1, whole); n <= whole + 1; n++) { var r = new WayIn { Joins = w.Joins, Wide = w.Wide, Side = w.Side, Loops = n, Past = past }; way = Way(r, x, y, course, high, fast); Weigh(r, way, has - Wants(way), more + 20 * n); }
            }
            void Weigh(WayIn w, double way, double off, double more)
            {
                double cost = (off < 0 ? -4 * off : 0.8 * off) + more + 0.02 * way + Outs * w.Joins + 0.7 * Math.Max(0, Spares * has - spare);
                if (now != null && now.Side != 0) cost += (w.Loops != now.Loops ? 40 : 0) + (w.Side != now.Side ? 150 : 0) + (w.Lead > 0 != now.Lead > 0 ? 40 : w.Lead > 0 ? Math.Min(60, Math.Abs(World.Wrap(w.Aside - now.Aside))) : 0) + Math.Min(Moves, 0.08 * (Math.Abs(w.Joins - now.Joins) + Math.Abs(w.Wide - now.Wide)));
                if (cost < least) { least = cost; best = w; }
            }
            // (its height is never used up quite as told: rather a way that can still be cut short by a fifth than one that cannot, and rather a wide circle near by, which can be made narrower as it goes, than a line joined far out)
            for (int side = -1; side <= 1; side += 2) { spare = double.MinValue; foreach (double big in Bigs) for (double j = Floats + 500; j <= Floats + 9500; j += j < Floats + 4400 ? 500 : 1000) Try(new WayIn { Joins = j, Wide = Wide * big, Side = side, Past = past }, 0); }
            // (too high for the straight ways in and not high enough for once round: out of the way first)
            if (Leads && spare > 60) for (int side = -1; side <= 1; side += 2) foreach (double j in new[] { Floats + 500, Floats + 2000 }) foreach (double lead in new[] { 700.0, 1700, 3500, 6000 }) for (double a = -150; a <= 180; a += 30) Try(new WayIn { Joins = j, Wide = Wide, Side = side, Lead = lead, Aside = a, Past = past }, 30 + 0.02 * lead);
            worst = least; if (best != null) best.Spare = most;
            return best;
        }

        /// <summary>The height over the sea, with all its speed is worth, to come over a strip with: enough for the way in from there, whichever way it goes by then and at whichever end it is.</summary>
        public static double Comes(WingTable w, AirTable air, double weight, double pull, double ground, double near, double widest, double strip)
        {
            double low = 1200, high = 16000, found = high;
            for (int i = 0; i < 6; i++)
            {
                double h = 0.5 * (low + high), worst = 0; var s = new Soaring(); s.Numbers(w, air, weight, pull, ground + h, ground, near, widest, strip); double fast = s.Swift * s.Thin;
                for (int n = 0; n < 12; n++) for (int far = 0; far < 2; far++)
                {
                    double course = 30 * n - 180, least = double.MaxValue;
                    for (int side = -1; side <= 1; side += 2) { var way = new WayIn { Joins = s.Floats + 500, Wide = s.Wide, Side = side }; least = Math.Min(least, Math.Min(s.Way(way, far * strip, 0, course, h, fast), s.Way(way, strip - far * strip, 0, World.Wrap(course + 180), h, fast))); }
                    worst = Math.Max(worst, s.Wants(least));
                }
                if (s.Has(h, fast) > 1.05 * worst + 100) { high = h; found = h + fast * fast / (2 * pull); } else low = h;
            }
            return ground + found;
        }

        /// <summary>What it shows as it goes: its height with what its speed is worth, against what the paper says it loses at that bank (metres for each one along, `falls`).</summary>
        public void Learn(double now, double high, double fast, double bank, double falls)
        {
            double e = high + fast * fast / (2 * Pull), dt = now - last; last = now; bank = Math.Abs(bank); bool t = bank > 19;
            if (dt <= 0 || dt > 1 || bank > 60 || bank > 14 && bank < 24) { kept = double.NaN; return; }
            if (double.IsNaN(kept) || t != turns) { kept = e; keptAt = now; asked = 0; turns = t; return; }
            asked += falls * fast * dt; if (now - keptAt < 4 || asked < 20) return;
            double found = Cut((kept - e) / asked, 0.7, 1.7); if (t) Bent += (found - Bent) * 0.3; else Real += (found - Real) * 0.3; kept = e; keptAt = now; asked = 0;
        }
        public void Forget() { kept = double.NaN; }
    }
}
