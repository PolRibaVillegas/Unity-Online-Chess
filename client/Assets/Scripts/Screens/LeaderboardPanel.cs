using Chess.Protocol.Messages;
using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>The best players and the player's own place, over the main menu. It is loaded each time it opens.</summary>
    public sealed class LeaderboardPanel : MonoBehaviour
    {
        private const float RowHeight = 54f;
        private const float RowWidth = 760f;
        private const float FirstRow = 270f;

        // Under the 10 rows, with a gap.
        private const float LastRow = FirstRow - 10f * RowHeight - 15f;

        private static readonly Vector2 Center = new Vector2(0.5f, 0.5f);

        private ServerQuery<LeaderboardPayload> _query;
        private RectTransform _content;

        public static void Open(RectTransform canvas)
        {
            // Otherwise Enter would press the button under the panel again.
            EventSystem.current.SetSelectedGameObject(null);

            RectTransform overlay = UiFactory.CreateOverlay(canvas, "Leaderboard");
            overlay.gameObject.AddComponent<LeaderboardPanel>().Build(overlay);
        }

        private void Build(RectTransform overlay)
        {
            Image background = UiFactory.CreatePanel(
                overlay, "Background", Center, Vector2.zero, new Vector2(900f, 880f));
            background.color = Theme.Background;
            var panel = (RectTransform)background.transform;
            UiFactory.CreateFrame(panel, "Frame", Center, Vector2.zero, panel.sizeDelta);
            UiFactory.CreateLabel(
                panel, LeaderboardTexts.Title, 56f, Center, new Vector2(0f, 370f), new Vector2(600f, 80f));

            var content = new GameObject("Content", typeof(RectTransform));
            _content = (RectTransform)content.transform;
            UiFactory.Stretch(_content, panel, Vector2.zero);

            UiFactory.CreateButton(
                panel, "Close", Center, new Vector2(0f, -385f), () => Destroy(overlay.gameObject));

            // The query outlives this panel, so OnDestroy removes the handler.
            _query = AppFlow.Instance.Leaderboard;
            _query.Changed += Refresh;
            _query.Load();
        }

        private void OnDestroy()
        {
            if (_query != null) _query.Changed -= Refresh;
        }

        private void Refresh()
        {
            foreach (Transform child in _content) Destroy(child.gameObject);

            LeaderboardPayload leaderboard = _query.Result;
            string message = LeaderboardTexts.Message(_query.State, leaderboard);
            if (message != null)
            {
                UiFactory.CreateLabel(_content, message, 36f, Center, Vector2.zero, new Vector2(RowWidth, 120f));
                return;
            }

            for (int i = 0; i < leaderboard.Entries.Length; i++)
            {
                LeaderboardEntryPayload entry = leaderboard.Entries[i];
                AddRow(entry, FirstRow - i * RowHeight, LeaderboardTexts.IsYou(leaderboard, entry));
            }

            if (leaderboard.You == null)
                UiFactory.CreateLabel(
                    _content, LeaderboardTexts.NoPlace, 30f, Center, new Vector2(0f, LastRow),
                    new Vector2(RowWidth, RowHeight));
            else if (LeaderboardTexts.IsYouBelow(leaderboard))
                AddRow(leaderboard.You, LastRow, true);
        }

        private void AddRow(LeaderboardEntryPayload entry, float y, bool isYou)
        {
            Image row = UiFactory.CreatePanel(
                _content, "Row", Center, new Vector2(0f, y), new Vector2(RowWidth, RowHeight - 6f));
            row.color = isYou ? Theme.Accent : Theme.Panel;
            var rect = (RectTransform)row.transform;

            AddText(rect, entry.Place + ".", 20f, 90f, TextAlignmentOptions.MidlineLeft, isYou);
            AddText(rect, entry.Username, 120f, 460f, TextAlignmentOptions.MidlineLeft, isYou);
            AddText(rect, entry.Elo.ToString(), 590f, 150f, TextAlignmentOptions.MidlineRight, isYou);
        }

        private static void AddText(
            RectTransform row, string text, float x, float width, TextAlignmentOptions alignment, bool isYou)
        {
            TextMeshProUGUI label = UiFactory.CreateLabel(
                row, text, 32f, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, RowHeight));
            label.alignment = alignment;
            label.color = isYou ? Theme.Background : Theme.Text;
            // A name is shown as it is, never read as formatting.
            label.richText = false;
        }
    }
}
