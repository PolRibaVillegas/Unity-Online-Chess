using ChessClient.UI;
using UnityEngine;

namespace ChessClient.Screens
{
    /// <summary>
    /// Covers the whole game when the server refused its version. Nothing online can work then,
    /// so the only button closes the game.
    /// </summary>
    public static class VersionScreen
    {
        /// <summary>Shows the message over any scene. It stays when the scene changes.</summary>
        public static void Show(string message)
        {
            RectTransform canvas = UiFactory.CreateCanvas("Version Canvas");
            Object.DontDestroyOnLoad(canvas.gameObject);
            // Above the canvas of every scene, also for clicks.
            canvas.GetComponent<Canvas>().sortingOrder = 100;

            RectTransform cover = UiFactory.CreateOverlay(canvas, "Cover");
            cover.GetComponent<UnityEngine.UI.Image>().color = new Color(0.08f, 0.08f, 0.1f, 1f);

            var center = new Vector2(0.5f, 0.5f);
            UiFactory.CreateLabel(cover, message, 44f, center, new Vector2(0f, 80f), new Vector2(1500f, 200f));
            UiFactory.CreateButton(cover, "Quit", center, new Vector2(0f, -80f), Quit);
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
