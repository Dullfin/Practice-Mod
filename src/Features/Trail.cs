using System.Collections.Generic;
using UnityEngine;
using GamePlayer = Isto.GTW.Player.PlayerController;

namespace GTWPracticeMod
{
    /// <summary>
    /// Trail: a line behind the player for the last few seconds, coloured by speed (blue slow → red fast). When you
    /// teleport or rewind, the trail so far is kept faded as the previous attempt, so two routes can be compared.
    /// </summary>
    internal static class Trail
    {
        private struct Point { public Vector3 Position; public float Speed; }

        private const float JumpDistance = 6f; // further than this in one physics step: a teleport, not movement

        private static readonly List<Point> Current = new List<Point>();
        private static readonly List<Point> Previous = new List<Point>();
        private static GamePlayer _player;

        public static void Toggle()
        {
            var s = Store.Settings;
            s.TrailOn = !s.TrailOn;
            if (!s.TrailOn) Clear();
            Store.Mark();
            Toast.Show(s.TrailOn ? "Trail on" : "Trail off");
        }

        public static void Clear() { Current.Clear(); Previous.Clear(); }

        /// <summary>Teleported or rewound: the trail so far becomes the previous attempt, to compare against.</summary>
        public static void Split()
        {
            if (Current.Count < 2) return;
            Previous.Clear();
            if (Store.Settings.TrailKeepPrevious) Previous.AddRange(Current);
            Current.Clear();
        }

        /// <summary>From FixedUpdate.</summary>
        public static void Record()
        {
            var s = Store.Settings;
            if (!s.TrailOn) return;
            var p = GameHooks.Player;
            if (p != _player) { Clear(); _player = p; }
            if (p == null || p.Rigidbody == null || Teleporter.Loading || Teleporter.Holding || Noclip.Active) return;
            var pos = p.Rigidbody.position;
            if (Current.Count > 0 && (pos - Current[Current.Count - 1].Position).sqrMagnitude > JumpDistance * JumpDistance) Split();
            Current.Add(new Point { Position = pos, Speed = p.Rigidbody.linearVelocity.magnitude });
            int cap = Mathf.CeilToInt(Mathf.Clamp(s.TrailSeconds, 1f, 60f) / Mathf.Max(0.001f, Time.fixedDeltaTime));
            if (Current.Count > cap + 50) Current.RemoveRange(0, Current.Count - cap);
        }

        /// <summary>Blue → cyan → green → yellow → red as the speed goes from 0 to the top speed.</summary>
        public static Color SpeedColour(float speed, float top)
        {
            float t = Mathf.Clamp01(speed / Mathf.Max(1f, top)) * 4f;
            Color[] stops = { new Color(0.25f, 0.45f, 1f), new Color(0.2f, 0.9f, 1f), new Color(0.3f, 1f, 0.4f), new Color(1f, 0.9f, 0.2f), new Color(1f, 0.25f, 0.2f) };
            int i = Mathf.Min(3, (int)t);
            return Color.Lerp(stops[i], stops[i + 1], t - i);
        }

        public static void Draw()
        {
            var s = Store.Settings;
            if (!s.TrailOn || Event.current.type != EventType.Repaint) return;
            var cam = Camera.main;
            if (cam == null) return;
            float k = Mathf.Max(1f, Screen.height / 1080f);
            if (Previous.Count > 1) Line(cam, Previous, s, new Color(1f, 1f, 1f, 0.3f), 1.5f * k);
            if (Current.Count > 1) Line(cam, Current, s, null, 2.5f * k);
        }

        private static void Line(Camera cam, List<Point> points, Settings s, Color? flat, float width)
        {
            int stride = Mathf.Max(1, points.Count / 400); // a few hundred pieces at most
            for (int i = stride; i < points.Count; i += stride)
            {
                var c = flat ?? (s.TrailSpeedColours ? SpeedColour(points[i].Speed, s.TrailTopSpeed) : Color.white);
                LinePrediction.Segment(cam, points[i - stride].Position, points[i].Position, c, width);
            }
        }
    }
}
