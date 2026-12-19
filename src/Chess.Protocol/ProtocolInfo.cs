namespace Chess.Protocol
{
    /// <summary>
    /// Protocol constants. The client sends the version with "auth", and the server refuses
    /// any version other than its own. Raise it with every change that the other side must know about.
    /// </summary>
    public static class ProtocolInfo
    {
        public const int Version = 5;
    }
}
