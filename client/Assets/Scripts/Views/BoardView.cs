using System.Collections.Generic;
using Chess.Core;
using TMPro;
using UnityEngine;

namespace ChessClient.Views
{
    /// <summary>
    /// Draws a board, its coordinates and its pieces. It contains no chess rules:
    /// it only displays what it is given. One square is one world unit, centered on this object.
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        private const int SquareOrder = 0;
        private const int PieceOrder = 10;
        private const int LabelOrder = 20;
        private const float LabelDistance = 0.35f;

        private static readonly Color LightSquare = new Color(0.93f, 0.85f, 0.71f);
        private static readonly Color DarkSquare = new Color(0.55f, 0.39f, 0.28f);

        private readonly Dictionary<Square, Transform> _squares = new Dictionary<Square, Transform>();
        private readonly Dictionary<Square, PieceView> _pieces = new Dictionary<Square, PieceView>();
        private readonly List<TextMeshPro> _fileLabels = new List<TextMeshPro>();
        private readonly List<TextMeshPro> _rankLabels = new List<TextMeshPro>();

        private int _width;
        private int _height;

        /// <summary>The player whose side is at the bottom of the screen.</summary>
        public PlayerColor Orientation { get; private set; } = PlayerColor.White;

        /// <summary>Creates the squares and labels. Call it once.</summary>
        public void Build(int width, int height)
        {
            _width = width;
            _height = height;

            for (int rank = 0; rank < height; rank++)
            {
                for (int file = 0; file < width; file++)
                {
                    CreateSquare(new Square(file, rank));
                }
            }

            for (int file = 0; file < width; file++)
                _fileLabels.Add(CreateLabel(new Square(file, 0).FileName));

            for (int rank = 0; rank < height; rank++)
                _rankLabels.Add(CreateLabel(new Square(0, rank).RankName));

            Layout();
        }

        public void Show(Board board)
        {
            foreach (KeyValuePair<Square, PieceView> entry in _pieces)
                entry.Value.Show(board[entry.Key]);
        }

        public void SetOrientation(PlayerColor bottom)
        {
            Orientation = bottom;
            Layout();
        }

        public void Flip() => SetOrientation(Orientation.Opponent());

        /// <summary>Where a square is drawn, relative to this object, for the current orientation.</summary>
        public Vector3 LocalPositionOf(Square square)
        {
            bool flipped = Orientation == PlayerColor.Black;
            int column = flipped ? _width - 1 - square.File : square.File;
            int row = flipped ? _height - 1 - square.Rank : square.Rank;

            return new Vector3(column - (_width - 1) / 2f, row - (_height - 1) / 2f, 0f);
        }

        private void CreateSquare(Square square)
        {
            var host = new GameObject(square.ToString());
            host.transform.SetParent(transform, false);

            var spriteRenderer = host.AddComponent<SpriteRenderer>();
            spriteRenderer.sprite = PlaceholderSprites.Square;
            // a1 is a dark square.
            spriteRenderer.color = (square.File + square.Rank) % 2 == 0 ? DarkSquare : LightSquare;
            spriteRenderer.sortingOrder = SquareOrder;

            _squares.Add(square, host.transform);
            _pieces.Add(square, PieceView.Create(transform, PieceOrder));
        }

        private TextMeshPro CreateLabel(string text)
        {
            var host = new GameObject("Coordinate " + text);
            host.transform.SetParent(transform, false);

            var label = host.AddComponent<TextMeshPro>();
            label.rectTransform.sizeDelta = new Vector2(0.6f, 0.6f);
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 3f;
            label.text = text;
            label.sortingOrder = LabelOrder;
            return label;
        }

        // Moves everything to its place for the current orientation.
        private void Layout()
        {
            foreach (KeyValuePair<Square, Transform> entry in _squares)
            {
                Vector3 position = LocalPositionOf(entry.Key);
                entry.Value.localPosition = position;
                _pieces[entry.Key].transform.localPosition = position;
            }

            float bottomEdge = -_height / 2f - LabelDistance;
            for (int file = 0; file < _fileLabels.Count; file++)
            {
                float x = LocalPositionOf(new Square(file, 0)).x;
                _fileLabels[file].transform.localPosition = new Vector3(x, bottomEdge, 0f);
            }

            float leftEdge = -_width / 2f - LabelDistance;
            for (int rank = 0; rank < _rankLabels.Count; rank++)
            {
                float y = LocalPositionOf(new Square(0, rank)).y;
                _rankLabels[rank].transform.localPosition = new Vector3(leftEdge, y, 0f);
            }
        }
    }
}
