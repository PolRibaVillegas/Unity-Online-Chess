using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// Builds the simple placeholder UI from code, so the scenes need no manual wiring.
    /// </summary>
    public static class UiFactory
    {
        private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

        public static RectTransform CreateCanvas(string name)
        {
            EnsureEventSystem();

            var host = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            host.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = host.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            scaler.matchWidthOrHeight = 0.5f;

            return (RectTransform)host.transform;
        }

        /// <summary>A dimmed layer over the whole screen. It blocks clicks on everything below.</summary>
        public static RectTransform CreateOverlay(RectTransform parent, string name)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)host.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            host.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
            return rect;
        }

        /// <summary>A plain rectangle, placed like a label.</summary>
        public static Image CreatePanel(
            RectTransform parent, string name, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(Image));
            Place((RectTransform)host.transform, parent, anchor, position, size);
            return host.GetComponent<Image>();
        }

        /// <summary>
        /// A vertically scrolling text area. The caller places the returned object;
        /// the text grows downwards as lines are added.
        /// </summary>
        public static ScrollRect CreateScrollingText(RectTransform parent, string name, out TextMeshProUGUI label)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            var viewport = (RectTransform)host.transform;
            viewport.SetParent(parent, false);
            // The image also receives the mouse wheel.
            host.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.25f);

            var content = new GameObject("Text", typeof(RectTransform));
            var contentRect = (RectTransform)content.transform;
            contentRect.SetParent(viewport, false);
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.offsetMin = Vector2.zero;
            contentRect.offsetMax = Vector2.zero;

            label = content.AddComponent<TextMeshProUGUI>();
            label.text = "";
            label.fontSize = 32f;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.margin = new Vector4(20f, 10f, 20f, 10f);
            label.raycastTarget = false;
            content.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = host.GetComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = contentRect;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            return scroll;
        }

        /// <summary>Position is measured from the anchor, which is also used as the pivot.</summary>
        public static TextMeshProUGUI CreateLabel(
            RectTransform parent, string text, float fontSize, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var host = new GameObject("Label", typeof(RectTransform));
            Place((RectTransform)host.transform, parent, anchor, position, size);

            var label = host.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = fontSize;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }

        public static Button CreateButton(
            RectTransform parent, string text, Vector2 anchor, Vector2 position, UnityAction onClick)
        {
            var size = new Vector2(320f, 70f);
            var host = new GameObject(text + " Button", typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)host.transform;
            Place(rect, parent, anchor, position, size);

            var button = host.GetComponent<Button>();
            button.targetGraphic = host.GetComponent<Image>();
            button.onClick.AddListener(onClick);

            var center = new Vector2(0.5f, 0.5f);
            CreateLabel(rect, text, 32f, center, Vector2.zero, size).color = Color.black;
            return button;
        }

        private static void Place(
            RectTransform rect, RectTransform parent, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        // The project uses only the new Input System, so the UI needs its input module.
        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;

            var host = new GameObject("EventSystem", typeof(EventSystem));
            host.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }
    }
}
