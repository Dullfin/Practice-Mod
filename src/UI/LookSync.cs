using System;
using System.Reflection;
using UnityEngine;

namespace GTWPracticeMod.UI
{
    /// <summary>
    /// Where the menu's look comes from. On its own the Practice Mod uses the game look (Get To Work's HUD: Noto
    /// Sans, see-through dark panels, the grab-icon red). With GTW Speedrun Tools installed it follows the look and
    /// colours of Speedrun Tools' active profile, so the two menus always match. Speedrun Tools is read by
    /// reflection, so neither mod needs the other: first its public <c>SpeedrunTools.SharedLook</c>, then (for
    /// versions before that existed) its profile store.
    /// </summary>
    internal static class LookSync
    {
        public sealed class Look
        {
            public string Name = "game";
            public string Primary = Theme.GamePrimary;
            public string Secondary = Theme.GameSecondary;
        }

        private static readonly Look Default = new Look();
        private static readonly Look Synced = new Look();
        private static bool _haveSync;
        private static float _nextRead = -1f;

        private static bool _looked;
        private static Func<string> _look, _primary, _secondary;

        /// <summary>True when the look is coming from Speedrun Tools.</summary>
        public static bool FromSpeedrunTools => _haveSync;

        public static Look Current
        {
            get
            {
                if (Time.unscaledTime >= _nextRead)
                {
                    _nextRead = Time.unscaledTime + 0.25f;
                    Read();
                }
                return _haveSync ? Synced : Default;
            }
        }

        private static void Read()
        {
            if (!_looked) Find();
            _haveSync = false;
            if (_look == null) return;
            try
            {
                string look = _look(), p = _primary(), s = _secondary();
                if (string.IsNullOrEmpty(p) || string.IsNullOrEmpty(s)) return;
                Synced.Name = look == "tools" ? "tools" : "game";
                Synced.Primary = p;
                Synced.Secondary = s;
                _haveSync = true;
            }
            catch { _look = null; }
        }

        private static void Find()
        {
            _looked = true;
            try
            {
                if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("com.Dullfin.SpeedrunTools", out var info) || info.Instance == null) return;
                var asm = info.Instance.GetType().Assembly;
                const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

                var shared = asm.GetType("SpeedrunTools.SharedLook", false);
                if (shared != null)
                {
                    _look = StaticString(shared.GetProperty("Look", Any));
                    _primary = StaticString(shared.GetProperty("Primary", Any));
                    _secondary = StaticString(shared.GetProperty("Secondary", Any));
                    if (_look != null && _primary != null && _secondary != null)
                    {
                        Plugin.Log.LogInfo("Look synced with Speedrun Tools.");
                        return;
                    }
                }

                // Speedrun Tools 0.2: Store.Active is the active profile, with public Look / Primary / Secondary fields
                var store = asm.GetType("SpeedrunTools.Store", false);
                var active = store?.GetField("Active", Any);
                var profile = asm.GetType("SpeedrunTools.Profile", false);
                if (active == null || profile == null) { _look = null; return; }
                Func<string> Field(string name)
                {
                    var f = profile.GetField(name);
                    if (f == null) return null;
                    return () => { var p = active.GetValue(null); return p == null ? null : f.GetValue(p) as string; };
                }
                _look = Field("Look");
                _primary = Field("Primary");
                _secondary = Field("Secondary");
                if (_look == null || _primary == null || _secondary == null) _look = null;
                else Plugin.Log.LogInfo("Look synced with Speedrun Tools (profile store).");
            }
            catch (Exception e)
            {
                _look = null;
                Plugin.Log.LogWarning("Couldn't read Speedrun Tools' look: " + e.Message);
            }
        }

        private static Func<string> StaticString(PropertyInfo p) =>
            p == null || p.PropertyType != typeof(string) ? null : () => p.GetValue(null) as string;
    }
}
