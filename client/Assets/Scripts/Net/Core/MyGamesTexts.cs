// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Globalization;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>The list of the player's finished matches.</summary>
    public static class MyGamesTexts
    {
        public const string Title = "My games";
        public const string Loading = "Loading...";
        public const string Failed = "Your games could not be loaded.";
        public const string NotConnected = "Waiting for the server...";
        public const string Empty = "You have not finished a match yet.";
        public const string Opening = "Opening the game...";
        public const string OpenFailed = "This game could not be opened.";
        public const string Back = "Back to my games";
        public const string LastGame = "My last game";

        /// <summary>
        /// The text under the board in the main menu. The board opens the list, or without a
        /// connection only the last match, if it is on this PC.
        /// </summary>
        public static string BoardCaption(bool isConnected, bool hasLastGame) =>
            !isConnected && hasLastGame ? LastGame : Title;

        /// <summary>The text in place of the rows, or null when there are rows to show.</summary>
        public static string Message(bool isConnected, QueryState state, MyGamesPayload games)
        {
            // Rows that were already loaded stay while the connection is down.
            if (state != QueryState.Loaded && !isConnected) return NotConnected;
            if (state == QueryState.Failed) return Failed;
            if (state != QueryState.Loaded) return Loading;

            return games.Games.Length == 0 ? Empty : null;
        }

        /// <summary>How it went for the player: "Won", "Lost" or "Draw".</summary>
        public static string Result(SavedMatchSummaryPayload game)
        {
            if (game.Result == GameResults.Draw) return "Draw";

            return IsWon(game) ? "Won" : "Lost";
        }

        public static bool IsWon(SavedMatchSummaryPayload game) =>
            game.Result == (game.Color == MatchColors.Black ? GameResults.Black : GameResults.White);

        public static string Color(SavedMatchSummaryPayload game) =>
            game.Color == MatchColors.Black ? "Black" : "White";

        /// <summary>Such as "vs Anna (1210)", with the Elo from before the match.</summary>
        public static string Opponent(SavedMatchSummaryPayload game) =>
            "vs " + game.OpponentName + " (" + game.OpponentElo + ")";

        /// <summary>Such as "+16", "-16" or "+0".</summary>
        public static string EloChange(SavedMatchSummaryPayload game) =>
            (game.Elo.After - game.Elo.Before).ToString("+0;-0;+0", CultureInfo.InvariantCulture);

        /// <summary>When it ended, on this PC's calendar.</summary>
        public static string Date(SavedMatchSummaryPayload game) =>
            Date(DateTimeOffset.FromUnixTimeMilliseconds(game.EndedAt).LocalDateTime, DateTime.Now);

        /// <summary>Such as "28 Dec", with the year if it is not this one.</summary>
        public static string Date(DateTime date, DateTime today) =>
            date.ToString(date.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
    }
}
