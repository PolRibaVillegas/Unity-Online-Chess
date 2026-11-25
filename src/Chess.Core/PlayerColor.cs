namespace Chess.Core
{
    // Not called "Color" so it never clashes with UnityEngine.Color in client scripts.
    public enum PlayerColor
    {
        White = 0,
        Black = 1
    }

    public static class PlayerColorExtensions
    {
        public static PlayerColor Opponent(this PlayerColor color)
        {
            return color == PlayerColor.White ? PlayerColor.Black : PlayerColor.White;
        }
    }
}
