namespace Chess.Protocol
{
    /// <summary>The values of the envelope's "type" field.</summary>
    public static class MessageTypes
    {
        // Client to server.
        public const string Auth = "auth";
        public const string Ping = "ping";
        public const string Echo = "echo";

        // Server to client.
        public const string AuthOk = "auth_ok";
        public const string AuthFailed = "auth_failed";
        public const string Pong = "pong";
        public const string EchoReply = "echo_reply";
        public const string Error = "error";
    }
}
