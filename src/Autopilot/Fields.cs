using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>Where a craft on wheels can come down: the runways there are, and flat land.</summary>
    public static class Fields
    {
        static Sky of; static readonly Dictionary<string, List<Strip>> built = new Dictionary<string, List<Strip>>();

        /// <summary>The runways of a world, by the places the game itself puts planes down at.</summary>
        public static List<Strip> Built(World w)
        {
            if (of != SkyNow.All) { of = SkyNow.All; built.Clear(); }
            if (w == null) return new List<Strip>(); if (built.TryGetValue(w.Name, out List<Strip> all)) return all;
            built[w.Name] = all = new List<Strip>(); CelestialBody b = SkyNow.Body(w); if (b == null || PSystemSetup.Instance == null) return all;
            foreach (PSystemSetup.SpaceCenterFacility c in PSystemSetup.Instance.SpaceCenterFacilities)
            {
                // (the space center's own: a plane is put down sixty metres from either end of it)
                if (c.name != "Runway" || c.hostBody != b || c.spawnPoints == null || c.spawnPoints.Length < 2) continue;
                Transform a = c.spawnPoints[0].GetSpawnPointTransform(), z = c.spawnPoints[1].GetSpawnPointTransform(); if (a == null || z == null) continue;
                b.GetLatLonAlt(a.position, out double la, out double lo, out double al); b.GetLatLonAlt(z.position, out double lz, out double oz, out double az); if (w.Apart(la, lo, lz, oz) < 400) continue;
                double head = Strip.Toward(w.Radius, la, lo, lz, oz, out _), back = Strip.Toward(w.Radius, lz, oz, la, lo, out _); Strip.Go(w.Radius, la, lo, head + 180, 58, out double la0, out double lo0); Strip.Go(w.Radius, lz, oz, back + 180, 58, out double la1, out double lo1);
                all.Add(new Strip(w.Radius, la0, lo0, al, la1, lo1, az) { Built = true, Half = 30, Name = "the runway" });
            }
            // (the game's other airfields: where the two ends lie on the thing itself, so that it holds on a world made larger, too)
            if (b.pqsController != null) foreach (PQSSurfaceObject c in b.pqsController.GetComponentsInChildren<PQSSurfaceObject>(true)) foreach (Known k in Others)
            {
                if (c.name != k.Thing) continue; b.GetLatLonAlt(c.transform.TransformPoint(k.From), out double la, out double lo, out double al); b.GetLatLonAlt(c.transform.TransformPoint(k.To), out double lz, out double oz, out double az);
                if (w.Apart(la, lo, lz, oz) > 400) all.Add(new Strip(w.Radius, la, lo, al, lz, oz, az) { Built = true, Half = k.Half, Name = k.Name });
            }
            return all;
        }

        /// <summary>An airfield of the game's: the thing it stands on, its two ends in that thing's own frame, half its width.</summary>
        struct Known { public string Thing, Name; public Vector3 From, To; public double Half; }
        static readonly Known[] Others =
        {
            new Known { Thing = "IslandAirfield", Name = "the island runway", From = new Vector3(527f, 17.98f, -364.3f), To = new Vector3(-650.2f, 17.91f, -130.35f), Half = 28 },
            new Known { Thing = "Desert_Airfield", Name = "the desert runway", From = new Vector3(-4.56f, -2.42f, 1114.4f), To = new Vector3(-4.61f, -2.4f, -1021.9f), Half = 35 }
        };

        /// <summary>The runway a craft stands on, told the way it looks; none: not on one.</summary>
        public static Strip Under(Vessel v, World w)
        {
            double head = Helm.HeadingOf(v, v.ReferenceTransform.up);
            foreach (Strip s in Built(w))
            {
                s.Place(v.latitude, v.longitude, out double x, out double y); if (x < -120 || x > s.Long + 120 || Math.Abs(y) > s.Half + 8) continue;
                double off = World.Wrap(head - s.Heading(x)); if (Math.Abs(off) < 30) return s; if (Math.Abs(off) > 150) return s.Turned();
            }
            return null;
        }

        /// <summary>The nearest runway to a place, no further than so many metres.</summary>
        public static Strip Near(World w, double lat, double lon, double within)
        {
            Strip best = null; foreach (Strip s in Built(w)) { s.Spot(0.5 * s.Long, 0, out double la, out double lo); double d = w.Apart(lat, lon, la, lo); if (d < within) { within = d; best = s; } }
            return best;
        }

        /// <summary>The runway for a place, no further from it than so many metres. The one the craft stands on counts only for a place that lies on it: it would come down where it was.</summary>
        public static Strip For(World w, double lat, double lon, Vessel v, double within = 5000)
        {
            Strip s = Near(w, lat, lon, within); if (s == null || v == null || !(v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH)) return s;
            s.Place(v.latitude, v.longitude, out double x, out double y); if (x < -120 || x > s.Long + 120 || Math.Abs(y) > s.Half + 8) return s;
            s.Place(lat, lon, out x, out y); return x > -200 && x < s.Long + 200 && Math.Abs(y) < s.Half + 100 ? s : null;
        }

        /// <summary>
        /// Flat land near a place, looked for a few thousandths of a second at a time (the game works out each height anew): first where the
        /// ground is level at all, then from the best of those which way a stretch lies that is long enough, even, and free at both ends.
        /// </summary>
        public sealed class Search
        {
            readonly World at; readonly double lat, lon, length, within, like; IEnumerator<int> goes; public Strip Found; public bool Done;
            /// <param name="wet">Open water instead, along the heading liked or as near to that as can be.</param>
            public Search(World at, double lat, double lon, double length, double within, bool wet = false, double like = 0) { this.at = at; this.lat = lat; this.lon = lon; this.length = length; this.within = within; this.like = like; goes = (wet ? Sea() : Look()).GetEnumerator(); }

            /// <summary>Goes on for so many thousandths of a second; true: it is done.</summary>
            public bool Step(double ms)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!Done && clock.Elapsed.TotalMilliseconds < ms) if (!goes.MoveNext()) Done = true;
                return Done;
            }
            double High(double la, double lo) => SkyNow.GroundAt(at, la, lo);

            /// <summary>Water deep enough all along and beside, and nothing high before it; the place some way after its beginning, where a plane has come to rest.</summary>
            IEnumerable<int> Sea()
            {
                for (double far = 0; far <= within; far += 700)
                {
                    int many = far <= 0 ? 1 : (int)Math.Ceiling(2 * Math.PI * far / 900);
                    for (int k = 0; k < many; k++)
                    {
                        Strip.Go(at.Radius, lat, lon, 360.0 * k / many, far, out double la, out double lo); yield return 0; if (SkyNow.BottomAt(at, la, lo) > -3) continue;
                        for (int n = 0; n < 24; n++)
                        {
                            double head = like + 15 * ((n + 1) / 2) * ((n & 1) == 0 ? 1 : -1); Strip.Go(at.Radius, la, lo, head + 180, 200, out double la0, out double lo0); Strip s = Strip.From(at.Radius, la0, lo0, head, length, (a, b) => 0); bool good = true; int i = 0;
                            for (double d = -200; d <= length && good; d += 100, i++) { s.Spot(d, (i % 3 - 1) * 40, out double a, out double b); good = SkyNow.BottomAt(at, a, b) < -2.5; if ((i & 3) == 3) yield return 0; }
                            for (double d = 600; d <= 5400 && good; d += 600) { s.Spot(-d, 0, out double a, out double b); good = High(a, b) < d * 0.045; yield return 0; }
                            if (!good) continue; s.Wet = s.OneWay = true; s.Half = 60; Found = s; yield break;
                        }
                    }
                }
            }

            IEnumerable<int> Look()
            {
                var level = new List<double[]>();
                for (double far = 0; far <= within; far += 350)
                {
                    int many = far <= 0 ? 1 : (int)Math.Ceiling(2 * Math.PI * far / 420);
                    for (int k = 0; k < many; k++)
                    {
                        Strip.Go(at.Radius, lat, lon, 360.0 * k / many, far, out double la, out double lo); double slope = SkyNow.SlopeAt(at, la, lo, 160); yield return 0;
                        if (slope > 3.2 || at.Sea && High(la, lo) < 3) continue; level.Add(new[] { slope * 0.8 + far / 1500, la, lo });
                    }
                    if (level.Count > 40 && far > 2000) break;
                }
                level.Sort((a, b) => a[0].CompareTo(b[0])); double best = double.MaxValue;
                for (int n = 0; n < level.Count && n < 70; n++)
                {
                    if (level[n][0] > best) break;
                    for (int k = 0; k < 12; k++)
                    {
                        // (from its middle: the ground every sixty metres along, and beside the line every other time)
                        double head = 15 * k; Strip.Go(at.Radius, level[n][1], level[n][2], head + 180, length / 2, out double la0, out double lo0); Strip s = Strip.From(at.Radius, la0, lo0, head, length, High); double tilt = Math.Abs(s.High1 - s.High0) / length; if (tilt > 0.045 || at.Sea && Math.Min(s.High0, s.High1) < 2) { yield return 0; continue; }
                        double worst = 0, last = s.High0, steep = 0; int i = 0;
                        for (double d = 60; d < length && worst < 6; d += 60, i++)
                        {
                            s.Spot(d, 0, out double la, out double lo); double h = High(la, lo); worst = Math.Max(worst, Math.Abs(h - s.High(d))); steep = Math.Max(steep, Math.Abs(h - last) / 60); last = h; if (at.Sea && h < 2) worst = 99;
                            if ((i & 1) == 1) { s.Spot(d, 25, out la, out lo); double r = High(la, lo); s.Spot(d, -25, out la, out lo); worst = Math.Max(worst, 0.7 * Math.Abs(r - High(la, lo))); }
                            yield return 0;
                        }
                        double score = level[n][0] + worst * 0.6 + steep * 40 + tilt * 40; if (worst > 6 || steep > 0.09 || score >= best) continue;
                        // (and the way in, from either end, over whatever stands before it)
                        double a = 0, b = 0; for (double d = 400; d <= 6000; d += 700) { s.Spot(-d, 0, out double la, out double lo); a = Math.Max(a, High(la, lo) - s.High0 - d * 0.045 + 15); s.Spot(s.Long + d, 0, out la, out lo); b = Math.Max(b, High(la, lo) - s.High1 - d * 0.045 + 15); yield return 0; }
                        if (Math.Min(a, b) > 0) score += 3 + Math.Min(a, b) * 0.1; if (score >= best) continue; best = score; Found = a <= b ? s : s.Turned(); Found.OneWay = Math.Max(a, b) > 0;
                    }
                }
            }
        }
    }
}
