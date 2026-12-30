using GTWPracticeMod.UI;
using Isto.Core.Inputs;
using Isto.GTW.Inputs;
using Isto.GTW.Player;
using UnityEngine;

namespace GTWPracticeMod
{
    internal sealed class TeleportRequest
    {
        public string Name;
        public Vector3 Position;
        public Quaternion PlayerRotation = Quaternion.identity;
        /// <summary>The camera view to restore, or null to keep the current one.</summary>
        public Quaternion? CameraRotation;
        public Vector3 Velocity, Spin;
        /// <summary>Hold the player in place after teleporting until fresh input.</summary>
        public bool Freeze;
    }

    /// <summary>
    /// Teleports the player the way the game's own respawn does: into its "wait for section loading" state, which
    /// keeps the player still until the level sections around the new spot are loaded, then back to moving with the
    /// requested velocity and spin. Optionally holds the player in place afterwards (borrowing the game's noclip
    /// state) until fresh input. The velocity and spin are put straight back on the rigidbody on the first physics
    /// step after loading, so the ball starts with the saved spin rather than spinning back up to it.
    /// </summary>
    internal static class Teleporter
    {
        private enum Phase { None, Loading, Holding }

        private static Phase _phase;
        private static PlayerController _player;
        private static TeleportRequest _request;
        private static bool _restoreNoclip;
        private static int _holdFrame = -1, _holdMask;

        // the velocities to put on the body on the next physics step
        private static PlayerController _settlePlayer;
        private static Vector3 _settleVelocity, _settleSpin;
        private static bool _settlePending;
        private static string _settleName;

        /// <summary>The level sections around the new spot are loading; the game must run meanwhile.</summary>
        public static bool Loading => _phase == Phase.Loading;
        public static bool Holding => _phase == Phase.Holding;

        /// <summary>
        /// The player's velocity and spin. Until a teleport is over the body has none, so it's what the teleport will
        /// give them when they can move.
        /// </summary>
        public static void Motion(PlayerController p, out Vector3 velocity, out Vector3 spin)
        {
            if (_phase != Phase.None && p == _player)
            {
                velocity = _request.Velocity;
                spin = _request.Spin;
            }
            else if (_settlePending && p == _settlePlayer)
            {
                velocity = _settleVelocity;
                spin = _settleSpin;
            }
            else
            {
                velocity = p.Rigidbody.linearVelocity;
                spin = p.Rigidbody.angularVelocity;
            }
        }

        public static bool Begin(TeleportRequest request)
        {
            var p = GameHooks.Player;
            if (p == null || p.Rigidbody == null || request == null) return false;

            bool restoreNoclip = _phase != Phase.None && _restoreNoclip;
            CancelForRestart();
            restoreNoclip |= Noclip.SuspendForTeleport(p);

            if (p.IsRagdollState) p.ChangeToMoveState();
            else if (p.CurrentState == p._noClipState)
            {
                p.ChangeToMoveState();
                p.PlayerVirtualCameraController?.SetDefaultCameraDamping();
            }
            if (!p.IsMoveState)
            {
                Plugin.Log.LogWarning($"Teleport refused while the player is in state {p.CurrentState?.GetType().Name ?? "<none>"}.");
                return false;
            }

            if (!request.CameraRotation.HasValue)
            {
                var aim = p.PlayerVirtualCameraController?.AimTarget;
                if (aim != null) request.CameraRotation = aim.rotation;
            }

            p.TeleportCharacter(request.Position, request.PlayerRotation);
            p.ResetVelocityToZero();
            if (request.Velocity.sqrMagnitude > Mathf.Epsilon) p.SetDirection(request.Velocity);
            if (p.PlayerVirtualCameraController != null)
            {
                p.PlayerVirtualCameraController.UpdateCamera(instantUpdate: true);
                ApplyCamera(p, request.CameraRotation);
            }
            p.ChangeToWaitForSectionLoadingState(request.Velocity, request.Spin);
            CancelSettle();

            _player = p;
            _request = request;
            _phase = Phase.Loading;
            Trail.Split();
            _restoreNoclip = restoreNoclip;
            return true;
        }

        public static void Update()
        {
            if (_phase == Phase.Loading) UpdateLoading();
            else if (_phase == Phase.Holding) UpdateHold();
        }

        /// <summary>The game's noclip movement is skipped while we hold the player in place.</summary>
        public static bool OwnsNoclipMovement(PlayerController p) => _phase == Phase.Holding && p != null && p == _player;

        private static void UpdateLoading()
        {
            var p = _player;
            if (p == null || p != GameHooks.Player) { Clear(); return; }
            if (p.CurrentState == p._waitForSectionLoading) return;
            if (!p.IsMoveState) { Clear(); return; }

            var request = _request;
            ApplyCamera(p, request.CameraRotation);
            if (!request.Freeze)
            {
                bool restore = _restoreNoclip;
                Clear();
                if (restore) Noclip.RestoreAfterTeleport(p);
                else Settle(p, request);
                return;
            }

            _phase = Phase.Holding;
            _holdFrame = Time.frameCount;
            _holdMask = ReleaseMask(p);
            // borrow the game's noclip state for the hold; its movement is skipped (see OwnsNoclipMovement)
            if (p.CurrentState != p._noClipState) p.ChangeToCustomState(p._noClipState);
        }

        private static void UpdateHold()
        {
            var p = _player;
            if (p == null || p != GameHooks.Player) { Clear(); return; }

            if (p.CurrentState != p._noClipState)
            {
                // something else moved the player on (a respawn, a cutscene)
                bool respawning = RespawnPressed(p);
                bool restore = _restoreNoclip && !respawning;
                var request = _request;
                Clear();
                if (!p.IsMoveState) return;
                p.PlayerVirtualCameraController?.SetDefaultCameraDamping();
                if (restore) Noclip.RestoreAfterTeleport(p);
                else if (!respawning) { p.SetVelocity(request.Velocity, request.Spin); Settle(p, request); }
                return;
            }

            int mask = ReleaseMask(p);
            if (Time.frameCount == _holdFrame || Menu.Open || Time.frameCount <= Menu.ClosedFrame + 1)
            {
                _holdMask = mask; // keys held through the teleport (or used for the menu) don't count
                return;
            }
            // holding a direction across the teleport isn't fresh input; pressing a new one is
            bool fresh = (mask & ~_holdMask) != 0;
            _holdMask = mask;
            if (fresh || GrabPressed(p)) Release();
        }

        private static void Release()
        {
            bool restore = _restoreNoclip;
            var p = _player;
            var request = _request;
            Clear();
            if (restore && p != null && p.CurrentState == p._noClipState)
            {
                Noclip.RestoreAfterTeleport(p);
                return;
            }
            ExitHold(p);
            if (p == null || !p.IsMoveState) return;
            p.SetVelocity(request.Velocity, request.Spin);
            Settle(p, request);
        }

        /// <summary>The player changed (a level load): drop any teleport in progress without touching the old player.</summary>
        public static void Reset()
        {
            var p = _player;
            var phase = _phase;
            var request = _request;
            Clear();
            CancelSettle();
            if (phase == Phase.Holding && p != null)
            {
                ExitHold(p);
                if (p.IsMoveState) p.SetVelocity(request.Velocity, request.Spin);
            }
        }

        private static void CancelForRestart()
        {
            var p = _player;
            var phase = _phase;
            Clear();
            if (p == null || p != GameHooks.Player) return;
            if (phase == Phase.Loading && p.CurrentState == p._waitForSectionLoading) p.ChangeToMoveState();
            else if (phase == Phase.Holding) ExitHold(p);
        }

        private static void ExitHold(PlayerController p)
        {
            if (p == null) return;
            if (p.CurrentState == p._noClipState) p.ChangeToMoveState();
            if (p.IsMoveState) p.PlayerVirtualCameraController?.SetDefaultCameraDamping();
        }

        private static void Clear()
        {
            _phase = Phase.None;
            _player = null;
            _request = null;
            _restoreNoclip = false;
            _holdFrame = -1;
            _holdMask = 0;
        }

        // ---------- putting the saved velocity and spin back ----------

        private static void Settle(PlayerController p, TeleportRequest r)
        {
            _settlePlayer = p;
            _settleVelocity = r.Velocity;
            _settleSpin = r.Spin;
            _settleName = r.Name;
            _settlePending = true;
        }

        private static void CancelSettle()
        {
            _settlePlayer = null;
            _settlePending = false;
        }

        /// <summary>From FixedUpdate, just before the physics step.</summary>
        public static void FixedUpdate()
        {
            if (!_settlePending) return;
            var p = _settlePlayer;
            var body = p != null ? p.Rigidbody : null;
            if (p == null || p != GameHooks.Player || body == null || _phase != Phase.None) { CancelSettle(); return; }
            if (!p.IsMoveState || body.isKinematic) return;
            Plugin.Log.LogInfo($"Teleported to {_settleName}: speed {_settleVelocity.magnitude:0.00}, spin {_settleSpin.magnitude:0.00} rad/s (body had {body.angularVelocity.magnitude:0.00})");
            body.linearVelocity = _settleVelocity;
            body.angularVelocity = _settleSpin;
            CancelSettle();
        }

        // ---------- input ----------

        private static void ApplyCamera(PlayerController p, Quaternion? rotation)
        {
            if (!rotation.HasValue || p?.PlayerVirtualCameraController == null) return;
            var e = rotation.Value.eulerAngles;
            p.PlayerVirtualCameraController.SetCameraRotation(new Vector2(Mathf.DeltaAngle(0f, e.x), e.y));
        }

        /// <summary>
        /// Whether the game respawns the player this frame. The respawn buttons are mapped even where respawning is
        /// switched off (a pad's X and Y), so a press only counts when the game's matching ability is on.
        /// </summary>
        public static bool RespawnPressed(PlayerController p)
        {
            var c = p?.InputControls;
            if (c == null || p.CheckpointManager == null) return false;
            if (p.restartAbilityAvailable && (c.GetButtonDown(GTWUserActions.RESPAWNACTIVECHECKPOINT) || c.GetButtonDown(GTWUserActions.RESTART))) return true;
            return p.restartStartingCheckpointAbilityAvailable && c.GetButtonDown(GTWUserActions.RESPAWNSTARTINGCHECKPOINT);
        }

        /// <summary>Only moving or grabbing ends the hold: other buttons (a pad's face buttons, the d-pad) don't.</summary>
        private static bool GrabPressed(PlayerController p)
        {
            var c = p?.InputControls;
            return c != null && c.GetButtonDown(GTWUserActions.GRAB);
        }

        /// <summary>Which movement stick directions and noclip keys are held, one bit each.</summary>
        private static int ReleaseMask(PlayerController p)
        {
            var c = p?.InputControls;
            if (c == null) return 0;
            int m = 0;
            void Axis(Controls.MovementAxis a, int bit)
            {
                float v = c.GetAxis(a);
                if (v > 0.25f) m |= 1 << bit;
                else if (v < -0.25f) m |= 1 << (bit + 1);
            }
            Axis(Controls.MovementAxis.MoveHorizontal, 0);
            Axis(Controls.MovementAxis.MoveVertical, 2);
            // the camera stick isn't here: looking around during the freeze shouldn't end it (or start a segment's clock)
            int bit = 8;
            foreach (var id in new[] { Actions.NoclipUp, Actions.NoclipDown, Actions.NoclipFast })
            {
                foreach (var b in Store.Settings.Bind(id).All())
                {
                    if (b.Held()) m |= 1 << bit;
                    bit++;
                }
            }
            return m;
        }
    }
}
