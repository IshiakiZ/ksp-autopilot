using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>The little the captain has to remember between two decisions; kept with the craft in the save.</summary>
    public sealed class Notes
    {
        /// <summary>The world it flies round, the one it is on its way to, and when it should be there.</summary>
        public string At = "", Going = "";
        public double There = double.NaN;
        /// <summary>Course corrections made on this stretch, and the time before which none more is made.</summary>
        public int Fixes; public double NotBefore = double.NaN;
        /// <summary>The spot the landing is aimed at, when the path passes over it, and whether the engine does the slowing.</summary>
        public bool Spot; public double Lat, Lon, Over = double.NaN; public bool Powered;
        public bool Passed, Landed, Waits;
        /// <summary>The port it last docked with, to be let go of before the trip goes on (0: none).</summary>
        public uint Port;
        /// <summary>Programs that went wrong one after another, and what the last one said.</summary>
        public int Wrong; public string Fault = "";

        public void Fresh() { Going = ""; There = NotBefore = Over = double.NaN; Fixes = 0; Spot = Powered = Passed = Landed = Waits = false; Wrong = 0; Fault = ""; }

        static string N(double d) => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        public void Save(ConfigNode n)
        {
            n.AddValue("at", At); n.AddValue("going", Going); n.AddValue("there", N(There)); n.AddValue("fixes", Fixes); n.AddValue("notBefore", N(NotBefore));
            if (Spot) { n.AddValue("lat", N(Lat)); n.AddValue("lon", N(Lon)); n.AddValue("over", N(Over)); n.AddValue("powered", Powered); }
            n.AddValue("passed", Passed); n.AddValue("landed", Landed); n.AddValue("waits", Waits); if (Port != 0) n.AddValue("port", Port); if (Fault.Length > 0) n.AddValue("fault", Fault);
        }
        public void Load(ConfigNode n)
        {
            double D(string k) => double.TryParse(n.GetValue(k) ?? "NaN", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : double.NaN;
            bool B(string k) { bool.TryParse(n.GetValue(k) ?? "False", out bool b); return b; }
            At = n.GetValue("at") ?? ""; Going = n.GetValue("going") ?? ""; There = D("there"); int.TryParse(n.GetValue("fixes") ?? "0", out Fixes); NotBefore = D("notBefore");
            Spot = n.HasValue("lat"); if (Spot) { Lat = D("lat"); Lon = D("lon"); Over = D("over"); Powered = B("powered"); }
            Passed = B("passed"); Landed = B("landed"); Waits = B("waits"); uint.TryParse(n.GetValue("port") ?? "0", out Port); Fault = n.GetValue("fault") ?? "";
        }
    }

    /// <summary>
    /// Flies the trip. It keeps no plan to follow step by step: each time nothing is being flown it looks at where the craft is, how it
    /// moves and where it should go, and starts the one thing to do next. So it goes on from wherever it finds itself: after a load, a
    /// burn that came out badly, a stage lost, or the player having flown a while by hand.
    /// </summary>
    public sealed class Captain
    {
        public static readonly Captain I = new Captain();

        /// <summary>The part it flies for: the one on the craft being flown.</summary>
        public Box Box { get; private set; }
        /// <summary>What it is doing, and how that goes, in a few words each.</summary>
        public string Doing = "", Says = "";
        public bool On => Box != null && Box.On;

        Task<Action> thinking; bool quit; string about = ""; Vessel flown; float gone = -1f;
        readonly Queue<Func<Program>> next = new Queue<Func<Program>>();
        double rest = -10;

        Notes Mem => Box.Notes; Trip Trip => Box.Trip;
        static double Now => Planetarium.GetUniversalTime();

        // ---------------------------------------------------------------- started and stopped

        public void Go(Box box)
        {
            if (box == null || box.Trip.Now == null) return;
            // (a planner left open from another craft: that one's trip is not for this one)
            Vessel v = FlightGlobals.ActiveVessel; if (v == null || !box.Aboard(v)) return; Box.Rest(v, box);
            if (box.Notes.Waits) { box.Notes.Waits = false; }
            box.On = true; box.Notes.Wrong = 0; box.Notes.Fault = ""; Box = box; Drop(); Warp.GoOn();
            // (a burn begun for another trip is not flown to its end; and one that ended before this trip is no part of it)
            if (Pilot.I.Program != null) Pilot.I.LetGo(""); Pilot.I.TakeEnded(); was = null;
            Say.Log("go: " + box.Trip.Now.Said(Shown));
        }

        public void Stop(string why = "")
        {
            Drop();
            if (Box != null) { Box.On = false; Box.Notes.Fault = why; Box.Rest(FlightGlobals.ActiveVessel, Box); }
            Doing = ""; Says = why;
            Pilot.I.LetGo(why); Warp.Stop();
            if (why.Length > 0) { Say.Log("stopped: " + why); ScreenMessages.PostScreenMessage("Autopilot: " + why, 8f, ScreenMessageStyle.UPPER_CENTER); }
        }

        void Drop() { quit = true; thinking = null; next.Clear(); }
        /// <summary>The scene is left: whatever was being worked out is dropped; the part keeps its trip.</summary>
        public void Left() { Drop(); Box = null; flown = null; Doing = Says = ""; Box.Kept.Clear(); }
        static string Shown(string name) { World w = SkyNow.All.Named(name); return w != null ? w.Told : name; }

        /// <summary>Each physics step, before the pilot's.</summary>
        public void Step()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !FlightGlobals.ready) return;
            if (v.state == Vessel.State.DEAD || v.parts == null || v.parts.Count == 0) { if (On) { Say.Log("the craft is lost"); Stop(); } return; }
            if (!ReferenceEquals(flown, null) && flown != v && On && Pilot.I.Program != null && Pilot.I.Program.GoesOn(v)) Box.Moves(flown.id, v.id);
            Box box = Box.Of(v);
            if (On && flown == v && box != Box && (box == null || !box.On && box.Trip.Now == null))
            {
                // (as a stage is let go the game may take the piece that falls for the craft flown, for a frame: only when that lasts has the part gone with it)
                if (gone < 0f) gone = Time.realtimeSinceStartup;
                if (Time.realtimeSinceStartup - gone < 0.7f) return;
                box = Box; box.Stay(v); Say.Log("the part went with a stage; the trip stays with " + v.vesselName);
            }
            gone = -1f; flown = v;
            if (box != Box) { bool same = Box != null && box != null && Pilot.I.Program != null && Pilot.I.Program.GoesOn(v); Box = box; if (!same) { Drop(); Pilot.I.TakeEnded(); } }
            Program ended = Pilot.I.TakeEnded(); if (box == null) { Doing = Says = ""; return; }
            if (!box.On) return;
            if (ended != null) After(ended);
            if (!box.On) return;
            Program p = Pilot.I.Program;
            if (p != null) { Doing = p.Name; Says = p.Says; return; }
            if (!Mem.Waits) Pilot.I.Idle();
            if (thinking != null)
            {
                Doing = about; Says = "";
                if (!thinking.IsCompleted) return;
                Task<Action> t = thinking; thinking = null;
                if (t.IsFaulted) { Wrong("Couldn't work out the way"); Say.Warn(t.Exception.ToString()); }
                else if (t.Result == null) Wrong("Couldn't find a way there");
                else try { t.Result(); } catch (Exception x) { Say.Warn(x.ToString()); Wrong("Something went wrong"); }
                return;
            }
            if (v.packed && !v.LandedOrSplashed || Time.timeSinceLevelLoad < 1.5f) return;
            if (next.Count > 0) { Program q = next.Dequeue()(); if (q != null) { Start(q); return; } }
            if (Now - rest < 0.4 && Now >= rest) return;
            rest = Now;
            try { Decide(v); }
            catch (Exception x) { Say.Warn(x.ToString()); Stop("Something went wrong"); }
        }

        Program was;
        void After(Program p)
        {
            was = p; Say.Log(p.Name + (p.Failed ? " failed" : " done") + (p.Why.Length > 0 ? ": " + p.Why : ""));
            if (p is Flight g && g.Afloat && p.Failed && FlightGlobals.ActiveVessel != null) heavy = FlightGlobals.ActiveVessel.id;
            if (p.Failed) { next.Clear(); if (p.Hopeless) Stop(p.Why); else Wrong(p.Why); return; }
            Mem.Wrong = 0;
            if (p is Entry e && !e.Through || p is Touchdown || p is Flight f && f.Down || p is Return h && h.Down || p is Drive w && w.There || p is Sail b && b.There || p is Hover u && u.Down) Mem.Landed = true;
            came = p is Drive || p is Sail ? "Arrived" : "Landed";
            if (p is Docking d) { Mem.Passed = true; Mem.Port = d.Port; }
            if (p is Undock) Mem.Port = 0;
            if (p is Hop o) Mem.Over = o.Over;
        }

        /// <summary>One that didn't come off the water on its wings: a boat, then.</summary>
        Guid heavy; string came = "Landed";

        /// <summary>One thing that went wrong is looked at afresh; the same again and again is not.</summary>
        void Wrong(string why)
        {
            Mem.Wrong++;
            if (why.Length == 0) { Stop(); return; }
            if (Mem.Wrong >= 3) Stop(why); else { Mem.There = double.NaN; rest = Now + 1.0; }
        }

        void Start(Program p) { Doing = p.Name; Says = ""; Say.Log("starts " + p.Name); Warp.NewPart(); if (FlightGlobals.ActiveVessel != null) Ship.Sleep(FlightGlobals.ActiveVessel); Pilot.I.Start(p); }

        /// <summary>Works something out on a thread of its own; what it hands back is done on the game's.</summary>
        void Think(string what, Func<Func<bool>, Action> work)
        {
            about = Doing = what; Says = ""; quit = false;
            thinking = Task.Run(() => work(() => quit));
        }

        /// <summary>
        /// Works out a fall through air; where a weather mod tells the wind, once more with the wind it will meet on that very way
        /// down (which can be asked for only on the game's thread, between the two).
        /// </summary>
        void Fallen<T>(string what, World here, AirTable sky, DragTable drag, double ground, Func<Func<bool>, T> work, Func<T, Push> burn, Action<T> then) where T : class
        {
            Think(what, stop =>
            {
                T a = work(stop); Push p = a != null ? burn(a) : null; var way = new List<double[]>();
                if (p != null) Fall.Through(here, sky, drag, p.After.R0, p.After.V0, p.When, ground, way);
                return () =>
                {
                    if (!FallNow.Blow(here, sky, way)) { then(a); return; }
                    Think(what, stop2 => { T b = work(stop2) ?? a; return () => then(b); });
                };
            });
        }

        // ---------------------------------------------------------------- where am I, and what now

        void Decide(Vessel v)
        {
            Stop s = Trip.Now;
            if (s == null) { Box.On = false; Doing = ""; Says = "Arrived"; return; }
            if (Mem.Waits) { Doing = "Waiting"; Says = v.LandedOrSplashed ? "Landed" : "Docked"; return; }
            // (docked for the stop before: off that craft again, and on alone)
            if (Mem.Port != 0 && !(s.Want == Want.Dock && Mem.Passed))
            {
                ModuleDockingNode held = Undock.Held(v, Mem.Port); if (held != null) { Start(new Undock(held, Box.Part ?? held.part)); return; }
                Mem.Port = 0;
            }
            World here = SkyNow.Of(v.mainBody), goal = SkyNow.All.Named(s.World);
            Vessel other = null;
            if (s.Want == Want.Meet || s.Want == Want.Dock)
            {
                if (s.Want == Want.Dock && Mem.Passed) { Reached(s, "Docked"); return; }
                other = FlightGlobals.Vessels.Find(x => x != null && x.id == s.Craft);
                if (other == null || other == v) { Stop("Can't find " + s.CraftName); return; }
                if (other.LandedOrSplashed) { Stop(s.CraftName + " isn't in orbit"); return; }
                goal = SkyNow.Of(other.mainBody);
                // (one that is only passing here is met where it goes on to, round the star)
                if (!goal.Star) { List<World> its = Drift.Rounds(s.CraftName, goal, SkyNow.PathOf(other), Now); if (its.Count > 0) goal = its[0].Over; }
            }
            if (goal == null) { Stop("Can't find " + s.World); return; }
            if (!v.IsControllable) { Doing = "No control of the craft"; Says = v.isEVA ? "" : Empty(v) ? "Nobody is in it" : "No power or no signal"; return; }
            if (Mem.At != here.Name)
            {
                Mem.At = here.Name; Mem.Fixes = 0; if (Mem.Going == here.Name) { Mem.Going = ""; Mem.There = double.NaN; }
                // (a turn planned for further on, on the way it is on, still stands)
                if (!(Mem.NotBefore > Now + 100 && Mem.There > Mem.NotBefore)) Mem.NotBefore = double.NaN;
            }

            if (v.LandedOrSplashed) { Ground(v, s, here, goal, other); return; }
            Conic path = SkyNow.PathOf(v);
            double r = path.R0.Size; bool rising = V3.Dot(path.R0, path.V0) > 0, leaves = path.Alpha <= 0 || path.ApR > here.Reach;
            bool under = path.PeR < here.Radius + (here.Air > 0 ? here.Air : Math.Min(here.Hills, 3000)) - 100, hits = under && !(leaves && rising);
            // (a moon catches it before it is down again: nothing to be put right here)
            if (hits && here.Moons.Count > 0 && r > here.Radius + here.Air && Drift.From(here, path.R0, path.V0, Now, Now + 1e8, 1)[0].End == Ends.Enters) hits = false;
            if (goal == here && s.Want == Want.Land) { Land(v, s, here, path, rising, leaves, hits); return; }
            if (hits) { Lift(v, s, here, path, rising); return; }
            if (goal == here) { if (other != null) Join(v, s, here, path, other, leaves); else Here(v, s, here, path, rising, leaves); return; }
            if (goal.Under(here)) Down(v, s, here, goal, path, leaves);
            else Out(v, s, here, goal, path, leaves, other);
        }

        void Reached(Stop s, string what)
        {
            Trip.On++; Mem.Fresh(); next.Clear();
            Say.Log(what + " (" + s.Said(Shown) + ")");
            ScreenMessages.PostScreenMessage(what, 6f, ScreenMessageStyle.UPPER_CENTER);
            Says = what;
            if (Trip.Now == null) { Box.On = false; Doing = ""; Pilot.I.LetGo(""); }
            else if (s.Want == Want.Land && !Trip.Straight || s.Want == Want.Dock) { Mem.Waits = true; Doing = "Waiting"; Pilot.I.LetGo(""); }
        }

        bool Enough(Vessel v, double size, string what)
        {
            Ship ship = Ship.Of(v); double has = ship.Speed;
            // (the game's own sums turned off, or not made yet: nothing to say no by)
            if (size <= has * 1.02 + 5 || CheatOptions.InfinitePropellant || !ship.Ready) return true;
            Stop("Not enough fuel " + what + ": needs " + Say.Fast(size) + ", has " + Say.Fast(has));
            return false;
        }

        // ---------------------------------------------------------------- on the ground

        void Ground(Vessel v, Stop s, World here, World goal, Vessel other)
        {
            // (a plane: on its wheels, nose to the horizon; not one that has rotors to hang from)
            Kind kind = here.Air > 0 && !Hover.Turns(v) ? Kind.Of(v) : null; bool rolls = kind != null && kind.Rolls(v) && kind.LowOn(v.mainBody, here) < 135;
            if (goal == here && s.Want == Want.Land)
            {
                double far = s.Spot ? here.Apart(v.latitude, v.longitude, s.Lat, s.Lon) : 0;
                Strip runway = s.Spot ? Fields.For(here, s.Lat, s.Lon, v) : null; bool on = runway != null && Fields.Under(v, here)?.Name == runway.Name;
                bool goes = s.Spot && far > 12 && (Rover.Of(v)?.Stands(v) == true || Hover.Can(v) || far > 60 && Where.Afloat(v) && Sail.Ahead(v).sqrMagnitude > 0.5);
                if (!Mem.Landed && s.Spot && far > 300 && far < 2500 && !goes && OneLeap(v, s, here)) return;
                // (come down on the water: the rest of the way like a boat)
                if (Mem.Landed && was is Flight && far > 60 && far < 6000 && Where.Afloat(v) && Sail.Ahead(v).sqrMagnitude > 0.5 && SkyNow.BottomAt(here, s.Lat, s.Lon) < -3) { Start(new Sail(here, s.Lat, s.Lon, s.Place)); return; }
                if (Mem.Landed || far < (rolls && s.Spot ? 800 : 2500) && !on && !goes && (s.Spot || v.situation != Vessel.Situations.PRELAUNCH)) { Reached(s, s.Spot && far > 300 && !on ? "Landed " + Say.Far(far) + " away" : came); return; }
            }
            // (on driven wheels: over the ground, as far as that is worth it for one that could fly there too)
            if (goal == here && s.Want == Want.Land && s.Spot && ByRoad(v, s, here)) return;
            // (afloat: a place in the water near by it swims to; further off, or on land, it flies, if it can lift off the water)
            bool swims = Where.Afloat(v) && Sail.Ahead(v).sqrMagnitude > 0.5; if (swims && v.id == heavy) rolls = false;
            if (swims && goal == here && s.Want == Want.Land && s.Spot && here.Apart(v.latitude, v.longitude, s.Lat, s.Lon) < 6000 && SkyNow.BottomAt(here, s.Lat, s.Lon) < -3) { Start(new Sail(here, s.Lat, s.Lon, s.Place)); return; }
            if (rolls && goal == here && s.Want == Want.Land && ByAir(v, s, here, kind)) return;
            if (rolls && !kind.Rockets) { Stop(goal == here && s.Want == Want.Land ? "Not enough fuel to fly there" : kind.Spins ? "Propellers can't leave the air" : "Jet engines can't leave the air"); return; }
            if (goal == here && s.Want == Want.Land && s.Spot && ByHover(v, s, here)) return;
            if (goal == here && s.Want == Want.Land && s.Spot && OneLeap(v, s, here)) return;
            // (afloat, and its engines push it along and not up: a boat)
            if (swims) { if (goal == here && s.Want == Want.Land && s.Spot) Start(new Sail(here, s.Lat, s.Lon, s.Place)); else Stop("Can't lift off from the water like this"); return; }
            if (Turned(v)) { Stop(goal == here && s.Want == Want.Land ? "Its rotors can't lift it like this" : "Helicopters can't leave the air"); return; }
            if (Hover.Can(v)) { Stop(goal == here && s.Want == Want.Land ? "Not enough fuel to fly there" : "Its engines don't push along its nose"); return; }
            double lat = v.latitude, lon = v.longitude, now = Now, low = here.Low; Conic them = other != null && goal == here ? SkyNow.PathOf(other) : null;
            bool probe = !double.IsNaN(s.Low) && goal == here && s.Want == Want.Orbit && s.Low < 2.5 * here.Low;
            double height = probe ? Math.Max(s.Low, here.Clear - here.Radius + 2000) : low;
            if (them != null && goal == here) { double o = them.PeR - here.Radius; if (Math.Abs(o - height) < 8000 && them.E < 0.05) height = o - 15000 > here.Clear - here.Radius + 3000 ? o - 15000 : o + 15000; }
            double day = Math.Abs(here.Day), most = day > 0 ? Math.Min(day * 1.02, 6e5) : 0;

            Action Up(double when, V3? plane, double tilt, string why) => () =>
            {
                if (rolls) { if (when - Now > 25) { next.Enqueue(() => new Climb(here, height, plane, tilt)); Start(new Coast(why, when - 12)); } else Start(new Climb(here, height, plane, tilt)); return; }
                if (when - Now > 25) { next.Enqueue(() => new Launch(here, height, plane, tilt)); Start(new Coast(why, when - 12)); }
                else Start(new Launch(here, height, plane, tilt));
            };

            if (goal == here)
            {
                if (them != null)
                {
                    V3 n = them.H.Unit; double when = Rounds.Under(here, lat, lon, n, now + 20, most, out double off);
                    Up(when, off < 25 ? n : (V3?)null, 0, "Waiting to launch")(); return;
                }
                double tilt = s.Want == Want.Land && s.Spot ? Math.Abs(s.Lat) + 0.2 : double.IsNaN(s.Tilt) ? 0 : s.Tilt;
                Up(now, null, tilt, "")(); return;
            }
            // (to a moon of this world, or further down: up in the plane that moon keeps to, if the ground here ever turns under it)
            if (goal.Under(here))
            {
                World to = Sky.Toward(here, goal); V3 n = to.Path.H.Unit; if (n.Z * (here.Day < 0 ? -1 : 1) < 0) n = -n;
                double when = Rounds.Under(here, lat, lon, n, now + 20, most, out double off);
                bool inIt = off < 0.5 && to.Path.Tilt(World.Axis) > 1.5;
                Up(inIt ? when : now, inIt ? n : (V3?)null, 0, "Waiting to launch")(); return;
            }
            // (home from a moon: any low orbit does)
            World common = Sky.Common(here, goal); List<World> its = other != null && common == goal && goal.Star ? Drift.Rounds(s.CraftName, SkyNow.Of(other.mainBody), SkyNow.PathOf(other), now) : null;
            if (common == null || common == goal && (its == null || its.Count == 0)) { Up(now, null, 0, "")(); return; }
            // (to another world: the time to leave is looked for first, and waited for down here, then the launch goes up into the plane the way out lies in)
            World dest = its != null ? its[its.Count - 1] : Sky.Toward(common, goal); double worth = Trip.Worth; int chutes = Ship.Of(v).Chutes; double park = here.Radius + low;
            Think("Finding the way to " + dest.Told, stop =>
            {
                Way way = its != null ? Legs.Window(here, null, park, common, its, s, now + 1800, worth, stop, out _) : Legs.Window(here, null, park, common, dest, goal, s, chutes, now + 1800, worth, stop);
                if (way == null) return null;
                List<World> chain = Ways.Chain(here, common);
                double P = 2 * Math.PI * Math.Sqrt(park * park * park / here.Mu), latest = way.Leaves - 1500 - 0.6 * P - (chain.Count > 1 ? 0.3 * chain[0].Path.Period : 0), from = Math.Max(now + 20, latest - Math.Max(3600, Math.Min(most, 1.5e5)));
                V3 left = Ways.LeftBelow(chain, way.Left, way.Leaves);
                if (from > latest) latest = from;
                double when = Rounds.Holding(here, lat, lon, left, from, latest, out V3 plane);
                return () => { Say.Log("the way to " + dest.Name + ": leaves in " + Say.Long(way.Leaves - Now) + ", " + way.Out.ToString("F0") + " + " + way.Mid.ToString("F0") + " + " + way.In.ToString("F0") + " m/s, " + Say.Long(way.There - way.Leaves) + " on the way"); Up(when, plane, 0, "Waiting for the way to " + dest.Told)(); };
            });
        }

        /// <summary>It is held up by rotors, and has no engine of the common kind.</summary>
        static bool Empty(Vessel v) { if (v.GetCrewCount() > 0) return false; foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleCommand c && c.minimumCrew == 0) return false; return true; }
        static bool Turned(Vessel v)
        {
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleEngines e && e.maxFuelFlow > 0) return false; return Props.Any(v);
        }

        // ---------------------------------------------------------------- in one leap

        /// <summary>To a place on a world without air straight over, where that takes less than an orbit and back would.</summary>
        bool OneLeap(Vessel v, Stop s, World here)
        {
            double far = here.Apart(v.latitude, v.longitude, s.Lat, s.Lon); if (here.Air > 0 || !here.Ground || far > 1.1 * here.Radius) return false;
            double acc = Ship.PushAt(v, 0, true) / Math.Max(1e-6, v.totalMass); if (acc < 1.25 * Ship.Pull(v)) { Say.Log("no leap: its engines give " + acc.ToString("F2") + " m/s2 against a pull of " + Ship.Pull(v).ToString("F2")); return false; } double lat = s.Lat, lon = s.Lon; SkyNow.Flat(here, ref lat, ref lon, Math.Min(700, 0.4 * far));
            Arc a = Leap.Find(here, v.latitude, v.longitude, lat, lon, Now + 12, acc, (la, lo) => SkyNow.GroundAt(here, la, lo)); if (a == null) { Say.Log("no leap over " + Say.Far(far) + " clears the hills"); return false; }
            double heavy = acc / Ship.Pull(v), cost = (1 + 1.25 / (heavy * heavy)) * a.All + 40 + 15 * Ship.Pull(v), round = 2.3 * Astro.Round(here.Mu, here.Radius + here.Low) + 60; Say.Log("a leap of " + Say.Far(far) + ": " + a.Out.ToString("F0") + " + " + a.In.ToString("F0") + " m/s, " + Say.Long(a.Time) + "; an orbit and back about " + round.ToString("F0"));
            if (cost > round) return false; if (!Enough(v, cost, "to get there")) return true;
            Mem.Spot = true; Mem.Lat = lat; Mem.Lon = lon; Mem.Over = double.NaN; Mem.Powered = false; Start(new Hop(here, lat, lon, a)); return true;
        }

        // ---------------------------------------------------------------- hanging in the air

        /// <summary>To a place on this world for a craft that hangs from its rotors, or on engines that push straight up through its belly.</summary>
        bool ByHover(Vessel v, Stop s, World here)
        {
            if (!Hover.Can(v)) return false; double far = here.Apart(v.latitude, v.longitude, s.Lat, s.Lon); if (!Hover.Turns(v) && !Enough(v, Hover.Costs(v, far), "to fly there")) return true;
            Start(new Hover(here, s.Lat, s.Lon, s.Place)); return true;
        }

        // ---------------------------------------------------------------- on wheels

        /// <summary>To a place on this world over the ground, for a craft that stands on driven wheels.</summary>
        bool ByRoad(Vessel v, Stop s, World here)
        {
            Rover r = Rover.Of(v); if (r == null || !r.Stands(v)) return false; Kind kind = here.Air > 0 ? Kind.Of(v) : null; double far = here.Apart(v.latitude, v.longitude, s.Lat, s.Lon);
            // (a plane with motors in its wheels flies; one with rockets that lifts off drives what is near)
            if (kind != null && kind.Rolls(v) && far > 1500) return false; if (far > 60000 && Ship.PushAt(v, v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres, true) > 1.2 * v.totalMass * Ship.Pull(v)) return false;
            Start(new Drive(here, s.Lat, s.Lon, s.Place)); return true;
        }

        // ---------------------------------------------------------------- on wings

        /// <summary>Where a landing on wings goes: the place asked for, or a runway, or (none here) nothing.</summary>
        static bool Where1(Stop s, World here, Vessel v, out double lat, out double lon, out string name)
        {
            lat = s.Lat; lon = s.Lon; name = s.Place.Length > 0 ? s.Place : here.Told; if (s.Spot) return true;
            Strip r = Fields.Near(here, v.latitude, v.longitude, 1e9); if (r == null) return false; r.Spot(0.5 * r.Long, 0, out lat, out lon); name = r.Name; return true;
        }

        /// <summary>To a place on this world through its air, as a plane; false: too far for its fuel, and it could go round through space instead.</summary>
        bool ByAir(Vessel v, Stop s, World here, Kind kind)
        {
            if (!Where1(s, here, v, out double lat, out double lon, out string name)) { lat = v.latitude; lon = v.longitude; }
            double far = here.Apart(v.latitude, v.longitude, lat, lon);
            if (kind.Rockets && far > 40000 && Flight.Range(v, here, kind.Wings) < far) return false;
            Start(new Flight(here, lat, lon, name, Where.Afloat(v), v) { Hurry = Trip.Haste == Haste.Cheap ? 0 : Trip.Haste == Haste.Fast ? 1 : 0.3 }); return true;
        }

        // ---------------------------------------------------------------- the way to another world

        /// <summary>How it should come by a world: the lowest distance, and the tilt of the way past where that matters.</summary>
        Aim AimAt(Vessel v, World to, World goal, Stop s, double fast)
        {
            if (to != goal)
            {
                // (on to a moon of its: past about as far out as that moon keeps, the way it goes round)
                World moon = Sky.Toward(to, goal); double at = 0.92 * moon.Path.PeR;
                return new Aim(Math.Max(to.Clear + 5000, Math.Min(at, 0.45 * to.Reach)), Math.Min(moon.Path.Tilt(World.Axis), 90));
            }
            if (s.Want == Want.Land)
            {
                double tilt = s.Spot ? Math.Abs(s.Lat) : double.NaN;
                if (to.Air > 0 && Direct(v, to, fast)) return new Aim(EntryLow(v, to, fast), tilt);
                return new Aim(to.Radius + to.Low, tilt);
            }
            if (s.Want == Want.Orbit || s.Want == Want.Pass) return new Aim(Legs.LowR(to, s), s.Tilt);
            return new Aim(to.Radius + to.Low);
        }

        /// <summary>Whether this is the last stop of the trip: nothing has to lift off again after it.</summary>
        bool Last => Box == null || Box.Trip.On + 1 >= Box.Trip.Stops.Count;

        /// <summary>Whether to go straight into the air of a world it comes to, instead of into an orbit first: when it can come down that way and has not the fuel for the other.</summary>
        static bool Direct(Vessel v, World to, double fast)
        {
            Ship ship = Ship.Of(v);
            if (ship.Chutes == 0 && ship.Shields == 0) return false;
            double low = to.Radius + to.Low, stop = Ways.Between(to, fast, low, low);
            return ship.Speed < stop + 160;
        }

        /// <summary>The highest low point from which the air surely keeps it: found by flying it down on paper.</summary>
        double EntryLow(Vessel v, World to, double fast)
        {
            try
            {
                AirTable air = FallNow.AirOver(SkyNow.Body(to)); DragTable drag = FallNow.DragOf(v, Entry.Sheds(v, to, Last));
                for (double share = 0.80; share > 0.2; share -= 0.03)
                {
                    double pe = to.Radius + share * to.Air, top = to.Radius + to.Air + 2000;
                    double vt = Math.Sqrt(fast * fast + 2 * to.Mu / top), vp = Math.Sqrt(fast * fast + 2 * to.Mu / pe), across = vp * pe / top, down = Math.Sqrt(Math.Max(0, vt * vt - across * across));
                    Fallen f = Fall.Through(to, air, drag, new V3(top, 0, 0), new V3(-down, across, 0), 0, 0);
                    if (f != null && f.Down) return to.Radius + Math.Max(0.2, share - 0.05) * to.Air;
                }
            }
            catch (Exception x) { Say.Warn(x.Message); }
            return to.Radius + 0.42 * to.Air;
        }

        // ---- down the tree: to a moon of the world it goes round, or a planet of the sun's

        void Down(Vessel v, Stop s, World here, World goal, Conic path, bool leaves)
        {
            World to = Sky.Toward(here, goal); double now = Now;
            double till = leaves ? Math.Max(now + 10, path.WhenAt(here.Reach, true, now)) : now + 1.7 * path.Period;
            if (double.IsNaN(till)) till = now + 1e7;
            Stretch pass = Drift.From(here, path.R0, path.V0, now, till, 7).Find(x => x.At == to);
            bool sent = Mem.Going == to.Name && !double.IsNaN(Mem.There) && Mem.There > now + 120;
            if (pass != null) { UnderWay(v, s, here, to, goal, path, pass); return; }
            if (sent && Mem.Fixes < 5)
            {
                // (on the way, but as it goes it misses: at the time the way was to be bent anyway, or as soon as may be)
                double when = Math.Max(now + 90, double.IsNaN(Mem.NotBefore) ? 0 : Mem.NotBefore);
                if (when - now > 400) { Start(new Coast("On the way to " + to.Told, when - 150)); return; }
                Bend(v, s, here, to, goal, path, when, Mem.There); return;
            }
            // ---- a new way there
            double from = now + 100, worth = Trip.Worth, span = leaves ? Math.Max(200, till - now - 600) : Math.Min(Ways.Again(path, to.Path) * 1.05, path.Period > 5e5 ? 3 * path.Period : Math.Max(1.05 * path.Period, Math.Min(to.Path.Period * 0.2, 90000)));
            int chutes = Ship.Of(v).Chutes; double meets = Math.Abs(Astro.Round(here.Mu, to.Path.PeR) * 0.4); Aim aim = AimAt(v, to, goal, s, meets);
            int steps = double.IsInfinity(path.Period) ? 80 : (int)Math.Max(60, Math.Min(400, span / Math.Min(path.Period, to.Path.Period) * 60));
            double floor = Math.Min(here.Clear, path.PeR);
            Think("Finding the way to " + to.Told, stop =>
            {
                double Leave(double t, V3 dv) { path.At(t, out V3 r, out V3 u); V3 w = u + dv; double less = V3.Dot(r, w) < 0 ? floor - Ways.LowOf(here.Mu, r, w) : 0; return dv.Size + (less > 0 ? 2000 + 0.1 * less : 0); }
                Way way = Ways.Find(path, to.Path, from, span, steps, Leave, m => Legs.StopCost(to, goal, s, chutes, m.Size), worth, double.MaxValue, leaves ? 0.05 : 0.3, 1.9, stop);
                if (way == null) return null;
                path.At(way.Leaves, out V3 at, out V3 had);
                Push push = null;
                if (!way.HasMid && Ways.Reach(here, at, way.Leaves, to, way.There, aim, path.H, out V3 go, out V3 off, out _))
                    push = new Push { At = here, When = way.Leaves, Before = path, After = new Conic(here.Mu, at, go, way.Leaves), Toward = to.Path.PlaceAt(way.There) + off, ThereAt = way.There };
                if (push == null) push = new Push { At = here, When = way.Leaves, Before = path, After = new Conic(here.Mu, at, way.Start, way.Leaves), Toward = way.To, ThereAt = way.There };
                return () =>
                {
                    Say.Log("the way to " + to.Name + ": burns " + push.Size.ToString("F1") + " m/s in " + Say.Long(way.Leaves - Now) + ", there in " + Say.Long(way.There - Now) + (way.HasMid ? ", turning on the way (" + way.Mid.ToString("F1") + " m/s)" : "") + ", stops for " + way.In.ToString("F0") + " m/s");
                    if (!Enough(v, push.Size, "for the way to " + to.Told)) return;
                    Mem.Going = to.Name; Mem.There = way.There; Mem.Fixes = 0; Mem.NotBefore = way.HasMid ? way.MidAt : way.Leaves + 0.12 * (way.There - way.Leaves);
                    Send("To " + to.Told, push, v, path);
                };
            });
        }

        /// <summary>It comes by the world it is on its way to: as it should, or put right.</summary>
        void UnderWay(Vessel v, Stop s, World here, World to, World goal, Conic path, Stretch pass)
        {
            double now = Now, left = pass.From - now, low = pass.Path.PeR; Aim aim = AimAt(v, to, goal, s, pass.Path.Left);
            Mem.Going = to.Name; Mem.There = pass.Path.PeT;
            double tilt = pass.Path.Tilt(World.Axis), off = Math.Abs(low - aim.Low), wide = double.IsNaN(aim.Tilt) ? 0 : Math.Abs(tilt - Math.Max(aim.Tilt, Math.Abs(90 - V3.Angle(pass.Path.V0, World.Axis) * 180 / Math.PI)));
            bool rough = off > Math.Max(0.06 * aim.Low, 8000) || wide > 6, exact = off < Math.Max(0.004 * aim.Low, 1200) && wide < 1.5;
            double when = double.IsNaN(Mem.NotBefore) ? now : Mem.NotBefore;
            if (left < 400 || exact || Mem.Fixes >= 5) { Start(new Coast("On the way to " + to.Told, pass.From + 5)); return; }
            // (a rough miss is put right at the time set for it; a small one once more than half of the way is behind it)
            if (when < now) when = now;
            if (!rough && Mem.Fixes == 0 && when < now + 0.35 * left) when = now + 0.35 * left;
            if (when > now + 300) { Start(new Coast("On the way to " + to.Told, Math.Min(when - 120, pass.From + 5))); return; }
            Bend(v, s, here, to, goal, path, now + 100, pass.Path.PeT);
        }

        /// <summary>A burn on the way that makes the pass what it should be.</summary>
        void Bend(Vessel v, Stop s, World here, World to, World goal, Conic path, double when, double there)
        {
            Stretch p0 = Ways.Pass(here, path.R0, path.V0, path.T0, to, there); Aim aim = AimAt(v, to, goal, s, p0 != null ? p0.Path.Left : 0.25 * Astro.Round(here.Mu, to.Path.PeR));
            Think("Working out the course", stop =>
            {
                Push push = Ways.Correct(here, path, when, to, there, aim);
                return () =>
                {
                    Mem.Fixes++;
                    if (push == null) { Say.Log("no correction found"); Mem.There = double.NaN; Mem.Going = ""; Mem.Fixes = 9; Wrong("Couldn't find a way to " + to.Told); return; }
                    double left = there - Now; Mem.NotBefore = Now + 0.55 * left;
                    Say.Log("a correction of " + push.Size.ToString("F2") + " m/s in " + Say.Long(push.When - Now));
                    if (push.Size < 0.12) return;
                    if (!Enough(v, push.Size, "to get to " + to.Told)) return;
                    Start(new Burn("Correcting the course", push.When, (r, t) => push.After.SpeedAt(t)) { Fine = 0.04 });
                };
            });
        }

        // ---- up the tree: away from the world it goes round

        void Out(Vessel v, Stop s, World here, World goal, Conic path, bool leaves, Vessel craft)
        {
            double now = Now;
            if (leaves)
            {
                double low = here.Clear;
                if (V3.Dot(path.R0, path.V0) < 0 && path.PeR < low) { Trim(here, path, new Aim(low + 3000)); return; }
                Stretch d = Drift.From(here, path.R0, path.V0, now, now + 1e9, 1)[0];
                Start(new Coast("Leaving " + here.Told, d.To + 3)); return;
            }
            World over = here.Over, common = Sky.Common(here, goal); double worth = Trip.Worth; Ship ship = Ship.Of(v); int chutes = ship.Chutes;
            if (over == null || common == null) { Stop("Couldn't find a way there"); return; }
            // (a craft or an asteroid that goes round the star: straight to it, as to a planet)
            List<World> its = craft != null && common == goal && goal.Star ? Drift.Rounds(s.CraftName, SkyNow.Of(craft.mainBody), SkyNow.PathOf(craft), now) : null; bool lone = its != null && its.Count > 0;
            if (common == goal && !lone)
            {
                // (back to the world this one goes round; from a moon's moon, or to the sun, one step at a time)
                double other;
                if (over == goal)
                {
                    double fast = Math.Sqrt(Math.Max(0, 2 * over.Mu / (over.Radius + over.Low) - 2 * over.Mu / (over.Radius + over.Low + here.Path.PeR)));
                    double esc = Math.Sqrt(2 * over.Mu / (over.Radius + over.Low)), arrive = Astro.SpeedBetween(over.Mu, over.Radius + over.Low, here.Path.PeR), stop = arrive - Astro.Round(over.Mu, over.Radius + over.Low);
                    bool straight = s.Want == Want.Land && over.Air > 0 && (ship.Chutes > 0 || ship.Shields > 0) && ship.Speed < stop + 160 + 1.1 * Ways.Between(here, 0, path.PeR, path.PeR);
                    other = straight ? EntryLow(v, over, 1) : s.Want == Want.Orbit || s.Want == Want.Pass ? Legs.LowR(over, s) : over.Radius + over.Low;
                    if (s.Want == Want.Orbit && other > here.Path.PeR * 0.9 && other < here.Path.ApR * 1.1) other = here.Path.PeR * 0.8;
                }
                else other = Math.Min(0.6 * over.Reach, 1.6 * here.Path.ApR);
                bool homes = over == goal && s.Want == Want.Land && s.Spot && over.Air > 0 && other < over.Radius + over.Air; AirTable sky = null; DragTable drag = null; double ground = 0;
                if (homes) { sky = FallNow.AirOver(SkyNow.Body(over)); drag = FallNow.DragOf(v, Entry.Sheds(v, over, Last)); ground = SkyNow.GroundAt(over, s.Lat, s.Lon); }
                Think("Finding the way to " + over.Told, stop =>
                {
                    Push p = homes ? Fall.Home(here, path, sky, drag, s.Lat, s.Lon, other, ground, now + 100, worth, stop) : null;
                    if (p == null) p = Ways.Up(here, path, other, now + 100, 1.1 * path.Period);
                    if (p == null) return null;
                    return () => { Say.Log("back to " + over.Name + ": " + p.Size.ToString("F1") + " m/s in " + Say.Long(p.When - Now)); if (!Enough(v, p.Size, "to leave " + here.Told)) return; Mem.There = double.NaN; Mem.Going = ""; Send(over == goal ? "Back to " + over.Told : "Leaving " + here.Told, p, v, path); };
                });
                return;
            }
            World to = lone ? its[its.Count - 1] : Sky.Toward(common, goal);
            Think("Finding the way to " + to.Told, stop =>
            {
                Way way = lone ? Legs.Window(here, path, path.PeR, common, its, s, now + 200, worth, stop, out _) : Legs.Window(here, path, path.PeR, common, to, goal, s, chutes, now + 200, worth, stop);
                if (way == null) return null;
                Push p = Ways.Leave(here, path, common, way, way.To, way.There, now + 100);
                if (p == null) return null;
                return () =>
                {
                    Say.Log("the way to " + to.Name + ": burns " + p.Size.ToString("F1") + " m/s in " + Say.Long(p.When - Now) + ", there in " + Say.Long(way.There - Now) + (way.HasMid ? ", turning on the way (" + way.Mid.ToString("F1") + " m/s)" : "") + ", stops for " + way.In.ToString("F0") + " m/s");
                    if (!Enough(v, p.Size, "for the way to " + to.Told)) return;
                    Mem.Going = lone ? "" : to.Name; Mem.There = way.There; Mem.Fixes = 0; Mem.NotBefore = way.HasMid ? way.MidAt : double.NaN;
                    Send("Leaving for " + to.Told, p, v, path);
                };
            });
        }

        /// <summary>
        /// Starts a burn; one that takes a good part of a round (weak engines) is made in pieces, each at the same place of the orbit,
        /// some rounds ahead: far from that place a push does little for the speed, and much to the ground's advantage.
        /// </summary>
        void Send(string what, Push push, Vessel v, Conic path)
        {
            double time = Ship.BurnTime(v, push.Size, out _), P = path.Period;
            var burn = Burn.Of(what, push);
            if (!double.IsNaN(time) && !double.IsInfinity(P) && time > 0.17 * P && P < 40000)
            {
                double free = Math.Sqrt(2 * push.At.Mu / path.PlaceAt(push.When).Size) * 0.985 - path.SpeedAt(push.When).Size, piece = Math.Min(push.Size * 0.13 * P / time, free);
                double rounds = Math.Ceiling(time / (0.13 * P)) * 2 + 1, when = push.When - rounds * P;
                while (when < Now + 100 && rounds > 1) { rounds--; when += P; }
                if (rounds > 1 && piece > 5 && when > Now + 60)
                {
                    Say.Log("in pieces: " + piece.ToString("F0") + " m/s first, " + rounds + " rounds ahead");
                    V3 plane = push.After.H.Unit;
                    burn = new Burn(what + ", first part", when, (r, t) => push.Left.HasValue ? Astro.LeaveWith(push.At.Mu, r, push.Left.Value, push.Edge) : V3.Cross(plane, r).Unit * push.After.SpeedAt(push.When).Size) { Most = piece };
                    Mem.There = double.NaN; Mem.Going = "";
                }
            }
            Start(burn);
        }

        void Trim(World here, Conic path, Aim aim)
        {
            double when = Now + 80;
            Push p = Ways.Trim(here, path, when, aim);
            if (p.Size < 0.1) { Start(new Coast("On the way to " + here.Told, when + 60)); return; }
            Say.Log("trims the pass by " + p.Size.ToString("F2") + " m/s: low " + ((p.After.PeR - here.Radius) / 1000).ToString("F1") + " km");
            Start(new Burn("Correcting the course", when, (r, t) => p.After.SpeedAt(t)) { Fine = 0.04 });
        }

        // ---------------------------------------------------------------- at the world wanted

        void Here(Vessel v, Stop s, World here, Conic path, bool rising, bool leaves)
        {
            double now = Now, low = Legs.LowR(here, s), high = Legs.HighR(here, s);
            if (s.Want == Want.Pass)
            {
                if (rising || !leaves) { Reached(s, "Passed " + here.Told); return; }
                if (path.PeT - now > 900 && Mem.Fixes < 3 && Math.Abs(path.PeR - low) > Math.Max(2000, 0.01 * low)) { Mem.Fixes++; Trim(here, path, new Aim(low, s.Tilt)); return; }
                Start(new Coast("Coming by " + here.Told, path.PeT + 20)); return;
            }
            if (leaves) { Arrive(v, here, path, rising, new Aim(low, s.Tilt), high); return; }
            V3? plane = null;
            if (!double.IsNaN(s.Tilt))
            {
                V3 h = path.H.Unit, flat = h.Off(World.Axis); double a = s.Tilt * Math.PI / 180;
                if (Math.Abs(path.Tilt(World.Axis) - s.Tilt) > 0.8) plane = World.Axis * Math.Cos(a) + (flat.Size > 1e-6 ? flat.Unit : new V3(1, 0, 0)) * Math.Sin(a);
            }
            // (no height asked for: any low one well clear of the air and the hills is it, and no more is burned to round it off)
            double near = Math.Max(1500, 0.004 * low); if (double.IsNaN(s.Low) && double.IsNaN(s.High)) near = Math.Max(near, Math.Min(0.012 * low, 0.6 * (low - here.Clear)));
            if (!Set(v, here, path, low, high, plane, near)) Reached(s, "In orbit around " + here.Told);
        }

        /// <summary>The next burn toward an orbit; false: it is there already.</summary>
        bool Set(Vessel v, World here, Conic path, double low, double high, V3? plane, double near)
        {
            Rounds.Turn q = Rounds.Next(here, path, low, high, plane, Now + 60, near, worth: Trip.Worth);
            if (q == null) return false;
            Say.Log(q.What + ": " + q.Size.ToString("F1") + " m/s in " + Say.Long(q.When - Now));
            if (!Enough(v, q.Size, "to change the orbit")) return true;
            double mu = here.Mu, other = q.Other; V3 n = q.Plane;
            if (double.IsNaN(other)) Start(new Burn(q.What, q.When, (r, t) => { V3 u = path.SpeedAt(t), up = r.Unit; return V3.Cross(n, r).Unit * u.Off(up).Size + up * V3.Dot(u, up); }));
            else Start(new Burn(q.What, q.When, (r, t) => Rounds.Level(mu, r, n, other)));
            return true;
        }

        /// <summary>Comes to a world from outside: the pass made right, then the burn at the low point that keeps it there.</summary>
        void Arrive(Vessel v, World here, Conic path, bool rising, Aim aim, double high)
        {
            double now = Now, mu = here.Mu; V3 n = path.H.Unit;
            if (rising && now > path.PeT + 30)
            {
                // (going away again: caught at once, before it is out of reach)
                double r0 = path.PlaceAt(now + 40).Size, need = (Rounds.Level(mu, path.PlaceAt(now + 40), n, Math.Min(r0, high)) - path.SpeedAt(now + 40)).Size;
                if (!Enough(v, need, "to stop at " + here.Told)) return;
                Start(new Burn("Into orbit", now + 40, (r, t) => Rounds.Level(mu, r, n, Math.Min(r.Size, aim.Low)))); return;
            }
            double left = path.PeT - now, off = Math.Abs(path.PeR - aim.Low), wide = double.IsNaN(aim.Tilt) ? 0 : Math.Abs(path.Tilt(World.Axis) - aim.Tilt);
            if (left > 900 && Mem.Fixes < 4 && (off > Math.Max(1500, 0.004 * aim.Low) || wide > 2 && Mem.Fixes < 1))
            {
                double wait = double.IsNaN(Mem.NotBefore) ? now : Mem.NotBefore;
                if (wait > now + 60 && wait < path.PeT - 700) { Start(new Coast("Coming to " + here.Told, wait)); return; }
                Mem.Fixes++; Mem.NotBefore = now + 0.6 * left; Trim(here, path, aim); return;
            }
            double to = Math.Max(high, path.PeR), fast = path.SpeedAtRadius(path.PeR), size = fast - Astro.SpeedBetween(mu, path.PeR, to), has = Ship.Of(v).Speed;
            // (not the fuel for a round orbit: any that stays)
            while (size > has - 30 && to < 0.6 * here.Reach) { to *= 1.3; size = fast - Astro.SpeedBetween(mu, path.PeR, to); }
            if (!Enough(v, size, "to stop at " + here.Told)) return;
            Start(new Burn("Into orbit", path.PeT, (r, t) => Rounds.Level(mu, r, n, to)));
        }

        /// <summary>It comes down, and should not: kept up.</summary>
        void Lift(Vessel v, Stop s, World here, Conic path, bool rising)
        {
            double now = Now, mu = here.Mu, r0 = path.R0.Size, top = here.Clear; V3 n = path.H.Unit;
            bool inAir = r0 < here.Radius + here.Air;
            if (inAir || path.ApR < top) { Start(new Launch(here, here.Low, path.ApR > 1.02 * here.Radius && path.H.Size > 0.3 * Math.Sqrt(mu * r0) ? n : (V3?)null, double.IsNaN(s.Tilt) ? 0 : s.Tilt)); return; }
            if (path.Alpha <= 0 || path.ApR > here.Reach) { Trim(here, path, new Aim(top + 5000)); return; }
            double when = rising ? path.NextHigh(now) : now + 25;
            if (when < now + 25) when = now + 25;
            double r1 = path.PlaceAt(when).Size, other = Math.Min(r1, Math.Max(here.Radius + here.Low, top + 5000));
            Start(new Burn("Into orbit", when, (r, t) => Rounds.Level(mu, r, n, other)));
        }

        // ---------------------------------------------------------------- down to the ground

        void Land(Vessel v, Stop s, World here, Conic path, bool rising, bool leaves, bool hits)
        {
            double now = Now, park = here.Radius + here.Low; bool air = here.Air > 0;
            if (!here.Ground) { Stop(here.Shown + " has no ground"); return; }
            // (come here on a way that ends in the ground, a hair's breadth off months ago, and far out yet: made to pass over it first, for next to nothing.
            // At Dres it was taken for the way down, and the landing began 32,000 km out.)
            if (hits && !rising && !Mem.Spot && path.PeT - now > 900 && path.R0.Size > 3 * here.Radius && Mem.Fixes < 4 && (!air || !s.Spot && !Direct(v, here, path.Left)))
            {
                if (leaves) Arrive(v, here, path, rising, new Aim(park, s.Spot ? Math.Abs(s.Lat) : double.NaN), park); else { Mem.Fixes++; Trim(here, path, new Aim(park)); }
                return;
            }
            Kind kind = air ? Kind.Of(v) : null; bool wings = kind != null && kind.Lands && kind.LowOn(v.mainBody, here) < 135;
            if (hits && v.srfSpeed < 120 && v.radarAltitude < 3000 && (Hover.Turns(v) || !wings && Hover.Can(v))) { Start(new Hover(here, s.Spot ? s.Lat : v.latitude, s.Spot ? s.Lon : v.longitude, s.Place)); return; }
            if (hits)
            {
                // (just launched and still going up, and a landing elsewhere wanted: first an orbit)
                bool high = path.R0.Size > here.Clear;
                if (wings)
                {
                    bool slow = v.altitude < 0.4 * here.Air && v.mach < 2.5; if (slow && ByAir(v, s, here, kind)) return;
                    if (rising && !high && !leaves && !Mem.Spot && path.H.Size > 0.5 * Math.Sqrt(here.Mu * path.R0.Size)) { Lift(v, s, here, path, true); return; }
                    if (Mem.Spot || Where1(s, here, v, out _, out _, out _)) { double la = Mem.Lat, lo = Mem.Lon; string name = s.Place; if (!Mem.Spot) Where1(s, here, v, out la, out lo, out name); Start(new Return(here, la, lo, name)); return; }
                    here.Under(path.PlaceAt(now + 60), now + 60, out double lt, out double ln); Start(new Return(here, lt, ln, here.Told)); return;
                }
                if (!Mem.Spot && s.Spot && rising && !leaves && !high) { Lift(v, s, here, path, true); return; }
                if (air && s.Spot && high && !rising && Mem.Fixes < 5 && path.PeT - now > 1500 && path.R0.Size > 3 * here.Radius) { Home(v, s, here, path); return; }
                if (air) Start(new Entry(here, v, Last) { Aimed = Mem.Spot, Lat = Mem.Lat, Lon = Mem.Lon, Powered = Mem.Powered });
                else Start(new Touchdown(here) { Aimed = Mem.Spot, Lat = Mem.Lat, Lon = Mem.Lon, Over = Mem.Over, Thin = Mem.Spot && Dives(here, path) > 9 });
                return;
            }
            if (leaves)
            {
                if (air && !rising && Direct(v, here, path.Left)) { double deep = EntryLow(v, here, path.Left); if (path.PeT - now > 300) { Trim(here, path, new Aim(deep)); return; } }
                Arrive(v, here, path, rising, new Aim(park, s.Spot ? Math.Abs(s.Lat) : double.NaN), park); return;
            }
            // (where there is no air the way down passes low over the spot, and does not hit: known by where it is when it should be there)
            if (!air && Mem.Spot && Mem.Over > now + 5 && Mem.Over < now + 1.3 * path.Period)
            {
                V3 there = path.PlaceAt(Mem.Over); here.Under(there, Mem.Over, out double la, out double lo);
                if (here.Apart(la, lo, Mem.Lat, Mem.Lon) < 12000 && there.Size - here.Radius - SkyNow.GroundAt(here, Mem.Lat, Mem.Lon) < 25000) { Start(new Touchdown(here) { Aimed = true, Lat = Mem.Lat, Lon = Mem.Lon, Over = Mem.Over }); return; }
            }
            Ship ship = Ship.Of(v);
            // (from a high or long orbit a low round one first, where the fuel allows: from there the landing can be aimed)
            if (path.PeR > here.Clear && (path.ApR > 1.5 * park || path.E > 0.12))
            {
                double cost = path.SpeedAtRadius(path.PeR) - Astro.Round(here.Mu, path.PeR), rest = air ? 150 + (ship.Chutes > 0 ? 0 : 900) : 1.2 * Astro.Round(here.Mu, here.Radius);
                if (ship.Speed > cost + rest) { if (Set(v, here, path, park, park, null, 0.25 * here.Low)) return; }
                else if (air)
                {
                    // (else straight from its high point into the air)
                    double deep = here.Radius + 0.42 * here.Air, when = path.NextHigh(now + 60); V3 n = path.H.Unit; double mu = here.Mu;
                    Start(new Burn("Coming down", when, (r, t) => Rounds.Level(mu, r, n, deep))); return;
                }
            }
            double lat, lon;
            if (s.Spot) { lat = s.Lat; lon = s.Lon; SkyNow.Flat(here, ref lat, ref lon, 700); }
            else if (!Pick(v, here, path, out lat, out lon)) { lat = 0; lon = 0; }
            double ground = SkyNow.GroundAt(here, lat, lon), worthy = Math.Max(3 * path.Period, Math.Min(Math.Abs(here.Day), 90000));
            if (!s.Spot) worthy = 3 * path.Period;
            string at = s.Spot && s.Place.Length > 0 ? s.Place : here.Shown;
            if (wings)
            {
                if (Where1(s, here, v, out double la, out double lo, out _)) { lat = la; lon = lo; worthy = Math.Max(3 * path.Period, Math.Min(Math.Abs(here.Day), 90000)); }
                AirTable sky = FallNow.AirOver(SkyNow.Body(here)); Wings w = AutopilotMod.Wings.Of(v); var law = new Law(w); Strip near = Fields.Near(here, lat, lon, 16000); double energy = Return.Energy(here, w, sky, near, near != null ? near.High0 : ground), spare = CheatOptions.InfinitePropellant ? 1e6 : 0.8 * ship.Speed; HeatTable heat = WarmthNow.Of(v);
                Think("Working out the landing", stop =>
                {
                    Drop d = Glide.Cool(here, path, sky, law, heat, lat, lon, energy, now + 100, worthy, spare, stop); if (d == null) return null;
                    return () =>
                    {
                        Say.Log("the glide to " + lat.ToString("F3") + ", " + lon.ToString("F3") + ": " + d.Burn.Size.ToString("F1") + " m/s in " + Say.Long(d.Burn.When - Now) + ", comes out " + Say.Far(d.Miss) + " off, " + d.Gs.ToString("F1") + " g; hottest: " + d.Hottest + (d.Skin ? ", its skin" : ", inside") + " at " + (100 * d.Heat).ToString("F0") + "% (" + d.Share.ToString("F2") + " of its lift up)");
                        if (!Enough(v, d.Burn.Size, "to come down")) return; Mem.Spot = true; Mem.Lat = lat; Mem.Lon = lon; Mem.Over = d.Lands; Mem.Powered = false;
                        Start(new Burn("Coming down", d.Burn.When, (r, t) => d.Burn.After.SpeedAt(t)) { Fine = 0.05 });
                    };
                });
                return;
            }
            if (air)
            {
                AirTable sky = FallNow.AirOver(SkyNow.Body(here)); DragTable drag = FallNow.DragOf(v, Entry.Sheds(v, here, Last)); bool engine = Entry.Engine(v);
                double accel = Ship.PushAt(v, FlightGlobals.getStaticPressure(ground, v.mainBody) * PhysicsGlobals.KpaToAtmospheres, true) / Math.Max(1e-6, v.totalMass), has = ship.SpeedLow > 0 ? ship.SpeedLow : ship.Speed;
                Fallen("Working out the landing", here, sky, drag, ground, stop =>
                {
                    double low = here.Radius + 0.30 * here.Air;
                    Drop d = Fall.Into(here, path, sky, drag, lat, lon, low, ground, now + 100, worthy, stop);
                    if (d != null && d.Speed > 260 && engine && has > d.Speed * 1.25 + 150)
                    {
                        double g = here.Gravity, sag = Math.Min(4000, 0.5 * g * Math.Pow(d.Speed * 1.4 / Math.Max(1, 0.8 * accel), 2));
                        Drop e = Fall.Into(here, path, sky, drag.Bare(), lat, lon, low, ground + (ship.Chutes > 0 ? 2500 : 900) + sag, now + 100, worthy, stop);
                        if (e != null) { d = e; d.Powered = true; }
                    }
                    return d;
                }, d => d.Burn, d =>
                    {
                        if (d == null) { Wrong("Couldn't find a way there"); return; }
                        Say.Log("the landing at " + lat.ToString("F3") + ", " + lon.ToString("F3") + ": " + d.Burn.Size.ToString("F1") + " m/s in " + Say.Long(d.Burn.When - Now) + ", down " + Say.Far(d.Miss) + " off, " + d.Gs.ToString("F1") + " g, comes in at " + Say.Fast(d.Speed) + (d.Powered ? ", braked by the engine" : ""));
                        if (!Enough(v, d.Burn.Size, "to come down")) return;
                        Mem.Spot = d.Miss < 30000; Mem.Lat = lat; Mem.Lon = lon; Mem.Over = d.Lands; Mem.Powered = d.Powered;
                        Start(new Burn("Coming down", d.Burn.When, (r, t) => d.Burn.After.SpeedAt(t)) { Fine = 0.02 });
                    });
                return;
            }
            void Pass(double low, int tries)
            {
                double from = Now + 100;
                Think("Working out the landing", stop =>
                {
                    Drop d = Fall.Over(here, path, lat, lon, low, from, worthy, stop);
                    if (d == null) return null;
                    return () =>
                    {
                        // (the whole way down must clear the hills under it; where it does not, the pass over the spot is made higher)
                        double need = tries < 5 ? Clear(here, d.Burn.After, d.Burn.When, d.Lands) : 0;
                        if (need > 0) Pass(d.Low + 1.3 * need + 200, tries + 1); else Come(v, d, lat, lon, d.Burn.Size + 1.12 * d.Burn.After.SpeedAt(d.Lands).Size);
                    };
                });
            }
            Pass(here.Radius + ground + 2500, 0);
        }

        /// <summary>Coming in from far out, straight down to a spot: the way bent a little, twice, so that the fall ends there.</summary>
        void Home(Vessel v, Stop s, World here, Conic path)
        {
            double now = Now, left = path.PeT - now, lat = s.Lat, lon = s.Lon;
            if (!double.IsNaN(Mem.NotBefore) && Mem.NotBefore > now + 200) { Start(new Coast("On the way to " + here.Told, Mem.NotBefore - 60)); return; }
            SkyNow.Flat(here, ref lat, ref lon, 700); double ground = SkyNow.GroundAt(here, lat, lon), low = Math.Min(path.PeR, here.Radius + 0.6 * here.Air), has = Ship.Of(v).Speed;
            AirTable sky = FallNow.AirOver(SkyNow.Body(here)); bool sheds = Entry.Sheds(v, here, Last); DragTable drag = FallNow.DragOf(v, sheds);
            // (what is left in tanks that are let go before the air costs nothing)
            double spare = sheds ? 0.6 * has : 0;
            Fallen("Aiming for the landing spot", here, sky, drag, ground, stop => Fall.Steer(here, path, sky, drag, lat, lon, low, ground, now + 100, spare), p => p, p =>
                {
                    Mem.Fixes++; bool can = p != null && p.Size < Math.Min(150, 0.7 * has);
                    Say.Log(p == null ? "found no way to the spot" : "to the spot: " + p.Size.ToString("F2") + " m/s in " + Say.Long(p.When - Now) + (can ? "" : ", too much"));
                    if (!can) { Mem.Fixes = 9; return; }
                    Mem.Spot = true; Mem.Lat = lat; Mem.Lon = lon; Mem.Over = double.NaN; Mem.Powered = false; Mem.NotBefore = now + 0.6 * left;
                    if (p.Size < 0.06) return;
                    Start(new Burn("Aiming for the landing spot", p.When, (r, t) => p.After.SpeedAt(t)) { Fine = 0.02 });
                });
        }

        /// <summary>How steep a path comes down onto the ground, degrees.</summary>
        static double Dives(World here, Conic path) { double r = here.Radius, fast = path.SpeedAtRadius(Math.Max(r, path.PeR)), level = path.H.Size / Math.Max(r, path.PeR); return fast <= level ? 0 : Math.Acos(Math.Min(1, level / fast)) * 180 / Math.PI; }

        void Come(Vessel v, Drop d, double lat, double lon, double cost)
        {
            Say.Log("the landing at " + lat.ToString("F3") + ", " + lon.ToString("F3") + ": " + d.Burn.Size.ToString("F1") + " m/s in " + Say.Long(d.Burn.When - Now) + ", passes " + Say.Far(d.Miss) + " off, about " + cost.ToString("F0") + " m/s in all");
            if (!Enough(v, cost, "to land")) return;
            Mem.Spot = d.Miss < 8000; Mem.Lat = lat; Mem.Lon = lon; Mem.Over = d.Lands; Mem.Powered = false;
            Start(new Burn("Coming down", d.Burn.When, (r, t) => d.Burn.After.SpeedAt(t)) { Fine = 0.05 });
        }

        /// <summary>By how much the way down, from the burn that begins it, misses clearing the hills by a kilometre (by less, close to its end).</summary>
        static double Clear(World here, Conic path, double begins, double lands)
        {
            double worst = 0, step = Math.Max(0.5, 700 / Math.Max(1, path.SpeedAt(lands).Size));
            for (double t = Math.Max(begins, lands - path.Period); t < lands - 25; t += step)
            {
                V3 r = path.PlaceAt(t); if (r.Size > here.Radius + here.Hills + 1100) continue;
                here.Under(r, t, out double la, out double lo);
                double over = r.Size - here.Radius - SkyNow.GroundAt(here, la, lo), want = Math.Min(1000, 250 + (lands - t) * 6);
                worst = Math.Max(worst, want - over);
            }
            return worst;
        }

        /// <summary>A place to land where none is wanted: flat, dry and in the sun, under the track of the next rounds.</summary>
        static bool Pick(Vessel v, World here, Conic path, out double lat, out double lon)
        {
            double now = Now, best = double.MaxValue; lat = lon = 0; CelestialBody b = SkyNow.Body(here), sun = Planetarium.fetch.Sun;
            V3 toSun = b == sun ? new V3(0, 0, 1) : SkyNow.Still(sun.position - b.position).Unit;
            for (int i = 0; i < 90; i++)
            {
                double t = now + 100 + path.Period * (0.55 + 1.3 * i / 90); V3 r = path.PlaceAt(t); here.Under(r, t, out double la, out double lo);
                double sunny = V3.Dot(r.Unit, toSun), h = SkyNow.GroundAt(here, la, lo);
                if (here.Sea && h <= 1) continue;
                double slope = SkyNow.SlopeAt(here, la, lo, 80), score = slope * 3 + (sunny < 0.25 ? 40 * (0.25 - sunny) + 8 : 0) + h / 1500 + i * 0.05;
                if (score < best) { best = score; lat = la; lon = lo; }
            }
            if (best > 1e8) return false;
            SkyNow.Flat(here, ref lat, ref lon, 1500);
            return true;
        }

        // ---------------------------------------------------------------- another craft

        void Join(Vessel v, Stop s, World here, Conic path, Vessel other, bool leaves)
        {
            double now = Now; Conic them = SkyNow.PathOf(other); double since = now;
            // (round the star: on the path it will be on when they are to meet, bent by any world it passes before)
            if (here.Star) { World it = Drift.Rounds(s.CraftName, SkyNow.Of(other.mainBody), them, now).Find(w => !(Mem.There > now) || w.Until > Mem.There); if (it != null) { them = it.Path; since = Math.Max(now, it.Since); } }
            if (leaves) { Arrive(v, here, path, V3.Dot(path.R0, path.V0) > 0, new Aim(Math.Max(here.Radius + here.Low, Math.Min(them.PeR, 0.5 * here.Reach)), them.Tilt(World.Axis)), Math.Max(here.Radius + here.Low, them.PeR)); return; }
            if (them.Alpha <= 0 || them.ApR > here.Reach) { Stop(s.CraftName + " isn't in a closed orbit"); return; }
            path.At(now, out V3 a, out V3 va); them.At(now, out V3 b, out V3 vb);
            double far = (b - a).Size, fast = (vb - va).Size; bool dock = s.Want == Want.Dock; double beside = dock ? 110 : 80;
            if (far < 2200 && other.loaded && !other.packed)
            {
                if (far < Meet.Near(other, beside) * 1.7 && fast < 0.6)
                {
                    if (!dock) { Reached(s, "At " + s.CraftName); return; }
                    if (!Docking.Pick(v, other, out ModuleDockingNode mine, out ModuleDockingNode theirs)) { Stop("There's no free docking port that fits"); return; }
                    if (!v.FindPartModulesImplementing<ModuleRCS>().Exists(x => x.isEnabled)) { Stop("It needs RCS thrusters to dock"); return; }
                    Start(new Docking(mine, theirs)); return;
                }
                Start(new Meet(other, beside)); return;
            }
            if (far < 15000 && fast < 40 || far < 60000 && fast < 4) { Start(new Meet(other, beside)); return; }

            // (does it come near by itself: then the speeds are matched as it does)
            double till = !double.IsNaN(Mem.There) && Mem.There > now ? Mem.There + 900 + 0.02 * (Mem.There - now) : now + 1.05 * Math.Max(path.Period, them.Period);
            double least = Rounds.Nearest(path, them, since + 20, Math.Max(till, since + 1000), out double when), meets = (path.SpeedAt(when) - them.SpeedAt(when)).Size;
            if (least < 12000)
            {
                double wait = when - now;
                // (days off still: the last putting right is done from near)
                if (wait > 30000) { Mem.Fixes = 0; Mem.NotBefore = double.NaN; Start(new Coast("On the way to " + s.CraftName, when - 21000)); return; }
                if (least > 1500 && wait > 700 && Mem.Fixes < 4)
                {
                    // (a little off: set right half way there)
                    double at = now + (Mem.Fixes == 0 ? Math.Min(0.4 * wait, 1500) : 0.35 * wait); if (at < now + 60) at = now + 60;
                    V3 to = them.PlaceAt(when), r1 = path.PlaceAt(at);
                    if (Astro.Lambert(here.Mu, r1, to, when - at, Astro.LongWay(r1, to, path.H), out V3 go, out _) && (go - path.SpeedAt(at)).Size < 40)
                    {
                        Mem.Fixes++; var push = new Push { At = here, When = at, Before = path, After = new Conic(here.Mu, r1, go, at), Toward = to, ThereAt = when };
                        Say.Log("toward " + s.CraftName + ": " + push.Size.ToString("F2") + " m/s, " + Say.Far(least) + " off as it goes");
                        if (push.Size > 0.08) { var fix = Burn.Of("Correcting the course", push); fix.Fine = 0.04; Start(fix); return; }
                    }
                }
                Say.Log("meets " + s.CraftName + " in " + Say.Long(wait) + ", " + Say.Far(least) + " off, " + meets.ToString("F1") + " m/s");
                if (!Enough(v, meets, "to stop beside " + s.CraftName)) return;
                Mem.Fixes = 0;
                Start(new Burn("Matching speed", when, (r, t) => them.SpeedAt(t)) { Fine = 0.15 }); return;
            }
            // (on the way there, and it will miss: bent to where the other will be then; round a star again and again, each time from nearer)
            if (Mem.There > now + 900 && Mem.Fixes < 12)
            {
                if (here.Star && Mem.Fixes == 0)
                {
                    double turn = double.IsNaN(Mem.NotBefore) ? now : Mem.NotBefore, then = Mem.There;
                    if (Rounds.Turning(here, path, them, now, ref turn, ref then)) { Mem.NotBefore = turn; Mem.There = then; }
                }
                double left = Mem.There - now, at = Math.Max(now + 100, double.IsNaN(Mem.NotBefore) ? now + 0.1 * left : Mem.NotBefore);
                if (at < Mem.There - 500 && at > now + 400) { Start(new Coast("On the way to " + s.CraftName, at - 150)); return; }
                Push bend = at < Mem.There - 500 ? Rounds.Toward(here, path, them, at, Mem.There, out double end) : null;
                // (the first one round a star may turn the whole way into the other's plane, as planned; else it is a small matter, or the way is lost)
                if (bend != null && (bend.Size < 60 || here.Star && Mem.Fixes == 0))
                {
                    if (!Enough(v, bend.Size, "to reach " + s.CraftName)) return;
                    Mem.Fixes++; Mem.NotBefore = at + 0.6 * (Mem.There - at);
                    Say.Log("toward " + s.CraftName + ": " + bend.Size.ToString("F2") + " m/s, " + Say.Far(least) + " off as it goes");
                    if (bend.Size > 0.05) { var fix = Burn.Of("Correcting the course", bend); fix.Fine = 0.04; Start(fix); }
                    return;
                }
            }
            V3 n = them.H.Unit; double angle = V3.Angle(path.H, n) * 180 / Math.PI;
            if (angle > 1.0 && !here.Star)
            {
                double at = Rounds.Crossing(path, n, now + 60, out double size);
                Say.Log("into the plane of " + s.CraftName + ": " + angle.ToString("F2") + " degrees, " + size.ToString("F1") + " m/s");
                if (!Enough(v, size, "to reach " + s.CraftName)) return;
                Start(new Burn("Turning the orbit", at, (r, t) => { V3 u = path.SpeedAt(t), up = r.Unit; return V3.Cross(n, r).Unit * u.Off(up).Size + up * V3.Dot(u, up); })); return;
            }
            double worth = here.Star ? Trip.Worth : Math.Max(Trip.Worth, 0.002);
            Think("Finding the way to " + s.CraftName, stop =>
            {
                Push p = Rounds.ToMeet(here, path, them, now + 100, worth, out double there, out double end, since);
                if (p == null) return null;
                return () =>
                {
                    Say.Log("the way to " + s.CraftName + ": " + p.Size.ToString("F1") + " m/s in " + Say.Long(p.When - Now) + ", there in " + Say.Long(there - Now) + ", stops for " + end.ToString("F1") + " m/s");
                    if (!Enough(v, p.Size + end, "to reach " + s.CraftName)) return;
                    Mem.There = there; Mem.Going = ""; Mem.Fixes = 0; Mem.NotBefore = double.NaN;
                    // (more than a round before they meet: Lambert's way knows only the first; the path itself is steered by)
                    Start(there - p.When < 0.95 * p.After.Period ? Burn.Of("To " + s.CraftName, p) : new Burn("To " + s.CraftName, p.When, (r, t) => p.After.SpeedAt(t)) { Fine = 0.04 });
                };
            });
        }
    }
}
