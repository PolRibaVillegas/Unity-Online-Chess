using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>The time rules of a match.</summary>
    public sealed class TimeControlPayload
    {
        [JsonProperty("initialSeconds", Required = Required.Always)]
        public int InitialSeconds { get; set; }

        [JsonProperty("incrementSeconds", Required = Required.Always)]
        public int IncrementSeconds { get; set; }

        /// <summary>Free time on each player's first move, before their clock goes down.</summary>
        [JsonProperty("firstMoveGraceSeconds", Required = Required.Always)]
        public int FirstMoveGraceSeconds { get; set; }
    }

    /// <summary>
    /// Payload of "match_found", sent by the server on its own (it has no request id) to both
    /// players when they are paired. It also ends the search.
    /// </summary>
    public sealed class MatchFoundPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>This player's color: one of <see cref="MatchColors"/>.</summary>
        [JsonProperty("color", Required = Required.Always)]
        public string Color { get; set; }

        [JsonProperty("opponentName", Required = Required.Always)]
        public string OpponentName { get; set; }

        /// <summary>The opponent's Elo as it was when they logged in.</summary>
        [JsonProperty("opponentElo", Required = Required.Always)]
        public int OpponentElo { get; set; }

        [JsonProperty("timeControl", Required = Required.Always)]
        public TimeControlPayload TimeControl { get; set; }

        /// <summary>
        /// True when the match was already going on: the player has logged in again, or a newer
        /// connection of the same account has taken over. False when the players have just been paired.
        /// </summary>
        [JsonProperty("resumed")]
        public bool Resumed { get; set; }
    }

    public static class MatchColors
    {
        public const string White = "white";
        public const string Black = "black";
    }

    /// <summary>
    /// Payload of "opponent_disconnected": the opponent's connection ended. If they do not return
    /// within <see cref="MsLeft"/>, the player who stayed wins. The server sends it on its own.
    /// </summary>
    public sealed class OpponentDisconnectedPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>Time the opponent has left to return, in whole milliseconds.</summary>
        [JsonProperty("msLeft", Required = Required.Always)]
        public long MsLeft { get; set; }
    }

    /// <summary>Payload of "opponent_reconnected": the opponent is back, and their disconnect timer has stopped.</summary>
    public sealed class OpponentReconnectedPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }
    }

    /// <summary>
    /// Payload of "match_ended", which servers before protocol version 3 sent when a match was dropped
    /// without a result. The server no longer sends it; it stays only until the client stops handling it.
    /// </summary>
    public sealed class MatchEndedPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>One of <see cref="MatchEndReasons"/>.</summary>
        [JsonProperty("reason", Required = Required.Always)]
        public string Reason { get; set; }
    }

    public static class MatchEndReasons
    {
        /// <summary>The opponent's connection ended, or their login was replaced or logged out.</summary>
        public const string OpponentDisconnected = "opponent_disconnected";
    }
}
