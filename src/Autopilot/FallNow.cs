using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>The air of a world and the drag of a craft taken from the game as they are now, for the falls worked out on paper (Fall.cs).</summary>
    public static class FallNow
    {
        /// <summary>The game's correction of a body's drag by how thick and fast the flow is, twenty steps to a power of ten.</summary>
        public static double[] Slowed() { var a = new double[201]; for (int n = 0; n < a.Length; n++) a[n] = PhysicsGlobals.DragCurvePseudoReynolds.Evaluate((float)Math.Pow(10, n / 20.0 - 5)); return a; }

        /// <summary>A world's air: the game's is warmer or colder by latitude, by the hour and by the season, and thinner or thicker with it.</summary>
        public static AirTable AirOver(CelestialBody b)
        {
            double plain(double h) => b.GetTemperature(h); World w = SkyNow.Of(b);
            var air = new AirTable(b.atmosphereDepth, h => b.GetDensity(b.GetPressure(h), plain(h)), h => { double p = b.GetPressure(h); return b.GetSpeedOfSound(p, b.GetDensity(p, plain(h))); });
            double step = TimeWarp.fetch != null && TimeWarp.WarpMode == TimeWarp.Modes.LOW && TimeWarp.CurrentRate > 1 ? Time.fixedDeltaTime / TimeWarp.CurrentRate : Time.fixedDeltaTime;
            air.Plain = step; air.Quick = step * Warp.QuickRate(2);
            if (w == null || w.Over == null) return air;
            CelestialBody round = b; while (round.referenceBody != null && round.referenceBody != Planetarium.fetch.Sun && round.referenceBody != round) round = round.referenceBody;
            Orbit o = round.orbit; bool oval = o != null && o.eccentricity != 0;
            double season(double t) { if (o == null) return 0; double a = o.TrueAnomalyAtUT(t) * 180 / Math.PI; return b.axialTemperatureSunBiasCurve.Evaluate((float)((a % 360 + 360) % 360)); }
            double far(double t) => !oval ? 0 : b.eccentricityTemperatureBiasCurve.Evaluate((float)((o.RadiusAtTrueAnomaly(o.TrueAnomalyAtUT(t)) - o.PeR) / (o.ApR - o.PeR)));
            return air.Under(w, plain, h => b.atmosphereTemperatureSunMultCurve.Evaluate((float)h), a => b.latitudeTemperatureBiasCurve.Evaluate((float)a), a => b.latitudeTemperatureSunMultCurve.Evaluate((float)a), a => b.axialTemperatureSunMultCurve.Evaluate((float)a), season, far);
        }

        /// <summary>The wind on a way down worked out on paper, there and then. False: there is none, or nothing that tells it.</summary>
        public static bool Blow(World w, AirTable air, List<double[]> way)
        {
            CelestialBody b = SkyNow.Body(w); var winds = new List<double[]>(); double most = 0;
            foreach (double[] p in way) { Vector3d x = Where.WindAhead(b, p[1], p[2], p[0], p[3]); if (winds.Count > 0 && p[0] >= winds[winds.Count - 1][0]) continue; winds.Add(new[] { p[0], x.x, x.y }); most = Math.Max(most, x.magnitude); }
            if (most < 0.3 || winds.Count < 2) return false;
            winds.Reverse(); air.Blow(winds); return true;
        }

        static readonly System.Reflection.FieldInfo own = typeof(DragCubeList).GetField("weightedDragOrig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        /// <summary>The parts left once everything staged before the parachutes has been let go.</summary>
        public static List<Part> Kept(Vessel v, bool drops)
        {
            var kept = new List<Part>(v.parts);
            if (!drops) return kept;
            int chutes = -1;
            foreach (Part p in v.parts) if (p.FindModuleImplementing<ModuleParachute>() != null) chutes = Math.Max(chutes, p.inverseStage);
            if (chutes < 0) return kept;
            var gone = new HashSet<Part>();
            foreach (Part p in v.parts)
            {
                ModuleDecouplerBase d = p.FindModuleImplementing<ModuleDecouplerBase>();
                if (d == null || !d.stagingEnabled || d.isDecoupled || p.inverseStage <= chutes || p == v.rootPart) continue;
                With(p, gone);
            }
            kept.RemoveAll(gone.Contains);
            return kept.Exists(p => p.FindModuleImplementing<ModuleParachute>() != null) ? kept : new List<Part>(v.parts);
        }
        static void With(Part p, HashSet<Part> into) { if (!into.Add(p)) return; foreach (Part c in p.children) With(c, into); }

        /// <summary>
        /// The drag of what is kept, tail first, by the speed of the flow. A face a dropped part is still bolted to (the heat shield's
        /// underside) is hidden now and will not be then: such faces are uncovered for the reading, and the game put right after it.
        /// </summary>
        public static DragTable DragOf(Vessel v, bool drops)
        {
            List<Part> kept = Kept(v, drops);
            var d = new DragTable { Parts = kept.Count, Mass = 0 };
            foreach (Part p in kept)
            {
                d.Mass += p.mass + p.GetResourceMass();
                ModuleAblator m = p.FindModuleImplementing<ModuleAblator>(); PartResource r = m != null ? p.Resources[m.ablativeResource] : null;
                if (r != null && r.info != null) { d.Shield += r.amount * r.info.density; d.Loss = m.lossConst; d.Slow = m.lossExp; }
            }
            var stays = new HashSet<Part>(kept); var touched = new List<Part>();
            foreach (Part p in kept)
            {
                if (p.DragCubes == null || p.DragCubes.None || !p.attachNodes.Exists(a => a.attachedPart != null && !stays.Contains(a.attachedPart))) continue;
                touched.Add(p); Afresh(p);
                float[] seen = p.DragCubes.AreaOccluded, whole = p.DragCubes.WeightedArea, drag = p.DragCubes.WeightedDrag, was = own != null ? own.GetValue(p.DragCubes) as float[] : null;
                foreach (AttachNode a in p.attachNodes)
                {
                    if (a.attachedPart == null || stays.Contains(a.attachedPart)) continue;
                    int face = Face(a.orientation); seen[face] = whole[face]; if (was != null) drag[face] = was[face];
                }
            }
            Vector3 nose = v.ReferenceTransform.up; double cube = PhysicsGlobals.DragCubeMultiplier * PhysicsGlobals.DragMultiplier, wide = 0;
            try
            {
                for (int n = 0; n < d.Area.Length; n++)
                {
                    double sum = 0;
                    foreach (Part p in kept)
                    {
                        if (p.ShieldedFromAirstream || p.DragCubes == null || p.DragCubes.None) continue;
                        p.DragCubes.SetDrag(p.partTransform.InverseTransformDirection(nose), (float)DragTable.Mach(n));
                        sum += p.DragCubes.AreaDrag;
                    }
                    d.Area[n] = sum * cube;
                }
            }
            finally { foreach (Part p in touched) Afresh(p); }
            // (its parachutes wide open: their drag then, read by opening them on paper for a moment)
            foreach (Part p in kept)
            {
                ModuleParachute c = p.FindModuleImplementing<ModuleParachute>(); DragCubeList list = p.DragCubes;
                if (c == null || c.deploymentState == ModuleParachute.deploymentStates.CUT || list == null || list.Cubes.Find(x => x.Name == "DEPLOYED") == null) continue;
                // (once open, the game turns the flow into the canopy's own frame, along its Z: read straight, its drag comes out more than twice too large)
                var was = list.Cubes.ConvertAll(x => x.Weight); Vector3 up = p.partTransform.InverseTransformDirection(nose); bool turned = list.RotateDragVector;
                try { foreach (DragCube x in list.Cubes) x.Weight = x.Name == "DEPLOYED" ? 1 : 0; if (!turned) list.SetDragVectorRotation(Quaternion.LookRotation(c.invertCanopy ? up : -up)); Afresh(p); list.SetDrag(up, 0.03f); wide += list.AreaDrag; }
                finally { if (!turned) list.SetDragVectorRotation(false); for (int i = 0; i < was.Count; i++) list.Cubes[i].Weight = was[i]; Afresh(p); }
                d.Chute = Math.Max(d.Chute, Math.Min(c.deployAltitude, 5000));
            }
            d.Hung = wide * cube; if (d.Hung <= 0) d.Chute = 0;
            for (int n = 0; n < d.Flow.Length; n++) d.Flow[n] = PhysicsGlobals.DragCurvePseudoReynolds.Evaluate((float)Math.Pow(10, n / 20.0 - 5));
            return d;
        }

        static void Afresh(Part p) { p.DragCubes.ForceUpdate(true, true); p.DragCubes.SetDragWeights(); p.DragCubes.RequestOcclusionUpdate(); p.DragCubes.SetPartOcclusion(); }

        static readonly Vector3[] faces = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        static int Face(Vector3 way) { int best = 0; float most = float.NegativeInfinity; for (int n = 0; n < 6; n++) { float x = Vector3.Dot(way.normalized, faces[n]); if (x > most) { most = x; best = n; } } return best; }
    }
}
