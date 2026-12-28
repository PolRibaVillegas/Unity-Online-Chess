using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>The options, over any screen. Changes work at once and are saved.</summary>
    public static class OptionsPanel
    {
        public static void Open(RectTransform canvas)
        {
            // Otherwise Enter would press the button under the panel again.
            EventSystem.current.SetSelectedGameObject(null);

            RectTransform overlay = UiFactory.CreateOverlay(canvas, "Options");
            var center = new Vector2(0.5f, 0.5f);

            Image background = UiFactory.CreatePanel(
                overlay, "Background", center, Vector2.zero, new Vector2(640f, 840f));
            background.color = Theme.Background;
            var panel = (RectTransform)background.transform;
            UiFactory.CreateFrame(panel, "Frame", center, Vector2.zero, panel.sizeDelta);

            UiFactory.CreateLabel(panel, "Options", 56f, center, new Vector2(0f, 355f), new Vector2(600f, 80f));

            UiFactory.CreateLabel(panel, "Volume", 40f, center, new Vector2(-130f, 30f), new Vector2(260f, 60f));
            TextMeshProUGUI volume = UiFactory.CreateLabel(
                panel, VolumeSteps.Describe(GameOptions.VolumeCell), 48f, center, new Vector2(-130f, -30f),
                new Vector2(260f, 70f));
            volume.color = Theme.Accent;

            VolumeBoard board = VolumeBoard.Create(panel, new Vector2(120f, 10f), 70f, GameOptions.VolumeCell);
            board.CellChanged += cell =>
            {
                GameOptions.VolumeCell = cell;
                volume.text = VolumeSteps.Describe(cell);
            };

            UiFactory.CreateButton(
                panel, "Close", center, new Vector2(0f, -350f), () => Object.Destroy(overlay.gameObject));
        }
    }
}
