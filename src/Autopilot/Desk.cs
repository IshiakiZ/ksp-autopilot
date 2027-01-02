using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Keystone;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>
    /// The planner's window, in the hangar and in flight: the worlds (or craft) on the left; the chart of where they are, or the map of
    /// the chosen one to pick a landing spot on, in the middle; the trip, what each leg of it costs and whether the fuel will do on the right.
    /// </summary>
    static class Desk
    {
        const float Wide = 984f, High = 640f, Side = 184f, Mid = 512f, Pic = 436f;
        static Sheet sheet; static Box box;
        static World chosen, round; static Want want = Want.Orbit; static int tab, view;
        static string low = "", high = "", tilt = "";
        static bool spot; static double lat, lon; static string place = "", how = "at";
        static Guid craft;
        static Vector2 rollA, rollB, rollC, rollD;
        static readonly Chart chart = new Chart(); static readonly Atlas atlas = new Atlas();

        // ---- what others there are, where the trip starts from and what the craft can do: looked at every second or so, on the game's thread
        sealed class Other { public Guid Id; public string Name; public World At; public Conic Path; public bool Down, Flag; public double Lat, Lon; }
        static List<Other> others = new List<Other>(); static float othersAt = -100f;
        static Ship ship; static Start start; static float shipAt = -100f; static string shipKey = "";
        static Task<List<Leg>> work; static List<Leg> legs; static string made = "", making = ""; static bool quit; static float madeAt = -1000f;

        public static bool Open => sheet != null && sheet.Open;

        public static void Show(Box b)
        {
            if (b == null) return;
            if (box != b) { box = b; legs = null; made = ""; chosen = null; }
            if (sheet == null) { sheet = new Sheet("Autopilot", Wide, High, Timed(Draw)) { Shade = 0.90f }; sheet.Closed += Shut; }
            if (chosen == null || SkyNow.All.All.IndexOf(chosen) < 0) First(b);
            atlas.Of(chosen); othersAt = shipAt = -100f; sheet.Open = true;
        }

        /// <summary>The world shown first for a craft: where its trip ends, or the nearest there is to go to.</summary>
        static void First(Box b)
        {
            World at = Home; Stop last = b.Trip.Stops.Count > 0 ? b.Trip.Stops[b.Trip.Stops.Count - 1] : null;
            Choose(last != null && last.World.Length > 0 ? SkyNow.All.Named(last.World) ?? at : at != null && at.Moons.Count > 0 ? at.Moons[0] : at);
        }

        /// <summary>By its key or the toolbar's button.</summary>
        public static void Turn() { if (Open) { sheet.Open = false; return; } Box b = Here(); if (b != null) Show(b); }

        /// <summary>The box of the craft being flown or built.</summary>
        public static Box Here()
        {
            if (HighLogic.LoadedSceneIsFlight) return Box.Of(FlightGlobals.ActiveVessel);
            Box first = null;
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                foreach (Part p in EditorLogic.fetch.ship.parts) foreach (PartModule m in p.Modules) if (m is ModuleAutopilot a && (first == null || first.Trip.Now == null && a.Box.Trip.Now != null)) first = a.Box;
            return first;
        }

        /// <summary>Whether it is in a part of the craft in the hangar.</summary>
        static bool Built(Box b)
        {
            if (EditorLogic.fetch != null && EditorLogic.fetch.ship != null) foreach (Part p in EditorLogic.fetch.ship.parts) foreach (PartModule m in p.Modules) if (m is ModuleAutopilot a && a.Box == b) return true;
            return false;
        }

        static World Home { get { if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null) return SkyNow.Of(FlightGlobals.ActiveVessel.mainBody); return SkyNow.Of(FlightGlobals.GetHomeBody()); } }

        static void Shut() { chart.Shut(); atlas.Shut(); quit = true; work = null; }

        /// <summary>The scene ends: both windows with it.</summary>
        public static void Gone() { if (sheet != null && sheet.Open) sheet.Open = false; if (strip != null && strip.Open) { bool shut = stripShut; strip.Open = false; stripShut = shut; } box = stripOf = null; }

        static void Choose(World w)
        {
            if (w == null) return;
            if (w != chosen) { spot = false; place = ""; low = high = tilt = ""; if (want == Want.Meet || want == Want.Dock) want = Want.Orbit; if (want == Want.Land && !w.Ground) want = Want.Orbit; }
            chosen = w; round = w.Over ?? w; atlas.Of(w);
        }

        // ---------------------------------------------------------------- each frame, before it is drawn

        public static void Tick()
        {
            if (!Open || box == null) return;
            // (undone in the hangar, or another craft opened: its parts are new ones, and so is what they hold)
            if (HighLogic.LoadedSceneIsEditor && !Built(box)) { Box b = Here(); if (b == null) return; box = b; legs = null; made = ""; }
            float t = Time.realtimeSinceStartup;
            if (t - othersAt > 3f) { othersAt = t; Look(); }
            if (t - shipAt > 1f) { shipAt = t; Craft(); }
            double now = Planetarium.GetUniversalTime(); Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            Conic mine = v != null && !v.LandedOrSplashed && round != null && SkyNow.Of(v.mainBody) == round ? SkyNow.PathOf(v) : null;
            float px = Mathf.Clamp(GameSettings.UI_SCALE, 0.7f, 1.6f);
            if (round != null) chart.Want(round, chosen, legs, mine, now, Mathf.RoundToInt(Mid * px), Mathf.RoundToInt(Pic * px), Home != null && Home != round && Home.Under(round) ? Sky.Toward(round, Home) : null);
            // the trip reckoned anew when it, or the craft, is another
            if (work != null && work.IsCompleted) { if (!work.IsFaulted) { legs = work.Result; made = making; madeAt = t; } else { Say.Warn(work.Exception.ToString()); made = making; madeAt = t; } work = null; }
            if (work == null && start != null && start.At != null)
            {
                var n = new ConfigNode(); box.Trip.Save(n); string key = n + shipKey;
                if (key != made || t - madeAt > 45f && !box.On)
                {
                    making = key; quit = false; var stops = new List<Stop>(); foreach (Stop s in box.Trip.Stops) stops.Add(s.Copy());
                    int on = box.Trip.On; double worth = box.Trip.Worth; Start from = start; foreach (Other o in others) if (!o.Down && o.Path != null) from.Craft[o.Id] = new KeyValuePair<World, Conic>(o.At, o.Path);
                    work = Task.Run(() => Legs.Of(stops, on, worth, from, () => quit));
                }
            }
        }

        static void Craft()
        {
            Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null; start = new Start { Now = Planetarium.GetUniversalTime() };
            if (v != null)
            {
                ship = Ship.Of(v); start.At = SkyNow.Of(v.mainBody); start.Landed = v.LandedOrSplashed; start.Lat = v.latitude; start.Lon = v.longitude; start.Path = v.LandedOrSplashed ? null : SkyNow.PathOf(v);
            }
            else if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null)
            {
                ship = Ship.Of(EditorLogic.fetch.ship); start.At = SkyNow.Of(FlightGlobals.GetHomeBody()); start.Landed = true; Pad(out start.Lat, out start.Lon);
            }
            else return;
            start.Speed = ship.Speed; start.Chutes = ship.Chutes; start.Shields = ship.Shields; start.Car = ship.Car && start.Landed; start.Plane = ship.Plane && start.Landed; start.Turns = start.Hangs = start.Landed && ship.Rotors > 0 && !ship.Plane && !ship.Car;
            if (v != null)
            {
                Kind kind = start.Landed && start.At != null && start.At.Air > 0 && !Hover.Turns(v) ? Kind.Of(v) : null; start.Plane = kind != null && kind.Rolls(v) && kind.LowOn(v.mainBody, start.At) < 135; if (start.Car) { Rover r = Rover.Of(v); start.Car = r != null && r.Stands(v); }
                start.Push = Ship.PushAt(v, 0, true) / Math.Max(1e-6, v.totalMass); start.Hangs = start.Landed && !start.Plane && !start.Car && Hover.Can(v); start.Turns = start.Hangs && Hover.Turns(v); start.Boat = start.Landed && !start.Plane && !start.Hangs && Where.Afloat(v) && Sail.Ahead(v).sqrMagnitude > 0.5;
                if (start.Plane) { if (rangeOf != v.id || Math.Abs(v.totalMass - rangeAt) > 0.01 * v.totalMass) { rangeOf = v.id; rangeAt = v.totalMass; range = Flight.Range(v, start.At, kind.Wings); } start.Range = range; }
            }
            shipKey = start.At?.Name + start.Landed + start.Plane + start.Car + start.Hangs + start.Boat + ship.Chutes + "/" + ship.Shields + "/" + Math.Round(ship.Speed / 25) + "/" + (start.Path != null ? Math.Round(start.Path.E * 30) + "/" + Math.Round(start.Path.PeR / 2e4) : "");
        }

        static Guid rangeOf; static double rangeAt, range;

        /// <summary>
        /// (0.1.2) Flat ground beside the space center: 3.6 km west of it, clear of its buildings, and where that is water or a slope, the first good place going round it.
        /// (In meters. In degrees, as until 0.1.1, it was 38 km away on a world as large as the Earth.)
        /// </summary>
        static void Beside(World h, out double la, out double lo)
        {
            Pad(out double a, out double o); la = a; lo = o; double best = double.MaxValue;
            for (int n = 0; n < 24 && best > 4; n++)
            {
                AutopilotMod.Strip.Go(h.Radius, a, o, 277.9 + 30 * ((n % 12 + 1) / 2) * ((n & 1) == 0 ? 1 : -1), 3594 + 1800 * (n / 12), out double y, out double x);
                double bad = SkyNow.SlopeAt(h, y, x) + (h.Sea && SkyNow.GroundAt(h, y, x) < 2 ? 90 : 0) + 0.1 * n; if (bad < best) { best = bad; la = y; lo = World.Wrap(x); }
            }
        }

#if DEV
        /// <summary>(Development build) Where that is now, how far from the pad, and where it was until 0.1.1.</summary>
        public static string BesideNow()
        {
            World h = SkyNow.Of(FlightGlobals.GetHomeBody()); if (h == null) return "no home yet"; Pad(out double a, out double o); Beside(h, out double la, out double lo);
            double far(double y, double x) { double f = Math.PI / 180, d = Math.Sin((y - a) * f / 2), e = Math.Sin((x - o) * f / 2); return 2 * h.Radius * Math.Asin(Math.Sqrt(d * d + Math.Cos(a * f) * Math.Cos(y * f) * e * e)); }
            return h.Name + ", radius " + h.Radius.ToString("F0") + " m: " + la.ToString("F4") + ", " + lo.ToString("F4") + ", " + far(la, lo).ToString("F0") + " m from the pad, slope " + SkyNow.SlopeAt(h, la, lo).ToString("F1") + ", ground " + SkyNow.GroundAt(h, la, lo).ToString("F0") + " m; until 0.1.1 " + far(a + 0.047, o - 0.34).ToString("F0") + " m from it";
        }
#endif

        static void Pad(out double la, out double lo) { la = -0.0972; lo = -74.5577; try { if (SpaceCenter.Instance != null) { la = SpaceCenter.Instance.Latitude; lo = SpaceCenter.Instance.Longitude; } } catch (Exception) { } }

        static void Look()
        {
            var all = new List<Other>();
            try
            {
                if (HighLogic.LoadedSceneIsFlight)
                {
                    foreach (Vessel v in FlightGlobals.Vessels)
                        if (v != null && v != FlightGlobals.ActiveVessel && (Real(v.vesselType) || v.vesselType == VesselType.SpaceObject && v.DiscoveryInfo != null && v.DiscoveryInfo.HaveKnowledgeAbout(DiscoveryLevels.StateVectors))) all.Add(new Other { Id = v.id, Name = v.GetDisplayName(), At = SkyNow.Of(v.mainBody), Down = v.LandedOrSplashed, Flag = v.vesselType == VesselType.Flag, Lat = v.latitude, Lon = v.longitude, Path = v.LandedOrSplashed || v.orbit == null ? null : SkyNow.PathOf(v) });
                }
                else if (HighLogic.CurrentGame != null && HighLogic.CurrentGame.flightState != null)
                    foreach (ProtoVessel p in HighLogic.CurrentGame.flightState.protoVessels)
                    {
                        if (p == null || p.orbitSnapShot == null || !Real(p.vesselType) && !(p.vesselType == VesselType.SpaceObject && Followed(p))) continue;
                        bool down = p.landed || p.splashed; CelestialBody b = FlightGlobals.Bodies[p.orbitSnapShot.ReferenceBodyIndex];
                        all.Add(new Other { Id = p.vesselID, Name = KSP.Localization.Localizer.Format(p.vesselName), At = SkyNow.Of(b), Down = down, Flag = p.vesselType == VesselType.Flag, Lat = p.latitude, Lon = World.Wrap(p.longitude), Path = down ? null : SkyNow.PathOf(p.orbitSnapShot.Load(), Planetarium.GetUniversalTime()) });
                    }
            }
            catch (Exception x) { Say.Warn(x.Message); }
            all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)); others = all;
        }

        // ---- the places with a name on the chosen world: the space center, the game's other launch sites, and its biomes

        sealed class Site { public string Name; public double Lat, Lon; public int Biome = -1; }
        const int Rows = 60, Across = 120;
        static World sitesOf; static readonly List<Site> sites = new List<Site>(); static int[] grid;
        static void Sites()
        {
            if (sitesOf == chosen) return; sitesOf = chosen; sites.Clear(); grid = null; CelestialBody b = SkyNow.Body(chosen); if (b == null || !chosen.Ground) return;
            if (chosen == SkyNow.Of(FlightGlobals.GetHomeBody())) { Beside(chosen, out double la, out double lo); sites.Add(new Site { Name = "Space Center", Lat = la, Lon = lo }); }
            try
            {
                if (PSystemSetup.Instance != null && PSystemSetup.Instance.LaunchSites != null)
                    foreach (LaunchSite s in PSystemSetup.Instance.LaunchSites)
                        if (s != null && s.Body == b && s.spawnPoints != null && s.spawnPoints.Length > 0 && s.spawnPoints[0].latlonaltSet) sites.Add(new Site { Name = KSP.Localization.Localizer.Format(PSystemSetup.Instance.GetLaunchSiteDisplayName(s.name)), Lat = s.spawnPoints[0].latitude, Lon = World.Wrap(s.spawnPoints[0].longitude) });
                // (an airfield that is no launch site in this game)
                foreach (Strip s in Fields.Built(chosen)) { s.Spot(0.5 * s.Long, 0, out double la, out double lo); if (s.Name.Length > 5 && !sites.Exists(x => chosen.Apart(x.Lat, x.Lon, la, lo) < 12000)) sites.Add(new Site { Name = char.ToUpper(s.Name[4]) + s.Name.Substring(5), Lat = la, Lon = lo }); }
            }
            catch (Exception x) { Say.Warn(x.Message); }
            try
            {
                CBAttributeMapSO map = b.BiomeMap; if (map == null || map.Attributes == null) return; grid = new int[Rows * Across]; var many = new int[map.Attributes.Length];
                for (int y = 0; y < Rows; y++) for (int x = 0; x < Across; x++) { int n = Array.IndexOf(map.Attributes, map.GetAtt(((y + .5) * 180 / Rows - 90) * Math.PI / 180, ((x + .5) * 360 / Across - 180) * Math.PI / 180)); grid[y * Across + x] = n; if (n >= 0) many[n]++; }
                var them = new List<Site>(); for (int n = 0; n < many.Length; n++) if (many[n] > 0) them.Add(new Site { Name = ScienceUtil.GetBiomedisplayName(b, map.Attributes[n].name), Biome = n });
                if (chosen.Sea) them.RemoveAll(s => map.Attributes[s.Biome].name == "Water"); them.Sort((p, q) => string.Compare(p.Name, q.Name, StringComparison.CurrentCultureIgnoreCase)); sites.AddRange(them);
            }
            catch (Exception x) { Say.Warn(x.Message); grid = null; }
        }

        /// <summary>A place chosen by its name. In a biome: well inside it, flat, dry, by day where it has such a place, and as near the equator as that goes (the cheapest to reach).</summary>
        static void Pick(Site s, string way)
        {
            double la = s.Lat, lo = s.Lon;
            if (s.Biome < 0) SkyNow.Flat(chosen, ref la, ref lo, 400);
            else if (grid != null)
            {
                var them = new List<KeyValuePair<double, int>>(); double when = There();
                for (int y = 0; y < Rows; y++)
                    for (int x = 0; x < Across; x++)
                    {
                        if (grid[y * Across + x] != s.Biome) continue; int same = 0; for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) if (y + j >= 0 && y + j < Rows && grid[(y + j) * Across + (x + i + Across) % Across] == s.Biome) same++;
                        double la0 = (y + .5) * 180 / Rows - 90;
                        them.Add(new KeyValuePair<double, int>(Math.Abs(la0) / 12 - same + (chosen.SunOver(la0, (x + .5) * 360 / Across - 180, when) < 12 ? 6 : 0), y * Across + x));
                    }
                them.Sort((p, q) => p.Key.CompareTo(q.Key)); double least = double.MaxValue;
                for (int n = 0; n < them.Count && n < 24; n++)
                {
                    double y = (them[n].Value / Across + .5) * 180 / Rows - 90, x = (them[n].Value % Across + .5) * 360 / Across - 180; SkyNow.Flat(chosen, ref y, ref x, Math.Min(6000, chosen.Radius * .01));
                    double off = SkyNow.SlopeAt(chosen, y, x) + .3 * (them[n].Key - them[0].Key) + (chosen.Sea && SkyNow.GroundAt(chosen, y, x) <= 0 ? 90 : 0); if (off < least) { least = off; la = y; lo = x; } if (off < 2.5) break;
                }
            }
            want = Want.Land; spot = true; lat = la; lon = lo; place = s.Name; how = way;
            if (atlas.To(new Rect(0f, 0f, 1f, 1f), la, lo) is Vector2 p && (p.x < .05f || p.x > .95f || p.y < .05f || p.y > .95f)) { atlas.Lat = la; atlas.Lon = lo; }
        }

        /// <summary>An asteroid or comet being tracked: only of those is the orbit known.</summary>
        static bool Followed(ProtoVessel p) => p.discoveryInfo != null && int.TryParse(p.discoveryInfo.GetValue("state") ?? "", out int n) && ((DiscoveryLevels)n & DiscoveryLevels.StateVectors) != 0;
        static bool Real(VesselType t) => t != VesselType.Debris && t != VesselType.SpaceObject && t != VesselType.Unknown && t != VesselType.EVA && t != VesselType.DroppedPart && t != VesselType.DeployedScienceController && t != VesselType.DeployedSciencePart && t != VesselType.DeployedGroundPart;

        // ---------------------------------------------------------------- drawn

        static GUIStyle row, key, big, tag, right, small, line, ghost, tick; static GUISkin made4;
        static readonly List<Rect> named = new List<Rect>();
        /// <summary>A name beside a mark: to its right, or wherever else round it no other name stands; else none.</summary>
        static void Name(Vector2 p, float off, string name, Rect within, bool must = false)
        {
            Vector2 s = tag.CalcSize(new GUIContent(name)); s.y = 14f; Rect r = default; bool free = false;
            foreach (Vector2 q in new[] { new Vector2(p.x + off, p.y - 7f), new Vector2(p.x - off - s.x, p.y - 7f), new Vector2(p.x - s.x * .5f, p.y + off), new Vector2(p.x - s.x * .5f, p.y - off - 14f) })
            {
                r = new Rect(q.x, q.y, s.x, s.y); free = r.x >= within.x && r.xMax <= within.xMax && r.y >= within.y && r.yMax <= within.yMax; foreach (Rect o in named) if (free && o.Overlaps(r)) free = false; if (free) break;
            }
            if (!free) { if (!must) return; r = new Rect(p.x + off, p.y - 7f, s.x, s.y); }
            named.Add(r); Color was = GUI.color; GUI.color = new Color(0f, 0f, 0f, .85f); GUI.Label(new Rect(r.x + 1f, r.y + 1f, s.x + 4f, 16f), name, tag); GUI.color = was; GUI.Label(new Rect(r.x, r.y, s.x + 4f, 16f), name, tag);
        }
        static void Styles()
        {
            if (row != null && made4 == GUI.skin) return; made4 = GUI.skin;
            Color ink = new Color(.90f, .92f, .95f);
            Texture2D Plain(Color fill, Color edge) { var t = new Texture2D(8, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point }; for (int y = 0; y < 4; y++) for (int x = 0; x < 8; x++) t.SetPixel(x, y, x < 3 ? edge : fill); t.Apply(); return t; }
            void Say3(GUIStyleState s, Texture2D back, Color c) { s.background = back; s.textColor = c; }
            Texture2D none = Plain(Color.clear, Color.clear), over = Plain(new Color(1f, 1f, 1f, .08f), new Color(1f, 1f, 1f, .08f)), on = Plain(new Color(.35f, 1f, .55f, .16f), new Color(.35f, 1f, .55f, .95f));
            row = new GUIStyle { alignment = TextAnchor.MiddleLeft, fontSize = 12, font = GUI.skin.button.font, border = new RectOffset(3, 1, 0, 0), padding = new RectOffset(8, 4, 3, 3), margin = new RectOffset(0, 0, 1, 1), wordWrap = false, richText = true, clipping = TextClipping.Clip };
            Say3(row.normal, none, ink); Say3(row.hover, over, Color.white); Say3(row.active, over, Color.white); Say3(row.onNormal, on, Color.white); Say3(row.onHover, on, Color.white); Say3(row.onActive, on, Color.white);
            key = new GUIStyle(row) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(6, 6, 3, 3), margin = new RectOffset(0, 4, 2, 2) }; Texture2D plate = Plain(new Color(.16f, .19f, .24f, .85f), new Color(.16f, .19f, .24f, .85f)), lit = Plain(new Color(.25f, .30f, .38f, .95f), new Color(.25f, .30f, .38f, .95f)); Say3(key.normal, plate, ink); Say3(key.hover, lit, Color.white); Say3(key.active, lit, Color.white);
            big = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, wordWrap = false, richText = true }; tag = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = false, padding = new RectOffset(0, 0, 0, 0), richText = true };
            right = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, wordWrap = false, richText = true, fontSize = 12, padding = new RectOffset(0, 0, 1, 1), margin = new RectOffset(0, 0, 0, 0) }; small = new GUIStyle(right) { alignment = TextAnchor.MiddleLeft };
            // (beside a field or a button, which stand a little lower)
            line = new GUIStyle(small) { margin = new RectOffset(0, 0, 5, 3), fixedHeight = 24f };
            foreach (GUIStyle s in new[] { big, tag, right, small, line }) s.normal.textColor = s.hover.textColor = ink;
            tick = new GUIStyle(GUI.skin.toggle) { fontSize = 12, wordWrap = false };
            ghost = new GUIStyle(GUI.skin.textField); foreach (GUIStyleState s in new[] { ghost.normal, ghost.hover, ghost.focused, ghost.active }) { s.background = null; s.textColor = Color.white; }
        }

#if DEV
        static Action<Rect> Timed(Action<Rect> draw) => room => { Took.On(); try { draw(room); } finally { Took.Off(); } };
#else
        static Action<Rect> Timed(Action<Rect> draw) => draw;
#endif

        static void Draw(Rect room)
        {
            if (box == null || chosen == null) return;
            // (a click beside a field, or on a button, ends the typing: the field would keep the keyboard, and the game's own keys with it)
            if (Event.current.type == EventType.MouseDown || Event.current.type == EventType.KeyDown && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)) GUIUtility.keyboardControl = 0;
            Styles();
            GUILayout.BeginArea(new Rect(0f, 0f, Side, room.height)); Places(); GUILayout.EndArea();
            // (a plain group: the areas laid out in it would otherwise lie three deep, which the game's GUI loses count of)
            GUI.BeginGroup(new Rect(Side + 10f, 0f, Mid, room.height)); try { Middle(); } finally { GUI.EndGroup(); }
            float x = Side + Mid + 22f; GUILayout.BeginArea(new Rect(x, 0f, room.width - x, room.height)); TripSide(room.width - x, room.height); GUILayout.EndArea();
        }

        static bool Tab(bool on, string name, float w) => GUILayout.Toggle(on, name, GUI.skin.button, GUILayout.Width(w), GUILayout.Height(24f)) && !on;

        static void Places()
        {
            GUILayout.BeginHorizontal(); if (Tab(tab == 0, "Worlds", 90f)) tab = 0; if (Tab(tab == 1, "Craft", 90f)) tab = 1; GUILayout.EndHorizontal();
            rollA = GUILayout.BeginScrollView(rollA, false, true);
            if (tab == 0)
            {
                void One(World w, int deep)
                {
                    bool on = w == chosen && want != Want.Meet && want != Want.Dock;
                    if (GUILayout.Toggle(on, "      " + new string(' ', deep * 4) + w.Short, row) && !on) { if (want == Want.Meet || want == Want.Dock) want = Want.Orbit; Choose(w); }
                    if (Event.current.type == EventType.Repaint) { Rect r = GUILayoutUtility.GetLastRect(); float s = w.Over == null ? 11f : deep > 0 ? 6f : 8f; Color was = GUI.color; GUI.color = Chart.Tint(w); GUI.DrawTexture(new Rect(r.x + 9f + deep * 13f, r.center.y - s / 2, s, s), atlas.Mark); GUI.color = was; }
                    foreach (World m in w.Moons) One(m, w.Over == null ? 0 : deep + 1);
                }
                if (SkyNow.All.Middle != null) One(SkyNow.All.Middle, 0);
            }
            else
            {
                int n = 0; World under = null;
                foreach (World w in SkyNow.All.All) foreach (Other o in others)
                {
                    if (o.At != w || o.Down || o.Path == null) continue; n++;
                    if (under != w) { under = w; GUILayout.Label(w.Short, tag); }
                    bool on = o.Id == craft && (want == Want.Meet || want == Want.Dock);
                    if (GUILayout.Toggle(on, o.Name, row) && !on) { craft = o.Id; Choose(o.At); if (want != Want.Dock) want = Want.Meet; view = 0; round = o.At; }
                }
                if (n == 0) GUILayout.Label("None in orbit", tag);
            }
            GUILayout.EndScrollView();
        }

        static void Middle()
        {
            bool meets = want == Want.Meet || want == Want.Dock; Other to = meets ? others.Find(o => o.Id == craft) : null;
            GUILayout.BeginArea(new Rect(0f, 0f, Mid, 28f)); GUILayout.BeginHorizontal(GUILayout.Height(26f));
            string facts = meets ? "" : (chosen.Over != null ? "   <size=12><color=#b8c4d4>" + (chosen.Gravity / 9.80665).ToString(chosen.Gravity < 1 ? "0.000" : "0.00") + " g" + (chosen.Air > 0 ? "   air to " + (chosen.Air / 1000).ToString("0") + " km" : chosen.Ground ? "   no air" : "") + "</color></size>" : "");
            GUILayout.Label((meets && to != null ? to.Name : chosen.Short) + facts, big); GUILayout.FlexibleSpace();
            if (Tab(view == 0, "Chart", 70f)) view = 0; if (chosen.Ground && Tab(view == 1, "Map", 70f)) view = 1;
            GUILayout.EndHorizontal(); GUILayout.EndArea();
            if (!chosen.Ground) view = 0;
            var at = new Rect(0f, 30f, Mid, Pic); if (view == 0) ChartIn(at); else MapIn(at);
            GUILayout.BeginArea(new Rect(0f, 38f + Pic, Mid, 136f)); Choices(to); GUILayout.EndArea();
        }

        static void ChartIn(Rect at)
        {
            Texture2D p = chart.Picture; if (Event.current.type == EventType.Repaint) { if (p != null) GUI.DrawTexture(at, p, ScaleMode.StretchToFill, false); else { GUI.color = new Color(.035f, .042f, .06f); GUI.DrawTexture(at, Texture2D.whiteTexture); GUI.color = Color.white; } }
            if (p != null)
            {
                float k = at.width / p.width; Vector2 mouse = Event.current.mousePosition; Chart.Dot near = null; float best = 15f; bool paint = Event.current.type == EventType.Repaint;
                if (paint) { named.Clear(); foreach (Chart.Dot d in chart.Dots) if (d.World != null) named.Add(new Rect(at.x + d.At.x * k - 5f, at.y + d.At.y * k - 5f, 10f, 10f)); foreach (Chart.Dot d in chart.Dots) if (d.World != null && d.World == chosen) Name(at.position + d.At * k, d.Size * k + 5f, "<b>" + d.World.Short + "</b>", at, true); }
                foreach (Chart.Dot d in chart.Dots)
                {
                    Vector2 q = at.position + d.At * k; float off = (q - mouse).magnitude; if (d.World != null && off < best) { best = off; near = d; }
                    if (paint && d.World != null && d.World != chosen) { GUI.color = new Color(.82f, .86f, .92f); Name(q, d.Size * k + 5f, d.World.Short, at); GUI.color = Color.white; }
                }
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && near != null)
                {
                    int twice = Event.current.clickCount; World w = near.World; World was = round; if (w != chosen || want == Want.Meet || want == Want.Dock) { if (want == Want.Meet || want == Want.Dock) want = Want.Orbit; Choose(w); round = was; }
                    if (twice > 1 && w.Moons.Count > 0) round = w; Event.current.Use();
                }
            }
            if (round.Over != null && GUI.Button(new Rect(at.x + 6f, at.y + 6f, 86f, 22f), "< " + round.Over.Short, key)) round = round.Over;
            else if (round != chosen && chosen.Moons.Count > 0 && GUI.Button(new Rect(at.x + 6f, at.yMax - 28f, 150f, 22f), chosen.Short + "'s moons", key)) round = chosen;
        }

        static void MapIn(Rect at)
        {
            Sites(); var map = new Rect(at.x, at.y, at.width, at.width / 2f); atlas.When = There(); atlas.Draw(map);
            if (Event.current.type == EventType.Repaint)
            {
                GUI.BeginGroup(map); var own = new Rect(0f, 0f, map.width, map.height);
                void Mark(double la, double lo, Color c, float s, string name) { Vector2 p = atlas.To(own, la, lo); if (!own.Contains(p)) return; GUI.color = new Color(0f, 0f, 0f, .7f); GUI.DrawTexture(new Rect(p.x - s / 2 - 1.5f, p.y - s / 2 - 1.5f, s + 3f, s + 3f), atlas.Mark); GUI.color = c; GUI.DrawTexture(new Rect(p.x - s / 2, p.y - s / 2, s, s), atlas.Mark); GUI.color = Color.white; if (name != null) Name(p, s / 2 + 5f, name, own); }
                named.Clear(); if (want == Want.Land && spot) { Vector2 q = atlas.To(own, lat, lon); named.Add(new Rect(q.x - 8f, q.y - 8f, 16f, 16f)); }
                Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
                if (v != null && SkyNow.Of(v.mainBody) == chosen)
                {
                    if (!v.LandedOrSplashed) { Conic c = SkyNow.PathOf(v); double now = Planetarium.GetUniversalTime(), far = c.Alpha > 0 ? Math.Min(c.Period * 1.5, 40000) : 6000; for (int i = 1; i < 130; i++) { double t = now + far * i / 130; V3 r = c.PlaceAt(t); if (r.Size < chosen.Radius || r.Size > chosen.Reach) break; chosen.Under(r, t, out double la, out double lo); Mark(la, lo, new Color(.45f, .85f, 1f, .8f), 2.5f, null); } }
                    Mark(v.latitude, v.longitude, new Color(.45f, .85f, 1f), 7f, null);
                }
                foreach (Site s in sites) if (s.Biome < 0) Mark(s.Lat, s.Lon, new Color(1f, .85f, .4f), 6f, s.Name);
                foreach (Other o in others) if (o.Down && o.At == chosen) Mark(o.Lat, o.Lon, o.Flag ? new Color(1f, 1f, 1f) : new Color(.8f, .7f, 1f), 5f, atlas.Near > 3f ? o.Name : null);
                if (want == Want.Land && spot) { Vector2 p = atlas.To(own, lat, lon); if (own.Contains(p)) { GUI.color = new Color(.35f, 1f, .55f); GUI.DrawTexture(new Rect(p.x - 9f, p.y - 1f, 18f, 2f), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(p.x - 1f, p.y - 9f, 2f, 18f), Texture2D.whiteTexture); GUI.color = Color.white; } }
                GUI.EndGroup();
            }
            if (atlas.Pointer(map, out double clat, out double clon)) { want = Want.Land; spot = true; lat = clat; lon = clon; place = ""; how = "at"; double within = Math.Min(2500, 360.0 / atlas.Near / map.width * 1.5 * Math.PI / 180 * chosen.Radius); SkyNow.Flat(chosen, ref lat, ref lon, within); }
            // what is under the pointer, or the spot chosen; and the places there are to go to
            bool over = map.Contains(Event.current.mousePosition); double sla = lat, slo = lon; if (over) atlas.From(map, Event.current.mousePosition, out sla, out slo);
            GUILayout.BeginArea(new Rect(at.x, map.yMax + 6f, at.width, at.yMax - map.yMax - 6f));
            GUILayout.Label(over || spot && want == Want.Land ? Spelled(sla, slo) : " ", tag);
            rollD = GUILayout.BeginScrollView(rollD, GUIStyle.none); int across = 0; GUILayout.BeginHorizontal();
            void Go(Site s, string way) { if (across > 0 && across % 3 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); } across++; bool on = want == Want.Land && spot && place == s.Name && how == way; GUI.color = on ? new Color(.5f, 1f, .65f) : Color.white; if (GUILayout.Button(s.Name, key, GUILayout.Width(160f))) Pick(s, way); GUI.color = Color.white; }
            void Next() { if (across == 0) return; across = 0; GUILayout.EndHorizontal(); GUILayout.Space(6f); GUILayout.BeginHorizontal(); }
            foreach (Site s in sites) if (s.Biome < 0) Go(s, "at");
            foreach (Other o in others) if (o.Down && o.At == chosen) { double off = 130 / chosen.Radius * 180 / Math.PI; Go(new Site { Name = o.Name, Lat = o.Lat, Lon = o.Lon + off / Math.Max(.1, Math.Cos(o.Lat * Math.PI / 180)) }, "by"); }
            Next(); foreach (Site s in sites) if (s.Biome >= 0) Go(s, "in");
            GUILayout.FlexibleSpace(); GUILayout.EndHorizontal(); GUILayout.EndScrollView(); GUILayout.EndArea();
        }

        /// <summary>When the craft gets to the chosen world: by the trip as reckoned; to a moon of the world it is at, by the usual way; else now.</summary>
        static double There()
        {
            double now = Planetarium.GetUniversalTime(), t = double.NaN;
            if (legs != null && box != null) foreach (Leg l in legs) if (!l.Lost && l.Stop < box.Trip.Stops.Count && box.Trip.Stops[l.Stop].World == chosen.Name) t = l.When + l.Takes;
            if (!double.IsNaN(t)) return Math.Max(now, t);
            World here = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? SkyNow.Of(FlightGlobals.ActiveVessel.mainBody) : SkyNow.Of(FlightGlobals.GetHomeBody());
            return here != null && chosen.Over == here ? now + 0.5 * new Conic(here.Mu, new V3(here.Radius + here.Low, 0, 0), new V3(0, Astro.SpeedBetween(here.Mu, here.Radius + here.Low, chosen.Path.PeR), 0), 0).Period : now;
        }

        static double saidLat = double.NaN, saidLon, saidAt; static string said = "";
        static string Spelled(double la, double lo)
        {
            double when = There(); if (la == saidLat && lo == saidLon && Math.Abs(when - saidAt) < Math.Max(1, Math.Abs(chosen.Day) / 360)) return said;
            saidLat = la; saidLon = lo; saidAt = when; string biome = "";
            try { CelestialBody b = SkyNow.Body(chosen); if (b.BiomeMap != null) biome = "    " + ScienceUtil.GetBiomedisplayName(b, ScienceUtil.GetExperimentBiome(b, la, lo)); } catch (Exception) { }
            double h = SkyNow.GroundAt(chosen, la, lo); bool wet = chosen.Sea && h <= 0;
            return said = Deg(la, "N", "S") + "  " + Deg(lo, "E", "W") + "    " + (wet ? "sea" : h.ToString("N0") + " m up    " + SkyNow.SlopeAt(chosen, la, lo).ToString("0") + "° slope") + biome + (chosen.SunOver(la, lo, when) < 0 ? "    night" : "");
        }
        static string Deg(double v, string pos, string neg) => Math.Abs(v).ToString("0.00", CultureInfo.InvariantCulture) + "° " + (v >= 0 ? pos : neg);

        static string Field(string name, string value, string unit, string hint)
        {
            GUILayout.Label(name, line, GUILayout.ExpandWidth(false)); GUILayout.Space(4f); GUI.SetNextControlName("ap" + name); string v = GUILayout.TextField(value, 9, GUILayout.Width(62f), GUILayout.Height(24f));
            if (value.Length == 0 && Event.current.type == EventType.Repaint && GUI.GetNameOfFocusedControl() != "ap" + name) { Rect r = GUILayoutUtility.GetLastRect(); GUI.color = new Color(1f, 1f, 1f, .45f); GUI.Label(r, hint, ghost); GUI.color = Color.white; }
            GUILayout.Label(unit, line, GUILayout.ExpandWidth(false)); GUILayout.Space(14f); return v;
        }
        static double Number(string s) => double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN;

        static void Choices(Other to)
        {
            bool meets = want == Want.Meet || want == Want.Dock;
            GUILayout.BeginHorizontal();
            if (meets) { if (Tab(want == Want.Meet, "Fly beside", 110f)) want = Want.Meet; if (Tab(want == Want.Dock, "Dock", 110f)) want = Want.Dock; }
            else { if (Tab(want == Want.Orbit, "Orbit", 100f)) { want = Want.Orbit; view = 0; } if (chosen.Ground && Tab(want == Want.Land, start != null && chosen == start.At && start.Landed ? start.Car ? "Drive there" : start.Plane || start.Hangs ? "Fly there" : start.Boat ? "Sail there" : "Land" : "Land", 100f)) { want = Want.Land; view = 1; } if (chosen.Over != null && Tab(want == Want.Pass, "Fly by", 100f)) { want = Want.Pass; view = 0; } }
            GUILayout.EndHorizontal(); GUILayout.Space(6f);
            GUILayout.BeginHorizontal(GUILayout.Height(26f)); string wrong = "";
            if (!meets)
            {
                string normal = (chosen.Low / 1000).ToString("0", CultureInfo.InvariantCulture);
                if (want == Want.Orbit) { low = Field("Height", low, "km", normal); high = Field("to", high, "km", low.Length > 0 ? low : normal); tilt = Field("Tilt", tilt, "°", "any"); }
                else if (want == Want.Pass) { low = Field("Height", low, "km", normal); }
                else if (spot) { GUILayout.Label(place.Length > 0 ? place : Deg(lat, "N", "S") + "  " + Deg(lon, "E", "W"), line, GUILayout.ExpandWidth(false)); GUILayout.Space(10f); if (GUILayout.Button("Anywhere flat", GUILayout.Width(120f), GUILayout.Height(24f))) { spot = false; place = ""; } }
                else GUILayout.Label("Anywhere flat, or click a spot on the map", line);
                double l = Number(low) * 1000, floor = chosen.Clear - chosen.Radius;
                if (want != Want.Land && low.Trim().Length > 0) wrong = double.IsNaN(l) ? "?" : l < floor ? "At least " + Math.Ceiling(floor / 1000) + " km" : l + chosen.Radius > chosen.Reach * .9 ? "Too high" : "";
            }
            else if (to == null) wrong = "Pick a craft";
            GUILayout.FlexibleSpace(); GUILayout.EndHorizontal(); GUILayout.Space(4f);
            GUILayout.BeginHorizontal(); bool was = GUI.enabled; GUI.enabled = wrong.Length == 0;
            if (GUILayout.Button("Add to trip", GUILayout.Width(150f), GUILayout.Height(30f))) Add(to);
            GUI.enabled = was && !Homes(); if (GUILayout.Button("Home", GUILayout.Width(90f), GUILayout.Height(30f))) GoHome();
            GUI.enabled = was; if (wrong.Length > 1) { GUILayout.Space(6f); GUILayout.Label("<color=#ffb050>" + wrong + "</color>", line); } GUILayout.EndHorizontal();
        }

        static void Add(Other to)
        {
            var s = new Stop { Want = want, World = chosen.Name };
            if (to != null) { s.Craft = to.Id; s.CraftName = to.Name; s.World = ""; }
            else if (want == Want.Land) { if (spot) { s.Spot = true; s.Lat = lat; s.Lon = lon; s.Place = place; s.How = how; } }
            else
            {
                double l = Number(low) * 1000, h = Number(high) * 1000, t = Number(tilt); if (!double.IsNaN(l)) { s.Low = l; s.High = double.IsNaN(h) ? l : Math.Max(l, h); if (!double.IsNaN(h) && h < l) s.Low = h; }
                else if (!double.IsNaN(h)) s.Low = s.High = h; if (!double.IsNaN(t) && want == Want.Orbit) s.Tilt = Math.Max(0, Math.Min(180, t));
            }
            Put(s);
        }
        static void Put(Stop s) { if (box.Trip.Now == null) { box.Trip.Stops.Clear(); box.Trip.On = 0; box.Notes.Fresh(); } box.Trip.Stops.Add(s); Changed(); }

        /// <summary>The trip ends at home already.</summary>
        static bool Homes() { List<Stop> all = box.Trip.Stops; return box.Trip.Now != null && all[all.Count - 1].Want == Want.Land && all[all.Count - 1].World == SkyNow.Of(FlightGlobals.GetHomeBody())?.Name; }
        static void GoHome()
        {
            World h = SkyNow.Of(FlightGlobals.GetHomeBody()); if (h == null) return; Beside(h, out double la, out double lo); SkyNow.Flat(h, ref la, ref lo, 400);
            Put(new Stop { Want = Want.Land, World = h.Name, Spot = true, Lat = la, Lon = lo, Place = "Space Center" });
        }

        /// <summary>In the hangar: into every one the craft has (two may sit on it, one on each side, and either may be taken off again), and a step for Ctrl+Z.</summary>
        static void Changed()
        {
            if (!HighLogic.LoadedSceneIsEditor || EditorLogic.fetch == null) return;
            if (EditorLogic.fetch.ship != null) foreach (Part p in EditorLogic.fetch.ship.parts) foreach (PartModule m in p.Modules) if (m is ModuleAutopilot a && a.Box != box) a.Box.Trip.Take(box.Trip);
            EditorLogic.fetch.SetBackup();
        }

        // ---------------------------------------------------------------- the trip

        static void TripSide(float wide, float tall)
        {
            Trip trip = box.Trip; GUILayout.Label("Trip", big, GUILayout.Height(26f));
            rollB = GUILayout.BeginScrollView(rollB, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.Height(Mathf.Clamp(trip.Stops.Count * 25f + 14f, 38f, 150f)));
            GUILayout.Space(4f); if (trip.Stops.Count == 0) GUILayout.Label("Empty", small);
            int gone = -1, up = -1;
            for (int i = 0; i < trip.Stops.Count; i++)
            {
                GUILayout.BeginHorizontal(); bool past = i < trip.On; string c = past ? "#7f8894" : i == trip.On && box.On ? "#59ff8c" : "#ffffff";
                GUILayout.Label("<color=" + c + ">" + (i + 1) + "  " + trip.Stops[i].Said(n => SkyNow.All.Named(n)?.Told ?? n) + "</color>", small, GUILayout.Width(wide - 82f)); GUILayout.FlexibleSpace();
                if (!past && i > trip.On && GUILayout.Button("▲", key, GUILayout.Width(22f), GUILayout.Height(21f))) up = i;
                if (GUILayout.Button("×", key, GUILayout.Width(22f), GUILayout.Height(21f))) gone = i; GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            if (up > 0) { Stop s = trip.Stops[up]; trip.Stops.RemoveAt(up); trip.Stops.Insert(up - 1, s); Again(up - 1); }
            if (gone >= 0) { bool now = gone == trip.On; trip.Stops.RemoveAt(gone); if (gone < trip.On) trip.On--; if (now) Again(gone); Changed(); }

            GUILayout.BeginHorizontal(); foreach (Haste h in new[] { Haste.Cheap, Haste.Even, Haste.Fast }) if (Tab(trip.Haste == h, h == Haste.Cheap ? "Cheapest" : h == Haste.Even ? "Balanced" : "Fastest", (wide - 16f) / 3f)) { trip.Haste = h; Changed(); } GUILayout.EndHorizontal();
            bool lands = false; for (int i = 0; i + 1 < trip.Stops.Count; i++) lands |= trip.Stops[i].Want == Want.Land; if (lands) { bool s = GUILayout.Toggle(trip.Straight, "Keep going after landing", tick); if (s != trip.Straight) { trip.Straight = s; Changed(); } }
            GUILayout.Space(6f);

            double need = 0, now2 = Planetarium.GetUniversalTime(); bool lost = false;
            rollC = GUILayout.BeginScrollView(rollC, GUILayout.ExpandHeight(true));
            if (legs != null && trip.Now != null)
            {
                foreach (Leg l in legs)
                {
                    lost |= l.Lost; need += l.Speed; GUILayout.BeginHorizontal(); GUILayout.Label(l.Lost ? "<color=#ffb050>" + l.What + "</color>" : l.What, small); GUILayout.FlexibleSpace(); if (!l.Lost) GUILayout.Label(l.Far > 0 ? Say.Far(l.Far) : "<b>" + l.Speed.ToString("N0") + "</b> m/s", right); GUILayout.Space(8f); GUILayout.EndHorizontal();
                    if (l.Path != null) { double wait = l.Leaves - now2; GUILayout.Label("<color=#9fb0c4>" + (wait > 3600 ? "leaves in " + Say.Long(wait) + ", " : "") + Say.Long(l.Takes) + " on the way</color>", tag); GUILayout.Space(3f); }
                }
            }
            else if (work != null) GUILayout.Label("Working it out", small);
            GUILayout.EndScrollView();
            if (legs != null && trip.Now != null && !lost && ship != null)
            {
                double fly = 0, space = 0; foreach (Leg l in legs) { if (l.What == "Fly there") fly += l.Far; if (l.Far <= 0) space += l.Speed; }
                void Two(string name, string value, string colour) { GUILayout.BeginHorizontal(); GUILayout.Space(5f); GUILayout.Label(name, small); GUILayout.FlexibleSpace(); GUILayout.Label(colour == null ? value : "<color=" + colour + ">" + value + "</color>", right); GUILayout.Space(5f); GUILayout.EndHorizontal(); }
                if (fly > 0 && start != null && !double.IsNaN(start.Range)) { Two("Fuel for", "<b>" + Say.Far(start.Range) + "</b>", start.Range >= fly ? "#59ff8c" : "#ff6a50"); }
                bool enough = ship.Speed >= need; if (space > 0) { GUILayout.BeginHorizontal(); GUILayout.Space(5f); GUILayout.Label("Needs", small); GUILayout.FlexibleSpace(); GUILayout.Label("<b>" + need.ToString("N0") + "</b> m/s", right); GUILayout.Space(5f); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); GUILayout.Space(5f); GUILayout.Label("Has", small); GUILayout.FlexibleSpace(); GUILayout.Label("<color=" + (enough ? "#59ff8c" : "#ff6a50") + "><b>" + ship.Speed.ToString("N0") + "</b> m/s</color>", right); GUILayout.Space(5f); GUILayout.EndHorizontal(); }
            }
            foreach (string w in Lacks()) GUILayout.Label("<color=#ffb050>" + w + "</color>", small);
            GUILayout.Space(4f);
            if (HighLogic.LoadedSceneIsFlight) Buttons(34f); else GUILayout.Space(6f);
        }

        static void Again(int from) { if (from == box.Trip.On) { box.Notes.Fresh(); if (box.On) { if (box.Trip.Now != null) { Pilot.I.LetGo(""); Captain.I.Go(box); } else Captain.I.Stop(); } } }

        static Guid portsOf; static float portsAt = -100f; static HashSet<string> ports = new HashSet<string>();
        /// <summary>Whether one of the craft's docking ports fits one of the next craft it is to dock with (true where that isn't known).</summary>
        static bool Fits()
        {
            Stop s = box.Trip.Stops.Find(q => q.Want == Want.Dock && box.Trip.Stops.IndexOf(q) >= box.Trip.On); if (s == null) return true;
            if (s.Craft != portsOf || Time.realtimeSinceStartup - portsAt > 10f) { portsOf = s.Craft; portsAt = Time.realtimeSinceStartup; ports = Ship.PortsOf(s.Craft); }
            return ports.Count == 0 || ports.Overlaps(ship.PortKinds);
        }

        /// <summary>What the craft has not and the trip wants.</summary>
        static List<string> Lacks()
        {
            var l = new List<string>(); if (ship == null || box.Trip.Now == null) return l; bool air = false, hot = false, bare = false, dock = false, far = false, near = false, space = false; World at = start?.At;
            for (int n = box.Trip.On; n < box.Trip.Stops.Count; n++) { int i = n; Stop s = box.Trip.Stops[i]; World w = SkyNow.All.Named(s.World); if (s.Want == Want.Dock) dock = true; if (w == null) continue; if (legs != null && legs.Exists(q => q.Stop == i && q.Far > 0)) { near = true; continue; } space = true; if (s.Want == Want.Land) { if (w.Air > 0 && ship.Winged) { } else if (w.Air > 0) { air = true; hot |= Astro.Round(w.Mu, w.Radius) > 1500; } else bare = true; } if (at != null && w != at && (!w.Under(at) || ship.Charge < 40)) far = true; }
            if (air && ship.Chutes == 0) l.Add("No parachutes"); if (hot && ship.Shields == 0) l.Add("No heat shield"); if (bare && ship.Legs == 0) l.Add("No landing legs"); if (dock && ship.Ports == 0) l.Add("No docking port"); else if (dock && !Fits()) l.Add("No docking port that fits"); if (dock && !ship.Thrusters) l.Add("No RCS thrusters"); if (far && !ship.Panels && !ship.Reactor) l.Add("No solar panels");
            if (start != null && start.Landed && at != null && ship.Stages.Count > 0 && !(HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.situation == Vessel.Situations.SPLASHED))
                if (ship.LiftOff(at) < 1 && (space || !near) && !(ship.Winged && at.Air > 0)) l.Add("Too heavy to lift off");
            if (!GameSettings.DELTAV_CALCULATIONS_ENABLED) l.Add("Delta-v is off in the game's settings");
            return l;
        }

        /// <summary>Go, stop, go on: here and in the small window.</summary>
        public static void Buttons(float tall, bool plan = false)
        {
            Box b = (Open ? box : null) ?? Here(); if (b == null) return; GUILayout.BeginHorizontal();
            if (b.On && b.Notes.Waits) { if (GUILayout.Button("Go on", GUILayout.Height(tall))) Captain.I.Go(b); if (GUILayout.Button("Stop", GUILayout.Height(tall))) Captain.I.Stop(); }
            else if (b.On) { if (Warp.Hands && Pilot.I.Program != null && GUILayout.Button("Warp", GUILayout.Height(tall))) Warp.NewPart(); if (GUILayout.Button("Stop", GUILayout.Height(tall))) Captain.I.Stop(); }
            else { bool was = GUI.enabled; GUI.enabled = b.Trip.Now != null; if (GUILayout.Button("Go", GUILayout.Height(tall))) Captain.I.Go(b); GUI.enabled = was; }
            if (plan && GUILayout.Button("Plan", GUILayout.Height(tall))) { if (Open) sheet.Open = false; else Show(b); }
            GUILayout.EndHorizontal();
        }

        // ---------------------------------------------------------------- the small window: what it is doing now

        static Sheet strip; static Box stripOf; static bool stripShut, stripOurs; static float hadAt;
        public static void Strip()
        {
            Box b = Here(); if (b != null) hadAt = Time.realtimeSinceStartup;
            // (another craft, without the part: its planner is shut too, or its Go would be pressed for the wrong one)
            if (b == null || !HighLogic.LoadedSceneIsFlight) { if (strip != null && strip.Open) StripAway(); stripOf = null; if (Open && HighLogic.LoadedSceneIsFlight && Time.realtimeSinceStartup - hadAt > 1f) sheet.Open = false; return; }
            if (b != stripOf) { stripOf = b; stripShut = false; if (box != b) { box = b; legs = null; made = ""; chosen = null; if (Open) First(b); } }
            if (strip == null) { strip = new Sheet("Autopilot ", 300f, 128f, Timed(Little)) { Shade = .8f, First = new Vector2(.155f, .11f) }; strip.Closed += () => { if (stripOurs) stripOurs = false; else stripShut = true; }; }
            bool wanted = !stripShut && !Open && (b.On || b.Trip.Now != null || b.Notes.Fault.Length > 0); if (wanted && !strip.Open) strip.Open = true; else if (!wanted && strip.Open) StripAway();
        }
        public static void StripAgain() { stripShut = false; }
        // (put away while the planner is open, not shut by the player: it says so only at the end of the frame)
        static void StripAway() { stripOurs = true; strip.Open = false; }

        static void Little(Rect room)
        {
            Styles(); Box b = stripOf; if (b == null) return; Stop s = b.Trip.Now; string wrong = b.Notes.Fault;
            GUILayout.Label("<b>" + (s != null ? s.Said(n => SkyNow.All.Named(n)?.Told ?? n) : Captain.I.Says) + "</b>", small);
            GUILayout.Label(b.On ? "<color=#59ff8c>" + Captain.I.Doing + "</color>" : wrong.Length > 0 ? "<color=#ffb050>" + wrong + "</color>" : " ", small);
            GUILayout.Label(b.On ? Captain.I.Says : " ", small); GUILayout.FlexibleSpace();
            Buttons(26f, true);
        }

#if DEV
        /// <summary>(Development builds: the window opened on something, for a picture: "world=Duna want=Land view=1 lat= lon= add=1 tab=0 near=4".)</summary>
        public static string Page(string words)
        {
            Box b = Here(); if (b == null && FlightGlobals.ActiveVessel != null) { b = new Box(); Box.Tried[FlightGlobals.ActiveVessel.id] = b; } if (b == null) return "no box"; if (words == "shut") { if (Open) sheet.Open = false; return "shut"; }
            if (words == "clean") { int n = 0; foreach (GameObject o in UnityEngine.Object.FindObjectsOfType<GameObject>()) if (o != null && o.name.StartsWith("Keystone sheet: Autopilot")) { UnityEngine.Object.Destroy(o); n++; } return "windows of older builds closed: " + n; } if (!Open) Show(b);
            foreach (string w in words.Split(' '))
            {
                int e = w.IndexOf('='); if (e < 0) continue; string k = w.Substring(0, e), x = w.Substring(e + 1); double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out double d);
                if (k == "world") { World o = SkyNow.All.Named(x); if (o == null) return "no " + x; Choose(o); } else if (k == "want") want = (Want)Enum.Parse(typeof(Want), x, true); else if (k == "view") view = (int)d; else if (k == "tab") tab = (int)d; else if (k == "round") round = SkyNow.All.Named(x) ?? round;
                else if (k == "lat") { lat = d; spot = true; } else if (k == "lon") { lon = d; spot = true; } else if (k == "place") place = x.Replace('_', ' '); else if (k == "low") low = x; else if (k == "near") { atlas.Near = (float)d; atlas.Lat = lat; atlas.Lon = lon; } else if (k == "home") GoHome(); else if (k == "add") Add(want == Want.Meet || want == Want.Dock ? others.Find(q => q.Id == craft) : null); else if (k == "go") { Sites(); Site s = sites.Find(q => q.Name.Replace(' ', '_') == x); if (s == null) return "no " + x + " but " + string.Join(", ", sites.ConvertAll(q => q.Name).ToArray()); Pick(s, s.Biome >= 0 ? "in" : "at"); } else if (k == "clear") { b.Trip.Stops.Clear(); b.Trip.On = 0; } else if (k == "straight") b.Trip.Straight = d > 0; else if (k == "haste") b.Trip.Haste = (Haste)Enum.Parse(typeof(Haste), x, true); else if (k == "craft") { Look(); Other o = others.Find(q => q.Name.Replace(' ', '_').StartsWith(x, StringComparison.OrdinalIgnoreCase)); if (o == null) return "no craft " + x; craft = o.Id; Choose(o.At); want = Want.Dock; view = 0; round = o.At; }
            }
            return chosen.Name + " " + want + (spot ? " " + Deg(lat, "N", "S") + " " + Deg(lon, "E", "W") + " " + place : "") + " trip " + b.Trip.Stops.Count + " legs " + (legs != null ? legs.Count : -1);
        }
        /// <summary>(The craft in the hangar kept under a name, as its save button does it.)</summary>
        public static string Keep(string name) { string p = KSPUtil.ApplicationRootPath + "saves/" + HighLogic.SaveFolder + "/Ships/VAB/" + name + ".craft"; EditorLogic.fetch.ship.shipName = name; EditorLogic.fetch.ship.SaveShip().Save(p); return p; }
        public static string Told() { var s = new System.Text.StringBuilder(); if (legs != null) foreach (Leg l in legs) s.Append(l.What + " " + l.Speed.ToString("F0") + " m/s in " + Say.Long(l.When - Planetarium.GetUniversalTime()) + " takes " + Say.Long(l.Takes) + "; "); return s + (ship != null ? "has " + ship.Speed.ToString("F0") : "") + " | " + string.Join(", ", Lacks().ToArray()); }
#endif
    }
}
