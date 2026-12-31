using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// A craft on wings flown from wherever it is to a strip, and landed on it: off the ground, up, across, down again, round onto the strip's
    /// line and onto its wheels. How fast and how high is worked out from its own wings and engines (Wings.cs), and again as its fuel goes.
    /// </summary>
    public sealed class Flight : Program
    {
        public override string Name => doing == Doing.Charge ? "Waiting" : doing == Doing.Roll || doing == Doing.Lift ? "Taking off" : doing == Doing.Cross || doing == Doing.Around ? "Flying" : "Landing";
        readonly World at; Strip to;
        /// <summary>How much a sooner arrival is worth: 0 the least fuel, 1 the most speed.</summary>
        public double Hurry = 0.3;
        /// <summary>It stands on its wheels where it was to go.</summary>
        public bool Down { get; private set; }
        /// <summary>Only off the ground, for another to fly on; that it is off by now; and its hand on the stick.</summary>
        public bool Only; public bool Away { get; private set; } public Helm Hand => helm;
        public Flight(World at, Strip to) { this.at = at; this.to = to; }
        /// <summary>To a place: the runway near it, or else flat land there, looked for once the craft is known.</summary>
        /// <param name="floats">It floats now: a place in the water is taken for what it is, whatever runway lies near.</param>
        /// <param name="v">The craft, where it may stand on a runway itself. <paramref name="within"/>: how far off the place a runway may lie to be taken for it.</param>
        public Flight(World at, double lat, double lon, string name, bool floats = false, Vessel v = null, double within = 5000) { this.at = at; spotLat = lat; spotLon = lon; spotName = name; wet = at.Sea && SkyNow.BottomAt(at, lat, lon) < -3; to = Fields.For(at, lat, lon, v, within); if (wet && floats) to = null; wet &= to == null; if (to == null) { to = Strip.From(at.Radius, lat, lon, 90, 1500, (a, b) => SkyNow.GroundAt(at, a, b)); to.Name = name; looks = true; } }
        double spotLat, spotLon; string spotName = ""; bool looks; Fields.Search search; int wider;
        /// <summary>It goes to water; and it floats, and has to lift off that.</summary>
        bool wet; public bool Afloat { get; private set; } bool ahead; Strip open;

        /// <summary>The flat land looked for; false: there is none, and no runway either.</summary>
        bool Look(Vessel v)
        {
            // (the water breaks what comes down on it faster than that)
            if (search == null && wet && !shorts && near > 46) { wet = false; Say.Log("plane: " + Say.Fast(near) + " is too fast for the water: to land near it"); }
            if (search == null) search = wet ? new Fields.Search(at, spotLat, spotLon, Math.Max(1500, near * near / 4 + 900), 12000, true, Strip.Toward(at.Radius, v.latitude, v.longitude, spotLat, spotLon, out _)) : new Fields.Search(at, spotLat, spotLon, Math.Max(900, near * near / 5 + 500), shorts ? within : wider == 0 ? 6000 : 20000);
            if (!search.Step(doing == Doing.Roll ? 8 : 3)) return true;
            if (search.Found != null) { Strip.Toward(at.Radius, spotLat, spotLon, search.Found.Lat0, search.Found.Lon0, out double d); to = search.Found; to.Name = spotName; looks = false; way = new WayIn(); Say.Log("plane: " + (to.Wet ? "open water" : "flat ground") + " at " + to.Lat0.ToString("F4") + ", " + to.Lon0.ToString("F4") + " heading " + to.Heading(0).ToString("F0") + ", " + Say.Far(to.Long) + " long, " + Say.Far(d) + " from the spot"); search = null; return true; }
            search = null;
            if (shorts)
            {
                // (nothing flat within reach: the sea, if there is any; or else straight down ahead)
                if (!wet && at.Sea) { wet = true; return true; } looks = false; to = Strip.From(at.Radius, spotLat, spotLon, helm.Heading, 1500, (a, b) => SkyNow.GroundAt(at, a, b)); way = new WayIn(); return true;
            }
            if (wet) { wet = false; return true; }
            if (wider++ == 0)
            {
                // (nothing flat right there: a runway not too far off, if that is nearer than it is now)
                Strip r = Fields.For(at, spotLat, spotLon, v, 25000); if (r == null) return true; r.Spot(0.5 * r.Long, 0, out double la, out double lo); if (at.Apart(la, lo, spotLat, spotLon) > 0.7 * at.Apart(v.latitude, v.longitude, spotLat, spotLon)) return true;
                looks = false; to = r; way = new WayIn(); return true;
            }
            looks = false; Strip s = Fields.Near(at, spotLat, spotLon, 1e9); if (s == null) return false; to = s; return true;
        }

        // ---------------------------------------------------------------- when it won't get there

        readonly Store store = new Store(); bool shorts; double within, wait, charged; Strip goal;

        /// <summary>
        /// What it runs on is nearly gone, or nothing pushes it any more and the strip is too far to glide to: down on the nearest runway, flat
        /// land or water that it can still reach.
        /// </summary>
        void Nearest(Vessel v)
        {
            if (shorts || looks || Only || to == null || doing != Doing.Cross || way.Line || now - since < 15) return;
            double left = Math.Max(Far(v), way.Left), over = v.altitude - Math.Max(at.Sea ? 0 : double.NegativeInfinity, SkyNow.GroundAt(at, v.latitude, v.longitude)), can;
            if (soars) { if (beyond < 4) return; can = 0.7 * over / Math.Max(0.06, glide.Steep); }
            else { double way1 = store.Lasts * Math.Max(40, v.srfSpeed); if (store.Lasts > 150 || way1 > 1.1 * left + 3000) return; can = Math.Min(15000, 0.4 * way1); }
            shorts = true; goal = to; Strip.Go(at.Radius, v.latitude, v.longitude, helm.Heading, 0.5 * can, out double la, out double lo); within = Cut(0.5 * can, 1500, 8000);
            Say.Log("plane: " + (soars ? "nothing pushes it" : "runs low, " + store.Lasts.ToString("F0") + " s left") + ", " + Say.Far(left) + " to go: down within " + Say.Far(can)); Strip s = Fields.Near(at, la, lo, within);
            if (s != null) { to = s; way = new WayIn(); return; } spotLat = la; spotLon = lo; wet = false; looks = true; search = null;
        }

        /// <summary>It stands: done where it was to go, and short of that it charges its batteries, if it has any, and goes on.</summary>
        void Rests(Pilot p, Vessel v, string where)
        {
            double left = shorts && goal != null ? at.Apart(v.latitude, v.longitude, goal.Lat0, goal.Lon0) : 0; if (left < 4000) { Down = true; Finish(where); return; }
            if (props != null && !Where.Afloat(v) && (store.Low == PartResourceLibrary.ElectricityHashcode || Store.Charge(v) < 0.2)) { Say.Log("charging, " + Say.Far(left) + " still to go"); doing = Doing.Charge; wait = now; charged = Store.Charge(v); p.Wing(null); return; }
            GiveUp((soars && Engines.Fuel(v) > 0.004 * v.totalMass ? "Its engines quit, " : "Out of fuel, ") + Say.Far(left) + " short");
        }

        void Charging(Pilot p, Vessel v)
        {
            double full = Store.Charge(v); Says = "Charging, " + (100 * full).ToString("F0") + "%"; p.Throttle(0); if (v.srfSpeed > 0.3) { wait = now; charged = full; return; }
            if (full > 0.97) { Warp.Stop(); shorts = begun = false; to = goal; looks = false; store.Fresh(); fired = 0; off = double.NaN; soars = false; doing = Doing.Cross; return; }
            if (full > charged + 0.02) { charged = full; wait = now; } if (now - wait > 1.3 * Math.Max(21600, Math.Abs(at.Day))) { GiveUp("Out of power"); return; } if (now - wait > 3 || Warp.On) Warp.To(now + 600);
        }

        enum Doing { Roll, Lift, Cross, Final, Flare, Stop, Around, Charge }
        Doing doing = Doing.Cross;
        readonly Helm helm = new Helm(); Wings wings; AirTable sky; WayIn way;
        bool begun, geared, gearDown, braked, calm;
        /// <summary>No engine that helps it on: it glides in, by its height alone.</summary>
        bool soars; readonly Soaring glide = new Soaring(); double judged = -100, walked = -10, walk, wanted, touched; int beyond; Task<Judged> judging; sealed class Judged { public WayIn Way; public Strip From, To; public double Spare; }
        double since, now, weight, dense, sound, widest = 12, slowest = 50, low = 50, near = 60, turning = 85, cruiseHigh = 3000, cruiseFast = 150, climbs = 120, seen = -10, planned = -1000, read = -1000, off = double.NaN, gas, foot = 2, tail = 12, high, stuck, tries, sinks, sagged, brakes;
        Strip from; double fromAlong; int fired; double firedAt = -10; double hill; double hillAt = -10;
        const double Deg = 180 / Math.PI, Slope = 3.5;

        static double Cut(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;
        void Go(Doing next) { if (next != Doing.Stop && next != Doing.Flare) grip.Back(); doing = next; since = now; Say.Log("plane: " + next); }

        public override void Fly(Pilot p, Vessel v)
        {
            now = Planetarium.GetUniversalTime(); if (!begun) Begin(p, v);
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            if (doing == Doing.Charge) { Charging(p, v); return; }
            if (now - seen > 1) { seen = now; Numbers(v); store.Look(v, now); Nearest(v); }
            if (looks && !Look(v)) { Fail("There's no flat ground there"); return; }
            // (its lift read afresh now and then: tanks run empty and its middle moves)
            if (wings.Ready && (now - read > 90 && Math.Abs(v.totalMass - wings.Mass) > 0.04 * wings.Mass || v.parts.Count != wings.Parts)) { read = now; next = new Wings { Faces = flaps, Out = flaps != null && flaps.Out }; }
            if (next != null && next.Read(v)) { bool now1 = flaps == null || next.Out == flaps.Out; if (now1) { wings = next; helm.Wings = wings; } else other = next; next = now1 && flaps != null ? new Wings { Faces = flaps, Out = !flaps.Out } : null; }
            if (flaps != null) Faces(v);
            if (!gearDown) outAt = now; if (!sized && (doing == Doing.Roll ? !Afloat && now - since > 1.2 : gearDown && now - outAt > 4 && (doing == Doing.Final || doing == Doing.Flare))) Size(v);
            high = Over(v); double fast = Where.AirSpeed(v).magnitude;
            // (a field often lies higher than the land before it, four metres at the space center: just short of it by the field's own height)
            if (doing == Doing.Final || doing == Doing.Flare) { to.Place(v.latitude, v.longitude, out double x0, out _); if (x0 < 0 && x0 > -800) high = Math.Min(high, v.altitude - to.High(0) - foot); }
 if (props != null) { props.Back = slowing; props.Run(v, p.Gives); slowing = Math.Max(0, slowing - 0.8 * Math.Max(0.01, TimeWarp.fixedDeltaTime)); }
            // (down where it was not to be: hills, or a glide that fell short)
            if (doing != Doing.Cross && doing != Doing.Around || !v.LandedOrSplashed) touched = now; else if (now - touched > 1.5) { Say.Log("plane: on the ground already"); Go(Doing.Stop); }
            switch (doing)
            {
                case Doing.Roll: Roll(p, v, fast); break;
                case Doing.Lift: Lift(p, v, fast); break;
                case Doing.Cross: Cross(p, v, fast); break;
                case Doing.Final: Final(p, v, fast); break;
                case Doing.Flare: Flare(p, v, fast); break;
                case Doing.Stop: Stopping(p, v, fast); break;
                case Doing.Around: Around(p, v, fast); break;
            }
#if DEV
            Trace(v, fast);
#endif
        }
        Wings next, other; Props props; Flaps flaps; double clean; bool settles;

        /// <summary>Its flaps: out on the ground before it lifts off and from the last turn on, in once it is fast enough without them, and on its wheels.</summary>
        void Faces(Vessel v)
        {
            double fast = Where.AirSpeed(v).magnitude; bool on = flaps.Out;
            if (doing == Doing.Roll) on = true; else if (doing == Doing.Flare) return; else if (doing == Doing.Stop) on &= now - since < 1; else if (soars) on = false;
            else if (settles && doing != Doing.Around) on |= fast < 1.9 * near; else if (high > 60 && fast > 1.3 * clean) on = false;
            if (on == flaps.Out) return; flaps.Let(on); Wings w = wings; wings = other; other = w; helm.Wings = wings; next = null; Numbers(v); Say.Log("plane: flaps " + (on ? "out" : "in"));
        }


        void Begin(Pilot p, Vessel v)
        {
            begun = true; sized = false; since = now; props = Props.Of(v); if (props != null) Ship.Power(v); sky = FallNow.AirOver(v.mainBody); wings = Wings.Of(v); read = now; p.Wing(helm); p.Stager.On = false; foot = Touchdown.Lowest(v); settles = false; flaps = Flaps.Of(v);
            // (only where they let it fly slower: flaps far back press the nose down more than they lift)
            if (flaps.Count > 0)
            {
                other = Wings.Of(v, flaps, true); wings = Wings.Of(v, flaps, false); double kn = v.totalMass * Ship.Pull(v); Func<Wings, double> slow = w => w.Slowest(kn, 1.2, 335, Math.Max(4, Math.Min(12, w.Widest(0.2, w.Holds / 2.5) - 1)), true); double a = slow(other), b = slow(wings);
                Say.Log("plane: " + flaps.Count + " flaps: " + a.ToString("F0") + " m/s carry it instead of " + b.ToString("F0")); if (!(a < 0.97 * b)) { if (flaps.Out) flaps.Let(false); flaps = null; } else if (flaps.Out) { Wings w = wings; wings = other; other = w; }
            }
            else flaps = null; helm.Wings = wings; if (v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH) doing = Doing.Roll;
            Numbers(v); Plan(v); way = new WayIn();
            if (v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH)
            {
                if (Where.Afloat(v)) { Afloat = true; Ship.Gear(v, false); geared = true; open = Open(v); }
                tail = Afloat ? 13 : Tail(v); from = Afloat ? open : Fields.Under(v, at) ?? Strip.From(at.Radius, v.latitude, v.longitude, Helm.HeadingOf(v, v.ReferenceTransform.up), 3000, (la, lo) => SkyNow.GroundAt(at, la, lo));
                doing = Doing.Roll; helm.Still = true; if (!Afloat) { Ship.Gear(v, true); gearDown = true; }
                double far = to != null ? Far(v) : 0; if (far > Reach && !CheatOptions.InfinitePropellant) { Fail(Reach > 0 ? "Not enough fuel to fly there: " + Say.Far(far) + " to go, enough for " + Say.Far(Reach) : "Its engines can't keep it in the air"); return; }
            }
            else { doing = Doing.Cross; gearDown = Ship.GearDown(v); geared = !gearDown; }
            Say.Log("plane: " + v.totalMass.ToString("F1") + " t, lands at " + near.ToString("F0") + " m/s, lifts off at " + low.ToString("F0") + ", nose at most " + widest.ToString("F0") + " over the flow, tail " + tail.ToString("F0") + "; across at " + cruiseFast.ToString("F0") + " m/s, " + Say.Far(cruiseHigh) + " up; " + (to != null ? Say.Far(Far(v)) + " to go to " + to.Name : "nowhere to go"));
        }

        /// <summary>How far it is to the strip, over the ground.</summary>
        double Far(Vessel v) { Strip.Toward(at.Radius, v.latitude, v.longitude, to.Lat0, to.Lon0, out double d); return d; }

        /// <summary>What it can do as it is now: the speed it is carried at, here and at the strip.</summary>
        void Numbers(Vessel v)
        {
            weight = v.totalMass * Ship.Pull(v); dense = Math.Max(1e-6, v.atmDensity); sound = Math.Max(100, v.speedOfSound);
            double q = Math.Max(2, Where.Press(v)), more = wings.Holds / q; widest = Math.Max(5, Math.Min(18, wings.Widest(Math.Max(0.1, v.mach), more) - 1));
            slowest = wings.Slowest(weight, dense, sound, widest, true);
            // (landing and lifting off: no more than keeps the tail off the ground, and what the flaps can hold at that speed)
            Wings lands = flaps == null || soars || flaps.Out ? wings : other; double ground = to != null ? to.High0 : Math.Max(0, v.terrainAltitude), thick = Math.Max(1e-6, sky.Density(ground)), a = sky.Sound(ground), nose = Math.Max(4, Math.Min(Math.Min(tail - 1.5, 13), lands.Widest(0.2, lands.Holds / 2.5) - 1));
            low = lands.Slowest(weight, doing == Doing.Roll ? dense : thick, a, nose, true); near = Math.Max(30, 1.22 * lands.Slowest(weight, thick, a, nose, true)); turning = Math.Max(near + 12, 1.42 * near);
            clean = flaps == null ? slowest : (flaps.Out ? other : wings).Slowest(weight, dense, sound, widest, true); if (flaps != null) turning = Math.Max(turning, 1.35 * clean);
            helm.Widest = doing == Doing.Final || doing == Doing.Flare ? Math.Min(widest, tail + 4) : widest; climbs = Swift(v);
            bool dead = doing != Doing.Roll && !Pushes(v); if (dead != soars) { soars = dead; Say.Log("plane: " + (dead ? "no engine now, glides" : "an engine to fly with")); if (dead && calm) { calm = false; Warp.Quick(0); } }
            if (soars) glide.Numbers(wings, sky, weight, Ship.Pull(v), v.altitude, ground, near, widest, to != null ? to.Long : 1500);
            if (now - planned > 60) Plan(v);
        }

        /// <summary>Whether its engines can carry it on: ones that breathe, with fuel, lit (or lit now).</summary>
        bool Pushes(Vessel v)
        {
#if DEV
            if (Dead) return false;
#endif
            if (props != null) return !props.Dry; if (Engines.Fuel(v) < 0.0004 * v.totalMass) return false; double push = 0;
            foreach (ModuleEngines e in Engines.Of(v))
            {
                if (!Engines.Breathes(e)) continue; if (!e.EngineIgnited && e.part.inverseStage >= v.currentStage) { try { e.Activate(); } catch (Exception) { } }
                if (e.EngineIgnited) push += Engines.Push(e, v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres, v.atmDensity, v.mach, out _);
            }
            return push > 0.08 * weight;
        }
#if DEV
        /// <summary>(Its engines taken for dead: a glide tried out.)</summary>
        public static double Quits; public static bool Dead; public static string Tailed(Vessel v) { var f = new Flight(null, null) { foot = Touchdown.Lowest(v) }; return f.Tail(v).ToString("F1") + " by " + f.strikes + ", foot " + f.foot.ToString("F2"); }
        public string Blades() => props?.Blades(FlightGlobals.ActiveVessel) ?? "no propellers";
#endif

        /// <summary>The speed that takes it up fastest from here.</summary>
        double Swift(Vessel v)
        {
            double press = v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres, best = 0, at0 = 1.5 * slowest; if (props != null) return at0;
            for (double m = Math.Max(0.12, 1.3 * slowest / sound); m < 3.4; m += 0.04)
            {
                double u = m * sound, q = 0.0005 * dense * u * u; if (q > 38 || u > Math.Max(cruiseFast * 1.05, 1.5 * slowest)) break;
                double a = wings.Angle(m, weight / q, widest); if (double.IsNaN(a)) continue;
                double up = (Engines.Push(v, press, dense, m, out _) - q * Wings.At(wings.Drag, m, a)) * u; if (up > best) { best = up; at0 = u; }
            }
            return at0;
        }

        /// <summary>How high and how fast it goes across: the most way for its fuel, or sooner there for more of it, and low on a short way.</summary>
        void Plan(Vessel v)
        {
            planned = now; if (props != null) { cruiseHigh = (to != null ? to.High0 : 0) + (to != null && Far(v) < 15000 ? 700 : 1500); cruiseFast = Math.Max(3.2 * slowest, 90); Reach = 1e9; return; } Best(v, at, wings, sky, weight, to != null ? Far(v) : 1e6, to != null ? to.High0 : 0, widest, Hurry, out double hold, out double quick, out double each);
            if (!double.IsNaN(hold)) { cruiseHigh = hold; cruiseFast = quick; Reach = each * Engines.Fuel(v) * 0.9; } else Reach = 0;
        }

        /// <summary>How far the fuel of a craft would take it through the air of a world, metres (0: it can't keep itself up there with its engines).</summary>
        public static double Range(Vessel v, World at, Wings w)
        {
            if (w == null) return 0; if (Props.Of(v) != null) return double.NaN; double weight = v.totalMass * at.Mu / (at.Radius * at.Radius); Best(v, at, w, FallNow.AirOver(v.mainBody), weight, 1e6, 0, Math.Max(5, Math.Min(18, w.Widest(0.6, w.Holds / 10) - 1)), 0, out double hold, out _, out double each); return double.IsNaN(hold) ? 0 : each * Engines.Fuel(v) * 0.9;
        }

        static void Best(Vessel v, World at, Wings wings, AirTable sky, double weight, double far, double ground, double widest, double hurry, out double hold, out double quick, out double way1)
        {
            double best = double.NegativeInfinity, most = Math.Min(0.6 * at.Air, ground + Math.Max(700, 0.055 * far)); hold = quick = double.NaN; way1 = 0;
            for (double h = Math.Max(ground + 700, 1000); h <= Math.Max(most, ground + 1001); h += 500)
            {
                double d = sky.Density(h), a = sky.Sound(h), press = at.Air > 0 ? FlightGlobals.getStaticPressure(h, v.mainBody) * PhysicsGlobals.KpaToAtmospheres : 0; if (d <= 0) break;
                for (double m = 0.16; m < 3.3; m += 0.06)
                {
                    double u = m * a, q = 0.0005 * d * u * u; if (q > 40) break; double angle = wings.Angle(m, weight / q, Math.Min(widest, 9)); if (double.IsNaN(angle)) continue;
                    double drag = q * Wings.At(wings.Drag, m, angle), push = Engines.Push(v, press, d, m, out double burns); if (push <= 0) push = Engines.Push(v, press, d, m, out burns, true); if (push < 1.12 * drag || burns <= 0) continue;
                    double each = u / (burns * drag / push), score = Math.Log(each) + (hurry <= 0 ? 0 : 2.2 * hurry) * Math.Log(u); if (score > best) { best = score; hold = h; quick = u; way1 = each; }
                }
            }
        }
        /// <summary>How far its fuel takes it, metres.</summary>
        public double Reach { get; private set; }

        // ---------------------------------------------------------------- the height over what is under it

        static readonly int ground = 1 << 15;
        /// <summary>The height of its wheels over the ground, or whatever is built on it.</summary>
        double Over(Vessel v)
        {
            Vector3d up = Where.Up(v); double h = v.altitude - Math.Max(at.Sea ? 0 : double.NegativeInfinity, SkyNow.GroundAt(at, v.latitude, v.longitude));
            if (h < 1500 && Physics.Raycast((Vector3)v.CoMD, -(Vector3)up, out RaycastHit hit, 1600f, ground)) h = Math.Min(h, hit.distance);
            return h - foot;
        }

        // ---------------------------------------------------------------- speed and height together

        /// <summary>
        /// The path and the throttle for a height and a speed: the speed is seen to first. What the engines can give over the drag is felt, not
        /// worked out; what is left of it after the speed's share is climbed with. So a weak one climbs shallow, and one without push glides.
        /// </summary>
        void Hold(Pilot p, Vessel v, double wantHigh, double fast, double wantFast, double sharp = 9, double steepest = 25, double down = 12)
        {
            double mass = Math.Max(1e-6, v.totalMass), g = Ship.Pull(v), press = v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres, full = soars ? 0 : props != null ? props.Full(fast) / mass : Engines.Push(v, press, v.atmDensity, v.mach, out _) / mass, gives = (Engines.Now(v) + (props != null ? props.Now : 0)) / mass;
            double drag = gives - helm.Gains, safe = 1.12 * slowest, want = Math.Max(wantFast, safe), gain = Cut(0.12 * (want - fast), -1.5, 2.5);
            if (fast < safe) gain = Cut(0.4 * (safe * 1.1 - fast), 0.4, 3);
            double spare = full - drag; keeps = Math.Asin(Cut(spare / g, -0.35, 0.6)) * Deg; double most = Math.Asin(Cut((spare - Math.Max(gain > 0 ? Math.Min(gain, fast < 1.25 * slowest ? 3 : 0.65 * Math.Max(0.1, spare)) : gain, -1.5)) / g, -0.35, Math.Sin(steepest / Deg))) * Deg;
            double rise = Math.Asin(Cut((wantHigh - v.altitude) / sharp / Math.Max(20, v.srfSpeed) + sinks, -Math.Sin(down / Deg), Math.Sin(steepest / Deg))) * Deg;
            bool all = rise >= most - 0.3; helm.Climb = Math.Min(rise, most);
            double needs = (drag + g * Math.Sin((0.5 * helm.Rises + 0.5 * helm.Climb) / Deg) + gain) / Math.Max(0.05, full); Gas(p, all && fast < want + 8 ? 1 : needs);
            // (propellers brake too: their blades turned the other way)
            if (props != null && !soars) slowing = Math.Max(slowing, Math.Min(Cut(-needs - 0.02, 0, 0.3), slowing + 1.6 * Math.Max(0.01, TimeWarp.fixedDeltaTime)));
        }
        void Gas(Pilot p, double share) { double dt = Math.Max(0.01, TimeWarp.fixedDeltaTime); gas += Cut(Cut(share, 0, 1) - gas, -0.8 * dt, 0.8 * dt); p.Throttle(gas); }

        // ---------------------------------------------------------------- off the ground

        void Roll(Pilot p, Vessel v, double fast)
        {
            if (looks) { Says = "Looking for a place to land"; since = now; helm.Pitch = double.NaN; helm.Yaw = 0; return; }
            Says = v.srfSpeed < 1 ? "Starting the engines" : "Rolling, " + Say.Fast(v.srfSpeed);
            from.Place(v.latitude, v.longitude, out double along, out double right); double head = Helm.HeadingOf(v, v.ReferenceTransform.up), line = from.Heading(along);
            Ship.Engines(v, out _, out _, out _, out int burning, out _); double pushes = Engines.Now(v) + (props != null ? props.Now : 0); if (props != null) burning = 1;
            if (burning == 0 && now - since > 0.6)
            {
                // (its engines lit as a player would: the next stage, as long as there is one and it opens no parachute)
                if (now - firedAt > 2.5) { firedAt = now; if (fired == 0 && Stager.Relight(v) > 0) { } else if (fired < 5 && v.currentStage > 0 && !Chute(v)) p.Stager.Fire("take-off"); else if (fired >= 2) { Fail("No engine lit"); return; } fired++; }
                p.Throttle(0.3); helm.Yaw = 0; return;
            }
            if (Afloat) { Swim(p, v, fast, along); return; }
            Brakes(v, false); gas = 1; p.Throttle(1);
            // along the line of the strip
            double course = line - Math.Atan(right / Math.Max(60, 3.0 * v.srfSpeed)) * Deg, turn = Cut(1.1 * World.Wrap(course - head) / Deg, -1, 1), tight = Math.Min(0.35, 2.2 / Math.Max(1, v.srfSpeed)); turn = Cut(turn, -tight, tight);
            helm.Yaw = turn; Steer(p, v, turn, v.srfSpeed); helm.Bank = 0; helm.Nods = 5;
            // (one that gathers speed slowly stays down as long as there is runway: in the air at the least speed that carries it, it would hang there)
            helm.Pitch = fast > (helm.Gains < 1.3 && from.Long - along > 450 ? 1.15 : 0.9) * low ? Math.Min(tail - 1.5, 13) : double.NaN;
            if (!v.LandedOrSplashed && high > 0.4) { off = double.IsNaN(off) ? now : off; if (now - off > 0.35) { Go(Doing.Lift); fromAlong = along; return; } } else off = double.NaN;
            if (v.srfSpeed > 2) stuck = now; else if (now - Math.Max(stuck, since) > 14) { Fail(pushes < 0.5 ? "No engine lit" : "Can't get moving"); return; }
            string why = now - since > 45 && fast < 0.8 * low && helm.Gains < 0.15 ? "Can't get fast enough to take off" : "";
#if DEV
            if (Quits > 0 && v.srfSpeed > Quits) { why = "Tried out"; Quits = 0; }
#endif
            // (given up: to a stop first)
            if (why.Length > 0) { quits = why; to = from; gas = 0; p.Throttle(0); Go(Doing.Stop); }
        }

        /// <summary>The way off the water: as near to where its nose points as there is open sea and nothing high after it.</summary>
        Strip Open(Vessel v)
        {
            double nose = Helm.HeadingOf(v, v.ReferenceTransform.up), most = -1, best = nose;
            for (int n = 0; n < 24; n++)
            {
                double head = nose + 15 * ((n + 1) / 2) * ((n & 1) == 0 ? 1 : -1), free = 0;
                for (double d = 80; d <= 7000; d += d < 2800 ? 110 : 600) { Strip.Go(at.Radius, v.latitude, v.longitude, head, d, out double la, out double lo); if (d <= 2800 ? SkyNow.BottomAt(at, la, lo) > -2.5 : SkyNow.GroundAt(at, la, lo) > 0.05 * (d - 2300)) break; free = d; }
                if (free > most + 1) { most = free; best = head; } if (free > 6300) break;
            }
            return Strip.From(at.Radius, v.latitude, v.longitude, best, 3000, (a, b) => 0);
        }

        /// <summary>Off the water: round to the open sea like a boat, then with all it has, its nose up a little, so that it comes out of the water and runs over it.</summary>
        void Swim(Pilot p, Vessel v, double fast, double along)
        {
            double off = World.Wrap(from.Heading(Math.Max(0, along)) - Helm.HeadingOf(v, v.ReferenceTransform.up)), dt = Math.Max(0.01, TimeWarp.fixedDeltaTime); helm.Bank = 0; helm.Nods = 6;
            // (the wind turns it into itself, and that is a good way to lift off: on that way then, if the sea is open there too)
            if (!runs && Math.Abs(off) > 12 && now - opened > 5) { opened = now; from = open = Open(v); off = World.Wrap(from.Heading(0) - Helm.HeadingOf(v, v.ReferenceTransform.up)); }
            ahead = Math.Abs(off) < (ahead ? 30 : 8);
            // (slow in the water the stick only turns its flaps against the stream, and that brakes: held level by its wheels, until it runs)
            runs = ahead && v.srfSpeed > (runs ? 7 : 12);
            if (runs) p.Wing(helm);
            else { Vector3d up = Where.Up(v); p.Wing(null); p.Point(Where.Between(Quaternion.AngleAxis((float)Cut(off, -35, 35), (Vector3)up) * (Vector3)Vector3d.Exclude(up, v.ReferenceTransform.up).normalized, up, 0.03)); p.Bank = 0; }
            if (!ahead)
            {
                Says = "Turning to open water"; gas += Cut(Cut(0.12 * (7 - v.srfSpeed), 0, 0.6) - gas, -0.6 * dt, 0.3 * dt); p.Throttle(gas); helm.Yaw = Cut(0.8 * off / Deg, -0.3, 0.3); helm.Pitch = 3;
                if (now - since > 120) { Fail("Can't turn to open water"); return; } stuck = now; turned = now; from = Strip.From(at.Radius, v.latitude, v.longitude, open.Heading(0), 3000, (a, b) => 0); return;
            }
            // (engines high over the hull push its nose under before it runs on the water: less of them where it goes down)
            double pitch = Math.Asin(Cut(Vector3d.Dot(v.ReferenceTransform.up, Where.Up(v)), -1, 1)) * Deg; Says = "Taking off, " + Say.Fast(v.srfSpeed); Gas(p, runs ? 1 : Cut(1 + 0.12 * (pitch + 6), 0.3, 1)); helm.Yaw = Cut(1.0 * off / Deg, -0.25, 0.25); evens += ((runs ? helm.Gains : 1) - evens) * Math.Min(1, dt / 6);
            // (pulled up before it is fast enough, its tail only goes deeper, and that holds it there)
            helm.Pitch = fast > 1.04 * low || pulls ? Math.Min(widest, 12) : double.NaN; if (!pulls && runs && now - Math.Max(since, turned) > 40 && evens < 0.08 && fast > 0.8 * low) pulls = true;
            if (!v.LandedOrSplashed && high > 0.5) { off1 = double.IsNaN(off1) ? now : off1; if (now - off1 > 0.4) { Go(Doing.Lift); fromAlong = along; off1 = double.NaN; return; } } else off1 = double.NaN;
            if (now - Math.Max(since, turned) > 80 && fast < 1.2 * low && (!runs || evens < 0.08)) Fail("Can't get fast enough to take off");
        }
        double off1 = double.NaN, turned = -1000, opened = -1000, evens = 1; bool runs, pulls;

        /// <summary>The nose wheel (on its left over 0), for a turn to the right, radians a second.</summary>
        void Steer(Pilot p, Vessel v, double turn, double fast)
        {
            double has = -Where.Turns(v).z, asks = turn + 0.6 * (turn - has), wide = Math.Max(2, 0.5 * reach); p.Wheel = -Cut(asks * wide / Math.Max(2.5, fast) / 0.35, -1, 1) * Cut(1.4 - fast / 90, 0.25, 1);
        }
        double reach = 8, keeps, slowing, before = 3, rests;

        void Lift(Pilot p, Vessel v, double fast)
        {
            Says = "Climbing, " + Say.Far(v.altitude) + " up"; helm.Still = false; p.Wheel = 0; helm.MostBank = high > 60 ? 25 : 8; helm.Course = from.Heading(fromAlong); helm.Turns = 0;
            Hold(p, v, v.altitude + 400, fast, Math.Max(climbs, 1.35 * slowest), 9, 14); 
            // (off the ground first; a weak one no steeper than it can keep up, or it only loses the speed it needs)
            if (high < 30) helm.Climb = Math.Max(helm.Climb, fast > 1.02 * slowest ? Cut(0.7 * keeps, 0.6, 2.5) : Cut(0.7 * keeps, 0.3, 1));
            if (!geared && high > 12 && v.verticalSpeed > 1 && now - since > 1.5) { geared = true; gearDown = false; Ship.Gear(v, false); }
            if (v.LandedOrSplashed && now - since > 0.5) { off = double.NaN; helm.Still = true; Go(Doing.Roll); return; }
            if (high > 120 && fast > 1.25 * slowest || high > 400) { if (Only) { Away = true; flaps?.Let(false); } else Go(Doing.Cross); }
        }

        static bool Chute(Vessel v) { foreach (Part q in v.parts) if (q.inverseStage == v.currentStage - 1 && q.FindModuleImplementing<ModuleParachute>() != null) return true; return false; }

        // ---------------------------------------------------------------- across, and in to the strip

        /// <summary>In to the strip with no engine: which end, how far out the line is joined, and what way round before that, so that its height is just used up. Worked out beside the game, every other second; true when a new answer is in.</summary>
        bool Judge(Vessel v, double fast, bool online)
        {
            bool fresh = false;
            if (judging != null)
            {
                if (!judging.IsCompleted) return false; Task<Judged> t = judging; judging = null;
                if (t.IsFaulted) Say.Warn(t.Exception.ToString()); else if (t.Result.Way != null && t.Result.From == to) { fresh = !online || t.Result.Way.Lead > 0; if (fresh) { to = t.Result.To; way = t.Result.Way; walked = -10; if (!online) beyond = t.Result.Spare < glide.Short(v.altitude - to.High0) ? beyond + 1 : 0; } }
            }
            if (now - judged < 2) return fresh; judged = now; Strip one = to, two = online || to.OneWay ? null : to.Turned(); Soaring g = glide.Copy(); double la = v.latitude, lo = v.longitude, head = helm.Heading, alt = v.altitude, stands = foot; WayIn was = way.Side == 0 ? null : way.Copy();
            judging = Task.Run(() =>
            {
                one.Place(la, lo, out double x, out double y); var j = new Judged { From = one, To = one, Way = g.Judge(x, y, World.Wrap(head - one.Heading(x)), alt - one.High(0) - stands, fast, was, out double least) }; j.Spare = j.Way.Spare; if (two == null) return j;
                two.Place(la, lo, out x, out y); WayIn b = g.Judge(x, y, World.Wrap(head - two.Heading(x)), alt - two.High(0) - stands, fast, null, out double other); if (other + (was == null ? 0 : 150) < least) { j.Way = b; j.To = two; } j.Spare = Math.Max(j.Spare, b.Spare); return j;
            });
            return fresh;
        }

        /// <summary>Down at a speed that its nose alone holds.</summary>
        void Down1(Pilot p, Vessel v, double fast, double quick)
        {
            double g = Ship.Pull(v), safe = 1.12 * slowest, want = Math.Max(quick, safe), gain = fast < safe ? Cut(0.4 * (safe * 1.1 - fast), 0.4, 3) : Cut(0.2 * (want - fast), -5, 2.5); helm.Climb = Math.Asin(Cut((helm.Gains - gain) / g, -0.6, 0.34)) * Deg; p.Throttle(gas = 0);
        }

        /// <summary>The glide in, until it is on the line.</summary>
        void Soar(Pilot p, Vessel v, double fast)
        {
            helm.Still = false; p.Wheel = 0; helm.MostBank = 42; helm.Eager = 0.5; bool far = Far(v) > 60000; if (braked) glide.Forget(); else glide.Learn(now, v.altitude, fast, helm.Banked, wings.Falls(weight, dense, sound, Math.Max(30, fast), Math.Abs(helm.Banked), widest));
            if (!glide.Ready) seen = -10; else if (!far) Judge(v, fast, false); double quick = glide.Ready ? glide.Swift * glide.Thin : fast;
            if (!glide.Ready || !far && way.Side == 0) { helm.Course = helm.Heading; helm.Turns = 0; Down1(p, v, fast, quick); Says = "Gliding"; return; }
            to.Place(v.latitude, v.longitude, out double x, out double y); double line = to.Heading(x), course = World.Wrap(helm.Heading - line), over0 = v.altitude - to.High(0) - foot, has = glide.Has(over0, fast), left;
            if (way.Lead > 0) way.Lead -= fast * TimeWarp.fixedDeltaTime; way.Look(x, y, course, Math.Max(450, 5 * v.srfSpeed));
            if (far) { to.Spot(0, 0, out double la, out double lo); helm.Course = Strip.Toward(at.Radius, v.latitude, v.longitude, la, lo, out left); helm.Turns = 0; left += 8000; }
            else
            {
                // (what is left as it will really be flown, the turn it still has to make to get there and all)
                if (now - walked > 0.25) { walked = now; walk = glide.Way(way, x, y, course, over0, fast); } else walk -= fast * TimeWarp.fixedDeltaTime; left = walk;
                helm.Course = line + way.Heading; helm.Turns = way.Rounds ? way.Turns * v.srfSpeed : 0;
            }
            double want = glide.Wants(left), over = has - want; wanted = want; Down1(p, v, fast, glide.Quick(over, left)); Brake(v, over > 350 && fast > quick);
            Says = "Gliding, " + Say.Far(left) + " to go"; if (!far && way.Line) { Go(Doing.Final); judged = -100; judging = null; }
        }
        void Brake(Vessel v, bool on) { if (on != braked) { braked = on; brakes = on ? 1 : 0; Brakes(v, on); } }

        /// <summary>The height over the sea it should have with so much way left to the strip.</summary>
        double Glides(double left) { double s = Math.Tan(Slope / Deg); return to.High(0) + foot + Math.Max(0, left + aims) * s - Math.Max(0, left - way.Joins) * s + Math.Max(0, left - way.Joins) * Math.Tan(5 / Deg); }
        /// <summary>How far past its beginning the path meets the strip, metres (the flare takes it on a little further).</summary>
        const double aims = 60;

        void Cross(Pilot p, Vessel v, double fast)
        {
            if (soars) { Soar(p, v, fast); return; }
            helm.Still = false; p.Wheel = 0; way.Wide = Math.Max(900, turning * turning / (Ship.Pull(v) * Math.Tan(24 / Deg))); way.Joins = Math.Max(4200, 58 * near);
            if (now - pickedAt > 5 && !way.Line) { pickedAt = now; if (!to.OneWay && !looks && Far(v) > 25000) Side(v); }
            to.Place(v.latitude, v.longitude, out double x, out double y); double line = to.Heading(x); way.Look(x, y, World.Wrap(helm.Heading - line), Math.Max(450, 6.5 * v.srfSpeed));
            double left = way.Left, course = line + way.Heading;
            if (Math.Abs(x) > 60000 || Math.Abs(y) > 60000)
            {
                // (far off: by the shortest way over the globe to where the strip's line is joined)
                to.Spot(-way.Joins, (way.Side == 0 ? 1 : way.Side) * way.Wide, out double la, out double lo); course = Strip.Toward(at.Radius, v.latitude, v.longitude, la, lo, out double d); left = d + way.Joins; helm.Turns = 0;
            }
            else helm.Turns = way.Rounds ? way.Turns * v.srfSpeed : 0;
            // (too high to go down the line from there: round the circle until it is not)
            if (way.Rounds) way.Hold = v.altitude - Glides(way.Joins) > (way.Hold ? 200 : 350);
            helm.Course = course; helm.MostBank = 38; helm.Eager = 0.5; double glide = way.Hold ? Glides(way.Joins) : Glides(left), want = Math.Min(cruiseHigh, glide);
            if (now - hillAt > 0.5) { hillAt = now; hill = Hills(v, left); }
            want = Math.Max(want, hill);
            double slows = Math.Sqrt(turning * turning + 2 * 0.45 * Math.Max(0, left - way.Joins - 1.2 * way.Wide)), quick = Math.Min(v.altitude < 0.8 * cruiseHigh && want > v.altitude + 300 ? climbs : cruiseFast, slows);
            sinks = want == glide && want < cruiseHigh && Math.Abs(v.altitude - want) < 400 ? -(left > way.Joins ? Math.Tan(5 / Deg) : Math.Tan(Slope / Deg)) : 0;
            Hold(p, v, want, fast, quick); sinks = 0;
            Slowed(v, fast, quick);
            bool climbing = want > v.altitude + 300; Says = climbing ? "Climbing, " + Say.Far(v.altitude) + " up, " + Say.Far(left) + " to go" : Say.Far(left) + " to go";
            settles = left < way.Joins + 1500 || way.Line; if (!gearDown && !to.Wet && settles && fast < 2.1 * near) { gearDown = true; Ship.Gear(v, true); }
            // (steady on its way, high and far from anything: the game's faster physics)
            bool easy = Math.Abs(helm.Banked) < 12 && high > 900 && left > way.Joins + 12000 && Math.Abs(helm.Climb - helm.Rises) < 4; if (easy != calm) { calm = easy; Warp.Quick(easy ? 2 : 0); }
            if (way.Line) { if (calm) { calm = false; Warp.Quick(0); } Go(Doing.Final); }
        }
        double pickedAt = -1000;

        /// <summary>The end of the strip it lands from: the nearer way in; into the wind where that blows.</summary>
        void Side(Vessel v)
        {
            Strip back = to.Turned(); var a = new WayIn { Joins = way.Joins, Wide = way.Wide }; var b = new WayIn { Joins = way.Joins, Wide = way.Wide };
            to.Place(v.latitude, v.longitude, out double x, out double y); a.Look(x, y, World.Wrap(helm.Heading - to.Heading(x)), 500); back.Place(v.latitude, v.longitude, out x, out y); b.Look(x, y, World.Wrap(helm.Heading - back.Heading(x)), 500);
            double wind = Vector3d.Dot(Where.WindAhead(v.mainBody, to.Lat0, to.Lon0, to.High0 + 30, now), new Vector3d(Math.Sin(to.Heading(0) / Deg), Math.Cos(to.Heading(0) / Deg), 0));
            // (a metre a second at its back is worth half a kilometre more of way)
            if (b.Left - 500 * wind < a.Left + 500 * wind - 1500) { to = back; way = new WayIn { Joins = way.Joins, Wide = way.Wide }; Say.Log("plane: lands heading " + to.Heading(0).ToString("F0")); }
        }

        /// <summary>The least height that keeps it clear of the ground ahead for the next minute and a half.</summary>
        double Hills(Vessel v, double left)
        {
            double need = double.NegativeInfinity, go = Math.Max(60, v.srfSpeed), end = Math.Max(0, left - 1500);
            for (int s = 0; s <= 90; s += 6)
            {
                double d = go * s; if (d > end) break; Strip.Go(at.Radius, v.latitude, v.longitude, helm.Heading, d, out double la, out double lo);
                // (lower over it as the strip comes near: there it is let down between the hills)
                double clear = Math.Max(at.Sea ? 0 : double.NegativeInfinity, SkyNow.GroundAt(at, la, lo)) + Math.Min(350, 40 + 0.02 * (left - d)); need = Math.Max(need, clear - d * 0.02);
            }
            return need;
        }

        /// <summary>Its air brakes, where it has any, while it is much too fast.</summary>
        void Slowed(Vessel v, double fast, double want) { bool on = fast > want + 25 && gas < 0.05 && !gearDown || brakes > 0 && fast > want + 8 && gas < 0.05; if (on != braked) { braked = on; brakes = on ? 1 : 0; Brakes(v, on); } }
        static void Brakes(Vessel v, bool on) { if (v.ActionGroups[KSPActionGroup.Brakes] != on) v.ActionGroups.SetGroup(KSPActionGroup.Brakes, on); }

        void Final(Pilot p, Vessel v, double fast)
        {
            to.Place(v.latitude, v.longitude, out double x, out double y); double line = to.Heading(x); way.Look(x, y, 0, Math.Max(320, 5.5 * v.srfSpeed));
            helm.Course = line + way.Heading; helm.Turns = 0; helm.MostBank = high < 60 ? 12 : 28; helm.Eager = 0.6; double left = -x, want = Glides(left), over = v.altitude - want;
            if (soars)
            {
                // (too high on the line yet: out of the way once more, as long as there is room for that)
                if ((judging != null || glide.Swings(left)) && Judge(v, fast, true)) { Go(Doing.Cross); return; }
                // (steep down, then up to nearly level some way before the strip: there it slows to the speed it lands at)
                double lead = left - 2.0 * v.srfSpeed, slope = (glide.Wants(lead) - glide.Wants(lead + 60)) / 60, over0 = v.altitude - to.High(0) - foot; bool level = slope > -0.5 * (glide.Steep + Soaring.Low); helm.Eager = 0.9; helm.MostPull = 2.8; wanted = want = glide.Wants(left); over = glide.Has(over0, fast) - want;
                if (level) { helm.Climb = Math.Asin(Cut(slope + (want - over0) / Math.Max(100, 4.5 * fast), -0.45, 0.1)) * Deg; p.Throttle(gas = 0); } else Down1(p, v, fast, glide.Quick(over, left));
                Says = Say.Far(Math.Max(0, left)) + " to go"; if (!gearDown && !to.Wet && (left < glide.Floats + 1200 || high < 400)) { gearDown = true; Ship.Gear(v, true); } Brake(v, level ? left < 0.5 * glide.Floats && fast > 1.25 * near && high > 6 : over > 120 && fast > glide.Swift * glide.Thin);
                double falls = Math.Max(1, -v.verticalSpeed); if (high < 2.6 * falls + 1.5 && level || high < glide.Rises(falls) || v.LandedOrSplashed) { sagged = falls; Brake(v, false); Go(Doing.Flare); }
                return;
            }
            // (faster where it blows: a gust that drops must not leave it hanging)
            double blows = Cut(0.35 * Where.Wind(v).magnitude, 0, 0.3 * near), quick = blows + (left > 0.5 * way.Joins ? near + (turning - near) * Cut((left - 0.5 * way.Joins) / (0.5 * way.Joins), 0, 1) : near);
            sinks = -Math.Tan(Slope / Deg); Hold(p, v, want, fast, quick, 6, 12, 7); sinks = 0; Says = Say.Far(Math.Max(0, left)) + " to go";
            if (!gearDown && !to.Wet && fast < 2.1 * near) { gearDown = true; Ship.Gear(v, true); }
            Slowed(v, fast, quick);
            // (crooked or too high close in: once more round, if it has the push for it)
            bool bad = left < 700 && left > -200 && high > 12 && (Math.Abs(y) > to.Half + 14 || over > 45 || fast > 1.45 * near + blows); if (bad && tries < 3 && Able(v)) { tries++; Say.Log("plane: once more round (" + y.ToString("F0") + " m beside, " + over.ToString("F0") + " too high, " + Say.Fast(fast) + ")"); Go(Doing.Around); return; }
            double sink = Math.Max(1, -v.verticalSpeed); if (high < 3.0 * sink + 1.5 || v.LandedOrSplashed) { sagged = sink; Go(Doing.Flare); }
        }

        bool Able(Vessel v) => props != null ? !props.Dry : Engines.Fuel(v) > 0.02 * v.totalMass * 0.1 && Engines.Push(v, v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres, v.atmDensity, v.mach, out _) > 0.15 * weight;

        void Around(Pilot p, Vessel v, double fast)
        {
            Says = "Going around again"; helm.Still = false; helm.MostBank = 10; helm.Course = to.Heading(0); helm.Turns = 0; if (braked) { braked = false; brakes = 0; Brakes(v, false); }
            Hold(p, v, v.altitude + 400, fast, turning, 9, 14); if (high < 60) helm.Climb = Math.Max(helm.Climb, 2);
            if (high > 350) { way = new WayIn(); gearDown = false; Ship.Gear(v, false); Go(Doing.Cross); }
        }

        void Flare(Pilot p, Vessel v, double fast)
        {
            to.Place(v.latitude, v.longitude, out double x, out double y); double line = to.Heading(x); way.Look(x, y, 0, Math.Max(320, 5.5 * v.srfSpeed)); Says = "Touching down";
            helm.Course = line + way.Heading * 0.7; helm.Turns = 0; helm.MostBank = 6; helm.Eager = 1.1; if (!to.Wet) grip.Ease(v);
            // (it answers most of a second late: asked for where it will be by then)
            double want = Math.Min(sagged, soars ? Math.Max(0.5, high / 3.0) : Math.Max(0.8, (high - 0.7 * Math.Max(0, -v.verticalSpeed)) / 2.3)); helm.Climb = -Math.Asin(Cut(want / Math.Max(10, v.srfSpeed), 0, 0.3)) * Deg;
            // (no higher with the nose than the tail allows)
            double pitch = Math.Asin(Cut(Vector3d.Dot(v.ReferenceTransform.up, Where.Up(v)), -1, 1)) * Deg; helm.Widest = Math.Min(Math.Max(4, helm.Angle + (tail - 1 - pitch)), 18);
            // (the throttle no further back than it loses a metre a second each second: idle propellers brake it three times as hard, and one that comes down slow has its nose high and drops on its nose wheel)
            double mass = Math.Max(1e-6, v.totalMass), full = soars ? 0 : props != null ? props.Full(fast) / mass : Engines.Push(v, v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres, v.atmDensity, v.mach, out _) / mass, gives = (Engines.Now(v) + (props != null ? props.Now : 0)) / mass, holds = (gives - helm.Gains + Ship.Pull(v) * Math.Sin(helm.Rises / Deg) - 1.0) / Math.Max(0.05, full);
            Gas(p, soars || high < 0.4 || v.LandedOrSplashed ? 0 : high > 5 ? Math.Min(gas, 0.5) : Cut(holds, 0, 0.5)); if (braked) { braked = false; Brakes(v, false); }
            if (v.LandedOrSplashed) { if (double.IsNaN(off)) off = now; if (now - off > 0.12) { Say.Log("plane: down at " + fast.ToString("F0") + " m/s, sinking " + sagged.ToString("F1") + ", " + x.ToString("F0") + " m along, " + y.ToString("F1") + " beside, nose " + pitch.ToString("F1")); Go(Doing.Stop); } }
            else { off = double.NaN; sagged = Math.Max(0.3, -v.verticalSpeed); }
            if (high > 60 && now - since > 4) Go(Doing.Around);
        }

        void Stopping(Pilot p, Vessel v, double fast)
        {
            Says = "Slowing, " + Say.Fast(v.srfSpeed); fast = v.srfSpeed; to.Place(v.latitude, v.longitude, out double x, out double y); double line = to.Heading(x), head = Helm.HeadingOf(v, v.ReferenceTransform.up);
            if (!v.LandedOrSplashed && high > 1.5) { if (high > 6 && now - since < 4) { helm.Still = false; off = double.NaN; Go(Doing.Flare); return; } }
            if (Where.Afloat(v) || to.Wet)
            {
                // (on the water: that slows it by itself; its nose held up a little, or it digs in)
                p.Throttle(gas = 0); helm.Still = true; helm.Bank = 0; helm.Nods = 5; helm.Pitch = fast > 6 ? 5 : double.NaN; helm.Yaw = 0; if (fast > 1.5 && now - since < 60) return; Rests(p, v, "on the water, " + Say.Far(Math.Abs(x)) + " along, " + Math.Abs(y).ToString("F0") + " m beside the line"); return;
            }
            if (quits.Length == 0) grip.Ease(v); p.Throttle(gas = 0); helm.Still = true; helm.Bank = 0; helm.Nods = 3; double pitch = Math.Asin(Cut(Vector3d.Dot(v.ReferenceTransform.up, Where.Up(v)), -1, 1)) * Deg;
            // (its nose let down to how it stands on its wheels; one with a wheel at its tail holds that down, once its wings no longer carry it)
            double lies = rests + Math.Atan((to.High(x + 10) - to.High(x - 10)) / 20) * Deg; if (double.IsNaN(stands)) stands = lies; stands += Cut(Math.Min(pitch, lies) - stands, -0.4 * Dt, 2 * Dt);
            helm.Pitch = pitch > stands ? Math.Max(stands, pitch - 2.5) : fast > 0.7 * near ? pitch + 0.5 : stands;
            double course = line - Math.Atan(y / Math.Max(60, 3.5 * fast)) * Deg, turn = Cut(1.0 * World.Wrap(course - head) / Deg, -1, 1); turn = Cut(turn, -Math.Min(0.3, 1.8 / Math.Max(1, fast)), Math.Min(0.3, 1.8 / Math.Max(1, fast))); helm.Yaw = turn; Steer(p, v, turn, fast);
            // (the brakes once its nose is down, or it goes over it)
            if (braking || now - since > 1.5 && (pitch < stands + 3 || now - since > 4) || v.srfSpeed < 3) Slows(v, pitch, lies, to.Long - x);
            // (one without brakes may roll on for long)
            if (v.srfSpeed < 0.4 || now - since > 240)
            {
                brake.Full(v); if (quits.Length > 0) { Fail(quits); return; }
                Rests(p, v, Say.Far(Math.Abs(x)) + " along, " + Math.Abs(y).ToString("F0") + " m beside the line");
            }
        }

        /// <summary>
        /// The brakes on its wheels, as hard as it needs and no harder than it can take without going over its nose: by how far its foremost wheels
        /// stand before its middle and how high that lies over them, and by how its nose dips.
        /// </summary>
        void Slows(Vessel v, double pitch, double lies, double left)
        {
            double nose = -Where.Turns(v).x * Deg, going = v.srfSpeed, tips = WheelBrakes.Tips(v, before, foot, Math.Tan((rests - lies) / Deg)), most = Math.Min(0.6 * tips, Math.Max(4.5, 1.2 * going * going / (2 * Math.Max(30, left - 40))));
            if (!braking) { braking = true; Say.Log("plane: brakes at " + Say.Fast(going) + ", " + most.ToString("F1") + " m/s2 at most (goes over at " + tips.ToString("F1") + ")"); }
            brake.Press(v, most, (stands - pitch - 0.35 * nose) / 2.5);
        }
        static double Dt => Math.Max(0.005, TimeWarp.fixedDeltaTime);
        readonly WheelBrakes brake = new WheelBrakes(); readonly Grip grip = new Grip(); double stands = double.NaN; bool braking; string quits = "";

        public override void Ended(Pilot p, Vessel v)
        {
            Warp.Quick(0); p.Wing(null); p.Wheel = 0; props?.Leave(v); grip.Back();
            // (handed back in the air while they carry it: they stay out)
            if (flaps != null && flaps.Out && (v.LandedOrSplashed || Where.AirSpeed(v).magnitude > 1.3 * clean)) flaps.Let(false);
#if DEV
            sheet?.Dispose(); sheet = null; wrote = double.MaxValue;
#endif
        }

        readonly List<Vector3> corners = new List<Vector3>();
        /// <summary>The corners of a collider, in the world (a box round it that lies along the world's own axes is far too big for what stands slanting to them).</summary>
        void Corners(Collider c)
        {
            corners.Clear(); Transform t = c.transform; Vector3 mid, half;
            if (c is MeshCollider m && m.sharedMesh != null)
            {
                if (m.sharedMesh.isReadable) { m.sharedMesh.GetVertices(corners); for (int i = 0; i < corners.Count; i++) corners[i] = t.TransformPoint(corners[i]); return; }
                mid = m.sharedMesh.bounds.center; half = m.sharedMesh.bounds.extents;
            }
            else if (c is BoxCollider b) { mid = b.center; half = b.size * 0.5f; }
            else if (c is CapsuleCollider k) { mid = k.center; half = new Vector3(k.radius, k.radius, k.radius); half[k.direction] = Mathf.Max(k.radius, k.height * 0.5f); }
            else return;
            for (int i = 0; i < 8; i++) corners.Add(t.TransformPoint(mid + new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z)));
        }

        /// <summary>How high it stands and how far its nose can come up, measured: on its wheels, or once they are out.</summary>
        void Size(Vessel v)
        {
            sized = true; double wheels = Wheels(v); foot = wheels > 0.3 ? wheels : Touchdown.Lowest(v); if (v.LandedOrSplashed) { double over = Over(v); if (Math.Abs(over) < 2) foot += over; } tail = Tail(v); Numbers(v);
            Say.Log("plane: stands " + foot.ToString("F1") + " m under its middle (" + wheels.ToString("F1") + " by its wheels, nose at " + rests.ToString("F1") + ", the foremost " + before.ToString("F1") + " m before it); its nose comes up " + tail.ToString("F0") + "; lands at " + near.ToString("F0") + " m/s, lifts off at " + low.ToString("F0"));
        }
        bool sized; double outAt = double.NaN;

        /// <summary>How far its wheels reach below the middle of its mass while it lies level, by the game's own measure of a wheel; not a number: it has none.</summary>
        static double Wheels(Vessel v)
        {
            double low = double.NaN; Vector3 belly = v.ReferenceTransform.forward, com = v.CurrentCoM;
            foreach (Part q in v.parts) foreach (PartModule m in q.Modules) if (m is ModuleWheelBase w) { double d = Foot(w, com, belly); if (!(d <= low)) low = d; }
            return low;
        }
        static double Foot(ModuleWheelBase w, Vector3 com, Vector3 belly) { Transform t = w.part.partTransform; return w.groundHeightOffset != 0f ? Vector3.Dot(t.position - com, belly) + w.groundHeightOffset : Vector3.Dot(t.TransformPoint(w.WheelOrgPosR) - com, belly) + w.radius; }

        /// <summary>How far the nose can come up on the ground before the tail strikes it, degrees; and how long the craft is, for the steering.</summary>
        string strikes = "";
        double Tail(Vessel v)
        {
            Transform t = v.ReferenceTransform; Vector3 com = v.CurrentCoM, nose = t.up, belly = t.forward; float back = 0, front = 0, deep = 0, behind = 0; bool any = false;
            foreach (Part q in v.parts) foreach (PartModule m in q.Modules) if (m is ModuleWheelBase) { Vector3 d = q.transform.position - com; float a = Vector3.Dot(d, nose); back = any ? Mathf.Min(back, a) : a; front = any ? Mathf.Max(front, a) : a; any = true; }
            if (!any) return 12; reach = Math.Max(2, front - back); before = front; float first = 0, last = 0;
            foreach (Part q in v.parts) foreach (PartModule m in q.Modules) if (m is ModuleWheelBase w) { float a = Vector3.Dot(q.transform.position - com, nose), d = (float)Foot(w, com, belly); if (a > front - 0.4f) first = Mathf.Max(first, d); if (a < back + 0.4f) last = Mathf.Max(last, d); }
            rests = front - back > 0.8f ? Cut(Math.Atan((first - last) / (front - back)) * Deg, -12, 20) : 0;
            foreach (Part q in v.parts) foreach (PartModule m in q.Modules) if (m is ModuleWheelBase) { Vector3 d = q.transform.position - com; if (Vector3.Dot(d, nose) < back + 0.8f) deep = Mathf.Max(deep, (float)foot - 0.05f); }
            double least = 25;
            foreach (Part q in v.parts)
            {
                if (q.FindModuleImplementing<ModuleWheelBase>() != null) continue;
                foreach (Collider c in q.GetComponentsInChildren<Collider>())
                {
                    if (c == null || !c.enabled || c.isTrigger) continue; Corners(c);
                    foreach (Vector3 at1 in corners)
                    {
                        Vector3 k = at1 - com; behind = back - Vector3.Dot(k, nose); if (behind < 0.8f) continue;
                        double a = Math.Atan2(Math.Max(0.02, deep - Vector3.Dot(k, belly)), behind) * Deg; if (a < least) { least = a; strikes = q.partInfo.name + " " + c.name + ", " + behind.ToString("F2") + " behind, " + (deep - Vector3.Dot(k, belly)).ToString("F2") + " over the wheels' foot"; }
                    }
                }
            }
            return Math.Max(4.5, least);
        }

#if DEV
        System.IO.StreamWriter sheet; double wrote;
        void Trace(Vessel v, double fast)
        {
            bool close = doing == Doing.Flare && high < 1.2 || doing == Doing.Stop && now - since < 3;      // (each step around the touchdown)
            if (now - wrote < (close ? 0.005 : 0.2)) return; wrote = now;
            if (sheet == null) { System.IO.Directory.CreateDirectory(KSPUtil.ApplicationRootPath + "Logs/autopilot"); sheet = new System.IO.StreamWriter(new System.IO.FileStream(KSPUtil.ApplicationRootPath + "Logs/autopilot/plane.csv", System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete)) { AutoFlush = true }; sheet.WriteLine("t,doing,x,y,alt,high,fast,rises,climb,heading,course,bank,angle,goal,side,sp,sr,sy,gas,gains,lifts,pitch,left,wide,slow,q,wheel,cp,cr,cy,push,near,low,cruise,quick,says,props,spin,feet,want,has,steep,real,bent,rounds,lead"); }
            double x = 0, y = 0; (doing == Doing.Roll || doing == Doing.Lift ? from : to)?.Place(v.latitude, v.longitude, out x, out y); Vector3 k = helm.Stick, c = helm.Strength(v); double pitch = Math.Asin(Cut(Vector3d.Dot(v.ReferenceTransform.up, Where.Up(v)), -1, 1)) * Deg;
            var f = System.Globalization.CultureInfo.InvariantCulture;
            sheet.WriteLine(string.Format(f, "{0:F2},{1},{2:F0},{3:F1},{4:F1},{5:F1},{6:F1},{7:F2},{8:F2},{9:F1},{10:F1},{11:F1},{12:F2},{13:F2},{14:F2},{15:F2},{16:F2},{17:F2},{18:F2},{19:F2},{20:F2},{21:F1},{22:F0},{23:F1},{24:F1},{25:F2},{26:F2},{27:F2},{28:F2},{29:F2},{30:F1},{31:F1},{32:F1},{33:F0},{34:F0},{36:F2},{35},{37:F1},{38},{39:F0},{40:F0},{41:F3},{42:F3},{43:F3},{44:F2},{45:F0}",
                now, doing, x, y, v.altitude, high, fast, helm.Rises, helm.Climb, helm.Heading, World.Wrap(helm.Course), helm.Banked, helm.Angle, helm.Goal, helm.Side, k.x, k.y, k.z, gas, helm.Gains, helm.Lifts, pitch, way.Left, helm.Widest, slowest, Where.Press(v), v.ctrlState != null ? v.ctrlState.wheelSteer : 0, c.x, c.y, c.z, Engines.Now(v), near, low, cruiseHigh, cruiseFast, props != null ? props.Told().Replace(',', ' ') : "", wings != null && wings.Ready ? Where.Press(v) * wings.Held(Math.Max(0.02, v.mach), helm.Angle) / Math.Max(1e-6, v.totalMass) : 0, -Where.Turns(v).x * Deg, close ? Feet(v) : "", wanted, to != null ? glide.Has(v.altitude - to.High0 - foot, fast) : 0, glide.Steep, glide.Real, glide.Bent, glide.Rounds, way.Lead));
        }
        /// <summary>Each wheel at this step: how far pressed in (1 the whole way), what it carries and drags (kN), how fast its rim goes, m/s, and its brake.</summary>
        static string Feet(Vessel v)
        {
            var s = new System.Text.StringBuilder(); var f = System.Globalization.CultureInfo.InvariantCulture;
            foreach (Part p in v.parts) if (p.FindModuleImplementing<ModuleWheelBase>() is ModuleWheelBase w)
            {
                var c = w.Wheel != null ? w.Wheel.currentState : null; var b = p.FindModuleImplementing<ModuleWheels.ModuleWheelBrakes>();
                s.Append(Vector3d.Dot((Vector3d)p.partTransform.position - v.CoMD, v.ReferenceTransform.up).ToString("F1", f)); if (c != null) s.Append(c.grounded ? " in " + c.suspensionCompression.ToString("F2", f) + " bears " + c.downforce.ToString("F1", f) + " drags " + c.tireForce.y.ToString("F1", f) + " rim " + (c.angularVelocity * w.radius).ToString("F0", f) : " off"); if (b != null && b.brakeInput > 0) s.Append(" brake " + b.brakeInput.ToString("F2", f)); s.Append("; ");
            }
            return s.ToString();
        }
#endif
    }
}
