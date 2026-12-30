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

        /// <summary>
        /// "auth" with another protocol version. The payload has <see cref="Messages.ErrorPayload.ServerVersion"/>,
        /// and the server closes the connection after it.
        /// </summary>
        public const string VersionMismatch = "version_mismatch";

        /// <summary>"queue_join" or "watch" while the player is in a match.</summary>
        public const string AlreadyInMatch = "already_in_match";

        /// <summary>
        /// A message about a match (such as "move" or "resign") without that match in progress, or
        /// "saved_match_request" for a match that the player has not finished. Also "watch" for a match
        /// that is not being played.
        /// </summary>
        public const string NoMatch = "no_match";

        /// <summary>"watch" while the player is searching for a match.</summary>
        public const string AlreadySearching = "already_searching";

        /// <summary>"watch" for a match that already has as many viewers as it can have.</summary>
        public const string TooManyViewers = "too_many_viewers";

        /// <summary>"draw_offer" while the sender's offer is pending, or too soon after their last one.</summary>
        public const string DrawOfferNotAllowed = "draw_offer_not_allowed";

        /// <summary>"draw_accept" or "draw_decline" without an offer from the opponent.</summary>
        public const string NoDrawOffer = "no_draw_offer";

        /// <summary>The server could not read what was asked for. The connection goes on, and the client may ask again.</summary>
        public const string Unavailable = "unavailable";
    }
}
