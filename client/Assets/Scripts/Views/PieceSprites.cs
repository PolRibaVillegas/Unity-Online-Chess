using System.Collections.Generic;
using Chess.Core;
using UnityEngine;

namespace ChessClient.Views
{
    /// <summary>
    /// The piece images, from Assets/Resources/Sprites/Pieces. The name of a file is the color and
    /// the id of the piece type, such as white-pawn.png.
    /// </summary>
    public static class PieceSprites
    {
        private const string Folder = "Sprites/Pieces/";

        private static readonly Dictionary<string, Sprite> Loaded = new Dictionary<string, Sprite>();

        /// <summary>The image, 1 unit high. Null if the piece has none.</summary>
        public static Sprite Find(PieceType type, PlayerColor color)
        {
            string name = (color == PlayerColor.White ? "white-" : "black-") + type.Id;
            if (Loaded.TryGetValue(name, out Sprite sprite) && sprite != null) return sprite;

            // The sprite is made here, so that the size of the image does not matter.
            var texture = Resources.Load<Texture2D>(Folder + name);
            if (texture == null) return null;

            sprite = Sprite.Create(
                texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f),
                texture.height, 0, SpriteMeshType.FullRect);
            Loaded[name] = sprite;
            return sprite;
        }
    }
}
