using System;
using System.Collections.Generic;
using ModuleWheels;

namespace AutopilotMod
{
    /// <summary>
    /// The brakes on a craft's wheels, let on no harder than asked for. (All that the game's can do is two to three times a craft's weight,
    /// and its key lets them on in full: a plane whose wheels stand near its middle goes over on its nose.)
    /// </summary>
    public sealed class WheelBrakes
    {
        readonly List<ModuleWheelBrakes> on = new List<ModuleWheelBrakes>(); int parts = -1; double share = 0.12, slows, was; bool holds;
        static double Cut(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;

        /// <summary>What it goes over its foremost wheels at, m/s2: how far they stand before its middle, how high that is over the ground, and how steep the ground falls ahead (metres for each one along).</summary>
        public static double Tips(Vessel v, double before, double tall, double falls = 0) => Ship.Pull(v) * Math.Max(0.12, before / Math.Max(0.3, tall) - Math.Max(0, falls));

        /// <summary>So many metres a second slower each second at the most; dips: how far its nose is down already, 1 as far as it may.</summary>
        public void Press(Vessel v, double most, double dips = 0)
        {
            double dt = Math.Max(0.005, TimeWarp.fixedDeltaTime), going = v.srfSpeed; Find(v);
            if (!holds || !v.ActionGroups[KSPActionGroup.Brakes]) { holds = true; slows = 0; was = going; share = Math.Min(share, 0.3); v.ActionGroups.SetGroup(KSPActionGroup.Brakes, true); }
            slows += ((was - going) / dt - slows) * Math.Min(1, dt / 0.15); was = going; most = Math.Max(0.1, most);
            double can = Math.Min((most - slows) / most, 1 - dips); share = Cut(share + dt * (can > 0 ? 1.0 : 5.0) * can, 0, 1); Set(share);
        }
        /// <summary>As hard as they go: it stands, or nearly.</summary>
        public void Full(Vessel v) { Find(v); holds = false; if (!v.ActionGroups[KSPActionGroup.Brakes]) v.ActionGroups.SetGroup(KSPActionGroup.Brakes, true); Set(1); }
        public void Off(Vessel v) { holds = false; if (v.ActionGroups[KSPActionGroup.Brakes]) v.ActionGroups.SetGroup(KSPActionGroup.Brakes, false); }

        void Find(Vessel v) { if (parts == v.parts.Count) return; parts = v.parts.Count; on.Clear(); foreach (Part q in v.parts) foreach (PartModule m in q.Modules) if (m is ModuleWheelBrakes b) on.Add(b); }
        void Set(double to) { foreach (ModuleWheelBrakes b in on) if (b != null) b.brakeInput = (float)to; }
    }

    /// <summary>
    /// The grip of its tyres at a touchdown. The game's hold two to three times what they carry, and wheels that come down standing still are
    /// at the ground's speed within a sixth of a second: that threw the nose of a stock Seahawk down at fifty degrees a second, onto a nose
    /// wheel that went through the runway. So each wheel's grip is let go of until it runs as fast as the ground goes by, and then the game's
    /// own again. (As a player can by a wheel's Friction Control; a wheel where that is set by hand is left alone. Nothing of it is saved.)
    /// </summary>
    public sealed class Grip
    {
        const double Low = 0.08;
        sealed class Tyre { public ModuleWheelBase Wheel; public double Share = 1; }
        readonly List<Tyre> all = new List<Tyre>(); int parts = -1; bool eased;

        /// <summary>From just before the touchdown until it has slowed down: asked for every step.</summary>
        public void Ease(Vessel v)
        {
            double dt = Math.Max(0.005, TimeWarp.fixedDeltaTime), going = v.srfSpeed; eased = true;
            if (parts != v.parts.Count) { Back(); eased = true; parts = v.parts.Count; all.Clear(); foreach (Part q in v.parts) foreach (PartModule m in q.Modules) if (m is ModuleWheelBase w && w.wheelType != WheelType.LEG && w.autoFriction) all.Add(new Tyre { Wheel = w }); }
            foreach (Tyre t in all)
            {
                ModuleWheelBase w = t.Wheel; if (w == null || w.Wheel == null || w.Wheel.currentState == null) continue; double rim = Math.Abs(w.Wheel.currentState.angularVelocity) * w.radius;
                t.Share = going < 8 || rim > 0.9 * going && w.isGrounded ? Math.Min(1, t.Share + 2.0 * dt) : rim < 0.8 * going || !w.isGrounded ? Low : t.Share; Set(w, t.Share);
            }
        }
        public void Back() { if (!eased) return; eased = false; foreach (Tyre t in all) if (t.Wheel != null) { t.Share = 1; Set(t.Wheel, 1); } }

        static void Set(ModuleWheelBase w, double share)
        {
            if (w.Wheel == null || w.Wheel.tireFriction == null || !w.autoFriction) return; w.UpdateFriction(); if (share >= 1) return;
            var s = w.Wheel.tireFriction.settings; s.adherent.y *= (float)share; s.peak.y *= (float)share; s.limit.y *= (float)share;
        }
    }
}
