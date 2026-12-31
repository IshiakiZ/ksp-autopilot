using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>The craft as the heat of the air finds it, read from the game: its parts, what they stand, how they are joined, and which stands behind which at some angles to the flow.</summary>
    public static class WarmthNow
    {
        const float Mach = 6;

        public static HeatTable Of(Vessel v)
        {
            var h = new HeatTable(); CelestialBody b = v.mainBody; if (CheatOptions.IgnoreMaxTemperature || !b.atmosphere) return h;
            h.Index = b.atmosphereAdiabaticIndex; h.Sound = h.Index * 8.31446 / Math.Max(1e-4, b.atmosphereMolarMass); h.Shock = (HighLogic.CurrentGame?.Parameters.Difficulty.ReentryHeatScale ?? 1) * b.shockTemperatureMultiplier; h.Grips = b.convectionMultiplier; h.Space = PhysicsGlobals.SpaceTemperature;
            h.Sigma = PhysicsGlobals.StefanBoltzmanConstant; h.Slow = PhysicsGlobals.ThermalConvergenceFactor; h.SlowHeat = PhysicsGlobals.NewtonianTemperatureFactor; h.FastHeat = PhysicsGlobals.MachTemperatureScalar; h.FastPower = PhysicsGlobals.MachTemperatureVelocityExponent;
            h.From = PhysicsGlobals.NewtonianMachTempLerpStartMach; h.Full = PhysicsGlobals.NewtonianMachTempLerpEndMach; h.Curve = PhysicsGlobals.NewtonianMachTempLerpExponent; h.Base = PhysicsGlobals.NewtonianConvectionFactorBase; h.Total = PhysicsGlobals.NewtonianConvectionFactorTotal; h.ThinSlow = PhysicsGlobals.NewtonianDensityExponent; h.Power = PhysicsGlobals.NewtonianVelocityExponent;
            h.Fast = PhysicsGlobals.MachConvectionFactor; h.ThinFast = PhysicsGlobals.MachConvectionDensityExponent; h.Cube = PhysicsGlobals.MachConvectionVelocityExponent; h.SkinSkin = PhysicsGlobals.SkinSkinConductionFactor; h.SkinIn = PhysicsGlobals.SkinInternalConductionFactor;
            var parts = new List<Part>(); var at = new Dictionary<Part, int>(); var read = new List<OcclusionData>();
            foreach (Part p in v.parts)
            {
                if (p == null || p.ShieldedFromAirstream || p.ptd == null || p.thermalMass <= 0 || p.DragCubes == null || p.DragCubes.None) continue;
                var w = new Warm { Name = p.partInfo.title, SkinMost = p.skinMaxTemp, Most = p.maxTemp, Skin = p.skinTemperature, Back = p.skinUnexposedTemperature > PhysicsGlobals.SpaceTemperature ? p.skinUnexposedTemperature : p.skinTemperature, Inside = p.temperature, Round = Math.Max(0.001, p.radiativeArea), SkinMass = Math.Max(0.1, p.skinThermalMass), Mass = Math.Max(0.1, p.thermalMass) };
                w.Shines = p.emissiveConstant * PhysicsGlobals.RadiationFactor; w.Takes = p.heatConvectiveConstant; w.Leads = PhysicsGlobals.ConductionFactor * 10 * p.heatConductivity; w.Joint = p.heatConductivity; w.Along = p.skinSkinConductionMult; w.Through = p.skinInternalConductionMult;
                foreach (PartModule m in p.Modules) if (m is ModuleAblator a && p.Resources.Contains(a.ablativeResource) && p.Resources[a.ablativeResource].amount > 1) w.Shield = true;
                at[p] = parts.Count; parts.Add(p); h.Parts.Add(w); read.Add(new PartThermalData(p).convectionData);
            }
            for (int i = 0; i < parts.Count; i++) foreach (ThermalLink l in parts[i].ptd.thermalLinks) if (l.remotePart != null && at.TryGetValue(l.remotePart, out int o) && o > i) { h.Parts[i].To.Add(o); h.Parts[i].Wide.Add(l.contactArea); double back = l.contactArea; foreach (ThermalLink k in parts[o].ptd.thermalLinks) if (k.remotePart == parts[i]) back = k.contactArea; h.Parts[i].Wide2.Add(back); }
            Transform t = v.ReferenceTransform; Vector3 nose = t.up, top = -t.forward;
            for (int k = 0; k < HeatTable.Angles.Length; k++)
            {
                double x = HeatTable.Angles[k] * Math.PI / 180; Vector3 way = nose * (float)Math.Cos(x) - top * (float)Math.Sin(x); var order = new List<int>();
                for (int i = 0; i < parts.Count; i++)
                {
                    Part p = parts[i]; p.DragCubes.SetDrag(-p.partTransform.InverseTransformDirection(way), Mach); h.Parts[i].Front[k] = p.DragCubes.ExposedArea; read[i].Update(way);
                    PartThermalData d = read[i].ptd; d.convectionAreaMultiplier = d.convectionTempMultiplier = d.convectionCoeffMultiplier = 1; order.Add(i);
                }
                // (the foremost first: each stands in the shock of those before it, as the game has it)
                order.Sort((a, c) => read[c].maximumDot.CompareTo(read[a].maximumDot)); double root = Math.Sqrt(Mach), wide = Math.Asin(1 / root), off = 0.7957 * (1 - 1 / (Mach * root)); var cones = new List<OcclusionCone>();
                foreach (int i in order)
                {
                    PartThermalData d = read[i].ptd;
                    foreach (OcclusionCone c in cones) { d.convectionAreaMultiplier *= read[i].GetShockStats(c, ref d.convectionTempMultiplier, ref d.convectionCoeffMultiplier); if (d.convectionAreaMultiplier <= 0.001) { d.convectionAreaMultiplier = 0; break; } }
                    if (d.convectionAreaMultiplier > 0) { read[i].convCone.Setup(read[i], root, wide, off); cones.Add(read[i].convCone); }
                    Warm w = h.Parts[i]; w.Front[k] *= d.convectionAreaMultiplier; w.Air[k] = d.convectionTempMultiplier; w.Grip[k] = d.convectionCoeffMultiplier; if (double.IsNaN(w.Front[k])) w.Front[k] = 0;
                }
            }
            // (the game's own reading put back as it was)
            foreach (Part p in parts) if (p.dragVectorDirLocal.sqrMagnitude > 0.5f) p.DragCubes.SetDrag(p.dragVectorDirLocal, (float)p.machNumber);
            return h;
        }
    }
}
