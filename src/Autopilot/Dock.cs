using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>From some kilometres off up to another craft, and still beside it: toward it no faster than it can stop, the engine turned to whatever of the speed is wrong.</summary>
    public sealed class Meet : Program
    {
        public override string Name => "Closing in";
        readonly Vessel other; readonly double beside;
        double fixedAt = double.NaN; bool burning, rcsWas, begun;
        /// <param name="beside">How far from its middle to stop, m; half its size is added once it can be seen.</param>
        public Meet(Vessel other, double beside = 90) { this.other = other; this.beside = beside; }
        public static double Near(Vessel other, double beside) => beside + (other.loaded ? 0.5 * other.vesselSize.magnitude : 0);

        /// <summary>Where the other craft is from this one, and how fast this one goes against it, in the game's world axes.</summary>
        public static void Between(Vessel v, Vessel o, out Vector3d to, out Vector3d fast)
        {
            if (o.loaded && !o.packed && !v.packed) { to = o.CoMD - v.CoMD; fast = v.obt_velocity - o.obt_velocity; return; }
            double t = Planetarium.GetUniversalTime();
            SkyNow.PathOf(v).At(t, out V3 a, out V3 b); SkyNow.PathOf(o).At(t, out V3 c, out V3 d);
            to = SkyNow.Real(c - a); fast = SkyNow.Real(b - d);
        }

        public override void Fly(Pilot p, Vessel v)
        {
            if (other == null || other.state == Vessel.State.DEAD || other.mainBody != v.mainBody) { Fail("The other craft is gone"); return; }
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            double now = Planetarium.GetUniversalTime();
            if (!begun) { begun = true; rcsWas = v.ActionGroups[KSPActionGroup.RCS]; Stager.Relight(v); }
            Between(v, other, out Vector3d to, out Vector3d fast);
            double far = to.magnitude, speed = fast.magnitude, near = Near(other, beside);
            Ship.Engines(v, out double most, out _, out _, out int lit, out _);
            double acc = most / Math.Max(1e-6, v.totalMass), turn = p.TurnTime();
            Says = Say.Far(far) + " away, " + Say.Fast(speed);
            if (far > 200000) { Fail("Too far away"); return; }
            Vector3d ahead = to / Math.Max(1, far);
            // (no faster than it can turn round for and stop from, with a good deal to spare; still, once near)
            double brake = 0.25 * Math.Min(acc, 6), room = Math.Max(0, far - near), cap = room <= 0 ? 0 : Math.Min(Math.Min(60, 0.6 + room / 45), Math.Max(0, Math.Sqrt(brake * brake * turn * turn + 2 * brake * room) - brake * turn) + 0.4);
            Vector3d want = ahead * cap, wrong = want - fast; double off = wrong.magnitude;
            if (room <= 0 && speed < 0.25 || far < near * 1.6 && speed < 0.15) { p.Throttle(0); Finish(Say.Far(far) + " away"); return; }
            double bear = burning ? Math.Max(0.08, 0.02 * cap) : Math.Max(0.25, 0.12 * cap);
            // (slower than it might be is no fault while it closes; faster is)
            if (!burning && Vector3d.Dot(fast, ahead) > 0.45 * cap && Vector3d.Dot(fast, ahead) < cap * 1.05 && (fast - ahead * Vector3d.Dot(fast, ahead)).magnitude < bear) off = 0;
            if (off > bear)
            {
                burning = true;
                if (acc <= 0) { if (double.IsNaN(fixedAt)) { fixedAt = now; Stager.Relight(v); } p.Throttle(0); if (now - fixedAt > 8) Fail("No engine with fuel left"); return; }
                p.Point(wrong);
                p.Throttle(p.Off < 6 ? Where.Clamp(off / Math.Max(0.05, acc * 1.2), 0.004, 1) : 0);
                Warp.Quick(0);
            }
            else
            {
                burning = false; p.Throttle(0);
                // (the nose already the way it will have to brake)
                p.Point(speed > 0.3 ? -fast : ahead);
                double left = cap > 0.5 ? room / Math.Max(0.3, Vector3d.Dot(fast, ahead)) : 0;
                Warp.Quick(left > 90 && p.Off < 5 && far > 1500 ? 3 : left > 40 && p.Off < 5 && far > 400 ? 1 : 0);
            }
        }
        public override void Ended(Pilot p, Vessel v) { Warp.Quick(0); if (v != null && !rcsWas) v.ActionGroups.SetGroup(KSPActionGroup.RCS, false); }
    }

    /// <summary>
    /// Port to port: this craft's port turned to look back down the other's axis, round to a place straight out in front of it, and
    /// down that line at a crawl on the small thrusters until the two take hold.
    /// </summary>
    public sealed class Docking : Program
    {
        public override string Name => "Docking";
        readonly ModuleDockingNode mine, theirs;
        double most = 2, stand = 15;
        enum Doing { Face, Clear, Line, In, Held }
        Doing doing = Doing.Face;
        bool begun, rcsWas;
        double started, faced = double.NaN, held = double.NaN, push = 0.2, hull = 6, gas, sign = 1, checkAt = double.NaN;
        Vector3d checkFast, checkPush; int tries; Part from;

        public Docking(ModuleDockingNode mine, ModuleDockingNode theirs) { this.mine = mine; this.theirs = theirs; }

        public static bool Free(ModuleDockingNode n) => n != null && n.state != null && n.state.StartsWith("Ready") && !n.part.ShieldedFromAirstream;
        public static bool Joined(ModuleDockingNode n) => n != null && n.state != null && (n.state.Contains("Docked") || n.state.Contains("PreAttached"));
        static bool Fit(ModuleDockingNode a, ModuleDockingNode b) { foreach (string s in a.nodeTypes) if (b.nodeTypes.Contains(s)) return true; return a.nodeTypes.Count == 0 && a.nodeType == b.nodeType; }

        /// <summary>The pair of free ports that fit, this craft's best along its nose, the other's best in view; false when there is none.</summary>
        public static bool Pick(Vessel v, Vessel o, out ModuleDockingNode a, out ModuleDockingNode b)
        {
            a = b = null; double best = double.NegativeInfinity;
            foreach (ModuleDockingNode x in v.FindPartModulesImplementing<ModuleDockingNode>())
            {
                if (!Free(x)) continue;
                foreach (ModuleDockingNode y in o.FindPartModulesImplementing<ModuleDockingNode>())
                {
                    if (!Free(y) || !Fit(x, y)) continue;
                    Vector3 to = (x.nodeTransform.position - y.nodeTransform.position).normalized;
                    double s = 2 * Math.Abs(Vector3.Dot(x.nodeTransform.forward, v.ReferenceTransform.up)) + Vector3.Dot(y.nodeTransform.forward, to);
                    if (s > best) { best = s; a = x; b = y; }
                }
            }
            return a != null;
        }

        public override bool GoesOn(Vessel now) => mine != null && mine.vessel == now;

        static double Gas(Vessel v) => Ship.Amount(v, "MonoPropellant");

        void Begin(Vessel v)
        {
            begun = true; started = Planetarium.GetUniversalTime(); gas = Gas(v);
            rcsWas = v.ActionGroups[KSPActionGroup.RCS]; v.ActionGroups.SetGroup(KSPActionGroup.RCS, true);
            from = v.GetReferenceTransformPart(); mine.MakeReferenceTransform();
            try { FlightGlobals.fetch.SetVesselTarget(theirs, true); } catch (Exception) { }
            double force = 0;
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleRCS r && r.rcsEnabled && r.isEnabled) force += r.thrusterPower * Math.Max(1, r.thrusterTransforms.Count) / 4.0;
            push = Where.Clamp(force / Math.Max(0.01, v.totalMass), 0.02, 3);
            double a = 0, b = 0;
            foreach (Part p in theirs.vessel.parts) a = Math.Max(a, (p.transform.position - theirs.nodeTransform.position).magnitude);
            foreach (Part p in v.parts) b = Math.Max(b, (p.transform.position - mine.nodeTransform.position).magnitude);
            hull = Where.Clamp(0.6 * a + 0.6 * b + 4, 5, 80); stand = Math.Max(stand, Math.Min(40, b * 0.5 + 8));
        }

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime();
            if (mine == null || mine.part == null || theirs == null || theirs.part == null) { Fail("A docking port was lost"); return; }
            if (Joined(mine) && mine.otherNode != null || theirs.vessel == v) { Finish("docked"); return; }
            if (theirs.vessel == null) { Fail("The other craft is gone"); return; }
            if (!begun) Begin(v);
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            Vessel other = theirs.vessel;
            Transform m = mine.nodeTransform, t = theirs.nodeTransform;
            Vector3d axis = t.forward, off = (Vector3d)m.position - (Vector3d)t.position, fast = v.obt_velocity - other.obt_velocity;
            double ahead = Vector3d.Dot(off, axis); Vector3d side = off - axis * ahead; double lateral = side.magnitude, range = off.magnitude;
            // (a turning craft carries its port round with it: near, the speed is taken against a point fixed to it)
            double turning = ((Vector3d)other.angularVelocity).magnitude * 180 / Math.PI;
            if (theirs.part.Rigidbody != null && mine.part.Rigidbody != null)
            {
                Vector3d close = (Vector3d)mine.part.Rigidbody.GetPointVelocity(m.position) - (Vector3d)theirs.part.Rigidbody.GetPointVelocity(m.position);
                double share = Where.Clamp((90 - range) / 45, 0, 1); fast = fast * (1 - share) + close * share;
            }
            double wrong = Vector3d.Angle(m.forward, -axis); bool holds = mine.state != null && mine.state.Contains("Acquire");
            if (holds)
            {
                if (double.IsNaN(held)) held = now;
                doing = Doing.Held; Says = "The ports take hold"; p.Shove = Vector3d.zero; p.PointNowhere(); v.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                if (now - held > 25) { held = double.NaN; Back(); }
                return;
            }
            if (turning > 12) { Fail("The other craft is spinning too much"); return; }
            if (doing == Doing.Held) { doing = Doing.In; held = double.NaN; }
            if (range > 2500) { Fail("Too far away"); return; }
            if (now - started > 1800) { Fail("Couldn't line up"); return; }
            if (gas > 0 && Gas(v) <= 0.001) { Fail("Out of monopropellant"); return; }
            p.Point(-axis);
            if (turning > 0.3) { p.RollFrom = (Vector3d)m.up; p.RollTo = (Vector3d)t.up; } else p.RollFrom = p.RollTo = null;
            bool faces = wrong < 6;
            if (faces) { if (double.IsNaN(faced)) faced = now; } else faced = double.NaN;

            Vector3d want = Vector3d.zero, aside = lateral > 0.05 ? side / lateral : Vector3d.Exclude(axis, (Vector3d)t.up).normalized;
            double cap = range > 60 ? Where.Clamp(Math.Sqrt(0.8 * push * (range - 40)), most, 8) : Where.Clamp(range / 40, 0.25, most);
            if (doing == Doing.Face) { if (!double.IsNaN(faced) && now - faced > 1.5) doing = ahead > 3 && lateral < Math.Max(1.5, 0.25 * ahead) ? Doing.In : Doing.Clear; }
            if (doing == Doing.Clear)
            {
                if (ahead >= stand * 0.8) doing = Doing.Line;
                else want = Toward((lateral < hull ? axis * ahead + aside * (hull + 3) : axis * stand + aside * lateral) - off, cap);
            }
            if (doing == Doing.Line)
            {
                Vector3d gap = axis * stand - off; want = Toward(gap, cap);
                if (ahead < 2 && lateral > 2) doing = Doing.Clear;
                else if ((gap.magnitude < 1.5 || lateral < 1.2 && ahead > 2 && ahead < stand + 4) && fast.magnitude < 0.3 && faces) doing = Doing.In;
            }
            if (doing == Doing.In)
            {
                // (never quite stopping: the ports need a gentle push to latch; off the line, that first)
                double close = Where.Clamp(ahead / 15, 0.07, Math.Min(1, most));
                if (!faces || lateral > 0.25 + 0.06 * Math.Max(0, ahead)) close = Math.Min(close, 0.03);
                Vector3d back = -side * 0.3; if (back.magnitude > 0.4) back = back.normalized * 0.4;
                want = -axis * close + back;
                if (ahead < -0.3 || ahead < 4 && lateral > 1 + 0.3 * Math.Max(0, ahead)) { Back(); return; }
            }
            Says = Say.Far(range) + " away" + (doing == Doing.Face ? ", turning to face it" : "");
            Vector3d miss = want - fast, go = miss / (push * 1.5);
            if (miss.magnitude < 0.015) go = Vector3d.zero; else if (go.magnitude < 0.2) go = go.normalized * 0.2;
            if (go.magnitude > 1) go = go.normalized;
            p.Shove = go * sign;
            // (thrusters mounted the other way about push the wrong way: noticed, and turned round)
            if (go.magnitude > 0.5)
            {
                if (double.IsNaN(checkAt)) { checkAt = now; checkFast = fast; checkPush = go.normalized; }
                else if (now - checkAt > 2) { if (Vector3d.Dot(fast - checkFast, checkPush) < -0.3 * push) { sign = -sign; Say.Log("the thrusters push the other way about"); } checkAt = double.NaN; }
            }
            else checkAt = double.NaN;
        }

        static Vector3d Toward(Vector3d gap, double cap) { double d = gap.magnitude; return d < 0.05 ? Vector3d.zero : gap / d * Math.Min(cap, d * 0.12 + 0.03); }
        void Back() { if (++tries > 4) Fail("Couldn't line up"); else doing = Doing.Line; }
        public override void Ended(Pilot p, Vessel v)
        {
            p.Shove = null; if (v != null && !rcsWas) v.ActionGroups.SetGroup(KSPActionGroup.RCS, false);
            // (controlled from where it was before, not on from the port)
            if (from != null && from.vessel != null && from.vessel.GetReferenceTransformPart() != from) from.vessel.SetReferenceTransform(from);
        }

        /// <summary>The port it docked with, by the number the game keeps for the part.</summary>
        public uint Port => mine != null && mine.part != null ? mine.part.flightID : 0;
    }

    /// <summary>Off a craft it is docked with, and clear of it: the trip goes on with this craft alone.</summary>
    public sealed class Undock : Program
    {
        public override string Name => "Undocking";
        readonly ModuleDockingNode mine; readonly Part ours; ModuleDockingNode theirs; Vessel other; double since = double.NaN; bool rcsWas, looked;
        /// <param name="ours">The part whose craft goes on.</param>
        public Undock(ModuleDockingNode mine, Part ours) { this.mine = mine; this.ours = ours; }

        /// <summary>The port of a craft with this number, if it holds another one now.</summary>
        public static ModuleDockingNode Held(Vessel v, uint port)
        {
            foreach (ModuleDockingNode n in v.FindPartModulesImplementing<ModuleDockingNode>()) if (n.part.flightID == port && n.otherNode != null && n.state != null && n.state.Contains("Docked")) return n;
            return null;
        }

        public override bool GoesOn(Vessel now) => ours != null && ours.vessel == now;

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime(); p.Throttle(0);
            if (mine == null || mine.part == null || ours == null) { Fail("A docking port was lost"); return; }
            if (double.IsNaN(since))
            {
                since = now; theirs = mine.otherNode; rcsWas = v.ActionGroups[KSPActionGroup.RCS]; if (theirs == null) { Finish(); return; }
                // (the game stays with the piece it is controlled from)
                v.SetReferenceTransform(ours); mine.Undock(); other = theirs.vessel != ours.vessel ? theirs.vessel : mine.vessel;
                if (other == ours.vessel) { Fail("Couldn't undock"); return; }
                if (FlightGlobals.ActiveVessel != ours.vessel) FlightGlobals.ForceSetActiveVessel(ours.vessel);
                return;
            }
            if (v != ours.vessel) { if (now - since > 3) Fail("Couldn't undock"); return; }
            if (!looked) { looked = true; Ship.Nose(v); }
            if (other == null || other.state == Vessel.State.DEAD) { Finish(); return; }
            // (straight back from the other port, no faster than it need be)
            Vector3d away = ((Vector3d)mine.nodeTransform.position - (Vector3d)theirs.nodeTransform.position), fast = v.obt_velocity - other.obt_velocity; double far = away.magnitude;
            Vector3d out1 = far > 0.5 ? away / far : -(Vector3d)mine.nodeTransform.forward; double goes = Vector3d.Dot(fast, out1);
            Says = Say.Far(far) + " away"; p.Point(v.ReferenceTransform.up);
            if (now - since > 1 && goes < 0.5 && far < 25) { v.ActionGroups.SetGroup(KSPActionGroup.RCS, true); p.Shove = out1; } else p.Shove = null;
            if (far > 25 || now - since > 60) Finish(Say.Far(far) + " off");
        }
        public override void Ended(Pilot p, Vessel v) { p.Shove = null; if (v != null && !rcsWas) v.ActionGroups.SetGroup(KSPActionGroup.RCS, false); }
    }
}
