using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// Down from space onto a strip, on wings: nose high into the air, banked to one side and the other so that it comes out over the
    /// strip, which is worked out again every few seconds from where it is and how fast; then flown in and landed like any plane (Flight.cs).
    /// </summary>
    public sealed class Return : Program
    {
        public override string Name => flight != null ? flight.Name : "Re-entry";
        readonly World at; readonly double lat, lon; readonly string place;
        Flight flight; readonly Helm helm = new Helm(); Law law; AirTable sky; Wings wings;
        double share = Law.Share, stretch, energy, thought = -100, since, told, hot; int side; bool begun, held, folded; Soared paper; Task<Found> thinking;
        sealed class Found { public double Share, Stretch; public Soared How; }
        const double Deg = 180 / Math.PI;

        public Return(World at, double lat, double lon, string place) { this.at = at; this.lat = lat; this.lon = lon; this.place = place; }
        /// <summary>It stands on its wheels; and how far from where it was to go.</summary>
        public bool Down => flight != null && flight.Down;

        /// <summary>
        /// The height it comes out at, over the sea, with what its speed is worth: enough for the way in to the strip from over it, whichever
        /// way it then goes (round onto the line at one end or the other, and down), as steeply as it really glides, in turns more so.
        /// </summary>
        public static double Energy(World at, WingTable w, AirTable sky, Strip strip, double ground)
        {
            double pull = at.Mu / Math.Pow(at.Radius + ground, 2), weight = w.Mass * pull, near = 1.22 * w.Slowest(weight, Math.Max(1e-6, sky.Density(ground)), sky.Sound(ground), 10.5, true); return Math.Max(ground + 3500, Soaring.Comes(w, sky, weight, pull, ground, near, 16, strip != null ? strip.Long : 1500));
        }

        public override void Fly(Pilot p, Vessel v)
        {
            double now = Planetarium.GetUniversalTime(), g = Ship.Pull(v), high = v.altitude, fast = v.srfSpeed;
            if (flight != null) { flight.Fly(p, v); Says = flight.Says; if (flight.Done) { if (flight.Failed) Fail(flight.Why); else Finish(flight.Why); } return; }
            if (!begun) { begun = true; since = now; p.Stager.On = false; sky = FallNow.AirOver(v.mainBody); wings = Wings.Of(v); law = new Law(wings); Strip near = Fields.Near(at, lat, lon, 16000); energy = Energy(at, wings, sky, near, near != null ? near.High0 : Math.Max(0, SkyNow.GroundAt(at, lat, lon))); Say.Log("glides home: " + wings.Mass.ToString("F1") + " t, nose at " + law.Angle(8, 0.5, 0).ToString("F0") + " over the flow at first, best glide " + wings.Glide(0.5, out double b).ToString("F1") + " at " + b.ToString("F0") + "; comes out " + Say.Far(energy) + " up"); }
            if (!v.IsControllable) { Fail("No control of the craft"); return; }
            if (v.LandedOrSplashed) { Fail("Came down short"); return; }
            if (high + fast * fast / (2 * g) < energy || high < 2500) { Out(p, v); return; }
            p.Throttle(0); Vector3d up = Where.Up(v); double press = Where.Press(v), mach = Math.Max(0.02, v.mach); bool air = high < at.Air;
            Heat(v);
            if (!air)
            {
                // (still in space: nose up over the way it goes, wings level, long before the air is there)
                if (held) { held = false; p.Wing(null); }
                double into = SkyNow.PathOf(v).WhenAt(at.Radius + at.Air, false, now), wait = into - now; if (double.IsNaN(into) || SkyNow.PathOf(v).PeR > at.Radius + at.Air) { Fail("It isn't coming down"); return; }
                if (!folded) { folded = true; Ship.Unfold(v, false); Ship.Gear(v, false); }
                Vector3d on = v.srf_velocity.normalized, top = Vector3d.Exclude(on, up).normalized; double a = law.Angle(8, 0.02, 0) / Deg; p.Point(on * Math.Cos(a) + top * Math.Sin(a)); p.RollFrom = -(Vector3d)v.ReferenceTransform.forward; p.RollTo = top;
                Says = "Into the air in " + Say.Long(Math.Max(0, wait)); if (p.Off < 6 && now - since > 3 && wait > 60) Warp.To(into - 25); return;
            }
            if (!held) { held = true; Warp.Stop(); helm.Holds = true; p.RollFrom = p.RollTo = null; p.Wing(helm); helm.Wings = wings; }
            // where the place lies from the way it goes, and the bank for that
            double head = Helm.HeadingOf(v, v.srf_velocity), to = Strip.Toward(at.Radius, v.latitude, v.longitude, lat, lon, out double far), off = World.Wrap(to - head), bank = Law.Bank(share, v.verticalSpeed, high, off, mach, ref side);
            helm.Tip = bank; helm.Nose = law.Angle(mach, press, stretch); Think(v, now);
            Says = Say.Far(far) + " to go"; bool easy = press < 6 && v.geeForce < 2.2 && Math.Abs(bank - helm.Banked) < 25 && helm.Off < 12; Warp.Quick(easy ? 2 : 0);
#if DEV
            if (now - told > 1) { told = now; Trace(v, now, far, off, bank); }
#endif
        }

        /// <summary>How it goes on from here, flown on paper: every few seconds, beside the game.</summary>
        void Think(Vessel v, double now)
        {
            if (thinking != null)
            {
                if (!thinking.IsCompleted) return; Task<Found> t = thinking; thinking = null;
                if (t.IsFaulted) Say.Warn(t.Exception.ToString()); else if (t.Result?.How != null) { share = t.Result.Share; stretch = t.Result.Stretch; paper = t.Result.How; }
            }
            if (now - thought < 2.5) return; thought = now;
            V3 r = SkyNow.Still(v.CoMD - v.mainBody.position), u = SkyNow.Still(v.obt_velocity); double b = helm.Banked, s = share, st = stretch; int way = side; Law l = law;
            thinking = Task.Run(() => { var f = new Found { Share = s, Stretch = st }; f.How = Glide.Find(at, sky, l, r, u, now, lat, lon, energy, b, way, ref f.Share, ref f.Stretch); return f; });
        }

        /// <summary>The hottest of its parts, as a share of what they stand (told in the log when it gets near).</summary>
        void Heat(Vessel v)
        {
            double most = 0; Part which = null; foreach (Part q in v.parts) { double h = Math.Max(q.skinTemperature / Math.Max(1, q.skinMaxTemp), q.temperature / Math.Max(1, q.maxTemp)); if (h > most) { most = h; which = q; } }
            if (most > hot + 0.05 && most > 0.7) { hot = most; Say.Log("hot: " + which.partInfo.title + " at " + (100 * most).ToString("F0") + "%, " + Say.Far(v.altitude) + " up, " + Say.Fast(v.srfSpeed)); }
        }

        void Out(Pilot p, Vessel v)
        {
            Warp.Quick(0); p.Wing(null); p.RollFrom = p.RollTo = null; flight = new Flight(at, lat, lon, place, false, null, 16000); Say.Log("glides home: out at " + Say.Far(v.altitude) + ", " + Say.Fast(v.srfSpeed) + ", " + Say.Far(Far(v)) + " from there"); flight.Fly(p, v); Says = flight.Says;
        }
        double Far(Vessel v) { Strip.Toward(at.Radius, v.latitude, v.longitude, lat, lon, out double d); return d; }

        public override void Ended(Pilot p, Vessel v) { flight?.Ended(p, v); Warp.Quick(0); p.Wing(null); p.RollFrom = p.RollTo = null; }

#if DEV
        System.IO.StreamWriter sheet;
        void Trace(Vessel v, double now, double far, double off, double bank)
        {
            if (sheet == null) { System.IO.Directory.CreateDirectory(KSPUtil.ApplicationRootPath + "Logs/autopilot"); sheet = new System.IO.StreamWriter(new System.IO.FileStream(KSPUtil.ApplicationRootPath + "Logs/autopilot/return.csv", System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete)) { AutoFlush = true }; sheet.WriteLine("t,high,fast,mach,q,far,off,bank,banked,angle,nose,side,share,stretch,short,aside,up,lifts,gains,sp,sr,sy,g,paperlift,paperdrag,cp,cr,cy,skinpart,skin,insidepart,inside,k0s,k0u,k0i"); }
            double q = v.dynamicPressurekPa, m = v.mach; Vector3 k = helm.Stick, c = helm.Strength(v);
            sheet.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1},{1:F0},{2:F1},{3:F2},{4:F3},{5:F0},{6:F1},{7:F1},{8:F1},{9:F2},{10:F2},{11:F2},{12:F3},{13:F2},{14:F0},{15:F0},{16:F1},{17:F2},{18:F2},{19:F2},{20:F2},{21:F2},{22:F2},{23:F2},{24:F2},{25:F3},{26:F3},{27:F3}",
                now, v.altitude, v.srfSpeed, m, q, far, off, bank, helm.Banked, helm.Angle, helm.Nose, helm.Side, share, stretch, paper?.Short ?? 0, paper?.Aside ?? 0, v.verticalSpeed, helm.Lifts, helm.Gains, k.x, k.y, k.z, v.geeForce, q * WingTable.At(wings.Lift, m, helm.Angle) / v.totalMass, q * wings.Dragged(m, helm.Angle, v.atmDensity * v.srfSpeed) / v.totalMass, c.x, c.y, c.z) + Hot(v));
        }
        /// <summary>The part whose skin, and the one whose inside, is nearest to what it stands; and the foremost part's three warmths.</summary>
        static string Hot(Vessel v)
        {
            Part a = null, b = null, f = null; double x = 0, y = 0, z = double.MinValue; foreach (Part p in v.parts) { double s = p.skinTemperature / p.skinMaxTemp, i = p.temperature / p.maxTemp, d = Vector3.Dot(p.transform.position, v.ReferenceTransform.up); if (s > x) { x = s; a = p; } if (i > y) { y = i; b = p; } if (d > z) { z = d; f = p; } }
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, ",{0},{1:F0},{2},{3:F0},{4:F0},{5:F0},{6:F0}", a?.partInfo.name, a?.skinTemperature, b?.partInfo.name, b?.temperature, f?.skinTemperature, f?.skinUnexposedTemperature, f?.temperature);
        }
#endif
    }
}
