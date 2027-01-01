// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System.Linq;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>What the leaderboard shows besides its rows.</summary>
    public static class LeaderboardTexts
    {
        public const string Title = "Leaderboard";
        public const string Loading = "Loading...";
        public const string Failed = "The leaderboard could not be loaded.";
        public const string NotLoggedIn = "Log in to see the leaderboard.";
        public const string NotConnected = "Waiting for the server...";
        public const string NoPlace = "Finish a match to enter the leaderboard";

        /// <summary>The text in place of the rows, or null when there are rows to show.</summary>
        public static string Message(
            bool hasLogin, bool isConnected, QueryState state, LeaderboardPayload leaderboard)
        {
            if (!hasLogin) return NotLoggedIn;
            // Rows that were already loaded stay while the connection is down.
            if (state != QueryState.Loaded && !isConnected) return NotConnected;
            if (state == QueryState.Failed) return Failed;
            if (state != QueryState.Loaded) return Loading;

            return leaderboard.Entries.Length == 0 ? NoPlace : null;
        }

        /// <summary>Whether this row is the player who asked. Usernames are unique.</summary>
        public static bool IsYou(LeaderboardPayload leaderboard, LeaderboardEntryPayload entry) =>
            leaderboard.You != null && leaderboard.You.Username == entry.Username;

        /// <summary>Whether the player has a place that is not in the list, so it goes below it.</summary>
        public static bool IsYouBelow(LeaderboardPayload leaderboard) =>
            leaderboard.You != null && !leaderboard.Entries.Any(entry => IsYou(leaderboard, entry));
    }
}
