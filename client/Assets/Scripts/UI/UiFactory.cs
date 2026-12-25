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

        /// <summary>The version of the game, small, in the bottom right corner.</summary>
        public static void CreateVersionLabel(RectTransform canvas)
        {
            TextMeshProUGUI label = CreateLabel(
                canvas, "Version " + Application.version, 24f,
                new Vector2(1f, 0f), new Vector2(-20f, 20f), new Vector2(300f, 40f));
            label.alignment = TextAlignmentOptions.MidlineRight;
            label.color = new Color(1f, 1f, 1f, 0.6f);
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

        /// <summary>A single line of text to type in. Position it like a label.</summary>
        public static TMP_InputField CreateInputField(
            RectTransform parent, string name, string hint, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(Image));
            // Inactive until everything is wired, so the field does not start up half built.
            host.SetActive(false);
            var rect = (RectTransform)host.transform;
            Place(rect, parent, anchor, position, size);

            var area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            var areaRect = (RectTransform)area.transform;
            Stretch(areaRect, rect, new Vector2(20f, 5f));

            TextMeshProUGUI placeholder = CreateInputText(areaRect, "Placeholder");
            placeholder.text = hint;
            placeholder.color = new Color(0f, 0f, 0f, 0.4f);
            TextMeshProUGUI text = CreateInputText(areaRect, "Text");
            text.color = Color.black;

            var field = host.AddComponent<TMP_InputField>();
            field.targetGraphic = host.GetComponent<Image>();
            field.textViewport = areaRect;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.pointSize = text.fontSize;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.customCaretColor = true;
            field.caretColor = Color.black;
            field.caretWidth = 2;

            host.SetActive(true);
            return field;
        }

        private static TextMeshProUGUI CreateInputText(RectTransform parent, string name)
        {
            var host = new GameObject(name, typeof(RectTransform));
            Stretch((RectTransform)host.transform, parent, Vector2.zero);

            var label = host.AddComponent<TextMeshProUGUI>();
            label.fontSize = 32f;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.raycastTarget = false;
            return label;
        }

        private static void Stretch(RectTransform rect, RectTransform parent, Vector2 padding)
        {
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = padding;
            rect.offsetMax = -padding;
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
