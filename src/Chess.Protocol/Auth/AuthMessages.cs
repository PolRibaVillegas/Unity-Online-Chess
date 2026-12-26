using Newtonsoft.Json;

namespace Chess.Protocol.Auth
{
    /// <summary>Body of a request for a login code.</summary>
    public sealed class RequestCodeBody
    {
        [JsonProperty("email", Required = Required.Always)]
        public string Email { get; set; }
    }

    /// <summary>Reply to a request for a code. It is the same whether or not the account exists.</summary>
    public sealed class RequestCodeResult
    {
        [JsonProperty("expiresInSeconds", Required = Required.Always)]
        public int ExpiresInSeconds { get; set; }
    }

    /// <summary>Body of a code check.</summary>
    public sealed class VerifyCodeBody
    {
        [JsonProperty("email", Required = Required.Always)]
        public string Email { get; set; }

        [JsonProperty("code", Required = Required.Always)]
        public string Code { get; set; }

        /// <summary>Only for a new account, after "username_required". Ignored for an existing one.</summary>
        [JsonProperty("username", NullValueHandling = NullValueHandling.Ignore)]
        public string Username { get; set; }
    }

    /// <summary>Reply to a successful code check.</summary>
    public sealed class LoginResult
    {
        /// <summary>The session token. It is a secret: store it, and never log it.</summary>
        [JsonProperty("token", Required = Required.Always)]
        public string Token { get; set; }

        /// <summary>When the session ends, in Unix milliseconds (UTC).</summary>
        [JsonProperty("expiresAt", Required = Required.Always)]
        public long ExpiresAt { get; set; }

        [JsonProperty("username", Required = Required.Always)]
        public string Username { get; set; }

        [JsonProperty("elo", Required = Required.Always)]
        public int Elo { get; set; }
    }

    /// <summary>Body of every failed login request.</summary>
    public sealed class AuthError
    {
        /// <summary>One of <see cref="AuthErrorCodes"/>.</summary>
        [JsonProperty("error", Required = Required.Always)]
        public string Error { get; set; }

        /// <summary>Only with "invalid_code".</summary>
        [JsonProperty("attemptsLeft", NullValueHandling = NullValueHandling.Ignore)]
        public int? AttemptsLeft { get; set; }

        /// <summary>Only with "rate_limited" and "email_failed".</summary>
        [JsonProperty("retryAfterSeconds", NullValueHandling = NullValueHandling.Ignore)]
        public int? RetryAfterSeconds { get; set; }
    }
}
