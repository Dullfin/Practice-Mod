using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using GTWPracticeMod.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>Everything the mod's keys and buttons can do.</summary>
    internal static class Actions
    {
        public const string Menu = "menu", Noclip = "noclip", NoclipUp = "noclipUp", NoclipDown = "noclipDown",
            NoclipFast = "noclipFast", Teleport = "teleport", SetCheckpoint = "setCheckpoint", SlowMotion = "slowMotion",
            Physics = "physics", ClimbHelper = "climbHelper", LinePrediction = "linePrediction", Watch = "watch", SegmentEnd = "segmentEnd", Rewind = "rewind", Trail = "trail";

        /// <summary>In the order the binds table lists them.</summary>
        public static readonly string[] All =
            { Menu, SetCheckpoint, Teleport, Noclip, NoclipUp, NoclipDown, NoclipFast, SlowMotion, Physics, ClimbHelper, LinePrediction, Watch, SegmentEnd, Rewind, Trail };

        public static string Name(string id)
        {
            switch (id)
            {
                case Menu: return "Open / close this menu";
                case SetCheckpoint: return "Save the Temp Checkpoint";
                case Teleport: return "Teleport to the selected checkpoint";
                case Noclip: return "Noclip on / off";
                case NoclipUp: return "Noclip: fly up";
                case NoclipDown: return "Noclip: fly down";
                case NoclipFast: return "Noclip: fly faster (hold)";
                case SlowMotion: return "Slow motion on / off";
                case Physics: return "Physics changes on / off";
                case ClimbHelper: return "Climb helper on / off";
                case LinePrediction: return "Line prediction on / off";
                case Watch: return "Watch on screen on / off";
                case SegmentEnd: return "Set segment end here";
                case Rewind: return "Rewind (tap, or hold to go further)";
                case Trail: return "Trail on / off";
                default: return id;
            }
        }

        /// <summary>The defaults the original Practice Mod shipped with.</summary>
        public static ActionBinds Default(string id)
        {
            switch (id)
            {
                case Menu: return ActionBinds.Of(KeyCode.Tab);
                case SetCheckpoint: return ActionBinds.Of(KeyCode.C);
                case Teleport: return ActionBinds.Of(KeyCode.O);
                case Noclip: return ActionBinds.Of(KeyCode.N);
                case NoclipUp: return ActionBinds.Of(KeyCode.Space);
                case NoclipDown: return ActionBinds.Of(KeyCode.LeftControl);
                case NoclipFast: return ActionBinds.Of(KeyCode.LeftShift);
                case SlowMotion: return ActionBinds.Of(KeyCode.P);
                case Physics: return ActionBinds.Of(KeyCode.K);
                case Rewind: return ActionBinds.Of(KeyCode.B);
                default: return new ActionBinds();
            }
        }

        /// <summary>Held keys (the noclip flying keys) are read while held, not as presses.</summary>
        public static bool IsHeld(string id) => id == NoclipUp || id == NoclipDown || id == NoclipFast;
    }

    /// <summary>An action's binds: a key, a second key, and a controller button (each may be a chord).</summary>
    public class ActionBinds
    {
        public Bind Key = new Bind();
        public Bind AltKey = new Bind();
        public Bind Pad = new Bind();

        public static ActionBinds Of(KeyCode key) => new ActionBinds { Key = Bind.Of(key) };

        public IEnumerable<Bind> All() { yield return Key; yield return AltKey; yield return Pad; }

        public bool Pressed() => Key.Pressed() | AltKey.Pressed() | Pad.Pressed();

        /// <summary>Held: every key of one bind is down. Modifiers aren't checked, so Shift-flying still flies up.</summary>
        public bool Held() => Key.Held() || AltKey.Held() || Pad.Held();
    }

    /// <summary>One physics value the mod can override.</summary>
    public class PhysicsValue
    {
        public bool On;
        public float Value;
    }

    internal sealed class PhysicsSpec
    {
        public string Id, Name, Format;
        public float Default, Min, Max;
        public PhysicsSpec(string id, string name, float def, float min, float max, string format = "0.0")
        { Id = id; Name = name; Default = def; Min = min; Max = max; Format = format; }

        public static readonly PhysicsSpec[] All =
        {
            new PhysicsSpec("gravity", "Gravity", 9.8f, 0f, 20f),
            new PhysicsSpec("maxGravityAngle", "Max gravity angle", 25f, 0f, 90f),
            new PhysicsSpec("maxTorque", "Max torque", 60f, 10f, 200f),
            new PhysicsSpec("acceleration", "Acceleration", 200f, 10f, 400f),
            new PhysicsSpec("friction", "Friction", 1f, 0f, 2f, "0.00"),
            new PhysicsSpec("drag", "Drag", 0.01f, 0f, 0.1f, "0.000"),
            new PhysicsSpec("constantSpeed", "Constant speed", 10f, 1f, 60f),
            new PhysicsSpec("grabDrag", "Grab drag", 5f, 0f, 20f),
            new PhysicsSpec("groundBounce", "Bounciness", 0.5f, 0f, 1f, "0.00"),
            new PhysicsSpec("airBounce", "Air bounciness", 0.5f, 0f, 1f, "0.00"),
            new PhysicsSpec("ballRadius", "Ball radius", 0.25f, 0.1f, 1f, "0.00"),
        };
    }

    /// <summary>Which models show: the player, the physics ball, or both.</summary>
    internal static class Models
    {
        public const string Player = "player", Both = "both", Ball = "ball";
    }

    public class Settings
    {
        public int Version = 1;
        /// <summary>The first-run import from the original Practice Mod has run (whether or not it found anything).</summary>
        public bool Migrated;

        public Dictionary<string, ActionBinds> Binds = new Dictionary<string, ActionBinds>();

        // teleporting
        public bool FreezeAfterTeleport = true;
        public bool SnapCameraAfterTeleport = true;
        public bool RestorePendulumsAfterTeleport = true;
        public bool CloseMenuAfterTeleport = true;
        public string SelectedCheckpoint;

        // movement
        public float NoclipSpeed = 10f;
        public float NoclipFastMultiplier = 3f;
        public float SlowMotionScale = 0.5f;
        public bool RagdollDisabled;
        public string Models = GTWPracticeMod.Models.Player;

        // physics
        public bool PhysicsOn;
        public Dictionary<string, PhysicsValue> Physics = new Dictionary<string, PhysicsValue>();

        // trail
        public bool TrailOn;
        public float TrailSeconds = 5f;
        public bool TrailSpeedColours = true;
        public float TrailTopSpeed = 30f;
        public bool TrailKeepPrevious = true;

        // rewind
        public bool RewindOn = true;
        public float RewindSeconds = 10f;
        public float RewindTap = 2f;
        public bool RewindFreeze = true;

        // segment practice
        public bool SegmentRepeat = true;
        public float SegmentRepeatDelay = 0.75f;
        public bool SegmentShowTimer = true;
        public bool SegmentShowZone = true;
        public bool GhostOn = true;
        public bool GhostShowPath = true;
        public bool GhostDelta = true;
        public bool GhostBody = true;

        /// <summary>Watch paths in order; null means the starting list.</summary>
        public List<string> Watches;
        public string WatchGraph;
        public bool WatchHud;
        public bool WatchHudGraph = true;
        public float WatchX = -1f, WatchY = -1f; // top-left as fractions of the screen; -1 = the starting place

        /// <summary>Draw the predicted flight line (from GTW TAS Tools).</summary>
        public bool LinePrediction;

        // climb helper
        public bool ClimbHelper;
        public bool ClimbOnlyWhenClimbing = true;
        public float ClimbX = 0.5f, ClimbY = 0.72f, ClimbScale = 1f;

        // the menu window: top-left as a fraction of the screen (-1: centred), size multiplier, height in board units
        public bool PauseWithMenu;
        public bool HideImportNote;               // the "brought over" note on the Settings tab
        /// <summary>"right" / "left": a full-height panel on that side; "float": a movable window.</summary>
        public string MenuDock = "right";
        /// <summary>The docked panel's width in board units.</summary>
        public float MenuDockWidth = 460f;
        /// <summary>The docked panel's size multiplier (the floating window has MenuZoom).</summary>
        public float MenuPanelZoom = 0.8f;
        public float MenuX = -1f, MenuY = -1f, MenuZoom = 1f, MenuHeight = 717f;
        public string MenuTab = "checkpoints";
        /// <summary>The original Practice Mod DLL the player chose to keep running alongside (not asked about again).</summary>
        public string KeepOldMod;

        public ActionBinds Bind(string action)
        {
            if (!Binds.TryGetValue(action, out var b) || b == null) Binds[action] = b = Actions.Default(action);
            b.Key ??= new Bind(); b.AltKey ??= new Bind(); b.Pad ??= new Bind();
            return b;
        }

        public PhysicsValue Phys(string id)
        {
            if (!Physics.TryGetValue(id, out var v) || v == null)
                Physics[id] = v = new PhysicsValue { Value = PhysicsSpec.All.First(s => s.Id == id).Default };
            return v;
        }

        public void Fill()
        {
            foreach (var a in Actions.All) Bind(a);
            foreach (var p in PhysicsSpec.All) Phys(p.Id);
            if (Models != GTWPracticeMod.Models.Player && Models != GTWPracticeMod.Models.Both && Models != GTWPracticeMod.Models.Ball)
                Models = GTWPracticeMod.Models.Player;
        }
    }

    /// <summary>The settings file, <c>BepInEx/config/GTWPracticeMod/settings.json</c>, saved half a second after a change.</summary>
    internal static class Store
    {
        public static string Root => Path.Combine(Paths.ConfigPath, "GTWPracticeMod");
        public static string SettingsFile => Path.Combine(Root, "settings.json");

        public static Settings Settings = new Settings();
        /// <summary>No settings file existed at startup: the first run, when the old Practice Mod is imported.</summary>
        public static bool FirstRun { get; private set; }

        internal static readonly JsonSerializerSettings Json = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            Converters = { new StringEnumConverter() },
        };

        private static bool _dirty;
        private static float _nextWrite;

        public static void Load()
        {
            FirstRun = !File.Exists(SettingsFile);
            try
            {
                if (!FirstRun) Settings = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(SettingsFile), Json) ?? new Settings();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Could not read settings.json, using defaults: " + e.Message);
                try { File.Copy(SettingsFile, SettingsFile + ".damaged", true); } catch { }
                Settings = new Settings { Migrated = true }; // a damaged file is not a first run: don't import over it
            }
            Settings.Fill();
        }

        public static void Mark() => _dirty = true;

        public static void Tick(float now)
        {
            if (!_dirty || now < _nextWrite) return;
            _nextWrite = now + 0.5f;
            Save();
        }

        public static void Flush() { if (_dirty) Save(); }

        public static void Save()
        {
            _dirty = false;
            try
            {
                Directory.CreateDirectory(Root);
                SafeFile.Write(SettingsFile, JsonConvert.SerializeObject(Settings, Json));
            }
            catch (Exception e) { Plugin.Log.LogError("Could not save settings: " + e.Message); }
        }
    }

    /// <summary>Writes through a temporary file, so a crash mid-write never leaves half a file behind.</summary>
    internal static class SafeFile
    {
        public static void Write(string path, string text, string backup = null)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, backup);
            else File.Move(tmp, path);
        }
    }
}
