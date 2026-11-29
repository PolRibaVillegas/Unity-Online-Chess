using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Chess.Server.Data;

/// <summary>
/// Stores times as UTC Unix milliseconds, so the database can compare and sort them.
/// Values come back with a zero offset, and anything finer than a millisecond is lost.
/// </summary>
internal sealed class UnixMillisecondsConverter : ValueConverter<DateTimeOffset, long>
{
    public UnixMillisecondsConverter()
        : base(
            time => time.ToUnixTimeMilliseconds(),
            milliseconds => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds))
    {
    }
}
