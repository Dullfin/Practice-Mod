using System.Collections.Generic;
using System.Globalization;
using GTWPracticeMod.UI;
using UnityEngine;
using GamePlayer = Isto.GTW.Player.PlayerController;

namespace GTWPracticeMod
{
    /// <summary>
    /// Rewind: the last few seconds of the player's movement are kept, one entry per physics step. Tap the Rewind key
    /// to jump back a couple of seconds; hold it and a marker runs back along your path, and letting go puts you
    /// there, moving and spinning the way you were then (frozen until you press something, if that's on).
    /// </summary>
    internal static class Rewind
    {
        private struct Frame
        {
            public Vector3 Position, Velocity, Spin;
            public Quaternion Rotation, Camera;
        }

        private const float TapTime = 0.2f;   // held shorter than this: a tap
        private const float ScrubSpeed = 2f;   // seconds of path per second held

        private static readonly List<Frame> Frames = new List<Frame>();
        private static GamePlayer _player;
        private static bool _holding;
        private static float _heldFor;
        private static float _cursor;          // index into Frames while holding

        public static bool Holding => _holding;

        /// <summary>How many seconds are stored right now.</summary>
        public static float Stored => Frames.Count * Time.fixedDeltaTime;

        public static void Clear() { Frames.Clear(); _holding = false; }

        /// <summary>Drop a hold without going anywhere (the menu opened).</summary>
        public static void Cancel() => _holding = false;

        /// <summary>From FixedUpdate: keep where the player is now.</summary>
        public static void Record()
        {
            var s = Store.Settings;
            if (!s.RewindOn || _holding) return;
            var p = GameHooks.Player;
            if (p != _player) { Clear(); _player = p; }
            if (p == null || p.Rigidbody == null || p.PlayerTransform == null) return;
            // only plain movement: not mid-teleport, noclip, ragdoll or a cutscene
            if (Teleporter.Loading || Teleporter.Holding || Noclip.Active || !p.IsMoveState) return;
            var aim = p.PlayerVirtualCameraController?.AimTarget;
            var body = p.Rigidbody;
            Frames.Add(new Frame
            {
                Position = p.PlayerTransform.position,
                Rotation = p.PlayerTransform.rotation,
                Camera = aim != null ? aim.rotation : Quaternion.identity,
                Velocity = body.linearVelocity,
                Spin = body.angularVelocity,
            });
            int cap = Mathf.CeilToInt(Mathf.Clamp(s.RewindSeconds, 2f, 60f) / Mathf.Max(0.001f, Time.fixedDeltaTime));
            if (Frames.Count > cap + 50) Frames.RemoveRange(0, Frames.Count - cap);
        }

        /// <summary>From Update: the Rewind key, held or tapped.</summary>
        public static void Update(bool down, bool held)
        {
            if (!Store.Settings.RewindOn) { _holding = false; return; }
            if (down && !_holding)
            {
                if (Frames.Count < 2) { Toast.Show("Nothing to rewind yet"); return; }
                _holding = true;
                _heldFor = 0f;
                _cursor = Frames.Count - 1;
            }
            if (!_holding) return;
            if (held)
            {
                _heldFor += Time.unscaledDeltaTime;
                if (_heldFor >= TapTime)
                    _cursor = Mathf.Max(0f, _cursor - ScrubSpeed * Time.unscaledDeltaTime / Mathf.Max(0.001f, Time.fixedDeltaTime));
                return;
            }
            // let go
            _holding = false;
            float step = Mathf.Max(0.001f, Time.fixedDeltaTime);
            int target = _heldFor < TapTime
                ? Mathf.Max(0, Frames.Count - 1 - Mathf.RoundToInt(Store.Settings.RewindTap / step))
                : Mathf.RoundToInt(_cursor);
            GoTo(target);
        }

        private static void GoTo(int i)
        {
            if (i < 0 || i >= Frames.Count) return;
            var f = Frames[i];
            float back = (Frames.Count - 1 - i) * Time.fixedDeltaTime;
            var request = new TeleportRequest
            {
                Name = "rewind",
                Position = f.Position,
                PlayerRotation = f.Rotation,
                CameraRotation = f.Camera,
                Velocity = f.Velocity,
                Spin = f.Spin,
                Freeze = Store.Settings.RewindFreeze,
            };
            if (!Teleporter.Begin(request)) { Toast.Error("Can't rewind right now."); return; }
            // carry on recording from that moment
            Frames.RemoveRange(i, Frames.Count - i);
            Segments.Interrupt();
            Toast.Show($"Rewound {back.ToString("0.0", CultureInfo.InvariantCulture)}s");
        }

        /// <summary>While holding: the stored path, and the marker where letting go puts you.</summary>
        public static void Draw()
        {
            if (!_holding || Event.current.type != EventType.Repaint || Frames.Count < 2) return;
            var cam = Camera.main;
            if (cam == null) return;
            float k = Mathf.Max(1f, Screen.height / 1080f);
            int at = Mathf.RoundToInt(_cursor);
            var accent = Theme.Primary;
            var faded = new Color(1f, 1f, 1f, 0.35f);
            int stride = Mathf.Max(1, Frames.Count / 400); // a few hundred pieces at most
            for (int i = stride; i < Frames.Count; i += stride)
                LinePrediction.Segment(cam, Frames[i - stride].Position, Frames[i].Position, i <= at ? accent : faded, (i <= at ? 2.5f : 1.5f) * k);
            LinePrediction.Marker(cam, Frames[at].Position, Color.white, 12f * k);

            // how far back, at the top of the screen
            float back = (Frames.Count - 1 - at) * Time.fixedDeltaTime;
            float s = Menu.Scale * 0.8f;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            float sw = Screen.width / s;
            var r = new Rect(Mathf.Round(sw / 2f - 110f), 100f, 220f, 40f);
            Theme.Box(r, Theme.Hud, 8, accent);
            Theme.Write(r, $"Rewind  −{back.ToString("0.00", CultureInfo.InvariantCulture)}s", Theme.Text, 16, TextAnchor.MiddleCenter, true);
            GUI.matrix = old;
        }
    }
}
