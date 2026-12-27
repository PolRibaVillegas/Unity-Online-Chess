using UnityEngine;

namespace ChessClient.Views
{
    /// <summary>White shapes generated in code and tinted by each SpriteRenderer.</summary>
    public static class PlaceholderSprites
    {
        private const int DiscResolution = 128;
        private const int HexagonResolution = 256;

        private static Sprite _square;
        private static Sprite _disc;
        private static Sprite _ring;
        private static Sprite _hexagon;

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

        // Distance in pixels from the middle of a pixel to the middle of a round sprite.
        private static float DistanceToCenter(int x, int y)
        {
            float dx = x + 0.5f - DiscResolution / 2f;
            float dy = y + 0.5f - DiscResolution / 2f;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static Sprite CreateSprite(int resolution, System.Func<int, int, float> alpha)
        {
            var texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp
            };

            for (int y = 0; y < resolution; y++)
            {
                for (int x = 0; x < resolution; x++)
                {
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha(x, y)));
                }
            }

            texture.Apply();

            return Sprite.Create(
                texture, new Rect(0f, 0f, resolution, resolution), new Vector2(0.5f, 0.5f), resolution);
        }
    }
}
