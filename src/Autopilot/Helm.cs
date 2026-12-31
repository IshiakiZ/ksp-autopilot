using System;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// The stick of a craft on its wings. It is told how the path should rise and which way it should go over the ground; it banks and pulls
    /// for that, and finds the stick for each turn from how the craft answered a moment ago: what the last stick did, and what else turned it.
    /// So it needs to know nothing of the craft but how strong its flaps, wheels and nozzles are, trims itself, and holds one that is not
    /// steady by itself.
    /// </summary>
    public sealed class Helm
    {
        // ---- what is asked for
        /// <summary>The path's rise over level, and its way over the ground as a heading, degrees; and how fast that way turns as planned (a circle flown), radians a second, right over 0.</summary>
        public double Climb, Course, Turns;
        /// <summary>Held instead of a path (on the ground): the nose over level and the bank, degrees, and how fast it turns to the right, radians a second. No pitch: the nose left where it is.</summary>
        public bool Still; public double Pitch = double.NaN, Bank, Yaw;
        /// <summary>Held instead of a path (coming down from space): the nose over the flow and the bank, degrees.</summary>
        public bool Holds; public double Nose, Tip;
        /// <summary>The most it may bank, pull (in its weight at home) and stand its nose over the flow, degrees; and the least; how eagerly the path is bent.</summary>
        public double MostBank = 40, MostPull = 2.5, Widest = 14, Least = -4, Eager = 0.5, Nods = 6;

        // ---- how it flies now, for the one who asks
        /// <summary>Nose over the flow, flow from the side, bank, degrees; the path's rise and heading; the lift it gives, along its own top, and the push over its drag, m/s2.</summary>
        public double Angle, Side, Banked, Rises, Heading, Lifts, Gains;
        /// <summary>The angle it goes for; the stick at its end for the nose, for how long, seconds.</summary>
        public double Goal = double.NaN, Full;
        /// <summary>How far it is from how it should lie, degrees.</summary>
        public double Off;
        public Wings Wings;

        Vector3 torque = Vector3.one, rate, stick, acted; int age = 1000; double lifted = double.NaN, angled = double.NaN, banks = double.NaN; bool begun;

        static double Wrap(double d) => World.Wrap(d);
        static double Cut(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;
        const double Deg = 180 / Math.PI;

        /// <summary>The way along the ground it looks, degrees from north to the east.</summary>
        public static double HeadingOf(Vessel v, Vector3d way) => Math.Atan2(Vector3d.Dot(way, Where.East(v)), Vector3d.Dot(way, Where.North(v))) * Deg;

        public void Fresh() { begun = false; Goal = banks = lifted = angled = double.NaN; stick = acted = Vector3.zero; }

        public void Fly(Vessel v, FlightCtrlState s)
        {
            float dt = Mathf.Clamp(TimeWarp.fixedDeltaTime, 0.01f, 0.1f); Transform t = v.ReferenceTransform;
            Vector3d nose = t.up, top = -t.forward, right = t.right, up = Where.Up(v), air = Where.AirSpeed(v), over = v.srf_velocity; double fast = Math.Max(1, air.magnitude), q = 0.0005 * v.atmDensity * fast * fast, mass = Math.Max(1e-6, v.totalMass);
            Vector3 w = Where.Turns(v), moi = v.MOI; Vector3d flow = air / fast;
            if (++age > 8) { torque = Pilot.TorqueOf(v); age = 0; }
            if (!begun) { begun = true; rate = w; stick = acted = last = new Vector3(s.pitch, s.roll, s.yaw); }

            Angle = Math.Atan2(-Vector3d.Dot(air, top), Vector3d.Dot(air, nose)) * Deg; Side = Math.Atan2(Vector3d.Dot(air, right), Vector3d.Dot(air, nose)) * Deg;
            double bank = Where.Bank(v); Banked = double.IsNaN(bank) ? 0 : bank; double pitch = Math.Asin(Cut(Vector3d.Dot(nose, up), -1, 1)) * Deg;
            double going = over.magnitude; Rises = going > 1 ? Math.Asin(Cut(Vector3d.Dot(over, up) / going, -1, 1)) * Deg : 0; Heading = HeadingOf(v, going > 3 ? over : nose);
            Vector3d felt = v.perturbation_immediate, lift = (top - flow * Vector3d.Dot(flow, top)).normalized;
            double soft = Math.Max(0.14, 3.0 * dt), k = dt / (soft + dt), has = Vector3d.Dot(felt, lift);
            lifted = double.IsNaN(lifted) ? has : lifted + k * (has - lifted); angled = double.IsNaN(angled) ? Angle : angled + k * (Angle - angled); Lifts = lifted;
            Gains += dt / (0.5 + dt) * (Vector3d.Dot(felt, flow) - Gains);

            double pitches, rolls, yaws, near = double.NaN, tips = double.NaN;      // (radians a second: nose up, right wing down, to the right)
            if (Still)
            {
                near = double.IsNaN(Pitch) ? 0 : Pitch - pitch; pitches = double.IsNaN(Pitch) ? 0 : Cut(near * 1.2, -Nods, Nods) / Deg;
                tips = Bank - Banked; rolls = Cut(tips * 1.5, -20, 20) / Deg; yaws = Yaw; Goal = Angle; banks = Banked;
            }
            else if (Holds)
            {
                double r = (v.CoMD - v.mainBody.position).magnitude, round = Vector3d.Exclude(up, v.obt_velocity).magnitude, speed = Math.Max(150, going), c = Banked / Deg, pull = (Ship.Pull(v) - round * round / r) * Math.Cos(Rises / Deg);
                if (double.IsNaN(Goal)) Goal = Angle; Goal += Cut(Nose - Goal, -5 * dt, 5 * dt); near = Wrap(Goal - Angle); pitches = 1.2 * near / Deg + (lifted - pull * Math.Cos(c)) / speed;
                if (double.IsNaN(banks)) banks = Banked; banks += Cut(Wrap(Tip - banks), -Law.Rolls * dt, Law.Rolls * dt); tips = Wrap(banks - Banked); rolls = Cut(tips * 1.2, -25, 25) / Deg; yaws = 0.8 * Side / Deg + pull * Math.Sin(c) / speed;
            }
            else
            {
                double g = Ship.Pull(v), r = (v.CoMD - v.mainBody.position).magnitude, round = Vector3d.Exclude(up, v.obt_velocity).magnitude, rise = Rises / Deg, level = Math.Cos(rise);
                double pull = g - round * round / r, home = PhysicsGlobals.GravitationalAcceleration, speed = Math.Max(20, going);
                double bends = Cut(Eager * (Climb - Rises) / Deg, -0.7 * home / speed, Math.Max(0.2, MostPull - 1) * home / speed), turns = Turns + Cut(0.8 * Eager * Wrap(Course - Heading) / Deg, -0.6, 0.6);
                double carry = pull * level + speed * bends, aside = speed * level * turns, most = MostPull * home, steep = Math.Tan(MostBank / Deg);
                aside = Cut(aside, -steep * Math.Max(carry, 0.3 * g), steep * Math.Max(carry, 0.3 * g)); double room = Math.Sqrt(Math.Max(0, most * most - carry * carry)); aside = Cut(aside, -room, room);
                double wants = Cut(Math.Atan2(aside, Math.Max(carry, 0.25 * g)) * Deg, -MostBank, MostBank);
                if (double.IsNaN(banks)) banks = Banked; banks += Cut(wants - banks, -25 * dt, 25 * dt);
                // the pull along its own top, at the bank it has: from what it gives now, and what a degree more would add
                double c = Banked / Deg, asked = carry * Math.Cos(c) + aside * Math.Sin(c), mach = Math.Max(0.02, v.mach);
                double adds = (Wings != null && Wings.Ready ? q * Math.Max(0.3 * Wings.Slope(mach, 2), Wings.Slope(mach, angled)) : 0) / mass + Math.Max(0, Gains) / Deg;
                double goal = adds * 6 > 0.3 ? angled + (asked - lifted) / adds : asked > lifted ? Widest : 0;
                goal = Cut(goal, Least, Widest); if (double.IsNaN(Goal)) Goal = Angle; Goal += Cut(goal - Goal, -14 * dt, 14 * dt);
                near = Goal - Angle; pitches = 1.8 * near / Deg + (asked - pull * level * Math.Cos(c)) / speed;
                tips = banks - Banked; rolls = Cut(tips * 1.4, -40, 40) / Deg;
                yaws = 0.9 * Side / Deg + pull * level * Math.Sin(c) / speed;
            }

            // (banked about the way it goes, not about its nose: with the nose high that is as much a turn to the side)
            if (!Still) { double nosed = Cut(Angle, -40, 40) / Deg; yaws += rolls * Math.Sin(nosed); rolls *= Math.Cos(nosed); }
            Off = Math.Max(Math.Abs(double.IsNaN(near) ? 0 : near), Math.Max(Math.Abs(double.IsNaN(tips) ? 0 : tips), Still ? 0 : Math.Abs(Side)));

            // each turn: how fast it can be made with what there is, then the stick for it, from the last one and what that did
            var want = new Vector3(-(float)pitches, -(float)rolls, -(float)yaws); var cmd = Vector3.zero; float slow = Mathf.Max(0.07f, 2.5f * dt), eager = Mathf.Min(4.5f, 0.32f / slow);
            float a = dt / (slow + dt), acts = dt / (0.045f + dt);
            for (int i = 0; i < 3; i++)
            {
                float can = Mathf.Max(torque[i] / Mathf.Max(moi[i], 1e-3f), 0.01f); double off = i == 0 ? near : i == 1 ? tips : double.NaN;
                if (!double.IsNaN(off)) { float cap = 0.8f * Mathf.Sqrt(2f * can * Mathf.Abs((float)(off / Deg))) + 0.02f; if (i == 0 && !Still) cap += Mathf.Abs((float)pitches) * 0.3f; want[i] = Mathf.Clamp(want[i], -cap, cap); }
                acted[i] += acts * (last[i] - acted[i]); stick[i] += a * (acted[i] - stick[i]);
                rate[i] += a * (w[i] - rate[i]); float grows = (w[i] - rate[i]) / slow, wanted = eager * (want[i] - w[i]);
                cmd[i] = Mathf.Clamp(stick[i] - (wanted - grows) / can, -1f, 1f);
            }
            if (Still && double.IsNaN(Pitch)) cmd.x = 0f;
            last = cmd; s.pitch = cmd.x; s.roll = cmd.y; s.yaw = cmd.z;
            Full = Mathf.Abs(cmd.x) > 0.97f ? Full + dt : 0;
        }
        Vector3 last;
        /// <summary>The stick as it stands: nose, bank, turn.</summary>
        public Vector3 Stick => last;
        /// <summary>How strong the craft turns itself, radians a second each second for a full stick.</summary>
        public Vector3 Strength(Vessel v) => new Vector3(torque.x / Mathf.Max(v.MOI.x, 1e-3f), torque.y / Mathf.Max(v.MOI.y, 1e-3f), torque.z / Mathf.Max(v.MOI.z, 1e-3f));
    }
}
