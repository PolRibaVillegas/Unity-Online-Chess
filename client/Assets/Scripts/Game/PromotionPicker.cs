using System;
using System.Collections.Generic;
using Chess.Core;
using ChessClient.UI;
using ChessClient.Views;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.Game
{
    /// <summary>
    /// Asks which piece a pawn becomes: a small honeycomb with one cell per piece, and Cancel in
    /// the middle of its lower row.
    /// </summary>
    public sealed class PromotionPicker
    {
        private const float CellHeight = 210f;
        private const float Gap = 10f;
        private const float ImageSize = 135f;

        private readonly RectTransform _canvas;
        private RectTransform _overlay;

        public PromotionPicker(RectTransform canvas)
        {
            _canvas = canvas;
        }

        public bool IsOpen => _overlay != null;

        /// <param name="color">The color of the pawn, for the images.</param>
        public void Open(
            IReadOnlyList<PieceType> choices, PlayerColor color, Action<PieceType> onChosen, Action onCancel)
        {
            Close();
            _overlay = UiFactory.CreateOverlay(_canvas, "Promotion picker");

            // Two rows, the lower one longer if they cannot be equal.
            int cells = choices.Count + 1;
            int upper = cells / 2;
            int lower = cells - upper;
            int cancelCell = upper + lower / 2;

            float width = UiFactory.HexagonWidth(CellHeight) + Gap;
            float rowDistance = (CellHeight + Gap) * 0.75f;
            // Equal rows are moved apart by half a cell, so that they still fit into each other.
            float shift = upper == lower ? width / 4f : 0f;

            UiFactory.CreateLabel(
                _overlay, "Promote to", 48f, new Vector2(0.5f, 0.5f), new Vector2(0f, rowDistance / 2f + 160f),
                new Vector2(600f, 80f));

            int next = 0;
            for (int cell = 0; cell < cells; cell++)
            {
                bool isUpper = cell < upper;
                int column = isUpper ? cell : cell - upper;
                int rowLength = isUpper ? upper : lower;
                var position = new Vector2(
                    (column - (rowLength - 1) / 2f) * width + (isUpper ? -shift : shift),
                    isUpper ? rowDistance / 2f : -rowDistance / 2f);

                if (cell == cancelCell) CreateCancel(position, onCancel);
                else CreateChoice(choices[next++], color, position, onChosen);
            }
        }

        /// <summary>Removes the dialog, if it is open, without choosing or cancelling.</summary>
        public void Close()
        {
            if (_overlay == null) return;

            UnityEngine.Object.Destroy(_overlay.gameObject);
            _overlay = null;
        }

        private void CreateChoice(PieceType choice, PlayerColor color, Vector2 position, Action<PieceType> onChosen)
        {
            // The square color on which this side's pieces are seen best.
            Color background = color == PlayerColor.White ? Theme.DarkSquare : Theme.LightSquare;
            RectTransform cell = CreateCell(choice.Id, position, background, () =>
            {
                Close();
                onChosen(choice);
            }, pressSound: false);

            var center = new Vector2(0.5f, 0.5f);
            Sprite sprite = PieceSprites.Find(choice, color);
            if (sprite == null)
            {
                string name = char.ToUpperInvariant(choice.Id[0]) + choice.Id.Substring(1);
                UiFactory.CreateLabel(cell, name, 32f, center, Vector2.zero, new Vector2(170f, 60f)).color =
                    color == PlayerColor.White ? Theme.WhitePiece : Theme.BlackPiece;
                return;
            }

            Image image = UiFactory.CreatePanel(
                cell, "Image", center, Vector2.zero, new Vector2(ImageSize, ImageSize));
            image.sprite = sprite;
            image.preserveAspect = true;
            // The cell takes the click.
            image.raycastTarget = false;
        }

        private void CreateCancel(Vector2 position, Action onCancel)
        {
            RectTransform cell = CreateCell("Cancel", position, Theme.Panel, () =>
            {
                Close();
                onCancel();
            });
            UiFactory.CreateLabel(
                cell, "Cancel", 32f, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(170f, 60f));
        }

        private RectTransform CreateCell(
            string name, Vector2 position, Color color, UnityEngine.Events.UnityAction onClick,
            bool pressSound = true) =>
            (RectTransform)UiFactory.CreateHexagonButton(
                _overlay, name, new Vector2(0.5f, 0.5f), position, CellHeight, color, onClick,
                pressSound).transform;
    }
}
