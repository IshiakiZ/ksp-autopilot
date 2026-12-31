using System;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// From one place on a world without air to another in one leap: off the ground, then onto the arc that costs least going up and coming
    /// down again and clears the hills between. The landing after it is flown like any other (Land.cs).
    /// </summary>
    public sealed class Hop : Program
    {
        public override string Name => "Taking off";
        readonly World at; readonly double lat, lon; readonly Arc arc;
        /// <summary>When it comes over the spot.</summary>
        public double Over { get; private set; } = double.NaN;
        double since, ground, dry = double.NaN, most = double.MaxValue; bool begun, going; int fired;

        public Hop(World at, double lat, double lon, Arc arc) { this.at = at; this.lat = lat; this.lon = lon; this.arc = arc; }

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime(); Vector3d up = Where.Up(v); if (!begun) { begun = true; since = now; ground = v.altitude; p.Stager.On = false; Ship.Unfold(v, false); }
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            Ship.Engines(v, out double push, out _, out _, out int burning, out _); double acc = push / Math.Max(1e-6, v.totalMass), pull = Ship.Pull(v);
            if (burning == 0)
            {
                p.Throttle(0.2); Says = "Lighting the engines"; if (going) { if (double.IsNaN(dry)) dry = now; if (now - dry < 0.3) return; }
                if (now - since > 1.2) { since = now; if (fired == 0 && Stager.Relight(v) > 0) { } else if (KSP.UI.Screens.StageManager.CanSeparate && v.currentStage > 0 && Burn.EngineLeft(v)) p.Stager.Fire("take-off"); else if (fired > 1) { Fail("No engine lit"); return; } if (++fired > 5) { Fail("No engine lit"); return; } } return;
            }
            dry = double.NaN; if (acc < 1.08 * pull) { Fail("Too heavy for its engines"); return; }
            double rose = v.altitude - ground;
            if (!going)
            {
                Says = "Climbing, " + Say.Far(Math.Max(0, rose)) + " up"; p.Point(up); p.Throttle(Math.Min(1, Math.Max(2.2 * pull, pull + 3) / acc));
                if (rose > 30 && v.verticalSpeed > 3 || rose > 90) { going = true; Over = now + arc.Time; } else if (now - Began > 40 && rose < 3) Fail("Can't get off the ground"); return;
            }
            if (v.LandedOrSplashed) { Fail("Came back down"); return; }
            V3 r = SkyNow.Still(v.CoMD - v.mainBody.position), u = SkyNow.Still(v.obt_velocity), spot = Leap.Spot(at, lat, lon, at.Radius + SkyNow.GroundAt(at, lat, lon) + arc.High, Over);
            if (!Leap.Steer(at, r, u, now, spot, Over, acc, out V3 aim, out double left)) { Fail("Couldn't find a way there"); return; } Vector3d nose = SkyNow.Real(aim).normalized;
            // (never into the ground: while it is low the nose is held up enough to go on climbing)
            double over = v.radarAltitude, climbs = Vector3d.Dot(nose, up), least = over < 250 && v.verticalSpeed < 12 ? Math.Min(0.92, 1.15 * pull / acc) : -1; if (climbs < least) { Vector3d flat = Vector3d.Exclude(up, nose).normalized; nose = flat * Math.Sqrt(1 - least * least) + up * least; }
            Says = "Climbing, " + Say.Fast(left) + " to go"; p.Point(p.Nose(nose)); most = Math.Min(most, left);
            p.Throttle(p.Off < 25 || over < 250 ? Where.Clamp(left / Math.Max(0.1, acc) / 0.8, 0.03, 1) * (left < 6 && p.Off > 8 ? 0.1 : 1) : 0.05);
            if (left < 0.25 || left < 4 && left > most + 0.4) { p.Throttle(0); Finish("off by " + left.ToString("F2") + " m/s, there in " + Say.Long(Over - now)); }
        }
    }
}
