using System;
using System.Collections.Generic;
using Chess.Core;
using ChessClient.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>The information around the board: status text, move list and both clocks.</summary>
    public sealed class GameHud
    {
        /// <summary>Width in canvas units that the HUD and buttons need on each side of the board.</summary>
        public const float SideWidth = 410f;

        private const float PanelWidth = 360f;
        private const float EdgeGap = 30f;
        private const float ClockHeight = 100f;
        private const float Gap = 20f;

        // Left free above and below the move list, for the clocks if there are any.
        private readonly float _verticalSpace;

        private readonly TextMeshProUGUI _status;
        private readonly MoveListView _moveList;
        private readonly ClockPanel _topClock;
        private readonly ClockPanel _bottomClock;

        /// <param name="withClocks">Without them, the move list takes their place. Do not call ShowClocks then.</param>
        public GameHud(RectTransform canvas, bool withClocks = true)
        {
            var left = new Vector2(0f, 0.5f);
            _status = UiFactory.CreateLabel(
                canvas, "", 40f, left, new Vector2(EdgeGap, 0f), new Vector2(PanelWidth, 300f));

            _verticalSpace = withClocks ? EdgeGap + ClockHeight + Gap : EdgeGap;
            if (withClocks)
            {
                _topClock = new ClockPanel(canvas, new Vector2(1f, 1f), new Vector2(-EdgeGap, -EdgeGap));
                _bottomClock = new ClockPanel(canvas, new Vector2(1f, 0f), new Vector2(-EdgeGap, EdgeGap));
            }

            _moveList = MoveListView.Create(canvas);
            PlaceMoveList(_verticalSpace);
        }

        /// <param name="title">A line above the status, or null.</param>
        public void ShowStatus(GameState game, string title = null)
        {
            string status = DescribeStatus(game);
            _status.text = title == null ? status : title + "\n" + status;
        }

        /// <summary>Replaces the status with a plain text.</summary>
        public void ShowText(string text)
        {
            _status.text = text;
        }

        /// <summary>
        /// Shows the moves of a game in progress. The first number comes from the starting position,
        /// which may be a FEN.
        /// </summary>
        public void ShowMoves(IReadOnlyList<MoveRecord> history, int firstMoveNumber) =>
            _moveList.ShowNewest(MoveListText.Write(history, firstMoveNumber));

        /// <summary>Shows all the moves of a list, with the one of the position marked.</summary>
        /// <param name="keepsPlace">As in <see cref="MoveListView.ShowCurrent"/>.</param>
        public void ShowReplay(MoveLine line, bool keepsPlace = false) =>
            _moveList.ShowCurrent(MoveListText.Write(line), line.Ply, line.IsInSideLine, keepsPlace);

        /// <summary>Adds the buttons to step through a list of moves, and makes its moves clickable.</summary>
        /// <param name="moved">Called after going to another position.</param>
        public ReplayControls AddReplayControls(RectTransform canvas, MoveLine line, Action moved)
        {
            PlaceMoveList(_verticalSpace + ReplayControls.Height + Gap);
            _moveList.MoveClicked += (ply, inSideLine) =>
            {
                if (inSideLine) line.GoToSideLine(ply);
                else line.GoToMainLine(ply);
                moved();
            };
            return new ReplayControls(canvas, line, EdgeGap, _verticalSpace, PanelWidth, moved);
        }

        /// <summary>
        /// Each clock sits on the same side as its player's pieces. The note, if any, is written
        /// under the time of the running clock.
        /// </summary>
        public void ShowClocks(
            double white, double black, PlayerColor? running, PlayerColor bottom, string runningNote = null)
        {
            PlayerColor top = bottom.Opponent();
            _bottomClock.Show(
                bottom, bottom == PlayerColor.White ? white : black, running == bottom,
                running == bottom ? runningNote : null);
            _topClock.Show(
                top, top == PlayerColor.White ? white : black, running == top,
                running == top ? runningNote : null);
        }

        // The list fills the height from this distance to the top clock, or to the top.
        private void PlaceMoveList(float bottom)
        {
            var rect = (RectTransform)_moveList.transform;
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.offsetMin = new Vector2(-EdgeGap - PanelWidth, bottom);
            rect.offsetMax = new Vector2(-EdgeGap, -_verticalSpace);
        }

        private static string DescribeStatus(GameState game)
        {
            switch (game.Status)
            {
                case GameStatus.Ongoing:
                    string turn = game.SideToMove + " to move";
                    return game.IsCheck ? turn + "\nCheck!" : turn;
                case GameStatus.Checkmate:
                    return "Checkmate\n" + game.Winner + " wins";
                case GameStatus.Stalemate:
                    return "Draw\nStalemate";
                case GameStatus.DrawByInsufficientMaterial:
                    return "Draw\nInsufficient material";
                case GameStatus.DrawByFiftyMoveRule:
                    return "Draw\n50-move rule";
                case GameStatus.DrawByRepetition:
                    return "Draw\nThreefold repetition";
                default:
                    return game.Status.ToString();
            }
        }

        private sealed class ClockPanel
        {
            private readonly Image _background;
            private readonly TextMeshProUGUI _label;

            public ClockPanel(RectTransform canvas, Vector2 anchor, Vector2 position)
            {
                var size = new Vector2(PanelWidth, ClockHeight);
                _background = UiFactory.CreatePanel(canvas, "Clock", anchor, position, size);

                var center = new Vector2(0.5f, 0.5f);
                _label = UiFactory.CreateLabel(
                    (RectTransform)_background.transform, "", 40f, center, Vector2.zero, size);
            }

            public void Show(PlayerColor color, double seconds, bool isRunning, string note)
            {
                // Rounded up, so 0:00 only appears when no time is left.
                var time = TimeSpan.FromSeconds(Math.Ceiling(seconds));
                string text = color + "   " + (int)time.TotalMinutes + ":" + time.Seconds.ToString("00");
                _label.text = note == null ? text : text + "\n<size=65%>" + note + "</size>";
                _background.color = isRunning ? Theme.Accent : Theme.Panel;
                _label.color = isRunning ? Theme.Background : Theme.Text;
            }
        }
    }
}
