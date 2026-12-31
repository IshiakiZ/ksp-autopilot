using System;
using System.Collections.Generic;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>A part of a trip flown from beginning to end (a launch, a burn, a landing): stepped with the game's physics.</summary>
    public abstract class Program
    {
        /// <summary>What it is, in a word or two, and what it is doing now, in a few.</summary>
        public abstract string Name { get; }
        public string Says = "";
        public bool Done, Failed;
        public string Why = "";
        public double Began = double.NaN;

        public abstract void Fly(Pilot p, Vessel v);
        /// <summary>Its end, however it came: the throttle and warp are seen to by the pilot.</summary>
        public virtual void Ended(Pilot p, Vessel v) { }
        /// <summary>Whether it goes on with another craft that has become the one flown (docking makes one of two).</summary>
        public virtual bool GoesOn(Vessel now) => false;

        protected void Finish(string why = "") { Done = true; Why = why; }
        protected void Fail(string why) { Done = true; Failed = true; Why = why; }
        /// <summary>Nothing that trying again would change.</summary>
        public bool Hopeless { get; private set; } protected void GiveUp(string why) { Hopeless = true; Fail(why); }
        public void Stop(string why) { if (!Done) { Done = true; Failed = true; Why = why; } }
    }

    /// <summary>
    /// The hands on the stick: holds the nose where it is told, the throttle where it is told, drops spent stages, and steps the
    /// program that flies. It writes its commands where the game's own SAS writes its own, once a physics frame, for the craft flown.
    /// </summary>
    public sealed class Pilot
    {
        public static readonly Pilot I = new Pilot();

        public Vessel Craft { get; private set; }
        public readonly Stager Stager = new Stager();
        public Program Program { get; private set; }

        // ---- what is held (and whether the game's own SAS was put off for it: it is back on when the craft is the player's again)
        bool pointing, tookSas;
        Vector3d direction;
        /// <summary>Degrees between the nose and where it should point.</summary>
        public double Off { get; private set; } = 180;
        /// <summary>The fastest it is turned, radians a second.</summary>
        public double MostTurn = 0.30;
        /// <summary>How full the batteries are, 0 to 1 (1 where there are none).</summary>
        public double Charge { get; private set; } = 1;
        /// <summary>The fastest it is turned now: slower where nothing burns that would charge a battery getting low. (A turn takes as much out of it as it is fast.)</summary>
        double Turning => Throttled <= 0 && Charge < 0.6 && !Hangs ? Math.Min(MostTurn, 0.05) : MostTurn;
        /// <summary>It hangs in the air by the way it leans: turned as fast as ever, however low the battery.</summary>
        public bool Hangs;
        /// <summary>How hard its rotors turn it by the stick, on top of all else, kN m about its own axes; the stick as it stood last.</summary>
        /// <summary>What the rotors add to how hard it turns, kN m; what holds against its turning, kN m for each radian a second; what twists it all the time, kN m; and the axis its heading goes about (0 to 2; none: -1).</summary>
        public Vector3 More, Holds, Twist; public int About = -1; public Vector3 Stick => last; public Vector3 Drifts => drift; public Vector3 Torque => torque;
        /// <summary>A bank to hold against the horizon, degrees (right wing down is over 0); or a direction of the craft's to lay along another, seen along the nose.</summary>
        public double? Bank;
        public Vector3d? RollFrom, RollTo;
        double? throttle; public double Gives => throttle ?? 0;
        /// <summary>A push by the small thrusters: its direction in the world, at most one long.</summary>
        public Vector3d? Shove;
        /// <summary>The hand of a craft on its wings, while it flies on them; and its nose wheel (to the left over 0).</summary>
        Helm helm; public double Wheel;
        /// <summary>A craft on driven wheels: the stick forward (over 0) or back, and to the left (over 0); not a number: hands off them.</summary>
        public void Wheels(double drive, double steer) { bool now = !double.IsNaN(drive); if (now && !rolling) { Sas(false); tookSas = true; } rolling = now; driven = (float)drive; steered = (float)steer; }
        bool rolling; float driven, steered;
        public void Wing(Helm h) { if (h != null && helm != h) { if (!pointing) { Sas(false); tookSas = true; } pointing = false; h.Fresh(); } helm = h; }

        Vector3 torque = Vector3.one, last, drift, spun;
        int torqueAge = 1000;
        FlightInputCallback hook;
        float noCraft = -1f;
        bool rcsForTurning;

        public bool Busy => Program != null || pointing || helm != null || throttle.HasValue || Shove.HasValue || rolling;
        /// <summary>Says when the craft flown is another one now: the pilot has let go of the old one.</summary>
        public Action<Vessel> Changed;

        // ---------------------------------------------------------------- each physics frame

        public void Step()
        {
            if (HighLogic.LoadedScene != GameScenes.FLIGHT || !FlightGlobals.ready || FlightGlobals.ActiveVessel == null)
            {
                // (as two craft dock there may be no craft for a frame: waited out for a moment while still in flight)
                if (HighLogic.LoadedScene == GameScenes.FLIGHT && Busy)
                {
                    if (noCraft < 0f) noCraft = Time.realtimeSinceStartup;
                    if (Time.realtimeSinceStartup - noCraft < 1.5f) return;
                }
                noCraft = -1f;
                if (Craft != null) { if (Program != null) { Program.Stop(""); End(); } Let(); Unhook(); }
                return;
            }
            noCraft = -1f;
            Vessel now = FlightGlobals.ActiveVessel;
            if (now != Craft)
            {
                // (a stage let go, or two craft become one: the flight goes on. Else the craft left behind is let go of first, its engines off: they would burn on.)
                bool same = Craft == null || !Busy || Program != null && Program.GoesOn(now) || Stager.Since < 3.0 && !now.isEVA && Captain.I.Box != null && Box.Of(now) == Captain.I.Box;
                if (!same) { if (Program != null) { Program.Stop(""); End(); } Let(); }
                Unhook(); Hook(now);
                if (!same) Changed?.Invoke(now);
            }
            if (Craft.packed) { Stager.Rest(); if (Program != null) Warp.Before(); return; }
            if (Program != null)
            {
                if (double.IsNaN(Program.Began)) Program.Began = Planetarium.GetUniversalTime();
                try { Where.Clears(Craft); Program.Fly(this, Craft); }
                catch (Exception ex) { Say.Warn(Program.Name + ": " + ex); Program.Stop("Something went wrong"); }
                if (Program != null && Program.Done) End();
            }
            Stager.Step(Craft);
            if (throttle.HasValue && FlightInputHandler.state != null) FlightInputHandler.state.mainThrottle = (float)throttle.Value;
        }

        /// <summary>The program that ended last, for the one who gives them out.</summary>
        public Program Ended { get; private set; }
        public Program TakeEnded() { Program p = Ended; Ended = null; return p; }

        public void Start(Program next)
        {
            if (Program != null) { Program.Stop("replaced"); End(); }
            Ended = null; Program = next;
            Say.Log("begins: " + next.Name);
        }

        void End()
        {
            Program p = Program; Program = null;
            if (p == null) return;
            try { p.Ended(this, Craft); } catch (Exception ex) { Say.Warn(p.Name + " at its end: " + ex); }
            Ended = p;
            Bank = null; RollFrom = RollTo = null; Shove = null; MostTurn = 0.30; Hangs = false; More = Holds = Twist = drift = Vector3.zero; About = -1;
            Stager.On = false;
            if (throttle.HasValue) { Gas(0f); throttle = null; }
            pointing = false; helm = null; Wheel = 0; rolling = false;
            Say.Log((p.Failed ? "ended early: " : "done: ") + p.Name + (p.Why.Length > 0 ? " (" + p.Why + ")" : ""));
        }

        /// <summary>Hands off: the program stops, and the craft is the player's again with the game's own SAS on.</summary>
        public void LetGo(string why)
        {
            if (Program != null) { Program.Stop(why); End(); Ended = null; }
            Let();
        }

        void Let()
        {
            pointing = false; helm = null; Wheel = 0; rolling = false; Bank = null; RollFrom = RollTo = null; Shove = null; Stager.On = false;
            if (throttle.HasValue) Gas(0f);
            throttle = null;
            if (rcsForTurning && Craft != null) { Craft.ActionGroups.SetGroup(KSPActionGroup.RCS, false); rcsForTurning = false; }
            if (tookSas) { tookSas = false; Sas(true); }
        }

        /// <summary>The throttle: the game's own stick; and straight to a craft the player has just left (the stick too: the game hands its throttle on to the craft taken over).</summary>
        void Gas(float share)
        {
            if (Craft != null && Craft != FlightGlobals.ActiveVessel && Craft.ctrlState != null) Craft.ctrlState.mainThrottle = share;
            if (FlightInputHandler.state != null) FlightInputHandler.state.mainThrottle = share;
        }

        /// <summary>
        /// Which way the lit engines push, in the craft's own frame: with their nozzles straight, and on top of it how those have stood over the last seconds
        /// that they burned (a shuttle's are held to one side all the way, so that the push goes through its middle; kept through a coast, as long as the
        /// craft is the same). Not where they are this moment: that is the steering itself, and a nose laid after it swings about.
        /// </summary>
        Vector3 slant = Vector3.up, lean = Vector3.zero; float slantAt = -10f; int leanOf;
        /// <summary>Degrees between that and the nose.</summary>
        public double Slant => Vector3.Angle(slant, Vector3.up);

        /// <summary>Turns the craft so that its push goes along this.</summary>
        public void Drive(Vector3d world) { Point(Nose(world)); }

        /// <summary>Where the nose has to point for the push to go along this: a shuttle's engines stand at a slant to it.</summary>
        public Vector3d Nose(Vector3d world)
        {
            if (!(world.sqrMagnitude > 1e-12) || Craft == null) return world;
            Transform t = Craft.ReferenceTransform; float now = Time.fixedTime;
            if (now - slantAt > 0.09f)
            {
                Vector3 straight = Vector3.zero, push = Vector3.zero;
                foreach (Part p in Craft.parts)
                    foreach (PartModule m in p.Modules)
                        if (m is ModuleEngines e && e.EngineIgnited && e.isEnabled && !e.flameout && e.thrustTransforms != null && !Stager.Dry(e))
                            foreach (Transform q in e.thrustTransforms)
                            {
                                if (q == null) continue; float force = e.maxThrust * e.thrustPercentage / 100f / e.thrustTransforms.Count;
                                push -= q.forward * force; straight -= Straight(p, q) * force;
                            }
                bool any = push.sqrMagnitude > 1e-6f && straight.sqrMagnitude > 1e-6f; Vector3 rest = any ? t.InverseTransformDirection(straight.normalized) : Vector3.up;
                int of = Craft.parts.Count * 100 + Craft.currentStage; if (of != leanOf) { leanOf = of; lean = Vector3.zero; }
                if (any && Throttled > 0.05) lean = Vector3.Lerp(lean, t.InverseTransformDirection(push.normalized) - rest, 0.03f);
                slant = (rest + lean).normalized; slantAt = now;
            }
            // (engines that push along the nose, as nearly all do, or that stand far across it: left as it is)
            float off = Vector3.Angle(slant, Vector3.up);
            return off < 1.5f || off > 40f ? world.normalized : (Vector3d)(Quaternion.FromToRotation(t.TransformDirection(slant), t.up) * (Vector3)world.normalized);
        }

        /// <summary>A craft whose push is at a slant (a shuttle), on its way up: rolled so that the slant lies upright and not sideways, the way it was nearest to when it began.</summary>
        public void Upright(Vector3d up, ref int way)
        {
            RollFrom = RollTo = null; if (Craft == null || Slant < 3) return;
            Transform t = Craft.ReferenceTransform; Vector3 side = t.TransformDirection(Vector3.ProjectOnPlane(slant, Vector3.up)), to = Vector3.ProjectOnPlane((Vector3)up, t.up);
            if (side.sqrMagnitude < 1e-6f || to.sqrMagnitude < 0.01f) return;
            if (way == 0) way = Vector3.Dot(side, to) >= 0f ? 1 : -1;
            RollFrom = side; RollTo = to * way;
        }

        /// <summary>Which way an engine's exhaust goes with its nozzle straight.</summary>
        static Vector3 Straight(Part p, Transform q)
        {
            foreach (PartModule m in p.Modules)
                if (m is ModuleGimbal g && g.gimbalTransforms != null && g.initRots != null)
                    for (int i = 0; i < g.gimbalTransforms.Count && i < g.initRots.Count; i++)
                    {
                        Transform x = g.gimbalTransforms[i];
                        if (x != null && (q == x || q.IsChildOf(x))) return (x.parent != null ? x.parent.rotation : Quaternion.identity) * g.initRots[i] * (Quaternion.Inverse(x.rotation) * q.forward);
                    }
            return q.forward;
        }

        /// <summary>While it is worked out what comes next: the engine off (a save made in the middle of a burn brings its throttle back), the nose held where it is.</summary>
        public void Idle()
        {
            if (Craft == null || Craft.packed || Craft != FlightGlobals.ActiveVessel) return;
            if (FlightInputHandler.state != null && FlightInputHandler.state.mainThrottle > 0f) FlightInputHandler.state.mainThrottle = 0f;
            if (!Craft.LandedOrSplashed && Craft.IsControllable) Point(Craft.ReferenceTransform.up);
        }

        void Sas(bool on)
        {
            if (Craft == null) return;
            try
            {
                Craft.ActionGroups.SetGroup(KSPActionGroup.SAS, on);
                if (on && Craft.Autopilot != null && Craft.Autopilot.CanSetMode(VesselAutopilot.AutopilotMode.StabilityAssist)) Craft.Autopilot.SetMode(VesselAutopilot.AutopilotMode.StabilityAssist);
            }
            catch (Exception) { }
        }

        void Hook(Vessel v) { Craft = v; if (v == null) return; hook = Drive; v.OnFlyByWire += hook; torqueAge = 1000; Off = 180; last = Vector3.zero; }
        void Unhook() { if (Craft != null && hook != null) { try { Craft.OnFlyByWire -= hook; } catch (Exception) { } } Craft = null; hook = null; }
        public void Leave() { if (Program != null) { Program.Stop(""); End(); } Let(); Unhook(); }

        // ---------------------------------------------------------------- what programs ask for

        /// <summary>Points the nose along a direction in the world, and holds it there.</summary>
        public void Point(Vector3d world)
        {
            if (!(world.sqrMagnitude > 1e-12)) return;
            if (!pointing) { Sas(false); tookSas = true; last = Vector3.zero; pointing = true; Off = 180; }
            direction = world.normalized;
            Off = Vector3d.Angle(Craft.ReferenceTransform.up, direction);
        }
        public void PointNowhere() { if (pointing) { pointing = false; } Off = 180; }

        public void Throttle(double share)
        {
            throttle = Math.Max(0, Math.Min(1, double.IsNaN(share) ? 0 : share));
            if (FlightInputHandler.state != null) FlightInputHandler.state.mainThrottle = (float)throttle.Value;
        }
        public double Throttled => throttle ?? 0;

        // ---------------------------------------------------------------- stick

        void Drive(FlightCtrlState s)
        {
            if (Craft == null) return;
            if (throttle.HasValue) s.mainThrottle = (float)throttle.Value;
            if (helm != null)
            {
                helm.Fly(Craft, s); if (Craft.LandedOrSplashed || Wheel != 0) s.wheelSteer = (float)Wheel;
                // (up where the flaps have no hold: the small thrusters, for one whose wheels are too weak to hold it)
                bool thin = Craft.dynamicPressurekPa < 2.5; Vector3 can = helm.Strength(Craft);
                if (!rcsForTurning && thin && helm.Off > 4 && Mathf.Min(can.x, can.y) < 0.05f && !Craft.ActionGroups[KSPActionGroup.RCS]) { Craft.ActionGroups.SetGroup(KSPActionGroup.RCS, true); rcsForTurning = true; }
                else if (rcsForTurning && (!thin || helm.Off < 1 && Where.Turns(Craft).magnitude < 0.01f)) { Craft.ActionGroups.SetGroup(KSPActionGroup.RCS, false); rcsForTurning = false; }
            }
            else if (pointing) Turn(s);
            if (rolling) { s.wheelThrottle = driven; s.wheelSteer = steered; }
            if (Shove.HasValue)
            {
                // (the thrusters fire along the stick, and so push the craft the other way)
                Vector3 local = Craft.ReferenceTransform.InverseTransformDirection(-(Vector3)Shove.Value);
                s.X = Mathf.Clamp(local.x, -1f, 1f); s.Z = Mathf.Clamp(local.y, -1f, 1f); s.Y = Mathf.Clamp(local.z, -1f, 1f);
            }
        }

        void Turn(FlightCtrlState s)
        {
            Transform t = Craft.ReferenceTransform;
            Vector3 nose = t.up, target = (Vector3)direction;
            float angle = Vector3.Angle(nose, target) * Mathf.Deg2Rad;
            Off = angle * Mathf.Rad2Deg;
            Vector3 axis = Vector3.Cross(nose, target);
            if (axis.sqrMagnitude < 1e-10f) axis = angle > 1f ? t.right : Vector3.zero; else axis.Normalize();
            Vector3 err = t.InverseTransformDirection(axis) * angle;
            if (++torqueAge > 10)
            {
                torque = TorqueOf(Craft, More == Vector3.zero); torqueAge = 0;
                Craft.GetConnectedResourceTotals(PartResourceLibrary.ElectricityHashcode, out double has, out double most); Charge = most > 0 ? has / most : 1;
            }
            Vector3 moi = Craft.MOI, w = Where.Turns(Craft);
            // (coasting, and as good as there: left alone. Every tremble of a heavy stage was answered with a third of what its wheels can do,
            // and that emptied an Ariane's fifteen units a minute after its engine stopped.)
            if (Throttled <= 0 && !Shove.HasValue && !Bank.HasValue && !RollFrom.HasValue && angle < 0.007f && w.magnitude < 0.006f && Craft.dynamicPressurekPa < 0.5)
            { last = Vector3.zero; s.pitch = s.roll = s.yaw = 0f; return; }
            float dt = Mathf.Max(TimeWarp.fixedDeltaTime, 0.02f), roll = 0f;
            // (rolling right is a turn the other way about the nose, hence the sign)
            if (RollFrom.HasValue && RollTo.HasValue)
            {
                Vector3 from = Vector3.ProjectOnPlane((Vector3)RollFrom.Value, nose), to = Vector3.ProjectOnPlane((Vector3)RollTo.Value, nose);
                if (from.sqrMagnitude > 0.01f && to.sqrMagnitude > 0.01f) roll = Vector3.SignedAngle(from, to, nose) * Mathf.Deg2Rad;
            }
            else if (Bank.HasValue)
            {
                double bank = Where.Bank(Craft);
                if (!double.IsNaN(bank)) roll = -(float)(World.Wrap(Bank.Value - bank) * Math.PI / 180);
            }
            Vector3 can = torque + More;
            // (hanging in the air: what turns it that nobody asked for, as rotors that don't quite balance or the wind on its side, found out and held against)
            if (Hangs && !Craft.LandedOrSplashed) for (int i = 0; i < 3; i++) { float heavy = Mathf.Max(moi[i], 1e-3f), gives = can[i] / heavy; drift[i] = Mathf.Clamp(drift[i] + ((w[i] - spun[i]) / dt + last[i] * gives + (Holds[i] * w[i] - Twist[i]) / heavy - drift[i]) * Mathf.Min(1f, dt / 0.6f), -0.7f * gives, 0.7f * gives); } else drift = Vector3.zero; spun = w;
            Vector3 cmd;
            cmd.x = Axis(err.x, w.x, can.x, moi.x, dt, drift.x, 0);
            cmd.y = Axis(roll, w.y, can.y, moi.y, dt, drift.y, 1);
            cmd.z = Axis(err.z, w.z, can.z, moi.z, dt, drift.z, 2);
            cmd = Vector3.Lerp(last, cmd, 0.6f); last = cmd;
            s.pitch = cmd.x; s.roll = cmd.y; s.yaw = cmd.z;
            // (a craft that can hardly turn without its small thrusters gets them for the turn)
            bool weak = Mathf.Min(torque.x / Mathf.Max(moi.x, 1e-3f), torque.z / Mathf.Max(moi.z, 1e-3f)) < 0.02f;
            if (!rcsForTurning && weak && Off > 5 && !Craft.ActionGroups[KSPActionGroup.RCS] && Craft.staticPressurekPa < 1) { Craft.ActionGroups.SetGroup(KSPActionGroup.RCS, true); rcsForTurning = true; torqueAge = 1000; }
            else if (rcsForTurning && Off < 1 && !Shove.HasValue && w.magnitude < 0.01f) { Craft.ActionGroups.SetGroup(KSPActionGroup.RCS, false); rcsForTurning = false; torqueAge = 1000; }
        }

        /// <summary>One axis: a rate of turn that can still be stopped before the target with the torque there is, and a push toward that rate.</summary>
        float Axis(float error, float rate, float torqueThere, float inertia, float dt, float drifts, int which)
        {
            float accel = Mathf.Max(torqueThere / Mathf.Max(inertia, 1e-3f), 1e-3f), size = Mathf.Abs(error);
            // (a heavy stage on small wheels, coasting: taken slowly, or its every tremble has them at full power and the battery empty)
            float slack = Mathf.Max(0.25f, 2.5f * dt), eager = 1.5f;
            if (accel < 0.1f && Throttled <= 0 && !Shove.HasValue && Craft.dynamicPressurekPa < 0.5) { slack = Mathf.Max(slack, Mathf.Min(2.5f, 0.25f * Mathf.Sqrt(0.1f / accel))); eager = Mathf.Min(1.5f, 0.4f / slack); }
            // (a hanging craft's heading, taken gently: it flies as well sideways, and what turns it there is weak and slow)
            float brave = 0.7f; if (which == About) { slack *= 2.5f; eager *= 0.4f; brave *= 0.5f; }
            float wanted = Mathf.Min(Mathf.Min(size * eager, brave * Mathf.Sqrt(2f * accel * size)), (float)Turning) * Mathf.Sign(error);
            float alpha = (wanted - rate) / slack + (Holds[which] * wanted - Twist[which]) / Mathf.Max(inertia, 1e-3f) - drifts;
            // (wheels and swivelling engines turn against the stick)
            return -Mathf.Clamp(alpha / accel, -1f, 1f);
        }

        /// <summary>How hard the craft can be turned about each of its axes, kN m.</summary>
        public static Vector3 TorqueOf(Vessel v, bool blades = true)
        {
            Vector3 sum = Vector3.zero;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    try
                    {
                        // (a rotor's blades: the game's own figure, which knows where in its round each one is; not where the rotors tell it themselves)
                        if (!blades && m is ModuleControlSurface b1 && b1.displaceVelocity) continue;
                        if (m is ModuleControlSurface c && !c.displaceVelocity)
                        {
                            // (the game's own figure for these counts the lever twice: taken from the lift a deflection adds)
                            if (p.Rigidbody == null || p.ShieldedFromAirstream) continue;
                            Vector3 arm = p.Rigidbody.worldCenterOfMass - v.CurrentCoM;
                            Vector3 a = v.ReferenceTransform.InverseTransformDirection(Vector3.Cross(arm, c.GetPotentialLift(true))), b = v.ReferenceTransform.InverseTransformDirection(Vector3.Cross(arm, c.GetPotentialLift(false)));
                            if (!c.ignorePitch) sum.x += Mathf.Max(Mathf.Abs(a.x), Mathf.Abs(b.x));
                            if (!c.ignoreRoll) sum.y += Mathf.Max(Mathf.Abs(a.y), Mathf.Abs(b.y));
                            if (!c.ignoreYaw) sum.z += Mathf.Max(Mathf.Abs(a.z), Mathf.Abs(b.z));
                        }
                        else if (m is ITorqueProvider tp)
                        {
                            tp.GetPotentialTorque(out Vector3 pos, out Vector3 neg);
                            sum.x += (Mathf.Abs(pos.x) + Mathf.Abs(neg.x)) * 0.5f; sum.y += (Mathf.Abs(pos.y) + Mathf.Abs(neg.y)) * 0.5f; sum.z += (Mathf.Abs(pos.z) + Mathf.Abs(neg.z)) * 0.5f;
                        }
                    }
                    catch (Exception) { }
                }
            return sum;
        }

        /// <summary>About how long the craft needs to turn right round and be still, seconds.</summary>
        public double TurnTime()
        {
            if (Craft == null) return 30;
            Vector3 q = TorqueOf(Craft), moi = Craft.MOI;
            double a = Math.Max(1e-4, Math.Min(q.x / Math.Max(moi.x, 1e-3f), q.z / Math.Max(moi.z, 1e-3f)));
            return Math.Max(8, Math.Min(240, 2 * Math.Sqrt(Math.PI / (0.5 * a)) + Math.PI / Turning * 0.5));
        }
    }

    /// <summary>Which way things lie from the craft, in the game's world axes.</summary>
    public static class Where
    {
        public static Vector3d Up(Vessel v) => (v.CoMD - v.mainBody.position).normalized;
        static Vessel whose; static float asked = -10; static readonly List<Part> still = new List<Part>(); static bool spins;
        /// <summary>How the craft turns, rad/s, in its own frame. The game gives the mean of all its parts, which one big rotor's blades spoil: with rotors, the mean of all that is not on one.</summary>
        public static Vector3 Turns(Vessel v)
        {
            if (v != whose || Time.time - asked > 2)
            {
                whose = v; asked = Time.time; still.Clear(); spins = false; if (v.loaded) foreach (Part p in v.parts) if (p.FindModuleImplementing<Expansions.Serenity.ModuleRoboticServoRotor>() != null) { spins = true; break; }
                if (spins) { foreach (Part p in v.parts) if (!OnRotor(p)) still.Add(p); Part c = v.GetReferenceTransformPart(); if (c != null && !still.Contains(c)) { still.Clear(); still.Add(c); } }
            }
            if (!spins || v.packed) return v.angularVelocity; Vector3 sum = Vector3.zero; float mass = 0; foreach (Part p in still) if (p != null && p.rb != null) { sum += p.rb.angularVelocity * p.rb.mass; mass += p.rb.mass; }
            return mass > 0 ? v.ReferenceTransform.InverseTransformDirection(sum / mass) : v.angularVelocity;
        }
        static bool OnRotor(Part p) { for (Part q = p.parent; q != null; q = q.parent) if (q.FindModuleImplementing<Expansions.Serenity.ModuleRoboticServoRotor>() != null) return true; return false; }
        public static Vector3d North(Vessel v) { Vector3d up = Up(v); return Vector3d.Exclude(up, (Vector3d)v.mainBody.transform.up).normalized; }
        public static Vector3d East(Vessel v) => Vector3d.Cross(Up(v), North(v)).normalized;
        public static Vector3d Of(Vessel v, double pitch, double heading)
        {
            double p = pitch * Math.PI / 180, h = heading * Math.PI / 180;
            return (Math.Cos(p) * (Math.Cos(h) * North(v) + Math.Sin(h) * East(v)) + Math.Sin(p) * Up(v)).normalized;
        }
        /// <summary>The way along the ground in a direction of the world (nothing where it goes straight up or down).</summary>
        public static Vector3d Level(Vessel v, Vector3d d) { Vector3d l = Vector3d.Exclude(Up(v), d); return l.sqrMagnitude > 1e-12 ? l.normalized : Vector3d.zero; }

        /// <summary>From one direction toward another, by a share (the game's own Vector3d.Slerp does nothing).</summary>
        public static Vector3d Between(Vector3d from, Vector3d to, double share)
        {
            from = from.normalized; to = to.normalized;
            double a = Math.Acos(Clamp(Vector3d.Dot(from, to), -1, 1));
            if (a < 1e-6) return to;
            double s = Math.Sin(a);
            return (from * (Math.Sin((1 - share) * a) / s) + to * (Math.Sin(share * a) / s)).normalized;
        }

        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>How far the craft is banked, degrees, right wing down over 0; not a number where it points straight up or down.</summary>
        public static double Bank(Vessel v)
        {
            Transform t = v.ReferenceTransform;
            Vector3d up = Up(v), nose = t.up, right = Vector3d.Cross(up, nose);
            if (right.sqrMagnitude < 0.03) return double.NaN;
            right = right.normalized;
            Vector3d top = Vector3d.Cross(nose, right).normalized;
            return Math.Atan2(-Vector3d.Dot(t.right, top), Vector3d.Dot(t.right, right)) * 180 / Math.PI;
        }

        // ---- the wind, where our weather mod is installed: rockets are held into the air's flow, not the ground's
        static MethodInfo wind, ahead;
        static Assembly from;
        static float looked = -100f;
        static void Look()
        {
            if (from == null && Time.realtimeSinceStartup - looked > 20f)
            {
                looked = Time.realtimeSinceStartup;
                Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
                for (int n = all.Length - 1; n >= 0 && from == null; n--)
                {
                    try { Type t = all[n].GetType("NaturalWeather.Bridge", false); if (t == null) continue; wind = t.GetMethod("Wind", BindingFlags.Public | BindingFlags.Static); ahead = t.GetMethod("Ahead", BindingFlags.Public | BindingFlags.Static); from = all[n]; }
                    catch (Exception) { }
                }
            }
        }
        public static Vector3d Wind(Vessel v)
        {
            Look(); if (wind == null) return Vector3d.zero; if (blownAt == Time.fixedTime && blown == v.id) return blows;
            try { blows = (Vector3d)wind.Invoke(null, new object[] { v }); } catch (Exception) { blows = Vector3d.zero; } blown = v.id; blownAt = Time.fixedTime; return blows;
        }
        static Guid blown; static float blownAt = -1; static Vector3d blows;
        /// <summary>What a part's own speed lacks of its speed through the air: the game's moving frame, less the wind.</summary>
        public static Vector3 Frame(Vessel v) => Krakensbane.GetFrameVelocityV3f() - (Vector3)Wind(v);
        /// <summary>The wind it will meet at a place, height and time: east, north and up, m/s (nothing where the weather mod is not there, or an older one that does not tell).</summary>
        public static Vector3d WindAhead(CelestialBody b, double lat, double lon, double height, double ut)
        {
            Look(); if (ahead == null) return Vector3d.zero;
            try { return (Vector3d)ahead.Invoke(null, new object[] { b, lat, lon, height, ut }); } catch (Exception) { return Vector3d.zero; }
        }
        /// <summary>It floats: also in the first moments after it was set down there, when the game still calls it landed.</summary>
        public static bool Afloat(Vessel v) => v.Splashed || v.LandedOrSplashed && v.mainBody.ocean && v.altitude < 12 && v.mainBody.TerrainAltitude(v.latitude, v.longitude, true) < -3;
        static float cleared = -1;
        /// <summary>The game can go on taking a craft for landed after it has flown off (a contact with the ground that was never let go of, after a warp on the runway): on its way and well above the ground, that is cleared.</summary>
        public static void Clears(Vessel v)
        {
            if (!v.Landed || v.packed || v.srfSpeed < 4 || Time.fixedTime >= cleared && Time.fixedTime - cleared < 0.4f) return; cleared = Time.fixedTime;
            double high = v.altitude - Math.Max(v.mainBody.ocean ? 0 : double.NegativeInfinity, v.terrainAltitude); if (high < 6) return;
            if (Physics.Raycast((Vector3)v.CoMD, -(Vector3)Up(v), out RaycastHit hit, 1600f, 1 << 15)) high = Math.Min(high, hit.distance); high -= Touchdown.Lowest(v); if (high < 4) return;
            v.ResetGroundContact(); Say.Log("the game took it for landed, " + Say.Far(high) + " up: cleared");
        }
        /// <summary>How the craft moves through the air.</summary>
        public static Vector3d AirSpeed(Vessel v) => v.srf_velocity - Wind(v);
        /// <summary>What the air presses with, kPa: by the speed through it. (The game's own goes by the speed over the ground.)</summary>
        public static double Press(Vessel v) => 0.0005 * v.atmDensity * AirSpeed(v).sqrMagnitude;
    }

    /// <summary>
    /// Drops what is spent and lights what comes next: when every lit engine has gone out, or when the boosters the next stage lets go
    /// are the dry ones and none that burn go with them. A stage of parachutes is never fired by it; one of fairings alone only when
    /// nothing burns any more and the next engine waits behind it.
    /// </summary>
    public sealed class Stager
    {
        public bool On;
        /// <summary>No stage below this number is fired.</summary>
        public int Least;
        float fired = -100f, since = -1f;

        public double Since => Time.realtimeSinceStartup - fired;
        public bool Soon => On && since >= 0f;
        public void Rest() { since = -1f; }

        public void Step(Vessel v)
        {
            if (!On || v == null || v.packed || StageManager.Instance == null || !StageManager.CanSeparate) return;
            int now = v.currentStage;
            if (now <= 0 || now - 1 < Least || Time.realtimeSinceStartup - fired < 1f) return;
            if (!Due(v, now)) { since = -1f; return; }
            if (since < 0f) { since = Time.realtimeSinceStartup; return; }
            // (in thick air a moment longer, to line up with the flow before anything is let go)
            if (Time.realtimeSinceStartup - since < (v.dynamicPressurekPa > 3.0 ? 0.8f : 0.4f)) return;
            Fire("spent");
        }

        public void Fire(string why)
        {
            since = -1f; fired = Time.realtimeSinceStartup;
            Say.Log("stage (" + why + ")");
            StageManager.ActivateNextStage();
        }

        /// <summary>Whether the next stage throws away engines that burn: on the ground there is no lift to be had from that.</summary>
        public static bool Throws(Vessel v)
        {
            int next = v.currentStage - 1; var gone = new HashSet<Part>(); if (next < 0) return false;
            foreach (Part p in v.parts)
            {
                if (p.inverseStage != next) continue;
                ModuleDecouplerBase d = p.FindModuleImplementing<ModuleDecouplerBase>(); if (d != null) With(Lets(p, d), gone);
            }
            foreach (Part p in gone) { ModuleEngines e = p.FindModuleImplementing<ModuleEngines>(); if (e != null && e.EngineIgnited && !e.flameout) return true; }
            return false;
        }
        /// <summary>The first part of what a decoupler lets go.</summary>
        static Part Lets(Part p, ModuleDecouplerBase d) { AttachNode node = d.ExplosiveNode; return node != null && node.attachedPart != null && node.attachedPart != p.parent ? node.attachedPart : p; }

        static bool Due(Vessel v, int now)
        {
            var burning = new List<Part>(); var spent = new List<Part>();
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleEngines e) || !e.EngineIgnited) continue;
                    if (e.flameout) spent.Add(p); else burning.Add(p);
                    break;
                }
            var next = new List<Part>(); bool engine = false, parts = false, waiting = false, chutes = false;
            foreach (Part p in v.parts)
            {
                ModuleEngines e = p.FindModuleImplementing<ModuleEngines>();
                if (p.inverseStage < now && e != null && !e.EngineIgnited) waiting = true;
                if (p.inverseStage != now - 1) continue;
                chutes |= p.FindModuleImplementing<ModuleParachute>() != null;
                bool lets = p.FindModuleImplementing<ModuleDecouplerBase>() != null || p.FindModuleImplementing<LaunchClamp>() != null;
                if (e == null && !lets) continue;
                next.Add(p); engine |= e != null; parts |= lets;
            }
            // (no use in it unless some engine still waits to be lit: else it only throws things away)
            if (!waiting) return false;
            // (nothing in it that burns or lets go, an Ariane's fairing: on to the engine behind it)
            if (!engine && !parts) return burning.Count == 0 && !chutes;
            if (burning.Count == 0) return true;
            if (spent.Count == 0 || !parts) return false;
            var gone = new HashSet<Part>();
            foreach (Part p in next)
            {
                ModuleDecouplerBase d = p.FindModuleImplementing<ModuleDecouplerBase>();
                if (d == null) continue;
                With(Lets(p, d), gone);
            }
            if (!spent.Exists(gone.Contains)) return false;
            return !burning.Exists(gone.Contains);
        }

        static void With(Part root, HashSet<Part> into) { if (!into.Add(root)) return; foreach (Part c in root.children) With(c, into); }

        /// <summary>Lights the engines of stages already fired that stand off (shut down by hand, or by a landing), if they have anything to burn, and tells how many.</summary>
        public static int Relight(Vessel v)
        {
            int n = 0;
            foreach (Part p in v.parts)
            {
                if (p.inverseStage < v.currentStage) continue;
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleEngines e) || !e.isEnabled || e.EngineIgnited || e.throttleLocked || e.maxThrust <= 0 || Dry(e)) continue;
                    e.Activate(); n++;
                }
            }
            return n;
        }

        public static bool Dry(ModuleEngines e)
        {
            foreach (Propellant pr in e.propellants)
            {
                if (pr.ignoreForIsp) continue;
                double there, most;
                try { e.part.GetConnectedResourceTotals(pr.id, pr.GetFlowMode(), out there, out most); } catch (Exception) { return false; }
                if (there <= 0.01) return true;
            }
            return false;
        }
    }

    /// <summary>The mod's own lines in the game's log.</summary>
    public static class Say
    {
        public static void Log(string s) => Debug.Log("[Autopilot] " + s);
        public static void Warn(string s) => Debug.LogWarning("[Autopilot] " + s);

        public static string Far(double m)
        {
            double a = Math.Abs(m);
            if (a < 1000) return m.ToString("N0") + " m";
            if (a < 1e5) return (m / 1000).ToString("N1") + " km";
            if (a < 1e9) return (m / 1000).ToString("N0") + " km";
            return (m / 1e9).ToString("N1") + " million km";
        }

        /// <summary>A length of time in the game's own days and years.</summary>
        public static string Long(double s)
        {
            if (double.IsNaN(s) || double.IsInfinity(s)) return "?";
            s = Math.Max(0, s);
            double day = KSPUtil.dateTimeFormatter != null ? KSPUtil.dateTimeFormatter.Day : 21600, year = KSPUtil.dateTimeFormatter != null ? KSPUtil.dateTimeFormatter.Year : 9201600;
            if (s < 60) return Math.Round(s) + " s";
            if (s < 3600) return Math.Floor(s / 60) + " min" + (s < 600 ? " " + Math.Floor(s % 60) + " s" : "");
            if (s < day) return Math.Floor(s / 3600) + " h " + Math.Floor(s % 3600 / 60) + " min";
            if (s < year) return (s / day < 10 ? Math.Floor(s / day) + (s / day < 2 ? " day " : " days ") + Math.Floor(s % day / 3600) + " h" : Math.Round(s / day) + " days");
            double years = Math.Floor(s / year);
            return years + (years < 2 ? " year " : " years ") + Math.Round(s % year / day) + " days";
        }

        public static string Fast(double v) => v.ToString(Math.Abs(v) < 100 ? "N1" : "N0") + " m/s";
    }
}
