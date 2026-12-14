using System;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using GTWPracticeMod.UI;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>
    /// The original Practice Mod running alongside this one: both would answer the same keys and fight over the
    /// player. Once the game is up, a window offers to switch it off (its DLL moves to <c>plugins_disabled</c>, as the
    /// GTW mod manager does, from the next launch). Nothing is deleted, and its saved checkpoints stay where they are.
    /// </summary>
    internal static class OldMod
    {
        private static readonly string[] Guids = { "com.palmblom.practicemod", "com.Palmblom.SpeedrunPracticeMod" };

        public static bool Show;
        private static bool _checked;
        private static string _dll, _name;
        private static string _result;

        public static void Check()
        {
            if (_checked || GameHooks.Player == null) return; // wait until the game is up
            _checked = true;
            foreach (var g in Guids)
            {
                if (!Chainloader.PluginInfos.TryGetValue(g, out var info)) continue;
                _dll = info.Location;
                _name = $"{info.Metadata.Name} {info.Metadata.Version}";
                if (Store.Settings.KeepOldMod == _dll) return;
                Show = true;
                Ui.ResetFocus();
                if (Menu.Open) Menu.Toggle();
                return;
            }
        }

        private static void Disable()
        {
            try
            {
                string dir = Path.Combine(Paths.BepInExRootPath, "plugins_disabled");
                Directory.CreateDirectory(dir);
                string dest = Path.Combine(dir, Path.GetFileName(_dll));
                for (int i = 2; File.Exists(dest); i++) dest = Path.Combine(dir, Path.GetFileNameWithoutExtension(_dll) + $" ({i})" + Path.GetExtension(_dll));
                File.Move(_dll, dest);
                Plugin.Log.LogInfo($"Moved {_dll} to {dest}.");
                _result = "Done. Restart the game to finish switching it off.";
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Couldn't move the original Practice Mod: " + e.Message);
                _result = "Couldn't move it: " + e.Message + "\nYou can move it out of BepInEx\\plugins yourself.";
            }
        }

        public static void Draw()
        {
            float s = Menu.Scale;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            float sw = Screen.width / s, sh = Screen.height / s;
            const float W = 620f;
            string body = _result ?? $"{_name} is installed too. With both on, the same keys do two things and the two fight over the player. " +
                          "Switch the original off? Its file moves to BepInEx\\plugins_disabled from the next launch; nothing is deleted.";
            if (_result == null && Migration.Report.Count > 0) body += "\n\nYour checkpoints, binds and settings were already brought over.";
            float bodyH = Theme.ParaHeight(body, Theme.Body, W - 56);
            float H = 30 + 34 + 12 + bodyH + 24 + 44 + 28;
            var win = new Rect(Mathf.Round(sw / 2f - W / 2f), Mathf.Round(sh / 2f - H / 2f), W, H);
            Theme.Fill(new Rect(0, 0, sw, sh), new Color(0f, 0f, 0f, 0.45f));
            Theme.Box(win, Theme.Panel, 12);
            Ui.BeginFrame();
            Ui.Region(Ui.Content);
            GUILayout.BeginArea(new Rect(win.x + 28, win.y + 30, W - 56, H - 30));
            GUILayout.Label("The original Practice Mod is installed", Theme.Title);
            GUILayout.Space(12);
            Theme.Para(body, Theme.Body, W - 56);
            GUILayout.Space(24);
            GUILayout.BeginHorizontal();
            if (_result == null)
            {
                Ui.Button("Switch it off", Theme.PrimarySmall, Disable);
                GUILayout.Space(10);
                Ui.Button("Keep both", Theme.BtnSmall, () => { Store.Settings.KeepOldMod = _dll; Store.Mark(); Show = false; });
                GUILayout.Space(10);
                Ui.Button("Ask next time", Theme.Outline, () => Show = false);
            }
            else Ui.Button("OK", Theme.PrimarySmall, () => Show = false);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            Ui.EndFrame();
            GUI.matrix = old;
        }
    }
}
