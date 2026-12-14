using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using GTWPracticeMod.UI;
using UnityEngine;
using GamePlayer = Isto.GTW.Player.PlayerController;
using UObject = UnityEngine.Object;

namespace GTWPracticeMod
{
    /// <summary>
    /// Watch (from GTW TAS Tools): live values from the game, read every frame, with the change since the previous
    /// frame and a graph of the last few hundred frames. Managed in the menu's Watch tab, and optionally shown on
    /// screen while playing.
    ///
    /// A watch is a path: a root, then fields, properties or no-argument methods separated by dots, e.g.
    ///   Player.Rigidbody.linearVelocity.magnitude     Player._grabCooldownTimeLeft     Camera.transform.eulerAngles.y
    /// Roots: Player (the player controller), Camera (the main camera), or any game script's type name, which means
    /// the one of that type nearest the player. Private fields work too.
    /// </summary>
    internal static class Watch
    {
        public const int HistoryLength = 600;

        internal sealed class Item
        {
            public string Path;
            public string Text = "", Short = "";
            public double Value = double.NaN, Prev = double.NaN;
            public bool Numeric;
            public string Error;
            public readonly List<double> History = new List<double>();
        }

        public static readonly List<Item> Items = new List<Item>();
        private static bool _loaded;

        private static readonly string[] Defaults =
        {
            "Player.Rigidbody.position",
            "Player.Rigidbody.linearVelocity.magnitude",
            "Player.Rigidbody.angularVelocity.magnitude",
            "Player.PlayerCollisionHandler.IsGrounded",
            "Player.IsGrabLinkActive",
            "Player._grabCooldownTimeLeft",
            "Player._highFrictionModeTime",
        };

        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            foreach (var p in Store.Settings.Watches ?? new List<string>(Defaults))
                if (!string.IsNullOrWhiteSpace(p)) Items.Add(new Item { Path = p.Trim() });
        }

        /// <summary>Back to the saved list (or the starting one).</summary>
        public static void Reload()
        {
            Items.Clear();
            _loaded = false;
            Load();
        }

        /// <summary>Whether to read the watches this frame: on the Watch tab, or showing on screen.</summary>
        public static bool Needed => Store.Settings.WatchHud || Menu.Open && Menu.OnWatchTab;

        private static void Save()
        {
            Store.Settings.Watches = Items.Select(i => i.Path).ToList();
            Store.Mark();
        }

        public static bool Add(string path)
        {
            Load();
            path = (path ?? "").Trim();
            if (path.Length == 0 || Items.Any(w => w.Path == path)) return false;
            var w = new Item { Path = path };
            Read(w);
            Items.Add(w);
            Save();
            return true;
        }

        public static void Remove(Item w)
        {
            Items.Remove(w);
            if (Store.Settings.WatchGraph == w.Path) Store.Settings.WatchGraph = null;
            Save();
        }

        public static void MoveUp(Item w)
        {
            int i = Items.IndexOf(w);
            if (i <= 0) return;
            Items[i] = Items[i - 1];
            Items[i - 1] = w;
            Save();
        }

        public static Item Graphed
        {
            get
            {
                var g = Store.Settings.WatchGraph;
                return g == null ? null : Items.FirstOrDefault(w => w.Path == g);
            }
        }

        public static void ToggleHud()
        {
            var s = Store.Settings;
            s.WatchHud = !s.WatchHud;
            Store.Mark();
            Toast.Show(s.WatchHud ? "Watch on screen" : "Watch hidden");
        }

        /// <summary>
        /// From LateUpdate while the watches are showing: reads each one. When the game moved on a frame, the previous
        /// value becomes Δ's base and the value goes into the graph's history.
        /// </summary>
        public static void Sample()
        {
            Load();
            bool advanced = Time.deltaTime > 0f;
            // numbers every frame for Δ and the graph; the text people read only 10 times a second
            bool text = Time.unscaledTime >= _nextText;
            if (text) _nextText = Time.unscaledTime + 0.1f;
            foreach (var w in Items)
            {
                double before = w.Value;
                Read(w, text);
                if (!advanced) continue;
                w.Prev = before;
                if (!w.Numeric) { w.History.Clear(); continue; }
                w.History.Add(w.Value);
                if (w.History.Count > HistoryLength) w.History.RemoveRange(0, w.History.Count - HistoryLength);
            }
        }

        private static float _nextText;

        public static string Delta(Item w)
        {
            if (!w.Numeric || double.IsNaN(w.Prev) || double.IsNaN(w.Value)) return "";
            double d = w.Value - w.Prev;
            return Math.Abs(d) < 1e-9 ? "·" : (d > 0 ? "+" : "") + d.ToString("0.0000", CultureInfo.InvariantCulture);
        }

        private static readonly HashSet<string> Generic = new HashSet<string> { "x", "y", "z", "w", "magnitude", "sqrMagnitude", "normalized", "eulerAngles", "Elapsed()", "position", "rotation" };

        /// <summary>
        /// A short name for the on-screen list: the last part of the path, with the one before it when the last is
        /// generic (linearVelocity.magnitude), and no leading underscore.
        /// </summary>
        public static string ShortPath(string p)
        {
            var parts = p.Split('.');
            int n = parts.Length;
            string last = parts[n - 1].TrimStart('_');
            if (n >= 3 && Generic.Contains(parts[n - 1])) last = parts[n - 2].TrimStart('_') + "." + last;
            return last;
        }

        // ---------------- path resolution

        private static Dictionary<string, Type> _gameTypes;

        private static Type GameType(string name)
        {
            if (_gameTypes == null)
            {
                _gameTypes = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var an = asm.GetName().Name;
                    if (an != "Assembly-CSharp" && !an.StartsWith("Isto") && an != "UnityEngine.CoreModule" && an != "UnityEngine.PhysicsModule") continue;
                    Type[] types;
                    try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types; }
                    foreach (var t in types)
                        if (t != null && typeof(Component).IsAssignableFrom(t) && !_gameTypes.ContainsKey(t.Name)) _gameTypes[t.Name] = t;
                }
            }
            _gameTypes.TryGetValue(name, out var found);
            return found;
        }

        private static readonly Dictionary<Type, (UObject obj, float until)> Nearest = new Dictionary<Type, (UObject, float)>();

        /// <summary>The object a root name stands for.</summary>
        private static object Root(string name, out string error)
        {
            error = null;
            var p = GamePlayer.CurrentPlayer;
            if (name.Equals("Player", StringComparison.OrdinalIgnoreCase)) { if (p == null) error = "no player"; return p; }
            if (name.Equals("Camera", StringComparison.OrdinalIgnoreCase)) return Camera.main;
            var t = GameType(name);
            if (t == null) { error = $"no game type called {name}"; return null; }
            if (Nearest.TryGetValue(t, out var c) && c.obj != null && Time.unscaledTime < c.until) return c.obj;
            UObject best = null;
            float bestD = float.MaxValue;
            var from = p != null && p.Rigidbody != null ? p.Rigidbody.position : Vector3.zero;
            foreach (var o in UObject.FindObjectsByType(t, FindObjectsSortMode.None))
            {
                var comp = o as Component;
                if (comp == null) continue;
                float d = (comp.transform.position - from).sqrMagnitude;
                if (d < bestD) { bestD = d; best = o; }
            }
            Nearest[t] = (best, Time.unscaledTime + 2f); // searching the level is slow: look again every 2 seconds
            if (best == null) error = $"no {name} in the level";
            return best;
        }

        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        private static readonly Dictionary<(Type, string), Func<object, object>> Accessors = new Dictionary<(Type, string), Func<object, object>>();

        /// <summary>Reads one member (field, property, or "Name()" no-argument method, including extension methods) of an object.</summary>
        public static object ReadMember(object obj, string name, out string error)
        {
            error = null;
            if (obj == null) { error = "null"; return null; }
            if (obj is UObject u && u == null) { error = "destroyed"; return null; }
            var key = (obj.GetType(), name);
            if (!Accessors.TryGetValue(key, out var get)) Accessors[key] = get = MakeAccessor(obj.GetType(), name);
            if (get == null) { error = $"no member {name}"; return null; }
            try { return get(obj); }
            catch (Exception e) { error = (e.InnerException ?? e).GetType().Name; return null; }
        }

        private static Func<object, object> MakeAccessor(Type type, string name)
        {
            if (name.EndsWith("()"))
            {
                var mname = name.Substring(0, name.Length - 2);
                for (var t = type; t != null; t = t.BaseType)
                    foreach (var m in t.GetMethods(Members | BindingFlags.DeclaredOnly))
                    {
                        if (m.Name != mname || m.ReturnType == typeof(void) || m.IsGenericMethodDefinition) continue;
                        var ps = m.GetParameters();
                        if (!Array.TrueForAll(ps, p => p.IsOptional)) continue;
                        var args = Array.ConvertAll(ps, p => p.DefaultValue);
                        return o => m.Invoke(o, args);
                    }
                // extension methods (e.g. DOTween's tween.Elapsed()) in static *Extensions classes of the type's assemblies
                for (var t = type; t != null; t = t.BaseType)
                {
                    Type[] types;
                    try { types = t.Assembly.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types; }
                    foreach (var st in types)
                    {
                        if (st == null || !st.IsAbstract || !st.IsSealed || !st.Name.EndsWith("Extensions")) continue;
                        foreach (var m in st.GetMethods(BindingFlags.Static | BindingFlags.Public))
                        {
                            if (m.Name != mname || m.ReturnType == typeof(void) || m.IsGenericMethodDefinition) continue;
                            var ps = m.GetParameters();
                            if (ps.Length == 0 || !ps[0].ParameterType.IsAssignableFrom(type)) continue;
                            bool ok = true;
                            for (int i = 1; i < ps.Length; i++) ok &= ps[i].IsOptional;
                            if (!ok) continue;
                            return o =>
                            {
                                var args = new object[ps.Length];
                                args[0] = o;
                                for (int i = 1; i < ps.Length; i++) args[i] = ps[i].DefaultValue;
                                return m.Invoke(null, args);
                            };
                        }
                    }
                }
                return null;
            }
            for (var t = type; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, Members | BindingFlags.DeclaredOnly);
                if (f != null) return o => f.GetValue(o);
                var p = t.GetProperty(name, Members | BindingFlags.DeclaredOnly);
                if (p != null && p.GetIndexParameters().Length == 0 && p.CanRead) return o => p.GetValue(o);
            }
            return null;
        }

        public static object Resolve(string path, out string error)
        {
            var parts = path.Split('.');
            object o = Root(parts[0].Trim(), out error);
            for (int i = 1; i < parts.Length && error == null; i++)
            {
                if (o == null) { error = "null at " + parts[i - 1]; break; }
                o = ReadMember(o, parts[i].Trim(), out error);
            }
            return o;
        }

        /// <summary>A value as text: full precision for the menu, shorter (<paramref name="compact"/>) for the on-screen list.</summary>
        public static string Show(object v, bool compact = false)
        {
            string f1 = compact ? "0.000" : "0.000000", f3 = compact ? "0.00" : "0.0000";
            switch (v)
            {
                case null: return "null";
                case float f: return f.ToString(f1, CultureInfo.InvariantCulture);
                case double d: return d.ToString(f1, CultureInfo.InvariantCulture);
                case Vector3 v3: return $"({v3.x.ToString(f3, CultureInfo.InvariantCulture)}, {v3.y.ToString(f3, CultureInfo.InvariantCulture)}, {v3.z.ToString(f3, CultureInfo.InvariantCulture)})";
                case Vector2 v2: return $"({v2.x.ToString(f3, CultureInfo.InvariantCulture)}, {v2.y.ToString(f3, CultureInfo.InvariantCulture)})";
                case Quaternion q: var e = q.eulerAngles; return $"euler ({e.x:0.0}, {e.y:0.0}, {e.z:0.0})";
                case UObject uo: return uo == null ? "destroyed" : $"{uo.name} ({uo.GetType().Name})";
                case string s: return '"' + s + '"';
                case ICollection c: return $"{v.GetType().Name} ×{c.Count}";
            }
            var str = v.ToString();
            return str.Length > 80 ? str.Substring(0, 80) + "…" : str;
        }

        private static bool AsNumber(object v, out double d)
        {
            switch (v)
            {
                case float f: d = f; return true;
                case double x: d = x; return true;
                case int i: d = i; return true;
                case long l: d = l; return true;
                case uint u: d = u; return true;
                case short s: d = s; return true;
                case byte b: d = b; return true;
                case bool bo: d = bo ? 1 : 0; return true;
                case Enum en: d = Convert.ToDouble(en, CultureInfo.InvariantCulture); return true;
            }
            d = double.NaN;
            return false;
        }

        private static void Read(Item w, bool text = true)
        {
            var v = Resolve(w.Path, out var err);
            if (err != null)
            {
                if (w.Error != err) w.Text = w.Short = err;
                w.Error = err;
                w.Numeric = false;
                w.Value = double.NaN;
                return;
            }
            w.Error = null;
            w.Numeric = AsNumber(v, out w.Value);
            if (text || w.Text.Length == 0)
            {
                w.Text = Show(v);
                w.Short = Show(v, true);
            }
        }

        // ---------------- drawing

        /// <summary>The graph of a watch's history in <paramref name="r"/> (Repaint only). <paramref name="size"/>: label text size.</summary>
        public static void DrawGraph(Rect r, Item w, float size = 12f)
        {
            if (Event.current.type != EventType.Repaint) return;
            Theme.Box(r, new Color(0f, 0f, 0f, 0.35f), 6);
            var h = w.History;
            if (h.Count < 2) { Theme.Write(new Rect(r.x + 8, r.y, r.width - 16, r.height), "Play a few frames to fill the graph", Theme.Dim, size); return; }
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var v in h) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
            if (hi - lo < 1e-9) { hi += 0.5; lo -= 0.5; }
            float span = Mathf.Max(1, h.Count - 1);
            float top = r.y + size + 8, bottom = r.yMax - size - 8;
            float X(int i) => r.x + 4f + i / span * (r.width - 8f);
            float Y(double v) => bottom - (float)((v - lo) / (hi - lo)) * (bottom - top);
            var col = Theme.Primary;
            float cw = Mathf.Max(1f, (r.width - 8f) / span);
            for (int i = 0; i < h.Count; i++)
            {
                float x = X(i), y = Y(h[i]);
                float ya = y, yb = y;
                if (i > 0) { float yp = Y(h[i - 1]); ya = Mathf.Min(y, yp); yb = Mathf.Max(y, yp); }
                Theme.Fill(new Rect(x - 1f, ya - 1f, 2f, yb - ya + 2f), col);
                if (cw > 2f) Theme.Fill(new Rect(x, y - 1f, cw, 2f), col);
            }
            Theme.Fill(new Rect(X(h.Count - 1) - 3f, Y(h[h.Count - 1]) - 3f, 6f, 6f), Color.white);

            // the value under the mouse
            string hover = "";
            var m = Event.current.mousePosition;
            if (r.Contains(m))
            {
                int i = Mathf.Clamp(Mathf.RoundToInt((m.x - r.x - 4f) / (r.width - 8f) * span), 0, h.Count - 1);
                Theme.Fill(new Rect(X(i) - 1f, r.y, 2f, r.height), new Color(1f, 1f, 1f, 0.4f));
                hover = $"  ·  {h.Count - 1 - i} frames ago: {h[i].ToString("0.0000", CultureInfo.InvariantCulture)}";
            }
            Theme.Write(new Rect(r.x + 8, r.y + 2, r.width - 16, size + 6), $"max {hi.ToString("0.000", CultureInfo.InvariantCulture)}{hover}", Theme.Soft, size);
            Theme.Write(new Rect(r.x + 8, r.yMax - size - 8, r.width - 16, size + 6), $"min {lo.ToString("0.000", CultureInfo.InvariantCulture)}  ·  last {h.Count} frames", Theme.Soft, size);
        }

        private static bool _dragging;
        private static int _hudCount = -1;
        private static float _valueW;
        private static Vector2 _grab;

        /// <summary>The on-screen list. While the menu is open it can be dragged anywhere.</summary>
        public static void DrawHud()
        {
            Load();
            var s = Store.Settings;
            var graphed = s.WatchHudGraph ? Graphed : null;
            if (Items.Count == 0 && graphed == null) return;
            var e = Event.current;
            bool movable = Menu.Open && !Ui.PadMode;
            if (!movable) _dragging = false;
            if (e.type != EventType.Repaint && !movable) return;

            float k = Menu.Scale * 0.8f;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
            float sw = Screen.width / k, sh = Screen.height / k;
            const float Row = 24f, Pad = 12f, Gap = 18f, Grip = 18f, NameSize = 14f, ValueSize = 14f, DeltaSize = 12f;
            // columns sized to what's in them, so names never run into values
            float nameW = 0f, valueW = 0f, deltaW = 0f;
            foreach (var w in Items)
            {
                nameW = Mathf.Max(nameW, Theme.Measure(ShortPath(w.Path), NameSize).x);
                valueW = Mathf.Max(valueW, Theme.Measure(w.Short, ValueSize, false, true).x);
                if (w.Numeric) deltaW = Mathf.Max(deltaW, Theme.Measure("-0.0000", DeltaSize, false, true).x);
            }
            // the box only grows while values change length, so it doesn't twitch; it shrinks again when the list changes
            if (Items.Count != _hudCount) { _hudCount = Items.Count; _valueW = 0f; }
            _valueW = Mathf.Max(_valueW, valueW, 90f);
            float W = Mathf.Max(Pad * 2 + nameW + Gap + _valueW + (deltaW > 0 ? Gap + deltaW : 0f), graphed != null ? 380f : 0f);
            float top = movable ? Grip : 0f;
            float h = top + Pad * 2 + Items.Count * Row + (graphed != null ? 110f + 8f : 0f);
            float x = s.WatchX < 0f ? 16f : s.WatchX * sw, y = s.WatchY < 0f ? Mathf.Round(sh * 0.2f) : s.WatchY * sh;
            var r = new Rect(Mathf.Clamp(x, 0f, Mathf.Max(0f, sw - W)), Mathf.Clamp(y, 0f, Mathf.Max(0f, sh - h)), W, h);

            if (movable)
            {
                var m = e.mousePosition;
                var screenM = new Vector2(m.x * k, m.y * k);
                switch (e.type)
                {
                    case EventType.MouseDown when e.button == 0 && r.Contains(m) && !Menu.ScreenRect.Contains(screenM):
                        _dragging = true;
                        _grab = m - r.position;
                        e.Use();
                        break;
                    case EventType.MouseDrag when _dragging:
                        r.position = m - _grab;
                        s.WatchX = Mathf.Clamp(r.x, 0f, sw - W) / sw;
                        s.WatchY = Mathf.Clamp(r.y, 0f, sh - h) / sh;
                        e.Use();
                        break;
                    case EventType.MouseUp when _dragging:
                        _dragging = false;
                        Store.Mark();
                        e.Use();
                        break;
                }
            }

            if (e.type == EventType.Repaint)
            {
                Theme.Box(r, Theme.Hud, 8, movable ? Theme.Primary : (Color?)null);
                if (movable) Theme.Write(new Rect(r.x + Pad, r.y + 4, W - Pad * 2, Grip), "drag to move", Theme.Muted, 11, TextAnchor.MiddleCenter);
                float ty = r.y + top + Pad;
                foreach (var w in Items)
                {
                    float vx = r.x + Pad + nameW + Gap;
                    Theme.Write(new Rect(r.x + Pad, ty, nameW, Row), ShortPath(w.Path), Theme.Dim, NameSize);
                    Theme.Write(new Rect(vx, ty, _valueW, Row), w.Short, w.Error != null ? Theme.Bad : Theme.Text, ValueSize, TextAnchor.MiddleLeft, true, true);
                    if (deltaW > 0) Theme.Write(new Rect(r.xMax - Pad - deltaW, ty, deltaW, Row), Delta(w), Theme.Muted, DeltaSize, TextAnchor.MiddleRight, false, true);
                    ty += Row;
                }
                if (graphed != null) DrawGraph(new Rect(r.x + Pad, ty + 8, W - Pad * 2, 110f), graphed, 11f);
            }
            GUI.matrix = old;
        }
    }
}
