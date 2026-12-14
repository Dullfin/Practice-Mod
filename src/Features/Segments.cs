using System.Globalization;
using GTWPracticeMod.Checkpoints;
using GTWPracticeMod.UI;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>
    /// Segment practice: a checkpoint with an end zone is a section to drill. Teleporting to it starts an attempt;
    /// the clock runs in game time from when you can move (after the freeze) until you reach the end zone, then the
    /// time is saved and, with auto-repeat, you're sent back for the next go. Teleporting again mid-attempt just
    /// starts a new one; teleporting anywhere without an end zone, or noclip, stops practicing.
    /// </summary>
    internal static class Segments
    {
        public static Node Active { get; private set; }
        public static bool Running { get; private set; }
        public static float Elapsed { get; private set; }

        private static bool _waiting;          // teleported; the clock starts once the teleport (and freeze) is done
        private static float _repeatAt = -1f;  // unscaled time to send the player back, after a finish
        private static float _resultUntil = -1f;
        private static float _resultTime, _resultBefore; // the finish just made, and the best before it
        private static bool _resultBest;
        private static int _armFrame = -1;     // the teleport's own key may also be the game's respawn key (R): not a respawn

        public static bool ShowingResult => Time.unscaledTime < _resultUntil;

        /// <summary>After a teleport to <paramref name="n"/>: practice it if it has an end zone. True when it does.</summary>
        public static bool Arm(Node n)
        {
            if (n?.Segment == null) { Stop(); return false; }
            Ghost.Abandon();
            Active = n;
            Running = false;
            _interrupted = false;
            Ghost.Begin(n);
            Elapsed = 0f;
            _waiting = true;
            _repeatAt = -1f;
            _armFrame = Time.frameCount;
            return true;
        }

        /// <summary>A rewind or respawn mid-attempt: the clock can't be trusted any more, so this attempt isn't timed.</summary>
        public static void Interrupt(string why = "Rewound")
        {
            if (Active == null || !Running && !_waiting) return;
            _why = why;
            Running = _waiting = false;
            _repeatAt = -1f;
            _interrupted = true;
            Ghost.Abandon();
        }

        private static bool _interrupted;
        private static string _why = "Rewound";

        public static void Stop()
        {
            Active = null;
            Running = _waiting = false;
            Ghost.Abandon();
            _repeatAt = -1f;
        }

        /// <summary>The end zone goes where the player is now, on the selected checkpoint (or the one being practiced).</summary>
        public static void SetEndHere(Node n = null)
        {
            n ??= Active ?? CheckpointStore.Selected;
            if (n == null || n.IsFolder) { Toast.Error("Select a checkpoint first."); return; }
            var body = GameHooks.Player != null ? GameHooks.Player.Rigidbody : null;
            if (body == null) { Toast.Error("The player isn't ready."); return; }
            n.Segment ??= new Segment();
            n.Segment.End = new V3(body.position);
            CheckpointStore.Save();
            Toast.Show($"Segment end set for {n.Name}");
        }

        public static void Update()
        {
            var n = Active;
            if (n == null) return;
            var p = GameHooks.Player;
            if (n.Segment == null || p == null || p.Rigidbody == null || CheckpointStore.Library.Find(n.Id) != n) { Stop(); return; }
            if (Noclip.Active) { Stop(); Toast.Show("Segment practice stopped (noclip)"); return; }
            if ((Running || _waiting) && Time.frameCount != _armFrame && Teleporter.RespawnPressed(p)) { Interrupt("Respawned"); return; }

            if (_repeatAt > 0f)
            {
                if (Time.unscaledTime >= _repeatAt) { _repeatAt = -1f; CheckpointStore.Teleport(n); }
                return;
            }
            if (_waiting)
            {
                if (Teleporter.Loading || Teleporter.Holding) return;
                _waiting = false;
                Running = true;
                Elapsed = 0f;
                Ghost.Begin(n);
                Ghost.Sample(0f, p.Rigidbody.position);
                n.Segment.Attempts++;
                CheckpointStore.Mark();
                return;
            }
            if (!Running) return;

            Elapsed += Time.deltaTime; // game time: slow motion slows the clock too
            var seg = n.Segment;
            var pos = p.Rigidbody.position;
            Ghost.Sample(Elapsed, pos);
            if ((pos - seg.End.Unity).sqrMagnitude > seg.Radius * seg.Radius) return;

            Running = false;
            _resultBefore = seg.Best;
            _resultBest = !seg.HasBest || Elapsed < seg.Best;
            _resultTime = Elapsed;
            Ghost.Finish(n, Elapsed, _resultBest, pos);
            seg.Finish(Elapsed);
            CheckpointStore.Mark();
            _resultUntil = Time.unscaledTime + 2f;
            if (Store.Settings.SegmentRepeat) _repeatAt = Time.unscaledTime + Mathf.Max(0.1f, Store.Settings.SegmentRepeatDelay);
        }

        public static string Time2(float t) => t < 0f ? "–" : t >= 60f
            ? $"{(int)(t / 60f)}:{(t % 60f).ToString("00.00", CultureInfo.InvariantCulture)}"
            : t.ToString("0.00", CultureInfo.InvariantCulture);

        // ---------- drawing ----------

        /// <summary>The end zone of the segment being practiced (or of the selected checkpoint), as rings in the world.</summary>
        public static void DrawZone()
        {
            if (Event.current.type != EventType.Repaint || !Store.Settings.SegmentShowZone) return;
            var n = Active ?? CheckpointStore.Selected;
            var seg = n?.Segment;
            var cam = Camera.main;
            if (seg == null || cam == null) return;
            var c = Theme.Good;
            float w = 2f * Mathf.Max(1f, Screen.height / 1080f);
            var centre = seg.End.Unity;
            var toCam = cam.transform.position - centre;
            toCam.y = 0f;
            var side = toCam.sqrMagnitude > 0.01f ? Vector3.Cross(Vector3.up, toCam.normalized) : Vector3.right;
            Ring(cam, centre, Vector3.right, Vector3.forward, seg.Radius, c, w);  // flat
            Ring(cam, centre, side, Vector3.up, seg.Radius, c, w * 0.6f);         // upright, facing the camera
        }

        private static void Ring(Camera cam, Vector3 centre, Vector3 a, Vector3 b, float r, Color c, float w)
        {
            const int Steps = 40;
            var prev = centre + a * r;
            for (int i = 1; i <= Steps; i++)
            {
                float t = i * Mathf.PI * 2f / Steps;
                var next = centre + (a * Mathf.Cos(t) + b * Mathf.Sin(t)) * r;
                LinePrediction.Segment(cam, prev, next, c, w);
                prev = next;
            }
        }

        /// <summary>The clock at the top of the screen while practicing, and the result after a finish.</summary>
        public static void DrawTimer()
        {
            if (Event.current.type != EventType.Repaint || Active == null || !Store.Settings.SegmentShowTimer) return;
            var seg = Active.Segment;
            if (seg == null) return;
            float k = Menu.Scale * 0.8f;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
            float sw = Screen.width / k;

            bool result = ShowingResult && !Running;
            string time = Time2(result ? _resultTime : Elapsed);
            string line;
            Color timeColour = Theme.Text;
            if (result)
            {
                if (_resultBefore <= 0f) { line = "First finish"; timeColour = Theme.Good; }
                else
                {
                    float d = _resultTime - _resultBefore;
                    line = (d < 0f ? "New best  " : "Best  ") + (d < 0 ? "−" : "+") + Mathf.Abs(d).ToString("0.00", CultureInfo.InvariantCulture);
                    timeColour = d < 0f ? Theme.Good : Theme.Bad;
                }
            }
            else line = $"Best {Time2(seg.Best)}   ·   {seg.Finishes}/{seg.Attempts} finished";
            Color lineColour = Theme.Muted;
            float gd = Ghost.Delta;
            if (Running && !float.IsNaN(gd))
            {
                line = $"{Ghost.DeltaText(gd)} vs best";
                lineColour = gd <= 0f ? Theme.Good : Theme.Bad;
            }

            const float W = 300f, H = 74f;
            var r = new Rect(Mathf.Round(sw / 2f - W / 2f), 14f, W, H);
            Theme.Box(r, Theme.Hud, 8, result ? timeColour : (Color?)null);
            Theme.Write(new Rect(r.x, r.y + 6, W, 16), Active.Name, Theme.Dim, 12, TextAnchor.MiddleCenter);
            Theme.Write(new Rect(r.x, r.y + 22, W, 30), time, timeColour, 26, TextAnchor.MiddleCenter, true, true);
            Theme.Write(new Rect(r.x, r.y + 52, W, 16), _waiting ? "Starts when you move" : _interrupted ? _why + ": teleport to try again" : line, _waiting || _interrupted ? Theme.Muted : lineColour, 12, TextAnchor.MiddleCenter, lineColour != Theme.Muted);
            GUI.matrix = old;
        }
    }
}
