// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Chess.Protocol.Auth;

namespace ChessClient.Net
{
    public enum LoginStep
    {
        Email,
        Code,
        /// <summary>Only for a new account.</summary>
        Username
    }

    /// <summary>
    /// The steps and rules of the login screen, without its looks. Use it from one thread.
    /// The awaits here deliberately return to the caller's context, so that in Unity the state
    /// only changes on the main thread. The server has the final say on every code.
    /// </summary>
    public sealed class LoginFlow
    {
        /// <summary>The server's default wait between two codes for one address.</summary>
        public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

        private readonly AuthClient _client;
        private readonly Func<TimeSpan> _now;
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();

        private string _message = "";

        // About the newest code known to have been sent. _codeEmail is null before the first one.
        private string _codeEmail;
        private TimeSpan _codeExpiresAt;
        private TimeSpan _resendAt;
        private bool _codeDead;
        // Set when a request for a new code failed after the old one ran out, so its error shows.
        private bool _failedSinceExpiry;

        // The accepted code, kept to send again together with a username.
        private string _acceptedCode;

        /// <param name="now">Time that only moves forward. The default is a real stopwatch.</param>
        public LoginFlow(AuthClient client, Func<TimeSpan> now = null)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            if (now == null)
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                now = () => stopwatch.Elapsed;
            }

            _now = now;
        }

        public LoginStep Step { get; private set; } = LoginStep.Email;

        /// <summary>True while a request is waiting for its reply. Other actions are then ignored.</summary>
        public bool Busy { get; private set; }

        /// <summary>The address of the code. Empty before one was sent.</summary>
        public string Email => _codeEmail ?? "";

        /// <summary>What to tell the player. May be empty.</summary>
        public string Message =>
            Step != LoginStep.Email && !Busy && !_codeDead && !_failedSinceExpiry && CodeTimeLeft == TimeSpan.Zero
                ? LoginTexts.CodeExpired
                : _message;

        public TimeSpan CodeTimeLeft => Remaining(_codeExpiresAt);

        public TimeSpan ResendWait => Remaining(_resendAt);

        /// <summary>False once the code ran out of time or the server will no longer take it.</summary>
        public bool CodeUsable => _codeEmail != null && !_codeDead && CodeTimeLeft > TimeSpan.Zero;

        public bool CanResend => !Busy && Step != LoginStep.Email && ResendWait == TimeSpan.Zero;

        public async Task SubmitEmailAsync(string email)
        {
            if (Busy || Step != LoginStep.Email) return;

            email = (email ?? "").Trim();
            if (!AccountRules.IsValidEmail(email))
            {
                _message = LoginTexts.InvalidEmail;
                return;
            }

            // After "Change email" and back, the server would refuse another code for a while.
            if (CodeUsable && ResendWait > TimeSpan.Zero
                && string.Equals(email, _codeEmail, StringComparison.OrdinalIgnoreCase))
            {
                Step = LoginStep.Code;
                _message = LoginTexts.CodeAlreadySent;
                return;
            }

            await SendCodeAsync(email, LoginTexts.CodeSent);
        }

        public async Task ResendAsync()
        {
            if (!CanResend) return;

            await SendCodeAsync(_codeEmail, LoginTexts.NewCodeSent);
        }

        public void ChangeEmail()
        {
            if (Busy || Step == LoginStep.Email) return;

            Step = LoginStep.Email;
            _acceptedCode = null;
            _message = "";
        }

        /// <summary>Returns the login when this code completes it, and otherwise null.</summary>
        public async Task<LoginResult> SubmitCodeAsync(string code)
        {
            if (Busy || Step != LoginStep.Code || !CodeUsable) return null;

            code = (code ?? "").Trim();
            if (!AccountRules.IsValidCode(code))
            {
                _message = LoginTexts.InvalidCodeShape;
                return null;
            }

            return await VerifyAsync(code, null);
        }

        /// <summary>Returns the login when the account was created, and otherwise null.</summary>
        public async Task<LoginResult> SubmitUsernameAsync(string username)
        {
            if (Busy || Step != LoginStep.Username || !CodeUsable) return null;

            username = (username ?? "").Trim();
            if (!AccountRules.IsValidUsername(username))
            {
                _message = LoginTexts.InvalidUsername;
                return null;
            }

            return await VerifyAsync(_acceptedCode, username);
        }

        /// <summary>Ends the flow, for example when its screen closes. Later replies are ignored.</summary>
        public void Cancel() => _cancel.Cancel();

        private async Task SendCodeAsync(string email, string sentMessage)
        {
            if (_cancel.IsCancellationRequested) return;

            Busy = true;
            _message = "Sending...";
            AuthReply<RequestCodeResult> reply;
            try
            {
                reply = await _client.RequestCodeAsync(email, _cancel.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                Busy = false;
            }

            if (_cancel.IsCancellationRequested) return;

            if (reply.Outcome != AuthOutcome.Success)
            {
                _message = LoginTexts.Describe(reply.Outcome, reply.Error);
                _failedSinceExpiry = CodeTimeLeft == TimeSpan.Zero;

                // The server had already replaced the earlier code for this address.
                if (reply.Error?.Error == AuthErrorCodes.EmailFailed
                    && string.Equals(email, _codeEmail, StringComparison.OrdinalIgnoreCase))
                {
                    _codeDead = true;
                }

                // A refused resend also says how long the button has to wait.
                if (Step != LoginStep.Email && reply.Error?.RetryAfterSeconds != null)
                {
                    _resendAt = _now() + TimeSpan.FromSeconds(reply.Error.RetryAfterSeconds.Value);
                }

                return;
            }

            _codeEmail = email;
            _codeExpiresAt = _now() + TimeSpan.FromSeconds(reply.Value.ExpiresInSeconds);
            _resendAt = _now() + ResendCooldown;
            _codeDead = false;
            _failedSinceExpiry = false;
            _acceptedCode = null;
            Step = LoginStep.Code;
            _message = sentMessage;
        }

        private async Task<LoginResult> VerifyAsync(string code, string username)
        {
            if (_cancel.IsCancellationRequested) return null;

            Busy = true;
            _message = "Checking...";
            AuthReply<LoginResult> reply;
            try
            {
                reply = await _client.VerifyAsync(_codeEmail, code, username, _cancel.Token);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            finally
            {
                Busy = false;
            }

            if (_cancel.IsCancellationRequested) return null;

            if (reply.Outcome == AuthOutcome.Success)
            {
                _codeDead = true;
                _message = "Logged in.";
                return reply.Value;
            }

            _message = LoginTexts.Describe(reply.Outcome, reply.Error);
            switch (reply.Error?.Error)
            {
                case AuthErrorCodes.UsernameRequired:
                    _acceptedCode = code;
                    Step = LoginStep.Username;
                    _message = "Choose a username for your new account.";
                    break;

                case AuthErrorCodes.CodeExpired:
                case AuthErrorCodes.NoActiveCode:
                case AuthErrorCodes.TooManyAttempts:
                    _codeDead = true;
                    ReturnToCode();
                    break;

                // For the username step: the code accepted before is no longer the right one.
                case AuthErrorCodes.InvalidCode:
                    ReturnToCode();
                    break;
            }

            return null;
        }

        private void ReturnToCode()
        {
            Step = LoginStep.Code;
            _acceptedCode = null;
        }

        private TimeSpan Remaining(TimeSpan until)
        {
            TimeSpan left = until - _now();
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }
}
