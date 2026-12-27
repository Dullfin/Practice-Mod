using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace GTWPracticeMod.Checkpoints
{
    public struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public V3(Vector3 v) : this(v.x, v.y, v.z) { }
        [JsonIgnore] public Vector3 Unity => new Vector3(X, Y, Z);
        [JsonIgnore] public bool Finite => Num.Finite(X) && Num.Finite(Y) && Num.Finite(Z);
    }

    public struct Q4
    {
        public float X, Y, Z, W;
        public Q4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public Q4(Quaternion q) : this(q.x, q.y, q.z, q.w) { }
        public static Q4 Identity => new Q4(0f, 0f, 0f, 1f);

        /// <summary>The rotation, normalised; identity when it's zero or broken.</summary>
        [JsonIgnore] public Quaternion Unity
        {
            get
            {
                double l = (double)X * X + (double)Y * Y + (double)Z * Z + (double)W * W;
                if (!(l > 1e-12) || double.IsInfinity(l)) return Quaternion.identity;
                float k = (float)(1.0 / Math.Sqrt(l));
                return new Quaternion(X * k, Y * k, Z * k, W * k);
            }
        }

        [JsonIgnore] public bool Valid
        {
            get
            {
                double l = (double)X * X + (double)Y * Y + (double)Z * Z + (double)W * W;
                return l > 1e-12 && !double.IsNaN(l) && !double.IsInfinity(l);
            }
        }
    }

    internal static class Num
    {
        public static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
    }

    /// <summary>A folder's or checkpoint's own setting, or the one from the folders around it.</summary>
    public enum Toggle { Inherit, On, Off }

    /// <summary>What velocity or spin the player gets after teleporting.</summary>
    public enum Motion { Saved, Stop, Keep, Custom }

    /// <summary>A folder or a checkpoint. Folders hold an ordered mix of both.</summary>
    public class Node
    {
        public const string FolderKind = "folder", CheckpointKind = "checkpoint";

        public string Kind = CheckpointKind;
        public string Id;
        public string Name;
        public Toggle Freeze, SnapCamera, RestorePendulums;

        // folders
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<Node> Children;

        // checkpoints: where the player was, and how they were moving
        public V3 Position;
        public Q4 PlayerRotation = Q4.Identity;
        public Q4 CameraRotation = Q4.Identity;
        public V3 Velocity, Spin;
        public Motion VelocityMode, SpinMode;
        public V3 CustomVelocity, CustomSpin;

        /// <summary>Which pendulums nearby were visible, and where each was in its swing. Null for an older checkpoint.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<PendulumState> Pendulums;

        /// <summary>Segment practice: an end zone to reach from here, and the times so far. Null when there's none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Segment Segment;

        [JsonIgnore] public bool IsFolder => Kind == FolderKind;

        public bool ShouldSerializePosition() => !IsFolder;
        public bool ShouldSerializePlayerRotation() => !IsFolder;
        public bool ShouldSerializeCameraRotation() => !IsFolder;
        public bool ShouldSerializeVelocity() => !IsFolder;
        public bool ShouldSerializeSpin() => !IsFolder;
        public bool ShouldSerializeVelocityMode() => !IsFolder;
        public bool ShouldSerializeSpinMode() => !IsFolder;
        public bool ShouldSerializeCustomVelocity() => !IsFolder && VelocityMode == Motion.Custom;
        public bool ShouldSerializeCustomSpin() => !IsFolder && SpinMode == Motion.Custom;

        public static Node Folder(string name) => new Node { Kind = FolderKind, Id = NewId(), Name = name, Children = new List<Node>() };

        public static Node Checkpoint(string name, State s)
        {
            var n = new Node { Id = NewId(), Name = name };
            n.SetState(s);
            return n;
        }

        public static string NewId() => Guid.NewGuid().ToString("N");

        public State GetState() => new State { Position = Position, PlayerRotation = PlayerRotation, CameraRotation = CameraRotation, Velocity = Velocity, Spin = Spin, Pendulums = Pendulums };

        public void SetState(State s)
        {
            Position = s.Position;
            PlayerRotation = s.PlayerRotation;
            CameraRotation = s.CameraRotation;
            Velocity = s.Velocity;
            Spin = s.Spin;
            Pendulums = s.Pendulums;
        }

        public Node Copy()
        {
            var n = (Node)MemberwiseClone();
            n.Children = Children?.ToList();
            n.Segment = Segment?.Copy();
            n.Pendulums = Pendulums?.ToList();
            return n;
        }
    }

    /// <summary>A checkpoint's segment: the end zone, and how practicing it has gone.</summary>
    public class Segment
    {
        public const int RecentKept = 20;

        public V3 End;
        public float Radius = 3f;
        public float Best = -1f, Last = -1f;
        public int Attempts, Finishes;
        public List<float> Recent = new List<float>(); // the latest finishes, oldest first

        [JsonIgnore] public bool HasBest => Best > 0f;

        /// <summary>The average of the latest finishes (up to <paramref name="count"/>), or -1.</summary>
        public float Average(int count = 10)
        {
            if (Recent == null || Recent.Count == 0) return -1f;
            var last = Recent.Skip(Math.Max(0, Recent.Count - count)).ToList();
            return last.Average();
        }

        public void Finish(float time)
        {
            Finishes++;
            Last = time;
            if (!HasBest || time < Best) Best = time;
            Recent ??= new List<float>();
            Recent.Add(time);
            if (Recent.Count > RecentKept) Recent.RemoveRange(0, Recent.Count - RecentKept);
        }

        public void ClearStats()
        {
            Best = Last = -1f;
            Attempts = Finishes = 0;
            Recent = new List<float>();
        }

        public Segment Copy()
        {
            var s = (Segment)MemberwiseClone();
            s.Recent = Recent?.ToList() ?? new List<float>();
            return s;
        }
    }

    /// <summary>One visible pendulum and its place in its swing, or just a level section that was loaded.</summary>
    public sealed class PendulumState
    {
        public string Path;   // the level section and the object in it, or the section alone
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float? Phase;  // 0 to 1 through its loop; null when it wasn't swinging
    }

    /// <summary>The player at one moment, as a checkpoint saves it, and the pendulums around them.</summary>
    public sealed class State
    {
        public V3 Position, Velocity, Spin;
        public Q4 PlayerRotation = Q4.Identity, CameraRotation = Q4.Identity;
        public List<PendulumState> Pendulums;

        public bool Valid => Position.Finite && Velocity.Finite && Spin.Finite && PlayerRotation.Valid && CameraRotation.Valid;
    }

    /// <summary>The checkpoints file: a tree of folders under one root, plus which checkpoint is the Temp Checkpoint.</summary>
    public class Library
    {
        public const int CurrentVersion = 1;
        public const string TempName = "Temp Checkpoint";

        public int Version = CurrentVersion;
        public string TempCheckpoint;
        public Node Root = new Node { Kind = Node.FolderKind, Id = "root", Name = "Checkpoints", Children = new List<Node>() };

        private Dictionary<string, Node> _byId;
        private Dictionary<string, Node> _parent;

        public static Library Empty() => new Library();

        /// <summary>Rebuilds the lookups; call after any change to the tree.</summary>
        public void Index()
        {
            _byId = new Dictionary<string, Node>();
            _parent = new Dictionary<string, Node>();
            Walk(Root, null);
            void Walk(Node n, Node parent)
            {
                _byId[n.Id] = n;
                if (parent != null) _parent[n.Id] = parent;
                if (n.Children == null) return;
                foreach (var c in n.Children) Walk(c, n);
            }
        }

        public Node Find(string id) => id != null && _byId != null && _byId.TryGetValue(id, out var n) ? n : null;
        public Node Parent(Node n) => n != null && _parent != null && _parent.TryGetValue(n.Id, out var p) ? p : null;
        [JsonIgnore] public Node Temp => Find(TempCheckpoint);
        [JsonIgnore] public IEnumerable<Node> AllCheckpoints => _byId == null ? Enumerable.Empty<Node>() : _byId.Values.Where(n => !n.IsFolder);

        /// <summary>The folders from the root down to <paramref name="n"/> (included when it's a folder).</summary>
        public List<Node> Path(Node n)
        {
            var path = new List<Node>();
            for (var f = n != null && n.IsFolder ? n : Parent(n); f != null; f = Parent(f)) path.Add(f);
            path.Reverse();
            return path;
        }

        public bool Contains(Node folder, Node n)
        {
            for (var p = n; p != null; p = Parent(p)) if (p == folder) return true;
            return false;
        }

        public void Add(Node folder, Node n, int index = -1)
        {
            folder.Children ??= new List<Node>();
            if (index < 0 || index > folder.Children.Count) folder.Children.Add(n);
            else folder.Children.Insert(index, n);
            Index();
        }

        public bool Move(Node n, Node folder, int index, out string error)
        {
            error = null;
            var from = Parent(n);
            if (from == null || folder == null || !folder.IsFolder) { error = "Can't move this."; return false; }
            if (n.IsFolder && Contains(n, folder)) { error = "A folder can't go inside itself."; return false; }
            int old = from.Children.IndexOf(n);
            from.Children.RemoveAt(old);
            if (from == folder && index > old) index--;
            if (index < 0 || index > folder.Children.Count) folder.Children.Add(n);
            else folder.Children.Insert(index, n);
            Index();
            return true;
        }

        /// <summary>One place up (-1) or down (1) within its folder.</summary>
        public bool Shift(Node n, int d)
        {
            var p = Parent(n);
            if (p == null) return false;
            int i = p.Children.IndexOf(n), j = i + d;
            if (j < 0 || j >= p.Children.Count) return false;
            p.Children[i] = p.Children[j];
            p.Children[j] = n;
            return true;
        }

        public bool Delete(Node n)
        {
            var p = Parent(n);
            if (p == null) return false;
            p.Children.Remove(n);
            Index();
            if (Temp == null) TempCheckpoint = null;
            return true;
        }

        public Node SetTemp(State s)
        {
            var t = Temp;
            if (t == null)
            {
                t = Node.Checkpoint(TempName, s);
                Add(Root, t, 0);
                TempCheckpoint = t.Id;
            }
            else t.SetState(s);
            return t;
        }

        /// <summary>Checks a loaded file and repairs what it safely can; throws when it isn't usable.</summary>
        public void Check()
        {
            if (Version > CurrentVersion) throw new FormatException($"The checkpoints file is from a newer version ({Version}).");
            if (Root == null || !Root.IsFolder) throw new FormatException("The checkpoints file has no root folder.");
            var seen = new HashSet<string>();
            Fix(Root);
            void Fix(Node n)
            {
                if (string.IsNullOrEmpty(n.Id) || !seen.Add(n.Id)) n.Id = Node.NewId();
                n.Name ??= n.IsFolder ? "Folder" : "Checkpoint";
                if (n.IsFolder)
                {
                    n.Children ??= new List<Node>();
                    n.Children.RemoveAll(c => c == null);
                    foreach (var c in n.Children) Fix(c);
                }
                else
                {
                    n.Children = null;
                    if (!n.GetState().Valid) throw new FormatException($"Checkpoint '{n.Name}' has an invalid position or rotation.");
                }
            }
            Index();
            if (Temp == null || Temp.IsFolder) TempCheckpoint = null;
        }
    }
}
