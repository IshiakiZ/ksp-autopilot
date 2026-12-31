using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>One leg of a trip, reckoned beforehand: what it is, what it costs, when it begins and how long it takes.</summary>
    public sealed class Leg
    {
        public string What = "";
        /// <summary>Metres a second; the time it begins; seconds it takes.</summary>
        public double Speed, When, Takes;
        /// <summary>The world the leg is flown round, and the way from one world to the next where it is one.</summary>
        public World Round, To; public Conic Path, Bent; public double Leaves, There, MidAt = double.NaN;
        public bool Lost;
        public int Stop;
        /// <summary>Flown or driven over the ground of the world it is on: how far, metres (0: a leg through space).</summary>
        public double Far;
    }

    /// <summary>What the reckoning starts from, and what it has to know of the craft; taken on the game's thread, read on another.</summary>
    public sealed class Start
    {
        public World At; public bool Landed; public double Lat, Lon; public Conic Path; public double Now;
        public double Speed; public int Chutes, Shields; public bool Engine = true;
        /// <summary>It is a plane that stands ready to go, and how far its fuel takes it, metres (not a number: not known yet); it is a car; what its engines give for a leap over a world without air, m/s for each second; it hangs in the air, from rotors or (not so) on engines; it is a boat that floats.</summary>
        public bool Plane, Car, Hangs, Turns, Boat; public double Range = double.NaN, Push;
        public readonly Dictionary<Guid, KeyValuePair<World, Conic>> Craft = new Dictionary<Guid, KeyValuePair<World, Conic>>();
    }

    /// <summary>
    /// A whole trip reckoned before it is flown, leg by leg, with the same planner that flies it: for the window's list, its chart and
    /// the one number that matters in the hangar, whether the fuel will do.
    /// </summary>
    public static class Legs
    {
        /// <summary>From the ground into a low orbit: the orbit's own speed less the ground's, and what the air and the climb take.</summary>
        public static double Up(World w)
        {
            double round = Astro.Round(w.Mu, w.Radius + w.Low), ground = Math.Abs(w.Spin) * w.Radius;
            if (w.Air <= 0) { double top = w.Radius + w.Low, sum = w.Radius + top; return 1.06 * (Math.Sqrt(2 * w.Mu * top / (w.Radius * sum)) + round * (1 - Math.Sqrt(2 * w.Radius / sum))); }
            double p = Math.Min(w.Pressure, 6);
            return round - ground + (1.02 + 0.07 * p * p) * Math.Sqrt(2 * w.Gravity * w.Air);
        }

        public static List<Leg> Of(IList<Stop> stops, int on, double worth, Start from, Func<bool> quit)
        {
            var legs = new List<Leg>(); World at = from.At; bool landed = from.Landed; double t = from.Now, used = 0; Conic orbit = landed ? null : from.Path; int stop = on;
            if (at == null) return legs;
            // (going up, or thrown: what is still missing of a low orbit, not a burn out of a path that ends in the ground)
            double still = 0; if (!landed && orbit.Alpha > 0 && orbit.PeR < at.Radius + 0.9 * Math.Max(at.Air, Math.Min(at.Hills, 3000))) { V3 up = orbit.R0.Unit; double level = orbit.V0.Off(up).Size, need = Astro.Round(at.Mu, at.Radius + at.Low); still = Math.Max(20, Math.Min(Up(at), 1.05 * (need - level) + 0.3 * Math.Sqrt(2 * at.Gravity * Math.Max(0, at.Radius + at.Low - orbit.R0.Size)))); orbit = null; }
            double r = landed || orbit == null || orbit.Alpha <= 0 ? at.Radius + at.Low : orbit.PeR;
            Leg Add(string what, double speed, double takes) { var l = new Leg { What = what, Speed = speed, When = t, Takes = takes, Round = at, Stop = stop }; legs.Add(l); used += speed; t += takes; return l; }
            // (a round orbit to reckon from: in the plane of what is wanted next, as a launch would take it)
            Conic Round(World w, double size, V3 plane) { V3 n = plane.Unit; V3 x = V3.Cross(n, new V3(0, 0, 1)); if (x.Size < 1e-3) x = new V3(1, 0, 0); x = x.Unit; return new Conic(w.Mu, x * size, V3.Cross(n, x) * Astro.Round(w.Mu, size), t); }

            double la0 = from.Lat, lo0 = from.Lon; bool known = from.Landed;
            for (; stop < stops.Count; stop++)
            {
                if (quit != null && quit()) return legs;
                Stop s = stops[stop]; World goal = null; Conic them = null; List<World> its = null;
                if (s.Want == Want.Meet || s.Want == Want.Dock) { if (from.Craft.TryGetValue(s.Craft, out KeyValuePair<World, Conic> c)) { goal = c.Key; them = c.Value; its = them != null ? Drift.Rounds(s.CraftName, goal, them, from.Now) : null; if (its != null && its.Count > 0) goal = its[0].Over; } }
                else { World w = at; while (w.Over != null) w = w.Over; goal = Find(w, s.World); }
                if (goal == null) { legs.Add(new Leg { What = "Can't find " + (s.CraftName.Length > 0 ? s.CraftName : s.World), Lost = true, Stop = stop, Round = at, When = t }); return legs; }
                double fast = double.NaN;
                if (still > 0) { double left = still; still = 0; if (!(goal == at && s.Want == Want.Land)) Add("Up into orbit", left, 300); }
                if (landed && goal == at && s.Want == Want.Land && s.Spot && known)
                {
                    // (on the world it stands on: over its ground on wheels, through its air on wings, or in one leap)
                    double far = at.Apart(la0, lo0, s.Lat, s.Lon); bool flies = from.Plane && at.Air > 0, drives = from.Car && (far < 60000 || from.Push < 1.2 * at.Gravity), hangs = from.Hangs && (at.Air > 0 || !from.Turns); if (far < (flies || drives || hangs || from.Boat ? 12 : 2500)) continue;
                    if (drives) { Add("Drive there", 0, far / 12).Far = far; la0 = s.Lat; lo0 = s.Lon; continue; }
                    if (flies) { Add("Fly there", 0, far / 180).Far = far; la0 = s.Lat; lo0 = s.Lon; continue; }
                    if (from.Boat && !hangs) { Add("Sail there", 0, far / 15).Far = far; la0 = s.Lat; lo0 = s.Lon; continue; }
                    if (hangs) { Leg l = Add("Fly there", from.Turns ? 0 : at.Gravity * (far / 55 + 45), far / (from.Turns ? 35 : 55)); if (from.Turns) l.Far = far; la0 = s.Lat; lo0 = s.Lon; continue; }
                    if (at.Air <= 0 && at.Ground && far < 1.1 * at.Radius && from.Push > 1.25 * at.Gravity)
                    {
                        double half = Math.Sin(0.5 * far / at.Radius), heavy = from.Push / at.Gravity, leap = 2.15 * (1 + 1.25 / (heavy * heavy)) * Math.Sqrt(2 * at.Mu / at.Radius * half / (1 + half)) + 40 + 15 * at.Gravity;
                        if (leap < 2.3 * Astro.Round(at.Mu, at.Radius + at.Low) + 60) { Add("Leap there", leap, 2.2 * Math.Sqrt(2 * far / at.Gravity)); la0 = s.Lat; lo0 = s.Lon; continue; }
                    }
                }
                known = false; if (s.Want == Want.Land && s.Spot) { la0 = s.Lat; lo0 = s.Lon; known = true; }
                if (landed)
                {
                    Add("Launch from " + at.Told, Up(at), at.Air > 0 ? 400 : 250); landed = false; r = at.Radius + at.Low; orbit = null; t += 0.5 * 2 * Math.PI * Math.Sqrt(r * r * r / at.Mu);
                }
                // (to a craft or an asteroid that goes round the star: straight to it, as to a planet)
                if (its != null && its.Count > 0 && at != goal && at.Under(goal))
                {
                    List<World> chain = Ways.Chain(at, goal);
                    Way way = Window(at, null, r, goal, its, s, t + 1800, worth, quit, out World it);
                    if (way == null) { legs.Add(new Leg { What = "Couldn't find a way to " + s.CraftName, Lost = true, Stop = stop, Round = at, When = t }); return legs; }
                    t = way.Leaves; Leg l = Add("To " + s.CraftName, way.Out + way.Mid, way.There - way.Leaves); Tell(l, way, chain[chain.Count - 1].Path, goal, it);
                    at = goal; Add(s.Want == Want.Dock ? "Dock with " + s.CraftName : "Meet " + s.CraftName, way.In + 40, 3600); r = it.Path.PeR; orbit = it.Path; continue;
                }
                for (int hops = 0; at != goal && hops < 8; hops++)
                {
                    if (goal.Under(at) && !double.IsNaN(fast) && fast > 0)
                    {
                        // (come from outside and on to a moon of it at once: past the planet as far out as the moon keeps, the way it goes round)
                        World to = Sky.Toward(at, goal); double d = to.Path.PeR, there = Math.Sqrt(fast * fast + 2 * at.Mu / d);
                        double esc = Math.Sqrt(fast * fast + 2 * at.Mu / Math.Min(at.Reach, 20 * d)); Add("To " + to.Told, 30, (Math.Min(at.Reach, 1e12) - d) / Math.Max(esc, 1));
                        // (where on its own way the moon is then is not to be chosen: the mean of all, which for a round one is its speed and no more. Gilly's
                        // long one took 1,260 m/s where 994 had been told.)
                        double meets = 0, lean = 0.5 * Math.Sin(to.Path.Tilt(World.Axis) * Math.PI / 180);
                        for (int k = 0; k < 12; k++)
                        {
                            to.Path.At(t + k * to.Path.Period / 12, out V3 mr, out V3 mv); V3 up = mr.Unit; double rise = V3.Dot(mv, up), along = mv.Off(up).Size, comes = Math.Sqrt(fast * fast + 2 * at.Mu / mr.Size) - along;
                            meets += Math.Sqrt(comes * comes + rise * rise + lean * lean * along * along) / 12;
                        }
                        fast = meets; at = to;
                    }
                    else if (goal.Under(at))
                    {
                        World to = Sky.Toward(at, goal); Conic o = orbit != null && orbit.Alpha > 0 && orbit.ApR < at.Reach ? orbit : Round(at, r, to.Path.H.Z < 0 ? -to.Path.H : to.Path.H); World here = at;
                        double span = Math.Min(Ways.Again(o, to.Path) * 1.05, Math.Max(1.05 * o.Period, Math.Min(to.Path.Period * 0.2, 90000)));
                        Way way = Ways.Find(o, to.Path, t + 100, span, (int)Math.Max(60, Math.Min(300, span / Math.Min(o.Period, to.Path.Period) * 60)), (x, dv) => dv.Size, m => StopCost(to, goal, s, from.Chutes, m.Size), worth, double.MaxValue, 0.3, 1.9, quit);
                        if (way == null) { legs.Add(new Leg { What = "Couldn't find a way to " + to.Told, Lost = true, Stop = stop, Round = at, When = t }); return legs; }
                        t = way.Leaves; Leg l = Add("To " + to.Told, way.Out + way.Mid, way.There - way.Leaves); Tell(l, way, o, here, to);
                        at = to; t = way.There; fast = way.Meets.Size;
                    }
                    else
                    {
                        World common = Sky.Common(at, goal);
                        if (common == goal || at.Over != common && common == null)
                        {
                            World over = at.Over; double far = at.Path.PeR, other = over == goal ? (s.Want == Want.Land ? over.Radius + (over.Air > 0 ? 0.4 * over.Air : over.Low) : over.Radius + (double.IsNaN(s.Low) ? over.Low : s.Low)) : Math.Min(0.6 * over.Reach, 1.6 * far);
                            double left = Math.Abs(Astro.Round(over.Mu, far) - Astro.SpeedBetween(over.Mu, far, other)), a = 0.5 * (far + other); World here = at;
                            Leg l = Add(over == goal ? "Back to " + over.Told : "Leave " + at.Told, Ways.Between(at, left, r, r), Math.PI * Math.Sqrt(a * a * a / over.Mu)); l.To = over;
                            // (drawn as the half ellipse it is, from where the moon is then)
                            V3 p = here.Path.PlaceAt(l.When); l.Round = over; l.Path = new Conic(over.Mu, p, V3.Cross(here.Path.H.Unit, p).Unit * Astro.SpeedBetween(over.Mu, p.Size, other), l.When); l.Leaves = l.When; l.There = l.When + l.Takes;
                            at = over; r = other; orbit = null; fast = Math.Sqrt(Math.Max(0, 2 * over.Mu / other - 2 * over.Mu / (far + other) * 1.0) - 2 * over.Mu / other + 1e-9); fast = 0;
                            // (it comes in on an ellipse, not from outside: what stopping there takes is its speed at the low point less a round orbit's)
                            if (at == goal) { Arrive(s, at, Astro.SpeedBetween(over.Mu, other, far) - Astro.Round(over.Mu, other), other); fast = double.NaN; }
                        }
                        else
                        {
                            World to = Sky.Toward(common, goal), here = at; List<World> chain = Ways.Chain(at, common); World top = chain[chain.Count - 1];
                            Way way = Window(at, null, r, common, to, goal, s, from.Chutes, t + 1800, worth, quit);
                            if (way == null) { legs.Add(new Leg { What = "Couldn't find a way to " + to.Told, Lost = true, Stop = stop, Round = at, When = t }); return legs; }
                            t = way.Leaves; Leg l = Add("To " + to.Told, way.Out + way.Mid, way.There - way.Leaves); Tell(l, way, top.Path, common, to);
                            at = to; t = way.There; fast = way.Meets.Size;
                        }
                    }
                }
                // ---- there: from outside, or round it already
                if (s.Want == Want.Pass) { orbit = null; r = at.Radius + at.Low; continue; }
                double low = at.Radius + (double.IsNaN(s.Low) ? at.Low : s.Low), high = Math.Max(low, at.Radius + (!double.IsNaN(s.High) ? s.High : low - at.Radius));
                if (!double.IsNaN(fast))
                {
                    if (s.Want == Want.Orbit) { Add("Into orbit", Ways.Between(at, fast, low, Math.Min(high, 0.9 * at.Reach)), 0); r = low; orbit = null; continue; }
                    double park = at.Radius + at.Low, halt = Ways.Between(at, fast, park, park); Arrive(s, at, halt, park);
                    if (s.Want == Want.Land) { landed = true; continue; }
                    r = park;
                }
                else if (s.Want == Want.Land)
                {
                    if (legs.Count > 0 && legs[legs.Count - 1].What.StartsWith("Land", StringComparison.Ordinal) && legs[legs.Count - 1].Stop == stop) { landed = true; continue; }
                    Down(s, at); landed = true; continue;
                }
                else if (s.Want == Want.Orbit)
                {
                    double a = r, b = orbit != null && orbit.Alpha > 0 ? orbit.ApR : r;
                    double cost = Math.Abs(Astro.SpeedBetween(at.Mu, a, high) - Astro.SpeedBetween(at.Mu, a, b)) + Math.Abs(Astro.SpeedBetween(at.Mu, high, low) - Astro.SpeedBetween(at.Mu, high, a));
                    if (cost > 3) Add("Change the orbit", cost, 1.5 * Math.PI * Math.Sqrt(high * high * high / at.Mu)); r = low; orbit = null; continue;
                }
                if (them != null)
                {
                    double a = r, b = them.ApR, cost = Math.Abs(Astro.SpeedBetween(at.Mu, a, b) - Astro.Round(at.Mu, a)) + Math.Abs(Astro.Round(at.Mu, b) - Astro.SpeedBetween(at.Mu, b, a));
                    Add(s.Want == Want.Dock ? "Dock with " + s.CraftName : "Meet " + s.CraftName, cost + 40, 3 * them.Period); r = them.PeR; orbit = them;
                }
            }
            return legs;

            void Arrive(Stop s, World w, double halt, double size)
            {
                bool direct = s.Want == Want.Land && w.Air > 0 && (from.Chutes > 0 || from.Shields > 0) && from.Speed - used < halt + 160;
                if (!direct) Add("Into orbit", halt, 0);
                r = size;
                if (s.Want == Want.Land) Down(s, w);
            }
            void Down(Stop s, World w)
            {
                // (thin air leaves it too fast for parachutes: the engine has to slow it first. On Duna that took 790 m/s, where 460 had been said.)
                double round = Astro.Round(w.Mu, w.Radius), cost = w.Air <= 0 ? 1.15 * round : w.Pressure < 0.25 ? 120 + 0.7 * round : from.Chutes > 0 ? 90 : 120 + Math.Min(0.35 * round, 700 / Math.Max(0.1, Math.Sqrt(w.Pressure)));
                Add(s.Said(n => w.Told), cost, 1500);
            }
        }

        // ---------------------------------------------------------------- the way to another world

        public static double LowR(World w, Stop s) => w.Radius + (double.IsNaN(s.Low) ? w.Low : s.Low);
        public static double HighR(World w, Stop s) => Math.Max(LowR(w, s), w.Radius + (!double.IsNaN(s.High) ? s.High : double.IsNaN(s.Low) ? w.Low : s.Low));

        /// <summary>What stopping at a world will cost: nothing where air does it.</summary>
        public static double StopCost(World to, World goal, Stop s, int chutes, double fast)
        {
            if (to == goal && s.Want == Want.Pass) return 0;
            if (to.Mu <= 0) return fast;
            double low = to == goal ? LowR(to, s) : to.Radius + to.Low, high = to == goal && s.Want == Want.Orbit ? HighR(to, s) : low;
            double all = Ways.Between(to, fast, low, Math.Min(high, 0.9 * to.Reach));
            if (to == goal && s.Want == Want.Land && to.Air > 0 && chutes > 0) return 0.35 * all;
            // (only passed on the way to a moon of its: that moon stops it, most of it far cheaper)
            return to == goal ? all : 0.6 * all;
        }

        /// <summary>When to leave for another world, and how; from an orbit where there is one already, else from a low one in whatever plane it takes.</summary>
        public static Way Window(World here, Conic orbit, double park, World common, World to, World goal, Stop s, int chutes, double from, double worth, Func<bool> stop)
        {
            List<World> chain = Ways.Chain(here, common); World top = chain[chain.Count - 1];
            double span = Math.Min(Ways.Again(top.Path, to.Path) * 1.12, 12 * Math.Max(top.Path.Period, to.Path.Period));
            int steps = (int)Math.Max(60, Math.Min(360, span / Math.Min(top.Path.Period, to.Path.Period) * 45));
            Func<V3, double> outOf = orbit != null ? Ways.OutOf(here, orbit) : null; V3 n = here.Path.H.Unit, x = V3.Cross(n, Math.Abs(n.X) < 0.9 ? new V3(1, 0, 0) : new V3(0, 1, 0)).Unit;
            double Leave(double t, V3 left)
            {
                if (outOf != null && chain.Count == 1) return outOf(left);
                double fast = left.Size, high = V3.Dot(left, chain[0].Path.H.Unit);
                // (from a moon: thrown off its way, the planet's pull climbed out of as well; a way out steeply over the moon's own plane has little of the moon's speed)
                for (int i = chain.Count - 1; i > 0; i--)
                {
                    double at = 1 / Math.Max(chain[i - 1].Path.Alpha, 1e-12), all = Math.Sqrt(fast * fast + 2 * chain[i].Mu / at), steep = fast > 0 ? high / fast : 0, along = all * Math.Sqrt(Math.Max(0, 1 - steep * steep)) - Astro.Round(chain[i].Mu, at);
                    high = all * steep; fast = Math.Sqrt(along * along + high * high);
                }
                // (which way along its plane does not matter: the right place comes once a round)
                return outOf != null ? outOf(x * Math.Sqrt(Math.Max(0, fast * fast - high * high)) + n * high) : Ways.Between(here, fast, park, park);
            }
            return Ways.Find(top.Path, to.Path, from + (chain.Count > 1 ? chain[0].Path.Period * 0.6 : 0), span, steps, Leave, m => StopCost(to, goal, s, chutes, m.Size), worth, double.MaxValue, 0.3, 1.9, stop, true, to.Since, to.Until);
        }

        /// <summary>The best way to a craft or an asteroid that goes round the star, on whichever of its paths it is met.</summary>
        public static Way Window(World here, Conic orbit, double park, World common, List<World> its, Stop s, double from, double worth, Func<bool> stop, out World it)
        {
            Way best = null; it = its[its.Count - 1];
            foreach (World w in its) { Way y = Window(here, orbit, park, common, w, w, s, 0, from, worth, stop); if (y != null && (best == null || y.Score < best.Score)) { best = y; it = w; } }
            return best;
        }

        static World Find(World w, string name) { if (w.Name == name) return w; foreach (World m in w.Moons) { World f = Find(m, name); if (f != null) return f; } return null; }

        static void Tell(Leg l, Way way, Conic from, World round, World to)
        {
            l.Round = round; l.To = to; l.Leaves = way.Leaves; l.There = way.There;
            V3 r = from.PlaceAt(way.Leaves); l.Path = new Conic(round.Mu, r, way.Start, way.Leaves);
            if (way.HasMid) { l.MidAt = way.MidAt; V3 m = l.Path.PlaceAt(way.MidAt); if (Astro.Lambert(round.Mu, m, way.To, way.There - way.MidAt, Astro.LongWay(m, way.To, l.Path.H), out V3 v, out _)) l.Bent = new Conic(round.Mu, m, v, way.MidAt); }
        }
    }
}
