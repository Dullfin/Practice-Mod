using System;
using System.Collections.Generic;
using HarmonyLib;
using Isto.GTW.Player;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>
    /// The physics changes, ragdoll switch and model display. Each override writes into the player's physics
    /// preset and keeps the original value, which goes back as soon as the override (or the physics switch) is off,
    /// or the player changes. Constant speed is applied to the ball's velocity each frame instead.
    /// </summary>
    internal static class PhysicsMods
    {
        private static readonly AccessTools.FieldRef<TorquePhysics, TorquePlayerPhysicsPreset> PresetOf =
            AccessTools.FieldRefAccess<TorquePhysics, TorquePlayerPhysicsPreset>("_playerPhysicsPreset");

        private sealed class Slot
        {
            public readonly Func<TorquePlayerPhysicsPreset, float> Get;
            public readonly Action<TorquePlayerPhysicsPreset, float> Set;
            public float? Original;
            public Slot(Func<TorquePlayerPhysicsPreset, float> get, Action<TorquePlayerPhysicsPreset, float> set) { Get = get; Set = set; }
        }

        private static readonly Dictionary<string, Slot> Slots = new Dictionary<string, Slot>
        {
            { "gravity", new Slot(p => p.gravity, (p, v) => p.gravity = v) },
            { "maxGravityAngle", new Slot(p => p.maxGravityAngle, (p, v) => p.maxGravityAngle = v) },
            { "maxTorque", new Slot(p => p.maxTorque, (p, v) => p.maxTorque = v) },
            { "acceleration", new Slot(p => p.acceleration, (p, v) => p.acceleration = v) },
            { "drag", new Slot(p => p.velocityDrag, (p, v) => p.velocityDrag = v) },
            { "grabDrag", new Slot(p => p.grabAbilityDrag, (p, v) => p.grabAbilityDrag = v) },
            { "groundBounce", new Slot(p => p.groundedBounciness, (p, v) => p.groundedBounciness = v) },
            { "airBounce", new Slot(p => p.airBounciness, (p, v) => p.airBounciness = v) },
            { "ballRadius", new Slot(p => p.ballRadius, (p, v) => p.ballRadius = v) },
        };

        private static PlayerController _player;
        private static TorquePlayerPhysicsPreset _preset;
        private static AnimationCurve _frictionOriginal, _frictionApplied;
        private static float? _frictionValue;
        private static Transform _ball, _model;
        private static bool _ballWasVisible, _modelWasVisible;

        public static void Toggle()
        {
            var s = Store.Settings;
            s.PhysicsOn = !s.PhysicsOn;
            Store.Mark();
            Toast.Show(s.PhysicsOn ? "Physics changes on" : "Physics changes off");
        }

        public static void Update()
        {
            Bind();
            var s = Store.Settings;
            if (_player != null && s.RagdollDisabled && _player.IsRagdollState) _player.ChangeToMoveState();
            UpdateModels();
            if (_preset != null) Apply(s.PhysicsOn);
        }

        private static void Apply(bool on)
        {
            var s = Store.Settings;
            foreach (var kv in Slots)
            {
                var v = s.Phys(kv.Key);
                var slot = kv.Value;
                if (on && v.On)
                {
                    slot.Original ??= slot.Get(_preset);
                    slot.Set(_preset, v.Value);
                }
                else if (slot.Original.HasValue)
                {
                    slot.Set(_preset, slot.Original.Value);
                    slot.Original = null;
                }
            }
            var f = s.Phys("friction");
            Friction(on && f.On, f.Value);
        }

        /// <summary>Friction comes from a slope curve: the override flattens it to one value.</summary>
        private static void Friction(bool on, float value)
        {
            if (!on)
            {
                if (!_frictionValue.HasValue) return;
                _preset.slopeFrictionCurve = _frictionOriginal;
                _frictionOriginal = _frictionApplied = null;
                _frictionValue = null;
                return;
            }
            if (_frictionValue == value && ReferenceEquals(_preset.slopeFrictionCurve, _frictionApplied)) return;
            if (!_frictionValue.HasValue) _frictionOriginal = _preset.slopeFrictionCurve;
            _frictionValue = value;
            if (_frictionOriginal == null) return;
            var keys = _frictionOriginal.keys; // a copy
            for (int i = 0; i < keys.Length; i++) keys[i].value = value;
            _frictionApplied = new AnimationCurve(keys) { preWrapMode = _frictionOriginal.preWrapMode, postWrapMode = _frictionOriginal.postWrapMode };
            _preset.slopeFrictionCurve = _frictionApplied;
        }

        private static void Bind()
        {
            var p = GameHooks.Player;
            if (ReferenceEquals(p, _player)) return;
            // a new player can share the old one's preset: put everything back first
            Restore();
            _player = p;
            if (p == null) return;
            _ball = p.DebugBallTransform;
            _model = p.PlayerModelController != null ? p.PlayerModelController.ModelRoot : null;
            _ballWasVisible = _ball != null && _ball.gameObject.activeSelf;
            _modelWasVisible = _model != null && _model.gameObject.activeSelf;
            try { _preset = p.TorquePhysics != null ? PresetOf(p.TorquePhysics) : null; } catch { _preset = null; }
            if (_preset == null) Plugin.Log.LogWarning("Couldn't find the player's physics preset; physics changes are off.");
        }

        public static void Restore()
        {
            if (_preset != null) Apply(false);
            foreach (var slot in Slots.Values) slot.Original = null;
            _frictionOriginal = _frictionApplied = null;
            _frictionValue = null;
            if (_ball != null && _ball.gameObject.activeSelf != _ballWasVisible) _ball.gameObject.SetActive(_ballWasVisible);
            if (_model != null && _model.gameObject.activeSelf != _modelWasVisible) _model.gameObject.SetActive(_modelWasVisible);
            _ball = _model = null;
            _preset = null;
            _player = null;
        }

        private static void UpdateModels()
        {
            string m = Store.Settings.Models;
            bool ball = m != Models.Player, player = m != Models.Ball;
            if (_ball != null && _ball.gameObject.activeSelf != ball) _ball.gameObject.SetActive(ball);
            if (_model != null && _model.gameObject.activeSelf != player) _model.gameObject.SetActive(player);
        }

        /// <summary>Constant speed: the ball's horizontal speed is held at the set value while it moves.</summary>
        [HarmonyPatch(typeof(PlayerController), nameof(PlayerController.UpdateDirectionalVectorsAndSpeed))]
        private static class ConstantSpeedPatch
        {
            private static void Postfix(PlayerController __instance)
            {
                var s = Store.Settings;
                if (!s.PhysicsOn) return;
                var cs = s.Phys("constantSpeed");
                if (!cs.On || Time.timeScale == 0f || Mathf.Approximately(Time.deltaTime, 0f)) return;
                if (__instance != PlayerController.CurrentPlayer) return;
                var body = __instance.Rigidbody;
                if (!__instance.IsMoveState || body == null || body.isKinematic) return;
                var v = body.linearVelocity;
                var flat = new Vector3(v.x, 0f, v.z);
                if (flat.sqrMagnitude <= 0.0001f) return;
                flat = flat.normalized * cs.Value;
                body.linearVelocity = new Vector3(flat.x, v.y, flat.z);
            }
        }
    }
}
