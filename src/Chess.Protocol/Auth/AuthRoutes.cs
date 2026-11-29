namespace Chess.Protocol.Auth
{
    /// <summary>The login endpoints. All of them use POST.</summary>
    public static class AuthRoutes
    {
        public const string RequestCode = "/auth/request";
        public const string Verify = "/auth/verify";
        public const string Logout = "/auth/logout";
    }
}
