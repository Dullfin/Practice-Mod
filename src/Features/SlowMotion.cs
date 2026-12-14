using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>
    /// Slow motion: the game runs at the set time scale until switched off. A pause (time scale 0, the game's own
    /// menu) is left alone, and slow motion picks up again when the pause ends.
    /// </summary>
    internal static class SlowMotion
    {
        public static bool On { get; private set; }
        private static float _normal = 1f;

        public static void Toggle()
        {
            if (!On && Time.timeScale <= 0f) return; // paused: nothing to slow down
            On = !On;
            if (On) _normal = Time.timeScale;
            else if (Time.timeScale > 0f) Time.timeScale = _normal;
            Toast.Show(On ? $"Slow motion {Store.Settings.SlowMotionScale:0.##}x" : "Normal speed");
        }

        /// <summary>Every frame: the game's menus put the time scale back when they close.</summary>
        public static void Apply()
        {
            if (!On || Time.timeScale <= 0f) return;
            float want = Mathf.Clamp(Store.Settings.SlowMotionScale, 0.05f, 1f);
            if (!Mathf.Approximately(Time.timeScale, want)) Time.timeScale = want;
        }

        public static void Restore()
        {
            if (On && Time.timeScale > 0f) Time.timeScale = _normal;
            On = false;
        }
    }
}
