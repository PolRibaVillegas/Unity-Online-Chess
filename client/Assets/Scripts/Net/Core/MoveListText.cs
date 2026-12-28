// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System.Collections.Generic;
using System.Text;
using Chess.Core;

namespace ChessClient.Net
{
    /// <summary>
    /// The text of the move list, in numbered pairs. Each move is a TextMeshPro link whose id is its
    /// ply: 1 for the first move of the list. That is how a click on the text finds the move.
    /// </summary>
    public static class MoveListText
    {
        /// <param name="firstMoveNumber">
        /// The number of the start position, which may be a FEN with black to move.
        /// </param>
        public static string Write(IReadOnlyList<MoveRecord> moves, int firstMoveNumber)
        {
            var text = new StringBuilder();
            int number = firstMoveNumber;

            for (int i = 0; i < moves.Count; i++)
            {
                MoveRecord record = moves[i];
                bool isWhite = record.Piece.Color == PlayerColor.White;
                if (isWhite) text.Append(number).Append(". ");
                else if (i == 0) text.Append(number).Append("...   ");
                else text.Append("   ");

                text.Append("<link=\"").Append(i + 1).Append("\">").Append(record.San).Append("</link>");
                if (isWhite) continue;

                text.Append('\n');
                number++;
            }

            return text.ToString();
        }
    }
}
