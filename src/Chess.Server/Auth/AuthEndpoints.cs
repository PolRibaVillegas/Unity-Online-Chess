using System.Globalization;
using System.Text;
using Chess.Protocol;
using Chess.Protocol.Auth;
using Chess.Server.Data;
using Chess.Server.Networking;
using Microsoft.Extensions.Options;

namespace Chess.Server.Auth;

/// <summary>The HTTP side of login: reading requests, rate limits and status codes.</summary>
public static class AuthEndpoints
{
    // The key of the limit for the whole server.
    private const string AllCodes = "code-all";

    private const int MaxBodyBytes = 4 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost(AuthRoutes.RequestCode, RequestCodeAsync);
        routes.MapPost(AuthRoutes.Verify, VerifyAsync);
        routes.MapPost(AuthRoutes.Logout, LogoutAsync);
    }

    private static async Task<IResult> RequestCodeAsync(
        HttpContext context, AuthService auth, RequestLimiter limiter, IOptions<AuthOptions> options,
        ILogger<AuthService> logger)
    {
        RequestCodeBody? body = await ReadBodyAsync<RequestCodeBody>(context.Request);
        if (body == null)
        {
            return Error(AuthErrorCodes.InvalidRequest);
        }

        string email = AccountNormalizer.Email(body.Email);
        if (!AccountRules.IsValidEmail(email))
        {
            return Error(AuthErrorCodes.InvalidEmail);
        }

        AuthOptions limits = options.Value;
        TimeSpan hour = TimeSpan.FromHours(1);
        if (!limiter.TryAcquire(
                out TimeSpan retryAfter,
                out string? refusedBy,
                new RequestLimit(AllCodes, limits.MaxCodeRequestsPerDay, TimeSpan.FromDays(1)),
                new RequestLimit("code-email:" + email, 1, limits.CodeRequestCooldownPerEmail),
                new RequestLimit("code-email-hour:" + email, limits.MaxCodeRequestsPerEmailPerHour, hour),
                new RequestLimit("code-ip:" + LimitKey(context), limits.MaxCodeRequestsPerIpPerHour, hour)))
        {
            // Nobody can log in with a new code until this ends, so whoever runs the server should know.
            // Once an hour, so that repeated requests cannot fill the log.
            if (refusedBy == AllCodes && limiter.TryAcquire(out _, new RequestLimit(AllCodes + "-warning", 1, hour)))
            {
                logger.LogWarning(
                    "The limit of {Limit} login codes in 24 hours was reached. Restarting the server clears it",
                    limits.MaxCodeRequestsPerDay);
            }

            return RateLimited(context, retryAfter);
        }

        try
        {
            await auth.RequestCodeAsync(
                email, ClientAddress.Text(context.Connection.RemoteIpAddress), context.RequestAborted);
        }
        catch (EmailNotSentException)
        {
            // The request was counted, so the next one has to wait like after a sent email.
            return Error(new AuthError
            {
                Error = AuthErrorCodes.EmailFailed,
                RetryAfterSeconds = (int)Math.Ceiling(limits.CodeRequestCooldownPerEmail.TotalSeconds)
            });
        }

        return Json(new RequestCodeResult { ExpiresInSeconds = (int)limits.CodeLifetime.TotalSeconds });
    }

    private static async Task<IResult> VerifyAsync(
        HttpContext context, AuthService auth, RequestLimiter limiter, IOptions<AuthOptions> options)
    {
        AuthOptions limits = options.Value;
        if (!limiter.TryAcquire(
                out TimeSpan retryAfter,
                new RequestLimit(
                    "verify-ip:" + LimitKey(context), limits.MaxVerificationsPerIp, limits.VerificationWindowPerIp)))
        {
            return RateLimited(context, retryAfter);
        }

        VerifyCodeBody? body = await ReadBodyAsync<VerifyCodeBody>(context.Request);
        if (body == null || !AccountRules.IsValidCode(body.Code))
        {
            return Error(AuthErrorCodes.InvalidRequest);
        }

        string email = AccountNormalizer.Email(body.Email);
        if (!AccountRules.IsValidEmail(email))
        {
            return Error(AuthErrorCodes.InvalidEmail);
        }

        VerifyOutcome outcome = await auth.VerifyAsync(email, body.Code, body.Username, context.RequestAborted);
        if (outcome.Login == null)
        {
            return Error(outcome.Error!);
        }

        // The reply holds the token, so nothing may keep a copy of it.
        context.Response.Headers.CacheControl = "no-store";
        return Json(outcome.Login);
    }

    private static async Task<IResult> LogoutAsync(HttpContext context, AuthService auth)
    {
        string? token = BearerToken(context.Request);
        if (token == null)
        {
            return Error(AuthErrorCodes.Unauthorized);
        }

        // The same reply for an unknown or already ended session: logging out twice is harmless.
        await auth.LogoutAsync(token, context.RequestAborted);
        return Results.NoContent();
    }

    /// <summary>Null when the body is not a small UTF-8 JSON object of the expected shape.</summary>
    private static async Task<T?> ReadBodyAsync<T>(HttpRequest request) where T : class
    {
        // Requiring JSON also stops a web page on another site from posting here with a plain form.
        if (!request.HasJsonContentType())
        {
            return null;
        }

        var buffer = new byte[MaxBodyBytes + 1];
        int length = await request.Body.ReadAtLeastAsync(
            buffer, buffer.Length, throwOnEndOfStream: false, request.HttpContext.RequestAborted);
        if (length > MaxBodyBytes)
        {
            return null;
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(buffer, 0, length);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        return ProtocolCodec.TryDecodeBody(text, out T body) ? body : null;
    }

    private static string? BearerToken(HttpRequest request)
    {
        const string prefix = "Bearer ";
        string header = request.Headers.Authorization.ToString();
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string token = header.Substring(prefix.Length).Trim();
        return token.Length == 0 ? null : token;
    }

    // For the limits. The email shows the full address instead.
    private static string LimitKey(HttpContext context) => ClientAddress.LimitKey(context.Connection.RemoteIpAddress);

    private static IResult RateLimited(HttpContext context, TimeSpan retryAfter)
    {
        int seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return Error(new AuthError { Error = AuthErrorCodes.RateLimited, RetryAfterSeconds = seconds });
    }

    private static IResult Error(string code) => Error(new AuthError { Error = code });

    private static IResult Error(AuthError error)
    {
        int status = error.Error switch
        {
            AuthErrorCodes.RateLimited => StatusCodes.Status429TooManyRequests,
            AuthErrorCodes.EmailFailed => StatusCodes.Status503ServiceUnavailable,
            AuthErrorCodes.Unauthorized => StatusCodes.Status401Unauthorized,
            AuthErrorCodes.UsernameRequired or AuthErrorCodes.UsernameTaken => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Json(error, status);
    }

    private static IResult Json(object body, int status = StatusCodes.Status200OK) =>
        Results.Text(ProtocolCodec.EncodeBody(body), "application/json", Encoding.UTF8, status);
}
