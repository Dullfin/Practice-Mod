using System;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace GTWPracticeMod.Checkpoints
{
    /// <summary>
    /// The checkpoints: <c>BepInEx/config/GTWPracticeMod/checkpoints.json</c>, with the previous save kept as
    /// <c>checkpoints.json.bak</c>. A file that can't be read is never overwritten: the mod runs on an empty,
    /// unsaved library until the player picks the backup or starts over in the Checkpoints tab.
    /// </summary>
    internal static class CheckpointStore
    {
        public static string FilePath => Path.Combine(Store.Root, "checkpoints.json");
        public static string BackupPath => FilePath + ".bak";

        public static Library Library { get; private set; } = Library.Empty();
        /// <summary>Why the file couldn't be loaded, or null.</summary>
        public static string LoadError { get; private set; }
        /// <summary>Changes aren't written to disk (after a load or save failure).</summary>
        public static bool Unsaved { get; private set; }
        public static bool BackupExists => File.Exists(BackupPath);

        public static Node Selected
        {
            get
            {
                var n = Library.Find(Store.Settings.SelectedCheckpoint);
                return n != null && !n.IsFolder ? n : null;
            }
        }

        public static void Select(Node n)
        {
            if (n == null || n.IsFolder) return;
            Store.Settings.SelectedCheckpoint = n.Id;
            Store.Mark();
        }

        public static void Load()
        {
            LoadError = null;
            Unsaved = false;
            try
            {
                if (File.Exists(FilePath)) { Open(Read(FilePath)); return; }
                if (BackupExists) throw new IOException("checkpoints.json is missing, but its backup is there.");

                // first run: bring over the original Practice Mod's checkpoints, or start with the main areas
                var imported = Migration.ImportCheckpoints();
                Open(imported ?? Starter());
                Save();
            }
            catch (Exception e)
            {
                LoadError = e.Message;
                Unsaved = true;
                Open(Library.Empty());
                Plugin.Log.LogError("Could not load checkpoints: " + e.Message);
            }
        }

        private static Library Read(string path)
        {
            var lib = JsonConvert.DeserializeObject<Library>(File.ReadAllText(path), Store.Json);
            if (lib == null) throw new FormatException("The checkpoints file is empty.");
            lib.Check();
            return lib;
        }

        private static void Open(Library lib)
        {
            Library = lib;
            Library.Check();
            if (Selected == null)
            {
                var first = Library.Temp ?? System.Linq.Enumerable.FirstOrDefault(Library.AllCheckpoints);
                Store.Settings.SelectedCheckpoint = first?.Id;
            }
        }

        /// <summary>Recovery: load the backup (the damaged file is kept beside it).</summary>
        public static bool UseBackup(out string error)
        {
            error = null;
            try
            {
                var lib = Read(BackupPath);
                if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true);
                Open(lib);
                LoadError = null;
                Unsaved = false;
                Save();
                return true;
            }
            catch (Exception e) { error = "The backup can't be used either: " + e.Message; return false; }
        }

        /// <summary>Recovery: start over with an empty library (the damaged file is kept beside it).</summary>
        public static void StartOver()
        {
            try { if (File.Exists(FilePath)) File.Move(FilePath, FilePath + ".damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); }
            catch (Exception e) { Toast.Error("Couldn't move the damaged file aside: " + e.Message); return; }
            Open(Library.Empty());
            LoadError = null;
            Unsaved = false;
            Save();
        }

        private static bool _dirty;
        private static float _nextWrite;

        /// <summary>A small change (typing a name or a number): written a second later, or when the menu closes.</summary>
        public static void Mark() => _dirty = true;

        public static void Tick(float now)
        {
            if (!_dirty || now < _nextWrite) return;
            _nextWrite = now + 1f;
            Save();
        }

        public static void Flush() { if (_dirty) Save(); }

        /// <summary>Writes the library after a change. Returns false (and keeps changes for this session) when it can't.</summary>
        public static bool Save()
        {
            _dirty = false;
            Library.Index();
            if (LoadError != null) return false; // never write over a file we couldn't read
            try
            {
                Directory.CreateDirectory(Store.Root);
                SafeFile.Write(FilePath, JsonConvert.SerializeObject(Library, Store.Json), BackupPath);
                Unsaved = false;
                return true;
            }
            catch (Exception e)
            {
                Unsaved = true;
                Toast.Error("Couldn't save checkpoints: " + e.Message);
                return false;
            }
        }

        // ---------- the player ----------

        public static bool Capture(out State state, out string error)
        {
            state = null;
            error = null;
            var p = GameHooks.Player;
            if (p == null || p.Rigidbody == null || p.PlayerTransform == null) { error = "The player isn't ready."; return false; }
            if (p.IsRagdollState) { error = "Get out of ragdoll first."; return false; }
            var aim = p.PlayerVirtualCameraController?.AimTarget;
            if (aim == null) { error = "The camera isn't ready."; return false; }
            var body = p.Rigidbody;
            state = new State
            {
                Position = new V3(p.PlayerTransform.position),
                PlayerRotation = new Q4(p.PlayerTransform.rotation),
                CameraRotation = new Q4(aim.rotation),
                Velocity = new V3(body.linearVelocity),
                Spin = new V3(body.angularVelocity),
                Pendulums = Pendulums.Capture(),
            };
            if (state.Valid) return true;
            error = "The player's position or rotation is invalid.";
            return false;
        }

        public static void SetTempCheckpoint()
        {
            if (!Capture(out var s, out var error)) { Toast.Error(error); return; }
            var t = Library.SetTemp(s);
            Select(t);
            Save();
            Toast.Show(Unsaved ? "Temp checkpoint set (not saved)" : "Temp checkpoint saved");
        }

        /// <summary>Freeze, camera and pendulums for a checkpoint: the global setting, then each folder from the root down, then its own.</summary>
        public static void Resolve(Node n, out bool freeze, out bool snapCamera, out bool pendulums)
        {
            var s = Store.Settings;
            bool f = s.FreezeAfterTeleport, c = s.SnapCameraAfterTeleport, w = s.RestorePendulumsAfterTeleport;
            var chain = Library.Path(n);
            if (!n.IsFolder) chain.Add(n);
            foreach (var x in chain)
            {
                if (x.Freeze != Toggle.Inherit) f = x.Freeze == Toggle.On;
                if (x.SnapCamera != Toggle.Inherit) c = x.SnapCamera == Toggle.On;
                if (x.RestorePendulums != Toggle.Inherit) w = x.RestorePendulums == Toggle.On;
            }
            freeze = f;
            snapCamera = c;
            pendulums = w;
        }

        /// <summary>What a folder's or checkpoint's "Inherit" means: the value from the folders above it.</summary>
        public static void Inherited(Node n, out bool freeze, out bool snapCamera, out bool pendulums)
        {
            var s = Store.Settings;
            freeze = s.FreezeAfterTeleport;
            snapCamera = s.SnapCameraAfterTeleport;
            pendulums = s.RestorePendulumsAfterTeleport;
            foreach (var f in Library.Path(Library.Parent(n)))
            {
                if (f.Freeze != Toggle.Inherit) freeze = f.Freeze == Toggle.On;
                if (f.SnapCamera != Toggle.Inherit) snapCamera = f.SnapCamera == Toggle.On;
                if (f.RestorePendulums != Toggle.Inherit) pendulums = f.RestorePendulums == Toggle.On;
            }
        }

        public static bool Teleport(Node n = null)
        {
            n ??= Selected;
            if (n == null) { Toast.Error("No checkpoint selected."); return false; }
            var body = GameHooks.Player != null ? GameHooks.Player.Rigidbody : null;
            if (body == null) { Toast.Error("The player isn't ready."); return false; }
            Resolve(n, out bool freeze, out bool snap, out bool pendulums);
            var request = new TeleportRequest
            {
                Name = n.Name,
                Position = n.Position.Unity,
                PlayerRotation = n.PlayerRotation.Unity,
                CameraRotation = snap ? n.CameraRotation.Unity : (Quaternion?)null,
                Velocity = Pick(n.VelocityMode, n.Velocity, body.linearVelocity, n.CustomVelocity),
                Spin = Pick(n.SpinMode, n.Spin, body.angularVelocity, n.CustomSpin),
                Freeze = freeze,
                Pendulums = pendulums ? n.Pendulums : null,
            };
            Select(n);
            if (!Teleporter.Begin(request)) { Toast.Error("Can't teleport right now."); return false; }
            if (!Segments.Arm(n)) Toast.Show("Teleported to " + n.Name);
            return true;
        }

        private static Vector3 Pick(Motion m, V3 saved, Vector3 current, V3 custom) =>
            m == Motion.Stop ? Vector3.zero : m == Motion.Keep ? current : m == Motion.Custom ? custom.Unity : saved.Unity;

        /// <summary>The library a fresh install starts with: each main-game area.</summary>
        public static Library Starter()
        {
            var lib = Library.Empty();
            var areas = Node.Folder("Main Areas");
            lib.Root.Children.Add(areas);
            void Add(string name, Vector3 pos, Quaternion? player = null, Quaternion? camera = null) =>
                areas.Children.Add(Node.Checkpoint(name, new State
                {
                    Position = new V3(pos),
                    PlayerRotation = new Q4(player ?? Quaternion.identity),
                    CameraRotation = new Q4(camera ?? Quaternion.identity),
                }));
            // the original Practice Mod's starting points
            Add("Applying For Jobs", new Vector3(-390.225f, 144.25f, 113.187f), Quaternion.Euler(0f, -0.000352f, 0f), Quaternion.Euler(0f, -0.000352f, 0f));
            Add("Your First Interview", new Vector3(-289.6071f, 195.25f, 82.85135f));
            Add("Warehouse Trainee", new Vector3(-228.4114f, 78.10172f, 147.1342f), Quaternion.Euler(-46.76984f, -98.62009f, 0f), Quaternion.Euler(-12.17999f, 179.14f, 0f));
            Add("Warehouse Worker", new Vector3(-208.1098f, 97.25f, 139.1872f), Quaternion.Euler(0.000316f, 90.28267f, 0f), Quaternion.Euler(-8.119995f, 90.66001f, 0f));
            Add("Unpaid Intern", new Vector3(-170.3318f, 234.25f, 122.8188f));
            Add("Junior Financial Analyst", new Vector3(-131.5249f, 304.6553f, 78.66881f));
            Add("Middle Manager Interview", new Vector3(-101.127f, 503.8748f, -15.96631f), Quaternion.Euler(2.693376f, -1.327057f, 0f), Quaternion.Euler(-10.70001f, -0.619934f, 0f));
            Add("Middle Management", new Vector3(-97.28113f, 437.7774f, 163.6396f), Quaternion.Euler(7.077695f, -56.65125f, 0f), Quaternion.Euler(-7.459991f, -23.96005f, 0f));
            Add("Department Head", new Vector3(-141.2988f, 539.2501f, 298.4738f), Quaternion.Euler(6.536453f, 87.95413f, 0f), Quaternion.Euler(-10.25998f, 90.03983f, 0f));
            Add("Vice President", new Vector3(-95.37256f, 624.7501f, 315.2366f));
            Add("CEO", new Vector3(-79.30243f, 791.2501f, 313.3521f));
            Add("Moon", new Vector3(39.55524f, 1155.197f, 219.6855f), Quaternion.Euler(-4.539825f, -53.87802f, 0f), Quaternion.Euler(-6.73999f, 93.08024f, 0f));
            lib.Index();
            return lib;
        }
    }
}
