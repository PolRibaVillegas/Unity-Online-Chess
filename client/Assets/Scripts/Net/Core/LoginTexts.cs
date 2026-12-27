// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using Chess.Protocol.Auth;

namespace ChessClient.Net
{
    /// <summary>What the player is told during login.</summary>
    public static class LoginTexts
    {
        public const string InvalidEmail = "Enter a valid email address.";
        public const string InvalidCodeShape = "The code has 6 digits.";
        public const string InvalidUsername = "Use 3 to 16 characters: letters A-Z, digits and underscore.";
        public const string UsernameTaken = "That username is taken. Choose another one.";
        public const string CodeSent = "A code was sent to your email.";
        public const string NewCodeSent = "A new code was sent. Earlier codes no longer work.";
        public const string CodeAlreadySent = "Use the code that was already sent to this address.";
        public const string CodeExpired = "The code expired. Send a new one.";
        public const string NoActiveCode = "This code can no longer be used. Send a new one.";
        public const string TooManyAttempts = "Too many wrong tries. Send a new code.";
        public const string EmailFailed = "The email could not be sent. Try again in a minute.";
        public const string Unreachable = "Could not reach the server. Check that it is running, then try again.";
        public const string TimedOut = "The server did not answer in time. Try again.";
        public const string Unexpected = "The server sent an unexpected reply. Try again.";

        public static string WrongCode(int? attemptsLeft)
        {
            if (attemptsLeft == null) return "Wrong code.";

            return attemptsLeft == 1 ? "Wrong code. 1 try left." : $"Wrong code. {attemptsLeft} tries left.";
        }

        public static string RateLimited(int? retryAfterSeconds)
        {
            if (retryAfterSeconds == null) return "Too many requests. Try again later.";

            return $"Too many requests. Try again in {Wait(TimeSpan.FromSeconds(retryAfterSeconds.Value))}.";
        }

        /// <summary>A wait, rounded up, such as "42 s", "12 min" or "5 h".</summary>
        public static string Wait(TimeSpan time)
        {
            int seconds = (int)Math.Ceiling(time.TotalSeconds);
            if (seconds <= 60) return $"{seconds} s";
            return seconds <= 3600 ? $"{(seconds + 59) / 60} min" : $"{(seconds + 3599) / 3600} h";
        }

        /// <summary>Time on the countdown, such as "4:00". It shows 0:00 only when nothing is left.</summary>
        public static string Countdown(TimeSpan time)
        {
            int seconds = Math.Max(0, (int)Math.Ceiling(time.TotalSeconds));
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        /// <summary>For a request that did not succeed.</summary>
        public static string Describe(AuthOutcome outcome, AuthError error)
        {
            if (outcome == AuthOutcome.Unreachable) return Unreachable;
            if (outcome == AuthOutcome.TimedOut) return TimedOut;
            if (outcome != AuthOutcome.Refused || error == null) return Unexpected;

            switch (error.Error)
            {
                case AuthErrorCodes.InvalidEmail: return InvalidEmail;
                case AuthErrorCodes.RateLimited: return RateLimited(error.RetryAfterSeconds);
                case AuthErrorCodes.EmailFailed: return EmailFailed;
                case AuthErrorCodes.InvalidCode: return WrongCode(error.AttemptsLeft);
                case AuthErrorCodes.CodeExpired: return CodeExpired;
                case AuthErrorCodes.NoActiveCode: return NoActiveCode;
                case AuthErrorCodes.TooManyAttempts: return TooManyAttempts;
                case AuthErrorCodes.InvalidUsername: return InvalidUsername;
                case AuthErrorCodes.UsernameTaken: return UsernameTaken;
                default: return $"The server refused the request ({error.Error}).";
            }
        }

        /// <summary>Why the player is back on the login screen. Null when the server did not end the login.</summary>
        public static string LoginEnded(DisconnectCause cause)
        {
            switch (cause)
            {
                case DisconnectCause.Replaced:
                    return "You were logged out because your account logged in somewhere else.";
                case DisconnectCause.LoginRejected:
                    return "Your login is no longer valid. Log in again.";
                case DisconnectCause.SessionEnded:
                    return "Your session was logged out.";
                default:
                    return null;
            }
        }
    }
}
