using System.Collections.Generic;
using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>Payload of "my_games", the reply to "my_games_request", which has no payload.</summary>
    public sealed class MyGamesPayload
    {
        /// <summary>The player's last finished matches, newest first.</summary>
        [JsonProperty("games", Required = Required.Always)]
        public SavedMatchSummaryPayload[] Games { get; set; }
    }

    /// <summary>A finished match, as seen by the player who asked. It has no moves.</summary>
    public sealed class SavedMatchSummaryPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>The color of the player who asked: one of <see cref="MatchColors"/>.</summary>
        [JsonProperty("color", Required = Required.Always)]
        public string Color { get; set; }

        [JsonProperty("opponentName", Required = Required.Always)]
        public string OpponentName { get; set; }

        /// <summary>The opponent's Elo before the match.</summary>
        [JsonProperty("opponentElo", Required = Required.Always)]
        public int OpponentElo { get; set; }

        /// <summary>One of <see cref="GameResults"/>.</summary>
        [JsonProperty("result", Required = Required.Always)]
        public string Result { get; set; }

        /// <summary>One of <see cref="GameOverReasons"/>.</summary>
        [JsonProperty("reason", Required = Required.Always)]
        public string Reason { get; set; }

        /// <summary>What the match did to the rating of the player who asked.</summary>
        [JsonProperty("elo", Required = Required.Always)]
        public EloChangePayload Elo { get; set; }

        /// <summary>When the match ended, in Unix milliseconds.</summary>
        [JsonProperty("endedAt", Required = Required.Always)]
        public long EndedAt { get; set; }
    }

    /// <summary>Payload of "saved_match_request".</summary>
    public sealed class SavedMatchRequestPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }
    }

    /// <summary>Payload of "saved_match": a finished match of the player who asked, with its moves.</summary>
    public sealed class SavedMatchPayload
    {
        [JsonProperty("summary", Required = Required.Always)]
        public SavedMatchSummaryPayload Summary { get; set; }

        [JsonProperty("startFen", Required = Required.Always)]
        public string StartFen { get; set; }

        /// <summary>Every move, oldest first. They have their times only if <see cref="Times"/> is there.</summary>
        [JsonProperty("moves", Required = Required.Always)]
        public List<PlayedMovePayload> Moves { get; set; }

        /// <summary>Null for a match that was saved without its times.</summary>
        [JsonProperty("times", NullValueHandling = NullValueHandling.Ignore)]
        public SavedMatchTimesPayload Times { get; set; }
    }

    /// <summary>The clocks at the start and at the end of a finished match.</summary>
    public sealed class SavedMatchTimesPayload
    {
        [JsonProperty("initialSeconds", Required = Required.Always)]
        public int InitialSeconds { get; set; }

        [JsonProperty("whiteMsLeft", Required = Required.Always)]
        public long WhiteMsLeft { get; set; }

        [JsonProperty("blackMsLeft", Required = Required.Always)]
        public long BlackMsLeft { get; set; }
    }
}
