using Chess.Protocol.Auth;

namespace Chess.Server.Auth;

/// <summary>The result of checking a code: a login, or the reason there is none.</summary>
public sealed record VerifyOutcome(LoginResult? Login, AuthError? Error)
{
    public static VerifyOutcome Success(LoginResult login) => new(login, null);

    public static VerifyOutcome Failure(string code, int? attemptsLeft = null) =>
        new(null, new AuthError { Error = code, AttemptsLeft = attemptsLeft });
}
