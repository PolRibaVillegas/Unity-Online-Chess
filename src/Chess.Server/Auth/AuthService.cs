using System.Globalization;
using System.Security.Cryptography;
using Chess.Protocol.Auth;
using Chess.Server.Data;
using Chess.Server.Networking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Chess.Server.Auth;

/// <summary>
/// The login rules. The caller validates the shape of the email and code and applies rate limits.
/// Emails passed in must already be normalized.
/// </summary>
public sealed class AuthService
{
    private readonly ChessDbContext _db;
    private readonly LoginSecrets _secrets;
    private readonly AuthGate _gate;
    private readonly AccountConnections _connections;
    private readonly IEmailSender _emails;
    private readonly TimeProvider _time;
    private readonly AuthOptions _options;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        ChessDbContext db,
        LoginSecrets secrets,
        AuthGate gate,
        AccountConnections connections,
        IEmailSender emails,
        TimeProvider time,
        IOptions<AuthOptions> options,
        ILogger<AuthService> logger)
    {
        _db = db;
        _secrets = secrets;
        _gate = gate;
        _connections = connections;
        _emails = emails;
        _time = time;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Creates a code that replaces any earlier one, and emails it. It does the same whether or not
    /// the address has an account, so the reply cannot reveal which.
    /// </summary>
    public async Task RequestCodeAsync(string email, string requestIp, CancellationToken cancellationToken)
    {
        string code = _secrets.NewCode();
        DateTimeOffset now = _time.GetUtcNow();

        await _gate.RunAsync(
            async () =>
            {
                List<LoginRequest> earlier = await _db.LoginRequests
                    .Where(r => r.Email == email && !r.Consumed)
                    .ToListAsync(cancellationToken);
                foreach (LoginRequest request in earlier)
                {
                    request.Consumed = true;
                }

                _db.LoginRequests.Add(new LoginRequest(
                    email, _secrets.HashCode(email, code), now, now + _options.CodeLifetime));

                // One save, so the old codes stop working exactly when the new one starts.
                return await _db.SaveChangesAsync(cancellationToken);
            },
            cancellationToken);

        // Outside the gate: a slow email provider must not hold up other logins.
        await _emails.SendAsync(CodeEmail(email, code, now, requestIp), cancellationToken);
    }

    /// <param name="username">Only used when the address has no account yet.</param>
    public Task<VerifyOutcome> VerifyAsync(
        string email, string code, string? username, CancellationToken cancellationToken) =>
        _gate.RunAsync(() => VerifyInsideGateAsync(email, code, username, cancellationToken), cancellationToken);

    /// <summary>
    /// The user of a session that can still be used, or null. Call it inside the <see cref="AuthGate"/>
    /// and act on the result there, so that a logout cannot happen in between.
    /// </summary>
    public Task<AuthenticatedUser?> FindSessionUserAsync(string token, CancellationToken cancellationToken)
    {
        byte[] hash = LoginSecrets.HashToken(token);
        DateTimeOffset now = _time.GetUtcNow();

        return _db.Sessions
            .Where(s => s.TokenHash == hash && !s.Revoked && s.ExpiresAt > now)
            .Select(s => (AuthenticatedUser?)new AuthenticatedUser(
                s.UserId, s.Id, s.User!.Username, s.User.Elo))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Ends the session with this token, if there is one, and closes its connection.
    /// Other sessions are not affected.
    /// </summary>
    public Task LogoutAsync(string token, CancellationToken cancellationToken) =>
        _gate.RunAsync(
            async () =>
            {
                byte[] hash = LoginSecrets.HashToken(token);
                Session? session = await _db.Sessions
                    .SingleOrDefaultAsync(s => s.TokenHash == hash && !s.Revoked, cancellationToken);
                if (session == null)
                {
                    return false;
                }

                session.Revoked = true;
                await _db.SaveChangesAsync(cancellationToken);
                _connections.EndSession(session.Id);
                return true;
            },
            cancellationToken);

    private async Task<VerifyOutcome> VerifyInsideGateAsync(
        string email, string code, string? username, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _time.GetUtcNow();

        // Only the newest code counts.
        LoginRequest? request = await _db.LoginRequests
            .Where(r => r.Email == email)
            .OrderByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (request == null || request.Consumed)
        {
            return VerifyOutcome.Failure(AuthErrorCodes.NoActiveCode);
        }

        if (now >= request.ExpiresAt)
        {
            return VerifyOutcome.Failure(AuthErrorCodes.CodeExpired);
        }

        if (request.Attempts >= _options.MaxCodeAttempts)
        {
            return VerifyOutcome.Failure(AuthErrorCodes.TooManyAttempts);
        }

        if (!CryptographicOperations.FixedTimeEquals(request.CodeHash, _secrets.HashCode(email, code)))
        {
            request.Attempts++;
            await _db.SaveChangesAsync(cancellationToken);

            int left = _options.MaxCodeAttempts - request.Attempts;
            return left > 0
                ? VerifyOutcome.Failure(AuthErrorCodes.InvalidCode, left)
                : VerifyOutcome.Failure(AuthErrorCodes.TooManyAttempts);
        }

        // From here the caller has proved that the address is theirs, so the replies may
        // depend on whether it has an account.
        User? user = await _db.Users.SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
        bool isNew = user == null;
        if (user == null)
        {
            // These failures leave the code unused, so the player can try another name.
            if (string.IsNullOrEmpty(username))
            {
                return VerifyOutcome.Failure(AuthErrorCodes.UsernameRequired);
            }

            if (!AccountRules.IsValidUsername(username))
            {
                return VerifyOutcome.Failure(AuthErrorCodes.InvalidUsername);
            }

            string normalized = AccountNormalizer.Username(username);
            if (await _db.Users.AnyAsync(u => u.UsernameNormalized == normalized, cancellationToken))
            {
                return VerifyOutcome.Failure(AuthErrorCodes.UsernameTaken);
            }

            user = new User(username, email, now);
            _db.Users.Add(user);
        }

        string token = _secrets.NewToken();
        DateTimeOffset expiresAt = now + _options.SessionLifetime;
        _db.Sessions.Add(new Session(user, LoginSecrets.HashToken(token), now, expiresAt));
        request.Consumed = true;

        // One save: the account, the session and the used code are stored together or not at all.
        await _db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "User {UserId} ({Username}) logged in{NewAccount}",
            user.Id, user.Username, isNew ? " with a new account" : string.Empty);

        return VerifyOutcome.Success(new LoginResult
        {
            Token = token,
            ExpiresAt = expiresAt.ToUnixTimeMilliseconds(),
            Username = user.Username,
            Elo = user.Elo
        });
    }

    private EmailMessage CodeEmail(string email, string code, DateTimeOffset requestedAt, string requestIp)
    {
        string body = string.Format(
            CultureInfo.InvariantCulture,
            "Your Unity Online Chess code is {0}. It expires in {1:0.##} minutes.\n"
            + "It was requested on {2:yyyy-MM-dd HH:mm:ss} UTC from IP address {3}.\n"
            + "If you did not ask for it, you can ignore this email.",
            code, _options.CodeLifetime.TotalMinutes, requestedAt.UtcDateTime, requestIp);

        return new EmailMessage(email, "Your Unity Online Chess login code", body);
    }
}
