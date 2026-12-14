using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GTWPracticeMod.Checkpoints;
using GTWPracticeMod.UI;
using Newtonsoft.Json;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>
    /// The ghost: each segment attempt is recorded (position against the segment clock), and a new best is saved as
    /// the checkpoint's ghost in ghosts/&lt;checkpoint id&gt;.json. While practicing, the ghost runs that best route
    /// next to you on the same clock, and the timer shows how far ahead or behind you are at the point you've reached.
    /// </summary>
    internal static class Ghost
    {
        private const float SampleEvery = 1f / 60f; // seconds of segment clock between samples
        private const float BallRadius = 0.55f;

        /// <summary>One run: times (segment clock) and positions.</summary>
        private sealed class Run
        {
            public int Version = 1;
            public List<float> T = new List<float>();
            public List<float> P = new List<float>(); // x, y, z per sample

            [JsonIgnore] public int Count => T.Count;
            public Vector3 Pos(int i) => new Vector3(P[i * 3], P[i * 3 + 1], P[i * 3 + 2]);

            public void Add(float t, Vector3 p)
            {
                T.Add(t);
                P.Add(p.x); P.Add(p.y); P.Add(p.z);
            }

            /// <summary>Where the run was at time <paramref name="t"/> (between samples).</summary>
            public Vector3 At(float t)
            {
                if (Count == 0) return Vector3.zero;
                if (t <= T[0]) return Pos(0);
                if (t >= T[Count - 1]) return Pos(Count - 1);
                int i = T.BinarySearch(t);
                if (i >= 0) return Pos(i);
                i = ~i; // the first sample after t
                float a = T[i - 1], b = T[i];
                return Vector3.Lerp(Pos(i - 1), Pos(i), b > a ? (t - a) / (b - a) : 0f);
            }
        }

        private static string Folder => Path.Combine(Store.Root, "ghosts");
        private static string FileFor(string id) => Path.Combine(Folder, id + ".json");
        private static string PoseFor(string id) => Path.Combine(Folder, id + ".pose");

        private static readonly Dictionary<string, GhostBody.Pose> Poses = new Dictionary<string, GhostBody.Pose>();
        private static GhostBody.Pose _bestPose;
        private static bool _bodyShown;

        private static GhostBody.Pose GetPose(string id)
        {
            if (id == null) return null;
            if (Poses.TryGetValue(id, out var p)) return p;
            try { p = GhostBody.Load(PoseFor(id)); }
            catch (Exception e) { Plugin.Log.LogWarning($"Couldn't read the ghost's body for {id}: {e.Message}"); p = null; }
            Poses[id] = p;
            return p;
        }

        private static readonly Dictionary<string, Run> Loaded = new Dictionary<string, Run>();
        private static Run _recording;
        private static Run _best;          // the ghost of the segment being practiced
        private static string _bestId;
        private static int _progress;      // the ghost sample nearest the player, searched forward from here
        private static float _delta = float.NaN;

        /// <summary>Behind (+) or ahead (−) of the ghost, in seconds; NaN when there's nothing to compare.</summary>
        public static float Delta => _delta;
        public static bool Has(Node n) => n != null && Get(n.Id) != null;

        private static Run Get(string id)
        {
            if (id == null) return null;
            if (Loaded.TryGetValue(id, out var r)) return r;
            r = null;
            try
            {
                var f = FileFor(id);
                if (File.Exists(f)) r = JsonConvert.DeserializeObject<Run>(File.ReadAllText(f));
                if (r != null && (r.T == null || r.P == null || r.P.Count != r.T.Count * 3)) r = null;
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Couldn't read the ghost for {id}: {e.Message}"); }
            Loaded[id] = r;
            return r;
        }

        /// <summary>A new attempt at <paramref name="n"/> is about to start (the clock is at 0).</summary>
        public static void Begin(Node n)
        {
            _recording = new Run();
            _best = Get(n.Id);
            _bestPose = _best != null ? GetPose(n.Id) : null;
            GhostBody.Begin();
            _bestId = n.Id;
            _progress = 0;
            _delta = float.NaN;
        }

        /// <summary>Each frame of a running attempt.</summary>
        public static void Sample(float t, Vector3 pos)
        {
            if (_recording == null) return;
            if (_recording.Count == 0 || t - _recording.T[_recording.Count - 1] >= SampleEvery) _recording.Add(t, pos);
            if (_best != null && Store.Settings.GhostDelta) _delta = Compare(t, pos);
        }

        /// <summary>The attempt reached the end. A new best replaces the ghost.</summary>
        public static void Finish(Node n, float t, bool best, Vector3 endPos)
        {
            var run = _recording;
            _recording = null;
            var pose = GhostBody.Take();
            if (run == null || !best) return;
            run.Add(t, endPos);
            _best = run;
            _bestPose = pose;
            Loaded[n.Id] = run;
            Poses[n.Id] = pose;
            try
            {
                Directory.CreateDirectory(Folder);
                SafeFile.Write(FileFor(n.Id), JsonConvert.SerializeObject(run));
                if (pose != null) GhostBody.Save(PoseFor(n.Id), pose);
                else File.Delete(PoseFor(n.Id));
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Couldn't save the ghost for {n.Name}: {e.Message}"); }
        }

        /// <summary>The attempt ended without finishing (rewound, stopped, teleported again).</summary>
        public static void Abandon() { _recording = null; _delta = float.NaN; GhostBody.Abandon(); }

        /// <summary>From LateUpdate, after the game animated the player: record the pose, and pose the ghost's body.</summary>
        public static void LateUpdate()
        {
            if (Segments.Running && _recording != null) GhostBody.Sample(Segments.Elapsed);
            var n = Segments.Active;
            bool show = Store.Settings.GhostOn && n != null && n.Id == _bestId && _best != null && !Pause.GameMenuShown;
            _bodyShown = show && GhostBody.Show(_bestPose, Segments.Elapsed);
            if (!show) GhostBody.Hide();
        }

        /// <summary>The player changed (a new level): the copy belongs to the old model.</summary>
        public static void PlayerChanged() => GhostBody.Destroy();

        /// <summary>A checkpoint's ghost files as they are on disk (for exporting); nulls when there's none.</summary>
        public static void ReadFiles(string id, out string run, out byte[] pose)
        {
            run = null;
            pose = null;
            try
            {
                if (File.Exists(FileFor(id))) run = File.ReadAllText(FileFor(id));
                if (run != null && File.Exists(PoseFor(id))) pose = File.ReadAllBytes(PoseFor(id));
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Couldn't read the ghost for {id}: {e.Message}"); }
        }

        /// <summary>Gives checkpoint <paramref name="id"/> an imported ghost. False when the ghost doesn't read back.</summary>
        public static bool WriteFiles(string id, string run, byte[] pose)
        {
            try
            {
                var r = JsonConvert.DeserializeObject<Run>(run);
                if (r?.T == null || r.P == null || r.P.Count != r.T.Count * 3 || r.Count < 2) return false;
                Directory.CreateDirectory(Folder);
                SafeFile.Write(FileFor(id), run);
                if (pose != null && pose.Length > 0) File.WriteAllBytes(PoseFor(id), pose);
                Loaded.Remove(id);
                Poses.Remove(id);
                return true;
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Couldn't save an imported ghost: {e.Message}"); return false; }
        }

        public static void Delete(Node n)
        {
            if (n == null) return;
            Loaded[n.Id] = null;
            Poses[n.Id] = null;
            if (_bestId == n.Id) { _best = null; _bestPose = null; }
            try { File.Delete(FileFor(n.Id)); File.Delete(PoseFor(n.Id)); } catch { }
        }

        /// <summary>
        /// How the player is doing against the ghost: find the ghost sample nearest the player (searching forward from
        /// last time, so loops and crossings don't confuse it) and compare the ghost's time there with ours.
        /// </summary>
        private static float Compare(float t, Vector3 pos)
        {
            var g = _best;
            if (g.Count < 2) return float.NaN;
            int from = Mathf.Max(0, _progress - 30), to = Mathf.Min(g.Count - 1, _progress + 240);
            int bestI = _progress;
            float bestD = float.MaxValue;
            for (int i = from; i <= to; i++)
            {
                float d = (g.Pos(i) - pos).sqrMagnitude;
                if (d < bestD) { bestD = d; bestI = i; }
            }
            _progress = bestI;
            if (bestD > 8f * 8f) return float.NaN; // off the ghost's route: no fair comparison
            return t - g.T[bestI];
        }

        // ---------- drawing ----------

        /// <summary>The ghost's ball on the segment clock, and its route.</summary>
        public static void Draw()
        {
            var s = Store.Settings;
            if (!s.GhostOn || Event.current.type != EventType.Repaint) return;
            var n = Segments.Active;
            var g = n != null && n.Id == _bestId ? _best : null;
            var cam = Camera.main;
            if (g == null || g.Count < 2 || cam == null) return;
            float k = Mathf.Max(1f, Screen.height / 1080f);

            if (s.GhostShowPath)
            {
                var c = new Color(0.8f, 0.85f, 1f, 0.35f);
                int stride = Mathf.Max(1, g.Count / 400);
                for (int i = stride; i < g.Count; i += stride) LinePrediction.Segment(cam, g.Pos(i - stride), g.Pos(i), c, 1.5f * k);
            }

            if (_bodyShown) return;
            var at = g.At(Segments.Elapsed);
            var sp = cam.WorldToScreenPoint(at);
            if (sp.z <= 0.1f) return;
            float px = BallRadius * Screen.height / (2f * sp.z * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
            px = Mathf.Clamp(px, 4f * k, Screen.height * 0.25f);
            var r = new Rect(sp.x - px, Screen.height - sp.y - px, px * 2f, px * 2f);
            var old = GUI.color;
            GUI.color = new Color(0.75f, 0.85f, 1f, 0.45f);
            GUI.DrawTexture(r, Theme.Disc);
            GUI.color = new Color(1f, 1f, 1f, 0.9f);
            var inner = new Rect(r.center.x - px * 0.25f, r.center.y - px * 0.25f, px * 0.5f, px * 0.5f);
            GUI.DrawTexture(inner, Theme.Disc);
            GUI.color = old;
        }

        public static string DeltaText(float d) =>
            (d < 0f ? "−" : "+") + Mathf.Abs(d).ToString("0.00", CultureInfo.InvariantCulture);
    }
}
