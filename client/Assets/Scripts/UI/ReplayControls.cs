using System;
using ChessClient.Net;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// Four buttons, and the arrow keys, to step through a list of moves. They go between the move
    /// list and the bottom clock.
    /// </summary>
    public sealed class ReplayControls
    {
        /// <summary>The height of the buttons, in canvas units.</summary>
        public const float Height = 80f;

        private readonly MoveLine _line;
        private readonly Action _moved;
        private readonly Button _start;
        private readonly Button _back;
        private readonly Button _forward;
        private readonly Button _end;

        /// <param name="right">The distance from the right edge of the canvas to the buttons.</param>
        /// <param name="bottom">The distance from the bottom edge.</param>
        /// <param name="width">The width of the four buttons together.</param>
        /// <param name="moved">Called after going to another position.</param>
        public ReplayControls(
            RectTransform canvas, MoveLine line, float right, float bottom, float width, Action moved)
        {
            _line = line;
            _moved = moved;

            float step = (width - Height) / 3f;
            _start = CreateButton(canvas, "|<", new Vector2(-right - 3f * step, bottom), _line.GoToStart);
            _back = CreateButton(canvas, "<", new Vector2(-right - 2f * step, bottom), _line.GoBack);
            _forward = CreateButton(canvas, ">", new Vector2(-right - step, bottom), _line.GoForward);
            _end = CreateButton(canvas, ">|", new Vector2(-right, bottom), _line.GoToEnd);
            Refresh();
        }

        /// <summary>Turns off the buttons that lead nowhere. Call it when the position changed.</summary>
        public void Refresh()
        {
            _start.interactable = _back.interactable = _line.CanGoBack;
            _forward.interactable = _end.interactable = _line.CanGoForward;
        }

        /// <summary>Call it every frame.</summary>
        public void ReadKeys()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;

            PressWith(keyboard.leftArrowKey, _back);
            PressWith(keyboard.rightArrowKey, _forward);
            PressWith(keyboard.upArrowKey, _start);
            PressWith(keyboard.downArrowKey, _end);
        }

        private static void PressWith(KeyControl key, Button button)
        {
            if (key.wasPressedThisFrame && button.interactable) button.onClick.Invoke();
        }

        private Button CreateButton(RectTransform canvas, string text, Vector2 position, Action go)
        {
            Button button = UiFactory.CreateHexagonButton(
                canvas, text, new Vector2(1f, 0f), position, Height, Theme.Button, () =>
                {
                    go();
                    _moved();
                });
            // Otherwise the arrow keys would also move the selection from button to button.
            button.navigation = new Navigation { mode = Navigation.Mode.None };

            TextMeshProUGUI label = UiFactory.CreateLabel(
                (RectTransform)button.transform, text, 36f, new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(Height, Height));
            label.color = Theme.Background;
            // The signs are not tags.
            label.richText = false;
            return button;
        }
    }
}
