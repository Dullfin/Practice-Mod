using HarmonyLib;
using Isto.Core.UI;
using UnityEngine;

namespace GTWPracticeMod
{
    /// <summary>
    /// (From GTW Speedrun Tools.) While the Practice Mod menu is open and "Pause game in menu" is on, the game sits in its own Esc menu: we open it the way Esc does
    /// (SimpleGameMenuStateMachine.OpenMenu(GAME)), so the game itself pauses time, dialogue and sound and puts
    /// its controls into UI mode, which frees the cursor. The Esc menu's buttons are hidden behind the tools menu
    /// and come back if the tools close while the game's menu stays open.
    /// </summary>
    internal static class Pause
    {
        /// <summary>We opened the Esc menu, so we close it again.</summary>
        private static bool _opened;
        /// <summary>The Esc menu's buttons are hidden under the tools menu.</summary>
        private static bool _hidden;
        private static bool _active;

        private static readonly AccessTools.FieldRef<SimpleGameMenuStateMachine, UISimpleGameMenuState> GameMenuState =
            AccessTools.FieldRefAccess<SimpleGameMenuStateMachine, UISimpleGameMenuState>("_coreUIGameMenuState");

        /// <summary>
        /// The game's own pause menu (or a screen opened from it, like settings) is on screen, and not because the
        /// tools opened it under themselves: the overlays stay out of its way.
        /// </summary>
        public static bool GameMenuShown { get; private set; }

        /// <summary>The game's pause menu panel, while it's open.</summary>
        public static Transform MenuRoot()
        {
            var state = _machine != null ? GameMenuState(_machine) : null;
            return state == null ? null : state.canvasGroup != null ? state.canvasGroup.transform : state.transform;
        }

        /// <summary>The screen the menu is on now (the pause menu itself, or one opened from it like settings).</summary>
        public static Transform CurrentScreen()
        {
            try { var s = _machine != null ? _machine.CurrentState : null; return s != null ? s.transform : null; }
            catch { return null; }
        }
        private static SimpleGameMenuStateMachine _machine;

        public static void Update(bool toolsOpen, bool pauseWanted)
        {
            if (_machine == null) _machine = Object.FindAnyObjectByType<SimpleGameMenuStateMachine>();
            var menu = _machine != null ? _machine.CurrentMenu : null;
            bool open = menu == GameMenusEnum.GAME || menu == GameMenusEnum.CHEATER;
            GameMenuShown = open && !(_active && _hidden) && !toolsOpen;
            if (toolsOpen && !_active) Begin(pauseWanted);
            else if (!toolsOpen && _active) End();
            else if (_active) Keep();
        }

        /// <summary>The level is restarting: the game takes care of its menu and time, so leave both alone on close.</summary>
        public static void Forget() => _opened = _hidden = false;

        /// <summary>The in-level menu machine; on the title screen there is none with a game menu.</summary>
        private static SimpleGameMenuStateMachine Machine()
        {
            var m = Object.FindAnyObjectByType<SimpleGameMenuStateMachine>();
            return m != null && GameMenuState(m) != null ? m : null;
        }

        private static bool EscOpen(SimpleGameMenuStateMachine m) => m.CurrentMenu == GameMenusEnum.GAME;

        private static void Begin(bool pauseWanted)
        {
            _active = true;
            _opened = _hidden = false;
            var m = Machine();
            if (m == null) return;
            if (!EscOpen(m))
            {
                // only from plain gameplay, the same check Esc makes (not during the scene start or the ready screen)
                if (!pauseWanted || !(m.CurrentState is UISimpleMenusClosedState)) return;
                if (global::UI.ReadyScreen.ReadyScreen.IsVisible || global::UI.ReadyScreen.ReadyScreen.IsClosing) return;
                m.OpenMenu(GameMenusEnum.GAME);
                _opened = EscOpen(m);
            }
            Hide(m, true);
        }

        private static void Keep()
        {
            var m = Machine();
            if (m == null || !EscOpen(m))
            {
                // the Esc menu closed under us (Esc pressed, or a level change): the game runs again
                _opened = _hidden = false;
                return;
            }
            if (_hidden) Hide(m, true); // the menu's own fade-in coroutine would bring the buttons back
        }

        private static void End()
        {
            _active = false;
            var m = Machine();
            if (m != null && EscOpen(m))
            {
                if (_opened)
                {
                    // unpauses exactly like closing the Esc menu; the game's UI has to be on for that
                    try { Runner.WithGameUi(m.CloseMenu); }
                    catch (System.Exception e)
                    {
                        // never leave the game stuck in menu controls
                        Plugin.Log.LogWarning("Closing the game's menu: " + e.Message);
                        try { var c = Object.FindAnyObjectByType<Isto.Core.Inputs.Controls>(); if (c != null) c.SetControlMode(Isto.Core.Inputs.Controls.Mode.Gameplay); } catch { }
                        Time.timeScale = 1f;
                    }
                }
                else if (_hidden) Hide(m, false); // it was open before the tools: give its buttons back
            }
            _opened = _hidden = false;
        }

        private static void Hide(SimpleGameMenuStateMachine m, bool hide)
        {
            var state = GameMenuState(m);
            var group = state != null ? state.canvasGroup : null;
            if (group == null) return;
            if (hide) state.StopAllCoroutines();
            group.alpha = hide ? 0f : 1f;
            group.interactable = !hide;
            group.blocksRaycasts = !hide;
            _hidden = hide;
        }
    }
}
