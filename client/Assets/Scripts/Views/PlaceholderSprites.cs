using UnityEngine;

namespace ChessClient.Views
{
    /// <summary>White shapes generated in code and tinted by each SpriteRenderer.</summary>
    public static class PlaceholderSprites
    {
        private const int DiscResolution = 128;

        private static Sprite _square;
        private static Sprite _disc;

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
                    float radius = DiscResolution / 2f;
                    _disc = CreateSprite(DiscResolution, (x, y) =>
                    {
                        float dx = x + 0.5f - radius;
                        float dy = y + 0.5f - radius;
                        return Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy));
                    });
                }

                return _disc;
            }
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
