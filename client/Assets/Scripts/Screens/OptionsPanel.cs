using Chess.Core;
using ChessClient.App;
using ChessClient.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>The settings, over any screen. Changes work at once and are saved.</summary>
    public static class OptionsPanel
    {
        private const float ColumnDistance = 260f;

        public static void Open(RectTransform canvas)
        {
            // Otherwise Enter would press the button under the panel again.
            EventSystem.current.SetSelectedGameObject(null);

            RectTransform overlay = UiFactory.CreateOverlay(canvas, "Settings");
            var center = new Vector2(0.5f, 0.5f);

            Image background = UiFactory.CreatePanel(
                overlay, "Background", center, Vector2.zero, new Vector2(900f, 880f));
            background.color = Theme.Background;
            var panel = (RectTransform)background.transform;
            UiFactory.CreateFrame(panel, "Frame", center, Vector2.zero, panel.sizeDelta);

            UiFactory.CreateLabel(panel, "Settings", 56f, center, new Vector2(0f, 370f), new Vector2(600f, 80f));

            AddVolume(panel, "General", -ColumnDistance, VolumeKind.General, PlayerColor.White);
            AddVolume(panel, "Sound effects", 0f, VolumeKind.Effects, PlayerColor.Black);
            AddVolume(panel, "Music", ColumnDistance, VolumeKind.Music, PlayerColor.White);

            UiFactory.CreateButton(
                panel, "Close", center, new Vector2(0f, -375f), () => Object.Destroy(overlay.gameObject));
        }

        private static void AddVolume(RectTransform panel, string name, float x, VolumeKind kind, PlayerColor pawn)
        {
            UiFactory.CreateLabel(
                panel, name, 34f, new Vector2(0.5f, 0.5f), new Vector2(x, 285f), new Vector2(ColumnDistance, 50f));
            VolumeBoard board = VolumeBoard.Create(
                panel, new Vector2(x, -35f), 70f, pawn, GameOptions.VolumeCell(kind));
            board.CellChanged += cell =>
            {
                GameOptions.SetVolumeCell(kind, cell);
                // A sample, of the kind of sound that changed. There is no music yet.
                if (kind != VolumeKind.Music) GameSounds.OfPlainMove()();
            };
        }
    }
}
