using ChessClient.Views;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.UI
{
    /// <summary>
    /// A honeycomb that fills the screen behind a menu or the board. It is one mesh, which Unity asks for again
    /// when the window changes its size.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class HiveBackground : MaskableGraphic
    {
        // Canvas units, from the middle of a cell to its corners.
        private const float CellRadius = 93f;
        private const float WallWidth = 9f;

        // Darker than behind the menus, so that the board stands out.
        private const float BoardShade = 0.7f;

        private static readonly Color32[] CellColors =
        {
            new Color32(0x3A, 0x24, 0x16, 0xFF),
            new Color32(0x3A, 0x24, 0x16, 0xFF),
            new Color32(0x40, 0x28, 0x17, 0xFF),
            new Color32(0x4A, 0x2E, 0x18, 0xFF)
        };

        public override Texture mainTexture => PlaceholderSprites.Hexagon.texture;

        /// <summary>Call it before adding anything else to the canvas, so that it stays behind.</summary>
        public static void Create(RectTransform canvas) => Create(canvas, 1f);

        /// <summary>
        /// Puts it behind the sprites that the camera shows. It has its own canvas, because the
        /// usual one is always in front of them.
        /// </summary>
        public static void CreateBehindBoard(Camera camera)
        {
            RectTransform host = UiFactory.CreateCanvas("Background Canvas");
            // The mouse must reach the board, which ignores clicks on any UI.
            host.GetComponent<GraphicRaycaster>().enabled = false;

            var canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 20f;
            canvas.sortingOrder = -100;

            Create(host, BoardShade);
        }

        private static void Create(RectTransform canvas, float shade)
        {
            var tint = new Color(shade, shade, shade);
            RectTransform cover = UiFactory.CreateOverlay(canvas, "Background");
            cover.GetComponent<Image>().color = Theme.Background * tint;

            var host = new GameObject("Hive", typeof(RectTransform));
            UiFactory.Stretch((RectTransform)host.transform, cover, Vector2.zero);
            var hive = host.AddComponent<HiveBackground>();
            hive.raycastTarget = false;
            hive.color = tint;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();

            Rect area = GetPixelAdjustedRect();
            float columnWidth = CellRadius * Mathf.Sqrt(3f);
            float rowHeight = CellRadius * 1.5f;
            // Counted from the middle, so the cells there do not move when the size changes.
            int columns = Mathf.CeilToInt(area.width / 2f / columnWidth) + 1;
            int rows = Mathf.CeilToInt(area.height / 2f / rowHeight) + 1;
            float half = CellRadius - WallWidth / 2f;

            for (int row = -rows; row <= rows; row++)
            {
                float shift = row % 2 == 0 ? 0f : columnWidth / 2f;
                for (int column = -columns; column <= columns; column++)
                {
                    var center = new Vector2(
                        area.center.x + column * columnWidth + shift, area.center.y + row * rowHeight);
                    AddCell(mesh, center, half, color * CellColors[Mix(column, row) % CellColors.Length]);
                }
            }
        }

        // A square with the hexagon image on it.
        private static void AddCell(VertexHelper mesh, Vector2 center, float half, Color32 color)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(center + new Vector2(-half, -half), color, new Vector2(0f, 0f));
            mesh.AddVert(center + new Vector2(-half, half), color, new Vector2(0f, 1f));
            mesh.AddVert(center + new Vector2(half, half), color, new Vector2(1f, 1f));
            mesh.AddVert(center + new Vector2(half, -half), color, new Vector2(1f, 0f));
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }

        // Looks random, but a cell always gets the same color. Never negative.
        private static int Mix(int column, int row)
        {
            unchecked
            {
                uint value = (uint)(column * 73856093) ^ (uint)(row * 19349663);
                value = (value ^ (value >> 13)) * 1274126177u;
                return (int)((value ^ (value >> 16)) & 0x7FFFFFFF);
            }
        }
    }
}
