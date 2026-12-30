using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>Payload of "watch". "unwatch" has none.</summary>
    public sealed class WatchPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }
    }

    /// <summary>Payload of "watch_state", the reply to "watch": everything a viewer needs to show the match.</summary>
    public sealed class WatchStatePayload
    {
        [JsonProperty("white", Required = Required.Always)]
        public WatchedPlayerPayload White { get; set; }

        [JsonProperty("black", Required = Required.Always)]
        public WatchedPlayerPayload Black { get; set; }

        /// <summary>The main time each player started with.</summary>
        [JsonProperty("initialSeconds", Required = Required.Always)]
        public int InitialSeconds { get; set; }

        /// <summary>As the players get it, but a pending draw offer is left out: it is between them.</summary>
        [JsonProperty("state", Required = Required.Always)]
        public MatchStatePayload State { get; set; }

        /// <summary>How many are watching, the receiver included.</summary>
        [JsonProperty("viewers", Required = Required.Always)]
        public int Viewers { get; set; }
    }

    public sealed class WatchedPlayerPayload
    {
        [JsonProperty("name", Required = Required.Always)]
        public string Name { get; set; }

        /// <summary>The Elo when the match started.</summary>
        [JsonProperty("elo", Required = Required.Always)]
        public int Elo { get; set; }
    }

    /// <summary>Payload of "watch_status", sent to the viewers when a player disconnects or returns.</summary>
    public sealed class WatchStatusPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        [JsonProperty("clocks", Required = Required.Always)]
        public ClocksPayload Clocks { get; set; }

        /// <summary>
        /// The disconnect timers of the players who are offline, or null when both are connected. With
        /// both offline, the timers and the clocks are paused.
        /// </summary>
        [JsonProperty("disconnectMsLeft", NullValueHandling = NullValueHandling.Ignore)]
        public DisconnectTimersPayload DisconnectMsLeft { get; set; }
    }

    /// <summary>Payload of "watch_over", sent to the viewers when the match ends. They stop watching with it.</summary>
    public sealed class WatchOverPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>One of <see cref="GameResults"/>.</summary>
        [JsonProperty("result", Required = Required.Always)]
        public string Result { get; set; }

        /// <summary>One of <see cref="GameOverReasons"/>.</summary>
        [JsonProperty("reason", Required = Required.Always)]
        public string Reason { get; set; }

        [JsonProperty("clocks", Required = Required.Always)]
        public ClocksPayload Clocks { get; set; }

        /// <summary>Null if the match could not be rated.</summary>
        [JsonProperty("elo", NullValueHandling = NullValueHandling.Ignore)]
        public EloChangesPayload Elo { get; set; }
    }

    /// <summary>Payload of "viewers", sent to the players and the viewers when the number of viewers changes.</summary>
    public sealed class ViewersPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        [JsonProperty("count", Required = Required.Always)]
        public int Count { get; set; }
    }
}
