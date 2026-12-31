using System;
using ChessClient.Game;
using ChessClient.Net;
using ChessClient.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// What the replay of a match and the analysis board have in common: going through a list of
    /// moves with buttons, the arrow keys and clicks on the moves, and trying other moves on the board.
    /// </summary>
    public sealed class MoveExplorer
    {
        private readonly MoveLine _line;
        private readonly GameController _controller;
        private readonly GameHud _hud;
        private readonly ReplayControls _controls;
        private readonly Button _leaveSideLine;
        private readonly Action _shown;

        /// <param name="controller">It must show the position of the line and play its moves there.</param>
        /// <param name="leaveText">The button that goes from the side line to where it starts.</param>
        /// <param name="leaveY">Where that button is, from the top of the canvas.</param>
        /// <param name="shown">Called after showing a position, for the rest of the screen.</param>
        public MoveExplorer(
            RectTransform canvas, MoveLine line, GameController controller, GameHud hud, string leaveText,
            float leaveY, Action shown)
        {
            _line = line;
            _controller = controller;
            _hud = hud;
            _shown = shown;

            _controls = hud.AddReplayControls(canvas, line, Show);
            _leaveSideLine = CreateButton(canvas, leaveText, leaveY, () =>
            {
                line.GoToMainLine(line.SideLineStart);
                Show();
            });
            controller.MoveApplied += Show;
            controller.SoundsBackwards = true;
            Show();
        }

        /// <summary>A button in the left column that the arrow keys, which are for the moves, do not select.</summary>
        public static Button CreateButton(RectTransform canvas, string text, float y, UnityAction onClick)
        {
            Button button = UiFactory.CreateButton(canvas, text, new Vector2(0f, 1f), new Vector2(30f, y), onClick);
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            return button;
        }

        /// <summary>Shows the position of the line. Call it after changing the line from outside.</summary>
        public void Show() => Show(false);

        /// <summary>
        /// Shows the line after a move was added to it that the player did not ask for. The list of moves is not
        /// scrolled if the player is reading another part of it.
        /// </summary>
        public void ShowExtended() => Show(true);

        private void Show(bool keepsPlace)
        {
            // The arrow keys also work while a piece is dragged or a promotion is chosen.
            _controller.CancelMove();
            _controller.Refresh();
            _hud.ShowReplay(_line, keepsPlace);
            _controls.Refresh();
            _leaveSideLine.gameObject.SetActive(_line.IsInSideLine);
            _shown();
        }

        /// <summary>Call it every frame.</summary>
        public void ReadKeys() => _controls.ReadKeys();
    }
}
