using System.Collections.Generic;
using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>One player's time when the message was sent.</summary>
    public sealed class PlayerClockPayload
    {
        /// <summary>Main time left, in milliseconds.</summary>
        [JsonProperty("msLeft", Required = Required.Always)]
        public long MsLeft { get; set; }

        /// <summary>
        /// First-move grace not yet used, in milliseconds; 0 once the player has moved.
        /// It goes down, before the main time, only while it is that player's turn.
        /// </summary>
        [JsonProperty("graceMsLeft", Required = Required.Always)]
        public long GraceMsLeft { get; set; }
    }

    /// <summary>
    /// Both clocks. While the game goes on, the clock of the side to move in the position is running.
    /// </summary>
    public sealed class ClocksPayload
    {
        [JsonProperty("white", Required = Required.Always)]
        public PlayerClockPayload White { get; set; }

        [JsonProperty("black", Required = Required.Always)]
        public PlayerClockPayload Black { get; set; }
    }

    /// <summary>
    /// Payload of "move": what the player wants to play. Squares are names such as "e2",
    /// and the promotion is a piece id such as "queen".
    /// </summary>
    public sealed class MovePayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        [JsonProperty("from", Required = Required.Always)]
        public string From { get; set; }

        [JsonProperty("to", Required = Required.Always)]
        public string To { get; set; }

        /// <summary>Null when no piece is chosen.</summary>
        [JsonProperty("promotion", NullValueHandling = NullValueHandling.Ignore)]
        public string Promotion { get; set; }
    }

    /// <summary>Payload of "request_state".</summary>
    public sealed class RequestStatePayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }
    }

    /// <summary>Payload of "resign", "draw_offer", "draw_accept" and "draw_decline".</summary>
    public sealed class MatchActionPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }
    }

    /// <summary>Payload of "draw_offered", sent to both players.</summary>
    public sealed class DrawOfferedPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>The color that offered: one of <see cref="MatchColors"/>.</summary>
        [JsonProperty("by", Required = Required.Always)]
        public string By { get; set; }
    }

    /// <summary>Payload of "draw_declined", sent to both players.</summary>
    public sealed class DrawDeclinedPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }
    }

    /// <summary>One applied move inside "match_state".</summary>
    public sealed class PlayedMovePayload
    {
        [JsonProperty("from", Required = Required.Always)]
        public string From { get; set; }

        [JsonProperty("to", Required = Required.Always)]
        public string To { get; set; }

        /// <summary>Null unless the move was a promotion.</summary>
        [JsonProperty("promotion", NullValueHandling = NullValueHandling.Ignore)]
        public string Promotion { get; set; }

        /// <summary>What the player who moved had left on their clock after the move, in milliseconds.</summary>
        [JsonProperty("msLeft", NullValueHandling = NullValueHandling.Ignore)]
        public long? MsLeft { get; set; }
    }

    /// <summary>Payload of "match_state": everything needed to rebuild the game.</summary>
    public sealed class MatchStatePayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        [JsonProperty("startFen", Required = Required.Always)]
        public string StartFen { get; set; }

        /// <summary>The moves applied since <see cref="StartFen"/>, oldest first.</summary>
        [JsonProperty("moves", Required = Required.Always)]
        public List<PlayedMovePayload> Moves { get; set; }

        [JsonProperty("fen", Required = Required.Always)]
        public string Fen { get; set; }

        /// <summary>One of <see cref="MatchStatuses"/>.</summary>
        [JsonProperty("status", Required = Required.Always)]
        public string Status { get; set; }

        /// <summary>The color whose draw offer is pending (one of <see cref="MatchColors"/>), or null.</summary>
        [JsonProperty("drawOfferBy", NullValueHandling = NullValueHandling.Ignore)]
        public string DrawOfferBy { get; set; }

        [JsonProperty("clocks", Required = Required.Always)]
        public ClocksPayload Clocks { get; set; }

        /// <summary>The disconnect timers of the players who are offline, or null when both are connected.</summary>
        [JsonProperty("disconnectMsLeft", NullValueHandling = NullValueHandling.Ignore)]
        public DisconnectTimersPayload DisconnectMsLeft { get; set; }
    }

    /// <summary>
    /// For each offline player, the time they have left to return, in whole milliseconds.
    /// Null for a player who is connected.
    /// </summary>
    public sealed class DisconnectTimersPayload
    {
        [JsonProperty("white", NullValueHandling = NullValueHandling.Ignore)]
        public long? White { get; set; }

        [JsonProperty("black", NullValueHandling = NullValueHandling.Ignore)]
        public long? Black { get; set; }
    }

    public static class MatchStatuses
    {
        public const string Ongoing = "ongoing";
    }

    /// <summary>Payload of "move_applied", sent to both players.</summary>
    public sealed class MoveAppliedPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>The number of moves applied in the match, this one included.</summary>
        [JsonProperty("ply", Required = Required.Always)]
        public int Ply { get; set; }

        [JsonProperty("from", Required = Required.Always)]
        public string From { get; set; }

        [JsonProperty("to", Required = Required.Always)]
        public string To { get; set; }

        /// <summary>Null unless the move was a promotion.</summary>
        [JsonProperty("promotion", NullValueHandling = NullValueHandling.Ignore)]
        public string Promotion { get; set; }

        /// <summary>The position after the move.</summary>
        [JsonProperty("fen", Required = Required.Always)]
        public string Fen { get; set; }

        [JsonProperty("clocks", Required = Required.Always)]
        public ClocksPayload Clocks { get; set; }
    }

    /// <summary>Payload of "move_rejected", sent only to the player who sent the move.</summary>
    public sealed class MoveRejectedPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>One of <see cref="MoveRejectReasons"/>.</summary>
        [JsonProperty("reason", Required = Required.Always)]
        public string Reason { get; set; }
    }

    public static class MoveRejectReasons
    {
        public const string IllegalMove = "illegal_move";
        public const string NotYourTurn = "not_your_turn";
    }

    /// <summary>Payload of "game_over". Each player gets their own, which differs in the color.</summary>
    public sealed class GameOverPayload
    {
        [JsonProperty("matchId", Required = Required.Always)]
        public string MatchId { get; set; }

        /// <summary>
        /// The color the receiver played, one of <see cref="MatchColors"/>. A client that is told a result
        /// after a login may not know the match any more.
        /// </summary>
        [JsonProperty("color", Required = Required.Always)]
        public string Color { get; set; }

        /// <summary>One of <see cref="GameResults"/>.</summary>
        [JsonProperty("result", Required = Required.Always)]
        public string Result { get; set; }

        /// <summary>One of <see cref="GameOverReasons"/>.</summary>
        [JsonProperty("reason", Required = Required.Always)]
        public string Reason { get; set; }

        [JsonProperty("clocks", Required = Required.Always)]
        public ClocksPayload Clocks { get; set; }

        /// <summary>
        /// True when the game ended while this player was not connected, and the result is sent after
        /// their next login. Left out otherwise.
        /// </summary>
        [JsonProperty("missed", DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool Missed { get; set; }

        /// <summary>Both players' ratings, or null if the match could not be saved: then no rating changed.</summary>
        [JsonProperty("elo", NullValueHandling = NullValueHandling.Ignore)]
        public EloChangesPayload Elo { get; set; }
    }

    /// <summary>What a match did to both players' ratings.</summary>
    public sealed class EloChangesPayload
    {
        [JsonProperty("white", Required = Required.Always)]
        public EloChangePayload White { get; set; }

        [JsonProperty("black", Required = Required.Always)]
        public EloChangePayload Black { get; set; }
    }

    /// <summary>One player's rating before and after a match.</summary>
    public sealed class EloChangePayload
    {
        [JsonProperty("before", Required = Required.Always)]
        public int Before { get; set; }

        [JsonProperty("after", Required = Required.Always)]
        public int After { get; set; }
    }

    public static class GameResults
    {
        public const string White = "white";
        public const string Black = "black";
        public const string Draw = "draw";
    }

    public static class GameOverReasons
    {
        public const string Checkmate = "checkmate";
        public const string Stalemate = "stalemate";
        public const string ThreefoldRepetition = "threefold_repetition";
        public const string FiftyMoves = "fifty_moves";
        public const string InsufficientMaterial = "insufficient_material";

        /// <summary>A player's time ran out and the other player wins.</summary>
        public const string Timeout = "timeout";

        /// <summary>A player's time ran out, but the other player cannot checkmate: a draw.</summary>
        public const string TimeoutInsufficientMaterial = "timeout_insufficient_material";

        public const string Resignation = "resignation";
        public const string DrawAgreement = "draw_agreement";

        /// <summary>A player disconnected and did not return in time; the other player wins.</summary>
        public const string Abandonment = "abandonment";

        /// <summary>A player disconnected and did not return in time, but the other player cannot checkmate: a draw.</summary>
        public const string AbandonmentInsufficientMaterial = "abandonment_insufficient_material";

        /// <summary>Both players were offline for 30 seconds: a draw.</summary>
        public const string BothDisconnected = "both_disconnected";
    }
}
