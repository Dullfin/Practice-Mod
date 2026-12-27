using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using GTWPracticeMod.Checkpoints;
using GTWPracticeMod.UI;
using UnityEngine;
using Motion = GTWPracticeMod.Checkpoints.Motion;

namespace GTWPracticeMod
{
    /// <summary>
    /// The Practice Mod menu, styled like GTW Speedrun Tools. By default a full-height panel docked to the right of
    /// the screen (or the left), with the tabs across its top; or a movable, resizable window like Speedrun Tools'
    /// with the tabs down its side. While it's open the cursor is free and the player and camera get no input.
    /// </summary>
    internal static class Menu
    {
        public static bool Open;
        public static bool OnWatchTab => _tab == "watch";

        /// <summary>Where the menu was last drawn, in screen pixels.</summary>
        public static Rect ScreenRect;
        /// <summary>The frame Esc closed the menu: the game mustn't also see that Esc and open its pause menu.</summary>
        public static int EscClosedAt = -10;
        /// <summary>The frame the menu last closed (input from closing it isn't fresh input for a teleport hold).</summary>
        public static int ClosedFrame = -10;

        private static string _tab = "checkpoints";
        private static Vector2 _scroll;

        // the floating window, in board units (1280×800)
        private const float FloatW = 980f, DefaultH = 717f, MinH = 420f, FooterH = 46f, NavW = 200f;
        private const float MinZoom = 0.6f, Grip = 20f;
        /// <summary>The docked panel has its own size (never as small as the floating window can go, which is unreadable on a big screen).</summary>
        private const float DockMinZoom = 0.6f, DockDefaultZoom = 0.8f;
        private static float LowZoom => Docked ? DockMinZoom : MinZoom;
        private static float Zoom
        {
            get => Docked ? Store.Settings.MenuPanelZoom : Store.Settings.MenuZoom;
            set { if (Docked) Store.Settings.MenuPanelZoom = value; else Store.Settings.MenuZoom = value; }
        }
        // the docked panel
        private const float MinDockW = 400f, DefaultDockW = 460f;

        private const float TabH = 30f;

        /// <summary>The key hints along the bottom are off on every tab (more room for the content).</summary>
        private static float FootH => 0f;
        private static float _w = FloatW, H = DefaultH, _headerH = 70f, _bodyH, _cw = 715f;
        /// <summary>The content column's width.</summary>
        private static float CW => _cw;
        /// <summary>A narrow column (the docked panel): rows stack their label above their controls.</summary>
        private static bool Narrow => _cw < 600f;
        private static bool Docked => Store.Settings.MenuDock == "right" || Store.Settings.MenuDock == "left";

        private static readonly string[] Tabs = { "checkpoints", "movement", "physics", "watch", "binds", "settings" };
        private static readonly string[] TabNames = { "Checkpoints", "Movement", "Physics", "Watch", "Binds", "Settings" };

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static GUIStyle _rowLabel, _line, _nameBtn, _tabOn, _tabOff, _row, _rowOn, _mini, _miniOn, _miniOutline, _miniListen, _miniLeft, _crumb, _crumbHere, _crumbLink, _crumbSep, _rowLabelSmall, _fieldSmall;

        // changes that add or remove controls wait for the next layout pass (IMGUI needs the same controls in every event of a frame)
        private static readonly List<Action> _later = new List<Action>();
        private static void Later(Action a) { if (a != null) _later.Add(a); }

        // ---------- opening ----------

        public static void UpdateKeys()
        {
            var b = Store.Settings.Bind(Actions.Menu);
            bool typing = GUIUtility.keyboardControl != 0;
            if (Open && typing && Input.GetKeyDown(KeyCode.Escape)) { GUIUtility.keyboardControl = 0; EscClosedAt = Time.frameCount; return; }
            // while typing in a box, only a menu key that can't be typed (Tab, F1…) closes the menu
            bool keyOk = !typing || (!TypingKey(b.Key.Trigger) && !TypingKey(b.AltKey.Trigger));
            if (keyOk && (b.Key.Pressed() || b.AltKey.Pressed())) { Ui.PadMode = false; Toggle(); return; }
            if (b.Pad.Pressed()) { Ui.PadMode = true; Toggle(); return; }
            if (!Open) return;

            // Esc closes too; the game's own Esc (its pause menu) is held off for that frame, see EscClosedAt
            if (Input.GetKeyDown(KeyCode.Escape)) { Toggle(); EscClosedAt = Time.frameCount; return; }
            // Start (Options) is the pad's Esc, unless the menu's own pad bind uses it
            if (Pad.Down(Pad.Start) && !b.Pad.Keys.Contains(Pad.Key(Pad.Start))) { Toggle(); EscClosedAt = Time.frameCount; return; }
            // B steps back: out of a number being edited, the checkpoint editor, the tab, then closes
            if (Pad.Down(Pad.B) && !Capture.Active)
            {
                if (Ui.TryEndEdit()) { }
                else if (Ui.InContent && _tab == "checkpoints" && (_edit != null || _confirm != null)) Later(() => { _confirm = null; CloseEditor(); });
                else if (Ui.InContent) Ui.BackToNav();
                else Toggle();
            }
        }

        /// <summary>Keys that type something (or move the caret) in a text box.</summary>
        private static bool TypingKey(KeyCode k) =>
            (k >= KeyCode.A && k <= KeyCode.Z) || (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) || (k >= KeyCode.Keypad0 && k <= KeyCode.KeypadEquals) ||
            (k >= KeyCode.Space && k <= KeyCode.At) || (k >= KeyCode.LeftBracket && k <= KeyCode.BackQuote) ||
            k == KeyCode.Backspace || k == KeyCode.Delete || k == KeyCode.Return || (k >= KeyCode.UpArrow && k <= KeyCode.End);

        public static void Toggle()
        {
            Open = !Open;
            if (Open)
            {
                Ui.ResetFocus();
                GUIUtility.keyboardControl = 0;
                _tab = Store.Settings.MenuTab == "climb" ? "movement" : Array.IndexOf(Tabs, Store.Settings.MenuTab) >= 0 ? Store.Settings.MenuTab : "checkpoints";
                var sel = CheckpointStore.Selected;
                if (_folder == null || CheckpointStore.Library.Find(_folder.Id) != _folder)
                    _folder = sel != null ? CheckpointStore.Library.Parent(sel) : null;
            }
            else
            {
                Capture.Cancel();
                _capturing = null;
                _confirm = null;
                CancelDrag();
                _moving = _sizing = false;
                _edits.Clear();
                GUIUtility.keyboardControl = 0;
                ClosedFrame = Time.frameCount;
                Store.Flush();
                CheckpointStore.Flush();
            }
        }

        /// <summary>Mouse wheel over the menu (IMGUI doesn't receive wheel events in this game).</summary>
        public static void Wheel()
        {
            if (!Open) return;
            float w = Input.mouseScrollDelta.y;
            if (w != 0f) _scroll.y = Mathf.Max(0f, _scroll.y - w * 60f);
        }

        /// <summary>The board-to-screen scale every screen of the mod uses.</summary>
        public static float Scale => Mathf.Min(Screen.width / 1280f, Screen.height / 800f);

        // ---------- moving and resizing ----------

        private static bool _moving, _sizing;
        private static Vector2 _grab, _startPx;
        private static float _startZoom, _startH, _startW;
        private static float _lastHeaderClick = -1f;

        private static float MaxZoom => Mathf.Max(MinZoom, Mathf.Min(Screen.width / ((Docked ? MinDockW : FloatW) * Scale), Screen.height / (MinH * Scale)));

        /// <summary>Floating: drag the header to move the window, the corner grip to resize it; double-click the header to reset.</summary>
        private static void MoveAndResize(Rect win, float s)
        {
            var st = Store.Settings;
            var e = Event.current;
            var m = e.mousePosition;
            var grip = new Rect(win.xMax - Grip - 4, win.yMax - Grip - 4, Grip + 4, Grip + 4);
            var header = new Rect(win.x, win.y, win.width, _headerH);
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                if (grip.Contains(m)) { _sizing = true; _startPx = m * s; _startZoom = st.MenuZoom; _startH = H; e.Use(); }
                else if (header.Contains(m))
                {
                    if (Time.unscaledTime - _lastHeaderClick < 0.35f) { st.MenuX = st.MenuY = -1f; st.MenuZoom = 1f; st.MenuHeight = DefaultH; Store.Mark(); _lastHeaderClick = -1f; }
                    else { _moving = true; _grab = m - win.position; _lastHeaderClick = Time.unscaledTime; }
                    e.Use();
                }
            }
            else if (e.type == EventType.MouseDrag && (_moving || _sizing))
            {
                if (_moving)
                {
                    var p = (m - _grab) * s;
                    st.MenuX = Mathf.Clamp01(p.x / Screen.width);
                    st.MenuY = Mathf.Clamp01(p.y / Screen.height);
                }
                else
                {
                    var d = m * s - _startPx;
                    st.MenuZoom = Mathf.Clamp(_startZoom + d.x / (FloatW * Scale), MinZoom, MaxZoom);
                    st.MenuHeight = Mathf.Max(MinH, _startH + d.y / (Scale * st.MenuZoom));
                }
                e.Use();
            }
            else if (e.type == EventType.MouseUp && (_moving || _sizing)) { _moving = _sizing = false; Store.Mark(); e.Use(); }
        }

        /// <summary>Docked: drag the panel's inner edge to change its width.</summary>
        private static void DockResize(Rect win, float s, float maxW)
        {
            var st = Store.Settings;
            var e = Event.current;
            var m = e.mousePosition;
            bool right = st.MenuDock != "left";
            var edge = right ? new Rect(win.x - 5, win.y, 10, win.height) : new Rect(win.xMax - 5, win.y, 10, win.height);
            if (_sizing || edge.Contains(m)) Theme.Fill(new Rect(right ? win.x : win.xMax - 2, win.y, 2, win.height), new Color(1f, 1f, 1f, _sizing ? 0.5f : 0.25f));
            if (e.type == EventType.MouseDown && e.button == 0 && edge.Contains(m)) { _sizing = true; _startPx = m * s; _startW = _w; e.Use(); }
            else if (e.type == EventType.MouseDrag && _sizing)
            {
                float d = (m * s - _startPx).x / s;
                st.MenuDockWidth = Mathf.Clamp(_startW + (right ? -d : d), MinDockW, maxW);
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _sizing) { _sizing = false; Store.Mark(); e.Use(); }
        }

        private static void DrawGrip(Rect win)
        {
            var c = new Color(1f, 1f, 1f, _sizing ? 0.7f : 0.35f);
            for (int i = 1; i <= 3; i++)
            {
                float o = i * 5f;
                Theme.Line(new Vector2(win.xMax - 6 - o, win.yMax - 6), new Vector2(win.xMax - 6, win.yMax - 6 - o), c, 1.4f);
            }
        }

        // ---------- the window ----------

        public static void Draw()
        {
            if (!Open) return;
            var e = Event.current;
            // Tab is the usual menu key: IMGUI would otherwise use it to jump into the next text box
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Tab || e.character == '\t')) { e.Use(); return; }
            if (e.type == EventType.Layout && _later.Count > 0)
            {
                var run = _later.ToArray();
                _later.Clear();
                foreach (var a in run) a();
                if (!Open) return;
            }
            Styles();
            var st = Store.Settings;
            bool docked = Docked;
            Zoom = Mathf.Clamp(Zoom, LowZoom, Mathf.Max(LowZoom, MaxZoom));
            float s = Scale * Zoom;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            float sw = Screen.width / s, sh = Screen.height / s;
            if (e.type == EventType.ScrollWheel) e.Use(); // handled in Wheel()

            Rect win;
            float tabsH;
            if (docked)
            {
                float maxW = Mathf.Max(MinDockW, sw * 0.6f);
                _w = Mathf.Clamp(st.MenuDockWidth, MinDockW, maxW);
                H = sh;
                _headerH = 34f;
                tabsH = 6 + TabH * 2 + 4 + 6;
                win = new Rect(st.MenuDock == "left" ? 0f : Mathf.Round(sw - _w), 0f, _w, H);
                Theme.Fill(win, Theme.Panel);
                DockResize(win, s, maxW);
            }
            else
            {
                _w = FloatW;
                H = Mathf.Clamp(st.MenuHeight, MinH, Mathf.Max(MinH, sh));
                _headerH = 40f;
                tabsH = 0f;
                float x = st.MenuX < 0f ? sw / 2f - _w / 2f : st.MenuX * sw;
                float y = st.MenuY < 0f ? sh / 2f - H / 2f : st.MenuY * sh;
                win = new Rect(Mathf.Round(Mathf.Clamp(x, 0f, Mathf.Max(0f, sw - _w))), Mathf.Round(Mathf.Clamp(y, 0f, Mathf.Max(0f, sh - H))), _w, H);
                MoveAndResize(win, s);
                Theme.Box(win, Theme.Panel, 12);
            }
            _bodyH = H - _headerH - tabsH - FootH - 2f;

            ScreenRect = new Rect(win.x * s, win.y * s, win.width * s, win.height * s);
            Ui.BeginFrame();
            Header(win);
            Theme.Fill(new Rect(win.x, win.y + _headerH, _w, 1), Theme.Divider);

            // tabs: across the top when docked, down the side when floating
            Ui.Region(Ui.Nav);
            if (docked)
            {
                GUILayout.BeginArea(new Rect(win.x + 12, win.y + _headerH + 7, _w - 24, TabH * 2 + 4));
                for (int row = 0; row < 2; row++)
                {
                    // three tabs on the first row, the rest on the second
                    int first = row * 3, count = Mathf.Min(3, Tabs.Length - first);
                    float tw = (_w - 24 - 6 * (count - 1)) / count;
                    GUILayout.BeginHorizontal();
                    for (int col = 0; col < count; col++)
                    {
                        if (col > 0) GUILayout.Space(6);
                        TabButton(first + col, _tabOn, _tabOff, tw);
                    }
                    GUILayout.EndHorizontal();
                    if (row == 0) GUILayout.Space(4);
                }
                GUILayout.EndArea();
                Theme.Fill(new Rect(win.x, win.y + _headerH + tabsH, _w, 1), Theme.Divider);
            }
            else
            {
                GUILayout.BeginArea(new Rect(win.x, win.y + _headerH + 1, NavW, _bodyH));
                GUILayout.Space(14);
                for (int i = 0; i < Tabs.Length; i++)
                {
                    GUILayout.BeginHorizontal(); GUILayout.Space(14);
                    TabButton(i, Theme.TabOn, Theme.TabOff, NavW - 28);
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6);
                }
                GUILayout.EndArea();
                Theme.Fill(new Rect(win.x + NavW, win.y + _headerH + 1, 1, _bodyH), Theme.Divider);
            }

            // content
            Ui.Region(Ui.Content);
            var area = docked
                ? new Rect(win.x, win.y + _headerH + tabsH + 1, _w, _bodyH)
                : new Rect(win.x + NavW + 1, win.y + _headerH + 1, _w - NavW - 1, _bodyH);
            float pad = docked ? 18f : 26f;
            _cw = docked ? _w - pad - 28f : 715f;
            GUILayout.BeginArea(area);
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUILayout.Width(area.width), GUILayout.Height(_bodyH));
            GUILayout.Space(docked ? 14 : 20);
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(false)); GUILayout.Space(pad);
            GUILayout.BeginVertical(GUILayout.Width(CW), GUILayout.ExpandHeight(false));
            switch (_tab)
            {
                case "checkpoints": CheckpointsTab(); break;
                case "movement": MovementTab(); break;
                case "physics": PhysicsTab(); break;
                case "watch": WatchTab(); break;
                case "binds": BindsTab(); break;
                case "settings": SettingsTab(); break;
            }
            GUILayout.Space(20);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.FlexibleSpace();
            if (Ui.FocusMoved && e.type == EventType.Repaint)
            {
                Ui.FocusMoved = false;
                var fr = Ui.FocusRect;
                if (fr.yMax > _scroll.y + _bodyH - 20) _scroll.y = fr.yMax - _bodyH + 20;
                else if (fr.y < _scroll.y + 10) _scroll.y = Mathf.Max(0, fr.y - 20);
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            Ui.Region(Ui.Header);
            if (FootH > 0f) Footer(win, docked);
            if (!docked) DrawGrip(win);
            Ui.EndFrame();
            GUI.matrix = old;
        }

        private static void TabButton(int i, GUIStyle on, GUIStyle off, float width)
        {
            string id = Tabs[i];
            Ui.Button(TabNames[i], _tab == id ? on : off, () => Later(() =>
            {
                if (_tab != id) Ui.ForgetContent();
                _tab = id;
                _scroll = Vector2.zero;
                _confirm = null;
                Store.Settings.MenuTab = id;
                Store.Mark();
            }), GUILayout.Width(width));
            if (_tab == id) Ui.MarkActive();
        }

        private static void Styles()
        {
            if (_rowLabel != null && _rowLabel.font == Theme.Body.font && _tabOn.normal.background == Theme.TabOn.normal.background) return;
            _rowLabel = new GUIStyle(Theme.Body) { wordWrap = false, alignment = TextAnchor.MiddleLeft, fixedHeight = 40, clipping = TextClipping.Clip };
            _line = new GUIStyle(Theme.Body) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
            _nameBtn = new GUIStyle(Theme.Plain) { alignment = TextAnchor.MiddleLeft, wordWrap = true, fixedHeight = 0, fontSize = 14, padding = new RectOffset(6, 6, 5, 5) };
            // the checkpoint list: short rows and small buttons
            _row = new GUIStyle(Theme.RowTight) { padding = new RectOffset(6, 6, 3, 3) };
            _rowOn = new GUIStyle(Theme.RowTightOn) { padding = new RectOffset(6, 6, 3, 3) };
            _mini = new GUIStyle(Theme.BtnSmall) { fixedHeight = 30, fontSize = 13, padding = new RectOffset(6, 6, 0, 0), clipping = TextClipping.Clip };
            _miniOn = new GUIStyle(Theme.PrimarySmall) { fixedHeight = 30, fontSize = 13, padding = new RectOffset(6, 6, 0, 0), clipping = TextClipping.Clip };
            _miniOutline = new GUIStyle(Theme.Outline) { fixedHeight = 30, fontSize = 13, padding = new RectOffset(6, 6, 0, 0), clipping = TextClipping.Clip };
            _miniListen = new GUIStyle(Theme.Listening) { fixedHeight = 30, fontSize = 13, padding = new RectOffset(6, 6, 0, 0), clipping = TextClipping.Clip };
            _miniLeft = new GUIStyle(_mini) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(10, 6, 0, 0) };
            _crumb = new GUIStyle(Theme.FieldTitle) { wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            _crumbHere = new GUIStyle(Theme.Name) { fontSize = 14, wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft, fixedHeight = 28 };
            _crumbLink = new GUIStyle(_miniOutline) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
            _crumbSep = new GUIStyle(Theme.Hint) { wordWrap = false, alignment = TextAnchor.MiddleCenter, fixedHeight = 28, padding = new RectOffset(3, 3, 0, 0) };
            _fieldSmall = new GUIStyle(GUI.skin.textField) { fixedHeight = 30, fontSize = 13, padding = new RectOffset(8, 8, 5, 5) };
            _rowLabelSmall = new GUIStyle(Theme.Body) { fontSize = 14, wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft, fixedHeight = 30 };
            foreach (var x in new[] { _nameBtn.normal, _nameBtn.hover, _nameBtn.active, _nameBtn.focused }) x.textColor = Theme.Text;
            _tabOn = new GUIStyle(Theme.TabOn) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(4, 4, 0, 0), fixedHeight = TabH, fontSize = 13 };
            _tabOff = new GUIStyle(Theme.TabOff) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(4, 4, 0, 0), fixedHeight = TabH, fontSize = 13 };
        }

        private static void Header(Rect win)
        {
            float cy = win.y + _headerH / 2f;
            float size = 15;
            var t = Theme.Measure("Practice Mod", size, true);
            float left = win.x + 14;
            Theme.Write(new Rect(left, cy - 11, t.x + 4, 22), "Practice Mod", Theme.Text, size, TextAnchor.MiddleLeft, true);
            Theme.Write(new Rect(left + t.x + 8, cy - 10, 80, 22), "v" + Plugin.Version, Theme.Secondary, 11, TextAnchor.MiddleLeft);
            float titleEnd = left + t.x + 8 + Theme.Measure("v" + Plugin.Version, 11).x + 10;

            // what's on right now, as many as fit
            var on = new List<string>();
            if (Noclip.Active) on.Add("Noclip");
            if (SlowMotion.On) on.Add($"{Store.Settings.SlowMotionScale:0.##}x speed");
            if (Store.Settings.PhysicsOn) on.Add("Physics");
            if (Store.Settings.ClimbHelper) on.Add("Climb");
            float right = win.xMax - 14;
            for (int i = on.Count - 1; i >= 0; i--)
            {
                float w = Theme.Measure(on[i], 11, true).x + 14;
                if (right - w < titleEnd) break;
                var r = new Rect(right - w, cy - 10, w, 20);
                Theme.Box(r, Theme.Tint, 10);
                Theme.Write(r, on[i], Theme.Text, 11, TextAnchor.MiddleCenter, true);
                right -= w + 6;
            }
        }

        private static void Footer(Rect win, bool docked)
        {
            float y = win.yMax - FooterH;
            Theme.Fill(new Rect(win.x, y, _w, 1), Theme.Divider);
            var s = Store.Settings;
            string left = $"{s.Bind(Actions.Menu).Key} close · {s.Bind(Actions.SetCheckpoint).Key} Temp Checkpoint · {s.Bind(Actions.Teleport).Key} teleport";
            if (docked)
            {
                Theme.Write(new Rect(win.x + 18, y + 1, _w - 36, FooterH - 1), left, Theme.Dim, 13);
                return;
            }
            Theme.Write(new Rect(win.x + 22, y + 1, _w / 2f + 60, FooterH - 1), left, Theme.Dim, 13);
            Theme.Write(new Rect(win.x + _w / 2f + 60, y + 1, _w / 2f - 94, FooterH - 1), Pad.PlayStation ? "Pad: Cross select · Circle back" : "Pad: A select · B back", Theme.Dim, 13, TextAnchor.MiddleRight);
        }

        // ---------- layout helpers ----------

        private static void Intro(string text) { Theme.Para(text, Theme.Desc, CW); GUILayout.Space(8); }

        /// <summary>Puts a control in the vertical middle of a fixed-height strip (fixed, so a short tab's spare height can't stretch it).</summary>
        private static void Middle(Action draw, float height = 40f)
        {
            GUILayout.BeginVertical(GUILayout.Height(height)); GUILayout.FlexibleSpace();
            draw();
            GUILayout.FlexibleSpace(); GUILayout.EndVertical();
        }

        private static void Section(string caps)
        {
            GUILayout.Space(10);
            GUILayout.Label(caps, Theme.Caps);
            GUILayout.Space(4);
        }

        private static void Btn(string text, GUIStyle style, Action a, params GUILayoutOption[] opts) => Ui.Button(text, style, () => Later(a), opts);

        // ---------- collapsible groups ----------

        private static readonly HashSet<string> _openGroups = new HashSet<string>();
        private static bool _inGroup;

        /// <summary>
        /// A card with a name, a second line (a summary of its values or a description), an Options button that opens
        /// it, and an optional switch. Returns true when it's open: draw its contents, then call <see cref="EndGroup"/>.
        /// </summary>
        private static bool BeginGroup(string id, string name, string line = null, bool? on = null, Action<bool> set = null, string button = "Options", bool alignToSwitch = false)
        {
            bool open = _openGroups.Contains(id);
            const float BtnW = 86f;
            float textW = CW - 28 - 12 - BtnW - (on.HasValue || alignToSwitch ? 12 + Ui.SwitchW : 0);
            float h = Mathf.Max(40f, NameH(name, textW) + (line != null ? 2 + Theme.ParaHeight(line, Theme.Desc, textW) : 0));
            GUILayout.BeginVertical(Theme.Row);
            GUILayout.BeginHorizontal(GUILayout.Height(h));
            GUILayout.BeginVertical(GUILayout.Width(textW));
            GUILayout.FlexibleSpace();
            Theme.Para(name, Theme.Name, textW);
            if (line != null) { GUILayout.Space(2); Theme.Para(line, Theme.Desc, textW); }
            GUILayout.FlexibleSpace();
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            Middle(() => Btn(open ? "Close" : button, open ? Theme.BtnSmall : Theme.Outline, () => { if (!_openGroups.Remove(id)) _openGroups.Add(id); }, GUILayout.Width(BtnW)), h);
            if (on.HasValue) { GUILayout.Space(12); bool v = on.Value; Middle(() => Ui.Switch(v, x => Later(() => set(x))), h); }
            else if (alignToSwitch) GUILayout.Space(12 + Ui.SwitchW);
            GUILayout.EndHorizontal();
            if (open)
            {
                GUILayout.Space(10);
                Theme.Fill(GUILayoutUtility.GetRect(CW - 28, 1), Theme.Divider);
                GUILayout.Space(12);
                _inGroup = true;
                return true;
            }
            GUILayout.EndVertical();
            GUILayout.Space(8);
            return false;
        }

        private static void EndGroup()
        {
            _inGroup = false;
            GUILayout.EndVertical();
            GUILayout.Space(8);
        }

        /// <summary>A setting with a name, a line of description and a switch (plain inside an open group).</summary>
        private static void SwitchRow(string name, string desc, bool on, Action<bool> set)
        {
            GUILayout.BeginVertical(_inGroup ? GUIStyle.none : Theme.Row);
            float textW = CW - 28 - Ui.SwitchW - 20;
            float h = Mathf.Max(40f, NameH(name, textW) + (desc == null ? 0 : 3 + Theme.ParaHeight(desc, Theme.Desc, textW)));
            GUILayout.BeginHorizontal(GUILayout.Height(h));
            GUILayout.BeginVertical(GUILayout.Width(textW));
            GUILayout.FlexibleSpace();
            Theme.Para(name, Theme.Name, textW);
            if (desc != null) { GUILayout.Space(3); Theme.Para(desc, Theme.Desc, textW); }
            GUILayout.FlexibleSpace();
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            Middle(() => Ui.Switch(on, v => Later(() => set(v))), h);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Space(8);
        }

        private static float NameH(string name, float width) => Theme.ParaHeight(name, Theme.Name, width);

        /// <summary>
        /// A value between <paramref name="min"/> and <paramref name="max"/>: a slider and a typed number, with an
        /// optional switch in front and a reset button behind. In a narrow column the name sits above the controls.
        /// </summary>
        private static void RangeRow(string id, string name, float value, float min, float max, string format, Action<float> set,
            Action reset = null, float def = float.NaN, PhysicsValue toggle = null)
        {
            bool narrow = Narrow;
            float inner = CW - 28;
            GUILayout.BeginVertical(_inGroup ? GUIStyle.none : Theme.RowTight);
            void Toggle() => Middle(() => Ui.Switch(toggle.On, v => Later(() => { toggle.On = v; Store.Mark(); })), 34);
            if (narrow && name != null)
            {
                GUILayout.BeginHorizontal(GUILayout.Height(34));
                if (toggle != null) { Toggle(); GUILayout.Space(10); }
                float labelW = inner - (toggle != null ? Ui.SwitchW + 10 : 0);
                Middle(() => GUILayout.Label(name, _line, GUILayout.Width(labelW)), 34);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal(GUILayout.Height(40));
            float used = 0f;
            if (!narrow && name != null)
            {
                if (toggle != null) { Toggle(); GUILayout.Space(10); used += Ui.SwitchW + 10; }
                GUILayout.Label(name, _rowLabel, GUILayout.Width(190));
                GUILayout.Space(10);
                used += 200;
            }
            float tail = 14 + 90 + (reset != null ? 10 + 70 : 0);
            float sliderW = Mathf.Max(80f, inner - used - tail - 4);
            float span = max - min;
            Middle(() => Ui.Slider(Mathf.InverseLerp(min, max, value), v =>
            {
                float n = min + v * span;
                float step = span <= 0.2f ? 0.001f : span <= 3f ? 0.01f : span <= 30f ? 0.1f : 1f;
                set(Mathf.Clamp(Mathf.Round(n / step) * step, min, max));
            }, span <= 3f ? 0.02f : 0.01f, GUILayout.Width(sliderW)));
            GUILayout.Space(14);
            Middle(() => FloatField(id, value, v => set(Mathf.Max(min, v)), 90, format));
            if (reset != null)
            {
                GUILayout.Space(10);
                bool changed = !float.IsNaN(def) && Mathf.Abs(value - def) > 1e-4f;
                Middle(() => Ui.Button(changed ? "Reset" : "Default", changed ? Theme.Outline : Theme.Plain, () => { if (changed) reset(); }, GUILayout.Width(70)));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Space(6);
        }

        /// <summary>A row of buttons where the chosen one is filled; buttons that don't fit go onto the next line.</summary>
        private static void Segmented(string[] values, string[] labels, string current, Action<string> set, float width = -1f, bool small = false)
        {
            if (width < 0f) width = _inGroup ? CW - 28 : CW;
            float gap = small ? 6f : 8f;
            float x = 0f;
            GUILayout.BeginHorizontal();
            for (int i = 0; i < values.Length; i++)
            {
                string v = values[i];
                var style = v == current ? (small ? _miniOn : Theme.PrimarySmall) : (small ? _mini : Theme.BtnSmall);
                float w = Mathf.Min(width, style.CalcSize(new GUIContent(labels[i])).x);
                if (x > 0f && x + gap + w > width)
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6);
                    GUILayout.BeginHorizontal();
                    x = 0f;
                }
                else if (x > 0f) { GUILayout.Space(gap); x += gap; }
                Btn(labels[i], style, () => set(v), GUILayout.Width(w));
                x += w;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        // typed numbers apply on Enter or when the field loses focus, never mid-typing
        private static readonly Dictionary<string, string> _edits = new Dictionary<string, string>();

        private static void FloatField(string id, float value, Action<float> commit, float width, string format = "0.###")
        {
            var e = Event.current;
            string focused = GUI.GetNameOfFocusedControl();
            bool has = _edits.TryGetValue(id, out var pending);
            if (has && focused != id) { Commit(); has = false; }
            else if (has && e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)) { Commit(); has = false; GUIUtility.keyboardControl = 0; e.Use(); }
            GUI.SetNextControlName(id);
            string shown = has ? pending : value.ToString(format, Inv);
            string typed = Ui.Field(shown, _fieldSmall, GUILayout.Width(width));
            if (typed != shown) _edits[id] = typed;

            void Commit()
            {
                if (float.TryParse(_edits[id].Replace(',', '.'), NumberStyles.Float, Inv, out float v) && !float.IsNaN(v) && !float.IsInfinity(v)) commit(v);
                _edits.Remove(id);
            }
        }

        private static void Vec3Row(string id, string name, Vector3 v, Action<Vector3> set, float width)
        {
            bool narrow = Narrow;
            float labelW = narrow ? 0f : 150f;
            float fw = Mathf.Min(110f, (width - labelW - 3 * 26f) / 3f);
            if (narrow) GUILayout.Label(name, _rowLabelSmall);
            GUILayout.BeginHorizontal(GUILayout.Height(32));
            if (!narrow) Middle(() => GUILayout.Label(name, _rowLabelSmall, GUILayout.Width(labelW)), 32);
            foreach (int axis in new[] { 0, 1, 2 })
            {
                if (axis > 0 || !narrow) GUILayout.Space(8);
                Middle(() => GUILayout.Label("XYZ"[axis].ToString(), Theme.Caps, GUILayout.Width(14)), 32);
                GUILayout.Space(4);
                int a = axis;
                Middle(() => FloatField(id + a, v[a], n => { var c = v; c[a] = n; set(c); }, fw), 32);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
        }

        // ---------- Checkpoints ----------

        private static Node _folder;   // the folder being browsed (null: the root)
        private static Node _edit;     // the folder or checkpoint being edited
        private static string _confirm; // an action waiting for a second click ("delete:<id>", "startover")
        private static bool _picking;  // choosing the folder to move _edit into

        private static Library Lib => CheckpointStore.Library;

        private static void CloseEditor()
        {
            _edit = null;
            _picking = false;
            _edits.Clear();
            GUIUtility.keyboardControl = 0;
            CheckpointStore.Flush();
            Ui.ForgetContent();
        }

        private static void CheckpointsTab()
        {
            if (CheckpointStore.LoadError != null) Recovery();
            if (_folder != null && Lib.Find(_folder.Id) != _folder) _folder = null;
            if (_edit != null && Lib.Find(_edit.Id) != _edit) _edit = null;
            if (_edit != null) { Editor(_edit); return; }

            var folder = _folder ?? Lib.Root;
            bool narrow = Narrow;
            TeleportOptions();

            // where we are: ‹ to go up, then the path (each folder in it can be clicked, or dropped on)
            bool repaintNav = Event.current.type == EventType.Repaint;
            if (repaintNav) _crumbs.Clear();
            GUILayout.BeginHorizontal(GUILayout.Height(30));
            if (folder != Lib.Root)
            {
                var up = Lib.Parent(folder);
                Middle(() => Btn("‹", _miniOutline, () => _folder = up == Lib.Root ? null : up, GUILayout.Width(30)), 30);
                if (repaintNav) _crumbs.Add((GUILayoutUtility.GetLastRect(), up));
                GUILayout.Space(8);
            }
            var path = new List<Node>();
            for (var f = folder; f != null; f = f == Lib.Root ? null : Lib.Parent(f)) path.Insert(0, f);
            // long paths keep the first and last two
            float room = CW - (folder != Lib.Root ? 38 : 0);
            int skipFrom = path.Count > 3 ? 1 : -1, skipTo = path.Count > 3 ? path.Count - 2 : -1;
            for (int k = 0; k < path.Count; k++)
            {
                var f = path[k];
                if (k >= skipFrom && k < skipTo && skipFrom >= 0)
                {
                    if (k == skipFrom) Middle(() => GUILayout.Label("…  ›", _crumbSep), 30);
                    continue;
                }
                string name = f == Lib.Root ? "All" : f.Name;
                bool here = f == folder;
                float w = Mathf.Min(Theme.Measure(name, 13, here).x + 14, Mathf.Max(60f, room * (here ? 0.5f : 0.3f)));
                if (here) Middle(() => GUILayout.Label(name, _crumbHere, GUILayout.Width(w)), 30);
                else
                {
                    var target = f;
                    Middle(() => Btn(name, _crumbLink, () => _folder = target == Lib.Root ? null : target, GUILayout.Width(w)), 30);
                    if (repaintNav) _crumbs.Add((GUILayoutUtility.GetLastRect(), target));
                    Middle(() => GUILayout.Label("›", _crumbSep), 30);
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            Btn("Save here", _miniOn, () => NewCheckpoint(folder));
            GUILayout.Space(6);
            Btn("+ Folder", _mini, () =>
            {
                // new folders go after the folders at the top of the list
                var n = Node.Folder("New folder");
                Lib.Add(folder, n, folder.Children.TakeWhile(c => c.IsFolder).Count());
                CheckpointStore.Save();
                _edit = n;
                Ui.ForgetContent();
            });
            if (folder != Lib.Root) { GUILayout.Space(6); Btn("Rename / edit", _mini, () => { _edit = folder; Ui.ForgetContent(); }); }
            GUILayout.Space(6);
            Btn(_sharing ? "Close" : "Share", _sharing ? _miniOn : _miniOutline, () => { _sharing = !_sharing; _shareFiles = null; });
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (_sharing) SharePanel(folder);
            if (CheckpointStore.Unsaved) GUILayout.Label("Not saved to disk", Theme.Hint);
            GUILayout.Space(8);

            if (folder.Children.Count == 0) GUILayout.Label("Empty folder", Theme.Hint);
            var e = Event.current;
            DragInput(folder, e);
            var selected = CheckpointStore.Selected;
            const float GoW = 70f, EditW = 42f;
            float inner = CW - 12;
            bool repaint = e.type == EventType.Repaint;
            if (repaint) _rowsBuild.Clear();
            for (int i = 0; i < folder.Children.Count; i++)
            {
                var n = folder.Children[i];
                bool sel = n == selected;
                float nameW = inner - (n.IsFolder ? 0 : 6 + GoW) - 6 - EditW - 2;
                string label = n.IsFolder ? $"{n.Name}  ({Count(n)})  ›"
                    : n.Id == Lib.TempCheckpoint && !n.Name.Contains("Temp") ? n.Name + "  (Temp)" : n.Name;
                if (n.Segment != null) label += n.Segment.HasBest ? $"  ·  {Segments.Time2(n.Segment.Best)}" : "  ·  segment";
                float h = Mathf.Max(28f, _nameBtn.CalcHeight(new GUIContent(label), nameW));
                var oldColor = GUI.color;
                if (_dragging && n == _drag) GUI.color = new Color(1f, 1f, 1f, 0.35f);
                GUILayout.BeginHorizontal(sel ? _rowOn : _row);
                if (n.IsFolder) Middle(() => Btn(label, _nameBtn, () => _folder = n, GUILayout.Width(nameW)), h);
                else
                {
                    Middle(() => Btn(label, _nameBtn, () => CheckpointStore.Select(n), GUILayout.Width(nameW)), h);
                    GUILayout.Space(6);
                    Middle(() => Btn("Teleport", sel ? _miniOn : _mini, () => TeleportTo(n), GUILayout.Width(GoW)), h);
                }
                GUILayout.Space(6);
                Middle(() => Btn("Edit", _miniOutline, () => { _edit = n; Ui.ForgetContent(); }, GUILayout.Width(EditW)), h);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUI.color = oldColor;
                if (repaint) _rowsBuild.Add((n, GUILayoutUtility.GetLastRect(), nameW));
                GUILayout.Space(3);
            }
            if (repaint)
            {
                _rows.Clear();
                _rows.AddRange(_rowsBuild);
                DrawDrag(e);
            }
        }

        // ---------- dragging checkpoints and folders ----------

        private static readonly List<(Node node, Rect rect, float nameW)> _rows = new List<(Node, Rect, float)>(), _rowsBuild = new List<(Node, Rect, float)>();
        private static readonly List<(Rect rect, Node node)> _crumbs = new List<(Rect, Node)>(); // folders above, to drop into
        private static Node _drag;              // pressed on (a drag once it moves far enough)
        private static Vector2 _dragFrom;
        private static bool _dragging;
        private static Node _dropInto;          // a folder to drop into
        private static int _dropAt = -1;        // or the place in this folder to drop at

        private static void CancelDrag() { _drag = null; _dragging = false; _dropInto = null; _dropAt = -1; }

        /// <summary>
        /// Press on a name and drag: up and down to reorder, onto a folder to put it inside, onto Back to move it up a
        /// folder. Only the name starts a drag, so the buttons keep working; a short press is still a click.
        /// </summary>
        private static void DragInput(Node folder, Event e)
        {
            var m = e.mousePosition;
            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0:
                    CancelDrag();
                    foreach (var r in _rows)
                        if (new Rect(r.rect.x, r.rect.y, r.nameW + 6, r.rect.height).Contains(m)) { _drag = r.node; _dragFrom = m; }
                    break;
                case EventType.MouseDrag when _drag != null:
                    if (!_dragging && (m - _dragFrom).sqrMagnitude > 36f)
                    {
                        _dragging = true;
                        GUIUtility.hotControl = 0; // the press is a drag now, not a click on the name
                    }
                    if (_dragging) { FindDrop(m); e.Use(); }
                    break;
                case EventType.MouseUp when _drag != null:
                    if (_dragging)
                    {
                        FindDrop(m);
                        var n = _drag;
                        var into = _dropInto;
                        int at = _dropAt;
                        Later(() => Drop(n, folder, into, at));
                        e.Use();
                    }
                    CancelDrag();
                    break;
            }
        }

        private static void FindDrop(Vector2 m)
        {
            _dropInto = null;
            _dropAt = -1;
            foreach (var c in _crumbs) if (c.rect.Contains(m)) { _dropInto = c.node; return; }
            for (int i = 0; i < _rows.Count; i++)
            {
                var (node, r, _) = _rows[i];
                if (m.y > r.yMax + 3f && i < _rows.Count - 1) continue;
                // the middle of a folder row drops into it; its edges (and any checkpoint row) drop beside it
                if (node.IsFolder && node != _drag && m.y > r.y + r.height * 0.25f && m.y < r.yMax - r.height * 0.25f) { _dropInto = node; return; }
                _dropAt = m.y < r.center.y ? i : i + 1;
                return;
            }
        }

        private static void Drop(Node n, Node folder, Node into, int at)
        {
            if (Lib.Find(n.Id) != n) return;
            if (into != null)
            {
                if (Lib.Move(n, into, -1, out var err)) { CheckpointStore.Save(); Toast.Show($"Moved into {(into == Lib.Root ? "All checkpoints" : into.Name)}"); }
                else Toast.Error(err);
            }
            else if (at >= 0 && Lib.Parent(n) == folder)
            {
                int old = folder.Children.IndexOf(n);
                if (at == old || at == old + 1) return; // dropped where it was
                if (Lib.Move(n, folder, at, out var err)) CheckpointStore.Save();
                else Toast.Error(err);
            }
        }

        private static void DrawDrag(Event e)
        {
            if (!_dragging || _drag == null) return;
            var accent = Theme.Primary;
            if (_dropInto != null)
            {
                var row = _rows.FirstOrDefault(x => x.node == _dropInto);
                var r = row.node != null ? row.rect : _crumbs.FirstOrDefault(c => c.node == _dropInto).rect;
                Theme.Box(r, new Color(accent.r, accent.g, accent.b, 0.3f), 6);
            }
            else if (_dropAt >= 0 && _rows.Count > 0)
            {
                float y = _dropAt < _rows.Count ? _rows[_dropAt].rect.y - 2f : _rows[_rows.Count - 1].rect.yMax + 1f;
                var first = _rows[0].rect;
                Theme.Fill(new Rect(first.x, y - 1.5f, first.width, 3f), accent);
            }
            // the name follows the cursor
            string name = _drag.IsFolder ? _drag.Name + "  ›" : _drag.Name;
            var size = Theme.Measure(name, 13, true);
            var g = new Rect(e.mousePosition.x + 12, e.mousePosition.y - 14, size.x + 20, 28);
            Theme.Box(g, Theme.Panel, 6, accent);
            Theme.Write(g, name, Theme.Text, 13, TextAnchor.MiddleCenter, true);
        }

        // ---------- import / export ----------

        private static bool _sharing;
        private static List<System.IO.FileInfo> _shareFiles;
        private static float _shareFilesAt;

        private static void ExportNode(Node n)
        {
            var file = Sharing.Export(n, out var err);
            if (file == null) { Toast.Error(err); return; }
            _shareFiles = null;
            Toast.Show("Exported to exports/" + file);
        }

        private static void OpenExports()
        {
            try { System.IO.Directory.CreateDirectory(Sharing.Folder); Application.OpenURL("file:///" + Sharing.Folder.Replace('\\', '/')); }
            catch (Exception e) { Toast.Error("Couldn't open the folder: " + e.Message); }
        }

        /// <summary>Export this folder, and the files in exports/ to import into it.</summary>
        private static void SharePanel(Node folder)
        {
            if (Event.current.type == EventType.Layout && (_shareFiles == null || Time.unscaledTime > _shareFilesAt))
            {
                _shareFiles = Sharing.Files();
                _shareFilesAt = Time.unscaledTime + 2f; // picks up files dropped into the folder
            }
            GUILayout.Space(6);
            GUILayout.BeginVertical(Theme.RowTight, GUILayout.Width(CW));
            GUILayout.BeginHorizontal();
            Btn(folder == Lib.Root ? "Export everything" : "Export this folder", _mini, () => ExportNode(folder));
            GUILayout.Space(6);
            Btn("Open exports folder", _miniOutline, OpenExports);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            var selected = CheckpointStore.Selected;
            if (selected != null && !selected.IsFolder)
            {
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                Btn("Export checkpoint", _mini, () => ExportNode(selected));
                GUILayout.Space(8);
                Middle(() => GUILayout.Label(selected.Name, _rowLabelSmall, GUILayout.Width(Mathf.Max(40f, CW - 28 - 140 - 8))), 30);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(8);
            // wrapped to the panel: one long line here widened the whole tab and pushed buttons off the edge
            Theme.Para(_shareFiles.Count == 0 ? "Nothing to import yet: put .practice files in the exports folder." : "Import into " + (folder == Lib.Root ? "All" : folder.Name) + ":", _line, CW - 28);
            const float ImportW = 64f;
            float nameW = CW - 28 - ImportW - 6;
            foreach (var f in _shareFiles)
            {
                var path = f.FullName;
                GUILayout.BeginHorizontal(GUILayout.Height(32));
                Middle(() => GUILayout.Label(System.IO.Path.GetFileNameWithoutExtension(f.Name), _rowLabelSmall, GUILayout.Width(nameW)), 32);
                GUILayout.FlexibleSpace();
                Middle(() => Btn("Import", _miniOn, () =>
                {
                    var done = Sharing.Import(path, folder, out var err);
                    if (done == null) Toast.Error(err);
                    else Toast.Show("Imported " + done);
                }, GUILayout.Width(ImportW)), 32);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

        /// <summary>The global teleport settings: freeze on the card, the rest under Options.</summary>
        private static void TeleportOptions()
        {
            var s = Store.Settings;
            var act = Segments.Active;
            if (act?.Segment != null)
            {
                var seg = act.Segment;
                const float StopW = 70f;
                float textW = CW - 28 - 12 - StopW;
                string name = "Practicing " + act.Name;
                string line = $"Best {Segments.Time2(seg.Best)} · avg {Segments.Time2(seg.Average())} · {seg.Finishes}/{seg.Attempts} finished";
                float h = Mathf.Max(40f, NameH(name, textW) + 2 + Theme.ParaHeight(line, Theme.Desc, textW));
                GUILayout.BeginHorizontal(Theme.RowOn, GUILayout.Height(h));
                GUILayout.BeginVertical(GUILayout.Width(textW));
                GUILayout.FlexibleSpace();
                Theme.Para(name, Theme.Name, textW);
                GUILayout.Space(2);
                Theme.Para(line, Theme.Desc, textW);
                GUILayout.FlexibleSpace();
                GUILayout.EndVertical();
                GUILayout.FlexibleSpace();
                Middle(() => Btn("Stop", Theme.Outline, Segments.Stop, GUILayout.Width(StopW)), h);
                GUILayout.EndHorizontal();
                GUILayout.Space(8);
            }
            // a slim line: freeze switch, and the other teleport settings behind "More"
            bool more = _openGroups.Contains("teleport");
            GUILayout.BeginHorizontal(Theme.RowTight, GUILayout.Height(34));
            Middle(() => GUILayout.Label("Freeze after teleport", _rowLabelSmall, GUILayout.Width(CW - 28 - 60 - 10 - Ui.SwitchW - 8)), 30);
            GUILayout.FlexibleSpace();
            Middle(() => Btn(more ? "Less" : "More", _miniOutline, () => { if (!_openGroups.Remove("teleport")) _openGroups.Add("teleport"); }, GUILayout.Width(60)), 30);
            GUILayout.Space(10);
            bool fz = s.FreezeAfterTeleport;
            Middle(() => Ui.Switch(fz, x => Later(() => { s.FreezeAfterTeleport = x; Store.Mark(); })), 30);
            GUILayout.EndHorizontal();
            if (more)
            {
                GUILayout.Space(4);
                SwitchRow("Restore camera view", null, s.SnapCameraAfterTeleport, v => { s.SnapCameraAfterTeleport = v; Store.Mark(); });
                SwitchRow("Restore pendulum swings", null, s.RestorePendulumsAfterTeleport, v => { s.RestorePendulumsAfterTeleport = v; Store.Mark(); });
                SwitchRow("Close the menu after teleporting", null, s.CloseMenuAfterTeleport, v => { s.CloseMenuAfterTeleport = v; Store.Mark(); });
            }
            GUILayout.Space(8);
        }

        private static int Count(Node folder) => folder.Children.Sum(c => c.IsFolder ? Count(c) : 1);

        private static void TeleportTo(Node n)
        {
            if (CheckpointStore.Teleport(n) && Store.Settings.CloseMenuAfterTeleport && Open) Toggle();
        }

        private static void NewCheckpoint(Node folder)
        {
            if (!CheckpointStore.Capture(out var s, out var error)) { Toast.Error(error); return; }
            int k = 1;
            while (folder.Children.Any(c => c.Name == $"Checkpoint {k}")) k++;
            var n = Node.Checkpoint($"Checkpoint {k}", s);
            Lib.Add(folder, n);
            CheckpointStore.Select(n);
            CheckpointStore.Save();
            Toast.Show("Saved " + n.Name);
        }

        private static void Recovery()
        {
            GUILayout.BeginVertical(Theme.Alert);
            var title = new GUIStyle(Theme.Name) { fontSize = 15, wordWrap = true };
            title.normal.textColor = Theme.Warn;
            Theme.Para("Your checkpoints file couldn't be read", title, CW - 28);
            GUILayout.Space(4);
            Theme.Para(CheckpointStore.LoadError, Theme.Small, CW - 28);
            GUILayout.Space(4);
            Theme.Para("Nothing has been overwritten. Until this is sorted out, checkpoints you make are kept only until the game closes.", Theme.Small, CW - 28);
            GUILayout.Space(10);
            GUILayout.BeginHorizontal();
            if (CheckpointStore.BackupExists)
            {
                Btn("Use the backup", Theme.PrimarySmall, () =>
                {
                    if (CheckpointStore.UseBackup(out var err)) { _folder = null; Toast.Show("Backup loaded"); }
                    else Toast.Error(err);
                });
                GUILayout.Space(8);
            }
            Btn("Try again", Theme.BtnSmall, () => { CheckpointStore.Load(); _folder = null; });
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            Btn("Copy file location", Theme.BtnSmall, () => { GUIUtility.systemCopyBuffer = CheckpointStore.FilePath; Toast.Show("Copied the file location"); });
            GUILayout.Space(8);
            bool sure = _confirm == "startover";
            Btn(sure ? "Really start over?" : "Start over (empty)", sure ? Theme.Clashing : Theme.Outline, () =>
            {
                if (!sure) { _confirm = "startover"; return; }
                _confirm = null;
                CheckpointStore.StartOver();
                _folder = null;
            });
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.Space(14);
        }

        private static void Editor(Node n)
        {
            bool narrow = Narrow;
            GUILayout.BeginHorizontal(GUILayout.Height(32));
            Middle(() => Btn("← Back", _miniOutline, CloseEditor), 30);
            GUILayout.Space(10);
            Middle(() => GUILayout.Label(n.IsFolder ? "Edit folder" : "Edit checkpoint", _rowLabelSmall), 30);
            GUILayout.FlexibleSpace();
            if (!n.IsFolder) Middle(() => Btn("Teleport", _miniOn, () => TeleportTo(n), GUILayout.Width(80)), 30);
            GUILayout.EndHorizontal();
            GUILayout.Space(8);

            // name
            float labelW = narrow ? 60f : 150f;
            GUILayout.BeginHorizontal(GUILayout.Height(32));
            Middle(() => GUILayout.Label("Name", _rowLabelSmall, GUILayout.Width(labelW)), 32);
            if (n == Lib.Root) Middle(() => GUILayout.Label(n.Name, _rowLabelSmall), 32);
            else Middle(() =>
            {
                string name = Ui.Field(n.Name, _fieldSmall, GUILayout.Width(CW - labelW - 10));
                if (name != n.Name) { n.Name = name; CheckpointStore.Mark(); }
            }, 32);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (n.Id == Lib.TempCheckpoint) GUILayout.Label("The Temp Checkpoint key overwrites this one", Theme.Hint);
            GUILayout.Space(6);

            if (!n.IsFolder)
            {
                Section("WHERE");
                GUILayout.BeginHorizontal();
                Btn(narrow ? "Update to here" : "Update to where I am now", _mini, () =>
                {
                    if (!CheckpointStore.Capture(out var s, out var err)) { Toast.Error(err); return; }
                    n.SetState(s); _edits.Clear(); CheckpointStore.Save(); Toast.Show("Updated " + n.Name);
                });
                GUILayout.Space(8);
                Btn("Update position only", _mini, () =>
                {
                    if (!CheckpointStore.Capture(out var s, out var err)) { Toast.Error(err); return; }
                    n.Position = s.Position; n.Pendulums = s.Pendulums; _edits.Clear(); CheckpointStore.Save(); Toast.Show("Moved " + n.Name);
                });
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(10);
                Vec3Row("pos", "Position", n.Position.Unity, v => { n.Position = new V3(v); CheckpointStore.Mark(); }, CW);
                Vec3Row("rot", "Player rotation", Euler(n.PlayerRotation), v => { n.PlayerRotation = new Q4(Quaternion.Euler(v)); CheckpointStore.Mark(); }, CW);
                var cam = Euler(n.CameraRotation);
                if (narrow) GUILayout.Label("Camera view", _rowLabelSmall);
                GUILayout.BeginHorizontal(GUILayout.Height(32));
                if (!narrow) { Middle(() => GUILayout.Label("Camera view", _rowLabelSmall, GUILayout.Width(150)), 32); GUILayout.Space(8); }
                Middle(() => GUILayout.Label("UP/DOWN", Theme.Caps), 32);
                GUILayout.Space(4);
                Middle(() => FloatField("camx", Mathf.DeltaAngle(0f, cam.x), v => { n.CameraRotation = new Q4(Quaternion.Euler(Mathf.Clamp(v, -89f, 89f), cam.y, 0f)); CheckpointStore.Mark(); }, 90), 32);
                GUILayout.Space(12);
                Middle(() => GUILayout.Label("TURN", Theme.Caps), 32);
                GUILayout.Space(4);
                Middle(() => FloatField("camy", cam.y, v => { n.CameraRotation = new Q4(Quaternion.Euler(cam.x, v, 0f)); CheckpointStore.Mark(); }, 90), 32);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                Section("AFTER TELEPORTING");
                MotionRow("Speed", n.VelocityMode, n.Velocity, n.CustomVelocity, "m/s",
                    m => { n.VelocityMode = m; CheckpointStore.Save(); }, v => { n.CustomVelocity = new V3(v); CheckpointStore.Mark(); }, "vel");
                MotionRow("Spin", n.SpinMode, n.Spin, n.CustomSpin, "rad/s",
                    m => { n.SpinMode = m; CheckpointStore.Save(); }, v => { n.CustomSpin = new V3(v); CheckpointStore.Mark(); }, "spin");
            }
            else Section(n == Lib.Root ? "EVERY CHECKPOINT" : "CHECKPOINTS IN THIS FOLDER");

            CheckpointStore.Inherited(n, out bool freeze, out bool snap, out bool pendulums);
            ToggleRow("Freeze after teleport", "Hold still where you land until you move or grab", n.Freeze, freeze, t => { n.Freeze = t; CheckpointStore.Save(); });
            ToggleRow("Restore camera view", "Turn the camera to the saved view", n.SnapCamera, snap, t => { n.SnapCamera = t; CheckpointStore.Save(); });
            ToggleRow("Restore pendulum swings", "Put pendulums back where they were in their swing", n.RestorePendulums, pendulums, t => { n.RestorePendulums = t; CheckpointStore.Save(); });
            if (!n.IsFolder && n.Pendulums == null) GUILayout.Label("Saved without pendulums: update it to add them", Theme.Hint);
            if (!n.IsFolder) { SegmentEditor(n); GUILayout.Space(8); }

            if (n == Lib.Root) return;
            Section("ORGANISE");
            GUILayout.BeginHorizontal();
            Btn(_picking ? "Cancel move" : "Move to folder…", _mini, () => _picking = !_picking);
            GUILayout.Space(8);
            Btn("↑ Up", _mini, () => { if (Lib.Shift(n, -1)) CheckpointStore.Save(); });
            GUILayout.Space(8);
            Btn("↓ Down", _mini, () => { if (Lib.Shift(n, 1)) CheckpointStore.Save(); });
            GUILayout.Space(8);
            Btn("Export", _mini, () => ExportNode(n));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            string key = "delete:" + n.Id;
            bool sure = _confirm == key;
            int inside = n.IsFolder ? Count(n) : 0;
            string ask = n.IsFolder && inside > 0 ? $"Delete it and {inside} checkpoint{(inside == 1 ? "" : "s")}?" : "Really delete?";
            Btn(sure ? ask : "Delete", sure ? Theme.Clashing : _miniOutline, () =>
            {
                if (!sure) { _confirm = key; return; }
                _confirm = null;
                var parent = Lib.Parent(n);
                if (Lib.Delete(n)) { CheckpointStore.Save(); Toast.Show("Deleted " + n.Name); }
                if (_folder != null && Lib.Find(_folder.Id) != _folder) _folder = parent == Lib.Root ? null : parent;
                CloseEditor();
            });
            if (sure) { GUILayout.Space(8); Btn("Keep it", _mini, () => _confirm = null); }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (_picking)
            {
                GUILayout.Space(10);
                foreach (var (f, depth) in Folders(Lib.Root, 0))
                {
                    if (n.IsFolder && Lib.Contains(n, f)) continue; // not into itself
                    bool here = Lib.Parent(n) == f;
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(depth * 18);
                    Btn((f == Lib.Root ? "All checkpoints" : f.Name) + (here ? "  (here now)" : ""), here ? _miniOutline : _miniLeft, () =>
                    {
                        if (here) return;
                        if (Lib.Move(n, f, -1, out var err)) { CheckpointStore.Save(); _picking = false; Toast.Show($"Moved to {(f == Lib.Root ? "All checkpoints" : f.Name)}"); }
                        else Toast.Error(err);
                    }, GUILayout.Width(Mathf.Max(120f, CW - depth * 18f)));
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(4);
                }
            }
        }

        private static IEnumerable<(Node, int)> Folders(Node f, int depth)
        {
            yield return (f, depth);
            foreach (var c in f.Children.Where(c => c.IsFolder))
                foreach (var x in Folders(c, depth + 1)) yield return x;
        }

        private static Vector3 Euler(Q4 q)
        {
            var e = q.Unity.eulerAngles;
            return new Vector3(Round(Mathf.DeltaAngle(0f, e.x)), Round(Mathf.DeltaAngle(0f, e.y)), Round(Mathf.DeltaAngle(0f, e.z)));
            float Round(float f) => Mathf.Round(f * 1000f) / 1000f;
        }

        private static readonly string[] MotionIds = { "Saved", "Stop", "Keep", "Custom" };
        private static readonly string[] MotionLabels = { "As saved", "Stopped", "Keep", "Custom" };

        /// <summary>The checkpoint's segment: where it ends, how big the end zone is, and the times so far.</summary>
        private static void SegmentEditor(Node n)
        {
            Section("SEGMENT PRACTICE");
            var seg = n.Segment;
            if (seg == null)
            {
                GUILayout.BeginHorizontal();
                Btn("Set end to where I am", _mini, () => Segments.SetEndHere(n));
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                return;
            }
            GUILayout.BeginHorizontal();
            Btn("Move end to here", _mini, () => Segments.SetEndHere(n));
            GUILayout.Space(8);
            Btn("Practice", _miniOn, () => TeleportTo(n));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            RangeRow("segr", "End zone size", seg.Radius, 0.5f, 15f, "0.0", v => { seg.Radius = v; CheckpointStore.Mark(); }, () => { seg.Radius = 3f; CheckpointStore.Mark(); _edits.Remove("segr"); }, 3f);
            Vec3Row("segend", "End point", seg.End.Unity, v => { seg.End = new V3(v); CheckpointStore.Mark(); }, CW);

            GUILayout.Space(6);
            float avg = seg.Average();
            Theme.Para($"Best {Segments.Time2(seg.Best)}   ·   Last {Segments.Time2(seg.Last)}   ·   Average of last 10 {Segments.Time2(avg)}", Theme.Body, CW);
            int pct = seg.Attempts > 0 ? Mathf.RoundToInt(100f * seg.Finishes / seg.Attempts) : 0;
            Theme.Para($"Finished {seg.Finishes} of {seg.Attempts} attempts ({pct}%)", Theme.Desc, CW);
            Theme.Para(Ghost.Has(n) ? "Ghost of your best saved" : "No ghost yet: finish an attempt to record one", Theme.Desc, CW);
            if (seg.Recent != null && seg.Recent.Count > 0)
            {
                var recent = seg.Recent.Skip(Math.Max(0, seg.Recent.Count - 10)).Reverse().Select(t => Segments.Time2(t));
                Theme.Para("Latest: " + string.Join("  ", recent), Theme.MonoSmall, CW);
            }
            GUILayout.Space(8);
            string key = "segclear:" + n.Id, key2 = "segremove:" + n.Id;
            bool sure = _confirm == key, sure2 = _confirm == key2;
            GUILayout.BeginHorizontal();
            Btn(sure ? "Really clear times and ghost?" : "Clear times", sure ? Theme.Clashing : _miniOutline, () =>
            {
                if (!sure) { _confirm = key; return; }
                _confirm = null;
                seg.ClearStats();
                Ghost.Delete(n);
                CheckpointStore.Save();
            });
            GUILayout.Space(8);
            Btn(sure2 ? "Really remove?" : "Remove segment", sure2 ? Theme.Clashing : _miniOutline, () =>
            {
                if (!sure2) { _confirm = key2; return; }
                _confirm = null;
                n.Segment = null;
                Ghost.Delete(n);
                if (Segments.Active == n) Segments.Stop();
                CheckpointStore.Save();
            });
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private static void MotionRow(string name, Motion mode, V3 saved, V3 custom, string unit, Action<Motion> setMode, Action<Vector3> setCustom, string id)
        {
            GUILayout.BeginVertical(Theme.RowTight);
            GUILayout.BeginHorizontal(GUILayout.Height(24));
            GUILayout.Label(name, _rowLabelSmall, GUILayout.Height(24));
            GUILayout.FlexibleSpace();
            GUILayout.Label($"saved {saved.Unity.magnitude:0.##} {unit}", Theme.Hint, GUILayout.Height(24));
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            Segmented(MotionIds, MotionLabels, mode.ToString(), v => setMode((Motion)Enum.Parse(typeof(Motion), v)), CW - 28, true);
            if (mode == Motion.Custom)
            {
                GUILayout.Space(6);
                Vec3Row(id, "Custom " + name.ToLowerInvariant() + $" ({unit})", custom.Unity, setCustom, CW - 28);
            }
            GUILayout.EndVertical();
            GUILayout.Space(6);
        }

        private static void ToggleRow(string name, string desc, Checkpoints.Toggle value, bool inherited, Action<Checkpoints.Toggle> set)
        {
            GUILayout.BeginVertical(Theme.RowTight);
            GUILayout.Label(name, _rowLabelSmall, GUILayout.Height(24));
            GUILayout.Space(4);
            Segmented(new[] { "Inherit", "On", "Off" }, new[] { $"Default ({(inherited ? "on" : "off")})", "On", "Off" }, value.ToString(),
                v => set((Checkpoints.Toggle)Enum.Parse(typeof(Checkpoints.Toggle), v)), CW - 28, true);
            GUILayout.EndVertical();
            GUILayout.Space(6);
        }

        // ---------- Movement ----------

        private static void MovementTab()
        {
            var s = Store.Settings;
            if (BeginGroup("noclip", "Noclip", $"Speed {s.NoclipSpeed:0.#} · fast ×{s.NoclipFastMultiplier:0.#}", Noclip.Active, v => { if (v != Noclip.Active) Noclip.Toggle(); }))
            {
                RangeRow("nspeed", "Speed", s.NoclipSpeed, 1f, 60f, "0.#", v => { s.NoclipSpeed = v; Store.Mark(); }, () => { s.NoclipSpeed = 10f; Store.Mark(); _edits.Remove("nspeed"); }, 10f);
                RangeRow("nfast", "Fast key ×", s.NoclipFastMultiplier, 1f, 10f, "0.#", v => { s.NoclipFastMultiplier = v; Store.Mark(); }, () => { s.NoclipFastMultiplier = 3f; Store.Mark(); _edits.Remove("nfast"); }, 3f);
                EndGroup();
            }
            if (BeginGroup("slow", "Slow motion", $"{s.SlowMotionScale:0.##}x", SlowMotion.On, v => { if (v != SlowMotion.On) SlowMotion.Toggle(); }))
            {
                RangeRow("slow", "Game speed", s.SlowMotionScale, 0.05f, 1f, "0.00", v => { s.SlowMotionScale = v; Store.Mark(); }, () => { s.SlowMotionScale = 0.5f; Store.Mark(); _edits.Remove("slow"); }, 0.5f);
                EndGroup();
            }
            if (BeginGroup("climb", "Climb helper", null, s.ClimbHelper, v => { s.ClimbHelper = v; Store.Mark(); }))
            {
                Theme.Para("Let go of grab and a ring closes in: press grab as it meets the circle, then let go.", Theme.Desc, CW - 28);
                GUILayout.Space(8);
                SwitchRow("Only while climbing", null, s.ClimbOnlyWhenClimbing, v => { s.ClimbOnlyWhenClimbing = v; Store.Mark(); });
                RangeRow("cx", "Across", s.ClimbX, 0f, 1f, "0.00", v => { s.ClimbX = v; Store.Mark(); }, () => { s.ClimbX = 0.5f; Store.Mark(); _edits.Remove("cx"); }, 0.5f);
                RangeRow("cy", "Down", s.ClimbY, 0f, 1f, "0.00", v => { s.ClimbY = v; Store.Mark(); }, () => { s.ClimbY = 0.72f; Store.Mark(); _edits.Remove("cy"); }, 0.72f);
                RangeRow("cs", "Size", s.ClimbScale, 0.25f, 3f, "0.00", v => { s.ClimbScale = v; Store.Mark(); }, () => { s.ClimbScale = 1f; Store.Mark(); _edits.Remove("cs"); }, 1f);
                EndGroup();
            }
            if (BeginGroup("rewind", "Rewind", null, s.RewindOn, v => { s.RewindOn = v; if (!v) Rewind.Clear(); Store.Mark(); }))
            {
                RangeRow("rwlen", "Seconds kept", s.RewindSeconds, 2f, 60f, "0", v => { s.RewindSeconds = v; Store.Mark(); }, () => { s.RewindSeconds = 10f; Store.Mark(); _edits.Remove("rwlen"); }, 10f);
                RangeRow("rwtap", "Tap goes back", s.RewindTap, 0.25f, 10f, "0.0", v => { s.RewindTap = v; Store.Mark(); }, () => { s.RewindTap = 2f; Store.Mark(); _edits.Remove("rwtap"); }, 2f);
                SwitchRow("Freeze after rewinding", null, s.RewindFreeze, v => { s.RewindFreeze = v; Store.Mark(); });
                EndGroup();
            }
            if (BeginGroup("trail", "Trail", s.TrailOn ? $"Last {s.TrailSeconds:0.#}s{(s.TrailSpeedColours ? ", coloured by speed" : "")}" : null, s.TrailOn, v => { s.TrailOn = v; if (!v) Trail.Clear(); Store.Mark(); }))
            {
                RangeRow("trlen", "Seconds", s.TrailSeconds, 1f, 60f, "0.#", v => { s.TrailSeconds = v; Store.Mark(); }, () => { s.TrailSeconds = 5f; Store.Mark(); _edits.Remove("trlen"); }, 5f);
                SwitchRow("Colour by speed", "Blue is slow, red is at the top speed or faster", s.TrailSpeedColours, v => { s.TrailSpeedColours = v; Store.Mark(); });
                if (s.TrailSpeedColours)
                    RangeRow("trtop", "Top speed (m/s)", s.TrailTopSpeed, 5f, 100f, "0", v => { s.TrailTopSpeed = v; Store.Mark(); }, () => { s.TrailTopSpeed = 30f; Store.Mark(); _edits.Remove("trtop"); }, 30f);
                SwitchRow("Keep the last attempt", "After a teleport or rewind, the old trail stays faded to compare routes", s.TrailKeepPrevious, v => { s.TrailKeepPrevious = v; Store.Mark(); });
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                Btn("Clear trail", _miniOutline, Trail.Clear);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                EndGroup();
            }
            SwitchRow("Line prediction", null, s.LinePrediction, v => { s.LinePrediction = v; Store.Mark(); });
            SwitchRow("No ragdoll", null, s.RagdollDisabled, v => { s.RagdollDisabled = v; Store.Mark(); });
            string shown = s.Models == Models.Ball ? "Ball only" : s.Models == Models.Both ? "Player and ball" : "Player";
            if (BeginGroup("models", "Show model", shown, alignToSwitch: true))
            {
                Segmented(new[] { Models.Player, Models.Both, Models.Ball }, new[] { "Player", "Player and ball", "Ball only" }, s.Models, v => { s.Models = v; Store.Mark(); });
                EndGroup();
            }
        }

        // ---------- Watch ----------

        private static string _watchAdd = "Player";
        private static string _browseFilter = "";
        private static bool _browseOpen;
        private static GUIStyle _wPath, _wValue, _wBad, _wDelta, _wName, _wSmall, _wSmallDim;

        private static void WatchStyles()
        {
            if (_wPath != null) return;
            _wPath = new GUIStyle(Theme.Desc) { wordWrap = true };
            _wValue = new GUIStyle(Theme.MonoBold) { wordWrap = true };
            _wBad = new GUIStyle(Theme.MonoBold) { wordWrap = true, normal = { textColor = Theme.Bad } };
            _wDelta = new GUIStyle(Theme.MonoSmall) { alignment = TextAnchor.UpperRight };
            _wName = new GUIStyle(Theme.Name) { wordWrap = false, clipping = TextClipping.Clip, fixedHeight = 20 };
            _wSmall = new GUIStyle(Theme.MonoSmall) { wordWrap = false, clipping = TextClipping.Clip, fixedHeight = 18 };
            _wSmallDim = new GUIStyle(Theme.Desc) { wordWrap = false, clipping = TextClipping.Clip, fixedHeight = 18 };
        }

        private static void WatchTab()
        {
            Watch.Load();
            WatchStyles();
            var s = Store.Settings;
            if (BeginGroup("watchhud", "Show on screen", null, s.WatchHud, v => { s.WatchHud = v; Store.Mark(); }))
            {
                SwitchRow("Show the graph too", null, s.WatchHudGraph, v => { s.WatchHudGraph = v; Store.Mark(); });
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                Btn("Reset position", _miniOutline, () => { s.WatchX = s.WatchY = -1f; Store.Mark(); });
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                EndGroup();
            }
            GUILayout.Space(4);

            // the list
            var graphed = Watch.Graphed;
            const float BtnW2 = 30f, GraphW = 54f;
            float textW = CW - 12 - GraphW - 4 - BtnW2 - 4 - BtnW2 - 6;
            foreach (var w in Watch.Items.ToList())
            {
                bool g = w == graphed;
                GUILayout.BeginHorizontal(g ? _rowOn : _row);
                GUILayout.BeginVertical(GUILayout.Width(textW));
                GUILayout.Label(Watch.ShortPath(w.Path), _wName, GUILayout.Width(textW));
                int cut = w.Path.Length - Watch.ShortPath(w.Path).TrimStart('_').Length;
                string from = cut > 1 ? w.Path.Substring(0, Mathf.Max(0, w.Path.LastIndexOf('.', Mathf.Max(0, cut - 1)))) : "";
                if (from.Length > 0) GUILayout.Label(from, _wSmallDim, GUILayout.Width(textW));
                GUILayout.BeginHorizontal();
                float dw = w.Numeric ? 90f : 0f;
                Theme.Para(w.Text, w.Error != null ? _wBad : _wValue, textW - dw);
                if (w.Numeric) GUILayout.Label(Watch.Delta(w), _wDelta, GUILayout.Width(dw));
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                GUILayout.Space(6);
                GUI.enabled = w.Numeric || g;
                Btn("Graph", g ? _miniOn : _mini, () => { s.WatchGraph = g ? null : w.Path; Store.Mark(); }, GUILayout.Width(GraphW));
                GUI.enabled = true;
                GUILayout.Space(4);
                Btn("↑", _miniOutline, () => Watch.MoveUp(w), GUILayout.Width(BtnW2));
                GUILayout.Space(4);
                Btn("✕", _miniOutline, () => { Watch.Remove(w); Ui.ForgetContent(); }, GUILayout.Width(BtnW2));
                GUILayout.EndHorizontal();
                GUILayout.Space(3);
            }
            if (Watch.Items.Count == 0) GUILayout.Label("Nothing watched. Add a value below.", Theme.Hint);

            if (graphed != null)
            {
                GUILayout.Space(6);
                var r = GUILayoutUtility.GetRect(CW, 150f, GUILayout.Width(CW), GUILayout.Height(150f));
                Watch.DrawGraph(r, graphed);
            }

            // adding
            GUILayout.Space(10);
            if (BeginGroup("watchadd", "Add a value", "Type a path, or browse what's there", null, null, _browseOpen ? "Close" : "Open"))
            {
                _watchAdd = Ui.Field(_watchAdd, GUILayout.Width(CW - 28));
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                Btn("Watch", _miniOn, () => { if (!Watch.Add(_watchAdd)) Toast.Show("Already watched"); }, GUILayout.Width(70));
                GUILayout.Space(6);
                Btn(_browseOpen ? "Hide list" : "Browse", _mini, () => _browseOpen = !_browseOpen, GUILayout.Width(80));
                GUILayout.Space(6);
                Btn("‹ Up", _miniOutline, () => { int dot = _watchAdd.LastIndexOf('.'); if (dot > 0) { _watchAdd = _watchAdd.Substring(0, dot); _browseFilter = ""; } }, GUILayout.Width(56));
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                if (_browseOpen) WatchBrowser();
                GUILayout.Space(6);
                Theme.Para("Start with Player, Camera, or any game script's name (the nearest one), then add fields with dots, e.g. Player.Rigidbody.linearVelocity.y", Theme.Desc, CW - 28);
                EndGroup();
            }
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            bool sure = _confirm == "resetwatch";
            Btn(sure ? "Really reset the list?" : "Reset the list", sure ? _mini : _miniOutline, () =>
            {
                if (!sure) { _confirm = "resetwatch"; return; }
                _confirm = null;
                s.Watches = null;
                s.WatchGraph = null;
                Store.Mark();
                Watch.Reload();
                Ui.ForgetContent();
            });
            if (sure) { GUILayout.Space(6); Btn("Keep it", _mini, () => _confirm = null); }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private struct Member { public string Name, Value, Full; public bool Leaf; }
        private static readonly List<Member> _members = new List<Member>();
        private static string _membersOf, _membersFilter, _membersType;
        private static float _membersUntil;

        /// <summary>
        /// Reads the members of the object at the path in the Add box, at most twice a second (reading every member on
        /// every GUI event cost a lot of frame rate).
        /// </summary>
        private static void RefreshMembers()
        {
            string path = _watchAdd.Trim();
            if (path == _membersOf && _browseFilter == _membersFilter && Time.unscaledTime < _membersUntil) return;
            _membersOf = path;
            _membersFilter = _browseFilter;
            _membersUntil = Time.unscaledTime + 0.5f;
            _members.Clear();
            var obj = Watch.Resolve(path, out var err);
            _membersType = err ?? (obj == null ? "null" : obj.GetType().Name);
            if (err != null || obj == null || (obj is UnityEngine.Object uo && uo == null)) return;
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var seen = new HashSet<string>();
            for (var t = obj.GetType(); t != null && t != typeof(MonoBehaviour) && t != typeof(object) && _members.Count < 60; t = t.BaseType)
                foreach (var m in t.GetMembers(Flags))
                {
                    if (_members.Count >= 60) break;
                    string name;
                    if (m is FieldInfo fi) { if (fi.Name.Contains("<")) continue; name = fi.Name; }
                    else if (m is PropertyInfo pi) { if (pi.GetIndexParameters().Length > 0 || !pi.CanRead) continue; name = pi.Name; }
                    else continue;
                    if (!seen.Add(name)) continue;
                    if (_browseFilter.Length > 0 && name.IndexOf(_browseFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var v = Watch.ReadMember(obj, name, out var e2);
                    _members.Add(new Member
                    {
                        Name = name,
                        Value = e2 ?? Watch.Show(v, true),
                        Full = path + "." + name,
                        Leaf = v == null || v is string || v.GetType().IsPrimitive || v is Enum,
                    });
                }
        }

        /// <summary>The members of the object at the path in the Add box, with their values: Watch adds one, Open goes into it.</summary>
        private static void WatchBrowser()
        {
            if (Event.current.type == EventType.Layout) RefreshMembers();
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Filter", _rowLabel, GUILayout.Width(50), GUILayout.Height(30));
            _browseFilter = Ui.Field(_browseFilter, GUILayout.Width(CW - 28 - 56));
            GUILayout.EndHorizontal();
            GUILayout.Label(_membersType ?? "", Theme.Hint);

            const float WatchW = 56f, OpenW = 50f;
            float textW = CW - 28 - 12 - WatchW - 4 - OpenW - 6;
            foreach (var m in _members)
            {
                var full = m.Full;
                GUILayout.BeginHorizontal(_row, GUILayout.Height(44));
                GUILayout.BeginVertical(GUILayout.Width(textW));
                GUILayout.Label(m.Name, _wName, GUILayout.Width(textW));
                GUILayout.Label(m.Value, _wSmall, GUILayout.Width(textW));
                GUILayout.EndVertical();
                GUILayout.Space(6);
                Middle(() => Btn("Watch", _mini, () => Watch.Add(full), GUILayout.Width(WatchW)), 40);
                GUILayout.Space(4);
                GUI.enabled = !m.Leaf;
                Middle(() => Btn("Open", _miniOutline, () => { _watchAdd = full; _browseFilter = ""; Ui.ForgetContent(); }, GUILayout.Width(OpenW)), 40);
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                GUILayout.Space(2);
            }
            if (_members.Count == 0) GUILayout.Label("Nothing matches", Theme.Hint);
            else if (_members.Count >= 60) GUILayout.Label("Showing the first 60: type in Filter to find others", Theme.Hint);
        }

        // ---------- Physics ----------

        private static void PhysicsTab()
        {
            var s = Store.Settings;
            SwitchRow("Physics changes", null, s.PhysicsOn, v => { s.PhysicsOn = v; Store.Mark(); });
            GUILayout.Space(4);
            foreach (var spec in PhysicsSpec.All)
            {
                var pv = s.Phys(spec.Id);
                string id = "ph-" + spec.Id;
                string val = pv.Value.ToString(spec.Format, Inv), normal = spec.Default.ToString(spec.Format, Inv);
                if (!BeginGroup(id, spec.Name, val == normal ? val : $"{val} (normal {normal})", pv.On, v => { pv.On = v; Store.Mark(); }, "Adjust")) continue;
                RangeRow(id, null, pv.Value, spec.Min, spec.Max, spec.Format, v => { pv.Value = v; Store.Mark(); },
                    () => { pv.Value = spec.Default; Store.Mark(); _edits.Remove(id); }, spec.Default);
                EndGroup();
            }
        }

        // ---------- Binds ----------

        private static string _capturing;

        private static string _hintFor; // the action whose bind is being set, as of this frame's layout
        private static GUIStyle _bindBtn, _bindListen, _bindName, _bindHead;

        private static readonly (string title, string[] ids)[] BindGroups =
        {
            ("MENU AND CHECKPOINTS", new[] { Actions.Menu, Actions.SetCheckpoint, Actions.Teleport, Actions.SegmentEnd, Actions.Rewind }),
            ("NOCLIP AND SPEED", new[] { Actions.Noclip, Actions.NoclipUp, Actions.NoclipDown, Actions.NoclipFast, Actions.SlowMotion, Actions.Physics }),
            ("ON SCREEN", new[] { Actions.ClimbHelper, Actions.LinePrediction, Actions.Trail, Actions.Watch }),
        };

        private static void BindsTab()
        {
            var s = Store.Settings;
            if (_bindBtn == null || _bindBtn.font != _mini.font)
            {
                _bindBtn = new GUIStyle(_mini) { fixedHeight = 26, fontSize = 12 };
                _bindListen = new GUIStyle(_miniListen) { fixedHeight = 26, fontSize = 12 };
                _bindName = new GUIStyle(_rowLabelSmall) { fixedHeight = 26, fontSize = 13 };
                _bindHead = new GUIStyle(Theme.Caps) { wordWrap = false, clipping = TextClipping.Clip };
            }
            // the hint row appears under the action being bound; decided once per frame so every event has the same controls
            if (Event.current.type == EventType.Layout) _hintFor = Capture.Active && _capturing != null ? _capturing.Substring(0, _capturing.IndexOf(':')) : null;

            float inner = CW - Theme.RowTight.padding.left - Theme.RowTight.padding.right;
            bool narrow = inner < 520f;
            float nameW = narrow ? 0f : Mathf.Min(190f, inner * 0.34f);
            const float Gap = 6f;
            float col = Mathf.Floor((inner - nameW - (narrow ? 0f : Gap) - Gap * 2) / 3f);

            // binds used by more than one action
            var all = Actions.All.SelectMany(a => s.Bind(a).All().Where(b => !b.Empty).Select(b => (a, b.ToString()))).ToList();
            var twice = new HashSet<string>(all.GroupBy(x => x.Item2).Where(g => g.Select(x => x.a).Distinct().Count() > 1).Select(g => g.Key));

            var groups = BindGroups.ToList();
            var rest = Actions.All.Where(a => !BindGroups.Any(g => g.ids.Contains(a))).ToArray();
            if (rest.Length > 0) groups.Add(("OTHER", rest));

            for (int gi = 0; gi < groups.Count; gi++)
            {
                var (title, ids) = groups[gi];
                if (gi > 0) GUILayout.Space(8);
                GUILayout.BeginVertical(Theme.RowTight);
                // the group's title, with the column names beside the first one
                GUILayout.BeginHorizontal(GUILayout.Height(20));
                if (narrow) GUILayout.Label(title, _bindHead);
                else
                {
                    GUILayout.Label(title, _bindHead, GUILayout.Width(nameW));
                    GUILayout.Space(Gap);
                    if (gi == 0)
                    {
                        GUILayout.Label("KEY", _bindHead, GUILayout.Width(col)); GUILayout.Space(Gap);
                        GUILayout.Label("SECOND KEY", _bindHead, GUILayout.Width(col)); GUILayout.Space(Gap);
                        GUILayout.Label("CONTROLLER", _bindHead, GUILayout.Width(col));
                    }
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(2);

                foreach (var id in ids)
                {
                    var ab = s.Bind(id);
                    if (narrow) GUILayout.Label(Actions.Name(id), _bindName, GUILayout.Width(inner));
                    GUILayout.BeginHorizontal(GUILayout.Height(28));
                    if (!narrow) { GUILayout.Label(Actions.Name(id), _bindName, GUILayout.Width(nameW)); GUILayout.Space(Gap); }
                    BindButton(id + ":k", ab.Key, false, b => ab.Key = b, col, twice);
                    GUILayout.Space(Gap);
                    BindButton(id + ":a", ab.AltKey, false, b => ab.AltKey = b, col, twice);
                    GUILayout.Space(Gap);
                    BindButton(id + ":p", ab.Pad, true, b => ab.Pad = b, col, twice);
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    if (_hintFor == id)
                        Theme.Para(Capture.Pad ? "Press a button. Delete leaves it unbound, Esc cancels."
                            : "Press a key (Shift, Ctrl or Alt alone work too). Delete leaves it unbound, Esc cancels.", Theme.Small, inner);
                    GUILayout.Space(2);
                }
                GUILayout.EndVertical();
            }

            GUILayout.Space(10);
            if (twice.Count > 0) { Theme.Para("⚠ marks a bind that more than one action uses: pressing it does both.", Theme.Small, CW); GUILayout.Space(6); }
            bool sure = _confirm == "resetbinds";
            GUILayout.BeginHorizontal();
            Btn(sure ? "Really reset every bind?" : "Reset all binds to defaults", sure ? Theme.Clashing : _miniOutline, () =>
            {
                if (!sure) { _confirm = "resetbinds"; return; }
                _confirm = null;
                s.Binds.Clear();
                s.Fill();
                Store.Mark();
                Toast.Show("Binds reset");
            });
            if (sure) { GUILayout.Space(8); Btn("Keep them", _mini, () => _confirm = null); }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private static void BindButton(string slot, Bind current, bool pad, Action<Bind> set, float width, HashSet<string> twice)
        {
            bool listening = _capturing == slot && Capture.Active;
            string text = listening ? (pad ? "Press a button…" : "Press a key…") : current.Empty ? "—" : current.ToString();
            if (!listening && !current.Empty && twice.Contains(current.ToString())) text = "⚠ " + text;
            Ui.Button(text, listening ? _bindListen : _bindBtn, () =>
            {
                if (listening) { Capture.Cancel(); _capturing = null; return; }
                _capturing = slot;
                Capture.Start(pad, b => { _capturing = null; set(b); Store.Mark(); });
            }, GUILayout.Width(width));
        }

        // ---------- Settings ----------

        private static float _zoomDraft = float.NaN;

        private static void SettingsTab()
        {
            var s = Store.Settings;
            // a size being dragged applies when the mouse is let go: resizing under the cursor moves the slider away from it
            if (!float.IsNaN(_zoomDraft) && !Input.GetMouseButton(0))
            {
                float z = _zoomDraft;
                Later(() => { _zoomDraft = float.NaN; Zoom = z; Store.Mark(); });
            }
            if (BeginGroup("window", "Menu window"))
            {
                if (!Docked)
                {
                    Theme.Para("Drag the title bar to move it and the corner to resize it; double-click the title bar to put it back.", Theme.Desc, CW - 28);
                    GUILayout.Space(8);
                }
                Segmented(new[] { "right", "left", "float" }, new[] { "Docked right", "Docked left", "Floating" }, Docked ? s.MenuDock : "float", v =>
                {
                    s.MenuDock = v;
                    if (v != "float") s.MenuDockWidth = DefaultDockW;
                    _scroll = Vector2.zero;
                    Store.Mark();
                });
                GUILayout.Space(10);
                RangeRow("zoom", "Text size", float.IsNaN(_zoomDraft) ? Zoom : _zoomDraft, LowZoom, Mathf.Max(LowZoom + 0.1f, Mathf.Min(1.6f, MaxZoom)), "0.00",
                    v => { if (Input.GetMouseButton(0)) _zoomDraft = v; else { Zoom = v; Store.Mark(); } },
                    () => { _zoomDraft = float.NaN; Zoom = Docked ? DockDefaultZoom : 1f; Store.Mark(); _edits.Remove("zoom"); }, Docked ? DockDefaultZoom : 1f);
                EndGroup();
            }
            SwitchRow("Pause the game while the menu is open", null, s.PauseWithMenu, v => { s.PauseWithMenu = v; Store.Mark(); });
            if (BeginGroup("segment", "Segment practice", s.SegmentRepeat ? $"Back to the start {s.SegmentRepeatDelay:0.##}s after a finish" : "Stays where you finish"))
            {
                SwitchRow("Go back to the start after a finish", null, s.SegmentRepeat, v => { s.SegmentRepeat = v; Store.Mark(); });
                RangeRow("srep", "Wait", s.SegmentRepeatDelay, 0.1f, 3f, "0.00", v => { s.SegmentRepeatDelay = v; Store.Mark(); }, () => { s.SegmentRepeatDelay = 0.75f; Store.Mark(); _edits.Remove("srep"); }, 0.75f);
                SwitchRow("Show the timer", null, s.SegmentShowTimer, v => { s.SegmentShowTimer = v; Store.Mark(); });
                SwitchRow("Show the end zone", null, s.SegmentShowZone, v => { s.SegmentShowZone = v; Store.Mark(); });
                SwitchRow("Ghost of your best", "Races your best attempt next to you", s.GhostOn, v => { s.GhostOn = v; Store.Mark(); });
                if (s.GhostOn)
                {
                    SwitchRow("Show the ghost's body", "A see-through copy of you; off shows a ball", s.GhostBody, v => { s.GhostBody = v; Store.Mark(); });
                    SwitchRow("Show the ghost's route", null, s.GhostShowPath, v => { s.GhostShowPath = v; Store.Mark(); });
                    SwitchRow("Ahead / behind on the timer", null, s.GhostDelta, v => { s.GhostDelta = v; Store.Mark(); });
                }
                EndGroup();
            }
            if (BeginGroup("files", "Files"))
            {
                Theme.Para("Checkpoints: " + CheckpointStore.FilePath, Theme.Small, CW - 28);
                Theme.Para("Settings and binds: " + Store.SettingsFile, Theme.Small, CW - 28);
                GUILayout.Space(8);
                GUILayout.BeginHorizontal();
                Btn("Copy folder location", Theme.BtnSmall, () => { GUIUtility.systemCopyBuffer = Store.Root; Toast.Show("Copied the folder location"); });
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                EndGroup();
            }

            if (Migration.Report.Count > 0 && !s.HideImportNote)
            {
                Section("BROUGHT OVER FROM THE ORIGINAL PRACTICE MOD");
                GUILayout.BeginVertical(Theme.OkBox);
                foreach (var line in Migration.Report) Theme.Para(line, Theme.Small, CW - 28);
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                Btn("Hide", _mini, () => { s.HideImportNote = true; Store.Mark(); });
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }
        }
    }
}
