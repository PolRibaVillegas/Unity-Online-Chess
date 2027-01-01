using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>Payload of "live_matches", the reply to "live_matches_request", which has no payload.</summary>
    public sealed class LiveMatchesPayload
    {
        /// <summary>The matches in progress with the highest average Elo, best first. It can be empty.</summary>
        [JsonProperty("matches", Required = Required.Always)]
        public LiveMatchPayload[] Matches { get; set; }
    }

    /// <summary>A match in progress, as anybody can see it.</summary>
    public sealed class LiveMatchPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        [JsonProperty("whiteName", Required = Required.Always)]
        public string WhiteName { get; set; }

        /// <summary>White's Elo when the match started, like <see cref="BlackElo"/>.</summary>
        [JsonProperty("whiteElo", Required = Required.Always)]
        public int WhiteElo { get; set; }

        [JsonProperty("blackName", Required = Required.Always)]
        public string BlackName { get; set; }

        [JsonProperty("blackElo", Required = Required.Always)]
        public int BlackElo { get; set; }

        /// <summary>The number of the move being played: 1 until Black has moved, then 2.</summary>
        [JsonProperty("moveNumber", Required = Required.Always)]
        public int MoveNumber { get; set; }
    }
}
