using UnityEngine;

namespace ChessClient.UI
{
    /// <summary>
    /// The colors of the whole client. The piece images have their own copy of the two piece
    /// colors, in tools/art/Draw-Pieces.ps1.
    /// </summary>
    public static class Theme
    {
        /// <summary>The background of every scene, also set in each scene's camera.</summary>
        public static readonly Color Background = new Color32(0x2B, 0x1A, 0x10, 0xFF);

        /// <summary>Boxes and other surfaces on the background.</summary>
        public static readonly Color Panel = new Color32(0x4A, 0x2E, 0x18, 0xFF);

        /// <summary>A row of a list. The background can be seen through all of them.</summary>
        public static readonly Color Row = new Color32(0xFB, 0xE6, 0xB4, 0x24);
        public static readonly Color RowPressed = new Color32(0xFB, 0xE6, 0xB4, 0x60);
        public static readonly Color OwnRow = new Color32(0xFF, 0xC5, 0x52, 0x60);

        public static readonly Color Text = new Color32(0xFB, 0xE6, 0xB4, 0xFF);

        /// <summary>Text on it uses <see cref="Background"/>.</summary>
        public static readonly Color Button = new Color32(0xD0, 0x8B, 0x26, 0xFF);

        /// <summary>
        /// The brightest color, only for what must be noticed at once, such as the running clock.
        /// Text on it uses <see cref="Background"/>.
        /// </summary>
        public static readonly Color Accent = new Color32(0xFF, 0xC5, 0x52, 0xFF);

        // Both squares are clearly darker than the white pieces and lighter than the black ones.
        public static readonly Color WhitePiece = new Color32(0xFF, 0xC5, 0x52, 0xFF);
        public static readonly Color BlackPiece = new Color32(0x1C, 0x10, 0x0A, 0xFF);
        public static readonly Color LightSquare = new Color32(0xBE, 0x8A, 0x4E, 0xFF);
        public static readonly Color DarkSquare = new Color32(0x7D, 0x4E, 0x27, 0xFF);

        /// <summary>The color of a square of the board. a1, at file and rank 0, is a dark one.</summary>
        public static Color SquareColor(int file, int rank) => (file + rank) % 2 == 0 ? DarkSquare : LightSquare;

        // Green, because yellow and orange are lost among the squares.
        public static readonly Color LastMove = new Color32(0x7F, 0x9A, 0x2E, 0x96);
        public static readonly Color Selection = new Color32(0x3E, 0x7D, 0x3A, 0xBE);
        public static readonly Color Check = new Color(0.9f, 0.1f, 0.1f, 0.7f);
        public static readonly Color Target = new Color32(0x1C, 0x10, 0x0A, 0xA0);
    }
}
