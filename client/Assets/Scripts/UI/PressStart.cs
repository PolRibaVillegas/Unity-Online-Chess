using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// Tells when the mouse goes down on a button, before the click. For a button whose meaning can
    /// change while it is held down.
    /// </summary>
    public sealed class PressStart : MonoBehaviour, IPointerDownHandler
    {
        private Action _pressed;

        public static void Add(Button button, Action pressed) =>
            button.gameObject.AddComponent<PressStart>()._pressed = pressed;

        public void OnPointerDown(PointerEventData pointer) => _pressed();
    }
}
