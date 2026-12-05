using System;
using System.Collections.Generic;
using System.Text;
using Chess.Core;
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

        private static readonly Color IdleClock = new Color(0.25f, 0.27f, 0.31f);
        private static readonly Color RunningClock = new Color(0.2f, 0.45f, 0.28f);

        private readonly TextMeshProUGUI _status;
        private readonly TextMeshProUGUI _moveList;
        private readonly ScrollRect _moveScroll;
        private readonly ClockPanel _topClock;
        private readonly ClockPanel _bottomClock;

        public GameHud(RectTransform canvas)
        {
            var left = new Vector2(0f, 0.5f);
            _status = UiFactory.CreateLabel(
                canvas, "", 40f, left, new Vector2(EdgeGap, 0f), new Vector2(PanelWidth, 300f));

            _topClock = new ClockPanel(canvas, new Vector2(1f, 1f), new Vector2(-EdgeGap, -EdgeGap));
            _bottomClock = new ClockPanel(canvas, new Vector2(1f, 0f), new Vector2(-EdgeGap, EdgeGap));

            // The list fills the height between the two clocks.
            float clockSpace = EdgeGap + ClockHeight + 20f;
            _moveScroll = UiFactory.CreateScrollingText(canvas, "Move list", out _moveList);
            var rect = (RectTransform)_moveScroll.transform;
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.offsetMin = new Vector2(-EdgeGap - PanelWidth, clockSpace);
            rect.offsetMax = new Vector2(-EdgeGap, -clockSpace);
        }

        public void ShowStatus(GameState game)
        {
            _status.text = DescribeStatus(game);
        }

        /// <summary>Replaces the status with a plain text.</summary>
        public void ShowText(string text)
        {
            _status.text = text;
        }

        /// <summary>
        /// Writes the history in numbered pairs. The first number and color come from the
        /// starting position, which may be a FEN with black to move.
        /// </summary>
        public void ShowMoves(IReadOnlyList<MoveRecord> history, int firstMoveNumber)
        {
            var text = new StringBuilder();
            int number = firstMoveNumber;

            for (int i = 0; i < history.Count; i++)
            {
                MoveRecord record = history[i];
                if (record.Piece.Color == PlayerColor.White)
                {
                    text.Append(number).Append(". ").Append(record.San);
                }
                else
                {
                    if (i == 0) text.Append(number).Append("...");
                    text.Append("   ").Append(record.San).Append('\n');
                    number++;
                }
            }

            _moveList.text = text.ToString();

            // Keep the newest move visible.
            Canvas.ForceUpdateCanvases();
            _moveScroll.verticalNormalizedPosition = 0f;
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
                _background.color = isRunning ? RunningClock : IdleClock;
            }
        }
    }
}
