using System;
using System.Collections.Generic;
using System.Reflection;
using GTWPracticeMod.Checkpoints;
using HarmonyLib;
using Isto.GTW.LevelFeatures;
using Isto.GTW.LevelFeatures.LevelEvents;
using Isto.GTW.Player;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace GTWPracticeMod
{
    /// <summary>
    /// Saves where each pendulum is in its swing, and puts it back there after a teleport. The level's pendulums are
    /// looping animations that run on the physics clock, so a place in the loop is all there is to one. Each is saved
    /// on its own: some only start when the player reaches them, so they aren't in step with each other.
    /// </summary>
    internal static class Pendulums
    {
        // held still at the saved place until the player can move, with the speed each had before
        private static readonly List<(Animator animator, float speed)> Held = new List<(Animator, float)>();

        /// <summary>
        /// What the loaded level looks like right now: an entry for each loaded section, so one with nothing showing is
        /// still known about, and one for each visible animator, with its place in the loop if it's swinging. Null only
        /// when it couldn't be read.
        /// </summary>
        public static List<PendulumState> Capture()
        {
            // a checkpoint without its pendulums is better than no checkpoint
            try { return Read(); }
            catch (Exception e) { Plugin.Log.LogError("Couldn't save the pendulums: " + e); return null; }
        }

        private static List<PendulumState> Read()
        {
            var list = new List<PendulumState>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) list.Add(new PendulumState { Path = scene.name });
            }
            foreach (var a in Find(includeHidden: false))
            {
                var state = new PendulumState { Path = PathOf(a.transform) };
                if (Swinging(a, out var info)) state.Phase = Mathf.Repeat(info.normalizedTime, 1f);
                list.Add(state);
            }
            return list;
        }

        /// <summary>
        /// Puts the pendulums where they were saved and holds them there until <see cref="Release"/>. Ones the game has
        /// yet to show are shown the way its own trigger does. Ones that hadn't appeared yet when the checkpoint was
        /// saved, but have now, are hidden again until the player reaches their trigger.
        /// </summary>
        public static void Hold(List<PendulumState> saved)
        {
            Release();
            if (saved == null || saved.Count == 0) return;
            // the teleport goes ahead whatever happens here
            try { Restore(saved); }
            catch (Exception e) { Release(); Plugin.Log.LogError("Couldn't restore the pendulums: " + e); }
        }

        private static void Restore(List<PendulumState> saved)
        {
            // everything that was visible, with its phase if it was swinging
            var visible = new Dictionary<string, float?>();
            var scenes = new HashSet<string>();
            int swinging = 0;
            foreach (var s in saved)
            {
                if (s?.Path == null || (s.Phase is float f && !Num.Finite(f))) continue;
                string scene = SceneOf(s.Path);
                scenes.Add(scene);
                if (scene == s.Path) continue; // the section itself
                visible[s.Path] = s.Phase;
                if (s.Phase != null) swinging++;
            }

            var animators = new List<(Animator animator, string path)>();
            foreach (var a in Find(includeHidden: true))
            {
                string path = PathOf(a.transform);
                if (scenes.Contains(SceneOf(path))) animators.Add((a, path));
            }

            // Show and hide everything before setting any phase: one event can switch several pendulums, some on and
            // some off. Hiding goes first, as undoing an event may bring back what it had swapped out.
            int restored = 0, hidden = 0;
            foreach (var (a, path) in animators)
                if (!visible.ContainsKey(path) && a.gameObject.activeInHierarchy && Hide(a.transform)) hidden++;
            foreach (var (a, path) in animators)
                if (visible.ContainsKey(path) && !a.gameObject.activeInHierarchy) Show(a.transform);

            foreach (var (a, path) in animators)
            {
                if (!a.isActiveAndEnabled) continue;
                a.Update(0f); // one that was only just shown has no state until it has been updated
                if (!Swinging(a, out var info)) continue;
                // one with no saved phase starts its loop over, so every attempt is at least the same
                visible.TryGetValue(path, out float? phase);
                SetPhase(a, info.fullPathHash, phase is float p ? Mathf.Repeat(p, 1f) : 0f);
                Held.Add((a, a.speed));
                a.speed = 0f;
                if (phase != null) restored++;
            }
            Plugin.Log.LogInfo($"Pendulums: restored {restored} of {swinging} saved, hid {hidden} group(s) not reached yet.");
        }

        /// <summary>Lets the held pendulums swing on from where they are.</summary>
        public static void Release()
        {
            if (Held.Count == 0) return;
            foreach (var (animator, speed) in Held) if (animator != null) animator.speed = speed;
            Held.Clear();
        }

        private static void SetPhase(Animator a, int state, float phase)
        {
            a.Play(state, 0, phase);
            a.Update(0f);
            // a state with a cycle offset may land beside the place asked for: take the difference off
            float off = Mathf.DeltaAngle(phase * 360f, a.GetCurrentAnimatorStateInfo(0).normalizedTime * 360f) / 360f;
            if (Mathf.Abs(off) < 0.0001f) return;
            a.Play(state, 0, Mathf.Repeat(phase - off, 1f));
            a.Update(0f);
        }

        /// <summary>The level's animators that run on the physics clock: the ones that move things the player can hit.</summary>
        private static IEnumerable<Animator> Find(bool includeHidden)
        {
            var all = Object.FindObjectsByType<Animator>(includeHidden ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var a in all)
            {
                if (a.updateMode != AnimatorUpdateMode.Fixed || a.runtimeAnimatorController == null) continue;
                if (a.GetComponentInParent<PlayerController>(true) != null) continue;
                yield return a;
            }
        }

        private static bool Swinging(Animator a, out AnimatorStateInfo info)
        {
            info = default;
            if (!a.isActiveAndEnabled || !a.isInitialized || a.layerCount == 0) return false;
            info = a.GetCurrentAnimatorStateInfo(0);
            return info.loop && info.length > 0f;
        }

        /// <summary>
        /// Runs the level event that reveals this pendulum, along with whatever else it reveals or hides. Only the event
        /// runs, not its trigger, so nothing is written to the player's save and the trigger still works when reached.
        /// </summary>
        private static void Show(Transform pendulum) => RevealEvent(pendulum, shown: false)?.TriggerEvent();

        /// <summary>
        /// Undoes the level event that revealed this pendulum (and the rest of its group, and the scenery it swapped),
        /// the way the event itself does when the level loads, and lets its one-time trigger fire again. The game's
        /// record of the trigger in the player's save is left alone. False when no event reveals this pendulum.
        /// </summary>
        private static bool Hide(Transform pendulum)
        {
            var e = RevealEvent(pendulum, shown: true);
            if (e == null || SetActivation == null || EventTrigger == null || EventTriggered == null) return false;
            SetActivation.Invoke(e, new object[] { false });
            EventTriggered.SetValue(e, false);
            if (EventTrigger.GetValue(e) is LevelEventTrigger t && t != null) t.wasTriggered = false;
            return true;
        }

        private static readonly FieldInfo Reveals = AccessTools.Field(typeof(ActivateGameObjectEvent), "_gameObjectsToActivate");
        private static readonly MethodInfo SetActivation = AccessTools.Method(typeof(ActivateGameObjectEvent), "SetGameObjectActivation");
        private static readonly FieldInfo EventTrigger = AccessTools.Field(typeof(LevelEvent), "_levelEventTrigger");
        private static readonly FieldInfo EventTriggered = AccessTools.Field(typeof(LevelEvent), "_wasTriggered");

        /// <summary>The level event that reveals this pendulum's group, if the group is currently shown (or hidden).</summary>
        private static ActivateGameObjectEvent RevealEvent(Transform pendulum, bool shown)
        {
            if (Reveals == null) return null;
            foreach (var e in Object.FindObjectsByType<ActivateGameObjectEvent>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!(Reveals.GetValue(e) is List<GameObject> list)) continue;
                foreach (var g in list)
                    if (g != null && g.activeSelf == shown && pendulum.IsChildOf(g.transform)) return e;
            }
            return null;
        }

        // ---------- telling pendulums apart ----------

        private static string SceneOf(string path)
        {
            int i = path.IndexOf('/');
            return i < 0 ? path : path.Substring(0, i);
        }

        /// <summary>The scene and the names down to the object; siblings sharing a name are numbered.</summary>
        private static string PathOf(Transform t)
        {
            string path = "";
            for (var x = t; x != null; x = x.parent)
            {
                int same = 0;
                if (x.parent != null)
                    for (int i = 0; i < x.GetSiblingIndex(); i++)
                        if (x.parent.GetChild(i).name == x.name) same++;
                path = "/" + x.name + (same > 0 ? "#" + same : "") + path;
            }
            return t.gameObject.scene.name + path;
        }
    }
}
