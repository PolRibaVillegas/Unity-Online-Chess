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
    /// The best matches being played now, above the boards of the main menu. It has no background of
    /// its own. While the menu is open, the server is asked again every few seconds.
    /// </summary>
    public sealed class LiveMatchesPanel : MonoBehaviour
    {
        private const float SecondsBetweenRequests = 5f;

        private const float Right = 40f;
        // From the middle of the screen. With five rows, it ends just above the boards.
        private const float TopEdge = 422f;
        // The texts in the middle of the menu reach this far.
        private const float Width = 560f;

        private const float TitleHeight = 64f;
        private const float RowHeight = 52f;
        private const float RowDistance = 60f;
        private const float Height = TitleHeight + 4f * RowDistance + RowHeight;

        private static readonly Vector2 Top = new Vector2(0.5f, 1f);

        private NetworkClient _network;
        private ServerQuery<LiveMatchesPayload> _query;
        private RectTransform _content;
        private float _nextRequest;

        public static void Create(RectTransform canvas) =>
            canvas.gameObject.AddComponent<LiveMatchesPanel>().Build(canvas);

        private void Build(RectTransform canvas)
        {
            var panel = (RectTransform)new GameObject("Live matches", typeof(RectTransform)).transform;
            panel.SetParent(canvas, false);
            panel.anchorMin = panel.anchorMax = new Vector2(1f, 0.5f);
            panel.pivot = new Vector2(1f, 1f);
            panel.anchoredPosition = new Vector2(-Right, TopEdge);
            panel.sizeDelta = new Vector2(Width, Height);

            UiFactory.CreateLabel(
                panel, LiveMatchesTexts.Title, 44f, Top, Vector2.zero, new Vector2(Width, TitleHeight));
            _content = (RectTransform)new GameObject("Content", typeof(RectTransform)).transform;
            UiFactory.Stretch(_content, panel, Vector2.zero);

            // Both outlive this screen, so OnDestroy removes the handlers.
            _network = AppFlow.Instance.Network;
            _query = AppFlow.Instance.LiveMatches;
            _query.Changed += Refresh;
            _network.StateChanged += OnStateChanged;
            Load();
        }

        private void OnDestroy()
        {
            if (_query != null) _query.Changed -= Refresh;
            if (_network != null) _network.StateChanged -= OnStateChanged;
        }

        private void Update()
        {
            if (_network == null || _network.State != ConnectionState.Connected
                || Time.realtimeSinceStartup < _nextRequest)
            {
                return;
            }

            // The rows stay until the answer comes.
            _nextRequest = Time.realtimeSinceStartup + SecondsBetweenRequests;
            _query.Refresh();
        }

        private void OnStateChanged(ConnectionState state)
        {
            if (state == ConnectionState.Connected) Load();
            else Refresh();
        }

        // Drops the rows, which may be from long ago.
        private void Load()
        {
            _nextRequest = Time.realtimeSinceStartup + SecondsBetweenRequests;
            _query.Load();
        }

        private void Refresh()
        {
            // It can already be gone while the game is closing.
            if (_content == null) return;

            foreach (Transform child in _content) Destroy(child.gameObject);

            string message = LiveMatchesTexts.Message(
                AppFlow.Instance.HasLogin, _network.State == ConnectionState.Connected, _query.State, _query.Result);
            if (message != null)
            {
                UiFactory.CreateLabel(
                    _content, message, 32f, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Width, 120f));
                return;
            }

            LiveMatchPayload[] matches = _query.Result.Matches;
            for (int i = 0; i < matches.Length; i++) AddRow(matches[i], TitleHeight + i * RowDistance);
        }

        private void AddRow(LiveMatchPayload match, float top)
        {
            Image row = UiFactory.CreateLongHexagon(
                _content, "Match", Top, new Vector2(0f, -top), new Vector2(Width, RowHeight));
            row.color = Theme.Row;
            var rect = (RectTransform)row.transform;

            AddText(rect, LiveMatchesTexts.Players(match), 28f, 28f, 398f, TextAlignmentOptions.MidlineLeft);
            AddText(rect, LiveMatchesTexts.Move(match), 22f, 432f, 100f, TextAlignmentOptions.MidlineRight);
        }

        private static void AddText(
            RectTransform row, string text, float size, float x, float width, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI label = UiFactory.CreateLabel(
                row, text, size, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, RowHeight));
            label.alignment = alignment;
            // A name is shown as it is, never read as formatting.
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            UiFactory.ShrinkToFit(label, 13f);
            // Two names of the widest letters do not fit at any readable size.
            label.overflowMode = TextOverflowModes.Ellipsis;
        }
    }
}
