using System.Collections.Generic;
using Chess.Core;
using ChessClient.Views;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// A strip as wide as the board with a player's name, the pieces that player is ahead by, and
    /// the lead in points. It is scaled together with the board.
    /// </summary>
    public sealed class PlayerBar
    {
        /// <summary>In squares of the board.</summary>
        public const float Height = 0.6f;

        // Everything below is in units of the bar, which has 100 for each square of the board.
        private const float SquareSize = 100f;
        private const float FontSize = 34f;
        private const float Padding = 14f;
        private const float LongestName = 440f;
        private const float PieceSize = 50f;
        private const float PieceStep = 28f;
        // Between pieces of different types.
        private const float TypeGap = 14f;

        private static readonly Vector2 Left = new Vector2(0f, 0.5f);

        private readonly RectTransform _bar;
        private readonly TextMeshProUGUI _name;
        private readonly TextMeshProUGUI _lead;
        private readonly List<GameObject> _pieces = new List<GameObject>();
        private string _shown;

        public PlayerBar(RectTransform canvas, int boardWidth)
        {
            var size = new Vector2(boardWidth * SquareSize, Height * SquareSize);
            Image background = UiFactory.CreatePanel(
                canvas, "Player", new Vector2(0.5f, 0.5f), Vector2.zero, size);
            // Both colors of pieces can be seen on it.
            background.color = Theme.DarkSquare;
            background.raycastTarget = false;
            _bar = (RectTransform)background.transform;

            _name = CreateText(Padding, LongestName);
            _name.overflowMode = TextOverflowModes.Ellipsis;
            _lead = CreateText(0f, 120f);
            _lead.color = Theme.Accent;
        }

        /// <param name="position">The middle of the bar, from the middle of the canvas.</param>
        /// <param name="squareSize">The size of a square of the board, in units of the canvas.</param>
        public void Place(Vector2 position, float squareSize)
        {
            _bar.anchoredPosition = position;
            float scale = squareSize / SquareSize;
            _bar.localScale = new Vector3(scale, scale, 1f);
        }

        /// <param name="pieces">Pieces of the same type must be together.</param>
        /// <param name="pieceColor">The color to draw them in: the opponent's, as they were captured.</param>
        /// <param name="lead">Not shown when it is zero.</param>
        public void Show(string name, IReadOnlyList<PieceType> pieces, PlayerColor pieceColor, int lead)
        {
            // The online game reports changes often, and most do not concern this bar. The lead can
            // change alone, when the opponent captures something.
            string content = name + "|" + pieceColor + "|" + lead + "|" + string.Join(",", pieces);
            if (content == _shown) return;
            _shown = content;

            _name.text = name;
            foreach (GameObject piece in _pieces) Object.Destroy(piece);
            _pieces.Clear();

            float x = Padding + Mathf.Min(_name.GetPreferredValues(name).x, LongestName) + 2f * Padding;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (i > 0) x += PieceStep + (pieces[i] == pieces[i - 1] ? 0f : TypeGap);
                _pieces.Add(CreatePiece(pieces[i], pieceColor, x));
            }

            _lead.text = lead > 0 ? "+" + lead : "";
            _lead.rectTransform.anchoredPosition = new Vector2(x + PieceSize + Padding, 0f);
        }

        private TextMeshProUGUI CreateText(float x, float width)
        {
            TextMeshProUGUI label = UiFactory.CreateLabel(
                _bar, "", FontSize, Left, new Vector2(x, 0f), new Vector2(width, Height * SquareSize));
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.richText = false;
            return label;
        }

        private GameObject CreatePiece(PieceType type, PlayerColor color, float x)
        {
            var size = new Vector2(PieceSize, PieceSize);
            Sprite sprite = PieceSprites.Find(type, color);
            if (sprite == null)
            {
                // A piece type without an image yet.
                return UiFactory.CreateLabel(
                    _bar, type.Letter.ToString(), FontSize, Left, new Vector2(x, 0f), size).gameObject;
            }

            Image image = UiFactory.CreatePanel(_bar, type.Id, Left, new Vector2(x, 0f), size);
            image.sprite = sprite;
            image.raycastTarget = false;
            return image.gameObject;
        }
    }
}
