using System;
using System.Collections.Generic;
using Chess.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace ChessClient.Views
{
    /// <summary>
    /// Draws a board, its coordinates, pieces and highlights, and reports clicked squares.
    /// It contains no chess rules: it only displays what it is given.
    /// One square is one world unit, centered on this object.
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        private const int SquareOrder = 0;
        private const int TintOrder = 1;
        private const int CheckOrder = 2;
        private const int MarkerOrder = 3;
        private const int PieceOrder = 10;
        private const int LabelOrder = 20;
        private const float LabelDistance = 0.35f;
        private const float DotDiameter = 0.3f;
        private const float RingDiameter = 0.98f;

        private static readonly Color LightSquare = new Color(0.93f, 0.85f, 0.71f);
        private static readonly Color DarkSquare = new Color(0.55f, 0.39f, 0.28f);
        private static readonly Color LastMoveTint = new Color(0.95f, 0.85f, 0.2f, 0.45f);
        private static readonly Color SelectionTint = new Color(0.2f, 0.65f, 0.3f, 0.65f);
        private static readonly Color CheckTint = new Color(0.9f, 0.1f, 0.1f, 0.7f);
        private static readonly Color MarkerColor = new Color(0.05f, 0.35f, 0.15f, 0.75f);

        private readonly Dictionary<Square, Transform> _squares = new Dictionary<Square, Transform>();
        private readonly Dictionary<Square, PieceView> _pieces = new Dictionary<Square, PieceView>();
        private readonly Dictionary<Square, SquareHighlights> _highlights =
            new Dictionary<Square, SquareHighlights>();
        private readonly List<TextMeshPro> _fileLabels = new List<TextMeshPro>();
        private readonly List<TextMeshPro> _rankLabels = new List<TextMeshPro>();

        private int _width;
        private int _height;
        private Camera _camera;
        private Board _board;
        private Square? _selected;
        private Square? _lastFrom;
        private Square? _lastTo;

        /// <summary>Raised when the player clicks a square. UI on top of the board blocks it.</summary>
        public event Action<Square> SquareClicked;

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
            _board = board;
            foreach (KeyValuePair<Square, PieceView> entry in _pieces)
                entry.Value.Show(board[entry.Key]);
        }

        /// <summary>Marks the selected square. Null removes the mark.</summary>
        public void ShowSelection(Square? square)
        {
            _selected = square;
            RefreshTints();
        }

        public void ShowLastMove(Square? from, Square? to)
        {
            _lastFrom = from;
            _lastTo = to;
            RefreshTints();
        }

        /// <summary>Marks the square of a checked king. Null removes the mark.</summary>
        public void ShowCheck(Square? square)
        {
            foreach (KeyValuePair<Square, SquareHighlights> entry in _highlights)
                entry.Value.Check.enabled = square == entry.Key;
        }

        /// <summary>
        /// Marks possible destinations: a ring around a piece, a dot on an empty square.
        /// Pass null to remove the marks. Call it after Show, so the pieces are current.
        /// </summary>
        public void ShowTargets(IEnumerable<Square> targets)
        {
            foreach (SquareHighlights highlights in _highlights.Values)
                highlights.Marker.enabled = false;

            if (targets == null) return;

            foreach (Square target in targets)
            {
                bool occupied = _board != null && _board[target] != null;
                SpriteRenderer marker = _highlights[target].Marker;
                marker.sprite = occupied ? PlaceholderSprites.Ring : PlaceholderSprites.Disc;

                float diameter = occupied ? RingDiameter : DotDiameter;
                marker.transform.localScale = new Vector3(diameter, diameter, 1f);
                marker.enabled = true;
            }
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

        private void Update()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;

            if (TryGetSquare(mouse.position.ReadValue(), out Square square))
                SquareClicked?.Invoke(square);
        }

        // The inverse of LocalPositionOf, starting from a point on the screen.
        private bool TryGetSquare(Vector2 screenPosition, out Square square)
        {
            square = default;
            if (_camera == null) _camera = Camera.main;
            if (_camera == null) return false;

            Vector3 local = transform.InverseTransformPoint(_camera.ScreenToWorldPoint(screenPosition));
            int column = Mathf.FloorToInt(local.x + _width / 2f);
            int row = Mathf.FloorToInt(local.y + _height / 2f);
            if (column < 0 || column >= _width || row < 0 || row >= _height) return false;

            bool flipped = Orientation == PlayerColor.Black;
            square = new Square(flipped ? _width - 1 - column : column, flipped ? _height - 1 - row : row);
            return true;
        }

        private void RefreshTints()
        {
            foreach (KeyValuePair<Square, SquareHighlights> entry in _highlights)
            {
                bool isSelected = _selected == entry.Key;
                bool isLastMove = _lastFrom == entry.Key || _lastTo == entry.Key;

                entry.Value.Tint.enabled = isSelected || isLastMove;
                entry.Value.Tint.color = isSelected ? SelectionTint : LastMoveTint;
            }
        }

        // Highlights are children of the square, so they follow it when the board flips.
        private static SpriteRenderer CreateOverlay(Transform square, string name, Color color, int sortingOrder)
        {
            var host = new GameObject(name);
            host.transform.SetParent(square, false);

            var overlay = host.AddComponent<SpriteRenderer>();
            overlay.sprite = PlaceholderSprites.Square;
            overlay.color = color;
            overlay.sortingOrder = sortingOrder;
            overlay.enabled = false;
            return overlay;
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
            _highlights.Add(square, new SquareHighlights(
                CreateOverlay(host.transform, "Tint", LastMoveTint, TintOrder),
                CreateOverlay(host.transform, "Check", CheckTint, CheckOrder),
                CreateOverlay(host.transform, "Marker", MarkerColor, MarkerOrder)));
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

        private readonly struct SquareHighlights
        {
            public SquareHighlights(SpriteRenderer tint, SpriteRenderer check, SpriteRenderer marker)
            {
                Tint = tint;
                Check = check;
                Marker = marker;
            }

            public SpriteRenderer Tint { get; }

            public SpriteRenderer Check { get; }

            public SpriteRenderer Marker { get; }
        }
    }
}
