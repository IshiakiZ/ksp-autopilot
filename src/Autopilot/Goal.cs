using System;
using System.Collections.Generic;
using System.Globalization;

namespace AutopilotMod
{
    /// <summary>What to do at a place.</summary>
    public enum Want { Orbit, Land, Pass, Meet, Dock }

    /// <summary>How much a day sooner may cost.</summary>
    public enum Haste { Cheap, Even, Fast }

    /// <summary>One place to go to, and what to do there.</summary>
    public sealed class Stop
    {
        public Want Want = Want.Orbit;
        /// <summary>The world, by the game's own name for it.</summary>
        public string World = "";
        /// <summary>An orbit's lowest and highest height over the sea (not a number: a good low one; the same as the lowest), and its tilt (not a number: any).</summary>
        public double Low = double.NaN, High = double.NaN, Tilt = double.NaN;
        /// <summary>Where to land (without one: a flat place in the sun).</summary>
        public bool Spot; public double Lat, Lon; public string Place = "", How = "at";
        /// <summary>The craft to meet.</summary>
        public Guid Craft; public string CraftName = "";

        public Stop Copy() => (Stop)MemberwiseClone();

        static string N(double d) => d.ToString("R", CultureInfo.InvariantCulture);
        static double D(ConfigNode n, string key, double or) { string s = n.GetValue(key); return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : or; }

        public void Save(ConfigNode n)
        {
            n.AddValue("want", Want.ToString()); n.AddValue("world", World);
            if (!double.IsNaN(Low)) n.AddValue("low", N(Low));
            if (!double.IsNaN(High)) n.AddValue("high", N(High));
            if (!double.IsNaN(Tilt)) n.AddValue("tilt", N(Tilt));
            if (Spot) { n.AddValue("lat", N(Lat)); n.AddValue("lon", N(Lon)); if (Place.Length > 0) { n.AddValue("place", Place); n.AddValue("how", How); } }
            if (Craft != Guid.Empty) { n.AddValue("craft", Craft.ToString("N")); n.AddValue("craftName", CraftName); }
        }

        public static Stop Load(ConfigNode n)
        {
            var s = new Stop { World = n.GetValue("world") ?? "" };
            try { s.Want = (Want)Enum.Parse(typeof(Want), n.GetValue("want") ?? "Orbit"); } catch (Exception) { }
            s.Low = D(n, "low", double.NaN); s.High = D(n, "high", double.NaN); s.Tilt = D(n, "tilt", double.NaN);
            if (n.HasValue("lat") && n.HasValue("lon")) { s.Spot = true; s.Lat = D(n, "lat", 0); s.Lon = D(n, "lon", 0); s.Place = n.GetValue("place") ?? ""; s.How = n.GetValue("how") ?? "at"; }
            try { if (n.HasValue("craft")) { s.Craft = new Guid(n.GetValue("craft")); s.CraftName = n.GetValue("craftName") ?? ""; } } catch (Exception) { }
            return s;
        }

        /// <summary>"Land on Duna", "Land by Crew Car", "Orbit Eve at 120 km", "Dock with Station One".</summary>
        public string Said(Func<string, string> shown)
        {
            string w = shown(World);
            switch (Want)
            {
                case Want.Land: return !Spot || Place.Length == 0 ? "Land on " + w : How == "in" ? "Land on " + w + ", " + Place : "Land " + How + " " + Place;
                case Want.Pass: return "Fly by " + w;
                case Want.Meet: return "Meet " + CraftName;
                case Want.Dock: return "Dock with " + CraftName;
                default: return "Orbit " + w + (double.IsNaN(Low) ? "" : " at " + Km(Low) + (double.IsNaN(High) || Math.Abs(High - Low) < 1 ? "" : " to " + Km(High)));
            }
        }
        static string Km(double m) => (m / 1000).ToString(m < 1e5 ? "0.#" : "N0", CultureInfo.InvariantCulture) + " km";
    }

    /// <summary>A trip: its stops, and which one the craft is on its way to.</summary>
    public sealed class Trip
    {
        public readonly List<Stop> Stops = new List<Stop>();
        public int On;
        public Haste Haste = Haste.Even;
        /// <summary>After a landing it goes on by itself (else it waits to be told).</summary>
        public bool Straight;

        public Stop Now => On >= 0 && On < Stops.Count ? Stops[On] : null;
        /// <summary>What a second sooner is worth, metres a second.</summary>
        public double Worth => (Haste == Haste.Cheap ? 0.05 : Haste == Haste.Fast ? 12 : 0.8) / 21600;

        public void Save(ConfigNode n)
        {
            n.AddValue("on", On); n.AddValue("haste", Haste.ToString()); n.AddValue("straight", Straight);
            foreach (Stop s in Stops) s.Save(n.AddNode("STOP"));
        }
        public void Load(ConfigNode n)
        {
            Stops.Clear(); On = 0;
            foreach (ConfigNode s in n.GetNodes("STOP")) Stops.Add(Stop.Load(s));
            int.TryParse(n.GetValue("on") ?? "0", out On);
            try { Haste = (Haste)Enum.Parse(typeof(Haste), n.GetValue("haste") ?? "Even"); } catch (Exception) { }
            bool.TryParse(n.GetValue("straight") ?? "False", out Straight);
        }
        public void Take(Trip other) { var n = new ConfigNode(); other.Save(n); Load(n); }
        /// <summary>Word for word the same.</summary>
        public bool Same(Trip other) { var a = new ConfigNode(); var b = new ConfigNode(); Save(a); other.Save(b); return a.ToString() == b.ToString(); }
    }
}
