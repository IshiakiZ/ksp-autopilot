using System;
using System.Collections.Generic;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>The part's own: its trip is kept with the craft from the hangar on; and its buttons, and its light.</summary>
    public sealed class ModuleAutopilot : PartModule
    {
        public Box Box = new Box();
        /// <summary>Every one there is in the scene.</summary>
        public static readonly List<ModuleAutopilot> All = new List<ModuleAutopilot>();

        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "Autopilot")] public string status = "Off";

        // ---------------------------------------------------------------- kept

        public override void OnLoad(ConfigNode node) => Box.Load(node);
        public override void OnSave(ConfigNode node) => Box.Save(node);
        /// <summary>(Copied in the hangar: the copy's trip is its own.)</summary>
        public override void OnCopy(PartModule from) { if (from is ModuleAutopilot a) { Box = new Box(); Box.Trip.Take(a.Box.Trip); } }

        public void OnDestroy() { All.Remove(this); }

        // ---------------------------------------------------------------- its buttons

        /// <summary>The craft's: with two of these on it (one on each side) there is still one trip, and every one of them works it.</summary>
        Box Whole => (HighLogic.LoadedSceneIsFlight ? Box.Of(vessel) : HighLogic.LoadedSceneIsEditor ? Desk.Here() : null) ?? Box;
        /// <summary>(The game presses a button, and an action, on the part's twins too, in the same moment: once is enough.)</summary>
        static bool Once() { if (Time.frameCount == pressed) return false; pressed = Time.frameCount; return true; }
        static int pressed = -1;

        [KSPEvent(guiActive = true, guiActiveEditor = true, guiActiveUncommand = true, guiName = "Plan a trip")]
        public void Plan() { if (Once()) Desk.Show(Whole); }

        [KSPEvent(guiActive = true, guiName = "Go")]
        public void Switch() { if (!Once()) return; Box b = Whole; if (b.On && !b.Notes.Waits) Halt(b); else if (b.Trip.Now == null) Desk.Show(b); else Captain.I.Go(b); }

        [KSPAction("Autopilot: go or stop")]
        public void SwitchAction(KSPActionParam p) { Switch(); }
        [KSPAction("Autopilot: stop")]
        public void StopAction(KSPActionParam p) { Box b = Whole; if (b.On) Halt(b); }
        /// <summary>(Of a craft near by, not the one being flown: only its own trip.)</summary>
        static void Halt(Box b) { if (Captain.I.Box == b) Captain.I.Stop(); else b.On = false; }

        // ---------------------------------------------------------------- its light

        Material lamp; Color shown = Color.clear;
        static readonly int Glow = Shader.PropertyToID("_EmissiveColor");

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            // (two on one craft had the same trip in the hangar: from the pad on it is in one of them)
            if (HighLogic.LoadedSceneIsFlight && !Box.On && Box.Trip.Stops.Count > 0)
                foreach (ModuleAutopilot m in All) if (m != null && m != this && m.vessel == vessel && m.Box.Trip.Same(Box.Trip)) { Box = new Box(); break; }
            if (!All.Contains(this)) All.Add(this);
            foreach (Renderer r in part.FindModelComponents<Renderer>()) if (r.name.StartsWith("lamp", StringComparison.OrdinalIgnoreCase)) lamp = r.material;
            Shine(Color.black);
        }

        void Shine(Color c) { if (lamp == null || c == shown) return; shown = c; lamp.SetColor(Glow, c); }

        public override void OnUpdate()
        {
            if (vessel == null) return;
            Box b = Whole; bool on = b.On, mine = vessel == FlightGlobals.ActiveVessel && Captain.I.Box == b; string wrong = b.Notes.Fault;
            string s = on ? mine && Captain.I.Doing.Length > 0 ? Captain.I.Doing : "On" : wrong.Length > 0 ? wrong : b.Trip.Now == null ? "Off" : "Ready";
            if (s != status) status = s;
            BaseEvent e = Events["Switch"];
            if (e != null) { string g = !on ? "Go" : b.Notes.Waits ? "Go on" : "Stop"; if (e.guiName != g) e.guiName = g; }
            // (green while it flies, breathing while it waits, amber when it needs you, blue with a trip set)
            float t = Time.realtimeSinceStartup;
            bool waits = on && (b.Notes.Waits || mine && Pilot.I.Program is Coast), fault = !on && wrong.Length > 0;
            float k = waits ? 0.35f + 0.35f * Mathf.Sin(t * 1.6f) : fault ? (Mathf.Repeat(t, 1.2f) < 0.6f ? 1f : 0.1f) : 1f;
            Shine(on ? new Color(0.15f, 1f, 0.35f) * (Mathf.Round(k * 32f) / 32f) : fault ? new Color(1f, 0.55f, 0.08f) * k : b.Trip.Now != null ? new Color(0.10f, 0.32f, 0.55f) : Color.black);
        }

        public override string GetInfo() => "";
        public override string GetModuleDisplayName() => "Autopilot";
    }
}
