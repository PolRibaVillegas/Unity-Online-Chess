using System;
using Chess.Core;
using ChessClient.Net;
using ChessClient.Views;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// A file of a board with a rook on the cell of the volume: full at the top, muted at the bottom.
    /// The rook is moved like a piece in a game, and looks the same while it is.
    /// </summary>
    public sealed class VolumeBoard : MonoBehaviour,
        IPointerDownHandler, IPointerUpHandler, IBeginDragHandler, IDragHandler, ISelectHandler, IDeselectHandler
    {
        private const float Border = 8f;

        private readonly Image[] _tints = new Image[VolumeSteps.Cells];
        private readonly Image[] _dots = new Image[VolumeSteps.Cells];

        private VolumeInput _input;
        private RectTransform _cells;
        private RectTransform _rook;
        private float _cellSize;

        // While the rook slides to its cell.
        private bool _sliding;
        private float _slideFrom;
        private float _slideTime;

        /// <summary>Raised when the player has chosen another cell.</summary>
        public event Action<int> CellChanged;

        /// <summary>Raised when the rook is on its new cell: dropped, or at the end of the slide.</summary>
        public event Action Arrived;

        /// <param name="position">Of the center, from the center of the parent.</param>
        public static VolumeBoard Create(
            RectTransform parent, Vector2 position, float cellSize, PlayerColor rookColor, int cell)
        {
            var center = new Vector2(0.5f, 0.5f);
            var size = new Vector2(cellSize, cellSize * VolumeSteps.Cells);
            Image frame = UiFactory.CreatePanel(
                parent, "Volume", center, position, size + 2f * Border * Vector2.one);
            frame.color = Theme.Button;
            var board = frame.gameObject.AddComponent<VolumeBoard>();

            // Its corner is the origin, so a cell is a height divided by the cell size.
            Image cells = UiFactory.CreatePanel(
                (RectTransform)frame.transform, "Cells", Vector2.zero, Border * Vector2.one, size);
            cells.raycastTarget = false;
            for (int i = 0; i < VolumeSteps.Cells; i++)
            {
                var corner = new Vector2(0f, i * cellSize);
                Image square = UiFactory.CreatePanel(
                    cells.rectTransform, "Cell " + i, Vector2.zero, corner, cellSize * Vector2.one);
                square.color = Theme.SquareColor(0, i);
                square.raycastTarget = false;

                Image tint = UiFactory.CreatePanel(
                    square.rectTransform, "Tint", center, Vector2.zero, cellSize * Vector2.one);
                tint.color = Theme.Selection;
                tint.raycastTarget = false;
                board._tints[i] = tint;

                Image dot = UiFactory.CreatePanel(
                    square.rectTransform, "Dot", center, Vector2.zero, BoardView.DotDiameter * cellSize * Vector2.one);
                dot.sprite = PlaceholderSprites.Disc;
                dot.color = Theme.Target;
                dot.raycastTarget = false;
                board._dots[i] = dot;
            }

            // The last one, so it is over the dots.
            var rook = new GameObject("Rook", typeof(RectTransform));
            var rookRect = (RectTransform)rook.transform;
            rookRect.SetParent(cells.rectTransform, false);
            rookRect.anchorMin = rookRect.anchorMax = rookRect.pivot = Vector2.zero;
            rookRect.sizeDelta = cellSize * Vector2.one;
            BoardButton.AddPiece(rookRect, new Piece(StandardPieces.Rook, rookColor), cellSize);

            board._input = new VolumeInput(cell);
            board._cells = cells.rectTransform;
            board._rook = rookRect;
            board._cellSize = cellSize;
            board.PlaceRook(board.HeightOf(board._input.Cell));
            board.ShowSelection(null);
            return board;
        }

        public void OnPointerDown(PointerEventData pointer)
        {
            if (!IsLeft(pointer) || !TryGetHeight(pointer, out float height)) return;

            // So that a press anywhere else releases the rook, in OnDeselect.
            EventSystem.current.SetSelectedGameObject(gameObject, pointer);

            FinishSlide();
            if (_input.Press(CellAt(height)))
            {
                _sliding = true;
                _slideFrom = _rook.anchoredPosition.y;
                _slideTime = 0f;
                CellChanged?.Invoke(_input.Cell);
            }

            ShowSelection(null);
        }

        public void OnBeginDrag(PointerEventData pointer)
        {
            if (IsLeft(pointer) && _input.StartDrag()) OnDrag(pointer);
        }

        public void OnDrag(PointerEventData pointer)
        {
            if (!IsLeft(pointer) || !_input.IsDragged || !TryGetHeight(pointer, out float height)) return;

            // Its center is under the mouse, and the whole rook stays on the board.
            PlaceRook(Mathf.Clamp(height - _cellSize / 2f, 0f, HeightOf(VolumeSteps.Full)));
            ShowSelection(CellAt(height));
        }

        public void OnPointerUp(PointerEventData pointer)
        {
            if (!IsLeft(pointer)) return;

            bool dragged = _input.IsDragged;
            int cell = TryGetHeight(pointer, out float height) ? CellAt(height) : _input.Cell;
            bool moved = _input.Release(cell);
            if (dragged) PlaceRook(HeightOf(_input.Cell));
            ShowSelection(null);
            if (!moved) return;

            CellChanged?.Invoke(_input.Cell);
            Arrived?.Invoke();
        }

        // Needed for OnDeselect: without it, a press on this board would also deselect it.
        public void OnSelect(BaseEventData data)
        {
        }

        public void OnDeselect(BaseEventData data) => Cancel();

        // As in a game, leaving the window cancels the drag.
        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus && _input != null) Cancel();
        }

        private void Update()
        {
            if (!_sliding) return;

            _slideTime += Time.unscaledDeltaTime;
            if (_slideTime >= BoardView.SlideSeconds)
            {
                FinishSlide();
                return;
            }

            float progress = Mathf.SmoothStep(0f, 1f, _slideTime / BoardView.SlideSeconds);
            PlaceRook(Mathf.Lerp(_slideFrom, HeightOf(_input.Cell), progress));
        }

        private void FinishSlide()
        {
            if (!_sliding) return;

            _sliding = false;
            PlaceRook(HeightOf(_input.Cell));
            Arrived?.Invoke();
        }

        private void Cancel()
        {
            if (_input.IsDragged) PlaceRook(HeightOf(_input.Cell));
            _input.Clear();
            ShowSelection(null);
        }

        /// <param name="hovered">The cell under the rook that is being dragged, or null.</param>
        private void ShowSelection(int? hovered)
        {
            for (int i = 0; i < VolumeSteps.Cells; i++)
            {
                _tints[i].enabled = _input.IsSelected && (i == _input.Cell || i == hovered);
                _dots[i].enabled = _input.IsSelected && i != _input.Cell;
            }
        }

        private static bool IsLeft(PointerEventData pointer) => pointer.button == PointerEventData.InputButton.Left;

        private bool TryGetHeight(PointerEventData pointer, out float height)
        {
            bool found = RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _cells, pointer.position, pointer.pressEventCamera, out Vector2 point);
            height = point.y;
            return found;
        }

        private int CellAt(float height) => VolumeSteps.Clamp(Mathf.FloorToInt(height / _cellSize));

        private float HeightOf(int cell) => cell * _cellSize;

        private void PlaceRook(float height) => _rook.anchoredPosition = new Vector2(0f, height);
    }
}
