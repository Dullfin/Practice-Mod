using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GTWPracticeMod.UI;
using HarmonyLib;
using Isto.GTW.Inputs;
using Isto.GTW.Player;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>
    /// Climbing metronome (from GTW Climb Helper): an approaching ring for grab-tap climbing.
    ///
    /// The game's rules it follows:
    ///  • letting go of a grab gives 0.25 s of "high friction mode": doubled stick tilt (50°) that also applies on
    ///    the ground/wall, and the highest friction. That's what pushes you up a wall;
    ///  • a new grab is only possible once the grab cooldown has run out. It's set to 0.25 s when a grab starts and
    ///    only counts down while you're NOT grabbing, so the next grab is possible 0.25 s after you let go;
    ///  • a grab needs a surface (or one touched in the last 0.05 s);
    ///  • holding a grab holds you in place, so the shortest tap is best.
    /// So the beat is: let go → the ring shrinks over 0.25 s → have grab held as it meets the circle (pressing a
    /// little early is fine: the grab waits for the cooldown) → let go one frame later. Each grab is scored on how
    /// late it started after the beat and how long it stayed on. The ring is driven by the game's own cooldown, so
    /// it stays right at any frame rate or game speed.
    /// </summary>
    internal static class ClimbHelper
    {
        private static readonly AccessTools.FieldRef<PlayerController, float> Cooldown =
            AccessTools.FieldRefAccess<PlayerController, float>("_grabCooldownTimeLeft");
        private static readonly AccessTools.FieldRef<PlayerController, float> HighFriction =
            AccessTools.FieldRefAccess<PlayerController, float>("_highFrictionModeTime");
        private const float CooldownLength = 0.25f, BoostLength = 0.25f, Grace = 0.05f;

        private static readonly Color Ready = new Color(0.35f, 1f, 0.5f);
        private static readonly Color Waiting = new Color(1f, 0.74f, 0.25f);
        private static readonly Color Bad = new Color(1f, 0.35f, 0.3f);
        private static readonly Color Dim = new Color(0.6f, 0.64f, 0.7f);

        private static bool _hasPlayer, _grabbing, _button, _canTouch, _wasGrabbing, _wasButton, _wasReady;
        private static float _cooldown, _boost, _floorAngle;
        private static float _releaseTime = -99f, _readyTime = -99f, _grabStart = -99f, _lastActivity = -99f;
        private static bool _grabbedSincePress;
        private static float _startLate = -1f;  // seconds the current grab started after the beat (-1 = not a beat)
        private static float _uptime;           // share of recent time with the climb boost on
        private static bool _lastReleaseBoosted = true;

        private static string _verdict = "";
        private static Color _verdictColor = Color.white;
        private static float _verdictTime = -99f;
        private static int _streak;
        private static readonly Queue<Vector2> Recent = new Queue<Vector2>(); // (start after the beat, time held) in ms

        private static Texture2D _ring, _disc;
        private static Material _lineMat;

        public static void Toggle()
        {
            var s = Store.Settings;
            s.ClimbHelper = !s.ClimbHelper;
            Store.Mark();
            Toast.Show(s.ClimbHelper ? "Climb helper on" : "Climb helper off");
        }

        /// <summary>LateUpdate, after the player's own Update.</summary>
        public static void LateUpdate()
        {
            var p = GameHooks.Player;
            _hasPlayer = p != null && p.Rigidbody != null && p.PlayerCollisionHandler != null;
            if (!_hasPlayer || !Store.Settings.ClimbHelper) { _wasGrabbing = _wasButton = false; return; }

            float now = Time.time; // game time: matches the game at any speed, stands still while paused
            var ch = p.PlayerCollisionHandler;
            _grabbing = p.IsGrabLinkActive;
            _cooldown = Cooldown(p);
            _boost = HighFriction(p);
            _floorAngle = ch.IsGrounded ? ch.FloorAngle : 0f;
            _canTouch = ch.IsGrounded || ch.PreviousGroundHitData.time < Grace;
            var c = p.InputControls;
            GameHooks.Bypass = true;
            try { _button = c != null && c.GetButton(GTWUserActions.GRAB); }
            finally { GameHooks.Bypass = false; }
            if (GameHooks.BlockGameInput) _button = false;

            bool ready = !_grabbing && _cooldown <= 0f;
            float frame = Mathf.Max(1f / 120f, Time.deltaTime);

            if (ready && !_wasReady && !_grabbing) _readyTime = now; // the cooldown just ran out: the beat

            if (!_wasGrabbing && _grabbing)
            {
                _grabStart = now;
                _grabbedSincePress = true;
                _startLate = _releaseTime > 0f && now - _releaseTime < 1.5f ? Mathf.Max(0f, now - _readyTime) : -1f;
            }

            if (_wasGrabbing && !_grabbing)
            {
                float held = now - _grabStart;
                if (_startLate >= 0f) Score(_startLate * 1000f, held * 1000f, frame * 1000f);
                _releaseTime = now;
                _lastReleaseBoosted = _boost > 0f;
            }

            if (_button && !_wasButton)
            {
                _grabbedSincePress = false;
                if (!_canTouch && !_grabbing) Verdict("No surface to grab", Bad, false);
            }
            if (!_button && _wasButton && !_grabbedSincePress && !_grabbing && !ready && now - _releaseTime < 1.5f)
                Verdict("Too early: keep holding until the ring meets the circle", Bad, true);

            _uptime = Mathf.Lerp(_uptime, _boost > 0f ? 1f : 0f, Mathf.Clamp01(Time.deltaTime));

            if (_grabbing || _button || _boost > 0f || (_canTouch && _floorAngle > 30f)) _lastActivity = now;
            _wasGrabbing = _grabbing;
            _wasButton = _button;
            _wasReady = ready;
        }

        private static void Score(float late, float held, float frameMs)
        {
            Recent.Enqueue(new Vector2(late, held));
            while (Recent.Count > 10) Recent.Dequeue();
            bool onTime = late <= frameMs * 1.01f, quick = held <= frameMs * 2.01f;
            if (onTime && quick) { _streak++; Verdict($"Perfect ({held:0} ms grab)", Ready, false); }
            else
            {
                _streak = 0;
                string t = onTime ? "On the beat" : $"Late {late:0} ms";
                t += quick ? "" : $" · held {held:0} ms: let go sooner";
                Verdict(t, !onTime && late > 80f || held > 100f ? Bad : Waiting, false);
            }
        }

        private static void Verdict(string text, Color color, bool breakStreak)
        {
            _verdict = text;
            _verdictColor = color;
            _verdictTime = Time.unscaledTime;
            if (breakStreak) _streak = 0;
        }

        // When the TAS plugin is exporting a clean video, stay hidden like its own overlays.
        private static FieldInfo _tasHide;
        private static bool _tasLooked;
        private static bool TasHidesOverlays()
        {
            if (!_tasLooked)
            {
                _tasLooked = true;
                var t = System.AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("GTWTas.Tas", false)).FirstOrDefault(x => x != null);
                _tasHide = t?.GetField("HideOverlays", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            }
            return _tasHide != null && _tasHide.GetValue(null) is bool b && b;
        }

        public static void Draw()
        {
            var s = Store.Settings;
            if (!s.ClimbHelper || !_hasPlayer || Event.current.type != EventType.Repaint || TasHidesOverlays()) return;
            float idle = Time.time - _lastActivity;
            float alpha = s.ClimbOnlyWhenClimbing ? Mathf.Clamp01(1f - (idle - 1f) / 0.5f) : 1f;
            if (alpha <= 0f) return;
            if (_ring == null) _ring = Circle(256, true);
            if (_disc == null) _disc = Circle(128, false);
            float u = Mathf.Max(0.3f, Screen.height / 1080f * Mathf.Clamp(s.ClimbScale, 0.25f, 4f));
            var c = new Vector2(Screen.width * Mathf.Clamp01(s.ClimbX), Screen.height * Mathf.Clamp01(s.ClimbY));
            var old = GUI.color;
            try { DrawAt(c, u, alpha); }
            finally { GUI.color = old; }
        }

        private static void DrawAt(Vector2 c, float u, float alpha)
        {
            float target = 44f * u; // radius of the hit circle
            bool ready = !_grabbing && _cooldown <= 0f;

            // hit circle: green when a grab would fire now, amber while waiting, grey with nothing to grab
            Color circle = !_canTouch && !_grabbing ? Dim : ready ? Ready : Waiting;
            DrawCircle(_disc, c, target, new Color(0f, 0f, 0f, 0.35f * alpha));
            DrawCircle(_ring, c, target, Fade(circle, alpha));

            if (_grabbing)
            {
                float held = Time.time - _grabStart;
                bool tooLong = held > Mathf.Max(0.034f, Time.deltaTime * 2.01f);
                DrawCircle(_disc, c, target * 0.82f, Fade(tooLong ? Bad : Ready, 0.55f * alpha));
                Label(c, tooLong ? "LET GO" : "", 20f * u, true, alpha);
            }
            else if (_cooldown > 0f && Time.time - _releaseTime < 1.5f)
            {
                // the approaching ring shrinks from 3x to the circle as the cooldown runs out, at the circle's line width
                float f = Mathf.Clamp01(_cooldown / CooldownLength);
                DrawLineRing(c, target * RingMid * (1f + 2f * f), target * RingWidth, Fade(Color.white, (0.35f + 0.65f * (1f - f)) * alpha));
            }
            else if (ready && Time.time - _releaseTime < 1.5f)
            {
                float late = Time.time - _readyTime;
                float pulse = 1f + 0.08f * Mathf.Sin(late * 40f);
                DrawCircle(_ring, c, target * pulse, Fade(late > 0.08f ? Bad : Ready, alpha));
                Label(c, "TAP", 20f * u, true, alpha);
            }
            else if (ready && _canTouch) Label(c, "TAP", 20f * u, true, alpha * 0.8f);

            // climb boost bar (high friction mode left)
            float bw = target * 2.6f, bh = 7f * u;
            var bar = new Rect(c.x - bw / 2f, c.y + target + 14f * u, bw, bh);
            Theme.Fill(bar, new Color(0f, 0f, 0f, 0.5f * alpha));
            float b = Mathf.Clamp01(_boost / BoostLength);
            if (b > 0f) Theme.Fill(new Rect(bar.x, bar.y, bar.width * b, bar.height), Fade(Ready, alpha));
            Label(new Vector2(c.x, bar.yMax + 11f * u),
                b > 0f ? "climb boost" : !_lastReleaseBoosted && Time.time - _releaseTime < 1.5f ? "no boost on this surface" : "",
                14f * u, false, alpha * 0.7f);

            float age = Time.unscaledTime - _verdictTime;
            if (age < 1.2f && _verdict.Length > 0)
                Label(new Vector2(c.x, c.y - target - 22f * u), _verdict, 20f * u, true, alpha * Mathf.Clamp01(1.6f - age), _verdictColor);
            string info = $"boost {_uptime * 100f:0}% of the time";
            if (Recent.Count > 0)
            {
                float late = 0f, held = 0f;
                foreach (var e in Recent) { late += e.x; held += e.y; }
                info += $" · late {late / Recent.Count:0} ms · grab {held / Recent.Count:0} ms" + (_streak > 1 ? $" · streak {_streak}" : "");
            }
            Label(new Vector2(c.x, bar.yMax + 30f * u), info, 14f * u, false, alpha * 0.7f);
        }

        // where the ring texture's line sits, as a share of the drawn radius (size 256, line centre 127 - 11.52 of 128)
        private const float RingMid = (127f - 256f * 0.045f) / 128f, RingWidth = (2f * 256f * 0.045f - 1f) / 128f;

        /// <summary>A ring of fixed line width, drawn with GL during OnGUI's repaint.</summary>
        private static void DrawLineRing(Vector2 c, float mid, float width, Color col)
        {
            if (_lineMat == null)
            {
                _lineMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                _lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                _lineMat.SetInt("_ZWrite", 0);
                _lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            float inner = Mathf.Max(0f, mid - width / 2f), outer = mid + width / 2f;
            const float aa = 1f;
            var clear = new Color(col.r, col.g, col.b, 0f);
            int n = Mathf.Clamp(Mathf.CeilToInt(outer * 0.8f), 48, 256);
            _lineMat.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, Screen.width, Screen.height, 0f);
            GL.Begin(GL.QUADS);
            for (int i = 0; i < n; i++)
            {
                float a0 = i * 2f * Mathf.PI / n, a1 = (i + 1) * 2f * Mathf.PI / n;
                var d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
                var d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
                Band(c, d0, d1, inner - aa, inner, clear, col);
                Band(c, d0, d1, inner, outer, col, col);
                Band(c, d0, d1, outer, outer + aa, col, clear);
            }
            GL.End();
            GL.PopMatrix();
        }

        private static void Band(Vector2 c, Vector2 d0, Vector2 d1, float r0, float r1, Color c0, Color c1)
        {
            r0 = Mathf.Max(0f, r0);
            GL.Color(c0); GL.Vertex3(c.x + d0.x * r0, c.y + d0.y * r0, 0f);
            GL.Color(c1); GL.Vertex3(c.x + d0.x * r1, c.y + d0.y * r1, 0f);
            GL.Color(c1); GL.Vertex3(c.x + d1.x * r1, c.y + d1.y * r1, 0f);
            GL.Color(c0); GL.Vertex3(c.x + d1.x * r0, c.y + d1.y * r0, 0f);
        }

        private static Texture2D Circle(int size, bool ring)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            float r = size / 2f - 1f, thick = size * 0.045f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f));
                float a = ring ? Mathf.Clamp01(thick - Mathf.Abs(d - (r - thick))) : Mathf.Clamp01(r - d);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            t.SetPixels32(px);
            t.Apply();
            return t;
        }

        private static Color Fade(Color col, float a) => new Color(col.r, col.g, col.b, col.a * a);

        private static void DrawCircle(Texture2D tex, Vector2 c, float r, Color col) => Theme.Tex(new Rect(c.x - r, c.y - r, r * 2f, r * 2f), tex, col);

        private static void Label(Vector2 at, string text, float size, bool bold, float alpha, Color? color = null)
        {
            if (string.IsNullOrEmpty(text)) return;
            var r = new Rect(at.x - 300f, at.y - 20f, 600f, 40f);
            Theme.Write(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), text, new Color(0f, 0f, 0f, 0.8f * alpha), size, TextAnchor.MiddleCenter, bold);
            Theme.Write(r, text, Fade(color ?? Color.white, alpha), size, TextAnchor.MiddleCenter, bold);
        }
    }
}
