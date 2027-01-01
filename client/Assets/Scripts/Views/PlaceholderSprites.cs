using UnityEngine;

namespace ChessClient.Views
{
    /// <summary>White shapes generated in code and tinted by each SpriteRenderer.</summary>
    public static class PlaceholderSprites
    {
        private const int DiscResolution = 128;
        private const int HexagonResolution = 256;
        private const int LongHexagonWidth = 640;
        private const int LongHexagonHeight = 140;
        private const int FrameWidth = 128;
        private const int FrameHeight = 192;
        private const float FrameCorner = 44f;
        private const float FrameThickness = 6f;
        // The part at each side that has the corners and is not stretched.
        private static readonly Vector4 FrameBorder = new Vector4(52f, 84f, 52f, 84f);

        private static Sprite _square;
        private static Sprite _disc;
        private static Sprite _ring;
        private static Sprite _hexagon;
        private static Sprite _longHexagon;
        private static Sprite _frame;

        /// <summary>A 1 x 1 unit square.</summary>
        public static Sprite Square
        {
            get
            {
                if (_square == null) _square = CreateSprite(1, (x, y) => 1f);
                return _square;
            }
        }

        /// <summary>A disc with a diameter of 1 unit and a smooth edge.</summary>
        public static Sprite Disc
        {
            get
            {
                if (_disc == null)
                {
                    _disc = CreateSprite(DiscResolution,
                        (x, y) => Mathf.Clamp01(DiscResolution / 2f - DistanceToCenter(x, y)));
                }

                return _disc;
            }
        }

        /// <summary>A ring with an outer diameter of 1 unit.</summary>
        public static Sprite Ring
        {
            get
            {
                if (_ring == null)
                {
                    float outer = DiscResolution / 2f;
                    float inner = outer * 0.84f;
                    _ring = CreateSprite(DiscResolution, (x, y) =>
                    {
                        float distance = DistanceToCenter(x, y);
                        return Mathf.Clamp01(outer - distance) * Mathf.Clamp01(distance - inner);
                    });
                }

                return _ring;
            }
        }

        /// <summary>A hexagon with a corner at the top, 1 unit high, with a smooth edge.</summary>
        public static Sprite Hexagon
        {
            get
            {
                if (_hexagon == null)
                {
                    const float middle = HexagonResolution / 2f;
                    float halfSlope = Mathf.Sqrt(3f) / 2f;
                    _hexagon = CreateSprite(HexagonResolution, (x, y) =>
                    {
                        float dx = Mathf.Abs(x + 0.5f - middle);
                        float dy = Mathf.Abs(y + 0.5f - middle);
                        // How far out the pixel is, towards the nearest side.
                        float distance = Mathf.Max(dx, dx / 2f + dy * halfSlope);
                        return Mathf.Clamp01(middle * halfSlope - distance);
                    });
                }

                return _hexagon;
            }
        }

        /// <summary>
        /// A hexagon stretched to the shape of a button, with a point at each side. Its corners have
        /// the same angles as a normal hexagon. As a sliced image it can be longer without changing them.
        /// </summary>
        public static Sprite LongHexagon
        {
            get
            {
                if (_longHexagon == null)
                {
                    float slope = Mathf.Sqrt(3f) / 2f;
                    // The points at both sides, which are not stretched, with their smooth edge.
                    float point = Mathf.Ceil(LongHexagonHeight / (2f * Mathf.Sqrt(3f))) + 2f;
                    _longHexagon = CreateSprite(LongHexagonWidth, LongHexagonHeight, (x, y) =>
                    {
                        float dx = Mathf.Abs(x + 0.5f - LongHexagonWidth / 2f);
                        float dy = Mathf.Abs(y + 0.5f - LongHexagonHeight / 2f);
                        // How far inside the pixel is, from the long sides and from the slanted ones.
                        float fromLong = LongHexagonHeight / 2f - dy;
                        float fromSlanted = (LongHexagonWidth / 2f - dx) * slope - dy / 2f;
                        return Mathf.Clamp01(Mathf.Min(fromLong, fromSlanted));
                    }, new Vector4(point, 0f, point, 0f));
                }

                return _longHexagon;
            }
        }

        /// <summary>
        /// The outline of a box whose corners are cut with the angles of a hexagon. It is transparent
        /// inside, and as a sliced image it can have any size without changing its corners.
        /// </summary>
        public static Sprite Frame
        {
            get
            {
                if (_frame == null)
                {
                    float slope = Mathf.Sqrt(3f) / 2f;
                    _frame = CreateSprite(FrameWidth, FrameHeight, (x, y) =>
                    {
                        // From the nearest vertical and horizontal sides, and from the cut corner.
                        float fromSide = Mathf.Min(x + 0.5f, FrameWidth - x - 0.5f);
                        float fromEnd = Mathf.Min(y + 0.5f, FrameHeight - y - 0.5f);
                        float fromCorner = (fromSide - FrameCorner) * slope + fromEnd / 2f;
                        float inside = Mathf.Min(fromCorner, Mathf.Min(fromSide, fromEnd));
                        return Mathf.Clamp01(inside) * Mathf.Clamp01(FrameThickness - inside);
                    }, FrameBorder);
                }

                return _frame;
            }
        }

        // Distance in pixels from the middle of a pixel to the middle of a round sprite.
        private static float DistanceToCenter(int x, int y)
        {
            float dx = x + 0.5f - DiscResolution / 2f;
            float dy = y + 0.5f - DiscResolution / 2f;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static Sprite CreateSprite(int resolution, System.Func<int, int, float> alpha) =>
            CreateSprite(resolution, resolution, alpha);

        // The sprite is 1 unit high. It has smaller copies (mipmaps), to be smooth in a small window.
        private static Sprite CreateSprite(
            int width, int height, System.Func<int, int, float> alpha, Vector4 border = default)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp
            };

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha(x, y)));
                }
            }

            texture.Apply();

            return Sprite.Create(
                texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), height, 0,
                SpriteMeshType.FullRect, border);
        }
    }
}
