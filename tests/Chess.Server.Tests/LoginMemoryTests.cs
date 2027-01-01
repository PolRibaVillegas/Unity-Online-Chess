using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>The Unity client's saved login, and its logout request against the real server.</summary>
public sealed class LoginMemoryTests : IDisposable
{
    private const string Server = "http://localhost:5260";

    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "chess-login-tests", Guid.NewGuid().ToString("N"));

    private readonly List<string> _problems = new();

    private string FilePath => Path.Combine(_folder, "saved-login.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void WithoutAFile_ThereIsNothingToRestore()
    {
        LoginMemory memory = NewMemory();

        Assert.Null(memory.Restore());
        Assert.False(memory.HasLogin);
        Assert.Empty(_problems);
    }

    [Fact]
    public void RememberedLogin_IsRestoredAfterARestart()
    {
        // The folder does not exist yet.
        NewMemory().Remember("first", 1000);
        NewMemory().Remember("second", 2000);

        LoginMemory restarted = NewMemory();

        Assert.Equal("second", restarted.Restore());
        Assert.True(restarted.HasLogin);
        Assert.Equal(FilePath, Assert.Single(Directory.GetFiles(_folder)));
        Assert.Empty(_problems);
    }

    [Fact]
    public void ALogin_IsSaved_UntilAnotherCopySavesItsOwn()
    {
        LoginMemory first = NewMemory();
        Assert.False(first.IsSaved());
        first.Remember("first", 1000);
        Assert.True(first.IsSaved());

        LoginMemory second = NewMemory();
        second.Remember("second", 1000);
        Assert.False(first.IsSaved());
        Assert.True(second.IsSaved());

        second.Forget();
        Assert.False(second.IsSaved());
    }

    [Fact]
    public void LoginForAnotherServer_IsNotUsed_AndStays()
    {
        NewMemory().Remember("token", 1000);

        Assert.Null(NewMemory("http://example.com").Restore());

        Assert.Equal("token", NewMemory().Restore());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"server\":\"http://localhost:5260\",\"token\":\"\",\"expiresAt\":1}")]
    public void DamagedFile_IsReportedAndIgnored_AndCanBeReplaced(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, content);
        LoginMemory memory = NewMemory();

        Assert.Null(memory.Restore());
        Assert.Single(_problems);

        memory.Remember("new", 1000);
        Assert.Equal("new", NewMemory().Restore());
    }

    [Fact]
    public void Forget_RemovesTheFile_AndReturnsTheTokenOnce()
    {
        LoginMemory memory = NewMemory();
        memory.Remember("token", 1000);
        // As if an earlier save had stopped before swapping the file in.
        File.Copy(FilePath, FilePath + ".tmp");

        Assert.Equal("token", memory.Forget());

        Assert.False(memory.HasLogin);
        Assert.Empty(Directory.GetFiles(_folder));
        Assert.Null(memory.Forget());
    }

    [Fact]
    public void ForgetWithoutALogin_LeavesTheFileAlone()
    {
        NewMemory().Remember("token", 1000);

        Assert.Null(NewMemory().Forget());

        Assert.True(File.Exists(FilePath));
    }

    [Fact]
    public void ReplacedLogin_StaysForTheNextStart()
    {
        LoginMemory memory = NewMemory();
        memory.Remember("token", 1000);

        memory.ServerEnded(DisconnectCause.Replaced);

        Assert.False(memory.HasLogin);
        Assert.Equal("token", NewMemory().Restore());
    }

    [Theory]
    [InlineData(DisconnectCause.LoginRejected)]
    [InlineData(DisconnectCause.SessionEnded)]
    public void RejectedOrEndedLogin_IsRemoved(DisconnectCause cause)
    {
        LoginMemory memory = NewMemory();
        memory.Remember("token", 1000);

        memory.ServerEnded(cause);

        Assert.False(memory.HasLogin);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void AnotherCopysLogin_IsNotRemoved()
    {
        LoginMemory first = NewMemory();
        first.Remember("first", 1000);
        LoginMemory second = NewMemory();
        second.Remember("second", 1000);

        first.Forget();

        Assert.Equal("second", NewMemory().Restore());
    }

    [Fact]
    public void FailedSave_IsReported_AndTheLoginStillWorksForNow()
    {
        // A folder where the temporary file belongs makes writing it fail.
        NewMemory().Remember("old", 1000);
        Directory.CreateDirectory(FilePath + ".tmp");
        LoginMemory memory = NewMemory();

        memory.Remember("secret-token", 2000);

        Assert.True(memory.HasLogin);
        Assert.False(File.Exists(FilePath));
        Assert.NotEmpty(_problems);
        Assert.DoesNotContain(_problems, problem => problem.Contains("secret-token"));
    }

    [Fact]
    public async Task SavedLogin_ConnectsAfterARestart_UntilLoggedOut()
    {
        await using AuthTestServer server = await AuthTestServer.StartAsync();
        var login = await server.LogInAsync("player@example.com", "Saver");
        NewMemory().Remember(login.Token, login.ExpiresAt);
        using var client = new AuthClient(server.HttpAddress);

        LoginMemory restarted = NewMemory();
        string token = restarted.Restore();
        Assert.Equal(DisconnectCause.Other, await ConnectUntilSettledAsync(server, token));

        Assert.True(await client.LogoutAsync(restarted.Forget(), CancellationToken.None));

        Assert.Null(NewMemory().Restore());
        Assert.Equal(DisconnectCause.LoginRejected, await ConnectUntilSettledAsync(server, token));
    }

    [Fact]
    public async Task LogoutThatCannotReachTheServer_ReturnsFalse()
    {
        // Port 1 is not expected to have a server.
        using var client = new AuthClient(new Uri("http://127.0.0.1:1"));

        Assert.False(await client.LogoutAsync("token", CancellationToken.None));
    }

    private LoginMemory NewMemory(string server = Server) => new(FilePath, server, _problems.Add);

    // Connects, and returns Other once accepted, or why the server refused.
    private static async Task<DisconnectCause> ConnectUntilSettledAsync(AuthTestServer server, string token)
    {
        var connection = new ServerConnection(server.SocketAddress, new ConnectionSettings(), token);
        connection.Start();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (true)
            {
                if (!connection.Events.TryDequeue(out NetworkEvent? next))
                {
                    await Task.Delay(10, limit.Token);
                    continue;
                }

                if (next.Kind != NetworkEventKind.StateChanged) continue;
                if (next.State == ConnectionState.Connected) return DisconnectCause.Other;
                if (next.State == ConnectionState.Disconnected) return next.Cause;
            }
        }
        finally
        {
            await connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
