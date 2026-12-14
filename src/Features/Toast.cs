using GTWPracticeMod.UI;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>A short message at the top of the screen ("Temp checkpoint saved", "Noclip on").</summary>
    internal static class Toast
    {
        private static string _text = "";
        private static float _until;
        private static bool _error;

        public static void Show(string text, bool error = false)
        {
            _text = text ?? "";
            _error = error;
            _until = Time.unscaledTime + (error ? 3f : 1.8f);
        }

        public static void Error(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Plugin.Log.LogWarning(text);
            Show(text, true);
        }

        public static void Draw()
        {
            if (Time.unscaledTime >= _until || _text.Length == 0 || Event.current.type != EventType.Repaint) return;
            float s = Mathf.Max(0.5f, Screen.height / 1080f);
            float size = 20f * s;
            var m = Theme.Measure(_text, size, true);
            float w = m.x + 44f * s, h = 50f * s;
            var r = new Rect((Screen.width - w) / 2f, 24f * s, w, h);
            float fade = Mathf.Clamp01((_until - Time.unscaledTime) / 0.25f);
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, fade);
            Theme.Box(r, Theme.Hud, 10f * s);
            Theme.Fill(new Rect(r.x, r.y + 10f * s, 4f * s, h - 20f * s), _error ? Theme.Bad : Theme.Primary);
            Theme.Write(r, _text, Theme.Text, size, TextAnchor.MiddleCenter, true);
            GUI.color = old;
        }
    }
}
