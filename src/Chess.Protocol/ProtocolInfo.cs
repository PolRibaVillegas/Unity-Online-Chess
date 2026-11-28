namespace Chess.Protocol
{
    /// <summary>
    /// Protocol constants. The client will send the version with "auth" (Phase 4),
    /// and the server will reject old versions (Phase 9).
    /// </summary>
    public static class ProtocolInfo
    {
        public const int Version = 1;
    }
}
