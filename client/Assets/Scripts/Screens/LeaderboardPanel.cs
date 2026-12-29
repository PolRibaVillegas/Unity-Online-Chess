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
    /// The best players and the player's own place, on the left of the main menu. It has no
    /// background of its own, so the hive is seen through it. It is loaded when the menu opens and when the connection returns.
    /// </summary>
    public sealed class LeaderboardPanel : MonoBehaviour
    {
        private const float Left = 40f;
        // From the middle of the screen.
        private const float TopEdge = 300f;
        private const float Width = 560f;

        private const float TitleHeight = 72f;
        private const float RowHeight = 52f;
        private const float RowDistance = 60f;

        // Under the title and the 10 rows, with a gap. Both are measured down from the top.
        private const float LastRow = TitleHeight + 10f * RowDistance + 16f;
        private const float Height = LastRow + RowHeight;

        private static readonly Vector2 Top = new Vector2(0.5f, 1f);

        private NetworkClient _network;
        private ServerQuery<LeaderboardPayload> _query;
        private RectTransform _content;

        public static void Create(RectTransform canvas) =>
            canvas.gameObject.AddComponent<LeaderboardPanel>().Build(canvas);

        private void Build(RectTransform canvas)
        {
            var host = new GameObject("Leaderboard", typeof(RectTransform));
            var panel = (RectTransform)host.transform;
            panel.SetParent(canvas, false);
            panel.anchorMin = panel.anchorMax = new Vector2(0f, 0.5f);
            panel.pivot = new Vector2(0f, 1f);
            panel.anchoredPosition = new Vector2(Left, TopEdge);
            panel.sizeDelta = new Vector2(Width, Height);

            UiFactory.CreateLabel(
                panel, LeaderboardTexts.Title, 48f, Top, Vector2.zero, new Vector2(Width, TitleHeight));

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
                    _content, message, 36f, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Width, 160f));
                return;
            }

            for (int i = 0; i < leaderboard.Entries.Length; i++)
            {
                LeaderboardEntryPayload entry = leaderboard.Entries[i];
                AddRow(entry, TitleHeight + i * RowDistance, LeaderboardTexts.IsYou(leaderboard, entry));
            }

            if (leaderboard.You == null)
                Fit(UiFactory.CreateLabel(
                    _content, LeaderboardTexts.NoPlace, 30f, Top, new Vector2(0f, -LastRow),
                    new Vector2(Width, RowHeight)));
            else if (LeaderboardTexts.IsYouBelow(leaderboard))
                AddRow(leaderboard.You, LastRow, true);
        }

        private void AddRow(LeaderboardEntryPayload entry, float top, bool isYou)
        {
            Image row = UiFactory.CreateLongHexagon(
                _content, "Row", Top, new Vector2(0f, -top), new Vector2(Width, RowHeight));
            row.color = isYou ? Theme.OwnRow : Theme.Row;
            var rect = (RectTransform)row.transform;

            AddText(rect, entry.Place + ".", 28f, 72f, TextAlignmentOptions.MidlineLeft);
            AddText(rect, entry.Username, 105f, 315f, TextAlignmentOptions.MidlineLeft);
            AddText(rect, entry.Elo.ToString(), 432f, 100f, TextAlignmentOptions.MidlineRight);
        }

        private static void AddText(
            RectTransform row, string text, float x, float width, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI label = UiFactory.CreateLabel(
                row, text, 32f, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, RowHeight));
            label.alignment = alignment;
            // A name is shown as it is, never read as formatting.
            label.richText = false;
            Fit(label);
        }

        // One line, smaller if it is too long.
        private static void Fit(TextMeshProUGUI label)
        {
            label.textWrappingMode = TextWrappingModes.NoWrap;
            UiFactory.ShrinkToFit(label, 16f);
        }
    }
}
