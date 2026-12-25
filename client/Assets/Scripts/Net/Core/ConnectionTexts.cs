// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

namespace ChessClient.Net
{
    /// <summary>What the player is told about the connection to the server.</summary>
    public static class ConnectionTexts
    {
        public const string LoggingIn = "Logging in...";
        public const string Retrying = "Cannot reach the server. Trying again...";
        public const string Unreachable =
            "Cannot reach the server. Check your internet connection or try again later.";

        /// <summary>The start screen, while a saved login is being checked.</summary>
        /// <param name="gaveUp">True once the retries ran out.</param>
        public static string Start(ConnectionState state, bool gaveUp)
        {
            if (state == ConnectionState.WaitingToReconnect) return Retrying;

            return state == ConnectionState.Disconnected && gaveUp
                ? Unreachable + "\nYour saved login was kept."
                : LoggingIn;
        }

        /// <summary>The line at the bottom of the main screen.</summary>
        /// <param name="inMatch">True while a match is waiting for this player to return.</param>
        /// <param name="gaveUp">True once the retries ran out.</param>
        public static string Panel(ConnectionState state, bool inMatch, bool gaveUp)
        {
            switch (state)
            {
                case ConnectionState.Connected: return "Server: Connected";
                case ConnectionState.Connecting: return "Server: Connecting...";
                case ConnectionState.WaitingToReconnect:
                    return inMatch ? "Server: Reconnecting (in a match)" : Retrying;
                default: return gaveUp ? Unreachable : "Server: Not connected";
            }
        }

        /// <summary>
        /// For a server that refused this game's version, or null for any other cause.
        /// Trying again cannot help, so it is shown over the whole screen.
        /// </summary>
        public static string WrongVersion(DisconnectCause cause)
        {
            switch (cause)
            {
                case DisconnectCause.ClientOutdated:
                    return "This version of the game is out of date. Please update it.";
                case DisconnectCause.ServerOutdated:
                    return "The server has not been updated yet. Try again later.";
                default:
                    return null;
            }
        }
    }
}
