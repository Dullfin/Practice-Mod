using System;
using System.Collections.Generic;
using UnityEngine;

namespace GTWPracticeMod.UI
{
    /// <summary>
    /// A small layer over IMGUI so the menu works with a controller. Every interactive control gets an index in
    /// draw order; the stick moves a focus ring through them, A presses the focused one, left/right (and X/Y
    /// for bigger steps) change a focused value. Pad presses run between frames, never mid-draw, so IMGUI's
    /// layout never changes under it. Mouse clicks work as usual.
    /// </summary>
    internal static class Ui
    {
        public static int Focus;
        public static bool PadMode;          // show the focus ring (after the pad was used)
        private static int _count, _total;
        private static int _submit = -1, _adjust = -1;
        private static int _adjustDir;
        private static Action _deferred;
        public static Rect FocusRect;         // in the coordinates of the scroll view's content
        public static bool FocusMoved;
        private static float _repeatAt;

        /// <summary>Call at the start and end of a window's OnGUI. Indices are counted per pass; the repaint's count is the total.</summary>
        public static void BeginFrame() { _count = 0; _region = Header; _regionBuild.Clear(); _rectBuild.Clear(); _activeBuild = -1; }

        // ---------- regions: the header, the tab list (nav) and the open tab's content ----------
        // Up/down stay inside a region; left/right go between the tab list and its content.
        public const int Header = 0, Nav = 1, Content = 2;
        private static int _region;
        private static readonly List<int> _regionBuild = new List<int>();
        private static readonly List<Rect> _rectBuild = new List<Rect>();
        private static List<Rect> _rects = new List<Rect>();
        private static List<int> _regions = new List<int>();
        private static int _activeBuild = -1, _activeNav = -1, _lastContent = -1, _enterAfter = -1, _pendingSide;

        public static void Region(int r) => _region = r;

        /// <summary>The number field or slider the pad is editing (A to start, A or B to finish), or -1.</summary>
        public static int PadEdit = -1;

        /// <summary>B while editing a value finishes the edit instead of leaving the tab.</summary>
        public static bool TryEndEdit() { if (PadEdit < 0) return false; PadEdit = -1; return true; }
        /// <summary>Marks the control just drawn as the open tab, where left from the content returns to.</summary>
        public static void MarkActive() => _activeBuild = _count - 1;
        public static void ForgetContent() => _lastContent = -1;
        private static int RegionOf(int i) => i >= 0 && i < _regions.Count ? _regions[i] : Content;
        public static bool InContent => RegionOf(Focus) == Content;

        public static void BackToNav()
        {
            if (_activeNav < 0) return;
            _lastContent = Focus;
            Focus = _activeNav;
            FocusMoved = true;
        }

        private static void EnterContent()
        {
            int to = _lastContent >= 0 && RegionOf(_lastContent) == Content ? _lastContent : _regions.IndexOf(Content);
            if (to >= 0) { Focus = to; FocusMoved = true; }
        }

        /// <summary>
        /// The control straight below (d 1) or above (d -1) in the same region: the nearest row that way, then the
        /// control in it that lines up best with this one, so down runs down a column instead of through every control.
        /// </summary>
        private static int Stack(int from, int d)
        {
            if (from < 0 || from >= _rects.Count) return -1;
            var a = _rects[from];
            int region = RegionOf(from);
            bool Beyond(Rect b) => (d > 0 ? b.center.y - a.center.y : a.center.y - b.center.y) > Mathf.Max(2f, Mathf.Min(a.height, b.height) * 0.5f);
            float rowY = 0f, nearest = float.MaxValue;
            for (int i = 0; i < _rects.Count; i++)
            {
                if (i == from || RegionOf(i) != region || !Beyond(_rects[i])) continue;
                float gap = Mathf.Abs(_rects[i].center.y - a.center.y);
                if (gap < nearest) { nearest = gap; rowY = _rects[i].center.y; }
            }
            if (nearest == float.MaxValue) return -1;
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < _rects.Count; i++)
            {
                if (i == from || RegionOf(i) != region || !Beyond(_rects[i])) continue;
                var b = _rects[i];
                if (Mathf.Abs(b.center.y - rowY) > Mathf.Max(2f, b.height * 0.5f)) continue;
                float apart = Mathf.Max(0f, Mathf.Max(a.xMin, b.xMin) - Mathf.Min(a.xMax, b.xMax)); // 0 when they overlap
                float score = apart * 10f + Mathf.Abs(b.center.x - a.center.x);
                if (score < bestScore) { bestScore = score; best = i; }
            }
            return best;
        }

        /// <summary>The nearest control in the same region and row, to the right (dx 1) or left (dx -1), or -1.</summary>
        private static int Beside(int from, int dx)
        {
            if (from < 0 || from >= _rects.Count) return -1;
            var a = _rects[from];
            int best = -1;
            float bestGap = float.MaxValue;
            for (int i = 0; i < _rects.Count && i < _regions.Count; i++)
            {
                if (i == from || _regions[i] != _regions[from]) continue;
                var b = _rects[i];
                // same row: the vertical centres sit within each other's height
                if (Mathf.Abs(a.center.y - b.center.y) > Mathf.Max(a.height, b.height) * 0.5f) continue;
                float gap = dx > 0 ? b.center.x - a.center.x : a.center.x - b.center.x;
                if (gap <= 1f || gap >= bestGap) continue;
                bestGap = gap; best = i;
            }
            return best;
        }

        /// <summary>Left/right on a control that has no value to change.</summary>
        private static void Side(int dx)
        {
            switch (RegionOf(Focus))
            {
                case Nav:
                    if (dx > 0) { _submit = Focus; _lastContent = Focus == _activeNav ? _lastContent : -1; _enterAfter = Time.frameCount + 1; }
                    break;
                case Content:
                    // the control beside this one on the same row; off the left edge, back to the tab list
                    int side = Beside(Focus, dx);
                    if (side >= 0) { Focus = side; FocusMoved = true; }
                    else if (dx < 0) BackToNav();
                    break;
                default:
                    int n = Focus + dx;
                    if (RegionOf(n) == Header && n >= 0 && n < _total) { Focus = n; FocusMoved = true; }
                    break;
            }
        }
        public static void EndFrame()
        {
            if (Event.current.type != EventType.Repaint) return;
            _total = _count;
            _regions = new List<int>(_regionBuild);
            _rects = new List<Rect>(_rectBuild);
            _activeNav = _activeBuild;
            if (Focus >= _total && _total > 0) Focus = _total - 1;
            if (_pendingSide != 0) { Side(_pendingSide); _pendingSide = 0; }
            if (_enterAfter >= 0 && Time.frameCount > _enterAfter) { _enterAfter = -1; EnterContent(); }
        }

        /// <summary>Called once per frame from Update: reads the pad and runs a deferred press.</summary>
        public static void UpdateInput(bool open)
        {
            var d = _deferred;
            _deferred = null;
            d?.Invoke();
            if (!open || Capture.Active || GUIUtility.keyboardControl != 0) return; // typing (WASD feeds the UI axes) isn't navigation

            // Only real mouse use leaves pad mode: the hand on the mouse (motion or a click), not the cursor's position,
            // which jumps whenever the game re-locks or hides the cursor for a controller.
            float motion = Mathf.Abs(Input.GetAxisRaw("Mouse X")) + Mathf.Abs(Input.GetAxisRaw("Mouse Y"));
            if (motion > 0.05f || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) PadMode = false;
            if (Pad.AnyDown() >= 0) PadMode = true;

            // the pad's own stick, read straight from it: the game's UI axes also move with the mouse and WASD,
            // and stop reading the pad altogether while the game is in mouse mode
            var axes = Pad.HasRewiredPad ? Pad.Stick() : PadMode ? GameHooks.MenuAxes() : Vector2.zero;
            var dpad = Pad.DPadHeld();
            if (dpad != Vector2Int.zero) axes = new Vector2(dpad.x, dpad.y);
            int dy = axes.y > 0.5f ? -1 : axes.y < -0.5f ? 1 : 0;
            int dx = axes.x > 0.5f ? 1 : axes.x < -0.5f ? -1 : 0;
            if (dx == 0 && dy == 0) _repeatAt = 0f;
            else if (Time.unscaledTime >= _repeatAt)
            {
                _repeatAt = Time.unscaledTime + (_repeatAt == 0f ? 0.35f : 0.09f);
                PadMode = true;
                if (PadEdit >= 0 && PadEdit != Focus) PadEdit = -1;
                if (PadEdit >= 0) { _adjust = Focus; _adjustDir = dx != 0 ? dx : -dy; } // editing: up/right raise, down/left lower
                else if (dy != 0) Move(dy);
                else { _adjust = Focus; _adjustDir = dx; }
            }
            if (Pad.Down(Pad.A)) { PadMode = true; _submit = Focus; }
            if (Pad.Down(Pad.X)) { PadMode = true; _adjust = Focus; _adjustDir = -10; }
            if (Pad.Down(Pad.Y)) { PadMode = true; _adjust = Focus; _adjustDir = 10; }
        }

        public static void Move(int d)
        {
            if (_total <= 0) return;
            int region = RegionOf(Focus);
            if (_rects.Count >= _total)
            {
                int s = Stack(Focus, d);
                if (s >= 0) { Focus = s; FocusMoved = true; return; }
            }
            else
                for (int i = Focus + d; i >= 0 && i < _total; i += d)
                    if (RegionOf(i) == region) { Focus = i; FocusMoved = true; return; }
            // off the end of a region: the tab list runs up into the header, the header down into the open tab
            if (region == Nav && d < 0) { int h = _regions.LastIndexOf(Header, Mathf.Max(0, Mathf.Min(Focus, _regions.Count - 1))); if (h >= 0) { Focus = h; FocusMoved = true; } }
            else if (region == Header && d > 0 && _activeNav >= 0) { Focus = _activeNav; FocusMoved = true; }
            // tabs laid out across the top (the docked menu): down from the last row goes into the tab
            else if (region == Nav && d > 0) EnterContent();
        }

        public static void ResetFocus(int to = 0) { Focus = to; FocusMoved = true; PadEdit = -1; }

        private static int Register(out bool padPressed, out int adjust, bool adjustable = false, bool editable = false) => Register(GUILayoutUtility.GetLastRect(), out padPressed, out adjust, true, adjustable, editable);


        /// <summary>Registers a control; reports whether the pad pressed or adjusted it this frame.</summary>
        private static int Register(Rect r, out bool padPressed, out int adjust, bool fromLayout, bool adjustable = false, bool editable = false)
        {
            int i = _count++;
            _regionBuild.Add(_region);
            padPressed = false;
            adjust = 0;
            if (Event.current.type == EventType.Repaint)
            {
                if (fromLayout) r = GUILayoutUtility.GetLastRect();
                _rectBuild.Add(r);
                if (i == Focus)
                {
                    FocusRect = r;
                    if (PadMode) Ring(r, PadEdit == i);
                }
                if (_submit == i)
                {
                    _submit = -1;
                    // a number or slider: A starts editing it with the stick, A again finishes
                    if (editable) PadEdit = PadEdit == i ? -1 : i;
                    else padPressed = true;
                }
                if (_adjust == i && _adjustDir != 0)
                {
                    // left/right change a value (a number or slider only while it's being edited);
                    // anywhere else they step to the control beside it
                    if (adjustable && (!editable || PadEdit == i)) adjust = _adjustDir;
                    else if (Mathf.Abs(_adjustDir) == 1) _pendingSide = _adjustDir;
                    _adjustDir = 0; _adjust = -1;
                }
            }
            return i;
        }

        private static void Ring(Rect r, bool editing = false)
        {
            var c = editing ? Theme.Warn : Theme.Focus;
            const float t = 2f;
            Theme.Fill(new Rect(r.x - 3, r.y - 3, r.width + 6, t), c);
            Theme.Fill(new Rect(r.x - 3, r.yMax + 1, r.width + 6, t), c);
            Theme.Fill(new Rect(r.x - 3, r.y - 3, t, r.height + 6), c);
            Theme.Fill(new Rect(r.xMax + 1, r.y - 3, t, r.height + 6), c);
        }

        public static void Button(string text, GUIStyle style, Action onPress, params GUILayoutOption[] opts)
        {
            bool clicked = GUILayout.Button(text, style ?? Theme.Btn, opts);
            Register(out bool pad, out _);
            if (clicked) onPress?.Invoke();
            else if (pad) _deferred = onPress;
        }

        public static void Button(string text, Action onPress, params GUILayoutOption[] opts) => Button(text, null, onPress, opts);

        /// <summary>A control drawn by hand in <paramref name="r"/>: returns true when clicked (or pressed with A).</summary>
        public static bool Hit(Rect r, out bool hover)
        {
            var e = Event.current;
            hover = r.Contains(e.mousePosition);
            bool clicked = false;
            if (e.type == EventType.MouseDown && e.button == 0 && hover) e.Use();
            else if (e.type == EventType.MouseUp && e.button == 0 && hover) { clicked = true; e.Use(); }
            Register(r, out bool pad, out _, false);
            return clicked || pad;
        }

        /// <summary>The switch size (smaller than Speedrun Tools' 52×30, which looked oversized in the narrow panel).</summary>
        public const float SwitchW = 40f, SwitchH = 22f;

        /// <summary>The canvas switch: a pill, knob on the right when on.</summary>
        public static void Switch(bool on, Action<bool> set)
        {
            var rect = GUILayoutUtility.GetRect(SwitchW, SwitchH, GUILayout.Width(SwitchW), GUILayout.Height(SwitchH));
            bool clicked = false;
            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition)) e.Use();
            else if (e.type == EventType.MouseUp && e.button == 0 && rect.Contains(e.mousePosition)) { clicked = true; e.Use(); }
            DrawSwitch(rect, on);
            Register(rect, out bool pad, out int adj, false); // a toggle: only confirm flips it, left/right move on
            if (clicked) set(!on);
            else if (pad) _deferred = () => set(!on);
            else if (adj != 0) _deferred = () => set(adj > 0);
        }

        public static void DrawSwitch(Rect rect, bool on)
        {
            Theme.Box(rect, on ? Theme.Primary : Theme.Off, rect.height / 2f);
            float k = rect.height - 6f;
            var knob = new Rect(on ? rect.xMax - 3 - k : rect.x + 3, rect.y + 3, k, k);
            Theme.Tex(knob, Theme.Disc, Color.white);
        }

        private static readonly Dictionary<string, string> _edits = new Dictionary<string, string>();
        private static string _editing;

        /// <summary>
        /// A typed number (the FPS cap field): changes apply on Enter or when the field loses focus, never mid-typing,
        /// so typing 144 never caps the game at 1 on the way. Left/right on the pad step it, X/Y by ten.
        /// </summary>
        public static void IntField(string id, int value, Action<int> commit, int min, int max, GUIStyle style, params GUILayoutOption[] opts)
        {
            var e = Event.current;
            string focused = GUI.GetNameOfFocusedControl();
            bool hasEdit = _edits.TryGetValue(id, out var pending);
            if (hasEdit && focused != id && _editing == id) { Commit(); hasEdit = false; }
            if (hasEdit && focused == id && e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)) { Commit(); hasEdit = false; GUIUtility.keyboardControl = 0; e.Use(); }

            GUI.SetNextControlName(id);
            string shown = hasEdit ? pending : value.ToString();
            string typed = GUILayout.TextField(shown, 4, style, opts);
            if (typed != shown) { _edits[id] = new string(Array.FindAll(typed.ToCharArray(), char.IsDigit)); _editing = id; }
            Register(out _, out int adj, true, true);
            if (adj != 0) { int a = adj; _deferred = () => commit(Mathf.Clamp(value + a, min, max)); }

            void Commit()
            {
                if (int.TryParse(_edits[id], out int v)) commit(Mathf.Clamp(v, min, max));
                _edits.Remove(id);
                if (_editing == id) _editing = null;
            }
        }

        /// <summary>Cycles through options: click or A for the next (left/right on the pad move on, like a toggle).</summary>
        public static void Choice(string[] options, string[] labels, string current, Action<string> set, GUIStyle style, params GUILayoutOption[] opts)
        {
            int i = Math.Max(0, Array.IndexOf(options, current));
            bool clicked = GUILayout.Button(labels[i], style ?? Theme.Btn, opts);
            Register(out bool pad, out int adj);
            int Next(int d) => (i + d + options.Length) % options.Length;
            if (clicked || pad) { var v = options[Next(1)]; if (clicked) set(v); else _deferred = () => set(v); }
            else if (adj != 0) { var v = options[Next(Math.Sign(adj))]; _deferred = () => set(v); }
        }

        /// <summary>A 0–1 slider; left/right on the pad nudge it by <paramref name="step"/>.</summary>
        public static void Slider(float value, Action<float> set, float step, params GUILayoutOption[] opts)
        {
            float v = GUILayout.HorizontalSlider(value, 0f, 1f, opts);
            Register(out _, out int adj, true, true);
            if (Math.Abs(v - value) > 1e-5f) set(v);
            else if (adj != 0) { float a = adj; _deferred = () => set(Mathf.Clamp01(value + Math.Sign(a) * step * (Math.Abs(a) >= 10 ? 5 : 1))); }
        }

        /// <summary>A text field (rename, share codes). Takes a focus slot so the ring can sit on it.</summary>
        public static string Field(string value, params GUILayoutOption[] opts) => Field(value, GUI.skin.textField, opts);

        public static string Field(string value, GUIStyle style, params GUILayoutOption[] opts)
        {
            var v = GUILayout.TextField(value ?? "", 200, style, opts);
            Register(out _, out _);
            return v;
        }
    }
}
