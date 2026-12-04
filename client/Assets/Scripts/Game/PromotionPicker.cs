using System;
using System.Collections.Generic;
using Chess.Core;
using ChessClient.UI;
using UnityEngine;

namespace ChessClient.Game
{
    /// <summary>A small dialog that asks which piece a pawn becomes.</summary>
    public sealed class PromotionPicker
    {
        private const float Spacing = 90f;

        private readonly RectTransform _canvas;
        private RectTransform _overlay;

        public PromotionPicker(RectTransform canvas)
        {
            _canvas = canvas;
        }

        public bool IsOpen => _overlay != null;

        public void Open(IReadOnlyList<PieceType> choices, Action<PieceType> onChosen, Action onCancel)
        {
            Close();
            _overlay = UiFactory.CreateOverlay(_canvas, "Promotion picker");

            var center = new Vector2(0.5f, 0.5f);
            // One row for the title, one per choice and one for Cancel.
            float y = (choices.Count + 1) * Spacing / 2f;
            UiFactory.CreateLabel(_overlay, "Promote to", 48f, center, new Vector2(0f, y), new Vector2(600f, 80f));

            foreach (PieceType choice in choices)
            {
                y -= Spacing;
                string name = char.ToUpperInvariant(choice.Id[0]) + choice.Id.Substring(1);
                UiFactory.CreateButton(_overlay, name, center, new Vector2(0f, y), () =>
                {
                    Close();
                    onChosen(choice);
                });
            }

            y -= Spacing;
            UiFactory.CreateButton(_overlay, "Cancel", center, new Vector2(0f, y), () =>
            {
                Close();
                onCancel();
            });
        }

        /// <summary>Removes the dialog, if it is open, without choosing or cancelling.</summary>
        public void Close()
        {
            if (_overlay == null) return;

            UnityEngine.Object.Destroy(_overlay.gameObject);
            _overlay = null;
        }
    }
}
