using System;
using ChessClient.Net;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// The scrolling move list. It shows a text of MoveListText, marks the current move and reports
    /// clicks on the moves.
    /// </summary>
    public sealed class MoveListView : MonoBehaviour, IPointerClickHandler
    {
        private const float MarkPadding = 5f;
        private const float ScrollPadding = 10f;

        private ScrollRect _scroll;
        private TextMeshProUGUI _label;
        private RectTransform _mark;

        /// <summary>Raised with the ply of the clicked move, and whether it is in the side line.</summary>
        public event Action<int, bool> MoveClicked;

        public static MoveListView Create(RectTransform canvas)
        {
            ScrollRect scroll = UiFactory.CreateScrollingText(canvas, "Move list", out TextMeshProUGUI label);
            var view = scroll.gameObject.AddComponent<MoveListView>();
            view._scroll = scroll;
            view._label = label;

            // Its anchor is the pivot of the text, so both use the same coordinates.
            Image mark = UiFactory.CreatePanel(
                label.rectTransform, "Current move", label.rectTransform.pivot, Vector2.zero, Vector2.zero);
            // It is drawn over the text, which must still be readable.
            Color color = Theme.Accent;
            color.a = 0.35f;
            mark.color = color;
            mark.raycastTarget = false;
            view._mark = mark.rectTransform;
            view._mark.pivot = new Vector2(0.5f, 0.5f);
            mark.gameObject.SetActive(false);
            return view;
        }

        /// <summary>Shows the moves of a game in progress, with the newest one in sight.</summary>
        public void ShowNewest(string text)
        {
            SetText(text);
            _mark.gameObject.SetActive(false);
            _scroll.verticalNormalizedPosition = 0f;
        }

        /// <summary>Shows the moves with this one marked and in sight. The start, ply 0, is before them all.</summary>
        /// <param name="keepsPlace">
        /// Whether the list stays where it is if the mark was out of sight, because the player has scrolled away.
        /// </param>
        public void ShowCurrent(string text, int ply, bool inSideLine, bool keepsPlace = false)
        {
            bool scrolls = !keepsPlace || IsMarkInSight();
            SetText(text);

            bool found = TryFindMove(MoveListText.LinkId(ply, inSideLine), out Rect move);
            _mark.gameObject.SetActive(found);
            if (!found)
            {
                if (scrolls) ScrollTo(0f);
                return;
            }

            _mark.anchoredPosition = move.center;
            _mark.sizeDelta = move.size + new Vector2(2f * MarkPadding, 0f);

            if (!scrolls) return;

            // Only as far as needed. The text goes down from 0.
            float scrolled = _label.rectTransform.anchoredPosition.y;
            float top = -move.yMax - ScrollPadding;
            float bottom = -move.yMin + ScrollPadding - _scroll.viewport.rect.height;
            ScrollTo(Mathf.Clamp(scrolled, bottom, top));
        }

        public void OnPointerClick(PointerEventData click)
        {
            if (click.dragging || click.button != PointerEventData.InputButton.Left) return;

            int link = TMP_TextUtilities.FindIntersectingLink(_label, click.position, click.pressEventCamera);
            if (link < 0) return;

            string id = _label.textInfo.linkInfo[link].GetLinkID();
            if (MoveListText.TryReadLinkId(id, out int ply, out bool inSideLine)) MoveClicked?.Invoke(ply, inSideLine);
        }

        // Without a mark, the list belongs at the top. A little less than a whole line also counts.
        private bool IsMarkInSight()
        {
            float scrolled = _label.rectTransform.anchoredPosition.y;
            if (!_mark.gameObject.activeSelf) return scrolled <= _label.fontSize;

            float middle = -_mark.anchoredPosition.y;
            return middle >= scrolled && middle <= scrolled + _scroll.viewport.rect.height;
        }

        private void SetText(string text)
        {
            _label.text = text;
            // The size of the text is needed at once, to scroll.
            Canvas.ForceUpdateCanvases();
        }

        private void ScrollTo(float distance)
        {
            float most = Mathf.Max(0f, _label.rectTransform.rect.height - _scroll.viewport.rect.height);
            _scroll.StopMovement();
            _label.rectTransform.anchoredPosition = new Vector2(0f, Mathf.Clamp(distance, 0f, most));
        }

        // Where the move is written, as tall as its line.
        private bool TryFindMove(string id, out Rect move)
        {
            move = default;
            TMP_TextInfo info = _label.textInfo;
            for (int i = 0; i < info.linkCount; i++)
            {
                TMP_LinkInfo link = info.linkInfo[i];
                if (link.GetLinkID() != id) continue;

                TMP_CharacterInfo first = info.characterInfo[link.linkTextfirstCharacterIndex];
                TMP_CharacterInfo last =
                    info.characterInfo[link.linkTextfirstCharacterIndex + link.linkTextLength - 1];
                TMP_LineInfo line = info.lineInfo[first.lineNumber];
                move = Rect.MinMaxRect(first.origin, line.descender, last.xAdvance, line.ascender);
                return true;
            }

            return false;
        }
    }
}
