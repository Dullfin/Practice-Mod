using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace GTWPracticeMod.UI
{
    /// <summary>
    /// A key or button, or a chord of them (Ctrl + PageDown, Select + X). Read through Unity's legacy input,
    /// the same way the Practice Mod and FPS Limit Mod read theirs, so binds mean the same thing in all three.
    /// The last key is the trigger; the others must be held.
    /// </summary>
    public class Bind
    {
        public List<KeyCode> Keys = new List<KeyCode>();

        public static Bind Of(params KeyCode[] keys) => new Bind { Keys = keys.ToList() };

        [Newtonsoft.Json.JsonIgnore] public bool Empty => Keys == null || Keys.Count == 0;
        [Newtonsoft.Json.JsonIgnore] public KeyCode Trigger => Empty ? KeyCode.None : Keys[Keys.Count - 1];

        /// <summary>Keys that turn a plain bind into a different chord: a bind only fires if none it doesn't list are held.</summary>
        private static readonly KeyCode[] Modifiers =
        {
            KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftAlt, KeyCode.RightAlt,
            KeyCode.JoystickButton6,
        };

        public bool Pressed()
        {
            if (Empty || !Pad.Down(Trigger)) return false;
            for (int i = 0; i < Keys.Count - 1; i++) if (!HeldEither(Keys[i])) return false;
            foreach (var m in Modifiers)
                if (Pad.Held(m) && !Keys.Any(k => Same(k, m))) return false;
            return true;
        }

        public bool Held()
        {
            if (Empty) return false;
            foreach (var k in Keys) if (!HeldEither(k)) return false;
            return true;
        }

        private static bool Same(KeyCode a, KeyCode b) => a == b || Twin(a) == b;
        private static bool HeldEither(KeyCode k) => Pad.Held(k) || (Twin(k) != KeyCode.None && Input.GetKey(Twin(k)));
        private static KeyCode Twin(KeyCode k) =>
            k == KeyCode.LeftControl ? KeyCode.RightControl : k == KeyCode.RightControl ? KeyCode.LeftControl :
            k == KeyCode.LeftShift ? KeyCode.RightShift : k == KeyCode.RightShift ? KeyCode.LeftShift :
            k == KeyCode.LeftAlt ? KeyCode.RightAlt : k == KeyCode.RightAlt ? KeyCode.LeftAlt : KeyCode.None;

        public override string ToString() => Empty ? "Unbound" : string.Join(" + ", Keys.Select(Name));

        public bool SameAs(Bind o) => o != null && !Empty && !o.Empty && Keys.Count == o.Keys.Count && Keys.Zip(o.Keys, Same).All(x => x);

        public static bool IsPad(KeyCode k) => GTWPracticeMod.UI.Pad.IsPad(k);

        /// <summary>Pad buttons by the connected pad's names (Xbox or PlayStation), keys by a short name.</summary>
        public static string Name(KeyCode k)
        {
            if (IsPad(k)) return GTWPracticeMod.UI.Pad.Name(k);
            switch (k)
            {
                case KeyCode.LeftControl: case KeyCode.RightControl: return "Ctrl";
                case KeyCode.LeftShift: case KeyCode.RightShift: return "Shift";
                case KeyCode.LeftAlt: case KeyCode.RightAlt: return "Alt";
                case KeyCode.PageDown: return "PgDn";
                case KeyCode.BackQuote: return "` (tilde key)";
                case KeyCode.PageUp: return "PgUp";
                case KeyCode.Alpha0: case KeyCode.Alpha1: case KeyCode.Alpha2: case KeyCode.Alpha3: case KeyCode.Alpha4:
                case KeyCode.Alpha5: case KeyCode.Alpha6: case KeyCode.Alpha7: case KeyCode.Alpha8: case KeyCode.Alpha9:
                    return ((int)k - (int)KeyCode.Alpha0).ToString();
                default: return k.ToString();
            }
        }
    }

    /// <summary>
    /// Listens for a new bind: hold any modifiers / Select, then press the key or button. Delete clears the bind.
    /// A pad rebind takes any button, B included; Escape cancels it, and after 6 seconds it gives up.
    /// </summary>
    internal static class Capture
    {
        public static Action<Bind> Done;
        public static bool Pad;
        public static bool Active => Done != null;
        public static float Until;
        private static int _startFrame;
        private static bool _selectAlone; // Select went down and nothing else was pressed with it yet

        private static readonly KeyCode[] HoldOnly =
        {
            KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftAlt, KeyCode.RightAlt, KeyCode.JoystickButton6,
        };

        public static void Start(bool pad, Action<Bind> done)
        {
            Done = done;
            Pad = pad;
            Until = Time.unscaledTime + 6f;
            _startFrame = Time.frameCount;
            _selectAlone = false;
        }

        public static void Cancel() => Done = null;

        public static void Update()
        {
            if (!Active || Time.frameCount <= _startFrame + 1) return;
            if (Time.unscaledTime > Until) { Cancel(); return; }
            // B (Circle) is a bind like any other button; a pad rebind ends by itself after 6 s, or with Esc
            if (Pad && Input.GetKeyDown(KeyCode.Escape)) { Cancel(); return; }
            if (Input.GetKeyDown(KeyCode.Delete)) { Finish(new Bind()); return; } // clears a key or a pad bind

            if (Pad)
            {
                // read per pad and translated, so a PlayStation pad's Cross is stored as A, Create as Select, ...
                // Select on its own is a bind too (the menu's "hold Select"): it counts once it's let go with nothing pressed
                if (GTWPracticeMod.UI.Pad.Down(GTWPracticeMod.UI.Pad.Select)) _selectAlone = true;
                int l = GTWPracticeMod.UI.Pad.AnyDown();
                if (l == GTWPracticeMod.UI.Pad.Select) l = -1;
                if (l < 0)
                {
                    if (_selectAlone && !GTWPracticeMod.UI.Pad.Held(KeyCode.JoystickButton6)) Finish(Bind.Of(KeyCode.JoystickButton6));
                    return;
                }
                _selectAlone = false;
                var pb = new Bind();
                if (GTWPracticeMod.UI.Pad.Held(KeyCode.JoystickButton6)) pb.Keys.Add(KeyCode.JoystickButton6);
                pb.Keys.Add(GTWPracticeMod.UI.Pad.Key(l));
                Finish(pb);
                return;
            }
            foreach (KeyCode k in AllKeys)
            {
                if (!Input.GetKeyDown(k) || HoldOnly.Contains(k)) continue;
                if (Bind.IsPad(k)) continue;
                var b = new Bind();
                foreach (var h in HoldOnly) if (Input.GetKey(h) && !Bind.IsPad(h)) b.Keys.Add(h);
                b.Keys.Add(k);
                Finish(b);
                return;
            }
        }

        private static void Finish(Bind b)
        {
            var d = Done;
            Done = null;
            d?.Invoke(b);
        }

        private static readonly KeyCode[] AllKeys = ((KeyCode[])Enum.GetValues(typeof(KeyCode)))
            .Where(k => k != KeyCode.None && k != KeyCode.Escape && k != KeyCode.Delete && !(k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6)).Distinct().ToArray();
    }

}
