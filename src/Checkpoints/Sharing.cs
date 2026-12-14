using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace GTWPracticeMod.Checkpoints
{
    /// <summary>
    /// Export and import: a folder or checkpoint goes into one .practice file (JSON) in exports/, with every segment's
    /// times and the ghost of its best attempt (route and body). Importing adds a copy with fresh ids to a folder,
    /// so it never touches what's already there.
    /// </summary>
    internal static class Sharing
    {
        public const string Extension = ".practice";
        private const string Format = "gtw-practice-checkpoints";
        private const int Version = 1;

        public static string Folder => Path.Combine(Store.Root, "exports");

        private sealed class GhostData
        {
            public string Run;   // the route file, as JSON text
            public string Pose;  // the body file, base64 (may be missing)
        }

        private sealed class Pack
        {
            public string Format;
            public int Version;
            public string ModVersion;
            public Node Root;
            public Dictionary<string, GhostData> Ghosts = new Dictionary<string, GhostData>();
        }

        /// <summary>Writes <paramref name="n"/> (and everything in it) to a new file. Returns the file's name, or null.</summary>
        public static string Export(Node n, out string error)
        {
            error = null;
            try
            {
                var pack = new Pack { Format = Format, Version = Version, ModVersion = Plugin.Version, Root = n };
                foreach (var c in Walk(n).Where(c => !c.IsFolder && c.Segment != null))
                {
                    Ghost.ReadFiles(c.Id, out var run, out var pose);
                    if (run != null) pack.Ghosts[c.Id] = new GhostData { Run = run, Pose = pose != null ? Convert.ToBase64String(pose) : null };
                }
                Directory.CreateDirectory(Folder);
                string name = Safe(n == CheckpointStore.Library.Root ? "All checkpoints" : n.Name);
                string path = Path.Combine(Folder, name + Extension);
                for (int i = 2; File.Exists(path); i++) path = Path.Combine(Folder, $"{name} ({i}){Extension}");
                File.WriteAllText(path, JsonConvert.SerializeObject(pack, Store.Json));
                return Path.GetFileName(path);
            }
            catch (Exception e) { error = "Couldn't export: " + e.Message; return null; }
        }

        /// <summary>The export files there are to import, newest first.</summary>
        public static List<FileInfo> Files()
        {
            try
            {
                var d = new DirectoryInfo(Folder);
                if (!d.Exists) return new List<FileInfo>();
                return d.GetFiles("*" + Extension).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            }
            catch { return new List<FileInfo>(); }
        }

        /// <summary>Adds a copy of the file's folder or checkpoint into <paramref name="into"/>. Returns a summary, or null.</summary>
        public static string Import(string path, Node into, out string error)
        {
            error = null;
            Pack pack;
            try { pack = JsonConvert.DeserializeObject<Pack>(File.ReadAllText(path), Store.Json); }
            catch (Exception e) { error = "That file can't be read: " + e.Message; return null; }
            if (pack == null || pack.Format != Format || pack.Root == null) { error = "That isn't a Practice Mod checkpoints file."; return null; }
            if (pack.Version > Version) { error = "That file is from a newer version of the mod."; return null; }

            // fresh ids, and drop anything broken
            int skipped = 0, checkpoints = 0, ghosts = 0;
            var newIds = new Dictionary<string, string>();
            bool Fix(Node n)
            {
                if (n == null) return false;
                string old = n.Id;
                n.Id = Node.NewId();
                n.Name ??= n.IsFolder ? "Folder" : "Checkpoint";
                if (n.IsFolder)
                {
                    n.Segment = null;
                    n.Children ??= new List<Node>();
                    n.Children.RemoveAll(c => !Fix(c));
                    return true;
                }
                n.Children = null;
                if (!n.GetState().Valid) { skipped++; return false; }
                checkpoints++;
                if (old != null) newIds[old] = n.Id;
                return true;
            }
            var root = pack.Root;
            if (root.Id == "root" || root.Kind == Node.FolderKind && root.Name == "Checkpoints") root.Name = Path.GetFileNameWithoutExtension(path);
            if (!Fix(root)) { error = "The checkpoint in that file is broken."; return null; }

            foreach (var g in pack.Ghosts ?? new Dictionary<string, GhostData>())
            {
                if (!newIds.TryGetValue(g.Key, out var id) || g.Value?.Run == null) continue;
                byte[] pose = null;
                try { if (g.Value.Pose != null) pose = Convert.FromBase64String(g.Value.Pose); } catch { }
                if (Ghost.WriteFiles(id, g.Value.Run, pose)) ghosts++;
            }

            var lib = CheckpointStore.Library;
            lib.Add(into, root, root.IsFolder ? into.Children.TakeWhile(c => c.IsFolder).Count() : -1);
            CheckpointStore.Save();
            string what = root.IsFolder ? $"{root.Name}: {checkpoints} checkpoint{(checkpoints == 1 ? "" : "s")}" : root.Name;
            if (ghosts > 0) what += $", {ghosts} ghost{(ghosts == 1 ? "" : "s")}";
            if (skipped > 0) what += $" ({skipped} broken skipped)";
            return what;
        }

        private static IEnumerable<Node> Walk(Node n)
        {
            yield return n;
            if (n.Children != null) foreach (var c in n.Children) foreach (var d in Walk(c)) yield return d;
        }

        private static string Safe(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim().TrimEnd('.');
            return name.Length == 0 ? "Checkpoints" : name.Length > 60 ? name.Substring(0, 60) : name;
        }
    }
}
