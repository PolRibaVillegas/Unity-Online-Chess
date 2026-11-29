using ChessClient.App;
using ChessClient.UI;
using UnityEngine;

namespace ChessClient.Screens
{
    /// <summary>Stub. Phase 4 replaces it with the email code login.</summary>
    public sealed class LoginScreen : MonoBehaviour
    {
        private void Start()
        {
            RectTransform canvas = UiFactory.CreateCanvas("Canvas");
            var center = new Vector2(0.5f, 0.5f);

            UiFactory.CreateLabel(canvas, "Login (stub)", 64f, center, new Vector2(0f, 150f), new Vector2(900f, 100f));
            UiFactory.CreateButton(canvas, "Continue as guest", center, Vector2.zero,
                () => AppFlow.Instance.LogIn(new PlayerSession("Guest", PlayerSession.StartingElo)));
            ConnectionPanel.Create(canvas);
        }
    }
}
