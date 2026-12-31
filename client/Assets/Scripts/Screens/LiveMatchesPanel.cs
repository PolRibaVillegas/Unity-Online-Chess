using System.Collections.Generic;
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
    /// its own. While the menu is open, the server is asked again every few seconds. A click on a match
    /// opens it to watch it, except during a search.
    /// </summary>
    public sealed class LiveMatchesPanel : MonoBehaviour
    {
        private const float SecondsBetweenRequests = 5f;
        // The server's list can be a second old.
        private const float SecondsAfterRefusal = 1.2f;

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
        private MatchmakingClient _matchmaking;
        private WatchedGame _watched;
        private RectTransform _panel;
        private TextMeshProUGUI _message;
        // They stay when the list is refreshed, so that a click is not lost.
        private readonly List<Row> _rows = new List<Row>();
        private float _nextRequest;

        private sealed class Row
        {
            public Button Button;
            public TextMeshProUGUI Players;
            public TextMeshProUGUI Move;
            public string MatchId;
            // The match of the row when the mouse went down on it. The list can be refreshed before the click.
            public string PressedId;
        }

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
            _message = UiFactory.CreateLabel(
                panel, "", 32f, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Width, 120f));
            _panel = panel;

            // These outlive this screen, so OnDestroy removes the handlers.
            _network = AppFlow.Instance.Network;
            _query = AppFlow.Instance.LiveMatches;
            _query.Changed += Refresh;
            _network.StateChanged += OnStateChanged;
            _matchmaking = AppFlow.Instance.Matchmaking;
            _matchmaking.Changed += Refresh;
            _watched = AppFlow.Instance.Watched;
            _watched.Changed += Refresh;
            _watched.Refused += OnRefused;
            Load();
        }

        private void OnDestroy()
        {
            if (_query != null) _query.Changed -= Refresh;
            if (_network != null) _network.StateChanged -= OnStateChanged;
            if (_matchmaking != null) _matchmaking.Changed -= Refresh;
            if (_watched == null) return;

            _watched.Changed -= Refresh;
            _watched.Refused -= OnRefused;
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

        // The match is probably over, so the list is old.
        private void OnRefused(string code) => _nextRequest = Time.realtimeSinceStartup + SecondsAfterRefusal;

        // Drops the rows, which may be from long ago.
        private void Load()
        {
            _nextRequest = Time.realtimeSinceStartup + SecondsBetweenRequests;
            _query.Load();
        }

        private void Refresh()
        {
            // It can already be gone while the game is closing.
            if (_message == null) return;

            string message = LiveMatchesTexts.Message(
                AppFlow.Instance.HasLogin, _network.State == ConnectionState.Connected, _query.State, _query.Result);
            _message.text = message ?? "";

            int count = message == null ? _query.Result.Matches.Length : 0;
            bool canWatch = _matchmaking.State == MatchmakingState.Idle && !_matchmaking.IsBusy
                && _watched.Phase == WatchPhase.None;
            while (_rows.Count < count) _rows.Add(CreateRow(TitleHeight + _rows.Count * RowDistance));
            for (int i = 0; i < _rows.Count; i++)
            {
                Row row = _rows[i];
                row.Button.gameObject.SetActive(i < count);
                row.Button.interactable = canWatch;
                if (i >= count) continue;

                LiveMatchPayload match = _query.Result.Matches[i];
                row.MatchId = match.MatchId;
                row.Players.text = LiveMatchesTexts.Players(match);
                row.Move.text = LiveMatchesTexts.Move(match);
            }
        }

        private Row CreateRow(float top)
        {
            var row = new Row();
            row.Button = UiFactory.CreateRowButton(
                _panel, "Match", Top, new Vector2(0f, -top), new Vector2(Width, RowHeight),
                () => _watched.Watch(row.PressedId ?? row.MatchId));
            PressStart.Add(row.Button, () => row.PressedId = row.MatchId);
            var rect = (RectTransform)row.Button.transform;
            row.Players = AddText(rect, 28f, 28f, 398f, TextAlignmentOptions.MidlineLeft);
            row.Move = AddText(rect, 22f, 432f, 100f, TextAlignmentOptions.MidlineRight);
            return row;
        }

        private static TextMeshProUGUI AddText(
            RectTransform row, float size, float x, float width, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI label = UiFactory.CreateLabel(
                row, "", size, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, RowHeight));
            label.alignment = alignment;
            // A name is shown as it is, never read as formatting.
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            UiFactory.ShrinkToFit(label, 13f);
            // Two names of the widest letters do not fit at any readable size.
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }
    }
}
