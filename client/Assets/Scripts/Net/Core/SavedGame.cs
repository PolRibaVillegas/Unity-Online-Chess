// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using Chess.Core;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>A finished match that the server sent, ready to be replayed.</summary>
    public sealed class SavedGame
    {
        private SavedGame(SavedMatchSummaryPayload summary, MoveLine line, ReplayClocks clocks)
        {
            Summary = summary;
            Line = line;
            Clocks = clocks;
        }

        public SavedMatchSummaryPayload Summary { get; }

        /// <summary>The moves of the match. It starts at the first position.</summary>
        public MoveLine Line { get; }

        /// <summary>Null for a match that was saved without its times.</summary>
        public ReplayClocks Clocks { get; }

        public PlayerColor MyColor =>
            Summary.Color == MatchColors.Black ? PlayerColor.Black : PlayerColor.White;

        /// <summary>The text beside the board: how the match ended for the player.</summary>
        public string Status =>
            OnlineGameTexts.Ending(Summary.Result, MyColor, Summary.Reason, Summary.Elo);

        /// <summary>Returns null if the position or a move makes no sense.</summary>
        public static SavedGame Create(SavedMatchPayload match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));

            var moves = new List<Move>();
            foreach (PlayedMovePayload move in match.Moves)
            {
                if (move == null || !Square.TryParse(move.From, out Square from)
                    || !Square.TryParse(move.To, out Square to))
                {
                    return null;
                }

                PieceType promotion = null;
                if (move.Promotion != null)
                {
                    promotion = Variant.Standard.PieceTypes.FirstOrDefault(type => type.Id == move.Promotion);
                    if (promotion == null) return null;
                }

                moves.Add(new Move(from, to, promotion));
            }

            MoveLine line;
            PlayerColor startSide;
            try
            {
                line = new MoveLine(null, match.StartFen, moves);
                line.GoToStart();
                startSide = line.Position.SideToMove;
            }
            catch (Exception exception) when (exception is FormatException || exception is ArgumentException)
            {
                return null;
            }

            ReplayClocks clocks = null;
            if (match.Times != null && match.Moves.All(move => move.MsLeft != null))
            {
                clocks = new ReplayClocks(
                    startSide, match.Times.InitialSeconds, match.Moves.Select(move => move.MsLeft.Value),
                    match.Times.WhiteMsLeft, match.Times.BlackMsLeft);
            }

            return new SavedGame(match.Summary, line, clocks);
        }
    }
}
