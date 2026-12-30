namespace Chess.Protocol
{
    /// <summary>The values of the envelope's "type" field.</summary>
    public static class MessageTypes
    {
        // Client to server.
        public const string Auth = "auth";
        public const string Ping = "ping";
        public const string QueueJoin = "queue_join";
        public const string QueueLeave = "queue_leave";
        public const string Move = "move";
        public const string RequestState = "request_state";
        public const string Resign = "resign";
        public const string DrawOffer = "draw_offer";
        public const string DrawAccept = "draw_accept";
        public const string DrawDecline = "draw_decline";
        public const string LeaderboardRequest = "leaderboard_request";
        public const string MyGamesRequest = "my_games_request";
        public const string SavedMatchRequest = "saved_match_request";
        public const string LiveMatchesRequest = "live_matches_request";
        public const string Watch = "watch";
        public const string Unwatch = "unwatch";

        // Server to client.
        public const string AuthOk = "auth_ok";
        public const string AuthFailed = "auth_failed";
        public const string Pong = "pong";
        public const string QueueStatus = "queue_status";
        public const string MatchFound = "match_found";
        public const string MatchAbandoned = "match_abandoned";
        public const string MatchState = "match_state";
        public const string MoveApplied = "move_applied";
        public const string MoveRejected = "move_rejected";
        public const string GameOver = "game_over";
        public const string DrawOffered = "draw_offered";
        public const string DrawDeclined = "draw_declined";
        public const string OpponentDisconnected = "opponent_disconnected";
        public const string OpponentReconnected = "opponent_reconnected";
        public const string Leaderboard = "leaderboard";
        public const string MyGames = "my_games";
        public const string SavedMatch = "saved_match";
        public const string LiveMatches = "live_matches";
        public const string WatchState = "watch_state";
        public const string WatchMove = "watch_move";
        public const string WatchStatus = "watch_status";
        public const string WatchOver = "watch_over";
        public const string Viewers = "viewers";
        public const string Error = "error";
    }
}
