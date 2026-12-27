using Chess.Core;
using ChessClient.UI;
using TMPro;
using UnityEngine;

namespace ChessClient.Views
{
    /// <summary>
    /// A piece: its image, or a colored disc with its letter for a piece type that has no image yet.
    /// </summary>
    public sealed class PieceView : MonoBehaviour
    {
        private const float DiscDiameter = 0.78f;

        private SpriteRenderer _shape;
        private TextMeshPro _letter;

        public static PieceView Create(Transform parent, int sortingOrder)
        {
            var host = new GameObject("Piece");
            host.transform.SetParent(parent, false);
            var view = host.AddComponent<PieceView>();

            var shape = new GameObject("Shape");
            shape.transform.SetParent(host.transform, false);
            view._shape = shape.AddComponent<SpriteRenderer>();

            var letter = new GameObject("Letter");
            letter.transform.SetParent(host.transform, false);
            view._letter = letter.AddComponent<TextMeshPro>();
            view._letter.font = GameFont.Asset;
            view._letter.rectTransform.sizeDelta = Vector2.one;
            view._letter.alignment = TextAlignmentOptions.Center;
            view._letter.fontSize = 5f;
            view._letter.fontStyle = FontStyles.Bold;
            view.SetSortingOrder(sortingOrder);

            host.SetActive(false);
            return view;
        }

        /// <summary>Which other objects it is drawn on top of.</summary>
        public void SetSortingOrder(int sortingOrder)
        {
            _shape.sortingOrder = sortingOrder;
            _letter.sortingOrder = sortingOrder + 1;
        }

        /// <summary>Shows the piece, or hides the view when the piece is null.</summary>
        public void Show(Piece piece)
        {
            gameObject.SetActive(piece != null);
            if (piece == null) return;

            Sprite image = PieceSprites.Find(piece.Type, piece.Color);
            bool isWhite = piece.Color == PlayerColor.White;
            float size = image != null ? 1f : DiscDiameter;

            _shape.sprite = image != null ? image : PlaceholderSprites.Disc;
            // The images have their own color.
            _shape.color = image != null ? Color.white : isWhite ? Theme.WhitePiece : Theme.BlackPiece;
            _shape.transform.localScale = new Vector3(size, size, 1f);

            _letter.gameObject.SetActive(image == null);
            _letter.color = isWhite ? Theme.BlackPiece : Theme.WhitePiece;
            _letter.text = piece.Type.Letter.ToString();
        }
    }
}
