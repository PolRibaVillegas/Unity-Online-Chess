// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

namespace ChessClient.Net
{
    /// <summary>Says once that a clock is running out.</summary>
    public sealed class LowTimeAlarm
    {
        public const double Seconds = 30;

        private bool _hadTime;
        private bool _rang;

        /// <summary>
        /// Call it all the time with what is left. True only once, when the limit is reached. Never for
        /// a clock that starts below it.
        /// </summary>
        public bool Rings(double secondsLeft)
        {
            if (secondsLeft > Seconds)
            {
                _hadTime = true;
                return false;
            }

            if (!_hadTime || _rang) return false;

            _rang = true;
            return true;
        }
    }
}
