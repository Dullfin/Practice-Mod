using System.Collections.Generic;
using UnityEngine;

namespace GTWPracticeMod.UI
{
    /// <summary>
    /// Controller buttons, the same on every pad. Binds store buttons in Xbox numbering (Unity's legacy
    /// JoystickButtonN on Windows: A=0, B=1, X=2, Y=3, LB=4, RB=5, Select=6, Start=7, LS=8, RS=9). A PlayStation pad
    /// read without Steam Input numbers its buttons differently (Square=0, Cross=1, Circle=2, ...), so each pad is
    /// read on its own and its buttons are translated: Cross is A, Circle is B, Create/Share is Select, and so on.
    /// L2, R2, the touchpad and the PS button have no Xbox button, so they get numbers an Xbox pad never sends (16-19).
    /// With Steam Input on, a PlayStation pad shows up as an Xbox pad and needs nothing.
    ///
    /// Buttons are read two ways: through Rewired, the game's own input library, which sees every pad the game sees
    /// (Steam Input's virtual pad included, which Unity's legacy input can miss), with each button found by its name;
    /// and through Unity's legacy input as a fallback.
    /// </summary>
    internal static class Pad
    {
        public const int Slots = 8, Buttons = 20;

        // logical (Xbox numbering) -> a PlayStation pad's raw button; -1 = none
        private static readonly int[] PsRaw = { 1, 2, 0, 3, 4, 5, 8, 9, 10, 11, -1, -1, -1, -1, -1, -1, 6, 7, 13, 12 };
        // a PlayStation pad's raw button -> logical
        private static readonly int[] PsLogical = { 2, 0, 1, 3, 4, 5, 16, 17, 6, 7, 8, 9, 19, 18, -1, -1, -1, -1, -1, -1 };

        private static readonly bool[] _ps = new bool[Slots];
        private static readonly bool[] _connected = new bool[Slots];
        private static float _checkedAt = -10f;
        private static string _lastNames;

        /// <summary>A PlayStation pad is connected without Steam Input (for button names).</summary>
        public static bool PlayStation { get { Refresh(); return _anyPs; } }
        private static bool _anyPs;

        private static void Refresh()
        {
            if (Time.unscaledTime - _checkedAt < 1f) return;
            _checkedAt = Time.unscaledTime;
            string[] names;
            try { names = Input.GetJoystickNames(); } catch { names = new string[0]; }
            bool any = false;
            string seen = string.Join(" | ", names);
            if (seen != _lastNames) { _lastNames = seen; Plugin.Log.LogInfo("Controllers: " + (seen.Trim(' ', '|').Length == 0 ? "none" : seen)); }
            for (int j = 0; j < Slots; j++)
            {
                string n = j < names.Length ? names[j] ?? "" : "";
                _connected[j] = n.Length > 0;
                _ps[j] = IsPlayStationName(n);
                any |= _ps[j];
            }
            RefreshRewired(ref any);
            _anyPs = any;
        }

        // ---------- Rewired ----------

        private class RwPad { public Rewired.Joystick J; public readonly List<int>[] Ids = new List<int>[Buttons]; public readonly List<int> Sticks = new List<int>(); public int LX = -1, LY = -1, LT = -1, RT = -1, Up = -1, Down = -1, Left = -1, Right = -1; }
        private static readonly List<RwPad> _rw = new List<RwPad>();
        private static string _rwSig;

        private static void RefreshRewired(ref bool anyPs)
        {
            try
            {
                if (!Rewired.ReInput.isReady) { _rw.Clear(); _rwSig = null; return; }
                var js = Rewired.ReInput.controllers.Joysticks;
                string sig = "";
                foreach (var j in js) sig += j.id + ":" + j.name + ";";
                foreach (var j in js) if (IsPlayStationName(j.name ?? "")) anyPs = true;
                if (sig == _rwSig) return;
                _rwSig = sig;
                _rw.Clear();
                foreach (var j in js)
                {
                    var p = new RwPad { J = j };
                    var names = new List<string>();
                    foreach (var e in j.AxisElementIdentifiers)
                    {
                        string an = (e.name ?? "").ToLowerInvariant();
                        if (an.Contains("stick")) p.Sticks.Add(e.id);
                        if (an == "left stick x") p.LX = e.id;
                        if (an == "left stick y") p.LY = e.id;
                        if (an == "left trigger" || an == "l2") p.LT = e.id;
                        if (an == "right trigger" || an == "r2") p.RT = e.id;
                    }
                    foreach (var e in j.ButtonElementIdentifiers)
                    {
                        string dn = (e.name ?? "").ToLowerInvariant().Replace("-", "").Replace(" ", "");
                        if (dn.Contains("dpad"))
                        {
                            if (dn.EndsWith("up")) p.Up = e.id; else if (dn.EndsWith("down")) p.Down = e.id;
                            else if (dn.EndsWith("left")) p.Left = e.id; else if (dn.EndsWith("right")) p.Right = e.id;
                        }
                        int l = FromName(e.name);
                        names.Add(e.name + (l >= 0 ? "=" + l : ""));
                        if (l < 0) continue;
                        (p.Ids[l] ?? (p.Ids[l] = new List<int>())).Add(e.id);
                    }
                    _rw.Add(p);
                    Plugin.Log.LogInfo($"Controller (Rewired) {j.name}: {string.Join(", ", names)}");
                }
                if (js.Count == 0) Plugin.Log.LogInfo("Controllers (Rewired): none");
            }
            catch (System.Exception e) { _rw.Clear(); if (_rwSig != "error") { _rwSig = "error"; Plugin.Log.LogWarning("Rewired pad read off: " + e.Message); } }
        }

        /// <summary>A button's logical number from its Rewired name (Xbox or PlayStation wording), or -1.</summary>
        internal static int FromName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return -1;
            string s = raw.ToLowerInvariant().Replace(" button", "").Replace("button ", "").Trim();
            string d = s.Replace("-", "").Replace(" ", "");
            if (d.Contains("dpad"))
                return d.EndsWith("up") ? DUp : d.EndsWith("down") ? DDown : d.EndsWith("left") ? DLeft : d.EndsWith("right") ? DRight : -1;
            switch (s)
            {
                case "a": case "cross": return A;
                case "b": case "circle": return B;
                case "x": case "square": return X;
                case "y": case "triangle": return Y;
                case "lb": case "l1": case "left shoulder": case "left bumper": return LB;
                case "rb": case "r1": case "right shoulder": case "right bumper": return RB;
                case "back": case "view": case "select": case "create": case "share": return Select;
                case "start": case "menu": case "options": return Start;
                case "l3": case "ls": case "left stick": case "left thumbstick": return 8;
                case "r3": case "rs": case "right stick": case "right thumbstick": return 9;
                case "l2": case "lt": case "left trigger": return 16;
                case "r2": case "rt": case "right trigger": return 17;
                case "touchpad": case "touch pad": return 18;
                case "ps": case "guide": case "home": case "system": case "xbox": return 19;
            }
            if (s.Contains("left stick") || s.Contains("left thumb")) return 8;
            if (s.Contains("right stick") || s.Contains("right thumb")) return 9;
            if (s.Contains("left shoulder") || s.Contains("left bumper")) return LB;
            if (s.Contains("right shoulder") || s.Contains("right bumper")) return RB;
            if (s.Contains("left trigger")) return 16;
            if (s.Contains("right trigger")) return 17;
            if (s.Contains("touchpad")) return 18;
            return -1;
        }

        /// <summary>A trigger counts as a button once it's past half way (on an Xbox pad, and on PlayStation ones through Steam Input, they're axes).</summary>
        private static bool Trigger(RwPad p, int id, bool down)
        {
            if (id < 0) return false;
            bool now = p.J.GetAxisById(id) > 0.5f;
            return down ? now && p.J.GetAxisPrevById(id) <= 0.5f : now;
        }

        private static bool RewiredAny(int logical, bool down)
        {
            if (logical < 0 || logical >= Buttons) return false;
            try
            {
                foreach (var p in _rw)
                {
                    if (logical == L2 && Trigger(p, p.LT, down)) return true;
                    if (logical == R2 && Trigger(p, p.RT, down)) return true;
                    var ids = p.Ids[logical];
                    if (ids == null) continue;
                    foreach (var id in ids)
                        if (down ? p.J.GetButtonDownById(id) : p.J.GetButtonById(id)) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>True while a pad's stick is pushed or its d-pad held: real pad use, not the mouse or WASD, which feed the game's UI axes too.</summary>
        public static bool Steering
        {
            get
            {
                Refresh();
                try
                {
                    foreach (var p in _rw)
                    {
                        foreach (var id in p.Sticks) if (Mathf.Abs(p.J.GetAxisById(id)) > 0.4f) return true;
                        if (DPad(p) != Vector2Int.zero) return true;
                    }
                }
                catch { }
                return false;
            }
        }

        /// <summary>The left stick of the first pad that's pushed, x right, y up.</summary>
        public static Vector2 Stick()
        {
            Refresh();
            try
            {
                foreach (var p in _rw)
                {
                    var v = new Vector2(p.LX >= 0 ? p.J.GetAxisById(p.LX) : 0f, p.LY >= 0 ? p.J.GetAxisById(p.LY) : 0f);
                    if (v.sqrMagnitude > 0.04f) return v;
                }
            }
            catch { }
            return Vector2.zero;
        }

        /// <summary>Whether Rewired reports any pad (else the menu falls back to the game's UI axes alone).</summary>
        public static bool HasRewiredPad { get { Refresh(); return _rw.Count > 0; } }

        /// <summary>D-pad direction held on any pad, x right, y up.</summary>
        public static Vector2Int DPadHeld()
        {
            Refresh();
            try { foreach (var p in _rw) { var d = DPad(p); if (d != Vector2Int.zero) return d; } } catch { }
            return Vector2Int.zero;
        }

        private static Vector2Int DPad(RwPad p)
        {
            int x = (p.Right >= 0 && p.J.GetButtonById(p.Right) ? 1 : 0) - (p.Left >= 0 && p.J.GetButtonById(p.Left) ? 1 : 0);
            int y = (p.Up >= 0 && p.J.GetButtonById(p.Up) ? 1 : 0) - (p.Down >= 0 && p.J.GetButtonById(p.Down) ? 1 : 0);
            return new Vector2Int(x, y);
        }

        private static int RewiredAnyDown()
        {
            try
            {
                foreach (var p in _rw)
                {
                    if (Trigger(p, p.LT, true)) return L2;
                    if (Trigger(p, p.RT, true)) return R2;
                    for (int l = 0; l < Buttons; l++)
                    {
                        var ids = p.Ids[l];
                        if (ids == null) continue;
                        foreach (var id in ids) if (p.J.GetButtonDownById(id)) return l;
                    }
                }
            }
            catch { }
            return -1;
        }

        private static bool IsPlayStationName(string n)
        {
            n = n.ToLowerInvariant();
            if (n.Contains("xbox") || n.Contains("xinput")) return false;
            return n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("wireless controller") ||
                   n.Contains("ps5") || n.Contains("ps4") || n.Contains("playstation") || n.Contains("sony");
        }

        public static bool IsPad(KeyCode k) => k >= KeyCode.JoystickButton0 && k <= KeyCode.Joystick8Button19;

        /// <summary>The logical button number of a stored pad key (JoystickButtonN or JoystickMButtonN).</summary>
        public static int Logical(KeyCode k) => ((int)k - (int)KeyCode.JoystickButton0) % Buttons;

        public static KeyCode Key(int logical) => KeyCode.JoystickButton0 + logical;

        private static KeyCode Raw(int slot, int raw) => KeyCode.Joystick1Button0 + slot * Buttons + raw;

        /// <summary>The raw button on pad <paramref name="slot"/> that means <paramref name="logical"/>, or -1.</summary>
        private static int RawFor(int slot, int logical)
        {
            if (logical < 0 || logical >= Buttons) return -1;
            return _ps[slot] ? PsRaw[logical] : logical;
        }

        private static bool Any(int logical, bool down)
        {
            Refresh();
            if (RewiredAny(logical, down)) return true;
            bool seen = false;
            for (int j = 0; j < Slots; j++)
            {
                if (!_connected[j]) continue;
                seen = true;
                int r = RawFor(j, logical);
                if (r < 0) continue;
                if (down ? Input.GetKeyDown(Raw(j, r)) : Input.GetKey(Raw(j, r))) return true;
            }
            // no names reported (it happens on some setups): fall back to the plain numbering
            if (!seen && logical < Buttons)
            {
                var k = Key(logical);
                return down ? Input.GetKeyDown(k) : Input.GetKey(k);
            }
            return false;
        }

        public static bool Down(KeyCode k) => IsPad(k) ? Any(Logical(k), true) : Input.GetKeyDown(k);
        public static bool Held(KeyCode k) => IsPad(k) ? Any(Logical(k), false) : Input.GetKey(k);

        public static bool Down(int logical) => Any(logical, true);

        /// <summary>The first pad button pressed this frame, in logical numbering, or -1.</summary>
        public static int AnyDown()
        {
            Refresh();
            int rl = RewiredAnyDown();
            if (rl >= 0) return rl;
            for (int j = 0; j < Slots; j++)
                for (int r = 0; r < Buttons; r++)
                    if (Input.GetKeyDown(Raw(j, r)))
                    {
                        int l = _ps[j] ? PsLogical[r] : r;
                        if (l >= 0) return l;
                    }
            return -1;
        }

        /// <summary>A pad button's name: PlayStation names while a PlayStation pad is connected, else Xbox.</summary>
        public static string Name(KeyCode k)
        {
            Refresh();
            int n = Logical(k);
            string[] xbox = { "A", "B", "X", "Y", "LB", "RB", "Select", "Start", "LS click", "RS click" };
            string[] ps = { "Cross", "Circle", "Square", "Triangle", "L1", "R1", "Create", "Options", "L3", "R3" };
            if (n >= DUp && n <= DRight) return new[] { "D-pad up", "D-pad down", "D-pad left", "D-pad right" }[n - DUp];
            if (n >= 16 && n <= 19) return PlayStation ? new[] { "L2", "R2", "Touchpad", "PS button" }[n - 16] : new[] { "LT", "RT", "Touchpad", "Guide" }[n - 16];
            var names = PlayStation ? ps : xbox;
            return n < names.Length ? names[n] : "Pad " + n;
        }

        // the buttons the menu and layout editor use, by role
        public const int A = 0, B = 1, X = 2, Y = 3, LB = 4, RB = 5, Select = 6, Start = 7;
        // read through Rewired only: an Xbox pad's d-pad and triggers aren't buttons in Unity's legacy numbering
        public const int DUp = 10, DDown = 11, DLeft = 12, DRight = 13, L2 = 16, R2 = 17;
    }
}
