using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace AutopilotMod
{
    /// <summary>A picture drawn by hand into pixels, on any thread: lines with soft edges, dashed or not, discs and rings. x to the right, y down.</summary>
    sealed class Sheetful
    {
        public readonly int W, H; readonly Color[] px;
        public Sheetful(int w, int h, Color back) { W = w; H = h; px = new Color[w * h]; for (int i = 0; i < px.Length; i++) px[i] = back; }

        void Put(int x, int y, Color c, float much)
        {
            float a = much * c.a; if (a <= 0f || x < 0 || y < 0 || x >= W || y >= H) return;
            int i = y * W + x; Color o = px[i]; px[i] = new Color(o.r + (c.r - o.r) * a, o.g + (c.g - o.g) * a, o.b + (c.b - o.b) * a, 1f);
        }

        void Line(Vector2 p, Vector2 q, Color c, float width)
        {
            float half = 0.5f * width, vx = q.x - p.x, vy = q.y - p.y, l2 = vx * vx + vy * vy;
            int xa = Math.Max(0, Mathf.FloorToInt(Mathf.Min(p.x, q.x) - half - 1f)), xb = Math.Min(W - 1, Mathf.CeilToInt(Mathf.Max(p.x, q.x) + half + 1f)), ya = Math.Max(0, Mathf.FloorToInt(Mathf.Min(p.y, q.y) - half - 1f)), yb = Math.Min(H - 1, Mathf.CeilToInt(Mathf.Max(p.y, q.y) + half + 1f));
            for (int y = ya; y <= yb; y++)
                for (int x = xa; x <= xb; x++)
                {
                    float ax = x + 0.5f - p.x, ay = y + 0.5f - p.y, t = l2 > 1e-6f ? (ax * vx + ay * vy) / l2 : 0f;
                    // (each piece keeps to its own length, half open: two that meet do not lay their colour twice)
                    if (t < 0f || t >= 1f) continue;
                    float dx = ax - t * vx, dy = ay - t * vy; Put(x, y, c, Mathf.Clamp01(half + 0.5f - Mathf.Sqrt(dx * dx + dy * dy)));
                }
        }

        public void Lines(IList<Vector2> p, Color c, float width, float dash = 0f, float gap = 0f)
        {
            float along = 0f, period = dash + gap;
            for (int i = 0; i + 1 < p.Count; i++)
            {
                float len = (p[i + 1] - p[i]).magnitude;
                if (dash <= 0f) { Line(p[i], p[i + 1], c, width); continue; }
                for (float s = 0f; s < len;)
                {
                    float into = (along + s) % period, left = into < dash ? dash - into : period - into, e = Mathf.Min(len, s + left);
                    if (into < dash) Line(Vector2.Lerp(p[i], p[i + 1], s / len), Vector2.Lerp(p[i], p[i + 1], e / len), c, width);
                    s = e + 1e-3f;
                }
                along += len;
            }
        }

        public void Disc(Vector2 m, float r, Color c) { Round(m, 0f, r, c); }
        public void Ring(Vector2 m, float r, Color c, float width) { Round(m, r - 0.5f * width, r + 0.5f * width, c); }
        void Round(Vector2 m, float from, float to, Color c)
        {
            for (int y = Math.Max(0, Mathf.FloorToInt(m.y - to - 1f)); y <= Math.Min(H - 1, Mathf.CeilToInt(m.y + to + 1f)); y++)
                for (int x = Math.Max(0, Mathf.FloorToInt(m.x - to - 1f)); x <= Math.Min(W - 1, Mathf.CeilToInt(m.x + to + 1f)); x++)
                {
                    float d = Mathf.Sqrt((x + .5f - m.x) * (x + .5f - m.x) + (y + .5f - m.y) * (y + .5f - m.y));
                    Put(x, y, c, Mathf.Clamp01(to + .5f - d) * (from > 0f ? Mathf.Clamp01(d - from + .5f) : 1f));
                }
        }
        /// <summary>A round body lit from one side.</summary>
        public void Ball(Vector2 m, float r, Color c, Vector2 light)
        {
            light.Normalize();
            for (int y = Math.Max(0, Mathf.FloorToInt(m.y - r - 1f)); y <= Math.Min(H - 1, Mathf.CeilToInt(m.y + r + 1f)); y++)
                for (int x = Math.Max(0, Mathf.FloorToInt(m.x - r - 1f)); x <= Math.Min(W - 1, Mathf.CeilToInt(m.x + r + 1f)); x++)
                {
                    float dx = (x + .5f - m.x) / r, dy = (y + .5f - m.y) / r, d = Mathf.Sqrt(dx * dx + dy * dy), z = Mathf.Sqrt(Mathf.Max(0f, 1f - d * d)), lit = light == Vector2.zero ? 1f : Mathf.Clamp01(0.75f * (dx * light.x + dy * light.y) + 0.5f * z + 0.12f);
                    float k = 0.22f + 0.95f * lit; Put(x, y, new Color(Mathf.Min(1f, c.r * k), Mathf.Min(1f, c.g * k), Mathf.Min(1f, c.b * k), 1f), Mathf.Clamp01((1f - d) * r + .5f));
                }
        }

        /// <summary>The pixels as a texture takes them: rows from the bottom.</summary>
        public Color32[] Rows() { var o = new Color32[W * H]; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) o[(H - 1 - y) * W + x] = px[y * W + x]; return o; }
    }

    /// <summary>
    /// The chart of a sun or planet and what goes round it, seen from the north: distances drawn by their square roots, so that the
    /// near ones are not lost beside the far; the trip's legs on it as dashed ways from world to world.
    /// </summary>
    sealed class Chart
    {
        public sealed class Dot { public World World; public Vector2 At; public float Size; public bool Craft; public string Name; }

        Texture2D shown; Task<KeyValuePair<Color32[], List<Dot>>> work; string made = "", making = ""; int w, h; float lastAt = -100f;
        public List<Dot> Dots = new List<Dot>();
        public Texture2D Picture => shown;

        static readonly Color Back = new Color(0.035f, 0.042f, 0.060f), Faint = new Color(0.42f, 0.47f, 0.56f, 0.55f), Way = new Color(0.35f, 1f, 0.55f, 1f);

        /// <summary>Asks for the chart as it should be now; a new one is drawn when something on it has changed, on a thread of its own.</summary>
        public void Want(World middle, World chosen, List<Leg> legs, Conic craft, double now, int wide, int high, World holds)
        {
            if (work != null)
            {
                if (!work.IsCompleted) return;
                if (!work.IsFaulted)
                {
                    if (shown == null || shown.width != w || shown.height != h) { if (shown != null) UnityEngine.Object.Destroy(shown); shown = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "Autopilot: chart" }; }
                    shown.SetPixels32(work.Result.Key); shown.Apply(false); Dots = work.Result.Value; made = making;
                }
                else Say.Warn(work.Exception.ToString());
                work = null;
            }
            double least = double.MaxValue; foreach (World m in middle.Moons) least = Math.Min(least, m.Path.Period);
            string key = middle.Name + "/" + chosen?.Name + "/" + (legs != null ? legs.GetHashCode() : 0) + "/" + (craft != null) + "/" + holds?.Name + "/" + wide + "x" + high + "/" + Math.Floor(now / Math.Max(60, Math.Min(least, 1e7) / 400));
            if (key == made && shown != null || Time.realtimeSinceStartup - lastAt < 0.2f && key.StartsWith(middle.Name + "/" + chosen?.Name + "/", StringComparison.Ordinal) && shown != null) return;
            making = key; w = wide; h = high; lastAt = Time.realtimeSinceStartup;
            var tints = new Dictionary<World, Color>(); foreach (World m in middle.Moons) tints[m] = Tint(m); tints[middle] = Tint(middle);
            work = Task.Run(() => Draw(middle, chosen, legs, craft, now, wide, high, tints, holds));
        }

        public void Shut() { if (shown != null) UnityEngine.Object.Destroy(shown); shown = null; made = ""; }

        static readonly Dictionary<string, Color> tints = new Dictionary<string, Color>();
        /// <summary>A world's own colour: its picture as the map shows it, drawn down to a few points and those taken together; made a little stronger, to be told apart by.</summary>
        public static Color Tint(World m)
        {
            if (tints.TryGetValue(m.Name, out Color had)) return had;
            CelestialBody b = SkyNow.Body(m); Color c = new Color(0.72f, 0.74f, 0.78f);
            if (m.Over == null) c = new Color(1f, 0.87f, 0.45f);
            else
                try
                {
                    Texture face = Atlas.FaceOf(b); if (face == null) return b != null && b.orbitDriver != null ? b.orbitDriver.orbitColor : c;
                    RenderTexture was = RenderTexture.active, few = RenderTexture.GetTemporary(16, 8, 0, RenderTextureFormat.ARGB32), some = RenderTexture.GetTemporary(256, 128, 0, RenderTextureFormat.ARGB32);
                    Graphics.Blit(face, some); Graphics.Blit(some, few); RenderTexture.active = few; var t = new Texture2D(16, 8, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0f, 0f, 16f, 8f), 0, 0); RenderTexture.active = was; RenderTexture.ReleaseTemporary(few); RenderTexture.ReleaseTemporary(some);
                    Vector3 sum = Vector3.zero; for (int y = 2; y < 6; y++) for (int x = 0; x < 16; x++) { Color p = t.GetPixel(x, y); sum += new Vector3(p.r, p.g, p.b); } UnityEngine.Object.Destroy(t); sum /= 64f; c = new Color(sum.x, sum.y, sum.z);
                }
                catch (Exception x) { Say.Warn(x.Message); }
            Color.RGBToHSV(c, out float hue, out float sat, out float val); c = Color.HSVToRGB(hue, Mathf.Clamp(sat * 1.35f, 0f, 0.72f), Mathf.Clamp(val * 1.3f, 0.70f, 0.98f)); c.a = 1f; tints[m.Name] = c; return c;
        }

        static KeyValuePair<Color32[], List<Dot>> Draw(World middle, World chosen, List<Leg> legs, Conic craft, double now, int w, int h, Dictionary<World, Color> tints, World holds)
        {
            var s = new Sheetful(w, h, Back); var dots = new List<Dot>(); float unit = h / 380f, full = 0.5f * Mathf.Min(w, h) - 16f * unit; var mid = new Vector2(0.5f * w, 0.5f * h);
            double most = 0; foreach (World m in middle.Moons) most = Math.Max(most, m.Path.ApR);
            if (most <= 0) most = craft != null && craft.Alpha > 0 ? craft.ApR * 1.2 : 6 * middle.Radius;
            // (wide pictures use their width: the outermost ways may pass above and below)
            float core = 13f * unit, room = full - core;
            Vector2 At(V3 r) { double d = Math.Sqrt(r.X * r.X + r.Y * r.Y); if (d < 1) return mid; float k = core + room * (float)Math.Sqrt(Math.Max(0, d - middle.Radius) / (most - middle.Radius)); return mid + new Vector2((float)(r.X / d), (float)(-r.Y / d)) * k; }
            List<Vector2> Track(Conic c, double from, double to, int n) { var p = new List<Vector2>(); for (int i = 0; i <= n; i++) p.Add(At(c.PlaceAt(from + (to - from) * i / n))); return p; }
            List<Vector2> Round(Conic c)
            {
                // (evenly by the angle from its low point, so that a long orbit keeps its shape)
                var p = new List<Vector2>(); V3 x = c.Low, y = V3.Cross(c.H.Unit, x); double semi = c.H.Size2 / c.Mu;
                for (int i = 0; i <= 200; i++) { double a = 2 * Math.PI * i / 200; p.Add(At((x * Math.Cos(a) + y * Math.Sin(a)) * (semi / (1 + c.E * Math.Cos(a))))); }
                return p;
            }
            var rand = new System.Random(4); for (int i = 0; i < 90; i++) s.Disc(new Vector2(rand.Next(w), rand.Next(h)), (float)(0.35 + 0.5 * rand.NextDouble()) * unit, new Color(1f, 1f, 1f, (float)(0.10 + 0.35 * rand.NextDouble())));
            foreach (World m in middle.Moons) { Color c = tints[m]; c.a = m == chosen ? 0.95f : 0.42f; s.Lines(Round(m.Path), c, (m == chosen ? 1.8f : 1.1f) * unit); }
            if (craft != null && craft.Alpha > 0 && craft.ApR < middle.Reach) s.Lines(Round(craft), new Color(0.45f, 0.85f, 1f, 0.8f), 1.2f * unit);
            if (legs != null)
                foreach (Leg l in legs)
                {
                    if (l.Round != middle || l.Path == null) continue;
                    double bend = double.IsNaN(l.MidAt) || l.Bent == null ? l.There : l.MidAt; List<Vector2> p = Track(l.Path, l.Leaves, bend, 160); if (l.Bent != null && bend < l.There) p.AddRange(Track(l.Bent, bend, l.There, 60));
                    s.Lines(p, new Color(0f, 0f, 0f, 0.55f), 4.2f * unit); s.Lines(p, Way, 2f * unit, 7f * unit, 5f * unit); s.Ring(p[0], 5.5f * unit, Way, 1.5f * unit); s.Ring(p[p.Count - 1], 7.5f * unit, Way, 1.5f * unit);
                }
            // the one in the middle, its air, then the rest where they are now
            Color own = tints[middle]; if (middle.Over == null) for (int i = 5; i > 0; i--) s.Disc(mid, core * (0.62f + 0.13f * i), new Color(own.r, own.g * .9f, own.b * .7f, 0.10f));
            else if (middle.Air > 0) s.Ring(mid, core * 0.78f, new Color(0.55f, 0.75f, 1f, 0.5f), 2f * unit);
            s.Ball(mid, core * 0.68f, own, middle.Over == null ? Vector2.zero : new Vector2(-1f, -0.6f)); dots.Add(new Dot { World = middle, At = mid, Size = core * .7f });
            double big = 1; foreach (World m in middle.Moons) big = Math.Max(big, m.Radius);
            foreach (World m in middle.Moons)
            {
                Vector2 p = At(m.Path.PlaceAt(now)); float r = (3.2f + 4.6f * Mathf.Pow((float)(m.Radius / big), 0.45f)) * unit;
                s.Disc(p, r + 1.6f * unit, Back); s.Ball(p, r, tints[m], mid - p); if (m == chosen) s.Ring(p, r + 4f * unit, new Color(1f, 1f, 1f, 0.9f), 1.4f * unit); dots.Add(new Dot { World = m, At = p, Size = r });
                // (the craft is there, or at a moon of it: a small light beside it, in the colour the craft has on every map)
                if (m == holds) s.Disc(p + new Vector2(0.72f, -0.72f) * (r + 5f * unit), 2.4f * unit, new Color(0.45f, 0.85f, 1f));
            }
            if (craft != null) { Vector2 p = At(craft.PlaceAt(now)); s.Disc(p, 3.2f * unit, new Color(0.45f, 0.85f, 1f)); dots.Add(new Dot { Craft = true, At = p, Size = 3f * unit, Name = "" }); }
            return new KeyValuePair<Color32[], List<Dot>>(s.Rows(), dots);
        }
    }

    /// <summary>The flat map of a world: its own picture as the game's map shows it, laid out by latitude and longitude, moved and drawn nearer with the pointer.</summary>
    sealed class Atlas
    {
        World world; Texture face; float u0, u1, v0, v1; Texture2D night, dot; double nightAt = double.NaN; string nightFor = "";
        /// <summary>The time whose night is shown: when the craft gets there.</summary>
        public double When;
        /// <summary>The middle of what is shown, degrees, and how many times nearer than the whole world.</summary>
        public double Lat, Lon; public float Near = 1f;

        public void Of(World w) { if (w == world) return; world = w; Lat = Lon = 0; Near = 1f; face = null; Find(); }

        /// <summary>A world's picture as the game's map has it.</summary>
        public static Texture FaceOf(CelestialBody b)
        {
            if (b == null || b.scaledBody == null) return null;
            Renderer r = b.scaledBody.GetComponent<Renderer>(); if (r == null) r = b.scaledBody.GetComponentInChildren<Renderer>();
            return r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_MainTex") ? r.sharedMaterial.GetTexture("_MainTex") : null;
        }

        /// <summary>Which way the picture lies on the world: read from the shape it is wrapped on, where that can be read; else as the game's own worlds have it.</summary>
        void Find()
        {
            CelestialBody b = SkyNow.Body(world); if (b == null || b.scaledBody == null) return;
            // (longitude -180 to 180 is u0 to u1, latitude -90 to 90 is v0 to v1)
            u0 = -0.25f; u1 = 0.75f; v0 = 0f; v1 = 1f;
            try
            {
                face = FaceOf(b);
                Mesh m = b.scaledBody.GetComponent<MeshFilter>()?.sharedMesh; if (m == null || !m.isReadable) return;
                Vector3[] v = m.vertices; Vector2[] t = m.uv; if (t == null || t.Length != v.Length) return;
                // (u = a + lon / 360 or u = a - lon / 360, whichever the corners agree on)
                float[] best = null; float least = float.MaxValue;
                foreach (float sign in new[] { 1f, -1f })
                {
                    float sx = 0f, sy = 0f; int n = 0;
                    for (int i = 0; i < v.Length; i += Math.Max(1, v.Length / 700)) { Vector3 d = v[i].normalized; if (Mathf.Abs(d.y) > .9f) continue; float a = (t[i].x - sign * Mathf.Atan2(d.z, d.x) / (2f * Mathf.PI)) * 2f * Mathf.PI; sx += Mathf.Cos(a); sy += Mathf.Sin(a); n++; }
                    if (n == 0) continue; float off = 1f - Mathf.Sqrt(sx * sx + sy * sy) / n; if (off < least) { least = off; best = new[] { sign, Mathf.Atan2(sy, sx) / (2f * Mathf.PI) }; }
                }
                if (best != null && least < 0.05f) { u0 = best[1] - 0.5f * best[0]; u1 = best[1] + 0.5f * best[0]; }
                float up = 0f; for (int i = 0; i < v.Length; i += Math.Max(1, v.Length / 700)) up += v[i].normalized.y * (t[i].y - .5f); if (up < 0f) { v0 = 1f; v1 = 0f; }
            }
            catch (Exception x) { Say.Warn(x.Message); }
        }

        void Span(Rect at, out double wide, out double high) { wide = 360.0 / Near; high = wide * at.height / at.width; if (high > 180) { high = 180; } Lat = Math.Max(-90 + high / 2, Math.Min(90 - high / 2, Lat)); }
        public Vector2 To(Rect at, double lat, double lon) { Span(at, out double wide, out double high); double d = World.Wrap(lon - Lon); return new Vector2(at.x + (float)(0.5 + d / wide) * at.width, at.y + (float)(0.5 - (lat - Lat) / high) * at.height); }
        public void From(Rect at, Vector2 p, out double lat, out double lon) { Span(at, out double wide, out double high); lon = World.Wrap(Lon + ((p.x - at.x) / at.width - 0.5) * wide); lat = Math.Max(-89.5, Math.Min(89.5, Lat - ((p.y - at.y) / at.height - 0.5) * high)); }

        /// <summary>The wheel draws it nearer about the pointer; held with the right button it is moved. True: it was clicked, at this place.</summary>
        public bool Pointer(Rect at, out double lat, out double lon)
        {
            Event e = Event.current; lat = lon = 0; if (!at.Contains(e.mousePosition)) return false;
            if (e.type == EventType.ScrollWheel) { From(at, e.mousePosition, out double la, out double lo); Near = Mathf.Clamp(Near * Mathf.Pow(1.15f, -e.delta.y), 1f, 40f); From(at, e.mousePosition, out double lb, out double lc); Lat += la - lb; Lon = World.Wrap(Lon + World.Wrap(lo - lc)); e.Use(); }
            else if (e.type == EventType.MouseDrag && e.button != 0) { Span(at, out double wide, out double high); Lon = World.Wrap(Lon - e.delta.x / at.width * wide); Lat += e.delta.y / at.height * high; e.Use(); }
            else if (e.type == EventType.MouseDown && e.button == 0) { From(at, e.mousePosition, out lat, out lon); e.Use(); return true; }
            return false;
        }

        public void Draw(Rect at)
        {
            if (Event.current.type != EventType.Repaint) return;
            Span(at, out double wide, out double high);
            GUI.BeginGroup(at); var r = new Rect(0f, 0f, at.width, at.height);
            float a = (float)((Lon - wide / 2 + 180) / 360), b = (float)((Lon + wide / 2 + 180) / 360), c = (float)((Lat - high / 2 + 90) / 180), d = (float)((Lat + high / 2 + 90) / 180);
            Rect Cut(float x0, float x1, float y0, float y1, float p, float q, float s, float t) => new Rect(p + (q - p) * x0, s + (t - s) * y0, (q - p) * (x1 - x0), (t - s) * (y1 - y0));
            if (face != null) Strips(r, face, Cut(a, b, c, d, u0, u1, v0, v1));
            else { GUI.color = new Color(.25f, .27f, .3f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white; }
            Night(); if (night != null) GUI.DrawTextureWithTexCoords(r, night, Cut(a, b, c, d, 0f, 1f, 0f, 1f), true);
            GUI.EndGroup();
        }

        /// <summary>A picture that goes round a world, in pieces cut where it ends: not every one goes on from its other side by itself.</summary>
        static void Strips(Rect r, Texture t, Rect cut)
        {
            float ua = cut.x, ub = cut.x + cut.width, lo = Mathf.Min(ua, ub), hi = Mathf.Max(ua, ub); if (hi - lo < 1e-6f) return;
            for (int n = Mathf.FloorToInt(lo); n < hi; n++)
            {
                float p = Mathf.Max(lo, n), q = Mathf.Min(hi, n + 1); if (q - p < 1e-6f) continue;
                if (ub < ua) { float o = p; p = q; q = o; }
                float xa = r.x + r.width * (p - ua) / (ub - ua), xb = r.x + r.width * (q - ua) / (ub - ua);
                GUI.DrawTextureWithTexCoords(new Rect(xa, r.y, xb - xa, r.height), t, new Rect(p - n, cut.y, q - p, cut.height), false);
            }
        }

        /// <summary>The side away from the sun, darker.</summary>
        void Night()
        {
            if (world == null || world.Over == null) { if (night != null) UnityEngine.Object.Destroy(night); night = null; return; }
            // (made anew when the sun has gone on by a degree)
            if (night != null && nightFor == world.Name && Math.Abs(When - nightAt) < Math.Max(1, Math.Abs(world.Day) / 360)) return;
            if (night == null) night = new Texture2D(96, 48, TextureFormat.RGBA32, false) { wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, name = "Autopilot: night" };
            nightFor = world.Name; nightAt = When; world.Noon(When, out double la, out double lo); la *= Math.PI / 180; lo *= Math.PI / 180; var px = new Color32[96 * 48];
            for (int y = 0; y < 48; y++) for (int x = 0; x < 96; x++) { double p = ((y + .5) / 48 - .5) * Math.PI, q = ((x + .5) / 96 - .5) * 2 * Math.PI, s = Math.Sin(p) * Math.Sin(la) + Math.Cos(p) * Math.Cos(la) * Math.Cos(q - lo); px[y * 96 + x] = new Color32(0, 0, 8, (byte)(150 * Mathf.Clamp01((float)(.5 - s * 5)))); }
            night.SetPixels32(px); night.Apply(false);
        }

        public void Shut() { if (night != null) UnityEngine.Object.Destroy(night); night = null; if (dot != null) UnityEngine.Object.Destroy(dot); dot = null; world = null; face = null; }

        /// <summary>A soft round mark.</summary>
        public Texture2D Mark
        {
            get
            {
                if (dot != null) return dot;
                dot = new Texture2D(32, 32, TextureFormat.RGBA32, false) { name = "Autopilot: mark" }; var px = new Color32[1024];
                for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) { float d = Mathf.Sqrt((x - 15.5f) * (x - 15.5f) + (y - 15.5f) * (y - 15.5f)); px[y * 32 + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(14f - d)); }
                dot.SetPixels32(px); dot.Apply(false); return dot;
            }
        }
    }
}
