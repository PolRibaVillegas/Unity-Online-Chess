// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Chess.Protocol;
using Chess.Protocol.Auth;

namespace ChessClient.Net
{
    /// <summary>How a login request ended.</summary>
    public enum AuthOutcome
    {
        Success,
        /// <summary>The server answered with an error. <see cref="AuthReply{T}.Error"/> says which.</summary>
        Refused,
        Unreachable,
        TimedOut,
        /// <summary>The server answered with something this client does not understand.</summary>
        BadReply
    }

    public sealed class AuthReply<T> where T : class
    {
        private AuthReply(AuthOutcome outcome, T value, AuthError error)
        {
            Outcome = outcome;
            Value = value;
            Error = error;
        }

        public AuthOutcome Outcome { get; }

        /// <summary>Set on success.</summary>
        public T Value { get; }

        /// <summary>Set when refused.</summary>
        public AuthError Error { get; }

        public static AuthReply<T> Success(T value) => new AuthReply<T>(AuthOutcome.Success, value, null);

        public static AuthReply<T> Refused(AuthError error) => new AuthReply<T>(AuthOutcome.Refused, null, error);

        public static AuthReply<T> Failed(AuthOutcome outcome) => new AuthReply<T>(outcome, null, null);
    }

    /// <summary>
    /// The login requests over HTTP. A request is sent once and never retried here. Network
    /// problems are returned as outcomes; only the caller's own cancellation throws.
    /// </summary>
    public sealed class AuthClient : IDisposable
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

        private readonly HttpClient _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        private readonly Uri _server;
        private readonly TimeSpan _timeout;

        public AuthClient(Uri server, TimeSpan? timeout = null)
        {
            _server = server ?? throw new ArgumentNullException(nameof(server));
            _timeout = timeout ?? DefaultTimeout;
        }

        public Task<AuthReply<RequestCodeResult>> RequestCodeAsync(
            string email, CancellationToken cancellationToken) =>
            PostAsync<RequestCodeResult>(
                AuthRoutes.RequestCode, new RequestCodeBody { Email = email }, cancellationToken);

        /// <param name="username">Null, except after "username_required".</param>
        public Task<AuthReply<LoginResult>> VerifyAsync(
            string email, string code, string username, CancellationToken cancellationToken) =>
            PostAsync<LoginResult>(
                AuthRoutes.Verify,
                new VerifyCodeBody { Email = email, Code = code, Username = username },
                cancellationToken);

        /// <summary>
        /// Ends this session on the server. Returns false when the server did not confirm it.
        /// </summary>
        public async Task<bool> LogoutAsync(string token, CancellationToken cancellationToken)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                limit.CancelAfter(_timeout);
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_server, AuthRoutes.Logout)))
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        using (HttpResponseMessage response = await _http
                            .SendAsync(request, limit.Token).ConfigureAwait(false))
                        {
                            return response.IsSuccessStatusCode;
                        }
                    }
                }
                catch (Exception)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return false;
                }
            }
        }

        public void Dispose() => _http.Dispose();

        private async Task<AuthReply<T>> PostAsync<T>(
            string route, object body, CancellationToken cancellationToken) where T : class
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                limit.CancelAfter(_timeout);
                try
                {
                    using (var content = new StringContent(
                        ProtocolCodec.EncodeBody(body), Encoding.UTF8, "application/json"))
                    using (HttpResponseMessage response = await _http
                        .PostAsync(new Uri(_server, route), content, limit.Token).ConfigureAwait(false))
                    {
                        string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return Read<T>(response.IsSuccessStatusCode, text);
                    }
                }
                // Broad, because runtimes report network failures and cancellation with different types.
                catch (Exception)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    return AuthReply<T>.Failed(
                        limit.IsCancellationRequested ? AuthOutcome.TimedOut : AuthOutcome.Unreachable);
                }
            }
        }

        private static AuthReply<T> Read<T>(bool succeeded, string text) where T : class
        {
            if (succeeded)
            {
                return ProtocolCodec.TryDecodeBody(text, out T value)
                    ? AuthReply<T>.Success(value)
                    : AuthReply<T>.Failed(AuthOutcome.BadReply);
            }

            return ProtocolCodec.TryDecodeBody(text, out AuthError error)
                ? AuthReply<T>.Refused(error)
                : AuthReply<T>.Failed(AuthOutcome.BadReply);
        }
    }
}
