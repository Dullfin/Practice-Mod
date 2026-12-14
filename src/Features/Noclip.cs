using System.Reflection;
using HarmonyLib;
using Isto.Core.Inputs;
using Isto.GTW.Camera;
using Isto.GTW.Player;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>
    /// Noclip through the game's own noclip state, flying where the camera looks at the set speed. The game's
    /// noclip movement is replaced by ours, and the camera keeps its normal damping instead of the noclip state's.
    /// </summary>
    internal static class Noclip
    {
        private static readonly FieldInfo PositionDamping = AccessTools.Field(typeof(PlayerVirtualCameraController), "_defaultCameraPositionDamping");
        private static readonly FieldInfo RotationDamping = AccessTools.Field(typeof(PlayerVirtualCameraController), "_defaultCameraRotationDamping");

        private static PlayerController _player;
        private static PlayerVirtualCameraController _dampingCamera;
        private static Vector3 _positionDamping, _rotationDamping;
        private static bool _haveDamping;

        public static bool Active => _player != null && _player == GameHooks.Player && _player.CurrentState == _player._noClipState;

        public static void Toggle()
        {
            var p = GameHooks.Player;
            if (p == null) return;
            if (_player == p) { Disable(); Toast.Show("Noclip off"); }
            else Enable(p, true);
        }

        public static void Update()
        {
            if (_player == null) return;
            if (_player != GameHooks.Player) { Reset(); return; }
            if (_player.CurrentState != _player._noClipState)
            {
                // the game left noclip by itself (a respawn, a cutscene)
                var p = _player;
                _player = null;
                if (p.IsMoveState) p.PlayerVirtualCameraController?.SetDefaultCameraDamping();
                ReadDamping(null);
                return;
            }
            // noclip keeps putting the damping back to zero, so this runs every frame
            ApplyDamping(_player);
        }

        internal static bool SuspendForTeleport(PlayerController p)
        {
            if (_player != p) return false;
            _player = null;
            Exit(p);
            return true;
        }

        internal static void RestoreAfterTeleport(PlayerController p) => Enable(p, false);

        public static void Reset()
        {
            var p = _player;
            _player = null;
            Exit(p);
        }

        private static void Enable(PlayerController p, bool notify)
        {
            if (p == null) return;
            if (_player != null && _player != p) Reset();
            if (p.IsRagdollState) p.ChangeToMoveState();
            if (!p.IsMoveState && p.CurrentState != p._noClipState)
            {
                if (notify) Toast.Show("Noclip isn't available right now");
                return;
            }
            ReadDamping(p.PlayerVirtualCameraController);
            _player = p;
            if (p.CurrentState != p._noClipState) p.ChangeToCustomState(p._noClipState);
            if (notify) Toast.Show("Noclip on");
        }

        private static void Disable()
        {
            var p = _player;
            _player = null;
            Exit(p);
        }

        private static void Exit(PlayerController p)
        {
            if (p == null) return;
            if (p.CurrentState == p._noClipState) p.ChangeToMoveState();
            if (p.IsMoveState) p.PlayerVirtualCameraController?.SetDefaultCameraDamping();
            ReadDamping(null);
        }

        private static void ApplyDamping(PlayerController p)
        {
            var camera = p.PlayerVirtualCameraController;
            if (camera == null) return;
            if (!ReferenceEquals(camera, _dampingCamera)) ReadDamping(camera);
            if (_haveDamping) camera.SetCameraDamping(_positionDamping, _rotationDamping);
        }

        private static void ReadDamping(PlayerVirtualCameraController camera)
        {
            _dampingCamera = camera;
            _haveDamping = false;
            if (camera == null) return;
            if (PositionDamping?.GetValue(camera) is Vector3 pos && RotationDamping?.GetValue(camera) is Vector3 rot)
            {
                _positionDamping = pos;
                _rotationDamping = rot;
                _haveDamping = true;
            }
            else Plugin.Log.LogWarning("Couldn't read the camera's default damping for noclip.");
        }

        /// <summary>Our noclip flight, in place of the game's.</summary>
        private static bool Move(PlayerController p)
        {
            if (p == null || p != _player) return false;
            var t = p.PlayerTransform;
            if (t == null || Time.deltaTime <= 0f || GameHooks.BlockGameInput) return true;
            var view = Camera.main != null ? Camera.main.transform : null;
            var c = p.InputControls;
            if (view == null || c == null) return true;

            var s = Store.Settings;
            // along the camera's view, not the player's aim target, which tilts with the player
            var move = view.forward * c.GetAxis(Controls.MovementAxis.MoveVertical) + view.right * c.GetAxis(Controls.MovementAxis.MoveHorizontal);
            if (s.Bind(Actions.NoclipUp).Held()) move += Vector3.up;
            if (s.Bind(Actions.NoclipDown).Held()) move -= Vector3.up;
            move = Vector3.ClampMagnitude(move, 1f);
            if (move.sqrMagnitude <= 0f) return true;
            float speed = s.NoclipSpeed * (s.Bind(Actions.NoclipFast).Held() ? s.NoclipFastMultiplier : 1f);
            t.position += move * speed * Time.deltaTime;
            return true;
        }

        [HarmonyPatch(typeof(PlayerController), nameof(PlayerController.UpdateNoClipMovements))]
        private static class MovementPatch
        {
            private static bool Prefix(PlayerController __instance) =>
                !Teleporter.OwnsNoclipMovement(__instance) && !Move(__instance);
        }
    }
}
