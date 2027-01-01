using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// An eye and how many are watching the match, under the buttons at the top left. It is hidden while
    /// nobody is. The image is drawn by tools/art/Draw-Eye.ps1.
    /// </summary>
    public sealed class ViewerCount
    {
        private const float Height = 44f;

        private readonly GameObject _host;
        private readonly TextMeshProUGUI _number;

        public ViewerCount(RectTransform canvas)
        {
            var topLeft = new Vector2(0f, 1f);
            // In the middle of the column of the buttons, which leave this place free.
            Image panel = UiFactory.CreatePanel(
                canvas, "Viewers", topLeft, new Vector2(130f, -295f), new Vector2(120f, Height));
            panel.color = Color.clear;
            panel.raycastTarget = false;
            _host = panel.gameObject;
            var rect = (RectTransform)panel.transform;

            var left = new Vector2(0f, 0.5f);
            var texture = Resources.Load<Texture2D>("Sprites/Icons/eye");
            if (texture != null)
            {
                Image eye = UiFactory.CreatePanel(rect, "Eye", left, Vector2.zero, new Vector2(Height, Height));
                eye.sprite = Sprite.Create(
                    texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                eye.color = Theme.Text;
                eye.raycastTarget = false;
            }

            _number = UiFactory.CreateLabel(
                rect, "", 34f, left, new Vector2(Height + 12f, 0f), new Vector2(64f, Height));
            _number.alignment = TextAlignmentOptions.MidlineLeft;
            Show(0);
        }

        public void Show(int viewers)
        {
            _host.SetActive(viewers > 0);
            _number.text = viewers.ToString();
        }
    }
}
