using System;
using System.Collections.Generic;
using System.Linq;
using Chess.Core;
using ChessClient.Net;
using ChessClient.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace ChessClient.Views
{
    /// <summary>
    /// Draws a board, its coordinates, pieces and highlights, and reports what the mouse does on it.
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
        private const int SlidingPieceOrder = 15;
        private const int LabelOrder = 20;
        private const int LiftedPieceOrder = 30;
        private const float LabelDistance = 0.35f;

        /// <summary>Of the dot on a square where a piece can go, as a part of the square.</summary>
        public const float DotDiameter = 0.3f;

        private const float RingDiameter = 0.98f;

        /// <summary>How long a piece takes to slide to its square.</summary>
        public const float SlideSeconds = 0.125f;

        // How far the mouse moves with the button down, in squares, before it is a drag and not a click.
        private const float DragDistance = 0.15f;

        // How long after returning to the window a button that is still down can be reported again.
        private const float FocusReturnSeconds = 0.5f;

        private readonly Dictionary<Square, Transform> _squares = new Dictionary<Square, Transform>();
        private readonly Dictionary<Square, PieceView> _pieces = new Dictionary<Square, PieceView>();
        private readonly Dictionary<Square, SquareHighlights> _highlights =
            new Dictionary<Square, SquareHighlights>();
        // The pieces on the board now. The Board they came from changes when a move is played on it.
        private readonly Dictionary<Square, Piece> _shown = new Dictionary<Square, Piece>();
        private readonly List<Slide> _slides = new List<Slide>();
        private readonly List<Action> _whenSettled = new List<Action>();
        private readonly HashSet<Square> _targets = new HashSet<Square>();
        private readonly List<TextMeshPro> _fileLabels = new List<TextMeshPro>();
        private readonly List<TextMeshPro> _rankLabels = new List<TextMeshPro>();

        private int _width;
        private int _height;
        private Camera _camera;
        private Square? _selected;
        private Square? _lastFrom;
        private Square? _lastTo;

        // The button is down since it was pressed on a square, and whether that became a drag.
        private bool _pressed;
        private bool _dragging;
        private Vector3 _pressedAt;

        // Set when the window lost the focus with the button down. If it is still down on return,
        // Unity reports it as a new press, which the player did not make.
        private float _ignorePressesUntil;

        // The piece away from its square: it follows the mouse, or waits on another square.
        private Square? _lifted;
        private Square? _waitingOn;

        // The destination under the lifted piece.
        private Square? _hovered;

        /// <summary>Raised when the button goes down on a square. UI on top of the board blocks it.</summary>
        public event Action<Square> SquarePressed;

        /// <summary>Raised after SquarePressed, once the mouse has moved too far for a click.</summary>
        public event Action DragStarted;

        /// <summary>
        /// Raised after SquarePressed, with the square where the button went up, or null if that was
        /// outside the board or on UI. Not raised if FocusLost comes first.
        /// </summary>
        public event Action<Square?> SquareReleased;

        /// <summary>Raised when the player leaves the window, which ends a press without releasing it.</summary>
        public event Action FocusLost;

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

        /// <summary>
        /// Shows the pieces of this board. If they are the ones already shown, nothing happens, and
        /// pieces that are still sliding go on.
        /// </summary>
        /// <param name="slide">Whether the pieces that moved slide to their new squares.</param>
        /// <param name="droppedOn">Where the piece of the move already is, so it does not slide there.</param>
        public void Show(Board board, bool slide = false, Square? droppedOn = null)
        {
            if (_pieces.Keys.All(square => Equals(PieceShownOn(square), board[square]))) return;

            FinishSlides();
            List<PieceSlide> moved = slide ? PieceSlide.Between(_shown, board) : new List<PieceSlide>();

            _shown.Clear();
            foreach (KeyValuePair<Square, PieceView> entry in _pieces)
            {
                Piece piece = board[entry.Key];
                if (piece != null) _shown[entry.Key] = piece;
                entry.Value.Show(piece);
            }

            HideCoveredPiece();
            foreach (PieceSlide piece in moved)
            {
                if (piece.To != droppedOn && piece.To != _lifted)
                    StartSlide(piece.To, LocalPositionOf(piece.From), LocalPositionOf(piece.To));
            }
        }

        /// <summary>Does this when the pieces have finished sliding, or at once if none is.</summary>
        public void WhenSettled(Action action)
        {
            if (_slides.Count == 0) action();
            else _whenSettled.Add(action);
        }

        /// <summary>Makes the piece on this square follow the mouse, inside the board, until PutBack or WaitOn.</summary>
        public void Lift(Square square)
        {
            PutBack(false);
            FinishSlides();
            _lifted = square;
            _pieces[square].SetSortingOrder(LiftedPieceOrder);
        }

        /// <summary>
        /// Leaves a piece on another square, in place of what is there, until PutBack. It slides there,
        /// unless it is the lifted piece, which the player has already brought.
        /// </summary>
        public void WaitOn(Square from, Square to)
        {
            bool dropped = _lifted == from;
            if (!dropped) Lift(from);

            _waitingOn = to;
            HideCoveredPiece();
            Hover(null);
            if (dropped) _pieces[from].transform.localPosition = LocalPositionOf(to);
            else StartSlide(from, LocalPositionOf(from), LocalPositionOf(to));
        }

        /// <summary>Returns the lifted piece, if there is one, to its square.</summary>
        public void PutBack(bool slide)
        {
            if (!_lifted.HasValue) return;

            Square square = _lifted.Value;
            PieceView piece = _pieces[square];
            Vector3 from = piece.transform.localPosition;
            // It may still be sliding to where it waits.
            FinishSlides();
            piece.transform.localPosition = LocalPositionOf(square);
            piece.SetSortingOrder(PieceOrder);

            // Brings back the piece that was covered.
            if (_waitingOn.HasValue) _pieces[_waitingOn.Value].Show(PieceShownOn(_waitingOn.Value));

            _lifted = null;
            _waitingOn = null;
            Hover(null);
            if (slide) StartSlide(square, from, LocalPositionOf(square));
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
            _targets.Clear();

            if (targets == null) return;

            foreach (Square target in targets)
            {
                _targets.Add(target);
                bool occupied = _shown.ContainsKey(target);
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
            MoveSlides();

            Mouse mouse = Mouse.current;
            if (_camera == null) _camera = Camera.main;
            if (mouse == null || _camera == null)
            {
                Release(null);
                return;
            }

            Vector3 point = transform.InverseTransformPoint(
                _camera.ScreenToWorldPoint(mouse.position.ReadValue()));
            point.z = 0f;
            bool onUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            Square? square = !onUi && TryGetSquare(point, out Square found) ? found : (Square?)null;

            if (_pressed)
            {
                Drag(point, square);
                if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed) Release(square);
            }

            if (!mouse.leftButton.wasPressedThisFrame || !square.HasValue) return;
            if (Time.realtimeSinceStartup < _ignorePressesUntil) return;

            _pressed = true;
            _dragging = false;
            _pressedAt = point;
            SquarePressed?.Invoke(square.Value);
            // A click so short that it fits in one frame.
            if (!mouse.leftButton.isPressed) Release(square);
        }

        // The button can go up without this window being told.
        private void OnApplicationFocus(bool hasFocus)
        {
            float now = Time.realtimeSinceStartup;
            if (hasFocus)
            {
                if (float.IsPositiveInfinity(_ignorePressesUntil)) _ignorePressesUntil = now + FocusReturnSeconds;
                return;
            }

            // The second case is leaving again at once, with the button possibly still down.
            if (_pressed || now < _ignorePressesUntil) _ignorePressesUntil = float.PositiveInfinity;
            _pressed = false;
            FocusLost?.Invoke();
        }

        private void Drag(Vector3 point, Square? square)
        {
            if (!_dragging && Vector3.Distance(point, _pressedAt) >= DragDistance)
            {
                _dragging = true;
                DragStarted?.Invoke();
            }

            if (!_lifted.HasValue || _waitingOn.HasValue) return;

            _pieces[_lifted.Value].transform.localPosition = KeepInside(point);
            Hover(square.HasValue && _targets.Contains(square.Value) ? square : null);
        }

        // The nearest point where a whole piece is on the board.
        private Vector3 KeepInside(Vector3 point)
        {
            float right = (_width - 1) / 2f;
            float top = (_height - 1) / 2f;
            return new Vector3(Mathf.Clamp(point.x, -right, right), Mathf.Clamp(point.y, -top, top), 0f);
        }

        private void Release(Square? square)
        {
            if (!_pressed) return;

            _pressed = false;
            SquareReleased?.Invoke(square);
        }

        private void Hover(Square? square)
        {
            if (_hovered == square) return;

            _hovered = square;
            RefreshTints();
        }

        private Piece PieceShownOn(Square square) => _shown.TryGetValue(square, out Piece piece) ? piece : null;

        // Moves the piece of this square between two points of the board.
        private void StartSlide(Square square, Vector3 from, Vector3 to)
        {
            PieceView piece = _pieces[square];
            piece.transform.localPosition = from;
            piece.SetSortingOrder(SlidingPieceOrder);
            _slides.Add(new Slide(square, from, to));
        }

        private void MoveSlides()
        {
            bool finished = false;
            foreach (Slide slide in _slides)
            {
                slide.Seconds += Time.unscaledDeltaTime;
                float progress = Mathf.SmoothStep(0f, 1f, slide.Seconds / SlideSeconds);
                _pieces[slide.Square].transform.localPosition = Vector3.Lerp(slide.From, slide.To, progress);
                finished |= slide.Seconds >= SlideSeconds;
            }

            // Those of one move start together, so they also end together.
            if (finished) FinishSlides();
        }

        private void FinishSlides()
        {
            foreach (Slide slide in _slides)
            {
                PieceView piece = _pieces[slide.Square];
                piece.transform.localPosition = slide.To;
                piece.SetSortingOrder(PieceOrder);
            }

            _slides.Clear();
            if (_whenSettled.Count == 0) return;

            // Copied, because an action can add another one.
            Action[] actions = _whenSettled.ToArray();
            _whenSettled.Clear();
            foreach (Action action in actions) action();
        }

        private void HideCoveredPiece()
        {
            if (_waitingOn.HasValue) _pieces[_waitingOn.Value].Show(null);
        }

        // The inverse of LocalPositionOf, for any point on a square.
        private bool TryGetSquare(Vector3 local, out Square square)
        {
            square = default;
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
                bool isSelected = _selected == entry.Key || _hovered == entry.Key;
                bool isLastMove = _lastFrom == entry.Key || _lastTo == entry.Key;

                entry.Value.Tint.enabled = isSelected || isLastMove;
                entry.Value.Tint.color = isSelected ? Theme.Selection : Theme.LastMove;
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
            spriteRenderer.color = Theme.SquareColor(square.File, square.Rank);
            spriteRenderer.sortingOrder = SquareOrder;

            _squares.Add(square, host.transform);
            _highlights.Add(square, new SquareHighlights(
                CreateOverlay(host.transform, "Tint", Theme.LastMove, TintOrder),
                CreateOverlay(host.transform, "Check", Theme.Check, CheckOrder),
                CreateOverlay(host.transform, "Marker", Theme.Target, MarkerOrder)));
            _pieces.Add(square, PieceView.Create(transform, PieceOrder));
        }

        private TextMeshPro CreateLabel(string text)
        {
            var host = new GameObject("Coordinate " + text);
            host.transform.SetParent(transform, false);

            var label = host.AddComponent<TextMeshPro>();
            label.font = GameFont.Asset;
            label.rectTransform.sizeDelta = new Vector2(0.6f, 0.6f);
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 3f;
            label.color = Theme.Text;
            label.text = text;
            label.sortingOrder = LabelOrder;
            return label;
        }

        // Moves everything to its place for the current orientation.
        private void Layout()
        {
            FinishSlides();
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

        private sealed class Slide
        {
            public Slide(Square square, Vector3 from, Vector3 to)
            {
                Square = square;
                From = from;
                To = to;
            }

            public Square Square { get; }

            public Vector3 From { get; }

            public Vector3 To { get; }

            public float Seconds { get; set; }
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
