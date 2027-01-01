using System.Diagnostics;
using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Auth;
using Chess.Server.Data;
using Chess.Server.Matchmaking;
using Chess.Server.Networking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Chess.Server.Tests;

/// <summary>Matches played through real sockets are rated and saved before the players are told.</summary>
public class RatedMatchTests
{
    private sealed class FirstIsWhite : IMatchRandom
    {
        public bool FirstPlayerIsWhite() => true;
    }

    private sealed class Game : IAsyncDisposable
    {
        public required RunningServer Server { get; init; }

        public required FakeTime Time { get; init; }

        public required string WhiteToken { get; init; }

        public required string BlackToken { get; init; }

        public required ClientWebSocket White { get; set; }

        public required ClientWebSocket Black { get; set; }

        public string MatchId { get; set; } = "";

        public async ValueTask DisposeAsync()
        {
            White.Dispose();
            Black.Dispose();
            await Server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Checkmate_IsRatedSavedAndToldToBoth()
    {
        await using Game game = await StartAsync();
        await PlayAsync(game, game.White, "f2", "f3");
        await PlayAsync(game, game.Black, "e7", "e5");
        await PlayAsync(game, game.White, "g2", "g4");
        await PlayAsync(game, game.Black, "d8", "h4");

        GameOverPayload white = await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);
        GameOverPayload black = await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);

        Assert.Equal(MatchColors.White, white.Color);
        Assert.Equal(MatchColors.Black, black.Color);
        AssertElo(white, 1200, 1184, 1200, 1216);
        AssertElo(black, 1200, 1184, 1200, 1216);

        MatchRecord saved = Assert.Single(await MatchesAsync(game));
        Assert.Equal(game.MatchId, saved.Id);
        Assert.Equal(GameResults.Black, saved.Result);
        Assert.Equal(GameOverReasons.Checkmate, saved.Reason);
        Assert.Equal("f2f3 e7e5 g2g4 d8h4", saved.Moves);
        Assert.Null(saved.StartFen);
        Assert.True(saved.StartedAt <= saved.EndedAt);
        Assert.Equal((1184, 1216), await EloAsync(game));
    }

    [Fact]
    public async Task TheTimes_AreSavedForEachMoveAndForTheEnd()
    {
        await using Game game = await StartAsync();
        game.Time.Advance(TimeSpan.FromSeconds(4)); // Within the grace.
        await PlayAsync(game, game.White, "e2", "e4");
        game.Time.Advance(TimeSpan.FromSeconds(12));
        await PlayAsync(game, game.Black, "e7", "e5");
        game.Time.Advance(TimeSpan.FromSeconds(7.5));
        await PlayAsync(game, game.White, "g1", "f3");
        game.Time.Advance(TimeSpan.FromSeconds(20));
        await ActAsync(game.White, MessageTypes.Resign, game.MatchId);
        await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);

        MatchRecord saved = Assert.Single(await MatchesAsync(game));
        Assert.Equal(300, saved.InitialSeconds);
        Assert.Equal("300000 298000 292500", saved.MoveClocks);
        // Black was thinking when White resigned.
        Assert.Equal((292_500L, 278_000L), (saved.WhiteMsLeft, saved.BlackMsLeft));
    }

    [Fact]
    public async Task ATimeout_SavesThatNothingWasLeft()
    {
        await using Game game = await StartAsync();
        await PlayAsync(game, game.White, "e2", "e4");
        game.Time.Advance(TimeSpan.FromSeconds(310));
        await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);

        MatchRecord saved = Assert.Single(await MatchesAsync(game));
        Assert.Equal("300000", saved.MoveClocks);
        Assert.Equal((300_000L, 0L), (saved.WhiteMsLeft, saved.BlackMsLeft));
    }

    [Fact]
    public async Task APromotionFromATestPosition_IsSaved()
    {
        const string fen = "7k/P7/8/8/8/8/8/K7 w - - 0 1";
        await using Game game = await StartAsync(fen);
        await game.White.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Move, "mv", new MovePayload
        {
            MatchId = game.MatchId, From = "a7", To = "a8", Promotion = "rook"
        }));
        await ReadAsync<MoveAppliedPayload>(game.White, MessageTypes.MoveApplied);
        await ReadAsync<MoveAppliedPayload>(game.Black, MessageTypes.MoveApplied);

        await ActAsync(game.Black, MessageTypes.Resign, game.MatchId);
        await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);

        MatchRecord saved = Assert.Single(await MatchesAsync(game));
        Assert.Equal(fen, saved.StartFen);
        Assert.Equal("a7a8r", saved.Moves);
    }

    [Fact]
    public async Task ADraw_IsRated()
    {
        await using Game game = await StartAsync();
        await ActAsync(game.White, MessageTypes.DrawOffer, game.MatchId);
        await ReadAsync<DrawOfferedPayload>(game.White, MessageTypes.DrawOffered);
        await ReadAsync<DrawOfferedPayload>(game.Black, MessageTypes.DrawOffered);
        await ActAsync(game.Black, MessageTypes.DrawAccept, game.MatchId);

        AssertElo(await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver), 1200, 1200, 1200, 1200);
        Assert.Equal(GameResults.Draw, Assert.Single(await MatchesAsync(game)).Result);
    }

    [Fact]
    public async Task ATimeout_IsRated()
    {
        await using Game game = await StartAsync();

        game.Time.Advance(TimeSpan.FromSeconds(310));

        AssertElo(await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver), 1200, 1184, 1200, 1216);
        Assert.Equal(GameOverReasons.Timeout, Assert.Single(await MatchesAsync(game)).Reason);
    }

    [Fact]
    public async Task TheNextMatch_StartsFromTheNewRatings()
    {
        await using Game game = await StartAsync();
        await ActAsync(game.Black, MessageTypes.Resign, game.MatchId);
        await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);
        await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);

        (MatchFoundPayload white, MatchFoundPayload black) = await PairAsync(game);

        Assert.Equal(1184, white.OpponentElo);
        Assert.Equal(1216, black.OpponentElo);
        await ActAsync(game.Black, MessageTypes.Resign, game.MatchId);
        // 1216 against 1184: E = 1 / (1 + 10^(-32/400)) = 0.545923, so 32 × 0.454077 = 14.530.
        AssertElo(await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver), 1216, 1231, 1184, 1169);
        Assert.Equal(2, (await MatchesAsync(game)).Count);
    }

    [Fact]
    public async Task AMissedResult_CarriesTheEloAndTheColor()
    {
        await using Game game = await StartAsync();
        game.White.Abort();
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        game.Time.Advance(Matchmaker.DisconnectLimit);
        await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);

        game.White = await game.Server.ConnectAsync();
        await game.White.SendAuthAsync(game.WhiteToken);

        Assert.Equal(1184, (await ReadAsync<AuthOkPayload>(game.White, MessageTypes.AuthOk)).Elo);
        GameOverPayload missed = await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);
        Assert.True(missed.Missed);
        Assert.Equal(MatchColors.White, missed.Color);
        AssertElo(missed, 1200, 1184, 1200, 1216);
    }

    /// <summary>The login read the Elo, then the match was rated, and only then was the login registered.</summary>
    [Theory]
    [InlineData(true, false)] // The player was offline, so the result was missed.
    [InlineData(false, true)] // The login replaces the connection that got the result.
    [InlineData(false, false)] // That connection was closed properly, so the result is not sent again.
    public async Task ALoginThatReadTheOldElo_GetsTheNewOne(bool offline, bool replacing)
    {
        await using Game game = await StartAsync();
        if (offline)
        {
            game.White.Abort();
            await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
            game.Time.Advance(Matchmaker.DisconnectLimit);
        }
        else
        {
            await ActAsync(game.White, MessageTypes.Resign, game.MatchId);
        }

        await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);

        int whiteId = await game.Server.QueryAsync(db =>
            db.Users.Where(user => user.Username == "White").Select(user => user.Id).SingleAsync());
        using var socket = new ClientWebSocket();
        var login = new ClientConnection(
            "late", socket, Options.Create(new WebSocketServerOptions()), NullLogger.Instance);
        Assert.True(login.TryAuthenticate(new AuthenticatedUser(whiteId, 1, "White", 1200)));

        game.Server.Matchmaker.Resume(login, replacing);

        Assert.Equal(1184, login.User!.Elo);
    }

    [Fact]
    public async Task BothOffline_IsRatedAsADraw()
    {
        await using Game game = await StartAsync();
        game.Time.Advance(TimeSpan.FromSeconds(15));
        game.White.Abort();
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        game.Black.Abort();
        while (game.Server.Connections.Count > 0)
        {
            await game.Server.NextDisconnectAsync();
        }

        game.Time.Advance(Matchmaker.BothOfflineLimit);

        MatchRecord saved = Assert.Single(await MatchesAsync(game));
        Assert.Equal(GameOverReasons.BothDisconnected, saved.Reason);
        // The clocks were paused while both were away.
        Assert.Equal("", saved.MoveClocks);
        Assert.Equal((295_000L, 300_000L), (saved.WhiteMsLeft, saved.BlackMsLeft));
    }

    [Fact]
    public async Task SeveralEndingsAtOnce_AreRatedOnce()
    {
        await using Game game = await StartAsync();

        // Both resign and the clock runs out, all at the same time. Which one wins is up to chance.
        await Task.WhenAll(
            ActAsync(game.White, MessageTypes.Resign, game.MatchId),
            ActAsync(game.Black, MessageTypes.Resign, game.MatchId),
            Task.Run(() => game.Time.Advance(TimeSpan.FromSeconds(310))));

        GameOverPayload over = await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);
        await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);

        // Each player's resignation has been handled once its pong (or the error before it) is back.
        foreach (ClientWebSocket player in new[] { game.White, game.Black })
        {
            await player.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "end"));
            MessageEnvelope message = await player.ReceiveMessageAsync();
            if (message.Type == MessageTypes.Error)
            {
                message = await player.ReceiveMessageAsync();
            }

            Assert.Equal(MessageTypes.Pong, message.Type);
        }

        MatchRecord saved = Assert.Single(await MatchesAsync(game));
        Assert.Equal(over.Result, saved.Result);
        Assert.Equal((over.Elo.White.After, over.Elo.Black.After), await EloAsync(game));
        Assert.Equal(16, Math.Abs(over.Elo.White.After - 1200));
    }

    [Fact]
    public async Task ServerShutdown_LeavesTheMatchUnrated()
    {
        await using Game game = await StartAsync();

        await game.Server.StopAsync();
        // Without the special case for a shutdown, the disconnect timers would end the match here.
        game.Time.Advance(Matchmaker.BothOfflineLimit + Matchmaker.DisconnectLimit);

        Assert.Empty(await MatchesAsync(game));
        Assert.Equal((1200, 1200), await EloAsync(game));
    }

    [Fact]
    public async Task ALockedDatabase_DelaysTheResultOnlyShortly_AndNothingIsRated()
    {
        await using Game game = await StartAsync();

        using (game.Server.LockDatabase())
        {
            var waited = Stopwatch.StartNew();
            await ActAsync(game.White, MessageTypes.Resign, game.MatchId);
            GameOverPayload over = await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);

            Assert.InRange(waited.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(6));
            Assert.Equal(GameResults.Black, over.Result);
            Assert.Equal(MatchColors.Black, over.Color);
            Assert.Null(over.Elo);
            Assert.Null((await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver)).Elo);
        }

        Assert.Empty(await MatchesAsync(game));
        Assert.Equal((1200, 1200), await EloAsync(game));

        // The next match is rated again.
        await PairAsync(game);
        await ActAsync(game.White, MessageTypes.Resign, game.MatchId);
        AssertElo(await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver), 1200, 1184, 1200, 1216);
    }

    private static void AssertElo(GameOverPayload over, int whiteBefore, int whiteAfter, int blackBefore, int blackAfter)
    {
        Assert.NotNull(over.Elo);
        Assert.Equal((whiteBefore, whiteAfter), (over.Elo.White.Before, over.Elo.White.After));
        Assert.Equal((blackBefore, blackAfter), (over.Elo.Black.Before, over.Elo.Black.After));
    }

    private static Task<List<MatchRecord>> MatchesAsync(Game game) =>
        game.Server.QueryAsync(db => db.Matches.ToListAsync());

    private static Task<(int White, int Black)> EloAsync(Game game) => game.Server.QueryAsync(async db =>
        ((await db.Users.SingleAsync(user => user.Username == "White")).Elo,
            (await db.Users.SingleAsync(user => user.Username == "Black")).Elo));

    private static async Task<Game> StartAsync(string? startFen = null)
    {
        var time = new FakeTime();
        RunningServer server = await RunningServer.StartAsync(configureServices: services =>
        {
            services.AddSingleton<IMatchRandom>(new FirstIsWhite());
            services.AddSingleton<TimeProvider>(time);
            services.AddSingleton(MatchSettings.Create(startFen, isDevelopment: true, null));
        });
        string whiteToken = await server.CreateSessionAsync("White");
        string blackToken = await server.CreateSessionAsync("Black");
        var game = new Game
        {
            Server = server,
            Time = time,
            WhiteToken = whiteToken,
            BlackToken = blackToken,
            White = await server.ConnectAuthenticatedAsync(whiteToken),
            Black = await server.ConnectAuthenticatedAsync(blackToken)
        };
        await PairAsync(game);
        return game;
    }

    // Both players join, White first, and read everything up to the starting state.
    private static async Task<(MatchFoundPayload White, MatchFoundPayload Black)> PairAsync(Game game)
    {
        await game.White.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "w"));
        await ReadAsync<QueueStatusPayload>(game.White, MessageTypes.QueueStatus);
        await game.Black.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "b"));
        await ReadAsync<QueueStatusPayload>(game.Black, MessageTypes.QueueStatus);

        MatchFoundPayload white = await ReadAsync<MatchFoundPayload>(game.White, MessageTypes.MatchFound);
        MatchFoundPayload black = await ReadAsync<MatchFoundPayload>(game.Black, MessageTypes.MatchFound);
        await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);
        await ReadAsync<MatchStatePayload>(game.Black, MessageTypes.MatchState);
        game.MatchId = white.MatchId;
        return (white, black);
    }

    private static async Task PlayAsync(Game game, ClientWebSocket player, string from, string to)
    {
        await player.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Move, "mv", new MovePayload { MatchId = game.MatchId, From = from, To = to }));
        await ReadAsync<MoveAppliedPayload>(game.White, MessageTypes.MoveApplied);
        await ReadAsync<MoveAppliedPayload>(game.Black, MessageTypes.MoveApplied);
    }

    private static Task ActAsync(ClientWebSocket player, string type, string matchId) =>
        player.SendTextAsync(ProtocolCodec.Encode(type, "act", new MatchActionPayload { MatchId = matchId }));

    private static async Task<T> ReadAsync<T>(ClientWebSocket client, string type) where T : class
    {
        MessageEnvelope message = await client.ReceiveMessageAsync();
        Assert.Equal(type, message.Type);
        Assert.True(ProtocolCodec.TryReadPayload(message, out T payload));
        return payload;
    }
}
