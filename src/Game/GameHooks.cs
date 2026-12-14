using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Isto.Core.Inputs;
using Isto.GTW.Camera;
using UnityEngine;
using GamePlayer = Isto.GTW.Player.PlayerController;

namespace GTWPracticeMod
{
    /// <summary>
    /// Input and cursor handling while the menu is open (as in GTW Speedrun Tools): the player and camera get no
    /// input, the game's mouse/controller mode follows the menu's, and the cursor is left free.
    /// </summary>
    internal static class GameHooks
    {
        public static GamePlayer Player => GamePlayer.CurrentPlayer;

        public static bool Loading { get { try { return Isto.Core.Game.GameState.CurrentlyLoading; } catch { return false; } } }

        /// <summary>True while the menu is open: the player and camera get no input.</summary>
        public static bool BlockGameInput;
        internal static bool Bypass; // set while we read the real controls ourselves

        private static bool Block => BlockGameInput && !Bypass;

        /// <summary>The game's UI axes (stick / WASD) for the menu, which work while the game's input is blocked.</summary>
        public static Vector2 MenuAxes()
        {
            var c = Player != null ? Player.InputControls : null;
            if (c == null) return Vector2.zero;
            Bypass = true;
            try { return new Vector2(c.GetAxis(Controls.MovementAxis.UIHorizontal), c.GetAxis(Controls.MovementAxis.UIVertical)); }
            catch { return Vector2.zero; }
            finally { Bypass = false; }
        }

        private static bool? _gamePadMode;

        /// <summary>Puts the game in the same mouse or controller mode as the menu, so the two never fight over the cursor.</summary>
        public static void SyncPadMode(bool open, bool pad)
        {
            if (!open) { _gamePadMode = null; return; }
            if (_gamePadMode == pad) return;
            _gamePadMode = pad;
            var c = Player != null ? Player.InputControls as Controls : null;
            if (c == null) c = UnityEngine.Object.FindAnyObjectByType<Controls>();
            if (c == null || c.UsingJoystick() == pad) return;
            try { AccessTools.Method(typeof(Controls), "SetUseJoystick", new[] { typeof(bool) })?.Invoke(c, new object[] { pad }); } catch { }
            try { c.SetControlMode(Traverse.Create(c).Field("_currentMode").GetValue<Controls.Mode>()); } catch { }
        }

        /// <summary>The game hands button presses to its selected menu control through EventSystem.current, which is null while ours is up.</summary>
        [HarmonyPatch(typeof(Isto.Core.UI.AdditionalUIInputEventDispatcher), "Update")]
        private static class QuietAnyButton
        {
            private static bool Prefix() => UnityEngine.EventSystems.EventSystem.current != null;
        }

        [HarmonyPatch(typeof(Controls), "CheckUserUsingController")]
        private static class HoldInputMode
        {
            private static bool Prefix() => !BlockGameInput;
        }

        [HarmonyPatch(typeof(Controls), nameof(Controls.GetAxis))]
        private static class BlockAxis
        {
            private static void Postfix(ref float __result) { if (Block) __result = 0f; }
        }

        [HarmonyPatch(typeof(Controls), nameof(Controls.GetRawAxis), new[] { typeof(Controls.MovementAxis) })]
        private static class BlockRawAxis
        {
            private static void Postfix(ref float __result) { if (Block) __result = 0f; }
        }

        [HarmonyPatch(typeof(Controls), nameof(Controls.GetButton))]
        private static class BlockButton
        {
            private static void Postfix(ref bool __result) { if (Block) __result = false; }
        }

        [HarmonyPatch(typeof(Controls), nameof(Controls.GetButtonDown))]
        private static class BlockButtonDown
        {
            private static void Postfix(ref bool __result) { if (Block) __result = false; }
        }

        /// <summary>The camera reads the mouse itself: hold it still while the cursor is ours.</summary>
        [HarmonyPatch(typeof(PlayerVirtualCameraController), "GetCameraRotationInput")]
        private static class BlockCamera
        {
            private static bool Prefix(ref Vector2 __result)
            {
                if (!BlockGameInput) return true;
                __result = Vector2.zero;
                return false;
            }
        }

        /// <summary>The game's PixelCrushers input manager re-locks the cursor every frame; skipped while the menu is open.</summary>
        [HarmonyPatch]
        private static class CursorPatch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (var (type, method) in new[] { ("PixelCrushers.InputDeviceManager", "ForceCursor"), ("PixelCrushers.CursorControl", "LockCursor"), ("PixelCrushers.DialogueSystem.Tools", "LockCursor") })
                {
                    var t = AccessTools.TypeByName(type);
                    if (t == null) continue;
                    foreach (var m in AccessTools.GetDeclaredMethods(t))
                        if (m.Name == method && !m.IsAbstract) yield return m;
                }
            }

            private static bool Prefix() => !BlockGameInput;
        }

        [HarmonyPatch(typeof(PixelCrushers.CursorControl), nameof(PixelCrushers.CursorControl.SetCursorActive))]
        private static class CursorActivePatch
        {
            private static void Prefix(ref bool value) { if (BlockGameInput) value = true; }
        }
    }
}
