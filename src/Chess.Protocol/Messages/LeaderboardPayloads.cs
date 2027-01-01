using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>
    /// Payload of "leaderboard", the reply to "leaderboard_request", which has no payload.
    /// Only players with at least one finished match have a place.
    /// </summary>
    public sealed class LeaderboardPayload
    {
        /// <summary>The best players, best first. Empty if no match has been finished yet.</summary>
        [JsonProperty("entries", Required = Required.Always)]
        public LeaderboardEntryPayload[] Entries { get; set; }

        /// <summary>
        /// The player who asked, also when they are one of <see cref="Entries"/>.
        /// Left out if they have not finished a match.
        /// </summary>
        [JsonProperty("you", NullValueHandling = NullValueHandling.Ignore)]
        public LeaderboardEntryPayload You { get; set; }
    }

    public sealed class LeaderboardEntryPayload
    {
        /// <summary>From 1. Players with the same Elo share a place, and the places after it are skipped.</summary>
        [JsonProperty("place", Required = Required.Always)]
        public int Place { get; set; }

        [JsonProperty("username", Required = Required.Always)]
        public string Username { get; set; }

        [JsonProperty("elo", Required = Required.Always)]
        public int Elo { get; set; }
    }
}
