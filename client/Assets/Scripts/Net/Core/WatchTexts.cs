// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>What a viewer is told about the match.</summary>
    public static class WatchTexts
    {
        public const string Stop = "Stop watching";
        public const string BackToLive = "Back to live";
        public const string EarlierPosition = "Earlier position";
        public const string EndedWhileAway = "The match ended\nwhile you were\ndisconnected";
        public const string Lost = "This match cannot\nbe watched any more";
        public const string NotRated = "Not rated";

        /// <summary>Why a match that was clicked did not open.</summary>
        /// <param name="code">One of <see cref="ErrorCodes"/>, or null.</param>
        public static string Refused(string code)
        {
            switch (code)
            {
                case ErrorCodes.NoMatch: return "This match has already ended.";
                case ErrorCodes.TooManyViewers: return "This match has too many viewers.";
                case ErrorCodes.AlreadyInMatch: return "Finish your own match first.";
                case ErrorCodes.AlreadySearching: return "Stop searching for a match first.";
                default: return "The match could not be opened. Try again.";
            }
        }

        /// <summary>The text beside the board. A side line has its own.</summary>
        /// <param name="connection">What the connection is doing, shown while it is being restored.</param>
        public static string Status(WatchedGame game, string connection)
        {
            if (game.Phase == WatchPhase.Over) return Ending(game);
            if (game.Phase != WatchPhase.Watching) return "";
            if (game.IsReconnecting) return OnlineGameTexts.Reconnecting + "\n" + connection;
            if (!game.IsAtNewest) return EarlierPosition;

            GameState position = game.Line.Position;
            string turn = position.SideToMove + " to move";
            return position.IsCheck ? turn + "\n" + OnlineGameTexts.Check : turn;
        }

        /// <summary>
        /// While players are offline, such as "White disconnected\n0:42 left to return", rounded up like the
        /// clocks. Null while both are connected.
        /// </summary>
        public static string Away(WatchedGame game)
        {
            double? white = game.ReturnSecondsLeft(PlayerColor.White);
            double? black = game.ReturnSecondsLeft(PlayerColor.Black);
            if (white != null && black != null) return "Both players\ndisconnected";
            if (white == null && black == null) return null;

            int whole = (int)Math.Ceiling(white ?? black.Value);
            return (white != null ? PlayerColor.White : PlayerColor.Black)
                + $" disconnected\n{whole / 60}:{whole % 60:00} left to return";
        }

        private static string Ending(WatchedGame game)
        {
            if (game.Result == null) return game.EndedWhileAway ? EndedWhileAway : Lost;

            string text = Title(game.Result);
            string reason = OnlineGameTexts.Reason(game.Reason);
            if (reason.Length > 0) text += "\n" + reason;
            return game.Elo == null
                ? text + "\n" + NotRated
                : text + "\n" + EloOf("White", game.Elo.White) + "\n" + EloOf("Black", game.Elo.Black);
        }

        private static string Title(string result)
        {
            switch (result)
            {
                case GameResults.White: return "White wins";
                case GameResults.Black: return "Black wins";
                case GameResults.Draw: return OnlineGameTexts.Draw;
                default: return OnlineGameTexts.GameOver;
            }
        }

        // Such as "White: 1216 (+16)".
        private static string EloOf(string color, EloChangePayload elo) =>
            color + ": " + elo.After + " (" + OnlineGameTexts.Signed(elo.After - elo.Before) + ")";
    }
}
