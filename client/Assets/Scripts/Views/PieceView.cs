using Chess.Core;
using TMPro;
using UnityEngine;

namespace ChessClient.Views
{
    /// <summary>Placeholder piece: a colored disc with the piece letter.</summary>
    public sealed class PieceView : MonoBehaviour
    {
        private const float Diameter = 0.78f;

        private static readonly Color WhiteFill = new Color(0.96f, 0.96f, 0.93f);
        private static readonly Color BlackFill = new Color(0.13f, 0.13f, 0.15f);

        private SpriteRenderer _disc;
        private TextMeshPro _letter;

        public static PieceView Create(Transform parent, int sortingOrder)
        {
            var host = new GameObject("Piece");
            host.transform.SetParent(parent, false);
            var view = host.AddComponent<PieceView>();

            var disc = new GameObject("Disc");
            disc.transform.SetParent(host.transform, false);
            disc.transform.localScale = new Vector3(Diameter, Diameter, 1f);
            view._disc = disc.AddComponent<SpriteRenderer>();
            view._disc.sprite = PlaceholderSprites.Disc;
            view._disc.sortingOrder = sortingOrder;

            var letter = new GameObject("Letter");
            letter.transform.SetParent(host.transform, false);
            view._letter = letter.AddComponent<TextMeshPro>();
            view._letter.rectTransform.sizeDelta = Vector2.one;
            view._letter.alignment = TextAlignmentOptions.Center;
            view._letter.fontSize = 5f;
            view._letter.fontStyle = FontStyles.Bold;
            view._letter.sortingOrder = sortingOrder + 1;

            host.SetActive(false);
            return view;
        }

        /// <summary>Shows the piece, or hides the view when the piece is null.</summary>
        public void Show(Piece piece)
        {
            gameObject.SetActive(piece != null);
            if (piece == null) return;

            bool isWhite = piece.Color == PlayerColor.White;
            _disc.color = isWhite ? WhiteFill : BlackFill;
            _letter.color = isWhite ? BlackFill : WhiteFill;
            _letter.text = piece.Type.Letter.ToString();
        }
    }
}
