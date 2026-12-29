using Chess.Protocol.Messages;
using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// The best players and the player's own place, on the left of the main menu, as wide as the
    /// analysis board on the right. It is loaded when the menu opens and when the connection returns.
    /// </summary>
    public sealed class LeaderboardPanel : MonoBehaviour
    {
        // The border and the width of the analysis board.
        private const float Border = 8f;
        private const float Width = 472f;
        private const float Height = 530f;

        private const float TitleHeight = 48f;
        private const float RowHeight = 41f;
        private const float RowWidth = Width - 2f * Border - 16f;

        // Under the 10 rows, with a gap. All are measured down from the top.
        private const float FirstRow = Border + TitleHeight;
        private const float LastRow = FirstRow + 10f * RowHeight + 10f;

        private static readonly Vector2 Top = new Vector2(0.5f, 1f);

        private NetworkClient _network;
        private ServerQuery<LeaderboardPayload> _query;
        private RectTransform _content;

        /// <param name="top">Where it starts, measured up from the middle of the screen.</param>
        public static void Create(RectTransform canvas, float left, float top) =>
            canvas.gameObject.AddComponent<LeaderboardPanel>().Build(canvas, left, top);

        private void Build(RectTransform canvas, float left, float top)
        {
            Image frame = UiFactory.CreatePanel(
                canvas, "Leaderboard", new Vector2(0f, 0.5f), Vector2.zero, new Vector2(Width, Height));
            frame.color = Theme.Button;
            var panel = (RectTransform)frame.transform;
            panel.pivot = new Vector2(0f, 1f);
            panel.anchoredPosition = new Vector2(left, top);

            Image background = UiFactory.CreatePanel(
                panel, "Background", new Vector2(0.5f, 0.5f), Vector2.zero,
                panel.sizeDelta - 2f * Border * Vector2.one);
            background.color = Theme.Background;
            UiFactory.CreateLabel(
                panel, LeaderboardTexts.Title, 36f, Top, new Vector2(0f, -Border), new Vector2(RowWidth, TitleHeight));

            var content = new GameObject("Content", typeof(RectTransform));
            _content = (RectTransform)content.transform;
            UiFactory.Stretch(_content, panel, Vector2.zero);

            // Both outlive this screen, so OnDestroy removes the handlers.
            _network = AppFlow.Instance.Network;
            _query = AppFlow.Instance.Leaderboard;
            _query.Changed += Refresh;
            _network.StateChanged += OnStateChanged;
            _query.Load();
        }

        private void OnDestroy()
        {
            if (_query != null) _query.Changed -= Refresh;
            if (_network != null) _network.StateChanged -= OnStateChanged;
        }

        private void OnStateChanged(ConnectionState state)
        {
            if (state == ConnectionState.Connected) _query.Load();
            else Refresh();
        }

        private void Refresh()
        {
            // It can already be gone while the game is closing.
            if (_content == null) return;

            foreach (Transform child in _content) Destroy(child.gameObject);

            LeaderboardPayload leaderboard = _query.Result;
            string message = LeaderboardTexts.Message(
                AppFlow.Instance.HasLogin, _network.State == ConnectionState.Connected, _query.State, leaderboard);
            if (message != null)
            {
                UiFactory.CreateLabel(
                    _content, message, 30f, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(RowWidth, 160f));
                return;
            }

            for (int i = 0; i < leaderboard.Entries.Length; i++)
            {
                LeaderboardEntryPayload entry = leaderboard.Entries[i];
                AddRow(entry, FirstRow + i * RowHeight, LeaderboardTexts.IsYou(leaderboard, entry));
            }

            if (leaderboard.You == null)
                Fit(UiFactory.CreateLabel(
                    _content, LeaderboardTexts.NoPlace, 26f, Top, new Vector2(0f, -LastRow),
                    new Vector2(RowWidth, RowHeight)));
            else if (LeaderboardTexts.IsYouBelow(leaderboard))
                AddRow(leaderboard.You, LastRow, true);
        }

        private void AddRow(LeaderboardEntryPayload entry, float top, bool isYou)
        {
            Image row = UiFactory.CreatePanel(
                _content, "Row", Top, new Vector2(0f, -top), new Vector2(RowWidth, RowHeight - 4f));
            row.color = isYou ? Theme.Accent : Theme.Panel;
            var rect = (RectTransform)row.transform;

            AddText(rect, entry.Place + ".", 12f, 63f, TextAlignmentOptions.MidlineLeft, isYou);
            AddText(rect, entry.Username, 80f, 265f, TextAlignmentOptions.MidlineLeft, isYou);
            AddText(rect, entry.Elo.ToString(), 350f, 78f, TextAlignmentOptions.MidlineRight, isYou);
        }

        private static void AddText(
            RectTransform row, string text, float x, float width, TextAlignmentOptions alignment, bool isYou)
        {
            TextMeshProUGUI label = UiFactory.CreateLabel(
                row, text, 26f, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, RowHeight));
            label.alignment = alignment;
            label.color = isYou ? Theme.Background : Theme.Text;
            // A name is shown as it is, never read as formatting.
            label.richText = false;
            Fit(label);
        }

        // One line, smaller if it is too long.
        private static void Fit(TextMeshProUGUI label)
        {
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = true;
            label.fontSizeMin = 14f;
            label.fontSizeMax = label.fontSize;
        }
    }
}
