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
        public const string NotRated = "Not rated: your Elo did not change";

        /// <summary>The text beside the board.</summary>
        public static string Status(OnlineGame game)
        {
            if (game.Phase == OnlineGamePhase.None) return "";
            if (game.Phase == OnlineGamePhase.Over) return Ending(game.Result, game.MyColor, game.Reason, game.MyElo);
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

        public const string RetryNow = "Retry now";

        public const string LeaveWarning =
            "The match goes on without you. You lose if you are not back within 60 seconds.";

        /// <summary>
        /// The line under "Reconnecting...": what the connection is doing, such as "Retry 3 in 2 s".
        /// </summary>
        /// <param name="retry">The coming retry, while waiting.</param>
        /// <param name="secondsUntilRetry">Time left before it, while waiting.</param>
        public static string ReconnectingDetail(ConnectionState state, int retry, double secondsUntilRetry)
        {
            switch (state)
            {
                case ConnectionState.WaitingToReconnect:
                    int seconds = (int)Math.Ceiling(Math.Max(0, secondsUntilRetry));
                    return seconds == 0 ? $"Retry {retry}..." : $"Retry {retry} in {seconds} s";
                case ConnectionState.Connecting: return "Connecting...";
                case ConnectionState.Connected: return "Getting the match back...";
                default: return "Not connected";
            }
        }

        /// <summary>How a finished game went for this player.</summary>
        public static string Title(OnlineGame game) => Title(game.Result, game.MyColor);

        private static string Title(string result, PlayerColor myColor)
        {
            if (result == GameResults.Draw) return Draw;
            if (result != GameResults.White && result != GameResults.Black) return GameOver;

            string mine = myColor == PlayerColor.White ? GameResults.White : GameResults.Black;
            return result == mine ? YouWin : YouLose;
        }

        /// <summary>The text beside the board after the game: how it went, why it ended and the rating.</summary>
        public static string Ending(string result, PlayerColor myColor, string reason, EloChangePayload elo) =>
            Lines(Lines(Title(result, myColor), Reason(reason)), Elo(elo));

        /// <summary>The player's new rating and the change, such as "Elo 1216 (+16)".</summary>
        /// <param name="elo">Null for a finished game that the server could not rate.</param>
        public static string Elo(EloChangePayload elo)
        {
            if (elo == null) return NotRated;

            return "Elo " + elo.After + " (" + Signed(elo.After - elo.Before) + ")";
        }

        /// <summary>Such as "+16" or "-16".</summary>
        public static string Signed(int change) => (change < 0 ? "-" : "+") + Math.Abs(change);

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
