using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using GTWPracticeMod.Checkpoints;
using GTWPracticeMod.UI;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Motion = GTWPracticeMod.Checkpoints.Motion;

namespace GTWPracticeMod
{
    /// <summary>
    /// The first run brings over what the original Practice Mod (finn_the_leech's) saved. Its files are only read,
    /// never changed, so it keeps working if it's put back.
    ///
    /// Checkpoints, in order of preference:
    ///  • 3.x: <c>config/PracticeMod/checkpoints-v2.json</c> (or its <c>.bak</c>): folders, order, the Temp
    ///    Checkpoint and every teleport option;
    ///  • 1.x/2.x: <c>customcheckpoints.txt</c> (in <c>config/PracticeMod/</c> or <c>config/</c>), one checkpoint
    ///    per line: name, position, velocity, [spin,] player rotation, camera rotation.
    /// Binds and settings:
    ///  • 3.x: <c>com.palmblom.practicemod.cfg</c>, two slots per action, each a key ("Key:Tab"), a controller
    ///    button ("JoyBtn:3:Y") or a controller axis ("JoyAxis:5:+:Right Trigger +");
    ///  • 1.x: <c>com.Palmblom.SpeedrunPracticeMod.cfg</c>, a key and a controller button (Unity's JoystickButtonN)
    ///    per action.
    /// </summary>
    internal static class Migration
    {
        private static string Config => Paths.ConfigPath;
        private static string V3Json => Path.Combine(Config, "PracticeMod", "checkpoints-v2.json");
        private static string[] Csv => new[] { Path.Combine(Config, "PracticeMod", "customcheckpoints.txt"), Path.Combine(Config, "customcheckpoints.txt") };
        private static string V3Cfg => Path.Combine(Config, "com.palmblom.practicemod.cfg");
        private static string V1Cfg => Path.Combine(Config, "com.Palmblom.SpeedrunPracticeMod.cfg");

        /// <summary>What the import brought over, for the first-run message.</summary>
        public static readonly List<string> Report = new List<string>();

        // ---------- checkpoints ----------

        /// <summary>The old checkpoints as a new library, or null when there are none.</summary>
        public static Library ImportCheckpoints()
        {
            foreach (var path in new[] { V3Json, V3Json + ".bak" })
            {
                if (!File.Exists(path)) continue;
                try
                {
                    var lib = FromV3(JObject.Parse(File.ReadAllText(path)));
                    int n = lib.AllCheckpoints.Count();
                    Note($"Imported {n} checkpoints from {Rel(path)}.");
                    return lib;
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Couldn't import {Rel(path)}: {e.Message}"); }
            }
            foreach (var path in Csv)
            {
                if (!File.Exists(path)) continue;
                try
                {
                    var lib = FromCsv(path, out int skipped);
                    int n = lib.AllCheckpoints.Count();
                    Note($"Imported {n} checkpoints from {Rel(path)}" + (skipped > 0 ? $" ({skipped} unreadable lines skipped)." : "."));
                    return lib;
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Couldn't import {Rel(path)}: {e.Message}"); }
            }
            return null;
        }

        private static Library FromV3(JObject o)
        {
            int version = (int?)o["schemaVersion"] ?? 0;
            if (version != 2) throw new FormatException("unknown schema version " + version);
            string rootId = (string)o["rootFolderId"];
            string tempId = (string)o["quickCheckpointId"];

            var folders = new Dictionary<string, JObject>();
            foreach (JObject f in (JArray)o["folders"] ?? new JArray()) { var id = (string)f["id"]; if (id != null) folders[id] = f; }
            var points = new Dictionary<string, JObject>();
            foreach (JObject c in (JArray)o["checkpoints"] ?? new JArray()) { var id = (string)c["id"]; if (id != null) points[id] = c; }
            if (rootId == null || !folders.ContainsKey(rootId)) throw new FormatException("no root folder");

            var lib = Library.Empty();
            var placed = new HashSet<string>();
            var rootJson = folders[rootId];
            lib.Root.Freeze = Over((string)rootJson["freezeAfterTeleport"]);
            lib.Root.SnapCamera = Over((string)rootJson["snapCamera"]);
            Fill(lib.Root, rootId);

            void Fill(Node into, string folderId)
            {
                if (!placed.Add(folderId)) return; // a loop: stop
                var order = new List<(string kind, string id)>();
                foreach (JObject e in (JArray)folders[folderId]["childOrder"] ?? new JArray())
                    order.Add(((string)e["kind"], (string)e["id"]));
                // entries some old saves left out of childOrder go at the end, as the old mod did
                foreach (var kv in folders) if ((string)kv.Value["parentFolderId"] == folderId && !order.Any(x => x.id == kv.Key)) order.Add(("Folder", kv.Key));
                foreach (var kv in points) if ((string)kv.Value["parentFolderId"] == folderId && !order.Any(x => x.id == kv.Key)) order.Add(("Checkpoint", kv.Key));

                foreach (var (kind, id) in order)
                {
                    if (id == null) continue;
                    if (kind == "Folder" && folders.TryGetValue(id, out var f) && !placed.Contains(id))
                    {
                        var node = new Node
                        {
                            Kind = Node.FolderKind, Id = id, Name = (string)f["name"] ?? "Folder", Children = new List<Node>(),
                            Freeze = Over((string)f["freezeAfterTeleport"]), SnapCamera = Over((string)f["snapCamera"]),
                        };
                        into.Children.Add(node);
                        Fill(node, id);
                    }
                    else if (kind == "Checkpoint" && points.TryGetValue(id, out var c) && placed.Add(id))
                    {
                        var node = CheckpointFrom(c);
                        if (node != null) into.Children.Add(node);
                        else Plugin.Log.LogWarning($"Skipped checkpoint '{(string)c["name"]}': invalid position or rotation.");
                    }
                }
            }

            lib.Index();
            if (tempId != null && lib.Find(tempId) is Node temp && !temp.IsFolder)
            {
                lib.TempCheckpoint = tempId;
                if (temp.Name == "Quick Checkpoint") temp.Name = Library.TempName; // its name in older 3.x saves
            }
            return lib;
        }

        private static Node CheckpointFrom(JObject c)
        {
            var s = c["state"] as JObject;
            var t = c["teleport"] as JObject;
            if (s == null) return null;
            var state = new State
            {
                Position = Vec(s["position"]),
                PlayerRotation = Quat(s["playerRotation"]),
                CameraRotation = Quat(s["cameraRotation"]),
                Velocity = Vec(s["linearVelocity"]),
                Spin = Vec(s["angularVelocity"]),
            };
            if (!state.Valid) return null;
            var n = Node.Checkpoint((string)c["name"] ?? "Checkpoint", state);
            n.Id = (string)c["id"] ?? n.Id;
            if (t != null)
            {
                n.Freeze = Over((string)t["freezeAfterTeleport"]);
                n.SnapCamera = Over((string)t["snapCamera"]);
                n.VelocityMode = Mode((string)t["linearVelocityMode"]);
                n.CustomVelocity = Vec(t["customLinearVelocity"]);
                n.SpinMode = Mode((string)t["angularVelocityMode"]);
                n.CustomSpin = Vec(t["customAngularVelocity"]);
                if (!n.CustomVelocity.Finite) { n.CustomVelocity = default; if (n.VelocityMode == Motion.Custom) n.VelocityMode = Motion.Saved; }
                if (!n.CustomSpin.Finite) { n.CustomSpin = default; if (n.SpinMode == Motion.Custom) n.SpinMode = Motion.Saved; }
            }
            return n;
        }

        private static V3 Vec(JToken t) => t == null ? default : new V3((float?)t["x"] ?? 0f, (float?)t["y"] ?? 0f, (float?)t["z"] ?? 0f);
        private static Q4 Quat(JToken t) => t == null ? Q4.Identity : new Q4((float?)t["x"] ?? 0f, (float?)t["y"] ?? 0f, (float?)t["z"] ?? 0f, (float?)t["w"] ?? 1f);
        private static Toggle Over(string v) => v == "Always" ? Toggle.On : v == "Never" ? Toggle.Off : Toggle.Inherit;
        private static Motion Mode(string v) => v == "Zero" ? Motion.Stop : v == "PreserveCurrent" ? Motion.Keep : v == "Custom" ? Motion.Custom : Motion.Saved;

        private static Library FromCsv(string path, out int skipped)
        {
            var lib = Library.Empty();
            var folder = Node.Folder("Imported Checkpoints");
            lib.Root.Children.Add(folder);
            skipped = 0;
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.Trim().Length == 0) continue;
                var parts = line.Split(',');
                string name = parts[0].Trim();
                var v = new float[parts.Length];
                bool ok = name.Length > 0 && (parts.Length == 15 || parts.Length == 18);
                for (int i = 1; ok && i < parts.Length; i++) ok = float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]);
                if (!ok) { skipped++; continue; }
                bool spin = parts.Length == 18; // later versions put the spin in front of the rotations
                var state = new State
                {
                    Position = new V3(v[1], v[2], v[3]),
                    Velocity = new V3(v[4], v[5], v[6]),
                    Spin = spin ? new V3(v[7], v[8], v[9]) : default,
                    PlayerRotation = Q(spin ? 10 : 7),
                    CameraRotation = Q(spin ? 14 : 11),
                };
                Q4 Q(int i) => new Q4(v[i], v[i + 1], v[i + 2], v[i + 3]);
                if (!state.Valid) { skipped++; continue; }
                folder.Children.Add(Node.Checkpoint(name, state));
            }
            lib.Index();
            return lib;
        }

        // ---------- binds and settings ----------

        /// <summary>Copies the old binds and settings into <paramref name="s"/>. Returns false when there were none.</summary>
        public static bool ImportSettings(Settings s)
        {
            try
            {
                if (File.Exists(V3Cfg)) { FromV3Cfg(Cfg(V3Cfg), s); Note($"Imported binds and settings from {Rel(V3Cfg)}."); return true; }
                if (File.Exists(V1Cfg)) { FromV1Cfg(Cfg(V1Cfg), s); Note($"Imported binds from {Rel(V1Cfg)}."); return true; }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't import the old Practice Mod's settings: " + e.Message); }
            return false;
        }

        private static readonly Dictionary<string, string> V3Actions = new Dictionary<string, string>
        {
            { "Menu", Actions.Menu }, { "Noclip", Actions.Noclip }, { "NoclipUp", Actions.NoclipUp }, { "NoclipDown", Actions.NoclipDown },
            { "NoclipFast", Actions.NoclipFast }, { "Teleport", Actions.Teleport }, { "TimeScale", Actions.SlowMotion },
            { "TempCheckpoint", Actions.SetCheckpoint }, { "PhysicsMod", Actions.Physics },
        };

        private static void FromV3Cfg(Dictionary<string, Dictionary<string, string>> cfg, Settings s)
        {
            if (cfg.TryGetValue("Keybinds", out var keys))
                foreach (var kv in V3Actions)
                {
                    var b = new ActionBinds();
                    for (int slot = 1; slot <= 2; slot++)
                        if (keys.TryGetValue(kv.Key + "Binding" + slot, out var value)) Place(b, ParseV3(value, kv.Key), kv.Key);
                    // an action the old file has no entries for keeps its default
                    if (keys.ContainsKey(kv.Key + "Binding1") || keys.ContainsKey(kv.Key + "Binding2")) s.Binds[kv.Value] = b;
                }

            var set = cfg.TryGetValue("Settings", out var x) ? x : new Dictionary<string, string>();
            Bool(set, "FreezeTimeWhileMenuOpen", v => s.PauseWithMenu = v);
            Bool(set, "KeepNoclipAfterTeleport", v => s.FreezeAfterTeleport = v);
            Bool(set, "SnapCameraAfterTeleport", v => s.SnapCameraAfterTeleport = v);
            Bool(set, "CloseMenuAfterTeleport", v => s.CloseMenuAfterTeleport = v);
            Bool(set, "UiOnRightSide", v => s.MenuDock = v ? "right" : "left");
            Float(set, "NoclipSpeed", v => s.NoclipSpeed = v);
            Float(set, "NoclipFastMultiplier", v => s.NoclipFastMultiplier = v);
            Float(set, "SlowMotionScale", v => s.SlowMotionScale = v);

            var player = cfg.TryGetValue("Player", out var pl) ? pl : new Dictionary<string, string>();
            Bool(player, "RagdollDisabled", v => s.RagdollDisabled = v);
            if (player.TryGetValue("PlayerBallDisplayMode", out var mode))
                s.Models = mode == "BallOnly" ? Models.Ball : mode == "PlayerAndBall" ? Models.Both : Models.Player;
            else Bool(player, "BallVisualizerEnabled", v => s.Models = v ? Models.Ball : Models.Player);

            var phys = cfg.TryGetValue("Physics", out var ph) ? ph : new Dictionary<string, string>();
            Bool(phys, "PhysicsEnabled", v => s.PhysicsOn = v);
            foreach (var (old, id) in new[] { ("Gravity", "gravity"), ("MaxGravityAngle", "maxGravityAngle"), ("MaxTorque", "maxTorque"),
                ("Acceleration", "acceleration"), ("Friction", "friction"), ("Drag", "drag"), ("ConstantSpeed", "constantSpeed"),
                ("GrabAbilityDrag", "grabDrag"), ("GroundBounciness", "groundBounce"), ("AirBounciness", "airBounce"), ("BallRadius", "ballRadius") })
            {
                var pv = s.Phys(id);
                Bool(phys, old + "Enabled", v => pv.On = v);
                Float(phys, old, v => pv.Value = v);
            }
        }

        /// <summary>A 3.x binding slot as a key or pad bind, or null for none (or one that has no equivalent here).</summary>
        private static Bind ParseV3(string v, string action)
        {
            v = v?.Trim() ?? "";
            if (v == "" || v == "None") return null;
            if (v.StartsWith("Key:"))
                return Enum.TryParse(v.Substring(4), out KeyCode k) && k != KeyCode.None ? Bind.Of(k) : null;
            bool axis = v.StartsWith("JoyAxis:");
            if (!axis && !v.StartsWith("JoyBtn:")) return null;
            var parts = v.Split(new[] { ':' }, axis ? 4 : 3);
            string name = parts[parts.Length - 1].Trim();
            if (axis)
            {
                // triggers were axes; they're buttons here. Stick directions have no equivalent.
                bool positive = parts.Length > 2 && parts[2] == "+";
                string bare = name.TrimEnd('+', '-', ' ');
                int l = UI.Pad.FromName(bare);
                if (positive && (l == UI.Pad.L2 || l == UI.Pad.R2)) return Bind.Of(UI.Pad.Key(l));
                Note($"{action}: the controller axis \"{name}\" has no equivalent here, so that bind was left out.");
                return null;
            }
            int b = UI.Pad.FromName(name);
            if (b >= 0) return Bind.Of(UI.Pad.Key(b));
            Note($"{action}: the controller button \"{name}\" couldn't be matched, so that bind was left out.");
            return null;
        }

        private static void Place(ActionBinds into, Bind b, string action)
        {
            if (b == null) return;
            if (Bind.IsPad(b.Trigger))
            {
                if (into.Pad.Empty) into.Pad = b;
                else Note($"{action}: a second controller bind ({b}) was left out; one controller bind per action here.");
            }
            else if (into.Key.Empty) into.Key = b;
            else if (into.AltKey.Empty) into.AltKey = b;
        }

        private static void FromV1Cfg(Dictionary<string, Dictionary<string, string>> cfg, Settings s)
        {
            if (!cfg.TryGetValue("Controls", out var c)) return;
            foreach (var (name, id) in new[] { ("Menu", Actions.Menu), ("Noclip", Actions.Noclip), ("Teleport", Actions.Teleport),
                ("TimeScale", Actions.SlowMotion), ("TempCheckpoint", Actions.SetCheckpoint), ("PhysicsMod", Actions.Physics) })
            {
                var b = new ActionBinds();
                if (c.TryGetValue(name + "Key", out var k) && Enum.TryParse(k, true, out KeyCode key) && key != KeyCode.None && !Bind.IsPad(key)) b.Key = Bind.Of(key);
                // JoystickButtonN is Unity's Xbox numbering, the same numbering pad binds use here
                if (c.TryGetValue("Controller" + name + "Key", out var p) && Enum.TryParse(p, true, out KeyCode pad) && Bind.IsPad(pad)) b.Pad = Bind.Of(UI.Pad.Key(UI.Pad.Logical(pad)));
                if (c.ContainsKey(name + "Key") || c.ContainsKey("Controller" + name + "Key")) s.Binds[id] = b;
            }
        }

        // ---------- helpers ----------

        private static void Note(string text)
        {
            Report.Add(text);
            Plugin.Log.LogInfo("Import: " + text);
        }

        private static string Rel(string path) => path.StartsWith(Paths.BepInExRootPath) ? path.Substring(Paths.BepInExRootPath.Length).TrimStart('\\', '/') : path;

        private static void Bool(Dictionary<string, string> d, string key, Action<bool> set)
        {
            if (d.TryGetValue(key, out var v) && bool.TryParse(v, out bool b)) set(b);
        }

        private static void Float(Dictionary<string, string> d, string key, Action<float> set)
        {
            if (d.TryGetValue(key, out var v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && Num.Finite(f)) set(f);
        }

        /// <summary>A BepInEx .cfg file: section → key → value.</summary>
        private static Dictionary<string, Dictionary<string, string>> Cfg(string path)
        {
            var all = new Dictionary<string, Dictionary<string, string>>();
            var section = new Dictionary<string, string>();
            all[""] = section;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    string name = line.Substring(1, line.Length - 2).Trim();
                    if (!all.TryGetValue(name, out section)) all[name] = section = new Dictionary<string, string>();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq > 0) section[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return all;
        }
    }
}
