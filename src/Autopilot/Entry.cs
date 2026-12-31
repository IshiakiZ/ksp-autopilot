using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// Down through air: what stays behind let go, the shield held into the flow, the parachutes opened the moment they can bear it,
    /// and the engine for the rest where parachutes alone would strike too hard, or there are none.
    /// </summary>
    public sealed class Entry : Program
    {
        public override string Name => "Landing";
        readonly World at;
        /// <summary>A spot the burn out of orbit was aimed at: the fall must then go as it was worked out, so nothing is opened high up.</summary>
        public bool Aimed; public double Lat, Lon;
        /// <summary>Air too thin to slow it: the engine brakes it to a stop over the spot, and the parachutes open for the last of it, straight down.</summary>
        public bool Powered;
        /// <summary>Whether the parts staged before the parachutes are let go before the air (a capsule's engine; a lander on legs keeps its own).</summary>
        public bool Drops;
        /// <summary>Only through the air and out again, to be slowed by it.</summary>
        public bool Through;
        public Entry(World at, Vessel v, bool last) { this.at = at; Drops = Sheds(v, at, last); }

        enum Doing { Coast, Fall, Slow, Engine, Settled }
        Doing doing = Doing.Coast;
        bool begun, dropped, square, engines = true, quick, folded, braked;
        double turned = double.NaN, staged = -100, settled = double.NaN, most, last, hit = double.NaN, first;
        int chutes;
        Touchdown down;

        static List<ModuleParachute> Chutes(Vessel v)
        {
            var all = new List<ModuleParachute>();
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleParachute c) all.Add(c);
            return all;
        }

        /// <summary>
        /// Whether it comes down as a capsule, the rest let go before the air: at the last stop of its trip, in air thick enough for
        /// parachutes, when it was built with something to part it before they open. (With a stop still to come it keeps its engine.)
        /// </summary>
        public static bool Sheds(Vessel v, World at, bool last)
        {
            if (!last || at.Pressure < 0.25) return false;
            int chute = -1; foreach (ModuleParachute c in Chutes(v)) chute = Math.Max(chute, c.part.inverseStage);
            if (chute < 0) return false;
            foreach (Part p in v.parts) { ModuleDecouplerBase d = p.FindModuleImplementing<ModuleDecouplerBase>(); if (d != null && d.stagingEnabled && !d.isDecoupled && p.inverseStage > chute && p.inverseStage < v.currentStage) return true; }
            return false;
        }

        public static bool Engine(Vessel v)
        {
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (m is ModuleEngines e && e.isEnabled && !e.flameout && !e.throttleLocked && e.maxThrust > 0 && !Stager.Dry(e)) return true;
            return false;
        }

        /// <summary>What every engine that could be used gives for each tonne, here, and at the ground under it where the air is thickest.</summary>
        public static double Can(Vessel v, bool low)
        {
            double here = v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres, a = Ship.PushAt(v, here, true) / Math.Max(1e-6, v.totalMass);
            if (!low || !v.mainBody.atmosphere) return a;
            double g = FlightGlobals.getStaticPressure(Math.Max(0, v.terrainAltitude), v.mainBody) * PhysicsGlobals.KpaToAtmospheres;
            return Math.Min(a, Ship.PushAt(v, g, true) / Math.Max(1e-6, v.totalMass));
        }

        static void Light(Vessel v)
        {
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleEngines e && e.isEnabled && !e.EngineIgnited && !e.throttleLocked && e.maxThrust > 0) e.Activate();
        }

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime(), speed = v.srfSpeed;
            if (!begun)
            {
                begun = true; first = now; p.Stager.On = false; chutes = Chutes(v).Count;
                // (in thin air the game's usual setting keeps parachutes packed until the last few kilometres: turned down, as a player would in the hangar)
                if (at.Pressure < 0.25) foreach (ModuleParachute c in Chutes(v)) if (c.deploymentState == ModuleParachute.deploymentStates.STOWED && c.minAirPressureToOpen > 0.0105f) c.minAirPressureToOpen = 0.01f;
            }
            if (v.geeForce > most && v.staticPressurekPa > 0) most = v.geeForce;
            if (!v.LandedOrSplashed) last = speed;
            if (v.LandedOrSplashed && doing != Doing.Settled) { doing = Doing.Settled; settled = now; hit = last; Stop(); down = null; p.Throttle(0); }

            switch (doing)
            {
                case Doing.Coast:
                {
                    double into = Into(v, now);
                    if (double.IsNaN(into)) { Fail("It isn't coming down anymore"); return; }
                    Says = "Into the air in " + Say.Long(Math.Max(0, into));
                    p.Throttle(0);
                    if (into < 120 && !folded) { folded = true; Ship.Unfold(v, false); }
                    if (!Through) LetGo(p, v, now, into); else dropped = true;
                    if (v.IsControllable && !square) p.Point(-v.srf_velocity);
                    if (dropped || !Aimed) if (into > 60 && now - first > 2 && now - staged > 3) Warp.To(now + into - (folded || into < 150 ? 25 : 90));
                    if (v.altitude < at.Air) { doing = Doing.Fall; Stop(); }
                    break;
                }

                case Doing.Fall:
                {
                    if (!Through) LetGo(p, v, now, 0);
#if DEV
                    Compare(v, now);
#endif
                    if (v.IsControllable) p.Point(-Where.AirSpeed(v));
                    p.Throttle(0);
                    int open = Through ? 0 : Open(v);
                    Says = open > 0 ? "Under parachutes, " + Say.Far(v.radarAltitude) + " up" : (Through ? "Slowing in the air, " : "Coming down, ") + Say.Far(v.altitude) + " up";
                    if (!braked && speed < 700 && !Through) { braked = true; v.ActionGroups.SetGroup(KSPActionGroup.Brakes, true); }
                    bool calm = AirTable.Calm(v.dynamicPressurekPa, v.geeForce * PhysicsGlobals.GravitationalAcceleration) && v.radarAltitude > 3000;
                    Fast(calm || open > 0 && AllOpen(v) && v.radarAltitude > 400);
                    if (Through) { if (v.altitude > at.Air && v.verticalSpeed > 0) { Stop(); Finish("out of the air again"); } return; }

                    // The engine: when there are no parachutes, when they are not enough, when it is too fast for them with the ground
                    // coming up (thin air), and last of all whenever the ground is nearer than it takes to stop.
                    if (!engines || !Engine(v)) break;
                    double pull = Ship.Pull(v);
                    if (Powered && Touchdown.Near(v, at, Lat, Lon, Can(v, false), 40)) { Fast(false); Light(v); down = new Touchdown(at) { Under = true, Thin = true, Aimed = true, Lat = Lat, Lon = Lon }; doing = Doing.Engine; break; }
                    double net = Can(v, true) - pull, sink = -v.verticalSpeed, room = v.radarAltitude - 10; bool none = chutes == 0;
                    bool weak = open > 0 && AllOpen(v) && v.radarAltitude < 1500 && sink > 6, alone = none && v.verticalSpeed < -1 && (speed < 400 || v.radarAltitude < 8000), must = false, slow = false;
                    if (net > 0.5 && sink > 20)
                    {
                        double ground = (-sink + Math.Sqrt(sink * sink + 2 * pull * Math.Max(0, room))) / pull, stop = speed / net; bool waits = open == 0 && Waiting(v);
                        slow = waits && ground < Math.Max(0, speed - 220) / net * 1.2 + 12;
                        if (open > 0) must = room / sink < stop * 1.5 + 3; else if (!waits) must = ground < stop * 1.8 + 5;
                    }
                    if (weak || alone || must && !slow) { Fast(false); Light(v); down = new Touchdown(at) { Under = true, Thick = true, Aimed = Aimed && none, Lat = Lat, Lon = Lon }; doing = Doing.Engine; }
                    else if (slow) { Fast(false); Light(v); doing = Doing.Slow; }
                    break;
                }

                case Doing.Slow:
                {
                    int open = Open(v);
                    Says = "Slowing for the parachutes, " + Say.Fast(speed);
                    p.Point(-v.srf_velocity); p.Throttle(p.Off < 20 ? 1 : 0);
                    if (open > 0 || !Waiting(v) || speed < 60 || !Engine(v)) { p.Throttle(0); doing = Doing.Fall; }
                    break;
                }

                case Doing.Engine:
                    Open(v); down.Fly(p, v); Says = down.Says;
                    if (down.Done && down.Failed) { Say.Log("the engine's part ended: " + down.Why); down = null; engines = false; p.Throttle(0); doing = Doing.Fall; }
                    break;

                case Doing.Settled:
                    Says = "Down"; p.Throttle(0); p.PointNowhere();
                    if (!v.LandedOrSplashed) { doing = Doing.Fall; break; }
                    if (now - settled > 3)
                    {
                        double far = Aimed ? at.Apart(v.latitude, v.longitude, Lat, Lon) : 0;
                        Finish(v.latitude.ToString("F3") + ", " + v.longitude.ToString("F3") + (Aimed ? ", " + Say.Far(far) + " from the spot" : "") + ", at " + Say.Fast(hit) + ", " + most.ToString("F1") + " g at most");
                    }
                    break;
            }
        }

#if DEV
        string Gust(Vessel v)
        {
            Vector3d w = Where.Wind(v); airs.Wind(v.altitude, out double e, out double n);
            return ", wind " + Vector3d.Dot(w, Where.East(v)).ToString("F1") + " east " + Vector3d.Dot(w, Where.North(v)).ToString("F1") + " north, paper " + e.ToString("F1") + " " + n.ToString("F1") + ", chutes at " + drags.Chute.ToString("F0") + " m sink " + drags.Sinks(airs.Density(100), 9.8, drags.Mass).ToString("F1") + " m/s, " + v.srfSpeed.ToString("F1") + " now";
        }
        AirTable airs; DragTable drags; double told; int lines;
        /// <summary>(What the air really does to it beside what the paper has: a line every two seconds.)</summary>
        void Compare(Vessel v, double now)
        {
            if (now - told < 2) return; told = now;
            if (airs == null) airs = FallNow.AirOver(v.mainBody);
            if (++lines % 8 == 1)
            {
                // (where it comes down by the paper from here: how far that moves on the way says where the paper is wrong)
                drags = FallNow.DragOf(v, false); V3 r = SkyNow.Still(v.CoMD - v.mainBody.position), u = SkyNow.Still(v.obt_velocity); double t = Planetarium.GetUniversalTime();
                double under = Aimed ? SkyNow.GroundAt(at, Lat, Lon) : 0; var way = new List<double[]>(); Fall.Through(at, airs, drags, r, u, t, under, way); bool blows = FallNow.Blow(at, airs, way); Fallen f = Fall.Through(at, airs, drags, r, u, t, under); if (f != null) Say.Log("air: from " + (v.altitude / 1000).ToString("F1") + " km on paper down at " + f.Lat.ToString("F4") + ", " + f.Lon.ToString("F4") + (Aimed ? ", " + Say.Far(at.Apart(f.Lat, f.Lon, Lat, Lon)) + " from the spot" : "") + ", shield " + drags.Shield.ToString("F3") + " t, now over " + v.latitude.ToString("F4") + ", " + v.longitude.ToString("F4") + (blows ? Gust(v) : ""));
            }
            double h = v.altitude, speed = Where.AirSpeed(v).magnitude; airs.At(h, SkyNow.Still(v.CoMD - v.mainBody.position), now, out double thin, out double snd); double felt = v.geeForce_immediate * PhysicsGlobals.GravitationalAcceleration;
            Say.Log("air " + (h / 1000).ToString("F1") + " km " + speed.ToString("F0") + " m/s mach " + v.mach.ToString("F2") + " (" + (speed / snd).ToString("F2") + ") | density " + v.atmDensity.ToString("E3") + " / paper " + (v.atmDensity / thin).ToString("F3") + " | felt " + felt.ToString("F2") + " / paper " + (felt / (drags.Force(v.atmDensity, speed, snd) / v.totalMass)).ToString("F3") + " | mass " + v.totalMass.ToString("F3") + " / " + drags.Mass.ToString("F3") + " | off " + Vector3d.Angle(v.ReferenceTransform.up, -Where.AirSpeed(v)).ToString("F1") + " | parts " + v.parts.Count + " / " + drags.Parts);
        }
#endif

        /// <summary>A capsule's engine and tanks let go before the air is thick: stage by stage until the parachutes would be next.</summary>
        void LetGo(Pilot p, Vessel v, double now, double into)
        {
            if (dropped) return;
            if (!Drops) { dropped = true; return; }
            if (Aimed && v.altitude > at.Air)
            {
                // (across its way, so that the push of the parting carries it a few hundred metres aside and not kilometres along)
                p.Point(SkyNow.Real(SkyNow.PathOf(v).H)); square = true;
                if (double.IsNaN(turned)) turned = now;
                // (a parting gives a metre a second or more; four degrees off, a tenth of that goes along the way, and a tenth is a kilometre and a half on the ground)
                bool still = now - turned < 45 ? p.Off < 0.8 && Where.Turns(v).magnitude < 0.008 : p.Off < 4 && Where.Turns(v).magnitude < 0.03;
                if (!still && now - turned < 60 && into > 40) return;
            }
            else if (into > 45) return;
            if (now - staged < 1.5 || Warp.On) return;
            int chute = -1;
            foreach (ModuleParachute c in Chutes(v)) chute = Math.Max(chute, c.part.inverseStage);
            if (chute < 0 || v.currentStage - 1 <= chute) { dropped = true; square = false; return; }
            p.Stager.Fire("before the air"); staged = now;
        }

        int Open(Vessel v)
        {
            int open = 0; double air = v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres;
            foreach (ModuleParachute c in Chutes(v))
            {
                if (c.deploymentState == ModuleParachute.deploymentStates.SEMIDEPLOYED || c.deploymentState == ModuleParachute.deploymentStates.DEPLOYED) { open++; continue; }
                if (c.deploymentState != ModuleParachute.deploymentStates.STOWED) continue;
                if (Aimed && v.radarAltitude > 3500) continue;
                if (Powered && engines && (down == null || !down.Straight) && Engine(v)) continue;
                if (c.deploymentSafeState == ModuleParachute.deploymentSafeStates.SAFE && air >= c.minAirPressureToOpen && v.verticalSpeed < 0) c.Deploy();
            }
            return open;
        }

        static bool AllOpen(Vessel v) { bool any = false; foreach (ModuleParachute c in Chutes(v)) { if (c.deploymentState == ModuleParachute.deploymentStates.DEPLOYED) any = true; else if (c.deploymentState != ModuleParachute.deploymentStates.CUT) return false; } return any; }
        static bool Waiting(Vessel v) => Chutes(v).Exists(c => c.deploymentState == ModuleParachute.deploymentStates.STOWED && c.deploymentSafeState != ModuleParachute.deploymentSafeStates.SAFE);

        /// <summary>Seconds until it comes down into the air; not a number where it does not.</summary>
        double Into(Vessel v, double now) { if (v.altitude <= at.Air) return 0; double t = SkyNow.PathOf(v).WhenAt(at.Radius + at.Air, false, now); return double.IsNaN(t) ? double.NaN : t - now; }

        void Fast(bool on) { if (!on && !quick) return; Warp.Quick(on ? 2 : 0); quick = on; }
        void Stop() { Warp.Stop(); quick = false; }
        public override void Ended(Pilot p, Vessel v) => Stop();
    }
}
