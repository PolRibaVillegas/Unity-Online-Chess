namespace Chess.Protocol
{
    /// <summary>
    /// Protocol constants. The client sends the version with "auth".
    /// The server will reject old versions from Phase 9.
    /// </summary>
    public static class ProtocolInfo
    {
        public const int Version = 1;
    }
}
