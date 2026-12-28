using Chess.Core;
using ChessClient.Views;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>A button that looks like a board with the pieces of a variant in their start position.</summary>
    public static class BoardButton
    {
        private const float Border = 8f;

        // Of a square.
        private const float DiscSize = 0.78f;

        /// <param name="squareSize">In canvas units. With the border, the button is a little bigger than its squares.</param>
        public static Button Create(
            RectTransform parent, string name, Variant variant, Vector2 anchor, Vector2 position, float squareSize,
            UnityAction onClick)
        {
            Board board = GameState.NewGame(variant).Board;
            var size = new Vector2(board.Width * squareSize, board.Height * squareSize);
            Image frame = UiFactory.CreatePanel(
                parent, name + " Button", anchor, position, size + 2f * Border * Vector2.one);
            frame.color = Theme.Button;
            var host = (RectTransform)frame.transform;

            foreach (Square square in board.Squares())
            {
                var corner = new Vector2(Border + square.File * squareSize, Border + square.Rank * squareSize);
                Image cell = UiFactory.CreatePanel(
                    host, square.ToString(), Vector2.zero, corner, squareSize * Vector2.one);
                cell.color = Theme.SquareColor(square.File, square.Rank);
                cell.raycastTarget = false;

                if (board[square] != null) AddPiece((RectTransform)cell.transform, board[square], squareSize);
            }

            // Over everything: it lights the board under the mouse and dims it when it cannot be used.
            Image light = UiFactory.CreatePanel(host, "Light", Vector2.zero, Vector2.zero, host.sizeDelta);
            light.raycastTarget = false;

            var button = frame.gameObject.AddComponent<Button>();
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0f);
            colors.selectedColor = colors.normalColor;
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.15f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.3f);
            colors.disabledColor = new Color(0f, 0f, 0f, 0.55f);
            button.colors = colors;
            button.targetGraphic = light;
            ButtonSounds.Add(button, press: true);
            button.onClick.AddListener(onClick);
            return button;
        }

        /// <summary>Draws a piece in the middle of a cell: its image, or a disc with its letter, like PieceView.</summary>
        public static void AddPiece(RectTransform cell, Piece piece, float squareSize)
        {
            var center = new Vector2(0.5f, 0.5f);
            Sprite sprite = PieceSprites.Find(piece.Type, piece.Color);
            bool isWhite = piece.Color == PlayerColor.White;

            float size = sprite != null ? squareSize : squareSize * DiscSize;
            Image image = UiFactory.CreatePanel(cell, "Piece", center, Vector2.zero, size * Vector2.one);
            image.raycastTarget = false;
            image.sprite = sprite != null ? sprite : PlaceholderSprites.Disc;
            if (sprite != null) return;

            image.color = isWhite ? Theme.WhitePiece : Theme.BlackPiece;
            TextMeshProUGUI letter = UiFactory.CreateLabel(
                cell, piece.Type.Letter.ToString(), squareSize * 0.5f, center, Vector2.zero, squareSize * Vector2.one);
            letter.color = isWhite ? Theme.BlackPiece : Theme.WhitePiece;
        }
    }
}
