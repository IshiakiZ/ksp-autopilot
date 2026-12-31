using System;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// Down on the engines: from the path over the spot, the braking begun as late as is safe and ended over it, then straight down
    /// and onto the legs at a walking pace. Without a spot it stops the craft where it is and lets it down there.
    /// </summary>
    public sealed class Touchdown : Program
    {
        public override string Name => "Landing";

        readonly World at;
        public bool Aimed; public double Lat, Lon;
        /// <summary>When the path passes over the spot, as planned.</summary>
        public double Over = double.NaN;
        /// <summary>Through air thick enough to do the slowing: it falls tail first, and brakes once, late, on its whole speed.</summary>
        public bool Thick;
        /// <summary>Through air too thin for that (Duna's): it comes in fast and on a slant, and the braking ends over the spot at a height.</summary>
        public bool Thin;
        public double Soft = 1.4;
        /// <summary>The program over this one (an entry) sees to the warp.</summary>
        public bool Under;
        public Touchdown(World at) { this.at = at; }

        /// <summary>It is over the spot with its speed along the ground gone, and only comes down.</summary>
        public bool Straight => doing == Doing.Drop || doing == Doing.Down || doing == Doing.Settled;

        enum Doing { Coast, Brake, Drop, Down, Settled }
        Doing doing = Doing.Brake;
        bool begun, legs, slide; Track hills; double hillsAt = -100, long0;
        double hitFall, hitSide, foot, footAt = -10, held = 0, heldAt = double.NaN, settled = double.NaN, dry = double.NaN, ground, far = double.NaN, coasting = double.NaN;
        Vector3d toward;

        void Look(Vessel v, Vector3d up)
        {
            CelestialBody b = v.mainBody;
            Vector3d spot = (b.GetWorldSurfacePosition(Lat, Lon, ground) - b.position).normalized, flat = Vector3d.Exclude(up, spot);
            far = Math.Acos(Where.Clamp(Vector3d.Dot(up, spot), -1, 1)) * (b.Radius + ground);
            toward = flat.sqrMagnitude > 1e-14 ? flat.normalized : Vector3d.zero;
        }

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime();
            Vector3d up = Where.Up(v);
            if (!begun) Begin(p, v, now, up);
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            if (now - footAt > 2) { foot = Lowest(v); footAt = now; }
            double height = v.radarAltitude - foot, fall = -v.verticalSpeed, pull = Ship.Pull(v);
            Vector3d level = Vector3d.Exclude(up, v.srf_velocity); double side = level.magnitude;
            Ship.Engines(v, out double most, out _, out _, out int burning, out _);
            double acc = most / Math.Max(1e-6, v.totalMass), plan = Low(v, acc);
            if (Aimed) Look(v, up);

            if (v.LandedOrSplashed && doing != Doing.Settled) { p.Throttle(0); doing = Doing.Settled; settled = now; Say.Log("touches down at " + hitFall.ToString("F1") + " m/s, " + hitSide.ToString("F1") + " sideways"); }
            hitFall = fall; hitSide = side;
            if (doing != Doing.Settled && burning == 0)
            {
                if (double.IsNaN(dry)) { dry = now; Stager.Relight(v); }
                if (doing != Doing.Coast || now - dry > 3)
                {
                    Says = "Lighting an engine"; p.Point(v.srfSpeed > 0.5 ? -v.srf_velocity : up);
                    if (now - dry > 2 && KSP.UI.Screens.StageManager.CanSeparate && v.currentStage > 0 && Burn.EngineLeft(v)) { p.Stager.Fire("an engine for the landing"); dry = now; return; }
                    if (now - dry > 6) Fail("No engine with fuel left");
                    return;
                }
            }
            else dry = double.NaN;

            switch (doing)
            {
                case Doing.Coast:
                {
                    double r = (v.CoMD - v.mainBody.position).magnitude, orbital = Vector3d.Exclude(up, v.obt_velocity).magnitude, holds = Math.Max(0, pull - orbital * orbital / r);
                    if (burning > 0 && Weak(v, plan, 1.02)) return;
                    double usable = Math.Sqrt(Math.Max(0.01, Math.Pow(plan * 0.95, 2) - holds * holds)), along = Vector3d.Dot(level, toward), need = along > 0 ? along * along / (2 * 0.8 * usable) : 0;
                    bool low = false;
                    if (Thin && along > 1) { Stops(along, fall, 0.76 * plan, holds, out need, out double drop); low = fall > 0 && Math.Min(height, v.altitude - ground) - drop < 900; }
                    // (the braking point means something only once the spot is ahead and fairly near; till then the plan's own time)
                    bool closing = along > 0.5 * side && far < 0.40 * Math.PI * v.mainBody.Radius;
                    double spare = far - need, eta = closing ? spare / along : double.MaxValue, comes = Over - now, turn = p.TurnTime();
                    Says = closing ? "Braking in " + Say.Long(Math.Max(0, eta)) : !double.IsNaN(comes) ? "Over the spot in " + Say.Long(comes) : "On the way down";
                    p.Throttle(0); p.Point(-v.srf_velocity);
                    if (double.IsNaN(coasting)) coasting = now;
                    if (now - coasting > 2)
                    {
                        if (!closing && !double.IsNaN(comes) && comes > 420 + turn) Warp.To(Over - 320 - turn);
                        else if (closing && eta > 60 + turn) Warp.To(now + eta - 30 - turn);
                    }
                    if (closing && eta <= 2 || height < 1500 && fall > 0 || low || Thin && along < 0 && now - coasting > 5) { Warp.Stop(); doing = Doing.Brake; }
                    else if (along < 0 && far > 20000 && now - coasting > 30 && (double.IsNaN(comes) || comes < -120)) Fail("Went past the spot");
                    break;
                }

                case Doing.Brake:
                    if (Aimed)
                    {
                        if (Thin && v.srfSpeed > 60) SlantBrake(p, v, up, level, acc, plan, pull, height, fall);
                        else SpotBrake(p, v, up, level, acc, plan, pull, height, fall);
                        break;
                    }
                    if (side < 2) { p.Throttle(0); doing = Doing.Drop; break; }
                    // (far out yet, and nothing aimed at: braked once it is near enough for that to mean something)
                    { double stops = v.obt_speed * v.obt_speed / (2 * 0.6 * Math.Max(0.05, acc)), high = height - 3 * stops - 20000; if (fall > 0 && high > 0) { Says = "On the way down"; p.Throttle(0); p.Point(-v.srf_velocity); if (high / fall > 90 + p.TurnTime()) Warp.To(now + 0.5 * high / fall); break; } }
                    if (Weak(v, plan, 1.15)) return;
                    {
                        Says = "Braking, " + Say.Fast(side);
                        // the thrust tilted up just so far that it neither climbs nor sinks while it slows
                        double r = (v.CoMD - v.mainBody.position).magnitude, orbital = Vector3d.Exclude(up, v.obt_velocity).magnitude, weight = pull - orbital * orbital / r;
                        double sink = height > 4000 ? Math.Min(40, (height - 4000) / 150) : 0, sin = Where.Clamp((weight + 0.4 * (fall - sink)) / acc, -0.15, 0.85);
                        p.Point(-level.normalized * Math.Sqrt(1 - sin * sin) + up * sin);
                        p.Throttle(p.Off < 8 ? Where.Clamp(side / Math.Max(0.5, acc * 1.5), 0.1, 1) : 0);
                        if (height < 300 && fall > 5) doing = Doing.Down;
                    }
                    break;

                case Doing.Drop:
                {
                    Says = "Coming down, " + Say.Far(Math.Max(0, height)) + " up";
                    p.Throttle(0); p.Point(Upright(up, level, fall, v, Vector3d.zero, 0.08));
                    if (Weak(v, plan, 1.02)) return;
                    double net = Math.Max(0.1, plan - pull), stop = fall > 0 ? fall * fall / (2 * net) : 0, at = stop / 0.7 * 1.2 + fall + 20;
                    if (Thick && fall > 0) at = Math.Max(at, fall * (v.srfSpeed / net) * 0.6 / 0.7 * 1.2 + fall * 2.5 + 30);
                    if (!Under) Warp.Quick(height > at + Math.Max(600, fall * 25) ? 2 : 0);
                    if (height <= at) { if (!Under) Warp.Quick(0); Ship.Gear(v, true); legs = true; doing = Doing.Down; }
                    break;
                }

                case Doing.Down:
                {
                    Says = "Coming down, " + Say.Far(Math.Max(0, height)) + " up";
                    if (!Under) Warp.Quick(0);
                    if (!legs || !Ship.GearDown(v)) { Ship.Gear(v, true); legs = true; }
                    // (toward the spot no faster than it can shed again before it is down; a weak pull leaves little to lean on)
                    double sheds = 0.25 * pull * Math.Max(0, height - 12) / Math.Max(1.4, fall);
                    Vector3d drift = Aimed && height > 12 && far > 2 && far < 2000 ? toward * Math.Min(Math.Min(8, sheds), 0.12 * far) : Vector3d.zero;
                    p.Point(Upright(up, level, fall, v, drift, Where.Clamp(0.5 / Math.Max(0.1, Math.Max(pull, p.Throttled * acc)), 0.05, 0.25)));
                    // (still sliding over the ground just above it: held there a moment until it is not)
                    bool holds = height < 9 && side > 0.6 && held < 14; if (holds && !double.IsNaN(heldAt)) held += Math.Max(0, Math.Min(0.5, now - heldAt)); heldAt = now;
                    double soft = holds ? height < 2.5 ? 0 : 0.35 : Soft;
                    // Down a curve: at each height the fastest that seven tenths of the braking there is can still stop a few metres up.
                    const double share = 0.7, flare = 5;
                    double net = Math.Max(0.1, plan - pull), room = Math.Max(0, height - flare), allowed = Math.Sqrt(2 * share * net * room) + soft;
                    double falling = (Thick || Thin) && v.srfSpeed > 25 ? Math.Max(fall, v.srfSpeed) : fall;
                    double on = Where.Clamp((falling - 0.8 * allowed) / Math.Max(0.5, 0.2 * allowed), 0, 1), wants = pull + (room > 0 ? share * net * on : 0) + (falling - allowed) / 0.5;
                    p.Throttle(Where.Clamp(wants / Math.Max(0.1, acc * Math.Max(0.7, Vector3d.Dot(v.ReferenceTransform.up, up))), 0, 1));
                    break;
                }

                case Doing.Settled:
                    Says = "Down";
                    p.Throttle(0); p.Point(up);
                    if (!v.LandedOrSplashed) { doing = Doing.Down; break; }
                    if (now - settled > 3) Finish(v.latitude.ToString("F3") + ", " + v.longitude.ToString("F3") + (Aimed ? ", " + Say.Far(far) + " from the spot" : ""));
                    break;
            }
        }

        void Begin(Pilot p, Vessel v, double now, Vector3d up)
        {
            begun = true; p.Stager.On = !Under; foot = Lowest(v); footAt = now;
            double side = Vector3d.Exclude(up, v.srf_velocity).magnitude;
            doing = side > 20 && !Thick ? Doing.Brake : Doing.Drop;
            if (Thin) Thick = false;
            // (on the smallest worlds an orbit itself is slower than fifty metres a second: Gilly's was taken for a hover, and flown to the spot over 43 km)
            if (Aimed) { ground = SkyNow.GroundAt(at, Lat, Lon); Look(v, up); if (!Thick) doing = far > 3000 && side > Math.Min(50, 0.25 * Astro.Round(at.Mu, at.Radius)) ? Doing.Coast : Doing.Brake; }
        }

        /// <summary>The push for each tonne at the bottom of the way down, where the air is thickest and an engine made for a vacuum gives least; never more than now.</summary>
        double Low(Vessel v, double acc)
        {
            if (at.Air <= 0 || acc <= 0) return acc;
            double h = Aimed && ground > 0 ? ground : Math.Max(0, v.terrainAltitude);
            return Math.Min(acc, Ship.PushAt(v, FlightGlobals.getStaticPressure(h, v.mainBody) * PhysicsGlobals.KpaToAtmospheres) / Math.Max(1e-6, v.totalMass));
        }

        bool Weak(Vessel v, double plan, double by)
        {
            double h = Aimed && ground > 0 ? ground : Math.Max(0, v.terrainAltitude), g = at.Mu / Math.Pow(at.Radius + h, 2);
            if (plan >= g * by) return false;
            Fail("Its engines are too weak to land here"); return true;
        }

        /// <summary>The speed at which the last stretch to the spot is begun, m/s.</summary>
        const double Creep = 20;

        /// <summary>Braking with a spot to stop at: height held, speed shed along a curve that comes to nothing there, and whatever carries it off the line pushed against.</summary>
        void SpotBrake(Pilot p, Vessel v, Vector3d up, Vector3d level, double acc, double plan, double pull, double height, double fall)
        {
            if (Weak(v, plan, 1.15)) return;
            double side = level.magnitude, gentle = Math.Max(1.0, 0.35 * plan), before = Creep * Creep / (2 * 0.6 * gentle);
            if (far < 30 && side < Where.Clamp(35 / Math.Sqrt(2 * Math.Max(1, height) / Math.Max(0.05, pull)), 0.25, 1.5)) { p.Throttle(0); doing = Doing.Drop; return; }
            if (height < 300 && fall > 5) { doing = Doing.Down; return; }
            if (!slide && !Thin && far < before && side < 1.4 * Creep || far < 15) slide = true;
            double r = (v.CoMD - v.mainBody.position).magnitude, orbital = Vector3d.Exclude(up, v.obt_velocity).magnitude, weight = pull - orbital * orbital / r;
            double along = Vector3d.Dot(level, toward), sink = height > 3000 ? Math.Min(40, (height - 3000) / 120) : 0;
            if (!Thin && far > 60)
            {
                // (down as it brakes, so that it comes over the spot low: a fall from high up has to be braked too)
                double now = Planetarium.GetUniversalTime();
                if (now - hillsAt > 12)
                {
                    hillsAt = now; V3 here = at.Spot(v.latitude, v.longitude, now), there = at.Spot(Lat, Lon, now), n = V3.Cross(here, there); long0 = far;
                    hills = n.Size > 1e-9 ? new Track(at, (la, lo) => SkyNow.GroundAt(at, la, lo), here, n.Unit, far, x => now, Math.Max(20, far / 90), 1) : null;
                }
                double brakes = 0.8 * Math.Sqrt(Math.Max(0.01, Math.Pow(plan * 0.97, 2) - Math.Pow(Math.Max(0, 0.6 * weight), 2)));
                if (hills != null) sink = Where.Clamp(hills.Sinks(long0 - far, v.altitude - foot, Math.Max(along, 5), brakes, 420), -30, Math.Min(70, Math.Sqrt(0.7 * plan * Math.Max(0, height - 150))));
            }
            double lift = Where.Clamp(weight + 0.4 * (fall - sink), -0.2 * plan, 0.85 * plan), usable = Math.Sqrt(Math.Max(0.01, Math.Pow(plan * 0.97, 2) - lift * lift));
            Vector3d across = level - toward * along;
            if (slide)
            {
                // The last few hundred metres: a wanted speed toward the spot that shrinks with the way left, come to slowly enough for
                // the craft to lean as it goes. (Braked hard to the very end it had to turn faster than it can, and went round and
                // round the spot.) It sinks meanwhile: what it falls costs nothing.
                double down = height > 350 ? Math.Min(45, (height - 300) / 20) : 0; Vector3d go = toward * Math.Min(Creep, Math.Min(Math.Sqrt(1.2 * gentle * far), 0.12 * far)), by = (go - level) / 2.2;
                if (by.magnitude > gentle) by = by.normalized * gentle;
                Vector3d thrust = by + up * Where.Clamp(weight + 0.4 * (fall - down), 0.25 * weight, 0.85 * plan);
                Says = Say.Far(far) + " to the spot"; p.Point(thrust); p.Throttle(p.Off < 20 ? thrust.magnitude / acc : 0); return;
            }
            // (the speed still allowed so far out, if eight tenths of the braking is to bring it down to a creep near the spot)
            double brake = 0.8 * usable, room = Math.Max(0, far - (Thin ? 3 : before)), allowed = Math.Sqrt((Thin ? 0 : Creep * Creep) + 2 * brake * room);
            if (Thin) allowed = Math.Sqrt(brake * brake * 4 + 2 * brake * room) - brake * 2;
            double a = along > allowed ? (allowed - along) / 1.5 - (allowed > 1 ? brake : 0) : along > 25 ? (along > 0.97 * allowed ? -brake : 0) : Where.Clamp((Math.Min(allowed, 25) - along) / 2, -usable, Math.Min(2, usable));
            Vector3d wanted = toward * a - across / 2.5;
            if (wanted.magnitude > usable) wanted = wanted.normalized * usable;
            Vector3d push = wanted + up * lift;
            Says = "Braking, " + Say.Fast(side) + ", " + Say.Far(far) + " to go";
            if (push.magnitude < 0.03 * acc) { p.Throttle(0); p.Point(up * 0.3 - level.normalized); return; }
            p.Point(push);
            p.Throttle(p.Off < 10 ? push.magnitude / acc : 0);
        }

        /// <summary>Where a burn against the way it goes brings it all but to rest: how far over the ground, and how much height it uses, the pull bending the path meanwhile.</summary>
        static void Stops(double along, double sinking, double brake, double weight, out double over, out double drop)
        {
            over = drop = 0; const double dt = 0.5;
            for (int n = 0; n < 600; n++)
            {
                double speed = Math.Sqrt(along * along + sinking * sinking);
                if (speed < 10) break;
                double ax = -brake * along / speed, az = weight - brake * sinking / speed;
                over += along * dt + 0.5 * ax * dt * dt; drop += sinking * dt + 0.5 * az * dt * dt; along += ax * dt; sinking += az * dt;
            }
        }

        /// <summary>The fast part of that through thin air: against the flow, where the air holds the craft steady, leaning a little to stay on the line, the throttle set so that it ends over the spot.</summary>
        void SlantBrake(Pilot p, Vessel v, Vector3d up, Vector3d level, double acc, double plan, double pull, double height, double fall)
        {
            double r = (v.CoMD - v.mainBody.position).magnitude, orbital = Vector3d.Exclude(up, v.obt_velocity).magnitude, weight = Math.Max(0, pull - orbital * orbital / r), side = level.magnitude, along = Vector3d.Dot(level, toward);
            Vector3d across = level - toward * along, back = -v.srf_velocity.normalized, flow = -Where.AirSpeed(v).normalized;
            Stops(side, fall, 0.95 * plan, weight, out _, out double least);
            if (fall > 0 && height - least < 150) { doing = Doing.Down; return; }
            Stops(Math.Max(1, along), fall, 0.76 * plan, weight, out double reach, out double drop);
            double share = along > 1 ? 0.8 * reach / Math.Max(1, far - 15) : 1;
            if (fall > 0 && Math.Min(height, v.altitude - ground) - drop < 600) share = 1;
            share = Where.Clamp(share, 0.2, 1);
            Vector3d wanted = back * (share * acc) - across / 3;
            double cone = Where.Clamp(40 / Math.Max(0.05, v.dynamicPressurekPa), 8, 60), off = Vector3d.Angle(wanted, flow);
            Says = "Braking, " + Say.Fast(v.srfSpeed) + ", " + Say.Far(far) + " to go";
            p.Point(off > cone ? Where.Between(flow, wanted, cone / off) : wanted);
            // (some thrust even while it points a little wrong: the engine's swivel is most of the steering)
            p.Throttle(share * Where.Clamp((40 - p.Off) / 25, 0.3, 1));
        }

        /// <summary>Whether a craft on its way to a spot is within some seconds of having to brake for it.</summary>
        public static bool Near(Vessel v, World w, double lat, double lon, double acc, double lead)
        {
            CelestialBody b = v.mainBody; Vector3d up = Where.Up(v); double g = SkyNow.GroundAt(w, lat, lon);
            Vector3d spot = (b.GetWorldSurfacePosition(lat, lon, g) - b.position).normalized, flat = Vector3d.Exclude(up, spot);
            double far = Math.Acos(Where.Clamp(Vector3d.Dot(up, spot), -1, 1)) * (b.Radius + g);
            if (flat.sqrMagnitude < 1e-12 || acc <= 0) return true;
            double along = Vector3d.Dot(Vector3d.Exclude(up, v.srf_velocity), flat.normalized);
            if (along <= 1) return along < 0;
            return far - along * along / (2 * 0.8 * acc * 0.6) < along * lead;
        }

        /// <summary>Against the motion while it is fast; once nearly stopped upright, leaning gently toward the drift that is wanted.</summary>
        static Vector3d Upright(Vector3d up, Vector3d level, double fall, Vessel v, Vector3d drift, double by)
        {
            if (v.srfSpeed > 25 && fall > 5 && drift.sqrMagnitude < 1e-6) return -v.srf_velocity.normalized;
            Vector3d lean = (drift - level) * by;
            if (lean.magnitude > 0.35) lean = lean.normalized * 0.35;
            return (up + lean).normalized;
        }

        /// <summary>How far the lowest of its colliders reaches below the middle of its mass, straight down.</summary>
        public static double Lowest(Vessel v)
        {
            Vector3d down = -Where.Up(v); double low = 0.5;
            foreach (Part q in v.parts)
                foreach (Collider c in q.GetComponentsInChildren<Collider>())
                {
                    if (c == null || !c.enabled || c.isTrigger) continue;
                    Bounds b = c.bounds;
                    low = Math.Max(low, Vector3d.Dot((Vector3d)b.center - v.CoMD, down) + Math.Abs(down.x) * b.extents.x + Math.Abs(down.y) * b.extents.y + Math.Abs(down.z) * b.extents.z);
                }
            return Math.Min(low, 60);
        }

        public override void Ended(Pilot p, Vessel v) { if (!Under) Warp.Stop(); }
    }
}
