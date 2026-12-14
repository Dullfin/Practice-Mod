using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace GTWPracticeMod
{
    /// <summary>
    /// The ghost's body: the player model's pose (where the model is, and every bone's rotation) is recorded 30 times
    /// a second of segment clock alongside the ghost's route, and replayed on a see-through copy of the model.
    ///
    /// The copy is made from the live model under an inactive parent, so none of the game's scripts on it wake up,
    /// then stripped down to its meshes and given a glowing see-through material.
    /// </summary>
    internal static class GhostBody
    {
        private const float SampleEvery = 1f / 30f;
        private const int Magic = 0x534F5047; // "GPOS"

        /// <summary>A recorded pose track.</summary>
        internal sealed class Pose
        {
            public int Bones;                                   // transforms under the model, not counting the model itself
            public readonly List<float> T = new List<float>();
            public readonly List<Vector3> RootP = new List<Vector3>();
            public readonly List<Quaternion> RootR = new List<Quaternion>();
            public readonly List<short> Rot = new List<short>(); // 4 per bone per sample
            public int[] PosIdx = new int[0];                    // bones whose position moves (usually only the hips)
            public readonly List<Vector3> Pos = new List<Vector3>();
            public List<Vector3> AllPos;                         // while recording: every bone's position

            public int Count => T.Count;
        }

        private static Transform[] _srcBones;
        private static Transform _srcRoot;
        private static Pose _recording;
        private static float _lastSample = -1f;

        // the copy
        private static GameObject _copy;
        private static Transform[] _copyBones;
        private static Transform _copyFrom;
        private static Material _material;
        private static bool _failed;

        private static Transform ModelRoot()
        {
            var p = GameHooks.Player;
            return p != null && p.PlayerModelController != null ? p.PlayerModelController.ModelRoot : null;
        }

        private static Transform[] Bones(Transform root)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            var bones = new Transform[all.Length - 1];
            Array.Copy(all, 1, bones, 0, bones.Length); // [0] is the model itself
            return bones;
        }

        // ---------- recording ----------

        public static void Begin()
        {
            _recording = null;
            _lastSample = -1f;
            var root = ModelRoot();
            if (root == null) return;
            if (root != _srcRoot) { _srcRoot = root; _srcBones = Bones(root); }
            _recording = new Pose { Bones = _srcBones.Length, AllPos = new List<Vector3>() };
        }

        public static void Abandon() => _recording = null;

        /// <summary>From LateUpdate (after the game animated the model) while an attempt runs.</summary>
        public static void Sample(float t)
        {
            var r = _recording;
            if (r == null || _srcRoot == null || _srcRoot != ModelRoot()) return;
            if (_lastSample >= 0f && t - _lastSample < SampleEvery) return;
            _lastSample = t;
            r.T.Add(t);
            r.RootP.Add(_srcRoot.position);
            r.RootR.Add(_srcRoot.rotation);
            foreach (var b in _srcBones)
            {
                var q = b != null ? b.localRotation : Quaternion.identity;
                r.Rot.Add(Pack(q.x)); r.Rot.Add(Pack(q.y)); r.Rot.Add(Pack(q.z)); r.Rot.Add(Pack(q.w));
                r.AllPos.Add(b != null ? b.localPosition : Vector3.zero);
            }
        }

        private static short Pack(float f) => (short)Mathf.RoundToInt(Mathf.Clamp(f, -1f, 1f) * 32767f);
        private static float Unpack(short s) => s / 32767f;

        /// <summary>The attempt finished: the pose so far, ready to save (or null).</summary>
        public static Pose Take()
        {
            var r = _recording;
            _recording = null;
            if (r == null || r.Count < 2) return null;
            // keep positions only for the bones that move
            var moving = new List<int>();
            for (int b = 0; b < r.Bones; b++)
            {
                var first = r.AllPos[b];
                for (int i = 1; i < r.Count; i++)
                    if ((r.AllPos[i * r.Bones + b] - first).sqrMagnitude > 1e-6f) { moving.Add(b); break; }
            }
            r.PosIdx = moving.ToArray();
            for (int i = 0; i < r.Count; i++)
                foreach (int b in r.PosIdx) r.Pos.Add(r.AllPos[i * r.Bones + b]);
            r.AllPos = null;
            return r;
        }

        // ---------- files ----------

        public static void Save(string path, Pose p)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Magic); w.Write(1); w.Write(p.Bones); w.Write(p.Count); w.Write(p.PosIdx.Length);
                foreach (int i in p.PosIdx) w.Write(i);
                for (int i = 0; i < p.Count; i++)
                {
                    w.Write(p.T[i]);
                    var rp = p.RootP[i]; w.Write(rp.x); w.Write(rp.y); w.Write(rp.z);
                    var rr = p.RootR[i]; w.Write(rr.x); w.Write(rr.y); w.Write(rr.z); w.Write(rr.w);
                    for (int k = 0; k < p.Bones * 4; k++) w.Write(p.Rot[i * p.Bones * 4 + k]);
                    for (int k = 0; k < p.PosIdx.Length; k++) { var v = p.Pos[i * p.PosIdx.Length + k]; w.Write(v.x); w.Write(v.y); w.Write(v.z); }
                }
            }
        }

        public static Pose Load(string path)
        {
            if (!File.Exists(path)) return null;
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                if (r.ReadInt32() != Magic || r.ReadInt32() != 1) return null;
                var p = new Pose { Bones = r.ReadInt32() };
                int count = r.ReadInt32(), moving = r.ReadInt32();
                if (p.Bones < 0 || p.Bones > 2000 || count < 0 || count > 200000 || moving < 0 || moving > p.Bones) return null;
                p.PosIdx = new int[moving];
                for (int i = 0; i < moving; i++)
                {
                    p.PosIdx[i] = r.ReadInt32();
                    if (p.PosIdx[i] < 0 || p.PosIdx[i] >= p.Bones) return null; // a damaged or edited file: no body
                }
                for (int i = 0; i < count; i++)
                {
                    float t = r.ReadSingle();
                    if (float.IsNaN(t) || float.IsInfinity(t) || (p.T.Count > 0 && t < p.T[p.T.Count - 1])) return null;
                    p.T.Add(t);
                    p.RootP.Add(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                    p.RootR.Add(new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                    for (int k = 0; k < p.Bones * 4; k++) p.Rot.Add(r.ReadInt16());
                    for (int k = 0; k < moving; k++) p.Pos.Add(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                }
                return p;
            }
        }

        // ---------- the copy ----------

        /// <summary>Puts the copy in the recorded pose at time <paramref name="t"/>. False when there's no body to show.</summary>
        public static bool Show(Pose p, float t)
        {
            if (p == null || p.Count < 2 || !Store.Settings.GhostBody) { Hide(); return false; }
            var src = ModelRoot();
            if (src == null) { Hide(); return false; }
            if (!Ensure(src) || _copyBones.Length != p.Bones) { Hide(); return false; }

            int i = p.T.BinarySearch(t);
            float f = 0f;
            if (i < 0)
            {
                i = ~i - 1;
                if (i < 0) i = 0;
                if (i >= p.Count - 1) { i = p.Count - 1; f = 0f; }
                else f = Mathf.Clamp01((t - p.T[i]) / Mathf.Max(1e-5f, p.T[i + 1] - p.T[i]));
            }
            int j = Mathf.Min(i + 1, p.Count - 1);

            var root = _copy.transform;
            root.SetPositionAndRotation(Vector3.Lerp(p.RootP[i], p.RootP[j], f), Quaternion.Slerp(p.RootR[i], p.RootR[j], f));
            int a = i * p.Bones * 4, b = j * p.Bones * 4;
            for (int k = 0; k < p.Bones; k++)
            {
                var bone = _copyBones[k];
                if (bone == null) continue;
                var qa = new Quaternion(Unpack(p.Rot[a + k * 4]), Unpack(p.Rot[a + k * 4 + 1]), Unpack(p.Rot[a + k * 4 + 2]), Unpack(p.Rot[a + k * 4 + 3]));
                var qb = new Quaternion(Unpack(p.Rot[b + k * 4]), Unpack(p.Rot[b + k * 4 + 1]), Unpack(p.Rot[b + k * 4 + 2]), Unpack(p.Rot[b + k * 4 + 3]));
                bone.localRotation = Quaternion.Slerp(qa, qb, f);
            }
            int m = p.PosIdx.Length;
            for (int k = 0; k < m; k++)
            {
                var bone = _copyBones[p.PosIdx[k]];
                if (bone != null) bone.localPosition = Vector3.Lerp(p.Pos[i * m + k], p.Pos[j * m + k], f);
            }
            if (!_copy.activeSelf) _copy.SetActive(true);
            return true;
        }

        public static void Hide()
        {
            if (_copy != null && _copy.activeSelf) _copy.SetActive(false);
        }

        public static void Destroy()
        {
            if (_copy != null) UObject.Destroy(_copy);
            _copy = null;
            _copyBones = null;
            _copyFrom = null;
        }

        private static bool Ensure(Transform src)
        {
            if (_copy != null && _copyFrom == src) return true;
            Destroy();
            if (_failed) return false;
            GameObject holder = null;
            try
            {
                // under an inactive parent nothing on the copy runs: no Awake, no OnEnable
                holder = new GameObject("PracticeModGhostHolder");
                holder.SetActive(false);
                var copy = UObject.Instantiate(src.gameObject, holder.transform);
                copy.name = "PracticeModGhost";
                Strip(copy);
                var mat = Material();
                foreach (var r in copy.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                    for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
                }
                copy.SetActive(false);
                copy.transform.SetParent(null, false);
                copy.transform.localScale = src.lossyScale;
                _copy = copy;
                _copyBones = Bones(copy.transform);
                _copyFrom = src;
                return true;
            }
            catch (Exception e)
            {
                _failed = true;
                Plugin.Log.LogWarning("Couldn't make the ghost's body, using the ball instead: " + e.Message);
                return false;
            }
            finally
            {
                if (holder != null) UObject.Destroy(holder);
            }
        }

        /// <summary>Everything but the transforms and meshes goes: scripts first, then the rest (animator, colliders, effects…).</summary>
        private static void Strip(GameObject go)
        {
            for (int pass = 0; pass < 2; pass++)
                foreach (var c in go.GetComponentsInChildren<Component>(true))
                {
                    if (c == null || c is Transform || c is MeshFilter || c is MeshRenderer || c is SkinnedMeshRenderer) continue;
                    if (pass == 0 && !(c is Behaviour)) continue;
                    try { UObject.DestroyImmediate(c); } catch { }
                }
            // effects and other renderers that aren't part of the body
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) try { UObject.DestroyImmediate(r); } catch { }
        }

        /// <summary>A glowing see-through material: added on top of what's behind, so it doesn't depend on alpha.</summary>
        private static Material Material()
        {
            if (_material != null) return _material;
            var colour = new Color(0.22f, 0.32f, 0.5f, 1f);
            var urp = Shader.Find("Universal Render Pipeline/Unlit");
            if (urp != null && urp.isSupported)
            {
                _material = new Material(urp) { name = "PracticeModGhost" };
                _material.SetColor("_BaseColor", colour);
                _material.SetFloat("_Surface", 1f);
                _material.SetFloat("_Blend", 2f); // additive
                _material.SetFloat("_SrcBlend", (float)BlendMode.One);
                _material.SetFloat("_DstBlend", (float)BlendMode.One);
                _material.SetFloat("_ZWrite", 0f);
                _material.SetFloat("_Cull", (float)CullMode.Back);
                _material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _material.SetOverrideTag("RenderType", "Transparent");
                _material.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                _material = new Material(Shader.Find("Hidden/Internal-Colored")) { name = "PracticeModGhost" };
                _material.SetColor("_Color", colour);
                _material.SetInt("_SrcBlend", (int)BlendMode.One);
                _material.SetInt("_DstBlend", (int)BlendMode.One);
                _material.SetInt("_ZWrite", 0);
                _material.SetInt("_Cull", (int)CullMode.Back);
                _material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                _material.renderQueue = (int)RenderQueue.Transparent;
            }
            Plugin.Log.LogInfo("Ghost body material: " + _material.shader.name);
            return _material;
        }
    }
}
