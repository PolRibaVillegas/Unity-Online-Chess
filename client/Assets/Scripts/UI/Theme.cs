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

        public static readonly Color Text = new Color32(0xFB, 0xE6, 0xB4, 0xFF);

        /// <summary>Buttons and whatever must be noticed. Text on it uses <see cref="Background"/>.</summary>
        public static readonly Color Accent = new Color32(0xF5, 0xA8, 0x1C, 0xFF);

        public static readonly Color WhitePiece = new Color32(0xF5, 0xA8, 0x1C, 0xFF);
        public static readonly Color BlackPiece = new Color32(0x2B, 0x1A, 0x10, 0xFF);
        public static readonly Color LightSquare = new Color32(0xFB, 0xE6, 0xB4, 0xFF);
        public static readonly Color DarkSquare = new Color32(0xB5, 0x72, 0x2A, 0xFF);

        // Green, because yellow and orange are lost among the squares.
        public static readonly Color LastMove = new Color32(0x6E, 0x8B, 0x23, 0x96);
        public static readonly Color Selection = new Color32(0x3E, 0x7D, 0x3A, 0xBE);
        public static readonly Color Check = new Color(0.9f, 0.1f, 0.1f, 0.7f);
        public static readonly Color Target = new Color32(0x2B, 0x1A, 0x10, 0x78);
    }
}
