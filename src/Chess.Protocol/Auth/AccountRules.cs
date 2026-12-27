namespace Chess.Protocol.Auth
{
    /// <summary>What a username, email and login code may look like. The server has the final say.</summary>
    public static class AccountRules
    {
        public const int MinUsernameLength = 3;
        public const int MaxUsernameLength = 16;
        public const int MaxEmailLength = 254;
        public const int MaxEmailLocalPartLength = 64;
        public const int CodeLength = 6;

        /// <summary>3 to 16 characters: A-Z, a-z, 0-9 and underscore.</summary>
        public static bool IsValidUsername(string username)
        {
            if (username == null || username.Length < MinUsernameLength || username.Length > MaxUsernameLength)
                return false;

            foreach (char c in username)
            {
                bool allowed = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || IsDigit(c) || c == '_';
                if (!allowed) return false;
            }

            return true;
        }

        /// <summary>
        /// A basic shape check; only receiving the code proves that an address exists.
        /// Pass the address without outer spaces. Only ASCII addresses are accepted.
        /// </summary>
        public static bool IsValidEmail(string email)
        {
            if (email == null || email.Length > MaxEmailLength) return false;

            foreach (char c in email)
            {
                // Printable ASCII without spaces, and nothing with a special meaning in a mail header:
                // "me(1)@example.com" is delivered to me@example.com, but would count as another address.
                if (c <= ' ' || c > '~' || ",;:<>()[]\\\"".IndexOf(c) >= 0) return false;
            }

            int at = email.IndexOf('@');
            if (at < 1 || at > MaxEmailLocalPartLength || at != email.LastIndexOf('@')) return false;

            string domain = email.Substring(at + 1);
            return domain.IndexOf('.') >= 0
                && !domain.StartsWith(".")
                && !domain.EndsWith(".")
                && !domain.Contains("..");
        }

        public static bool IsValidCode(string code)
        {
            if (code == null || code.Length != CodeLength) return false;

            foreach (char c in code)
            {
                if (!IsDigit(c)) return false;
            }

            return true;
        }

        // char.IsDigit would also accept digits from other scripts.
        private static bool IsDigit(char c) => c >= '0' && c <= '9';
    }
}
