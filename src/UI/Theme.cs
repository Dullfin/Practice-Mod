using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GTWPracticeMod.UI
{
    /// <summary>
    /// Copied from GTW Speedrun Tools (Theme.cs) so both mods look the same; the look and colours come from
    /// <see cref="LookSync"/>: Speedrun Tools' active profile when it's installed, else the game look.
    /// The look from the design canvas: its exact colours, Inter-style sans text with a monospace face for
    /// numbers, rounded panels, and the profile's primary and secondary colours. Textures are rebuilt when the
    /// colours change.
    /// </summary>
    internal static class Theme
    {
        private static Color C(int r, int g, int b, float a = 1f) => new Color(r / 255f, g / 255f, b / 255f, a);

        // colours straight from the canvas boards
        public static Color Panel = C(23, 25, 33);    // menu window
        public static Color EditorBg = C(18, 20, 26);       // #12141A
        public static Color Hud = C(18, 20, 26, 0.82f);
        public static readonly Color Surface = new Color(1f, 1f, 1f, 0.04f);
        public static readonly Color Divider = new Color(1f, 1f, 1f, 0.08f);
        public static Color Field = C(11, 13, 17);           // #0B0D11
        public static readonly Color FieldBorder = new Color(1f, 1f, 1f, 0.15f);
        public static readonly Color OutlineBorder = new Color(1f, 1f, 1f, 0.18f);
        public static Color Button = C(0x38, 0x3D, 0x4D);
        public static Color ButtonHover = C(0x46, 0x4C, 0x5E);
        public static Color Text = C(0xED, 0xF0, 0xF5);
        public static Color Soft = C(0xD5, 0xDA, 0xE3);
        public static Color Dim = C(0xB3, 0xBA, 0xC9);
        public static Color Muted = C(0x9A, 0xA2, 0xB2);
        public static Color Faint = C(0x6B, 0x72, 0x85);
        public static Color SlashGrey = C(0x8A, 0x92, 0xA3);
        public static readonly Color Off = C(0x4A, 0x50, 0x62);
        public static readonly Color Warn = C(0xFF, 0xC4, 0x6B);
        public static readonly Color WarnDark = C(0x4A, 0x3A, 0x1A);
        public static readonly Color Listen = C(0xC9, 0xA2, 0x27);
        public static readonly Color Good = C(0x8B, 0xE3, 0x9E);
        public static readonly Color Bad = C(0xFF, 0x9A, 0x8A);
        public static readonly Color Pink = C(0xFF, 0x7A, 0xD9);
        public static readonly Color Ink = C(0x0E, 0x11, 0x16);
        public static readonly Color Focus = Warn;

        public static Color Primary, Secondary, OnPrimary, HudAccent, OnHudAccent, Tint;

        /// <summary>The profile's look: "tools" (this mod's own design) or "game" (matching Get To Work's HUD).</summary>
        public static bool GameLook { get; private set; }
        public const string GamePrimary = "#C05568", GameSecondary = "#F2F4F5"; // the HUD's grab-icon red (measured), and its white

        /// <summary>
        /// Get To Work's HUD: white Noto Sans text on see-through black panels with no colour cast (its timer, speed
        /// and grab panels). The tools look keeps the design canvas's blue-grey panels and Inter-style text.
        /// </summary>
        private static void ApplyLook(bool game)
        {
            GameLook = game;
            Panel = game ? C(24, 24, 26) : C(23, 25, 33); // solid: even a few % see-through shows HUD text behind it
            EditorBg = game ? C(20, 20, 22) : C(18, 20, 26);
            Hud = game ? C(0, 0, 0, 0.28f) : C(18, 20, 26, 0.82f); // measured off the game's speed and grab panels
            Field = game ? C(12, 12, 13) : C(11, 13, 17);
            Button = game ? C(0x3E, 0x3F, 0x43) : C(0x38, 0x3D, 0x4D);
            ButtonHover = game ? C(0x4C, 0x4D, 0x52) : C(0x46, 0x4C, 0x5E);
            // the game's panels are light, so its greys are near-white to stay readable over bright scenes
            Text = game ? C(0xF7, 0xF8, 0xF9) : C(0xED, 0xF0, 0xF5);
            Soft = game ? C(0xF0, 0xF1, 0xF3) : C(0xD5, 0xDA, 0xE3);
            Dim = game ? C(0xE3, 0xE5, 0xE8) : C(0xB3, 0xBA, 0xC9);
            Muted = game ? C(0xCF, 0xD2, 0xD6) : C(0x9A, 0xA2, 0xB2);
            Faint = game ? C(0xAC, 0xAF, 0xB4) : C(0x6B, 0x72, 0x85);
            SlashGrey = game ? C(0xC4, 0xC7, 0xCC) : C(0x8A, 0x92, 0xA3);
        }

        public static GUISkin Skin;
        public static GUIStyle Title, Version, Body, Name, Desc, Caps, Small, Hint, Tiny, MonoSmall, MonoBold, Section, FieldTitle,
            Btn, BtnSmall, PrimaryBtn, PrimarySmall, Outline, Remove, TabOn, TabOff, Listening, Clashing, CapField, Dropdown, Plain,
            Row, RowOn, RowTight, RowTightOn, Card, Chip, Alert, OkBox, Strip;

        public static Texture2D White, Disc, StickRing;
        public static Font Sans, Mono;
        private static string _builtP, _builtS;
        private static bool _builtGame;
        private static Font _toolsSans, _toolsMono, _gameSans, _gameBold;
        private static float _fontRetryAt;
        private static readonly List<Object> _owned = new List<Object>();
        private static readonly Dictionary<string, GUIStyle> _boxes = new Dictionary<string, GUIStyle>();
        private static bool _collect;

        public static void Invalidate() => _builtP = null;

        public static void Ensure()
        {
            var p = LookSync.Current;
            bool game = p.Name != "tools";
            if (game && _gameSans == null && Time.unscaledTime >= _fontRetryAt) { _fontRetryAt = Time.unscaledTime + 2f; FindGameFont(); if (_gameSans != null) _builtP = null; }
            if (Skin != null && _builtP == p.Primary && _builtS == p.Secondary && _builtGame == game) return;
            _builtP = p.Primary; _builtS = p.Secondary; _builtGame = game;
            ApplyLook(game);

            // free the previous build: dragging a colour slider rebuilds many times a second
            foreach (var old in _owned) if (old != null) Object.Destroy(old);
            _owned.Clear();
            _boxes.Clear();
            if (Skin != null) Object.Destroy(Skin);
            _collect = true;

            Primary = Parse(p.Primary, C(0x2B, 0x80, 0x51));
            Secondary = Parse(p.Secondary, C(0x7F, 0xB4, 0xFF));
            OnPrimary = OnPrimaryFor(Primary);
            HudAccent = Primary; // the overlays draw the chosen colour exactly
            OnHudAccent = OnPrimaryFor(HudAccent);
            Tint = new Color(Primary.r, Primary.g, Primary.b, 0.18f);

            if (_toolsSans == null) LoadFonts();
            // the game style uses the game's Noto Sans for everything, numbers included, as its HUD does
            Sans = game && _gameSans != null ? _gameSans : _toolsSans;
            Mono = game && _gameSans != null ? _gameSans : _toolsMono;
            if (White == null)
            {
                White = Solid(Color.white);
                Disc = Circle(128, 0f);
                StickRing = Circle(168, 4f); // 2px stroke on an 84px stick, as drawn on the canvas
            }

            Skin = Object.Instantiate(GUI.skin);
            Skin.font = Sans;
            Skin.settings.cursorColor = Text;
            Skin.settings.selectionColor = new Color(Primary.r, Primary.g, Primary.b, 0.45f);
            Skin.window.normal.background = Skin.window.onNormal.background = Round(Panel, 12, null);
            Skin.window.border = new RectOffset(14, 14, 14, 14);
            Skin.window.padding = new RectOffset(0, 0, 0, 0);
            Skin.box.normal.background = null;
            Skin.label.richText = true;
            Skin.label.wordWrap = true;
            Skin.label.fontSize = 15;
            Skin.label.padding = new RectOffset(0, 0, 0, 0);
            Skin.label.margin = new RectOffset(0, 0, 0, 0);
            Colors(Skin.label, Text);
            ButtonLike(Skin.button, Button, ButtonHover, Text, 14, false, 44, 16);

            Skin.textField.normal.background = Skin.textField.hover.background = Round(Field, 6, FieldBorder);
            Skin.textField.focused.background = Skin.textField.onFocused.background = Round(Field, 6, Primary);
            Skin.textField.border = new RectOffset(8, 8, 8, 8);
            Skin.textField.padding = new RectOffset(10, 10, 8, 8);
            Skin.textField.margin = new RectOffset(0, 0, 0, 0);
            Skin.textField.fontSize = 14;
            Skin.textField.font = Sans;
            Skin.textField.alignment = TextAnchor.MiddleLeft;
            Skin.textField.fixedHeight = 40;
            Colors(Skin.textField, Text);

            Skin.horizontalSlider.normal.background = Round(new Color(1f, 1f, 1f, 0.12f), 3, null);
            Skin.horizontalSlider.border = new RectOffset(4, 4, 4, 4);
            Skin.horizontalSlider.fixedHeight = 6;
            Skin.horizontalSlider.margin = new RectOffset(0, 0, 9, 9);
            Skin.horizontalSlider.padding = new RectOffset(0, 0, 0, 0);
            Skin.horizontalSliderThumb.normal.background = Skin.horizontalSliderThumb.hover.background = Skin.horizontalSliderThumb.active.background = Disc;
            Skin.horizontalSliderThumb.fixedWidth = 18;
            Skin.horizontalSliderThumb.fixedHeight = 18;
            Skin.horizontalSliderThumb.margin = new RectOffset(0, 0, -6, 0);

            Skin.verticalScrollbar.normal.background = null;
            Skin.verticalScrollbar.fixedWidth = 8;
            Skin.verticalScrollbar.margin = new RectOffset(4, 4, 0, 0);
            Skin.verticalScrollbarThumb.normal.background = Round(new Color(1f, 1f, 1f, 0.22f), 4, null);
            Skin.verticalScrollbarThumb.border = new RectOffset(5, 5, 5, 5);
            Skin.verticalScrollbarThumb.fixedWidth = 8;
            Skin.horizontalScrollbar.fixedHeight = 0;
            Skin.scrollView.normal.background = null;
            Skin.scrollView.padding = new RectOffset(0, 0, 0, 0);

            Body = Text15(15, Text, false, true);
            Title = Text15(22, Text, true, false);
            Version = Text15(13, Secondary, false, false);
            Name = Text15(16, Text, true, false);
            Desc = Text15(13, Muted, false, true);
            Caps = Text15(12, Muted, true, false);
            Small = Text15(13, Soft, false, true);
            Hint = Text15(13, Dim, false, false);
            Tiny = Text15(12, Muted, false, true);
            Section = Text15(14, Warn, true, true);
            FieldTitle = Text15(15, Text, true, false);
            MonoSmall = new GUIStyle(Text15(13, Dim, false, false)) { font = Mono };
            MonoBold = new GUIStyle(Text15(13, Text, true, false)) { font = Mono };

            Btn = new GUIStyle(Skin.button);
            BtnSmall = new GUIStyle(Skin.button); ButtonLike(BtnSmall, Button, ButtonHover, Text, 14, false, 40, 10);
            PrimaryBtn = new GUIStyle(Skin.button); ButtonLike(PrimaryBtn, Primary, Color.Lerp(Primary, Color.white, 0.1f), OnPrimary, 14, true, 44, 16);
            PrimarySmall = new GUIStyle(Skin.button); ButtonLike(PrimarySmall, Primary, Color.Lerp(Primary, Color.white, 0.1f), OnPrimary, 14, true, 40, 16);
            Outline = new GUIStyle(Skin.button); ButtonLike(Outline, Color.clear, new Color(1f, 1f, 1f, 0.05f), Soft, 13, false, 36, 12, OutlineBorder);
            Remove = new GUIStyle(Skin.button); ButtonLike(Remove, Color.clear, new Color(1f, 1f, 1f, 0.05f), Dim, 18, false, 40, 0, FieldBorder);
            Remove.font = Mono;
            TabOff = new GUIStyle(Skin.button); ButtonLike(TabOff, Color.clear, new Color(1f, 1f, 1f, 0.05f), Soft, 15, false, 44, 14);
            TabOff.alignment = TextAnchor.MiddleLeft;
            TabOn = new GUIStyle(Skin.button); ButtonLike(TabOn, Primary, Primary, OnPrimary, 15, true, 44, 14);
            TabOn.alignment = TextAnchor.MiddleLeft;
            Listening = new GUIStyle(Skin.button); ButtonLike(Listening, Listen, Listen, C(0x15, 0x13, 0x0A), 14, true, 40, 10);
            Clashing = new GUIStyle(Skin.button); ButtonLike(Clashing, WarnDark, WarnDark, Warn, 14, true, 40, 10, Warn);
            Plain = new GUIStyle(Skin.button); ButtonLike(Plain, Color.clear, new Color(1f, 1f, 1f, 0.06f), Dim, 13, false, 0, 4);
            Plain.padding = new RectOffset(4, 4, 2, 2);

            CapField = new GUIStyle(Skin.textField) { font = Mono, fontSize = 16, fontStyle = FontStyle.Bold };
            Dropdown = new GUIStyle(Skin.button); ButtonLike(Dropdown, Field, C(0x14, 0x17, 0x1D), Text, 14, false, 38, 10, FieldBorder);
            Dropdown.alignment = TextAnchor.MiddleLeft;

            Row = Panelish(Surface, 8, null, 14, 12, 12);
            RowOn = Panelish(Tint, 8, null, 14, 12, 12);
            RowTight = Panelish(Surface, 8, null, 14, 8, 8);
            RowTightOn = Panelish(Tint, 8, null, 14, 8, 8);
            Card = Panelish(Surface, 8, null, 14, 12, 12);
            Chip = Panelish(Field, 6, null, 12, 8, 8);
            Strip = Panelish(Field, 8, null, 16, 12, 12);
            Alert = Panelish(new Color(1f, 0.77f, 0.42f, 0.12f), 8, Warn, 14, 12, 12);
            OkBox = Panelish(new Color(43 / 255f, 128 / 255f, 81 / 255f, 0.14f), 8, new Color(95 / 255f, 212 / 255f, 122 / 255f, 0.4f), 14, 12, 12);
            _collect = false;
        }

        private static void LoadFonts()
        {
            // The canvas uses Inter and JetBrains Mono. Use them if installed, else the closest Windows fonts;
            // the later names also fill in symbols (arrows, ✓) the first ones lack. Under Proton, where OS
            // fonts may be missing, fall back to the game's own Noto Sans.
            FindGameFont();
            _toolsSans = OsFont(new[] { "Inter", "Segoe UI", "Segoe UI Symbol", "Arial" }) ?? _gameSans;
            if (_toolsSans == null) _toolsSans = GUI.skin.font;
            _toolsMono = OsFont(new[] { "JetBrains Mono", "Consolas", "Segoe UI Symbol" }) ?? _toolsSans;
        }

        /// <summary>The game's own UI font (Noto Sans, the face of its timer and menus), once its assets are loaded.</summary>
        private static void FindGameFont()
        {
            if (_gameSans != null) return;
            try
            {
                var all = Resources.FindObjectsOfTypeAll<Font>();
                _gameSans = all.FirstOrDefault(f => f.name == "Core-NotoSans-Regular");
                _gameBold = all.FirstOrDefault(f => f.name == "Core-NotoSans-Bold");
                if (_gameSans != null) Plugin.Log.LogInfo("Game font found: Noto Sans" + (_gameBold != null ? " (with its bold)" : " (bold is synthesised)"));
            }
            catch { }
        }

        private static Font OsFont(string[] names)
        {
            try
            {
                var installed = Font.GetOSInstalledFontNames();
                if (!names.Any(n => installed.Contains(n))) return null;
                var f = Font.CreateDynamicFontFromOSFont(names.Where(n => installed.Contains(n)).ToArray(), 16);
                if (f != null) f.hideFlags = HideFlags.HideAndDontSave;
                return f;
            }
            catch { return null; }
        }

        private static GUIStyle Text15(int size, Color c, bool bold, bool wrap)
        {
            var s = new GUIStyle(Skin.label) { fontSize = size, wordWrap = wrap, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal };
            if (bold && GameLook && _gameBold != null) { s.font = _gameBold; s.fontStyle = FontStyle.Normal; }
            Colors(s, c);
            return s;
        }

        private static GUIStyle Panelish(Color fill, int radius, Color? border, int padX, int padTop, int padBottom) =>
            new GUIStyle
            {
                normal = { background = Round(fill, radius, border) },
                border = new RectOffset(radius + 2, radius + 2, radius + 2, radius + 2),
                padding = new RectOffset(padX, padX, padTop, padBottom),
                margin = new RectOffset(0, 0, 5, 5),
            };

        // ---------- colour maths ----------

        public static Color Parse(string hex, Color fallback) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;
        public static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

        private static float Lum(Color c)
        {
            float L(float v) => v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * L(c.r) + 0.7152f * L(c.g) + 0.0722f * L(c.b);
        }

        public static Color OnPrimaryFor(Color bg) => Contrast(bg, Color.white) >= Contrast(bg, C(0x0E, 0x11, 0x16)) ? Color.white : C(0x0E, 0x11, 0x16);

        public static float Contrast(Color a, Color b)
        {
            float x = Lum(a), y = Lum(b);
            return (Mathf.Max(x, y) + 0.05f) / (Mathf.Min(x, y) + 0.05f);
        }

        // ---------- drawing helpers ----------

        public static void Fill(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = c * old;
            GUI.DrawTexture(r, White);
            GUI.color = old;
        }

        public static void Tex(Rect r, Texture2D t, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = c * old;
            GUI.DrawTexture(r, t);
            GUI.color = old;
        }

        /// <summary>A rounded box with an optional 1px border, sliced so corners stay round at any size.</summary>
        public static void Box(Rect r, Color fill, float radius, Color? border = null)
        {
            if (Event.current.type != EventType.Repaint) return;
            int rad = Mathf.Clamp(Mathf.RoundToInt(radius), 1, 64);
            rad = Mathf.Min(rad, Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(r.width, r.height) / 2f)));
            string key = $"{ColorUtility.ToHtmlStringRGBA(fill)}{rad}{(border.HasValue ? ColorUtility.ToHtmlStringRGBA(border.Value) : "")}";
            if (!_boxes.TryGetValue(key, out var s))
            {
                bool c = _collect; _collect = true;
                s = new GUIStyle { normal = { background = Round(fill, rad, border) }, border = new RectOffset(rad + 2, rad + 2, rad + 2, rad + 2) };
                _collect = c;
                _boxes[key] = s;
            }
            s.Draw(r, false, false, false, false);
        }

        public static void Line(Vector2 a, Vector2 b, Color color, float width)
        {
            if (Event.current.type != EventType.Repaint) return;
            var d = b - a;
            float length = d.magnitude;
            if (length < 0.5f) return;
            var matrix = GUI.matrix;
            // RotateAroundPivot misplaces the pivot under a scaled GUI.matrix (the menu), so rotate in local space
            var pivot = new Vector3(a.x, a.y, 0f);
            GUI.matrix = matrix * Matrix4x4.TRS(pivot, Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg), Vector3.one) * Matrix4x4.TRS(-pivot, Quaternion.identity, Vector3.one);
            Fill(new Rect(a.x - width / 2f, a.y - width / 2f, length + width, width), color);
            GUI.matrix = matrix;
        }

        /// <summary>A dashed rectangle outline (the layout editor's selection).</summary>
        public static void Dashed(Rect r, Color c, float t, float dash)
        {
            for (float x = r.x; x < r.xMax; x += dash * 2)
            {
                float w = Mathf.Min(dash, r.xMax - x);
                Fill(new Rect(x, r.y, w, t), c);
                Fill(new Rect(x, r.yMax - t, w, t), c);
            }
            for (float y = r.y; y < r.yMax; y += dash * 2)
            {
                float h = Mathf.Min(dash, r.yMax - y);
                Fill(new Rect(r.x, y, t, h), c);
                Fill(new Rect(r.xMax - t, y, t, h), c);
            }
        }

        private static GUIStyle _scratch;

        /// <summary>One line of text at a pixel size (one shared style, so HUD drawing allocates nothing).</summary>
        public static void Write(Rect r, string text, Color c, float size, TextAnchor a = TextAnchor.MiddleLeft, bool bold = false, bool mono = false)
        {
            if (Event.current.type != EventType.Repaint) return;
            Prep(size, bold, mono);
            _scratch.alignment = a;
            _scratch.normal.textColor = c;
            GUI.Label(r, text, _scratch);
        }

        public static Vector2 Measure(string text, float size, bool bold = false, bool mono = false)
        {
            Prep(size, bold, mono);
            return _scratch.CalcSize(new GUIContent(text));
        }

        private static void Prep(float size, bool bold, bool mono)
        {
            if (_scratch == null) _scratch = new GUIStyle { richText = true, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset(0, 0, 0, 0) };
            _scratch.font = mono ? Mono : Sans;
            _scratch.fontSize = Mathf.Max(6, Mathf.RoundToInt(size));
            _scratch.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            // the game's own bold face where it has one, not a thickened regular
            if (bold && GameLook && _gameBold != null) { _scratch.font = _gameBold; _scratch.fontStyle = FontStyle.Normal; }
        }

        /// <summary>
        /// A wrapped label. IMGUI under-measures wrapped text height, cutting off the last line, so the line count
        /// comes from the one-line width and each line gets the font's real height.
        /// </summary>
        /// <summary>The height <see cref="Para"/> gives the same text.</summary>
        public static float ParaHeight(string text, GUIStyle style, float width)
        {
            float inner = Mathf.Max(1f, width - style.padding.horizontal);
            float one = style.CalcSize(new GUIContent(text)).x - style.padding.horizontal;
            int lines = Mathf.Max(1, Mathf.CeilToInt(one * 1.04f / inner));
            float size = style.fontSize > 0 ? style.fontSize : 14;
            return lines * size * 1.42f + style.padding.vertical + 1;
        }

        private static readonly System.Collections.Generic.Dictionary<GUIStyle, GUIStyle> Wrapping = new System.Collections.Generic.Dictionary<GUIStyle, GUIStyle>();

        /// <summary>A paragraph: wraps to <paramref name="width"/> even when the style itself doesn't wrap (a bold name).</summary>
        public static void Para(string text, GUIStyle style, float width)
        {
            if (!style.wordWrap)
            {
                if (!Wrapping.TryGetValue(style, out var w)) Wrapping[style] = w = new GUIStyle(style) { wordWrap = true };
                style = w;
            }
            var c = new GUIContent(text);
            float inner = Mathf.Max(1f, width - style.padding.horizontal);
            float one = style.CalcSize(c).x - style.padding.horizontal;
            int lines = Mathf.Max(1, Mathf.CeilToInt(one * 1.04f / inner));
            float size = style.fontSize > 0 ? style.fontSize : 14;
            GUILayout.Label(c, style, GUILayout.Width(width), GUILayout.Height(lines * size * 1.42f + style.padding.vertical + 1));
        }

        // ---------- textures ----------

        private static void ButtonLike(GUIStyle s, Color normal, Color hover, Color text, int size, bool bold, float height, int padX, Color? border = null)
        {
            s.normal.background = Round(normal, 6, border);
            s.hover.background = Round(hover, 6, border);
            s.active.background = Round(Color.Lerp(hover, Color.black, 0.08f), 6, border);
            s.focused.background = s.normal.background;
            s.onNormal.background = s.onHover.background = s.onActive.background = s.normal.background;
            s.border = new RectOffset(8, 8, 8, 8);
            s.font = Sans;
            s.fontSize = size;
            s.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            s.alignment = TextAnchor.MiddleCenter;
            s.padding = new RectOffset(padX, padX, 0, 0);
            s.margin = new RectOffset(0, 0, 0, 0);
            s.fixedHeight = height;
            s.wordWrap = false;
            s.richText = true;
            Colors(s, text);
        }

        private static void Colors(GUIStyle s, Color c)
        {
            foreach (var st in new[] { s.normal, s.hover, s.active, s.focused, s.onNormal, s.onHover, s.onActive, s.onFocused }) st.textColor = c;
        }

        private static Texture2D NewTex(int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            if (_collect) _owned.Add(t);
            return t;
        }

        public static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private static float RoundedDist(float x, float y, float w, float h, float r)
        {
            float qx = Mathf.Abs(x - w / 2f) - (w / 2f - r);
            float qy = Mathf.Abs(y - h / 2f) - (h / 2f - r);
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        public static Texture2D Round(Color fill, int radius, Color? border)
        {
            int size = radius * 2 + 4;
            var t = NewTex(size, size);
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = RoundedDist(x + 0.5f, y + 0.5f, size, size, radius);
                float a = Mathf.Clamp01(0.5f - d);
                var c = fill;
                if (border.HasValue)
                {
                    float edge = Mathf.Clamp01(1.5f - Mathf.Abs(d + 0.5f) * 1.5f);
                    var b = border.Value;
                    float ba = b.a * edge;
                    float outA = ba + c.a * (1f - ba);
                    c = outA <= 0f ? Color.clear : new Color((b.r * ba + c.r * c.a * (1f - ba)) / outA, (b.g * ba + c.g * c.a * (1f - ba)) / outA, (b.b * ba + c.b * c.a * (1f - ba)) / outA, outA);
                }
                c.a *= a;
                px[y * size + x] = c;
            }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        /// <summary>A white disc (stroke 0) or ring with the given stroke in texture pixels.</summary>
        private static Texture2D Circle(int size, float stroke)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            float r = size / 2f - 1f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f));
                float a = stroke > 0f ? Mathf.Clamp01(stroke / 2f + 0.5f - Mathf.Abs(d - (r - stroke / 2f))) : Mathf.Clamp01(r - d + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            t.SetPixels32(px);
            t.Apply();
            return t;
        }
    }
}
