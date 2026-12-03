namespace Chess.Protocol
{
    /// <summary>Machine-readable values of <see cref="Messages.ErrorPayload.Code"/>.</summary>
    public static class ErrorCodes
    {
        /// <summary>The text is not a valid envelope.</summary>
        public const string InvalidMessage = "invalid_message";

        /// <summary>The envelope is valid, but the receiver does not handle its type.</summary>
        public const string UnknownType = "unknown_type";

        /// <summary>The payload does not fit the message type.</summary>
        public const string InvalidPayload = "invalid_payload";

        /// <summary>Only "auth" and "ping" are handled before authentication.</summary>
        public const string NotAuthenticated = "not_authenticated";

        /// <summary>An authenticated connection cannot send "auth" again.</summary>
        public const string AlreadyAuthenticated = "already_authenticated";

        /// <summary>"queue_join" while the player is in a match.</summary>
        public const string AlreadyInMatch = "already_in_match";

        /// <summary>"match_leave", "move" or "request_state" without that match in progress.</summary>
        public const string NoMatch = "no_match";
    }
}
