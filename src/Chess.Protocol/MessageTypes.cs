namespace Chess.Protocol
{
    /// <summary>The values of the envelope's "type" field.</summary>
    public static class MessageTypes
    {
        // Client to server.
        public const string Auth = "auth";
        public const string Ping = "ping";
        public const string Echo = "echo";
        public const string QueueJoin = "queue_join";
        public const string QueueLeave = "queue_leave";
        public const string Move = "move";
        public const string RequestState = "request_state";
        public const string Resign = "resign";
        public const string DrawOffer = "draw_offer";
        public const string DrawAccept = "draw_accept";
        public const string DrawDecline = "draw_decline";

        // Server to client.
        public const string AuthOk = "auth_ok";
        public const string AuthFailed = "auth_failed";
        public const string Pong = "pong";
        public const string EchoReply = "echo_reply";
        public const string QueueStatus = "queue_status";
        public const string MatchFound = "match_found";
        public const string MatchEnded = "match_ended";
        public const string MatchState = "match_state";
        public const string MoveApplied = "move_applied";
        public const string MoveRejected = "move_rejected";
        public const string GameOver = "game_over";
        public const string DrawOffered = "draw_offered";
        public const string DrawDeclined = "draw_declined";
        public const string OpponentDisconnected = "opponent_disconnected";
        public const string OpponentReconnected = "opponent_reconnected";
        public const string Error = "error";
    }
}
