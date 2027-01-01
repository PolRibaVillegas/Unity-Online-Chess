using ChessClient.App;
using ChessClient.Views;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// Builds the simple UI from code, in the colors of <see cref="Theme"/>, so the scenes need no manual wiring.
    /// </summary>
    public static class UiFactory
    {
        private static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

        // PlaceholderSprites.LongHexagon has these proportions.
        private static readonly Vector2 ButtonSize = new Vector2(320f, 70f);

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
            label.font = GameFont.Asset;
            label.text = "";
            label.fontSize = 32f;
            label.color = Theme.Text;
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
            label.font = GameFont.Asset;
            label.text = text;
            label.fontSize = fontSize;
            label.color = Theme.Text;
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
            label.alpha = 0.6f;
        }

        /// <summary>A honey outline with cut corners. What is behind it can be seen.</summary>
        public static Image CreateFrame(
            RectTransform parent, string name, Vector2 anchor, Vector2 position, Vector2 size)
        {
            // Its image has 2 pixels for each unit of the canvas, to be sharp on big screens.
            const float pixelsPerUnit = 2f;
            Image frame = CreatePanel(parent, name, anchor, position, size);
            frame.sprite = PlaceholderSprites.Frame;
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = pixelsPerUnit * 100f / frame.sprite.pixelsPerUnit;
            frame.color = Theme.Button;
            frame.raycastTarget = false;
            return frame;
        }

        /// <summary>A hexagon of any length, with a point at each side, such as a row of a list. It takes no clicks.</summary>
        public static Image CreateLongHexagon(
            RectTransform parent, string name, Vector2 anchor, Vector2 position, Vector2 size)
        {
            Image hexagon = CreatePanel(parent, name, anchor, position, size);
            hexagon.sprite = PlaceholderSprites.LongHexagon;
            hexagon.type = Image.Type.Sliced;
            // The image is as high as the hexagon, so its points keep their angles.
            float pixelsPerUnit = hexagon.sprite.rect.height / size.y;
            hexagon.pixelsPerUnitMultiplier = pixelsPerUnit * 100f / hexagon.sprite.pixelsPerUnit;
            hexagon.raycastTarget = false;
            return hexagon;
        }

        /// <summary>A see-through row of a list that can be clicked. It gets brighter under the mouse.</summary>
        public static Button CreateRowButton(
            RectTransform parent, string name, Vector2 anchor, Vector2 position, Vector2 size, UnityAction onClick)
        {
            Image row = CreateLongHexagon(parent, name, anchor, position, size);
            row.color = Theme.RowPressed;
            row.raycastTarget = true;

            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = row;
            // Not selected by a click: from here, the arrow keys would reach buttons under the panel.
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            // They multiply the color of the image, which is the strongest of the three.
            ColorBlock colors = ColorBlock.defaultColorBlock;
            colors.normalColor = new Color(1f, 1f, 1f, Theme.Row.a / Theme.RowPressed.a);
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.65f);
            colors.pressedColor = Color.white;
            colors.selectedColor = colors.normalColor;
            colors.disabledColor = colors.normalColor;
            button.colors = colors;
            ButtonSounds.Add(button, press: true);
            button.onClick.AddListener(onClick);
            return button;
        }

        /// <summary>Makes the text smaller, down to this size, when it does not fit in its label.</summary>
        public static void ShrinkToFit(TextMeshProUGUI label, float smallest)
        {
            label.fontSizeMax = label.fontSize;
            label.fontSizeMin = smallest;
            label.enableAutoSizing = true;
        }

        // They multiply the color of the button: darker under the mouse, and more when it is pressed.
        private static ColorBlock ButtonColors
        {
            get
            {
                ColorBlock colors = ColorBlock.defaultColorBlock;
                colors.highlightedColor = new Color(0.72f, 0.72f, 0.72f);
                colors.pressedColor = new Color(0.55f, 0.55f, 0.55f);
                // The last button that was clicked looks like the others.
                colors.selectedColor = colors.normalColor;
                return colors;
            }
        }

        /// <summary>A long hexagon with a text, which gets smaller if it does not fit.</summary>
        public static Button CreateButton(
            RectTransform parent, string text, Vector2 anchor, Vector2 position, UnityAction onClick)
        {
            var host = new GameObject(text + " Button", typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)host.transform;
            Place(rect, parent, anchor, position, ButtonSize);

            var button = host.GetComponent<Button>();
            var image = host.GetComponent<Image>();
            image.sprite = PlaceholderSprites.LongHexagon;
            image.color = Theme.Button;
            image.alphaHitTestMinimumThreshold = 0.5f;
            button.targetGraphic = image;
            button.colors = ButtonColors;
            ButtonSounds.Add(button, press: true);
            button.onClick.AddListener(onClick);

            var center = new Vector2(0.5f, 0.5f);
            // The points at both sides are too narrow for text.
            var textSize = new Vector2(ButtonSize.x - 40f, ButtonSize.y);
            TextMeshProUGUI label = CreateLabel(rect, text, 32f, center, Vector2.zero, textSize);
            label.color = Theme.Background;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = true;
            label.fontSizeMin = 20f;
            label.fontSizeMax = 32f;
            return button;
        }

        /// <summary>
        /// Closes the game, from the bottom left corner. The game covers the screen, so there is no
        /// window button for it.
        /// </summary>
        public static void CreateExitButton(RectTransform canvas) =>
            CreateButton(canvas, "Exit game", Vector2.zero, new Vector2(30f, 30f), AppFlow.Quit);

        /// <summary>The width of a hexagon that has a corner at the top.</summary>
        public static float HexagonWidth(float height) => height * Mathf.Sqrt(3f) / 2f;

        /// <summary>
        /// An empty button in the shape of <see cref="PlaceholderSprites.Hexagon"/>. The corners of
        /// its rectangle, which overlap the next cells, do not take clicks.
        /// </summary>
        /// <param name="pressSound">False if what the button does has its own sound.</param>
        public static Button CreateHexagonButton(
            RectTransform parent, string name, Vector2 anchor, Vector2 position, float height, Color color,
            UnityAction onClick, bool pressSound = true)
        {
            Image image = CreatePanel(parent, name + " Button", anchor, position, new Vector2(height, height));
            image.sprite = PlaceholderSprites.Hexagon;
            image.color = color;
            image.alphaHitTestMinimumThreshold = 0.5f;

            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.colors = ButtonColors;
            ButtonSounds.Add(button, pressSound);
            button.onClick.AddListener(onClick);
            return button;
        }

        /// <summary>A single line of text to type in. Position it like a label.</summary>
        public static TMP_InputField CreateInputField(
            RectTransform parent, string name, string hint, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(Image));
            // Inactive until everything is wired, so the field does not start up half built.
            host.SetActive(false);
            host.GetComponent<Image>().color = Theme.Text;
            var rect = (RectTransform)host.transform;
            Place(rect, parent, anchor, position, size);

            var area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            var areaRect = (RectTransform)area.transform;
            Stretch(areaRect, rect, new Vector2(20f, 5f));

            TextMeshProUGUI placeholder = CreateInputText(areaRect, "Placeholder");
            placeholder.text = hint;
            placeholder.color = Theme.Background;
            placeholder.alpha = 0.5f;
            TextMeshProUGUI text = CreateInputText(areaRect, "Text");
            text.color = Theme.Background;

            var field = host.AddComponent<TMP_InputField>();
            field.targetGraphic = host.GetComponent<Image>();
            field.textViewport = areaRect;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.pointSize = text.fontSize;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.customCaretColor = true;
            field.caretColor = Theme.Background;
            field.caretWidth = 2;

            host.SetActive(true);
            return field;
        }

        private static TextMeshProUGUI CreateInputText(RectTransform parent, string name)
        {
            var host = new GameObject(name, typeof(RectTransform));
            Stretch((RectTransform)host.transform, parent, Vector2.zero);

            var label = host.AddComponent<TextMeshProUGUI>();
            label.font = GameFont.Asset;
            label.fontSize = 32f;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.raycastTarget = false;
            return label;
        }

        /// <summary>Puts the object into its parent and makes it fill it, except for the padding.</summary>
        public static void Stretch(RectTransform rect, RectTransform parent, Vector2 padding)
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
