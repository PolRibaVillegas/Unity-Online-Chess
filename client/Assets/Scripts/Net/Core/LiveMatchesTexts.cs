// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>What the list of live matches shows.</summary>
    public static class LiveMatchesTexts
    {
        public const string Title = "Live matches";
        public const string Loading = "Loading...";
        public const string Failed = "The live matches could not be loaded.";
        public const string NotLoggedIn = "Log in to see live matches.";
        public const string NotConnected = "Waiting for the server...";
        public const string Empty = "No matches are being played right now.";

        /// <summary>The text in place of the rows, or null when there are rows to show.</summary>
        public static string Message(bool hasLogin, bool isConnected, QueryState state, LiveMatchesPayload live)
        {
            if (!hasLogin) return NotLoggedIn;
            // Unlike other lists, an old one is not kept: its matches may be over.
            if (!isConnected) return NotConnected;
            if (state == QueryState.Failed) return Failed;
            if (state != QueryState.Loaded) return Loading;

            return live.Matches.Length == 0 ? Empty : null;
        }

        /// <summary>Such as "Anna (1250) vs Bob (1190)". White goes first.</summary>
        public static string Players(LiveMatchPayload match) =>
            match.WhiteName + " (" + match.WhiteElo + ") vs " + match.BlackName + " (" + match.BlackElo + ")";

        public static string Move(LiveMatchPayload match) => "Move " + match.MoveNumber;
    }
}
