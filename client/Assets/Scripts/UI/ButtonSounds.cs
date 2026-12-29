using ChessClient.App;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>The sounds of a button: under the mouse and pressed. One that is turned off is silent.</summary>
    public sealed class ButtonSounds : MonoBehaviour, IPointerEnterHandler
    {
        private Button _button;

        /// <param name="press">False for a button whose action has its own sound.</param>
        public static void Add(Button button, bool press)
        {
            button.gameObject.AddComponent<ButtonSounds>()._button = button;
            if (press) button.onClick.AddListener(() => GameSounds.Play(GameSounds.ButtonPress));
        }

        public void OnPointerEnter(PointerEventData pointer)
        {
            if (_button.IsInteractable()) GameSounds.Play(GameSounds.ButtonHover);
        }
    }
}
