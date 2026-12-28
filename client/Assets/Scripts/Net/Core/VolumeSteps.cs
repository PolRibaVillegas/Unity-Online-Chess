// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;

namespace ChessClient.Net
{
    /// <summary>
    /// The volume as the cell of a pawn on a file of 8 cells: muted on the first one, 0, and full on
    /// the last one, 7. Each cell between them is one seventh louder.
    /// </summary>
    public static class VolumeSteps
    {
        public const int Cells = 8;

        /// <summary>The cell of the full volume, used until the player chooses another one.</summary>
        public const int Full = Cells - 1;

        /// <summary>The nearest cell that exists.</summary>
        public static int Clamp(int cell) => Math.Max(0, Math.Min(Full, cell));

        /// <summary>From 0 to 1.</summary>
        public static float Volume(int cell) => Clamp(cell) / (float)Full;

        public static string Describe(int cell) =>
            Clamp(cell) == 0 ? "Muted" : (int)Math.Round(Volume(cell) * 100) + "%";
    }
}
