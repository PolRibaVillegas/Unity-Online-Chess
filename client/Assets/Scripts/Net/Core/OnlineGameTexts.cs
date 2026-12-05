// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using Chess.Core;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>What the player is told during an online game and when it ends.</summary>
    public static class OnlineGameTexts
    {
        public const string Starting = "Starting the game...";
        public const string LoadFailed = "Could not load\nthe game";
        public const string UpdateFailed = "Could not update\nthe game";
        public const string MoveRejected = "Move rejected";
        public const string YourMove = "Your move";
        public const string OpponentsMove = "Opponent's move";
        public const string Check = "Check!";
        public const string Reconnecting = "Reconnecting...";

        public const string DrawDeclined = "Draw declined";
        public const string OfferDraw = "Offer draw";
        public const string DrawOffered = "Draw offered";
        public const string OfferDrawQuestion = "Offer a draw?";
        public const string Offer = "Offer";
        public const string Cancel = "Cancel";
        public const string OpponentOffersDraw = "Your opponent\noffers a draw";
        public const string Accept = "Accept";
        public const string Decline = "Decline";

        public const string Resign = "Resign";
        public const string ResignQuestion = "Resign this game?";
        public const string KeepPlaying = "Keep playing";
        public const string BackToMenu = "Back to menu";
        public const string ViewBoard = "View board";

        public const string YouWin = "You win";
        public const string YouLose = "You lose";
        public const string Draw = "Draw";
        public const string GameOver = "Game over";

        /// <summary>The text beside the board.</summary>
        public static string Status(OnlineGame game)
        {
            if (game.Phase == OnlineGamePhase.None) return "";
            if (game.Phase == OnlineGamePhase.Over) return Lines(Title(game), Reason(game.Reason));
            if (game.IsReconnecting) return Reconnecting;
            if (game.Position == null) return game.IsStateInvalid ? LoadFailed : Starting;
            if (game.IsStateInvalid) return UpdateFailed;

            string text = game.Position.SideToMove == game.MyColor ? YourMove : OpponentsMove;
            if (game.Position.IsCheck) text = Lines(text, Check);
            if (game.WasDrawDeclined) text = Lines(DrawDeclined, text);
            return game.WasMoveRejected ? Lines(MoveRejected, text) : text;
        }

        /// <summary>The label of the button that offers a draw.</summary>
        public static string DrawButton(OnlineGame game)
        {
            if (game.IsDrawOfferedByMe) return DrawOffered;

            int moves = game.MovesUntilDrawOffer;
            if (moves == 0) return OfferDraw;
            return OfferDraw + " (" + moves + (moves == 1 ? " move)" : " moves)");
        }

        /// <summary>
        /// The first-move grace left, rounded up like the clocks, such as "Grace 0:07".
        /// Null when none is left.
        /// </summary>
        public static string Grace(double seconds)
        {
            if (seconds <= 0) return null;

            int whole = (int)Math.Ceiling(seconds);
            return $"Grace {whole / 60}:{whole % 60:00}";
        }

        /// <summary>
        /// While the opponent is offline, such as "Opponent disconnected\n0:42 left to return",
        /// rounded up like the clocks. Null while they are connected.
        /// </summary>
        public static string OpponentAway(double? secondsLeft)
        {
            if (secondsLeft == null) return null;

            int whole = (int)Math.Ceiling(Math.Max(0, secondsLeft.Value));
            return $"Opponent disconnected\n{whole / 60}:{whole % 60:00} left to return";
        }

        /// <summary>How a finished game went for this player.</summary>
        public static string Title(OnlineGame game)
        {
            if (game.Result == GameResults.Draw) return Draw;
            if (game.Result != GameResults.White && game.Result != GameResults.Black) return GameOver;

            string mine = game.MyColor == PlayerColor.White ? GameResults.White : GameResults.Black;
            return game.Result == mine ? YouWin : YouLose;
        }

        /// <summary>Why the game ended. Empty for a reason this client does not know.</summary>
        public static string Reason(string reason)
        {
            switch (reason)
            {
                case GameOverReasons.Checkmate: return "Checkmate";
                case GameOverReasons.Stalemate: return "Stalemate";
                case GameOverReasons.ThreefoldRepetition: return "Threefold repetition";
                case GameOverReasons.FiftyMoves: return "50-move rule";
                case GameOverReasons.InsufficientMaterial: return "Insufficient material";
                case GameOverReasons.Timeout: return "Time ran out";
                case GameOverReasons.TimeoutInsufficientMaterial:
                    return "Time ran out, but checkmate\nwas not possible";
                case GameOverReasons.Resignation: return "Resignation";
                case GameOverReasons.DrawAgreement: return "Draw by agreement";
                case GameOverReasons.Abandonment: return "Abandonment: did not\nreturn in time";
                case GameOverReasons.AbandonmentInsufficientMaterial:
                    return "Abandonment, but checkmate\nwas not possible";
                case GameOverReasons.BothDisconnected: return "Both players\ndisconnected";
                default: return "";
            }
        }

        private static string Lines(string first, string second) =>
            string.IsNullOrEmpty(second) ? first : first + "\n" + second;
    }
}
