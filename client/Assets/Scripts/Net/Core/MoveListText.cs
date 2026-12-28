// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System.Collections.Generic;
using System.Text;
using Chess.Core;

namespace ChessClient.Net
{
    /// <summary>
    /// The text of the move list, in numbered pairs. Each move is a TextMeshPro link, whose id says
    /// where the move leads. That is how a click on the text finds the move.
    /// </summary>
    public static class MoveListText
    {
        private const string SideLinePrefix = "s";

        /// <summary>The moves of a game, without a side line.</summary>
        /// <param name="firstMoveNumber">
        /// The number of the start position, which may be a FEN with black to move.
        /// </param>
        public static string Write(IReadOnlyList<MoveRecord> moves, int firstMoveNumber)
        {
            var text = new StringBuilder();
            int number = firstMoveNumber;
            for (int i = 0; i < moves.Count; i++) WriteMainMove(text, moves, i, i == 0, ref number);

            return text.ToString();
        }

        /// <summary>
        /// The moves of the main line, with the side line in brackets under the move it replaces, or
        /// at the end if it goes on from there.
        /// </summary>
        public static string Write(MoveLine line)
        {
            IReadOnlyList<MoveRecord> main = line.MainLine;
            var text = new StringBuilder();
            int number = line.FirstMoveNumber;
            bool restarts = true;

            for (int i = 0; i < main.Count; i++)
            {
                int numberBefore = number;
                WriteMainMove(text, main, i, restarts, ref number);
                restarts = line.SideLine.Count > 0 && line.SideLineStart == i;
                if (restarts) WriteSideLine(text, line, numberBefore);
            }

            if (line.SideLine.Count > 0 && line.SideLineStart == main.Count) WriteSideLine(text, line, number);
            return text.ToString();
        }

        /// <summary>The id of the link of the move that leads to this ply.</summary>
        public static string LinkId(int ply, bool inSideLine) => (inSideLine ? SideLinePrefix : "") + ply;

        /// <summary>The opposite of <see cref="LinkId"/>. False if the text is not such an id.</summary>
        public static bool TryReadLinkId(string id, out int ply, out bool inSideLine)
        {
            inSideLine = id.StartsWith(SideLinePrefix, System.StringComparison.Ordinal);
            return int.TryParse(inSideLine ? id.Substring(SideLinePrefix.Length) : id, out ply);
        }

        // Restarts: at the start and after a side line, where a black move needs its number too.
        private static void WriteMainMove(
            StringBuilder text, IReadOnlyList<MoveRecord> moves, int index, bool restarts, ref int number)
        {
            MoveRecord move = moves[index];
            bool isWhite = move.Piece.Color == PlayerColor.White;
            if (isWhite) text.Append(number).Append(". ");
            else if (restarts) text.Append(number).Append("...   ");
            else text.Append("   ");

            WriteMove(text, move, index + 1, false);
            if (isWhite) return;

            text.Append('\n');
            number++;
        }

        // On lines of its own, indented and a little transparent.
        private static void WriteSideLine(StringBuilder text, MoveLine line, int number)
        {
            if (text.Length > 0 && text[text.Length - 1] != '\n') text.Append('\n');
            text.Append("<indent=30><alpha=#B0>(");

            for (int i = 0; i < line.SideLine.Count; i++)
            {
                MoveRecord move = line.SideLine[i];
                bool isWhite = move.Piece.Color == PlayerColor.White;
                if (i > 0) text.Append("  ");
                if (isWhite) text.Append(number).Append(". ");
                else if (i == 0) text.Append(number).Append("... ");

                WriteMove(text, move, line.SideLineStart + i + 1, true);
                if (!isWhite) number++;
            }

            text.Append(")<alpha=#FF></indent>\n");
        }

        private static void WriteMove(StringBuilder text, MoveRecord move, int ply, bool inSideLine) =>
            text.Append("<link=\"").Append(LinkId(ply, inSideLine)).Append("\">").Append(move.San).Append("</link>");
    }
}
