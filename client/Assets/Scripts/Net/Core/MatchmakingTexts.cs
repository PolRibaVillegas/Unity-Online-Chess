// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;

namespace ChessClient.Net
{
    /// <summary>What the player is told while searching for a match and playing one.</summary>
    public static class MatchmakingTexts
    {
        public const string NotConnected = "Not connected to the server.";
        public const string Ready = "Ready to play.";

        public const string FindMatch = "Find match";
        public const string CancelSearch = "Cancel search";
        public const string LeaveMatch = "Leave match";

        /// <summary>The label of the one button that starts, cancels or leaves.</summary>
        public static string ButtonLabel(MatchmakingState state)
        {
            switch (state)
            {
                case MatchmakingState.Searching: return CancelSearch;
                case MatchmakingState.InMatch: return LeaveMatch;
                default: return FindMatch;
            }
        }

        /// <param name="searchingFor">How long the search has lasted. Used only while searching.</param>
        /// <param name="match">Used only in a match.</param>
        public static string Status(MatchmakingState state, bool connected, TimeSpan searchingFor, MatchInfo match)
        {
            if (!connected) return NotConnected;

            switch (state)
            {
                case MatchmakingState.Searching: return "Searching... " + Elapsed(searchingFor);
                case MatchmakingState.InMatch: return match == null ? Ready : Found(match);
                default: return Ready;
            }
        }

        /// <summary>Time that has passed, rounded down, such as "0:07" or "1:05".</summary>
        public static string Elapsed(TimeSpan time)
        {
            int seconds = Math.Max(0, (int)Math.Floor(time.TotalSeconds));
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        public static string Found(MatchInfo match)
        {
            string color = match.IsWhite ? "White" : "Black";
            return $"Match found: you play {color} against {match.OpponentName} (Elo {match.OpponentElo}), " +
                   TimeControl(match) + ".";
        }

        /// <summary>For example "5:00 each" or "5:00 + 3 s each".</summary>
        public static string TimeControl(MatchInfo match)
        {
            string time = Elapsed(TimeSpan.FromSeconds(match.InitialSeconds));
            return match.IncrementSeconds > 0 ? $"{time} + {match.IncrementSeconds} s each" : time + " each";
        }

        /// <summary>Why the last match ended.</summary>
        public static string MatchEnded(MatchEndCause cause)
        {
            switch (cause)
            {
                case MatchEndCause.YouLeft: return "You left the match.";
                case MatchEndCause.OpponentLeft: return "Your opponent left the match.";
                case MatchEndCause.OpponentDisconnected: return "Your opponent disconnected.";
                case MatchEndCause.ConnectionLost: return "Connection lost. The match ended.";
                default: return "The match ended.";
            }
        }
    }
}
