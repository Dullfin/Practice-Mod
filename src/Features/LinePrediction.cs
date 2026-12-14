using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Isto.GTW.LevelFeatures;
using UnityEngine;
using GamePlayer = Isto.GTW.Player.PlayerController;

namespace GTWPracticeMod
{
    /// <summary>
    /// Predicted flight lines, drawn in the world (from GTW TAS Tools' launch overlay):
    ///  • yellow: while holding a launcher, where its launch at the end of the swing sends you
    ///    (the game uses your facing direction × the launcher's launchVelocity, or its launch direction if you're behind it);
    ///  • orange: while grabbing anything that moves you, where you'd fly if you let go this frame
    ///    (on sticky surfaces the game gives you the grab's averaged speed, otherwise your current speed);
    ///  • light blue: in the air, your current path.
    /// Lines use the game's gravity and air drag with no stick input, and stop where they hit something.
    /// </summary>
    internal static class LinePrediction
    {
        private static readonly AccessTools.FieldRef<GamePlayer, Vector3> LastGrabVelocity =
            AccessTools.FieldRefAccess<GamePlayer, Vector3>("_lastGrabVelocity");

        private static readonly int ProbeMask = ~((1 << 8) | (1 << 9) | (1 << 10) | (1 << 11) | (1 << 12));
        private static readonly Color Planned = new Color(1f, 0.9f, 0.2f);
        private static readonly Color Release = new Color(1f, 0.55f, 0.15f);
        private static readonly Color Flight = new Color(0.45f, 0.85f, 1f);

        private static MovingObject[] _launchers = new MovingObject[0];
        private static float _nextScan;
        private static readonly List<Vector3> Points = new List<Vector3>();

        public static void Toggle()
        {
            var s = Store.Settings;
            s.LinePrediction = !s.LinePrediction;
            Store.Mark();
            Toast.Show(s.LinePrediction ? "Line prediction on" : "Line prediction off");
        }

        public static void Update()
        {
            if (!Store.Settings.LinePrediction || Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + 2f;
            _launchers = Object.FindObjectsByType<MovingObject>(FindObjectsSortMode.None);
        }

        private static MovingObject LauncherHeld(GamePlayer p)
        {
            var rb = p.GrabLinkParentRigidbody;
            if (rb == null) return null;
            foreach (var m in _launchers)
                if (m != null && m.objectToMove != null && (m.objectToMove == rb || rb.transform.IsChildOf(m.objectToMove.transform)))
                    return m;
            return null;
        }

        // GTW TAS Tools draws the same lines: stay out of its way while its overlay is up, and hide for its clean video export
        private static FieldInfo _tasHide, _tasOverlay, _tasVisible;
        private static bool _tasLooked;
        private static bool TasDrawsOrHides()
        {
            if (!_tasLooked)
            {
                _tasLooked = true;
                var t = System.AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("GTWTas.Tas", false)).FirstOrDefault(x => x != null);
                const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                _tasHide = t?.GetField("HideOverlays", Any);
                _tasOverlay = t?.GetField("Overlay", Any);
                _tasVisible = _tasOverlay?.FieldType.GetField("Visible", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
            try
            {
                if (_tasHide != null && _tasHide.GetValue(null) is bool hide && hide) return true;
                var overlay = _tasOverlay?.GetValue(null) as Behaviour;
                return overlay != null && overlay.isActiveAndEnabled && _tasVisible != null && _tasVisible.GetValue(overlay) is bool v && v;
            }
            catch { return false; }
        }

        /// <summary>From OnGUI, with the screen's own coordinates.</summary>
        public static void Draw()
        {
            if (!Store.Settings.LinePrediction || Event.current.type != EventType.Repaint || TasDrawsOrHides()) return;
            var p = GameHooks.Player;
            var cam = Camera.main;
            if (p == null || cam == null || p.Rigidbody == null || Noclip.Active) return;

            var start = p.Rigidbody.position;
            if (p.IsGrabLinkActive)
            {
                var launcher = LauncherHeld(p);
                if (launcher != null && launcher.exitLaunch)
                {
                    Vector3 dir = p.Direction;
                    if (launcher.launchDirection != null &&
                        new Plane(launcher.launchDirection.forward, p.PlayerModelController.transform.position).GetDistanceToPoint(start) < 0f)
                        dir = launcher.launchDirection.forward;
                    DrawArc(cam, p, start, dir.normalized * launcher.launchVelocity, Planned, 2.5f);
                }
                var release = p.GrabbingStickySurface ? LastGrabVelocity(p) : p.Rigidbody.linearVelocity;
                if (release.sqrMagnitude > 0.25f) DrawArc(cam, p, start, release, Release, 2f);
            }
            else if (p.PlayerCollisionHandler == null || !p.PlayerCollisionHandler.IsGrounded)
            {
                var v = p.Rigidbody.linearVelocity;
                if (v.sqrMagnitude > 1f) DrawArc(cam, p, start, v, Flight, 1.5f);
            }
        }

        /// <summary>Steps the flight with the game's gravity and drag (no stick input) and draws it until it hits something.</summary>
        private static void DrawArc(Camera cam, GamePlayer p, Vector3 start, Vector3 velocity, Color colour, float width)
        {
            var tp = p.TorquePhysics;
            float g = tp != null ? tp.GravityMagnitude : 9.81f;
            float dt = Mathf.Max(0.004f, Time.fixedDeltaTime);
            float scale = Mathf.Max(1f, Screen.height / 1080f);
            var pos = start;
            var v = velocity;
            bool hit = false;
            Points.Clear();
            Points.Add(pos);
            for (float t = 0f; t < 4f && Points.Count < 1200; t += dt)
            {
                v += Vector3.down * g * dt;
                float drag = tp != null ? tp.VelocityDrag + tp.DragSpeedCurve.Evaluate(v.magnitude) : 0f;
                v *= Mathf.Clamp01(1f - drag * dt);
                var next = pos + v * dt;
                if (Physics.Linecast(pos, next, out var h, ProbeMask, QueryTriggerInteraction.Ignore))
                {
                    Points.Add(h.point);
                    hit = true;
                    break;
                }
                pos = next;
                Points.Add(pos);
            }
            for (int i = 1; i < Points.Count; i++) Segment(cam, Points[i - 1], Points[i], colour, width * scale);
            if (hit) Marker(cam, Points[Points.Count - 1], colour, 10f * scale);
        }

        /// <summary>A world-space line, clipped at the camera's near plane.</summary>
        internal static void Segment(Camera cam, Vector3 a, Vector3 b, Color c, float w)
        {
            var ct = cam.transform;
            var la = ct.InverseTransformPoint(a);
            var lb = ct.InverseTransformPoint(b);
            float near = cam.nearClipPlane + 0.05f;
            if (la.z < near && lb.z < near) return;
            if (la.z < near) la = Vector3.Lerp(la, lb, (near - la.z) / (lb.z - la.z));
            else if (lb.z < near) lb = Vector3.Lerp(lb, la, (near - lb.z) / (la.z - lb.z));
            var sa = cam.WorldToScreenPoint(ct.TransformPoint(la));
            var sb = cam.WorldToScreenPoint(ct.TransformPoint(lb));
            Line(new Vector2(sa.x, Screen.height - sa.y), new Vector2(sb.x, Screen.height - sb.y), c, w);
        }

        private static void Line(Vector2 a, Vector2 b, Color color, float width)
        {
            var d = b - a;
            float length = d.magnitude;
            if (length < 0.5f || length > 20000f) return;
            var matrix = GUI.matrix;
            var old = GUI.color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.color = color;
            GUI.DrawTexture(new Rect(a.x, a.y - width / 2f, length, width), Texture2D.whiteTexture);
            GUI.matrix = matrix;
            GUI.color = old;
        }

        internal static void Marker(Camera cam, Vector3 world, Color c, float size)
        {
            var sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0.1f) return;
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(new Rect(sp.x - size / 2f, Screen.height - sp.y - size / 2f, size, size), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
