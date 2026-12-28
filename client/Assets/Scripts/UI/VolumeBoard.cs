using System;
using Chess.Core;
using ChessClient.Net;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// A file of a board with a pawn on the cell of the volume: full at the top, muted at the bottom.
    /// The pawn is dragged, or a cell is clicked.
    /// </summary>
    public sealed class VolumeBoard : MonoBehaviour,
        IPointerDownHandler, IPointerUpHandler, IInitializePotentialDragHandler, IDragHandler
    {
        private const float Border = 8f;

        private RectTransform _cells;
        private RectTransform _pawn;
        private float _cellSize;
        private int _cell;
        private bool _moved;

        /// <summary>Raised when the pawn gets to another cell, also while it is dragged.</summary>
        public event Action<int> CellChanged;

        /// <summary>Raised when the pawn is let go after it was moved, by dragging it or clicking a cell.</summary>
        public event Action Dropped;

        /// <param name="position">Of the center, from the center of the parent.</param>
        public static VolumeBoard Create(
            RectTransform parent, Vector2 position, float cellSize, PlayerColor pawnColor, int cell)
        {
            var center = new Vector2(0.5f, 0.5f);
            var size = new Vector2(cellSize, cellSize * VolumeSteps.Cells);
            Image frame = UiFactory.CreatePanel(
                parent, "Volume", center, position, size + 2f * Border * Vector2.one);
            frame.color = Theme.Button;

            // Its corner is the origin, so a cell is a height divided by the cell size.
            Image cells = UiFactory.CreatePanel(
                (RectTransform)frame.transform, "Cells", Vector2.zero, Border * Vector2.one, size);
            cells.raycastTarget = false;
            for (int i = 0; i < VolumeSteps.Cells; i++)
            {
                Image square = UiFactory.CreatePanel(
                    cells.rectTransform, "Cell " + i, Vector2.zero, new Vector2(0f, i * cellSize),
                    cellSize * Vector2.one);
                square.color = Theme.SquareColor(0, i);
                square.raycastTarget = false;
            }

            var pawn = new GameObject("Pawn", typeof(RectTransform));
            var pawnRect = (RectTransform)pawn.transform;
            pawnRect.SetParent(cells.rectTransform, false);
            pawnRect.anchorMin = pawnRect.anchorMax = pawnRect.pivot = Vector2.zero;
            pawnRect.sizeDelta = cellSize * Vector2.one;
            BoardButton.AddPiece(pawnRect, new Piece(StandardPieces.Pawn, pawnColor), cellSize);

            var board = frame.gameObject.AddComponent<VolumeBoard>();
            board._cells = cells.rectTransform;
            board._pawn = pawnRect;
            board._cellSize = cellSize;
            board._cell = VolumeSteps.Clamp(cell);
            board.PlacePawn(board._cell * cellSize);
            return board;
        }

        // The pawn follows the mouse from the first moment.
        public void OnInitializePotentialDrag(PointerEventData pointer) => pointer.useDragThreshold = false;

        public void OnPointerDown(PointerEventData pointer)
        {
            if (pointer.button == PointerEventData.InputButton.Left) _moved = false;
            Follow(pointer);
        }

        public void OnDrag(PointerEventData pointer) => Follow(pointer);

        public void OnPointerUp(PointerEventData pointer)
        {
            if (pointer.button != PointerEventData.InputButton.Left) return;

            PlacePawn(_cell * _cellSize);
            if (!_moved) return;

            _moved = false;
            Dropped?.Invoke();
        }

        private void Follow(PointerEventData pointer)
        {
            if (pointer.button != PointerEventData.InputButton.Left) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _cells, pointer.position, pointer.pressEventCamera, out Vector2 point)) return;

            // Its center is under the mouse, and the whole pawn stays on the board.
            PlacePawn(Mathf.Clamp(point.y - _cellSize / 2f, 0f, VolumeSteps.Full * _cellSize));

            int cell = VolumeSteps.Clamp(Mathf.FloorToInt(point.y / _cellSize));
            if (cell == _cell) return;

            _cell = cell;
            _moved = true;
            CellChanged?.Invoke(cell);
        }

        private void PlacePawn(float height) => _pawn.anchoredPosition = new Vector2(0f, height);
    }
}
