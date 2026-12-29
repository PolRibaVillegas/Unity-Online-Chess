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
    /// <summary>
    /// The player's finished matches, over the whole main menu. A click on one opens its replay.
    /// The list is loaded each time it opens and when the connection returns.
    /// </summary>
    public sealed class MyGamesPanel : MonoBehaviour
    {
        private const float Width = 1200f;
        private const float RowHeight = 60f;
        private const float RowDistance = 70f;

        private static readonly Vector2 Center = new Vector2(0.5f, 0.5f);

        private NetworkClient _network;
        private ServerQuery<MyGamesPayload> _games;
        private ServerQuery<SavedMatchPayload> _match;
        private RectTransform _content;
        private TextMeshProUGUI _message;
        private TextMeshProUGUI _notice;

        // Whether this panel asked for a match. The reply to a panel that was closed is not for this one.
        private bool _opening;

        public static void Open(RectTransform canvas)
        {
            // Otherwise Enter would press the button under the panel again.
            EventSystem.current.SetSelectedGameObject(null);

            RectTransform overlay = UiFactory.CreateOverlay(canvas, "My games");
            overlay.gameObject.AddComponent<MyGamesPanel>().Build(overlay);
        }

        private void Build(RectTransform overlay)
        {
            HiveBackground.Create(overlay);
            var top = new Vector2(0.5f, 1f);
            var bottom = new Vector2(0.5f, 0f);
            UiFactory.CreateLabel(
                overlay, MyGamesTexts.Title, 56f, top, new Vector2(0f, -30f), new Vector2(Width, 80f));
            _content = CreateList(overlay);
            _message = UiFactory.CreateLabel(overlay, "", 36f, Center, Vector2.zero, new Vector2(Width, 100f));
            _notice = UiFactory.CreateLabel(
                overlay, "", 30f, bottom, new Vector2(0f, 115f), new Vector2(Width, 45f));
            Button close = UiFactory.CreateButton(
                overlay, "Close", bottom, new Vector2(0f, 35f), () => Destroy(overlay.gameObject));
            close.navigation = new Navigation { mode = Navigation.Mode.None };

            // These outlive this panel, so OnDestroy removes the handlers.
            _network = AppFlow.Instance.Network;
            _games = AppFlow.Instance.MyGames;
            _match = AppFlow.Instance.SavedMatch;
            _games.Changed += Refresh;
            _match.Changed += OnMatchChanged;
            _network.StateChanged += OnStateChanged;
            _games.Load();
        }

        private void OnDestroy()
        {
            if (_games != null) _games.Changed -= Refresh;
            if (_match != null) _match.Changed -= OnMatchChanged;
            if (_network != null) _network.StateChanged -= OnStateChanged;
        }

        // Fills the height between the title and the notice. It scrolls with the wheel and by dragging.
        private static RectTransform CreateList(RectTransform overlay)
        {
            var host = new GameObject("List", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            var viewport = (RectTransform)host.transform;
            viewport.SetParent(overlay, false);
            viewport.anchorMin = new Vector2(0.5f, 0f);
            viewport.anchorMax = new Vector2(0.5f, 1f);
            viewport.offsetMin = new Vector2(-Width / 2f, 175f);
            viewport.offsetMax = new Vector2(Width / 2f, -130f);
            // It cannot be seen, but it receives the wheel between the rows.
            host.GetComponent<Image>().color = Color.clear;

            var content = (RectTransform)new GameObject("Rows", typeof(RectTransform)).transform;
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            var scroll = host.GetComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            return content;
        }

        private void OnStateChanged(ConnectionState state)
        {
            if (state == ConnectionState.Connected) _games.Load();
            else Refresh();
        }

        private void Refresh()
        {
            // It can already be gone while the game is closing.
            if (_content == null) return;

            foreach (Transform child in _content) Destroy(child.gameObject);

            string message = MyGamesTexts.Message(
                _network.State == ConnectionState.Connected, _games.State, _games.Result);
            _message.text = message ?? "";
            SavedMatchSummaryPayload[] games =
                message == null ? _games.Result.Games : new SavedMatchSummaryPayload[0];

            _content.sizeDelta = new Vector2(0f, games.Length * RowDistance);
            for (int i = 0; i < games.Length; i++) AddRow(games[i], -i * RowDistance);
        }

        private void AddRow(SavedMatchSummaryPayload game, float y)
        {
            Button row = UiFactory.CreateRowButton(
                _content, "Game", new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(Width, RowHeight),
                () => OpenGame(game));
            var rect = (RectTransform)row.transform;

            TextMeshProUGUI result = AddText(rect, MyGamesTexts.Result(game), 35f, 110f, TextAlignmentOptions.MidlineLeft);
            if (MyGamesTexts.IsWon(game)) result.color = Theme.Accent;
            AddText(rect, MyGamesTexts.Color(game), 155f, 120f, TextAlignmentOptions.MidlineLeft);
            AddText(rect, MyGamesTexts.Opponent(game), 285f, 520f, TextAlignmentOptions.MidlineLeft);
            AddText(rect, MyGamesTexts.EloChange(game), 815f, 110f, TextAlignmentOptions.MidlineRight);
            AddText(rect, MyGamesTexts.Date(game), 945f, 220f, TextAlignmentOptions.MidlineRight);
        }

        private static TextMeshProUGUI AddText(
            RectTransform row, string text, float x, float width, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI label = UiFactory.CreateLabel(
                row, text, 32f, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, RowHeight));
            label.alignment = alignment;
            // A name is shown as it is, never read as formatting.
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            UiFactory.ShrinkToFit(label, 16f);
            return label;
        }

        private void OpenGame(SavedMatchSummaryPayload game)
        {
            _opening = true;
            _match.Load(new SavedMatchRequestPayload { MatchId = game.MatchId });
        }

        private void OnMatchChanged()
        {
            if (!_opening || _notice == null) return;

            if (_match.State != QueryState.Loaded)
            {
                _notice.text = _match.State == QueryState.Loading ? MyGamesTexts.Opening : MyGamesTexts.OpenFailed;
                return;
            }

            SavedGame game = SavedGame.Create(_match.Result);
            // A match that the server has just given back goes first.
            if (game != null && AppFlow.Instance.Matchmaking.State == MatchmakingState.Idle)
                AppFlow.Instance.GoToSavedGame(game, fromList: true);
            else
                _notice.text = MyGamesTexts.OpenFailed;
        }
    }
}
