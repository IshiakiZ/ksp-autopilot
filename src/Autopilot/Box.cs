using System;
using System.Collections.Generic;

namespace AutopilotMod
{
    /// <summary>What the part holds: the trip it was given, how far along it is, and whether it is flying. (A craft with several: the one that flies, else one with a trip.)</summary>
    public sealed class Box
    {
        public readonly Trip Trip = new Trip();
        public readonly Notes Notes = new Notes();
        public bool On;

        public void Save(ConfigNode n)
        {
            n.AddValue("flying", On);
            if (Trip.Stops.Count > 0) { Trip.Save(n.AddNode("TRIP")); Notes.Save(n.AddNode("NOTES")); }
        }
        public void Load(ConfigNode n)
        {
            bool.TryParse(n.GetValue("flying") ?? "False", out On);
            ConfigNode t = n.GetNode("TRIP"), m = n.GetNode("NOTES");
            if (t != null) Trip.Load(t);
            if (m != null) Notes.Load(m);
        }

        /// <summary>The one that flies a craft: where it has several, the one that is on, else one with a trip, else the first.</summary>
        public static Box Of(Vessel v)
        {
            if (v == null) return null;
#if DEV
            if (Tried.TryGetValue(v.id, out Box tried)) return tried;
#endif
            Box first = null, kept = Kept.TryGetValue(v.id, out Box k) ? k : null; if (kept != null && kept.On) return kept;
            foreach (ModuleAutopilot m in ModuleAutopilot.All)
            {
                if (m == null || m.vessel != v) continue;
                if (m.Box.On) return m.Box;
                if (first == null || first.Trip.Now == null && m.Box.Trip.Now != null) first = m.Box;
            }
            return first ?? kept;
        }

        /// <summary>Whether it is this craft's.</summary>
        public bool Aboard(Vessel v)
        {
            if (v == null) return false; foreach (ModuleAutopilot m in ModuleAutopilot.All) if (m != null && m.vessel == v && m.Box == this) return true;
            return Of(v) == this;
        }
        /// <summary>The part that holds it (none: it went with a stage).</summary>
        public Part Part { get { foreach (ModuleAutopilot m in ModuleAutopilot.All) if (m != null && m.Box == this) return m.part; return null; } }
        /// <summary>A craft's other ones off: one flies it, or none.</summary>
        public static void Rest(Vessel v, Box but) { if (v != null) foreach (ModuleAutopilot m in ModuleAutopilot.All) if (m != null && m.vessel == v && m.Box != but) m.Box.On = false; }

        /// <summary>Trips whose part went with a stage that was let go: they stay with the craft that flies on, until the scene ends.</summary>
        public static readonly Dictionary<Guid, Box> Kept = new Dictionary<Guid, Box>();
        /// <summary>The part has just left the craft it was flying: the trip stays with that craft (in another of these that it carries, if it has one), and what was let go keeps none.</summary>
        public void Stay(Vessel v)
        {
            ModuleAutopilot other = null;
            foreach (ModuleAutopilot m in ModuleAutopilot.All) if (m != null) { if (m.Box == this) m.Box = new Box(); else if (other == null && m.vessel == v) other = m; }
            if (other != null) other.Box = this; else Kept[v.id] = this;
        }
        /// <summary>Docked, or off again, the craft is another one by the game's count: a trip kept under its number goes along.</summary>
        public static void Moves(Guid from, Guid to)
        {
            if (from == to) return;
            if (Kept.TryGetValue(from, out Box k)) { Kept.Remove(from); Kept[to] = k; }
#if DEV
            if (Tried.TryGetValue(from, out Box t)) { Tried.Remove(from); Tried[to] = t; }
#endif
        }

#if DEV
        /// <summary>(Development builds: a trip given to a craft without the part, for the mod to be tried without starting the game again.)</summary>
        public static readonly Dictionary<Guid, Box> Tried = new Dictionary<Guid, Box>();
#endif
    }
}
