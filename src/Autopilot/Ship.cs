using System;
using System.Collections.Generic;
using KSP.UI.Screens;
using ModuleWheels;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>What a craft can do, on its way or still in the hangar: its stages' push and speed, and what it carries to land, turn and dock with.</summary>
    public sealed class Ship
    {
        /// <summary>One stage as the game reckons it, the one that burns first in front.</summary>
        public struct Stage
        {
            public int Number;
            /// <summary>Metres a second in a vacuum and at the home world's sea level; push over weight there; seconds it burns; tonnes at its start and end; kN in a vacuum.</summary>
            public double Vacuum, SeaLevel, Lift, Burns, Full, Empty, Push, PushLow, Isp;
        }

        public readonly List<Stage> Stages = new List<Stage>();
        public double Speed, SpeedLow, Mass;
        public int Chutes, Legs, Shields, Ports, Crew, Seats, Wheels, Motors, Faces, Rotors;
        /// <summary>It is a plane by its parts (wings, wheels, engines that breathe); it drives by its parts (motors in its wheels, and no wings to speak of).</summary>
        public bool Plane => Faces > 1 && Wheels >= 2 && (Jets || Rotors > 0); public bool Car => Motors >= 2 && !Plane; public bool Winged => Faces > 1 && Wheels >= 2;
        /// <summary>The sizes its docking ports take.</summary>
        public readonly HashSet<string> PortKinds = new HashSet<string>();
        /// <summary>What a docking port takes, by the names the game gives the sizes.</summary>
        public static void Takes(ModuleDockingNode n, HashSet<string> kinds) { if (n.nodeTypes != null && n.nodeTypes.Count > 0) foreach (string k in n.nodeTypes) kinds.Add(k); else foreach (string k in (n.nodeType ?? "").Split(',')) if (k.Trim().Length > 0) kinds.Add(k.Trim()); }
        /// <summary>The sizes the ports of another craft take, seen or far away (none known: empty).</summary>
        public static HashSet<string> PortsOf(Guid craft)
        {
            var kinds = new HashSet<string>(); ProtoVessel far = null;
            try
            {
                if (HighLogic.LoadedSceneIsFlight) { Vessel v = FlightGlobals.Vessels.Find(q => q != null && q.id == craft); if (v != null && v.loaded) { foreach (ModuleDockingNode n in v.FindPartModulesImplementing<ModuleDockingNode>()) Takes(n, kinds); return kinds; } far = v?.protoVessel; }
                else far = HighLogic.CurrentGame?.flightState?.protoVessels.Find(q => q != null && q.vesselID == craft);
                if (far != null) foreach (ProtoPartSnapshot p in far.protoPartSnapshots) if (p.partInfo?.partPrefab != null) foreach (ModuleDockingNode n in p.partInfo.partPrefab.FindModulesImplementing<ModuleDockingNode>()) Takes(n, kinds);
            }
            catch (Exception x) { Say.Warn(x.Message); }
            return kinds;
        }
        public bool Thrusters, Turning, Panels, Reactor, Pod, Module, Ready;
        public double Charge, Sink = double.NaN;

        public static Ship Of(Vessel v)
        {
            var s = new Ship { Mass = v.totalMass, Crew = v.GetCrewCount() };
            s.Read(v.parts); s.Read(v.VesselDeltaV);
            return s;
        }

        public static Ship Of(ShipConstruct c)
        {
            var s = new Ship();
            if (c == null) return s;
            float dry, fuel; s.Mass = c.GetShipMass(out dry, out fuel);
            s.Read(c.parts); s.Read(c.vesselDeltaV);
            return s;
        }

        /// <summary>Push over weight as it leaves the ground there: the better of the first two stages that burn (boosters are often lit by the second press), or NaN where that isn't known.</summary>
        public double LiftOff(World at)
        {
            double lift = double.NaN;
            for (int i = 0; i < Stages.Count && i < 2; i++)
            {
                Stage q = Stages[i]; if (q.Full <= 0) continue;
                double k = (at.Air > 0 && at.Pressure > 0.5 ? q.PushLow : q.Push) / (q.Full * at.Gravity); if (!(lift >= k)) lift = k;
            }
            return lift;
        }

        void Read(VesselDeltaV dv)
        {
            if (dv == null || !dv.IsReady) return;
            Ready = true;
            List<DeltaVStageInfo> all = dv.OperatingStageInfo;
            if (all == null) return;
            DeltaVStageInfo mixed = null;
            foreach (DeltaVStageInfo i in all)
            {
                if (i == null) continue;
                // (engines that breathe air take it nowhere without: what its rockets can do is counted for itself)
                if (i.enginesActiveInStage != null && i.enginesActiveInStage.Exists(e => e != null && e.engine != null && (AutopilotMod.Engines.Breathes(e.engine) || e.multiModeEngine != null))) { Jets = true; if (mixed == null || i.stage < mixed.stage) mixed = i; continue; }
                if (i.deltaVinVac <= 0.01f) continue;
                Stages.Add(new Stage { Number = i.stage, Vacuum = i.deltaVinVac, SeaLevel = i.deltaVatASL, Lift = i.TWRASL, Burns = i.stageBurnTime, Full = i.startMass, Empty = i.endMass, Push = i.thrustVac, PushLow = i.thrustASL, Isp = i.ispVac });
                Speed += i.deltaVinVac; SpeedLow += i.deltaVatASL;
            }
            if (mixed != null) { Stage q = Rockets(mixed); if (q.Vacuum > 1) { Stages.Add(q); Speed += q.Vacuum; SpeedLow += q.SeaLevel; } }
            Stages.Sort((a, b) => b.Number.CompareTo(a.Number));
        }

        /// <summary>It has engines that breathe air.</summary>
        public bool Jets;

        /// <summary>What the rocket engines of a stage that has jets as well do by themselves, with the fuel they can both use up.</summary>
        static Stage Rockets(DeltaVStageInfo i)
        {
            var q = new Stage { Number = i.stage }; if (i.parts == null) return q; double push = 0, low = 0, flow = 0, mass = 0, seconds = double.MaxValue; var need = new Dictionary<int, double>(); var has = new Dictionary<int, double>();
            foreach (DeltaVPartInfo d in i.parts)
            {
                Part p = d?.part; if (p == null) continue; mass += p.mass + p.GetResourceMass();
                foreach (PartResource r in p.Resources) if (r.flowState) { has.TryGetValue(r.info.id, out double n); has[r.info.id] = n + r.amount * r.info.density; }
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleEngines e) || AutopilotMod.Engines.Breathes(e) || e.throttleLocked || !(e.maxThrust > 0)) continue;
                    double vac = e.atmosphereCurve.Evaluate(0f), sea = e.atmosphereCurve.Evaluate(1f), t = e.maxThrust * e.thrustPercentage / 100.0, f = t / (Math.Max(1, vac) * Ways.G0), all = 0; push += t; low += t * sea / Math.Max(1, vac); flow += f;
                    foreach (Propellant k in e.propellants) if (k.name != "ElectricCharge") all += k.ratio * k.resourceDef.density;
                    foreach (Propellant k in e.propellants) { double x = k.ratio * k.resourceDef.density; if (x <= 0 || all <= 0 || k.name == "ElectricCharge") continue; need.TryGetValue(k.id, out double n); need[k.id] = n + f * x / all; }
                }
            }
            if (flow <= 0 || mass <= 0) return q;
            foreach (KeyValuePair<int, double> k in need) { has.TryGetValue(k.Key, out double n); seconds = Math.Min(seconds, n / k.Value); }
            if (seconds > 1e7) return q; double left = mass - Math.Min(0.95 * mass, flow * seconds), g = Ways.G0, home = PhysicsGlobals.GravitationalAcceleration;
            q.Isp = push / (flow * g); q.Vacuum = q.Isp * g * Math.Log(mass / left); q.SeaLevel = low / (flow * g) * g * Math.Log(mass / left); q.Lift = low / (mass * home); q.Burns = seconds; q.Full = mass; q.Empty = left; q.Push = push; q.PushLow = low; return q;
        }

        void Read(List<Part> parts)
        {
            if (parts == null) return;
            double area = 0;
            foreach (Part p in parts)
            {
                if (p == null) continue;
                Seats += p.CrewCapacity;
                foreach (PartResource r in p.Resources) if (r.resourceName == "ElectricCharge") Charge += r.maxAmount;
                bool shield = false, leg = false;
                foreach (PartModule m in p.Modules)
                {
                    if (m is ModuleWheelMotor) Motors++; else if (m is ModuleLiftingSurface face && !(face is ModuleControlSurface blade && blade.displaceVelocity)) Faces++; else if (m is Expansions.Serenity.ModuleRoboticServoRotor) Rotors++;
                    if (m is ModuleParachute c) { Chutes++; area += Math.Pow(Math.Max(0.1, c.fullyDeployedDrag), 1); }
                    else if (m is ModuleAblator || m.moduleName == "ModuleHeatShield") shield = true;
                    else if (m is ModuleWheelBase w) { if (w.wheelType == WheelType.LEG) leg = true; else Wheels++; }
                    else if (m is ModuleRCS) Thrusters = true;
                    else if (m is ModuleReactionWheel) Turning = true;
                    else if (m is ModuleDockingNode port) { Ports++; Takes(port, PortKinds); }
                    else if (m is ModuleDeployableSolarPanel) Panels = true;
                    else if (m is ModuleGenerator || m is ModuleResourceConverter) Reactor = true;
                    else if (m is ModuleCommand) Pod = true;
                    else if (m is ModuleAutopilot) Module = true;
                }
                if (shield) Shields++;
                if (leg) Legs++;
            }
            if (Chutes > 0 && Mass > 0)
            {
                // (how fast it comes down at sea level at home under all of its parachutes: the game's drag of an open one, 500 for a
                // Mk16, against the weight: a Mk1 pod of .94 t under one falls at 5.4 m/s)
                Sink = 5.4 * Math.Sqrt(Mass / 0.94 * 500.0 / Math.Max(1.0, area));
            }
        }

        // ---------------------------------------------------------------- engines, as they are now

        /// <summary>The push the lit engines give here at full throttle (kN), what they give now, their Isp, and how many burn or have gone out.</summary>
        public static void Engines(Vessel v, out double most, out double now, out double isp, out int burning, out int spent)
        {
            most = now = 0; burning = spent = 0;
            double flow = 0, air = v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleEngines e) || !e.EngineIgnited || !e.isEnabled) continue;
                    if (e.flameout) { spent++; continue; }
                    double here = e.atmosphereCurve.Evaluate((float)air), vac = e.atmosphereCurve.Evaluate(0f);
                    burning++;
                    if (here <= 0 || vac <= 0) continue;
                    double push = e.maxThrust * (e.thrustPercentage / 100.0) * (here / vac);
                    most += push; flow += push / (here * Ways.G0); now += e.finalThrust;
                }
            isp = flow > 0 ? most / (flow * Ways.G0) : 0;
        }

        /// <summary>Whether the lit engines can be throttled (solid boosters cannot), and the least they give, as a share.</summary>
        public static bool Throttled(Vessel v, out double least)
        {
            double all = 0, held = 0;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (m is ModuleEngines e && e.EngineIgnited && e.isEnabled && !e.flameout)
                    {
                        all += e.maxThrust;
                        held += e.throttleLocked ? e.maxThrust : e.minThrust;
                    }
            least = all > 0 ? held / all : 0;
            return all > held * 1.05;
        }

        /// <summary>The push of the lit engines (or of every one that could be lit) at another pressure, kN.</summary>
        public static double PushAt(Vessel v, double air, bool all = false)
        {
            double sum = 0;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleEngines e) || !e.isEnabled || e.flameout || e.maxThrust <= 0) continue;
                    if (all ? e.throttleLocked : !e.EngineIgnited) continue;
                    double there = e.atmosphereCurve.Evaluate((float)air), vac = e.atmosphereCurve.Evaluate(0f);
                    if (there > 0 && vac > 0) sum += e.maxThrust * (e.thrustPercentage / 100.0) * (there / vac);
                }
            return sum;
        }

        /// <summary>
        /// Seconds of full throttle for a change of speed, over as many stages as it takes: the stage burning now by its own engines,
        /// the ones after it by the game's figures. Not a number: nothing is lit, or there is not so much in it.
        /// </summary>
        public static double BurnTime(Vessel v, double change, out double reached)
        {
            reached = 0;
            if (change <= 0) return 0;
            Engines(v, out double push, out _, out double isp, out _, out _);
            double time = 0, left = change;
            var stages = Of(v).Stages;
            if (push > 0 && isp > 0)
            {
                double ve = isp * Ways.G0, can = stages.Count > 0 ? stages[0].Vacuum : double.MaxValue, part = Math.Min(left, Math.Max(1, can));
                if (stages.Count == 1) part = left;
                time += v.totalMass * ve / push * (1 - Math.Exp(-part / ve));
                left -= part; reached += Math.Min(part, can);
                if (stages.Count > 0) stages.RemoveAt(0);
            }
            foreach (Stage s in stages)
            {
                if (left <= 0.01) break;
                if (s.Push <= 0 || s.Isp <= 0) continue;
                double ve = s.Isp * Ways.G0, part = Math.Min(left, s.Vacuum);
                time += 1.5 + s.Full * ve / s.Push * (1 - Math.Exp(-part / ve));
                left -= part; reached += part;
            }
            return time <= 0 ? double.NaN : time;
        }

        /// <summary>The pull of the world here, m/s2.</summary>
        public static double Pull(Vessel v) { double r = (v.CoMD - v.mainBody.position).magnitude; return v.mainBody.gravParameter / (r * r); }

        /// <summary>Seconds until the first of the burning engines runs dry as it burns now.</summary>
        public static double RunsDry(Vessel v)
        {
            double best = double.PositiveInfinity, dt = Mathf.Max(TimeWarp.fixedDeltaTime, 0.001f);
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleEngines e) || !e.EngineIgnited || e.flameout) continue;
                    foreach (Propellant pr in e.propellants)
                        if (!pr.ignoreForIsp && pr.currentRequirement > 1e-9) best = Math.Min(best, pr.totalResourceAvailable / (pr.currentRequirement / dt));
                }
            return best;
        }

        // ---------------------------------------------------------------- things that open and fold

        /// <summary>Solar panels, radiators and antennas put out, or folded in where they can be, and how many moved.</summary>
        public static int Unfold(Vessel v, bool open)
        {
            int n = 0;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleDeployablePart d)) continue;
                    try
                    {
                        if (open && d.deployState == ModuleDeployablePart.DeployState.RETRACTED && !p.ShieldedFromAirstream) { d.Extend(); n++; }
                        else if (!open && d.retractable && d.deployState == ModuleDeployablePart.DeployState.EXTENDED) { d.Retract(); n++; }
                    }
                    catch (Exception) { }
                }
            return n;
        }

        /// <summary>Throws the fairings off and tells how many.</summary>
        public static int DropFairings(Vessel v)
        {
            int n = 0;
            foreach (Part p in new List<Part>(v.parts))
                foreach (PartModule m in p.Modules)
                    if (m is ModuleProceduralFairing f && f.CanMove) { try { f.DeployFairing(); n++; } catch (Exception) { } }
            return n;
        }

        /// <summary>Landing legs and wheels down or up (each told by itself: the game's gear group often stands the other way round than the legs do).</summary>
        public static int Gear(Vessel v, bool down)
        {
            int n = 0;
            v.ActionGroups.SetGroup(KSPActionGroup.Gear, down);
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleWheelDeployment d) || d.fsm == null || !d.fsm.Started) continue;
                    d.ActionToggle(down ? KSPActionType.Activate : KSPActionType.Deactivate); n++;
                }
            return n;
        }

        public static bool GearDown(Vessel v)
        {
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (m is ModuleWheelDeployment d && d.fsm != null && d.fsm.Started && d.fsm.CurrentState != d.st_deployed) return false;
            return true;
        }

        /// <summary>Probe cores told to sleep while the game runs fast, so that months under way do not empty the batteries (as the player can set on each).</summary>
        public static void Sleep(Vessel v)
        {
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (m is ModuleCommand c && c.minimumCrew == 0) c.hibernateOnWarp = true;
        }

        /// <summary>Controlled from a part that looks another way than its engines push (a docking port on its side, the pod of a craft it was docked with): from one that looks along again.</summary>
        public static void Nose(Vessel v)
        {
            try
            {
                Vector3d push = Vector3d.zero;
                foreach (Part p in v.parts)
                    foreach (PartModule m in p.Modules)
                        if (m is ModuleEngines e && e.EngineIgnited && e.isEnabled && !e.flameout && e.thrustTransforms != null && !Stager.Dry(e))
                            foreach (Transform t in e.thrustTransforms) if (t != null) push -= (Vector3d)t.forward * e.maxThrust / e.thrustTransforms.Count;
                if (push.sqrMagnitude < 1e-6) return; push = push.normalized;
                if (Vector3d.Dot(push, v.ReferenceTransform.up) > 0.8) return;
                foreach (Part p in v.parts)
                {
                    ModuleCommand c = p.FindModuleImplementing<ModuleCommand>(); if (c == null || Vector3d.Dot(push, p.transform.up) < 0.9) continue;
                    p.SetReferenceTransform(p.transform); v.SetReferenceTransform(p); Say.Log("controlled from " + p.partInfo.title + " now: it looks the way the engines push"); return;
                }
            }
            catch (Exception x) { Say.Warn(x.Message); }
        }

        /// <summary>Lights the fuel cells that stand still, since what turns or drives on current needs them, and tells how many.</summary>
        public static int Power(Vessel v)
        {
            int n = 0;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (m is ModuleResourceConverter c && !c.IsActivated && c.outputList != null && c.outputList.Exists(r => r.ResourceName == "ElectricCharge")) { try { c.StartResourceConverter(); n++; } catch (Exception) { } }
            if (n > 0) Say.Log("fuel cells lit: " + n); return n;
        }

        public static double Amount(Vessel v, string resource)
        {
            double n = 0;
            foreach (Part p in v.parts) foreach (PartResource r in p.Resources) if (r.resourceName == resource && r.flowState) n += r.amount;
            return n;
        }
    }
}
