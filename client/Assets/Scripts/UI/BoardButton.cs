using Chess.Core;
using ChessClient.Views;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>A button that looks like a board with a position on it.</summary>
    public static class BoardButton
    {
        private const float Border = 8f;
        private const string SquaresName = "Squares";

        // Of a square.
        private const float DiscSize = 0.78f;

        /// <param name="squareSize">In canvas units. With the border, the button is a little bigger than its squares.</param>
        public static Button Create(
            RectTransform parent, string name, Board board, Vector2 anchor, Vector2 position, float squareSize,
            UnityAction onClick)
        {
            var size = new Vector2(board.Width * squareSize, board.Height * squareSize);
            Image frame = UiFactory.CreatePanel(
                parent, name + " Button", anchor, position, size + 2f * Border * Vector2.one);
            frame.color = Theme.Button;
            var host = (RectTransform)frame.transform;

            AddSquares(host, board, PlayerColor.White, squareSize);

            // Over everything: it darkens the board under the mouse, and more when it cannot be used.
            Image shade = UiFactory.CreatePanel(host, "Shade", Vector2.zero, Vector2.zero, host.sizeDelta);
            shade.raycastTarget = false;

            var button = frame.gameObject.AddComponent<Button>();
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(0f, 0f, 0f, 0f);
            colors.selectedColor = colors.normalColor;
            colors.highlightedColor = new Color(0f, 0f, 0f, 0.25f);
            colors.pressedColor = new Color(0f, 0f, 0f, 0.4f);
            colors.disabledColor = new Color(0f, 0f, 0f, 0.55f);
            button.colors = colors;
            button.targetGraphic = shade;
            ButtonSounds.Add(button, press: true);
            button.onClick.AddListener(onClick);
            return button;
        }

        /// <summary>Shows another position. The board must have the same size.</summary>
        /// <param name="bottom">Whose pieces are at the bottom.</param>
        public static void Show(Button button, Board board, PlayerColor bottom)
        {
            var host = (RectTransform)button.transform;
            // Destroyed only at the end of the frame, so it must not be found or seen until then.
            GameObject old = host.Find(SquaresName).gameObject;
            old.name = "Old squares";
            old.SetActive(false);
            Object.Destroy(old);
            AddSquares(host, board, bottom, (host.sizeDelta.x - 2f * Border) / board.Width);
        }

        private static void AddSquares(RectTransform host, Board board, PlayerColor bottom, float squareSize)
        {
            var squares = (RectTransform)new GameObject(SquaresName, typeof(RectTransform)).transform;
            UiFactory.Stretch(squares, host, Border * Vector2.one);
            // Under the shade.
            squares.SetAsFirstSibling();

            foreach (Square square in board.Squares())
            {
                bool turned = bottom == PlayerColor.Black;
                int column = turned ? board.Width - 1 - square.File : square.File;
                int row = turned ? board.Height - 1 - square.Rank : square.Rank;
                Image cell = UiFactory.CreatePanel(
                    squares, square.ToString(), Vector2.zero, new Vector2(column * squareSize, row * squareSize),
                    squareSize * Vector2.one);
                cell.color = Theme.SquareColor(square.File, square.Rank);
                cell.raycastTarget = false;

                if (board[square] != null) AddPiece((RectTransform)cell.transform, board[square], squareSize);
            }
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
