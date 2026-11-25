namespace Chess.Protocol
{
    /// <summary>
    /// Protocol constants. The message DTOs arrive in Phase 3.
    /// The protocol version is checked on connect (Phase 9).
    /// </summary>
    public static class ProtocolInfo
    {
        public const int Version = 1;
    }
}
