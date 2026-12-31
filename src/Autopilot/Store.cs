using System;
using System.Collections.Generic;
using Expansions.Serenity;

namespace AutopilotMod
{
    /// <summary>What a craft's engines and rotors run on, and how long that lasts: by how fast it went down over the last while.</summary>
    public sealed class Store
    {
        readonly Dictionary<int, double> had = new Dictionary<int, double>(); readonly HashSet<int> feeds = new HashSet<int>(); double at = double.NaN, before = double.PositiveInfinity; int parts = -1;
        /// <summary>How long it lasts, seconds (without end: nothing goes down).</summary>
        public double Lasts { get; private set; } = double.PositiveInfinity;
        /// <summary>What runs out first.</summary>
        public int Low { get; private set; }

        public void Fresh() { had.Clear(); at = double.NaN; Lasts = before = double.PositiveInfinity; }

        /// <summary>Looked at every five seconds; true: just now.</summary>
        public bool Look(Vessel v, double now)
        {
            // (what fell off with a tank or a battery was not used up)
            if (v.parts.Count != parts) { parts = v.parts.Count; Runs(v); had.Clear(); at = double.NaN; before = double.PositiveInfinity; }
            if (double.IsNaN(at)) { at = now; Has(v, had); return false; } double t = now - at; if (t < 5) return false; at = now; var has = new Dictionary<int, double>(); Has(v, has); double least = double.PositiveInfinity;
            foreach (KeyValuePair<int, double> k in has) if (had.TryGetValue(k.Key, out double was) && was - k.Value > 1e-6 * Math.Max(1, was)) { double s = k.Value / ((was - k.Value) / t); if (s < least) { least = s; Low = k.Key; } }
            // (the better of the last two looks: one alone may be a moment's burst)
            double both = Math.Max(least, before); before = least; Lasts = double.IsInfinity(both) || double.IsInfinity(Lasts) ? both : 0.6 * Lasts + 0.4 * both; had.Clear(); foreach (KeyValuePair<int, double> k in has) had[k.Key] = k.Value; return true;
        }

        /// <summary>What its engines burn and its rotors turn on. (Power that only its instruments use is not what it flies on.)</summary>
        void Runs(Vessel v)
        {
            feeds.Clear(); foreach (Part p in v.parts) foreach (PartModule m in p.Modules)
            {
                if (m is ModuleEngines e && e.isEnabled && !e.throttleLocked) foreach (Propellant k in e.propellants) feeds.Add(k.id);
                else if (m is ModuleRoboticServoRotor r && r.resHandler != null) foreach (ModuleResource k in r.resHandler.inputResources) feeds.Add(k.id);
            }
            PartResourceDefinition air = PartResourceLibrary.Instance.GetDefinition("IntakeAir"); if (air != null) feeds.Remove(air.id);
        }

        void Has(Vessel v, Dictionary<int, double> into) { foreach (int id in feeds) { v.GetConnectedResourceTotals(id, out double n, out double most); if (most > 0) into[id] = n; } }

        /// <summary>How full its batteries are, 0 to 1.</summary>
        public static double Charge(Vessel v) { v.GetConnectedResourceTotals(PartResourceLibrary.ElectricityHashcode, out double has, out double most); return most > 0 ? has / most : 1; }
    }
}
