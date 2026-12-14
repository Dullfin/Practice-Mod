using System;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using GTWPracticeMod.Checkpoints;
using GTWPracticeMod.UI;
using HarmonyLib;
using UnityEngine;

namespace GTWPracticeMod
{
    [BepInPlugin(Guid, "Practice Mod", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.Dullfin.PracticeMod";
        public const string Version = "4.0.2";

        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            Store.Load();
            if (!Store.Settings.Migrated)
            {
                Migration.ImportSettings(Store.Settings);
                Store.Settings.Migrated = true;
                Store.Settings.Fill();
                Store.Save();
            }
            CheckpointStore.Load();

            var host = new GameObject("GTWPracticeMod") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(host);
            host.AddComponent<Runner>();

            var harmony = new Harmony(Guid);
            try { harmony.PatchAll(typeof(Plugin).Assembly); }
            catch (Exception e) { Log.LogError("Patching failed (some features won't work): " + e); }

            Log.LogInfo($"Practice Mod {Version} loaded: {CheckpointStore.Library.AllCheckpoints.Count()} checkpoints. " +
                        $"{Store.Settings.Bind(Actions.Menu).Key} opens the menu.");
        }
    }

    /// <summary>The one object that runs everything each frame and draws the menu and overlays.</summary>
    internal sealed class Runner : MonoBehaviour
    {
        private Isto.GTW.Player.PlayerController _player;
        private bool _cursorTaken, _oldVisible, _imported;
        private CursorLockMode _oldLock;

        private void Update()
        {
            try
            {
                OldMod.Check();
                bool wasCapturing = Capture.Active; // the key that ends a rebind mustn't also do its usual job
                Ui.UpdateInput(Menu.Open || OldMod.Show);
                Capture.Update();
                Bind.Track();
                if (!wasCapturing && !Capture.Active && !OldMod.Show)
                {
                    Menu.UpdateKeys();
                    Hotkeys();
                }
                if (Menu.Open || Pause.GameMenuShown || OldMod.Show) Rewind.Cancel();

                GameHooks.BlockGameInput = Menu.Open || OldMod.Show || Time.frameCount <= Menu.EscClosedAt + 1;
                GameHooks.SyncPadMode(GameHooks.BlockGameInput, Ui.PadMode);
                PauseGameUi(GameHooks.BlockGameInput);
                // a teleport has to load the level around the new spot, which the pause would hold up
                Pause.Update((Menu.Open || OldMod.Show) && !Teleporter.Loading, Store.Settings.PauseWithMenu);

                var p = GameHooks.Player;
                if (!ReferenceEquals(p, _player))
                {
                    if (_player is object) { Teleporter.Reset(); Noclip.Reset(); Ghost.PlayerChanged(); Segments.Stop(); }
                    _player = p;
                    if (p != null && !_imported && Migration.Report.Count > 0) { _imported = true; Toast.Show("Imported your Practice Mod checkpoints and binds"); }
                }
                Teleporter.Update();
                Segments.Update();
                if (!Pause.GameMenuShown) Noclip.Update();
                PhysicsMods.Update();
                LinePrediction.Update();
                Menu.Wheel();
                Store.Tick(Time.unscaledTime);
                CheckpointStore.Tick(Time.unscaledTime);
            }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }

        /// <summary>The action binds. With the menu open only the checkpoint keys work (and never while typing).</summary>
        private static void Hotkeys()
        {
            if (GameHooks.Player == null || Pause.GameMenuShown || GUIUtility.keyboardControl != 0) return;
            var s = Store.Settings;
            bool menu = Menu.Open;
            bool Pressed(string id)
            {
                var b = s.Bind(id);
                return menu ? b.Key.Pressed() | b.AltKey.Pressed() : b.Pressed();
            }
            if (Pressed(Actions.SetCheckpoint)) CheckpointStore.SetTempCheckpoint();
            if (Pressed(Actions.Teleport) && CheckpointStore.Teleport() && menu && s.CloseMenuAfterTeleport) Menu.Toggle();
            if (menu) return;
            if (Pressed(Actions.Noclip)) Noclip.Toggle();
            if (Pressed(Actions.SlowMotion)) SlowMotion.Toggle();
            if (Pressed(Actions.Physics)) PhysicsMods.Toggle();
            if (Pressed(Actions.ClimbHelper)) ClimbHelper.Toggle();
            if (Pressed(Actions.LinePrediction)) LinePrediction.Toggle();
            if (Pressed(Actions.Watch)) Watch.ToggleHud();
            if (Pressed(Actions.SegmentEnd)) Segments.SetEndHere();
            if (Pressed(Actions.Trail)) Trail.Toggle();
            var rw = s.Bind(Actions.Rewind);
            Rewind.Update(rw.Pressed(), rw.Held());
        }

        private void FixedUpdate()
        {
            try { Teleporter.FixedUpdate(); Rewind.Record(); Trail.Record(); }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }

        private void LateUpdate()
        {
            try
            {
                SlowMotion.Apply();
                ClimbHelper.LateUpdate();
                Ghost.LateUpdate();
                if (Watch.Needed) Watch.Sample();
            }
            catch (Exception e) { Plugin.Log.LogError(e); }

            // the game locks the cursor while playing; free it while the menu needs the mouse
            bool want = Menu.Open || OldMod.Show;
            if (want)
            {
                if (!_cursorTaken) { _oldLock = Cursor.lockState; _oldVisible = Cursor.visible; _cursorTaken = true; }
                if (Ui.PadMode) Cursor.visible = false;
                else { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            }
            else if (_cursorTaken)
            {
                Cursor.lockState = _oldLock;
                Cursor.visible = _oldVisible;
                _cursorTaken = false;
            }
        }

        private void OnGUI()
        {
            try
            {
                Theme.Ensure();
                var old = GUI.skin;
                GUI.skin = Theme.Skin;
                GUI.depth = -110; // above GTW Speedrun Tools' overlays (-100)
                Watermark();
                if (GameHooks.Player != null && !Pause.GameMenuShown) { Segments.DrawZone(); Ghost.Draw(); Trail.Draw(); LinePrediction.Draw(); Rewind.Draw(); ClimbHelper.Draw(); Segments.DrawTimer(); }
                if (Store.Settings.WatchHud && !OldMod.Show && !Pause.GameMenuShown) Watch.DrawHud();
                if (OldMod.Show) OldMod.Draw();
                else Menu.Draw();
                Toast.Draw();
                GUI.skin = old;
            }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }

        private static GUIStyle _mark, _markShadow;

        /// <summary>
        /// "Practice Mod" in the bottom-right corner at all times, as the original mod did, so a screenshot or
        /// recording shows the mod was running.
        /// </summary>
        private static void Watermark()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (_mark == null || _mark.font != Theme.Sans)
            {
                _mark = new GUIStyle { font = Theme.Sans, fontSize = 14, alignment = TextAnchor.LowerRight, normal = { textColor = new Color(1f, 1f, 1f, 0.85f) } };
                _markShadow = new GUIStyle(_mark) { normal = { textColor = new Color(0f, 0f, 0f, 0.6f) } };
            }
            var r = new Rect(Screen.width - 220, Screen.height - 30, 200, 22);
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), "Practice Mod", _markShadow);
            GUI.Label(r, "Practice Mod", _mark);
        }

        private void OnApplicationQuit()
        {
            Store.Flush();
            CheckpointStore.Flush();
            SlowMotion.Restore();
            PhysicsMods.Restore();
        }

        private static UnityEngine.EventSystems.EventSystem _pausedUi;

        /// <summary>Runs <paramref name="a"/> with the game's UI switched back on (closing its menu needs EventSystem.current).</summary>
        public static void WithGameUi(Action a)
        {
            var es = _pausedUi;
            if (es != null) es.enabled = true;
            try { a(); }
            finally { if (es != null && ReferenceEquals(_pausedUi, es)) es.enabled = false; }
        }

        /// <summary>Clicks on the menu would also land on the game's menus underneath; its UI is off meanwhile.</summary>
        private static void PauseGameUi(bool pause)
        {
            if (pause)
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                if (es != null && es.enabled) { es.enabled = false; _pausedUi = es; }
            }
            else if (!ReferenceEquals(_pausedUi, null))
            {
                if (_pausedUi != null) _pausedUi.enabled = true;
                _pausedUi = null;
            }
        }
    }
}
