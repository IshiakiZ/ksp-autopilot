using System;
using KSP.UI.Screens;
using Keystone;
using UnityEngine;

#if !DEV
[assembly: KSPAssembly("Autopilot", 0, 1)]
[assembly: KSPAssemblyDependency("Keystone", 0, 16)]
#endif

namespace AutopilotMod
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class AutopilotAtStart : MonoBehaviour
    {
        void Awake() { Page.Setup(); Destroy(gameObject); }
    }

    /// <summary>
    /// The parts' pictures in the hangar's list show them from the front. The game looks at a part from the side these have their backs on, and turning the parts themselves
    /// would turn them on every craft already built with them, so only the pictures are turned (0.1.1).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, false)]
    public sealed class AutopilotIcons : MonoBehaviour
    {
        const string Turned = "AutopilotTurned";

        void Start()
        {
            Quaternion round = Quaternion.Euler(0f, 180f, 0f);
            foreach (string name in new[] { "autopilotBox", "autopilotRing1", "autopilotRing2", "autopilotRing3" })
            {
                AvailablePart part = PartLoader.getPartInfoByName(name);
                Transform icon = part == null || part.iconPrefab == null ? null : part.iconPrefab.transform;
                if (icon == null || icon.Find(Turned) != null) continue;        // (made anew when the game reads its parts again)
                foreach (Transform t in icon) { t.localPosition = round * t.localPosition; t.localRotation = round * t.localRotation; }
                new GameObject(Turned).transform.SetParent(icon, false);
            }
            Destroy(gameObject);
        }
    }

    /// <summary>The mod's page in Keystone's window.</summary>
    static class Page
    {
        public const string Version = "0.1.1";
        static Mod mod;
        static Toggle warp, quick;
        public static Hotkey Window, Halt;

        public static void Setup()
        {
            if (mod != null && Kit.Find("Autopilot") == mod) return;
            mod = Kit.Register("Autopilot", Version, "A part that flies your craft anywhere.");
            warp = mod.Toggle("warp", "Time warp", true);
            quick = mod.Toggle("quick", "Physics warp", true);
            Window = mod.Hotkey("window", "Open the window", KeyCode.None);
            Halt = mod.Hotkey("halt", "Stop the autopilot", KeyCode.None);
        }

        /// <summary>Each frame: what the page is set to, handed to the ones who use it.</summary>
        public static void Tick()
        {
            if (mod == null) return;
            Warp.Allowed = warp; Warp.Fast = quick;
        }
    }

    /// <summary>In flight: steps the captain and the pilot with the game's physics.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class InFlight : MonoBehaviour
    {
        void Awake() { Page.Setup(); GameEvents.onAlarmTriggered.Add(Rings); }
        // (not a static one: the game's list of listeners takes none)
        void Rings(AlarmTypeBase a) { if (Captain.I.On && a != null && (a.HaltWarp || a.PauseGame)) Warp.Alarm(); }

        void Update()
        {
#if DEV
            Took.Frame(); Took.On();
#endif
            Page.Tick(); Warp.Watch(); Desk.Tick(); Desk.Strip(); Bar.Tick();
            if (Page.Halt != null && Page.Halt.Pressed && Captain.I.On) Captain.I.Stop();
            if (Page.Window != null && Page.Window.Pressed) Desk.Turn();
#if DEV
            Took.Off();
#endif
        }

        void FixedUpdate()
        {
#if DEV
            Took.On();
#endif
            try { Captain.I.Step(); } catch (Exception x) { Say.Warn(x.ToString()); }
            Pilot.I.Step();
#if DEV
            Took.Off();
#endif
        }

        void OnDestroy() { GameEvents.onAlarmTriggered.Remove(Rings); Pilot.I.Leave(); Captain.I.Left(); Bar.Gone(); Desk.Gone(); }
    }

#if DEV
    /// <summary>(What the mod's own work takes a frame, its windows with it: milliseconds, mean and worst.)</summary>
    static class Took
    {
        static readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch(); static double sum, worst, all, longest; static int frames, deep;
        public static void On() { if (deep++ == 0) clock.Start(); }
        public static void Off() { if (--deep == 0) clock.Stop(); }
        public static void Frame()
        {
            double ms = clock.Elapsed.TotalMilliseconds; clock.Reset(); deep = 0; frames++; sum += ms; if (ms > worst) worst = ms;
            double f = Time.unscaledDeltaTime * 1000; all += f; if (f > longest) longest = f;
        }
        public static string Said()
        {
            string s = frames + " frames: " + (sum / Math.Max(1, frames)).ToString("F3") + " ms each, worst " + worst.ToString("F2") + "; the whole frame " + (all / Math.Max(1, frames)).ToString("F2") + " ms, longest " + longest.ToString("F1");
            sum = worst = all = longest = 0; frames = 0; return s;
        }
    }
#endif

    /// <summary>In the hangar: the planner's window, while the craft has the part.</summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public sealed class InHangar : MonoBehaviour
    {
        void Awake() { Page.Setup(); }
        void Update() { Desk.Tick(); Bar.Tick(); if (Page.Window != null && Page.Window.Pressed) Desk.Turn(); }
        void OnDestroy() { Bar.Gone(); Desk.Gone(); }
    }

    /// <summary>The button on the game's own toolbar, there while the craft has the part.</summary>
    static class Bar
    {
        static ApplicationLauncherButton button; static Texture2D icon; static float looked = -10f; static bool wanted;
        public static void Tick()
        {
            if (Time.realtimeSinceStartup - looked < 0.7f) return;
            looked = Time.realtimeSinceStartup; wanted = Desk.Here() != null;
            if (!ApplicationLauncher.Ready || ApplicationLauncher.Instance == null) return;
            if (wanted && button == null) button = ApplicationLauncher.Instance.AddModApplication(Press, Press, null, null, null, null, ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW | ApplicationLauncher.AppScenes.VAB | ApplicationLauncher.AppScenes.SPH, Icon());
            else if (!wanted) Gone();
            if (button != null && button.toggleButton != null && (button.toggleButton.CurrentState == KSP.UI.UIRadioButton.State.True) != Desk.Open) { if (Desk.Open) button.SetTrue(false); else button.SetFalse(false); }
        }
        static void Press() { Desk.StripAgain(); Desk.Turn(); }
#if DEV
        /// <summary>(The button pressed as the game does it when it is clicked; whether it shows here.)</summary>
        public static string Pressed()
        {
            if (button == null) return "no button"; bool shown = ApplicationLauncher.Instance.ShouldBeVisible(button);
            if (button.toggleButton.CurrentState == KSP.UI.UIRadioButton.State.True) button.SetFalse(true); else button.SetTrue(true);
            return "shown " + shown + ", in the map " + MapView.MapIsEnabled + ", window open " + Desk.Open;
        }
#endif
        public static void Gone() { if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button); button = null; }

        /// <summary>A small ball with its horizon and a way arching over it.</summary>
        static Texture2D Icon()
        {
            if (icon != null) return icon;
            icon = new Texture2D(38, 38, TextureFormat.RGBA32, false) { name = "Autopilot: icon" }; var px = new Color32[38 * 38];
            for (int y = 0; y < 38; y++)
                for (int x = 0; x < 38; x++)
                {
                    float dx = x + .5f - 19f, dy = y + .5f - 19f, d = Mathf.Sqrt(dx * dx + dy * dy); Color c = Color.clear;
                    float line = dy - 0.12f * dx; Color inside = line > 0f ? new Color(.30f, .62f, .92f) : new Color(.58f, .37f, .17f); if (Mathf.Abs(line) < 1.1f) inside = Color.white;
                    float ball = Mathf.Clamp01(12.6f - d); if (ball > 0f) { c = inside * (0.75f + 0.25f * Mathf.Clamp01(1f - d / 13f)); c.a = ball; }
                    float ring = Mathf.Clamp01(1.9f - Mathf.Abs(d - 15.4f)); if (ring > 0f) { Color g = new Color(.35f, 1f, .55f); c = c.a > 0f ? Color.Lerp(c, g, ring) : new Color(g.r, g.g, g.b, ring); }
                    px[y * 38 + x] = c;
                }
            icon.SetPixels32(px); icon.Apply(false); return icon;
        }
    }

#if DEV
    /// <summary>(Development builds: trips started and looked at from outside.)</summary>
    public static class Try
    {
        /// <summary>"land Mun; orbit Kerbin low=100000 tilt=0; dock craft=NAME", with haste=Fast or straight=1 anywhere.</summary>
        public static string Go(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel; if (v == null) return "no craft";
            var box = new Box(); Box.Tried[v.id] = box;
            foreach (string part in words.Split(';'))
            {
                string[] w = part.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (w.Length == 0) continue;
                var s = new Stop();
                try { s.Want = (Want)Enum.Parse(typeof(Want), w[0], true); } catch (Exception) { return "what is " + w[0]; }
                for (int i = 1; i < w.Length; i++)
                {
                    int e = w[i].IndexOf('='); string k = e < 0 ? "" : w[i].Substring(0, e), x = e < 0 ? w[i] : w[i].Substring(e + 1);
                    double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d);
                    if (k == "") s.World = x; else if (k == "low") s.Low = d; else if (k == "high") s.High = d; else if (k == "tilt") s.Tilt = d;
                    else if (k == "lat") { s.Lat = d; s.Spot = true; } else if (k == "lon") { s.Lon = d; s.Spot = true; } else if (k == "place") s.Place = x.Replace('_', ' ');
                    else if (k == "haste") box.Trip.Haste = (Haste)Enum.Parse(typeof(Haste), x, true); else if (k == "straight") box.Trip.Straight = d > 0;
                    else if (k == "craft") { string n = x.Replace('_', ' '); Vessel o = FlightGlobals.Vessels.Find(q => q != null && q != v && q.GetDisplayName().StartsWith(n, StringComparison.OrdinalIgnoreCase)); if (o == null) return "no craft " + n; s.Craft = o.id; s.CraftName = o.GetDisplayName(); }
                }
                if (s.World.Length > 0 && SkyNow.All.Named(s.World) == null) return "no world " + s.World;
                box.Trip.Stops.Add(s);
            }
            Captain.I.Go(box);
            return "off: " + box.Trip.Now.Said(n => n);
        }
        public static string Stop() { Captain.I.Stop(); return "stopped"; }
        public static string Button() => Bar.Pressed();
        public static string Cost() => Took.Said();
        /// <summary>"asteroid" or "comet": one more put on its way by the game itself, and tracked; "": those there are, and through whose reach each will pass.</summary>
        public static string Rock(string kind)
        {
            var made = ScenarioDiscoverableObjects.Instance; if (kind.Length > 0 && made == null) return "the game makes none in this save";
            if (kind == "asteroid") made.SpawnHomeAsteroid(UnityEngine.Random.Range(1, int.MaxValue)); else if (kind == "comet") made.SpawnComet();
            double now = Planetarium.GetUniversalTime(); var b = new System.Text.StringBuilder();
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v.vesselType != VesselType.SpaceObject) continue;
                v.DiscoveryInfo.SetLevel(DiscoveryLevels.StateVectors | DiscoveryLevels.Name | DiscoveryLevels.Presence);
                Conic o = SkyNow.PathOf(v); World at = SkyNow.Of(v.mainBody); b.Append(v.GetDisplayName() + " round " + at.Name + " " + (o.PeR / 1e9).ToString("F2") + " to " + (o.ApR / 1e9).ToString("F2") + " Gm, tilt " + o.Tilt(World.Axis).ToString("F2"));
                foreach (Stretch d in Drift.From(at, o.R0, o.V0, now, now + 3e7, 6)) b.Append("; " + d.At.Name + " till " + Say.Long(d.To - now));
                b.Append("\n");
            }
            return b.Length > 0 ? b.ToString() : "none";
        }
        /// <summary>The camera aimed at the part itself ("box"), or back at the craft.</summary>
        public static string Look(string at)
        {
            Vessel v = FlightGlobals.ActiveVessel; if (v == null) return "no craft"; if (at != "box") { FlightCamera.SetTarget(v); return "at the craft"; }
            foreach (ModuleAutopilot m in ModuleAutopilot.All) if (m != null && m.vessel == v) { FlightCamera.SetTarget(m.part); return "at the part"; }
            return "no part";
        }
        /// <summary>
        /// "TURN PITCH DISTANCE": the camera put where the sun lights what it sees, so many degrees round from the sun itself, so high
        /// over the craft's horizon and so far off. Gives back the game's own figures for that place.
        /// </summary>
        public static string Light(string how)
        {
            Vessel v = FlightGlobals.ActiveVessel; FlightCamera c = FlightCamera.fetch; if (v == null || c == null) return "no craft";
            double[] n = Array.ConvertAll(how.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture));
            Vector3d up = v.upAxis, sun = (Planetarium.fetch.Sun.position - v.CoMD).normalized, flat = Vector3d.Exclude(up, sun);
            if (flat.magnitude < 0.05) flat = Vector3d.Exclude(up, v.mainBody.transform.up);
            float high = (float)n[1] * Mathf.Deg2Rad; Vector3 d = Quaternion.AngleAxis((float)n[0], up) * (Vector3)flat.normalized; d = d * Mathf.Cos(high) + (Vector3)up * Mathf.Sin(high);
            c.SetCamCoordsFromPosition(c.GetPivot().position + d * (float)n[2]);
            return "heading " + (c.camHdg * Mathf.Rad2Deg).ToString("F1") + " pitch " + (c.camPitch * Mathf.Rad2Deg).ToString("F1") + " sun " + (Math.Asin(Vector3d.Dot(sun, up)) * 57.29578).ToString("F0") + " up";
        }
        /// <summary>What the craft flown is held by: throttle, SAS, warp, the part it is controlled from; and how many craft near by burn on without a hand on them.</summary>
        public static string Hands()
        {
            Vessel v = FlightGlobals.ActiveVessel; if (v == null) return "no craft"; Part from = v.GetReferenceTransformPart(); string others = "";
            foreach (Vessel o in FlightGlobals.VesselsLoaded) if (o != null && o != v && o.ctrlState != null && !o.isEVA && o.vesselType != VesselType.Debris) others += "; " + o.GetDisplayName() + " throttle " + o.ctrlState.mainThrottle.ToString("F2") + " SAS " + o.ActionGroups[KSPActionGroup.SAS];
            v.GetConnectedResourceTotals(PartResourceLibrary.ElectricityHashcode, out double has, out double most);
            return v.GetDisplayName() + " throttle " + v.ctrlState.mainThrottle.ToString("F2") + " SAS " + v.ActionGroups[KSPActionGroup.SAS] + " warp " + TimeWarp.CurrentRate.ToString("F0") + (Warp.Hands ? " (left to the player)" : "") + " turning " + (v.angularVelocity.magnitude * 57.3).ToString("F2") + " deg/s, controlled from " + (from != null ? from.partInfo.title : "?") + ", push " + Pilot.I.Slant.ToString("F1") + " deg off the nose, nose " + Pilot.I.Off.ToString("F1") + " deg off its mark, bank " + Where.Bank(v).ToString("F0") + ", stick " + v.ctrlState.pitch.ToString("F2") + " " + v.ctrlState.roll.ToString("F2") + " " + v.ctrlState.yaw.ToString("F2") + ", q " + v.dynamicPressurekPa.ToString("F1") + " kPa, charge " + has.ToString("F1") + " of " + most.ToString("F0") + ", parts " + v.parts.Count + others;
        }
        /// <summary>An alarm of the player's in so many seconds.</summary>
        public static string Alarm(string seconds)
        {
            var a = new AlarmTypeRaw { title = "Test", ut = Planetarium.GetUniversalTime() + double.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture) }; a.actions.warp = AlarmActions.WarpEnum.KillWarp; a.actions.message = AlarmActions.MessageEnum.No; a.actions.deleteWhenDone = true;
            return AlarmClockScenario.AddAlarm(a) ? "an alarm in " + seconds + " s" : "no alarm made";
        }
        /// <summary>The warp set by hand, as its keys do it.</summary>
        public static string ByHand(string rate) { int i = int.Parse(rate); TimeWarp.fetch.CancelAutoWarp(); TimeWarp.SetRate(i, false); return "by hand at " + TimeWarp.fetch.warpRates[i]; }
        /// <summary>"Go on", as its button does it.</summary>
        public static string GoOn() { Box b = Captain.I.Box; if (b == null) return "no trip"; Captain.I.Go(b); return (b.On ? "on" : "off") + (b.Notes.Waits ? ", waits" : ""); }
        /// <summary>Every engine held to a share of its push, as the player can set on each.</summary>
        public static string Weak(string share) { int n = 0; foreach (Part p in FlightGlobals.ActiveVessel.parts) foreach (PartModule m in p.Modules) if (m is ModuleEngines e) { e.thrustPercentage = 100f * float.Parse(share, System.Globalization.CultureInfo.InvariantCulture); GameEvents.onEngineThrustPercentageChanged.Fire(e); n++; } return n + " engines at " + share; }
        /// <summary>So much more battery, full: what the part itself brings, for a craft tried without it.</summary>
        /// <summary>Every battery (or, "NAME SHARE", whatever holds that) at so much of what it holds.</summary>
        public static string Filled(string how) { string[] k = how.Split(' '); string of = k.Length > 1 ? k[0] : "ElectricCharge"; double x = double.Parse(k[k.Length - 1], System.Globalization.CultureInfo.InvariantCulture), n = 0; foreach (Part p in FlightGlobals.ActiveVessel.parts) foreach (PartResource r in p.Resources) if (r.resourceName == of) { r.amount = x * r.maxAmount; n += r.amount; } return of + " " + n.ToString("F0"); }
        public static string Battery(string more)
        {
            double d = double.Parse(more, System.Globalization.CultureInfo.InvariantCulture);
            foreach (Part p in FlightGlobals.ActiveVessel.parts) foreach (PartResource r in p.Resources) if (r.resourceName == "ElectricCharge") { r.maxAmount += d; r.amount += d; return p.partInfo.title + " holds " + r.amount.ToString("F0") + " of " + r.maxAmount.ToString("F0"); }
            return "nothing holds any";
        }
        /// <summary>What each part can turn the craft with about its nose-up axis, kN m: by the pilot's sum and by the game's own figure.</summary>
        public static string Torques()
        {
            Vessel v = FlightGlobals.ActiveVessel; var s = new System.Text.StringBuilder("q " + v.dynamicPressurekPa.ToString("F1") + " mach " + v.mach.ToString("F2") + " sum " + Pilot.TorqueOf(v) + " moi " + v.MOI + "\n");
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules)
            {
                if (!(m is ITorqueProvider tp)) continue; tp.GetPotentialTorque(out Vector3 a, out Vector3 b); string more = "";
                if (m is ModuleControlSurface c && p.Rigidbody != null) { Vector3 arm = v.ReferenceTransform.InverseTransformDirection(p.Rigidbody.worldCenterOfMass - v.CurrentCoM), l = v.ReferenceTransform.InverseTransformDirection(c.GetPotentialLift(true)), k = v.ReferenceTransform.InverseTransformDirection(c.GetPotentialLift(false)); more = " arm " + arm + " lift " + l + " / " + k + " coeff " + c.deflectionLiftCoeff + " area " + c.ctrlSurfaceArea + " range " + c.ctrlSurfaceRange + " now " + v.ReferenceTransform.InverseTransformDirection(c.liftForce); }
                s.Append(p.partInfo.name + " " + m.GetType().Name + " game " + a + " / " + b + more + "\n");
            }
            return s.ToString();
        }
        /// <summary>One step back in the hangar, as Ctrl+Z does it.</summary>
        public static string Undo() { typeof(EditorLogic).GetMethod("RestoreState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(EditorLogic.fetch, new object[] { -1 }); Box b = Desk.Here(); return b == null ? "no part" : "the part's trip has " + b.Trip.Stops.Count + " stops"; }
        /// <summary>Every box of the craft, in the hangar or in flight: its trip, and whether it is on.</summary>
        public static string Boxes()
        {
            string s = ""; System.Collections.Generic.List<Part> parts = HighLogic.LoadedSceneIsEditor ? EditorLogic.fetch.ship.parts : FlightGlobals.ActiveVessel.parts;
            foreach (Part p in parts) foreach (PartModule m in p.Modules) if (m is ModuleAutopilot a) s += (s.Length > 0 ? " | " : "") + p.craftID + ": " + a.Box.Trip.Stops.Count + " stops, " + (a.Box.On ? "on" : "off") + ", says " + a.status + (a.Box == Box.Of(p.vessel) ? ", the craft's" : "");
            return s;
        }
        /// <summary>The part's button pressed on every one of them in one moment, as the game does it for twins.</summary>
        public static string Press() { int n = 0; foreach (Part p in FlightGlobals.ActiveVessel.parts) foreach (PartModule m in p.Modules) if (m is ModuleAutopilot a) { a.Switch(); n++; } return n + " pressed"; }
        public static string Built() { Box b = Desk.Here(); return b == null ? "no part" : "the part's trip has " + b.Trip.Stops.Count + " stops"; }
        public static string Sums(string on) { GameSettings.DELTAV_CALCULATIONS_ENABLED = on == "1"; return "the game's own sums " + GameSettings.DELTAV_CALCULATIONS_ENABLED; }
        /// <summary>The trip in the part itself, not one made up for a test: "off" to let go of the test's.</summary>
        public static string Real(string words) { Vessel v = FlightGlobals.ActiveVessel; Box.Tried.Remove(v.id); Box b = Box.Of(v); if (b == null) return "no part"; if (words == "go") Captain.I.Go(b); return (b.On ? "on" : "off") + " trip of " + b.Trip.Stops.Count + " stops, at " + b.Trip.On; }
        /// <summary>Where the game puts craft down: every facility and launch site with its spawn places, and which way they look.</summary>
        public static string Sites()
        {
            var b = new System.Text.StringBuilder(); PSystemSetup s = PSystemSetup.Instance; var f = System.Globalization.CultureInfo.InvariantCulture;
            void One(string kind, string name, CelestialBody at, Transform t, string more) { if (t == null || at == null) { b.Append(kind + " " + name + " (nothing) " + more + "\n"); return; } Vector3d up = (t.position - at.position).normalized, n = Vector3d.Exclude(up, (Vector3d)at.transform.up).normalized, e = Vector3d.Cross(up, n); at.GetLatLonAlt(t.position, out double la, out double lo, out double al); double H(Vector3 d) => Math.Atan2(Vector3d.Dot(d, e), Vector3d.Dot(d, n)) * 57.29578; b.Append(string.Format(f, "{0} {1} on {2}: {3:F6} {4:F6} {5:F2} forward {6:F2} up {7:F2} {8}\n", kind, name, at.bodyName, la, World.Wrap(lo), al, H(t.forward), H(t.up), more)); }
            foreach (PSystemSetup.SpaceCenterFacility c in s.SpaceCenterFacilities) { One("facility", c.name, c.hostBody, c.facilityTransform, "level " + c.GetFacilityLevel()); if (c.spawnPoints != null) foreach (var q in c.spawnPoints) One("  spawn", q.name, c.hostBody, q.GetSpawnPointTransform(), ""); }
            foreach (LaunchSite c in s.LaunchSites) { One("site", c.name, c.Body, c.launchSiteTransform, c.editorFacility + " " + c.launchSiteName); if (c.spawnPoints != null) foreach (var q in c.spawnPoints) One("  spawn", q.name, c.Body, q.GetSpawnPointTransform(), string.Format(f, "told {0:F6} {1:F6} {2:F1}", q.latitude, q.longitude, q.altitude)); }
            return b.ToString();
        }
        /// <summary>The things that stand on this world: "" all of them; "NAME" one, with what its own frame is; "NAME LAT LON ALT" that place told in its frame; "NAME x X Y Z" the other way.</summary>
        public static string City(string how)
        {
            CelestialBody b = FlightGlobals.currentMainBody; var f = System.Globalization.CultureInfo.InvariantCulture; string[] k = how.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); var s = new System.Text.StringBuilder(); if (b.pqsController == null) return "no ground";
            foreach (PQSSurfaceObject c in b.pqsController.GetComponentsInChildren<PQSSurfaceObject>(true))
            {
                if (k.Length > 0 && !c.name.StartsWith(k[0], StringComparison.OrdinalIgnoreCase)) continue; Transform t = c.transform; b.GetLatLonAlt(t.position, out double la, out double lo, out double al); s.Append(string.Format(f, "{0} ({1}) {2:F6} {3:F6} {4:F2} size {5}", c.name, c.GetType().Name, la, lo, al, t.lossyScale.ToString("F3")));
                if (k.Length == 4) s.Append(" in its frame " + t.InverseTransformPoint((Vector3)b.GetWorldSurfacePosition(double.Parse(k[1], f), double.Parse(k[2], f), double.Parse(k[3], f))).ToString("F2"));
                if (k.Length == 5) { b.GetLatLonAlt(t.TransformPoint(new Vector3(float.Parse(k[2], f), float.Parse(k[3], f), float.Parse(k[4], f))), out la, out lo, out al); s.Append(string.Format(f, " there {0:F6} {1:F6} {2:F2}", la, lo, al)); }
                s.Append("\n");
            }
            return s.ToString();
        }
        /// <summary>"BODY LAT LON [KM]": the place so far round there with the gentlest ground for a kilometer and a half across, its height and how steep it gets there.</summary>
        public static string Flat(string how)
        {
            var f = System.Globalization.CultureInfo.InvariantCulture; string[] k = how.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); World w = SkyNow.Of(FlightGlobals.GetBodyByName(k[0])); double la0 = double.Parse(k[1], f), lo0 = double.Parse(k[2], f), reach = k.Length > 3 ? 1000 * double.Parse(k[3], f) : 20000, least = 999, la1 = la0, lo1 = lo0, per = w.Radius / 57.29578;
            for (int i = -8; i <= 8; i++) for (int j = -8; j <= 8; j++)
            {
                double la = la0 + i * reach / 8 / per, lo = lo0 + j * reach / 8 / per / Math.Cos(la0 / 57.29578), worst = 0; var h = new double[7, 7]; bool wet = false;
                for (int a = 0; a < 7 && worst < least; a++) for (int c = 0; c < 7; c++) { h[a, c] = SkyNow.GroundAt(w, la + (a - 3) * 250 / per, lo + (c - 3) * 250 / per / Math.Cos(la0 / 57.29578)); wet |= w.Sea && h[a, c] < 5; if (a > 0) worst = Math.Max(worst, Math.Abs(h[a, c] - h[a - 1, c]) / 250); if (c > 0) worst = Math.Max(worst, Math.Abs(h[a, c] - h[a, c - 1]) / 250); }
                if (!wet && worst < least) { least = worst; la1 = la; lo1 = lo; }
            }
            return string.Format(f, "{0:F5} {1:F5} {2:F0} m high, {3:F1} degrees at most", la1, lo1, SkyNow.GroundAt(w, la1, lo1), Math.Atan(least) * 57.29578);
        }
        /// <summary>"LAT LON HEADING FROM TO STEP [ASIDE]": what lies along a line, by the ground's own height and by what a ray from above strikes.</summary>
        public static string Under(string how)
        {
            double[] k = Array.ConvertAll(how.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)); CelestialBody b = FlightGlobals.currentMainBody; var s = new System.Text.StringBuilder(); World w = SkyNow.Of(b);
            Strip line = Strip.From(w.Radius, k[0], k[1], k[2], 1000, (la, lo) => 0);
            for (double d = k[3]; d <= k[4] + .01; d += k[5]) { line.Spot(d, k.Length > 6 ? k[6] : 0, out double la, out double lo); Vector3d up = b.GetSurfaceNVector(la, lo), from = b.GetWorldSurfacePosition(la, lo, 900); bool hit = Physics.Raycast((Vector3)from, -(Vector3)up, out RaycastHit h, 1500f, 1 << 15); s.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F0} {1:F6} {2:F6} ground {3:F2} struck {4} {5}\n", d, la, lo, SkyNow.GroundAt(w, la, lo), hit ? (900 - h.distance).ToString("F2") : "-", hit ? h.collider.name : "")); }
            return s.ToString();
        }
        /// <summary>The craft flown on its wings, without a trip: "" to the nearest runway, "NAME" to one, "LAT LON HEADING LENGTH" to a stretch of ground.</summary>
        public static string Wing(string where)
        {
            Vessel v = FlightGlobals.ActiveVessel; World w = SkyNow.Of(v.mainBody); Strip s; string[] k = where.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); var f = System.Globalization.CultureInfo.InvariantCulture;
            if (k.Length >= 4) s = Strip.From(w.Radius, double.Parse(k[0], f), double.Parse(k[1], f), double.Parse(k[2], f), double.Parse(k[3], f), (la, lo) => SkyNow.GroundAt(w, la, lo)); else if (k.Length > 0) s = Fields.Built(w).Find(x => x.Name.StartsWith(where, StringComparison.OrdinalIgnoreCase)); else s = Fields.Near(w, v.latitude, v.longitude, 1e9);
            if (s == null) return "no strip"; Pilot.I.Start(new Flight(w, s)); return "to " + s.Name + " heading " + s.Heading(0).ToString("F1") + ", " + s.Long.ToString("F0") + " m long";
        }
        /// <summary>Every rotor of the craft: how upright its axis stands, how much across, and what hangs on it.</summary>
        public static string Tailed() => Flight.Tailed(FlightGlobals.ActiveVessel);
        /// <summary>The game held still or let go on (while a craft in the air gets its pilot back after a load).</summary>
        public static string Held(string on) { if (FlightDriver.fetch == null) return "not flying"; FlightDriver.SetPause(on == "1", false); return "held " + FlightDriver.Pause; }
        /// <summary>The game saved under a name, also where it would refuse to (on the way down to a runway).</summary>
        public static string Keep(string name) { GamePersistence.SaveGame(name, HighLogic.SaveFolder, SaveMode.OVERWRITE); return name; }
        /// <summary>Each wheel of the craft: out or not, on the ground, how far pressed in (0 to 1), what it carries, broken.</summary>
        public static string Wheels1()
        {
            var s = new System.Text.StringBuilder(); Vessel v = FlightGlobals.ActiveVessel;
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is ModuleWheelBase w)
            {
                var d = p.FindModuleImplementing<ModuleWheels.ModuleWheelDeployment>(); var g = p.FindModuleImplementing<ModuleWheels.ModuleWheelDamage>(); var c = w.Wheel?.currentState;
                s.Append(p.partInfo.name + " " + (d?.fsm?.CurrentState != null ? d.fsm.CurrentState.name + " " + d.position.ToString("F2") : "-") + (w.isGrounded ? " on" : " off") + (c != null ? " in " + c.suspensionCompression.ToString("F2") + " load " + (c.downforce / 1000).ToString("F1") : "") + (g != null && g.isDamaged ? " BROKEN" : "") + " at " + Vector3.Dot(p.partTransform.position - v.CoMD, v.ReferenceTransform.up).ToString("F1") + "; ");
            }
            return s.ToString();
        }
        /// <summary>The next take-off is given up at this speed, m/s.</summary>
        public static string Quits(string at) { Flight.Quits = double.Parse(at, System.Globalization.CultureInfo.InvariantCulture); return at; }
        public static string Faced(string let) => Flaps.Told(FlightGlobals.ActiveVessel, let);
        public static string Blades() => Pilot.I.Program is Flight f ? f.Blades() : Hover.Blades();
        public static string Spins()
        {
            Vessel v = FlightGlobals.ActiveVessel; var s = new System.Text.StringBuilder(); Vector3 up = Where.Up(v);
            foreach (Part p in v.parts) foreach (PartModule m in p.Modules) if (m is Expansions.Serenity.ModuleRoboticServoRotor t) { Vector3 a = p.partTransform.TransformDirection(t.GetMainAxis()).normalized; s.Append(p.partInfo.name + " motor " + t.servoIsMotorized + " " + t.servoMotorIsEngaged + " locked " + t.servoIsLocked + " turns " + t.normalizedOutput.ToString("F2") + ", up " + Vector3.Dot(a, up).ToString("F2") + ", across " + Vector3.Dot(a, v.ReferenceTransform.right).ToString("F2") + ", along " + Vector3.Dot(a, v.ReferenceTransform.up).ToString("F2") + ", children:"); foreach (Part c in p.children) s.Append(" " + c.partInfo.name); s.Append(p.parent != null ? "; on " + p.parent.partInfo.name : "").Append("\n"); }
            return s.Append(Rotors.Of(v) == null ? "no upright rotors" : "upright rotors " + Rotors.Of(v).Count).ToString();
        }
        public static string Dead(string on) { Flight.Dead = on == "1"; return on; }
        /// <summary>Down from space on its wings, without a trip: to the space center's runway ("") or "LAT LON".</summary>
        public static string Home(string where)
        {
            Vessel v = FlightGlobals.ActiveVessel; World w = SkyNow.Of(v.mainBody); string[] k = where.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); var f = System.Globalization.CultureInfo.InvariantCulture; double la, lo;
            if (k.Length >= 2) { la = double.Parse(k[0], f); lo = double.Parse(k[1], f); } else { Strip s = Fields.Near(w, v.latitude, v.longitude, 1e9); if (s == null) return "no strip"; s.Spot(0.5 * s.Long, 0, out la, out lo); }
            Pilot.I.Start(new Return(w, la, lo, "there")); return "home to " + la.ToString("F3") + " " + lo.ToString("F3");
        }
        /// <summary>The craft put into the air nose first: "LAT LON HEIGHT SPEED HEADING CLIMB" (metres over the sea, metres a second, degrees), for glides without the way down from space.</summary>
        public static string Throw(string words)
        {
            Vessel v = FlightGlobals.ActiveVessel; double[] k = Array.ConvertAll(words.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)); Captain.I.Stop(); Pilot.I.Leave(); Ship.Gear(v, false);
            FlightGlobals.fetch.SetVesselPosition(FlightGlobals.Bodies.IndexOf(v.mainBody), k[0], k[1], k[2], 0, k[4], true, false); FlightGlobals.fetch.StartCoroutine(Thrown(v, k)); return "thrown";
        }
        static System.Collections.IEnumerator Thrown(Vessel v, double[] k)
        {
            yield return null; while (v.packed) yield return new WaitForFixedUpdate(); for (int i = 0; i < 25; i++) yield return new WaitForFixedUpdate();
            Vector3d up = Where.Up(v), on = Where.Of(v, k[5], k[4]);
            v.IgnoreGForces(60); Quaternion wanted = Quaternion.LookRotation(-(Vector3)Vector3d.Exclude(on, up).normalized, (Vector3)on); v.SetRotation(wanted * Quaternion.Inverse(v.ReferenceTransform.rotation) * v.vesselTransform.rotation);
            foreach (Part q in v.parts) if (q.rb != null) q.rb.angularVelocity = Vector3.zero;
            for (int i = 0; i < 4; i++) { Vector3d by = on * k[3] - v.srf_velocity; if (by.magnitude > 3) v.ChangeWorldVelocity(by); for (int m = 0; m < 4; m++) yield return new WaitForFixedUpdate(); }
            Say.Log("thrown: " + Say.Far(v.altitude) + " up, " + Say.Fast(v.srfSpeed) + ", heading " + Helm.HeadingOf(v, v.srf_velocity).ToString("F0"));
        }
        public static string Flying() => Pilot.I.Program == null ? "nothing" + (Pilot.I.Ended != null ? "; ended " + Pilot.I.Ended.Name + (Pilot.I.Ended.Failed ? " FAILED " : " ") + Pilot.I.Ended.Why : "") : Pilot.I.Program.Name + " | " + Pilot.I.Program.Says;
        /// <summary>A plane's figures, worked out from its parts as it stands.</summary>
        public static string Paper()
        {
            Vessel v = FlightGlobals.ActiveVessel; var clock = System.Diagnostics.Stopwatch.StartNew(); Wings w = Wings.Of(v); double ms = clock.Elapsed.TotalMilliseconds; var b = new System.Text.StringBuilder(); double weight = v.totalMass * Ship.Pull(v);
            // (the tables themselves, for the flights on paper outside the game)
            var f = System.Globalization.CultureInfo.InvariantCulture; var k = new System.Text.StringBuilder(string.Format(f, "{0} {1} {2}\n", w.Mass, w.Holds, w.Parts)); k.Append(string.Join(" ", Array.ConvertAll(w.Flow, x => x.ToString("G6", f))) + "\n");
            foreach (double[,] t in new[] { w.Lift, w.Drag, w.Turn, w.Up, w.Down, w.Body, w.UpLift, w.DownLift }) for (int m = 0; m < WingTable.Machs.Length; m++) { for (int n = 0; n < WingTable.Many; n++) k.Append(t[m, n].ToString("G6", f) + " "); k.Append("\n"); }
            System.IO.Directory.CreateDirectory(KSPUtil.ApplicationRootPath + "Logs/autopilot"); System.IO.File.WriteAllText(KSPUtil.ApplicationRootPath + "Logs/autopilot/wings " + v.GetDisplayName() + ".txt", k.ToString());
            HeatTable heat = WarmthNow.Of(v); var o = new System.Text.StringBuilder(string.Format(f, "{0:R} {1:R} {2:R} {3:R}\n", heat.Sound, heat.Index, heat.Shock, heat.Grips));
            foreach (Warm x in heat.Parts) { o.Append(string.Format(f, "{0}|{1:R} {2:R} {3:R} {4:R} {5:R} {6:R} {7:R} {8:R} {9:R} {10:R} {11:R} {12:R} {13:R} {14:R} {15}|", x.Name, x.SkinMost, x.Most, x.Skin, x.Back, x.Inside, x.Round, x.SkinMass, x.Mass, x.Shines, x.Takes, x.Leads, x.Joint, x.Along, x.Through, x.Shield ? 1 : 0)); foreach (double[] t in new[] { x.Front, x.Air, x.Grip }) o.Append(string.Join(" ", Array.ConvertAll(t, y => y.ToString("G7", f))) + "|"); o.Append(string.Join(" ", x.To.ConvertAll(y => y.ToString())) + "|" + string.Join(" ", x.Wide.ConvertAll(y => y.ToString("G7", f))) + "|" + string.Join(" ", x.Wide2.ConvertAll(y => y.ToString("G7", f))) + "\n"); }
            System.IO.File.WriteAllText(KSPUtil.ApplicationRootPath + "Logs/autopilot/heat " + v.GetDisplayName() + ".txt", o.ToString());
            b.Append(v.GetDisplayName() + " " + v.totalMass.ToString("F2") + " t, read in " + ms.ToString("F0") + " ms\n");
            foreach (double m in new[] { 0.2, 0.7, 1.0, 1.5, 3.0 }) { b.Append("mach " + m.ToString("F1") + ":"); foreach (double a in new[] { -4.0, 0, 2, 4, 8, 12, 16, 20, 30 }) b.Append("  " + a + ": " + Wings.At(w.Lift, m, a).ToString("F1") + "/" + Wings.At(w.Drag, m, a).ToString("F1") + " t" + Wings.At(w.Turn, m, a).ToString("F0") + "+" + Wings.At(w.Up, m, a).ToString("F0") + "" + Wings.At(w.Down, m, a).ToString("F0")); b.Append("  widest " + w.Widest(m, 0) + " glide " + w.Glide(m, out double at).ToString("F1") + " at " + at + "\n"); }
            foreach (double h in new[] { 0.0, 3000, 6000, 10000, 15000, 20000 }) { double d = v.mainBody.GetDensity(v.mainBody.GetPressure(h), v.mainBody.GetTemperature(h)), p = v.mainBody.GetPressure(h) * PhysicsGlobals.KpaToAtmospheres; b.Append("at " + h + " m, density " + d.ToString("F3") + ":"); foreach (double m in new[] { 0.0, 0.3, 0.6, 0.9, 1.2, 2, 3, 4 }) b.Append("  m" + m + " " + Engines.Push(v, p, d, m, out double burns, true).ToString("F0") + " kN"); b.Append("\n"); }
            return b.ToString();
        }
        /// <summary>The game's own figures of every part's heat this moment, beside those of the paper (a line for each part, added to Logs/autopilot/warmth.csv).</summary>
        public static string Warmth(string name)
        {
            Vessel v = FlightGlobals.ActiveVessel; HeatTable h = WarmthNow.Of(v); var f = System.Globalization.CultureInfo.InvariantCulture; var b = new System.Text.StringBuilder(); int n = 0; double angle = Vector3d.Angle(v.ReferenceTransform.up, v.srf_velocity);
            foreach (Part p in v.parts)
            {
                if (p.ptd == null || p.ShieldedFromAirstream || p.thermalMass <= 0 || p.DragCubes == null || p.DragCubes.None) continue; PartThermalData d = p.ptd; Warm w = h.Parts[n++]; int k = angle < 6 ? 0 : angle < 15 ? 1 : angle < 26 ? 2 : 3;
                b.Append(string.Format(f, "{0:F1},{1:F0},{2:F0},{3:F2},{4:G5},{5:F1},{6},{7:F1},{8:F1},{9:F1},{10:G5},{11:G5},{12:G5},{13:G5},{14:G5},{15:G5},{16:G5},{17:G5},{18:G5},{19:G5},{20:G5},{21:G5},{22:G5},{23:G5},{24:G5},{25:G5},{26:G5},{27:G5},{28:G5},{29:G5}\n", Planetarium.GetUniversalTime(), v.altitude, v.srfSpeed, v.mach, v.dynamicPressurekPa, angle, p.partInfo.name, p.skinTemperature, p.skinUnexposedTemperature, p.temperature,
                    p.radiativeArea, p.exposedArea, w.Front[k], d.convectionArea, p.skinExposedAreaFrac, d.convectionTempMultiplier, w.Air[k], d.convectionCoeffMultiplier, w.Grip[k], d.convectionAreaMultiplier, d.finalCoeff, d.postShockExtTemp, p.skinThermalMass, p.thermalMass, d.convectionFlux, d.radiationFlux + d.unexpRadiationFlux, d.skinInteralConductionFlux + d.unexpSkinInternalConductionFlux, d.skinConductionFlux, d.intConductionFlux, p.thermalInternalFluxPrevious));
            }
            string file = KSPUtil.ApplicationRootPath + "Logs/autopilot/warmth.csv"; if (name == "new" || !System.IO.File.Exists(file)) System.IO.File.WriteAllText(file, "t,high,fast,mach,q,angle,part,skin,back,inside,round,exposed,front,area,share,air,air_paper,grip,grip_paper,behind,coeff,hot,skinmass,mass,conv,rad,into,side,inner,made\n");
            System.IO.File.AppendAllText(file, b.ToString()); return n + " parts at " + angle.ToString("F1") + " degrees";
        }
        /// <summary>Every way down to the runway from the orbit it is in, by how steep it is: the burn, how long the heat lasts, how hot what gets.</summary>
        public static string Steep(string where)
        {
            Vessel v = FlightGlobals.ActiveVessel; World w = SkyNow.Of(v.mainBody); double la = -0.0486, lo = -74.7244, now = Planetarium.GetUniversalTime(); Conic path = SkyNow.PathOf(v); AirTable sky = FallNow.AirOver(v.mainBody); Wings wings = Wings.Of(v); var law = new Law(wings); double e = Return.Energy(w, wings, sky, Fields.Near(w, la, lo, 16000), 70); var k = System.Diagnostics.Stopwatch.StartNew(); HeatTable heat = WarmthNow.Of(v); string s = heat.Parts.Count + " parts read in " + k.ElapsedMilliseconds + " ms";
            foreach (double[] x in Glide.Steeps)
            {
                Drop d = Glide.Into(w, path, sky, law, la, lo, w.Radius + x[0] * w.Air, e, now + 100, 6 * path.Period, null, x[1]); if (d == null) { s += "\n" + x[0] + ": none"; continue; }
                d.Burn.After.At(d.Burn.When, out V3 r, out V3 u); var way = new System.Collections.Generic.List<double[]>(); Glide.Fly(w, sky, law, r, u, d.Burn.When, la, lo, x[1], 0, e, 0, 0, way); double slow = 0; foreach (double[] p in way) if (p[3] > 4.5) slow = p[0] - way[0][0]; k.Restart(); double most = heat.Most(way, d.Burn.When - now, out string which, out bool skin);
                s += "\n" + x[0].ToString("F2") + " " + x[1].ToString("F2") + ": burn " + d.Burn.Size.ToString("F0") + ", " + slow.ToString("F0") + " s to mach 4.5, " + d.Gs.ToString("F1") + " g, " + which + (skin ? " skin " : " inside ") + (100 * most).ToString("F0") + "% (" + k.ElapsedMilliseconds + " ms)";
            }
            return s;
        }
        /// <summary>Tanks that never run dry, for ways no stock craft has the fuel for.</summary>
        public static string Endless(string on) { CheatOptions.InfinitePropellant = on == "1"; return "endless fuel " + CheatOptions.InfinitePropellant; }
        public static string Says()
        {
            Vessel v = FlightGlobals.ActiveVessel; Box b = Captain.I.Box; if (v == null || b == null) return "nothing";
            Orbit o = v.orbit;
            return (b.On ? "on" : "off") + " | stop " + b.Trip.On + "/" + b.Trip.Stops.Count + " | " + Captain.I.Doing + " | " + Captain.I.Says + " | fault: " + b.Notes.Fault + " | " + v.mainBody.bodyName + " " + v.situation + " alt " + v.altitude.ToString("F0") + " pe " + o.PeA.ToString("F0") + " ap " + o.ApA.ToString("F0") + " inc " + o.inclination.ToString("F2") + " lat " + v.latitude.ToString("F3") + " lon " + v.longitude.ToString("F3") + " | dv " + Ship.Of(v).Speed.ToString("F0") + " | ut " + Planetarium.GetUniversalTime().ToString("F0") + " x" + TimeWarp.CurrentRate.ToString("F0") + (v.packed ? " rails" : "");
        }
    }
#endif
}
