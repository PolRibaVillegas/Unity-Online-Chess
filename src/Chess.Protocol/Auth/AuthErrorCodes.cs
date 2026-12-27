namespace Chess.Protocol.Auth
{
    /// <summary>Machine-readable values of <see cref="AuthError.Error"/>.</summary>
    public static class AuthErrorCodes
    {
        /// <summary>The request is not the expected JSON, or the code is not 6 digits.</summary>
        public const string InvalidRequest = "invalid_request";

        public const string InvalidEmail = "invalid_email";

        /// <summary>Too many requests. <see cref="AuthError.RetryAfterSeconds"/> says how long to wait.</summary>
        public const string RateLimited = "rate_limited";

        /// <summary>
        /// The code could not be emailed, and any earlier one no longer works.
        /// <see cref="AuthError.RetryAfterSeconds"/> says when another one can be requested.
        /// </summary>
        public const string EmailFailed = "email_failed";

        /// <summary>There is no code to check: none was requested, or it was already used.</summary>
        public const string NoActiveCode = "no_active_code";

        /// <summary>Wrong code. <see cref="AuthError.AttemptsLeft"/> says how many tries remain.</summary>
        public const string InvalidCode = "invalid_code";

        public const string CodeExpired = "code_expired";

        /// <summary>The code was tried wrongly too often. A new one is needed.</summary>
        public const string TooManyAttempts = "too_many_attempts";

        /// <summary>The code is right and the account is new. Send it again with a username.</summary>
        public const string UsernameRequired = "username_required";

        /// <summary>The code stays usable. Send it again with another username.</summary>
        public const string InvalidUsername = "invalid_username";

        /// <summary>The code stays usable. Send it again with another username.</summary>
        public const string UsernameTaken = "username_taken";

        /// <summary>The request needs a session token and has none.</summary>
        public const string Unauthorized = "unauthorized";
    }
}
