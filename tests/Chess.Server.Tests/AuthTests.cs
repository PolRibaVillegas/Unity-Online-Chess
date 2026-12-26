using System.Net;
using System.Security.Cryptography;
using System.Text;
using Chess.Protocol.Auth;
using Chess.Server.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Chess.Server.Tests;

/// <summary>Registration, login, logout and their limits, through the HTTP endpoints.</summary>
public sealed class AuthTests
{
    private const string Email = "pol@example.com";

    private static readonly TimeSpan PastCooldown = TimeSpan.FromSeconds(61);

    [Fact]
    public async Task NewPlayer_RegistersWithAUsernameAfterTheCode()
    {
        await using var server = await AuthTestServer.StartAsync();

        Reply requested = await server.RequestCodeAsync(Email);
        Assert.Equal(240, requested.Read<RequestCodeResult>().ExpiresInSeconds);
        string code = server.Mail.LastCode;

        Reply withoutName = await server.VerifyAsync(Email, code);
        withoutName.AssertError(HttpStatusCode.Conflict, AuthErrorCodes.UsernameRequired);
        Assert.Equal(0, await server.QueryAsync(db => db.Users.CountAsync()));

        Reply withName = await server.VerifyAsync(Email, code, "PolR");
        LoginResult login = withName.Read<LoginResult>();

        Assert.Equal("PolR", login.Username);
        Assert.Equal(1200, login.Elo);
        Assert.Equal(server.Clock.GetUtcNow().AddDays(30).ToUnixTimeMilliseconds(), login.ExpiresAt);
        Assert.True(withName.Headers.CacheControl!.NoStore);
        Assert.Equal(1, await server.QueryAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task ExistingPlayer_LogsInWithOnlyTheCode()
    {
        await using var server = await AuthTestServer.StartAsync();
        LoginResult first = await server.LogInAsync(Email, "PolR");
        server.Clock.Advance(PastCooldown);

        // Capitals and outer spaces in the address make no difference.
        LoginResult second = await server.LogInAsync("  POL@Example.com ");

        Assert.Equal("PolR", second.Username);
        Assert.NotEqual(first.Token, second.Token);
        Assert.Equal(1, await server.QueryAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task ExistingPlayer_CannotBeRenamedByLoggingIn()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.LogInAsync(Email, "PolR");
        server.Clock.Advance(PastCooldown);

        LoginResult again = await server.LogInAsync(Email, "SomeoneElse");

        Assert.Equal("PolR", again.Username);
    }

    [Fact]
    public async Task CodeRequest_LooksTheSameWithAndWithoutAnAccount()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.LogInAsync(Email, "PolR");
        server.Clock.Advance(PastCooldown);

        Reply known = await server.RequestCodeAsync(Email);
        Reply unknown = await server.RequestCodeAsync("nobody@example.com");

        Assert.Equal(HttpStatusCode.OK, known.Status);
        Assert.Equal(known.Status, unknown.Status);
        Assert.Equal(known.Body, unknown.Body);
    }

    [Fact]
    public async Task CodeEmail_SaysWhenAndFromWhereItWasRequested()
    {
        await using var server = await AuthTestServer.StartAsync();

        await server.RequestCodeAsync(Email);

        var email = Assert.Single(server.Mail.Sent);
        Assert.Equal(Email, email.To);
        Assert.Contains("expires in 4 minutes", email.Body);
        Assert.Contains("2026-01-15 12:00:00 UTC", email.Body);
        Assert.Contains("127.0.0.1", email.Body);
    }

    [Fact]
    public async Task CodesAndTokens_AreStoredOnlyAsHashes()
    {
        await using var server = await AuthTestServer.StartAsync();

        LoginResult login = await server.LogInAsync(Email, "PolR");

        LoginRequest request = await server.QueryAsync(db => db.LoginRequests.SingleAsync());
        Session session = await server.QueryAsync(db => db.Sessions.SingleAsync());
        Assert.Equal(32, request.CodeHash.Length);
        // Not a plain hash of the code, which could be reversed by trying every code.
        Assert.NotEqual(SHA256.HashData(Encoding.UTF8.GetBytes(server.Mail.LastCode)), request.CodeHash);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(login.Token)), session.TokenHash);
        Assert.Equal(43, login.Token.Length);
    }

    [Fact]
    public async Task FifthWrongCode_EndsTheCode()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        string code = server.Mail.LastCode;

        for (int left = 4; left >= 1; left--)
        {
            Reply wrong = await server.VerifyAsync(Email, Wrong(code));
            AuthError error = wrong.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidCode);
            Assert.Equal(left, error.AttemptsLeft);
        }

        (await server.VerifyAsync(Email, Wrong(code)))
            .AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.TooManyAttempts);
        (await server.VerifyAsync(Email, code, "PolR"))
            .AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.TooManyAttempts);
    }

    [Fact]
    public async Task RightCode_StillWorksAfterFourWrongOnes()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        string code = server.Mail.LastCode;
        for (int i = 0; i < 4; i++)
        {
            await server.VerifyAsync(Email, Wrong(code));
        }

        Reply reply = await server.VerifyAsync(Email, code, "PolR");

        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task WrongCodesSentTogether_CannotPassTheAttemptLimit()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        string wrong = Wrong(server.Mail.LastCode);

        Reply[] replies = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => server.VerifyAsync(Email, wrong)));

        Assert.Equal(4, replies.Count(r => r.Read<AuthError>().Error == AuthErrorCodes.InvalidCode));
        Assert.Equal(16, replies.Count(r => r.Read<AuthError>().Error == AuthErrorCodes.TooManyAttempts));
        Assert.Equal(5, await server.QueryAsync(db => db.LoginRequests.Select(r => r.Attempts).SingleAsync()));
    }

    [Fact]
    public async Task RightCodeSentTwiceTogether_LogsInOnce()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        string code = server.Mail.LastCode;

        Reply[] replies = await Task.WhenAll(
            server.VerifyAsync(Email, code, "PolR"), server.VerifyAsync(Email, code, "PolR"));

        Assert.Single(replies, r => r.Status == HttpStatusCode.OK);
        Assert.Equal(1, await server.QueryAsync(db => db.Sessions.CountAsync()));
    }

    [Fact]
    public async Task Code_WorksJustBeforeItExpires()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        server.Clock.Advance(TimeSpan.FromSeconds(239));

        Reply reply = await server.VerifyAsync(Email, server.Mail.LastCode, "PolR");

        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Code_StopsWorkingAfterFourMinutes()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        server.Clock.Advance(TimeSpan.FromMinutes(4));

        Reply reply = await server.VerifyAsync(Email, server.Mail.LastCode, "PolR");

        reply.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.CodeExpired);
        Assert.Equal(0, await server.QueryAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task Code_CanOnlyBeUsedOnce()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.LogInAsync(Email, "PolR");

        Reply reply = await server.VerifyAsync(Email, server.Mail.LastCode);

        reply.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.NoActiveCode);
    }

    [Fact]
    public async Task NewCode_ReplacesTheEarlierOne()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        string oldCode = server.Mail.LastCode;
        server.Clock.Advance(PastCooldown);
        await server.RequestCodeAsync(Email);
        string newCode = server.Mail.LastCode;

        // Once in a million runs both codes are equal, and there is nothing to check.
        if (oldCode != newCode)
        {
            (await server.VerifyAsync(Email, oldCode, "PolR"))
                .AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await server.VerifyAsync(Email, newCode, "PolR")).Status);
    }

    [Fact]
    public async Task Verify_WithoutARequestedCode_IsRejected()
    {
        await using var server = await AuthTestServer.StartAsync();

        Reply reply = await server.VerifyAsync(Email, "123456");

        reply.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.NoActiveCode);
    }

    [Fact]
    public async Task AskingForAUsername_DoesNotUseUpAttempts()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        string code = server.Mail.LastCode;
        for (int i = 0; i < 8; i++)
        {
            (await server.VerifyAsync(Email, code))
                .AssertError(HttpStatusCode.Conflict, AuthErrorCodes.UsernameRequired);
        }

        Reply reply = await server.VerifyAsync(Email, code, "PolR");

        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task TakenUsername_CanBeChangedWithTheSameCode()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.LogInAsync(Email, "PolR");
        await server.RequestCodeAsync("other@example.com");
        string code = server.Mail.LastCode;

        (await server.VerifyAsync("other@example.com", code, "pOLr"))
            .AssertError(HttpStatusCode.Conflict, AuthErrorCodes.UsernameTaken);
        Reply reply = await server.VerifyAsync("other@example.com", code, "Other");

        Assert.Equal("Other", reply.Read<LoginResult>().Username);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("abcdefghijklmnopq")]
    [InlineData("pol riba")]
    [InlineData("pol-riba")]
    [InlineData("polñ")]
    [InlineData("polr\n")]
    public async Task InvalidUsername_IsRejectedAndTheCodeStaysUsable(string username)
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        string code = server.Mail.LastCode;

        (await server.VerifyAsync(Email, code, username))
            .AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidUsername);

        Assert.Equal(HttpStatusCode.OK, (await server.VerifyAsync(Email, code, "Valid_123")).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pol")]
    [InlineData("pol@gmail")]
    [InlineData("pol@@example.com")]
    [InlineData("pol riba@example.com")]
    [InlineData("pol@example.com\r\nBcc: x@example.com")]
    public async Task InvalidEmail_GetsNoCode(string email)
    {
        await using var server = await AuthTestServer.StartAsync();

        Reply reply = await server.RequestCodeAsync(email);

        reply.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidEmail);
        Assert.Empty(server.Mail.Sent);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"email\":null}")]
    public async Task MalformedBody_IsRejected(string body)
    {
        await using var server = await AuthTestServer.StartAsync();

        Reply reply = await server.PostAsync(AuthRoutes.RequestCode, body);

        reply.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidRequest);
    }

    [Fact]
    public async Task BodyThatIsNotDeclaredAsJson_IsRejected()
    {
        await using var server = await AuthTestServer.StartAsync();

        Reply reply = await server.PostAsync(
            AuthRoutes.RequestCode, "{\"email\":\"pol@example.com\"}", "text/plain");

        reply.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidRequest);
        Assert.Empty(server.Mail.Sent);
    }

    [Fact]
    public async Task OversizedBody_IsRejected()
    {
        await using var server = await AuthTestServer.StartAsync();
        string body = "{\"email\":\"pol@example.com\",\"extra\":\"" + new string('a', 5000) + "\"}";

        Reply reply = await server.PostAsync(AuthRoutes.RequestCode, body);

        reply.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidRequest);
        Assert.Empty(server.Mail.Sent);
    }

    [Fact]
    public async Task CodeWithTheWrongShape_DoesNotUseAnAttempt()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);

        (await server.VerifyAsync(Email, "12345"))
            .AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidRequest);

        Assert.Equal(0, await server.QueryAsync(db => db.LoginRequests.Select(r => r.Attempts).SingleAsync()));
    }

    [Fact]
    public async Task SecondCodeWithinAMinute_IsRateLimited()
    {
        await using var server = await AuthTestServer.StartAsync();
        await server.RequestCodeAsync(Email);
        server.Clock.Advance(TimeSpan.FromSeconds(20));

        Reply early = await server.RequestCodeAsync(Email);

        AuthError error = early.AssertError(HttpStatusCode.TooManyRequests, AuthErrorCodes.RateLimited);
        Assert.Equal(40, error.RetryAfterSeconds);
        Assert.Equal(TimeSpan.FromSeconds(40), early.Headers.RetryAfter!.Delta);
        Assert.Single(server.Mail.Sent);

        // The refused request did not make the wait longer.
        server.Clock.Advance(TimeSpan.FromSeconds(40));
        Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync(Email)).Status);
    }

    [Fact]
    public async Task SixthCodeForAnEmailWithinAnHour_IsRateLimited()
    {
        await using var server = await AuthTestServer.StartAsync();
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync(Email)).Status);
            server.Clock.Advance(PastCooldown);
        }

        Reply sixth = await server.RequestCodeAsync(Email);

        AuthError error = sixth.AssertError(HttpStatusCode.TooManyRequests, AuthErrorCodes.RateLimited);
        // The first request leaves the window an hour after it was made.
        Assert.Equal(3600 - 5 * 61, error.RetryAfterSeconds);
        server.Clock.Advance(TimeSpan.FromSeconds(3600 - 5 * 61));
        Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync(Email)).Status);
    }

    [Fact]
    public async Task TwentyFirstCodeFromAnAddressWithinAnHour_IsRateLimited()
    {
        await using var server = await AuthTestServer.StartAsync();
        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync($"player{i}@example.com")).Status);
        }

        Reply reply = await server.RequestCodeAsync("one-more@example.com");

        reply.AssertError(HttpStatusCode.TooManyRequests, AuthErrorCodes.RateLimited);
        Assert.Equal(20, server.Mail.Sent.Count);
    }

    [Fact]
    public async Task ThirtyFirstVerificationWithinTenMinutes_IsRateLimited()
    {
        await using var server = await AuthTestServer.StartAsync();
        for (int i = 0; i < 30; i++)
        {
            (await server.VerifyAsync(Email, "123456"))
                .AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.NoActiveCode);
        }

        (await server.VerifyAsync(Email, "123456"))
            .AssertError(HttpStatusCode.TooManyRequests, AuthErrorCodes.RateLimited);

        server.Clock.Advance(TimeSpan.FromMinutes(10));
        (await server.VerifyAsync(Email, "123456"))
            .AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.NoActiveCode);
    }

    [Fact]
    public async Task Logout_EndsOnlyThatSessionAndCanBeRepeated()
    {
        await using var server = await AuthTestServer.StartAsync();
        LoginResult first = await server.LogInAsync(Email, "PolR");
        server.Clock.Advance(PastCooldown);
        await server.LogInAsync(Email);

        Assert.Equal(HttpStatusCode.NoContent, await server.LogoutAsync(first.Token));
        Assert.Equal(HttpStatusCode.NoContent, await server.LogoutAsync(first.Token));

        List<Session> sessions = await server.QueryAsync(db => db.Sessions.OrderBy(s => s.Id).ToListAsync());
        Assert.Equal(new[] { true, false }, sessions.Select(s => s.Revoked));
    }

    [Fact]
    public async Task Logout_WithoutAToken_IsUnauthorized()
    {
        await using var server = await AuthTestServer.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, await server.LogoutAsync(null));
    }

    [Fact]
    public async Task InvalidAuthSettings_StopTheServerFromStarting()
    {
        await using WebApplication app = ServerApp.Create(new[]
        {
            "--urls=http://127.0.0.1:0",
            "--Auth:MaxCodeAttempts=0"
        }, RecordingEmailSender.Use);

        await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync());
    }

    private static string Wrong(string code) => code == "000000" ? "111111" : "000000";
}
