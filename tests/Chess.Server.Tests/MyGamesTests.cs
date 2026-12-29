using System.Net.WebSockets;
using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Data;
using ChessClient.Net;
using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Tests;

/// <summary>"my_games_request" and "saved_match_request", and what the client makes of the answers.</summary>
public class MyGamesTests
{
    private static readonly DateTimeOffset Ended = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    // ---- The server, through real sockets and a real database file. ----

    [Fact]
    public async Task WithoutFinishedMatches_TheListIsEmpty()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync();

        Assert.Empty((await AskAsync<MyGamesPayload>(client, MessageTypes.MyGamesRequest, MessageTypes.MyGames)).Games);
    }

    [Fact]
    public async Task TheList_HasOnlyThePlayersOwnMatches_FromTheirSide_NewestFirst()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        await AddMatchAsync(server, "old", "Me", "Anna", GameResults.White, Ended.AddDays(-1));
        await AddMatchAsync(server, "new", "Bob", "Me", GameResults.White, Ended);
        await AddMatchAsync(server, "others", "Anna", "Bob", GameResults.Draw, Ended.AddDays(1));
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        SavedMatchSummaryPayload[] games =
            (await AskAsync<MyGamesPayload>(client, MessageTypes.MyGamesRequest, MessageTypes.MyGames)).Games;

        Assert.Equal(new[] { "new", "old" }, games.Select(game => game.MatchId));
        // As Black, against White, who had 1300 and won 10 points.
        Assert.Equal((MatchColors.Black, "Bob", 1300), (games[0].Color, games[0].OpponentName, games[0].OpponentElo));
        Assert.Equal((1100, 1090), (games[0].Elo.Before, games[0].Elo.After));
        Assert.Equal((GameResults.White, GameOverReasons.Resignation), (games[0].Result, games[0].Reason));
        Assert.Equal(Ended.ToUnixTimeMilliseconds(), games[0].EndedAt);
        Assert.Equal((MatchColors.White, "Anna", 1100), (games[1].Color, games[1].OpponentName, games[1].OpponentElo));
        Assert.Equal((1300, 1310), (games[1].Elo.Before, games[1].Elo.After));
    }

    [Fact]
    public async Task TheList_StopsAtTheLastFifty()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        for (int i = 1; i <= 51; i++)
        {
            await AddMatchAsync(server, "m" + i, "Me", "Anna", GameResults.Draw, Ended.AddMinutes(i));
        }

        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);
        SavedMatchSummaryPayload[] games =
            (await AskAsync<MyGamesPayload>(client, MessageTypes.MyGamesRequest, MessageTypes.MyGames)).Games;

        Assert.Equal(50, games.Length);
        Assert.Equal(("m51", "m2"), (games[0].MatchId, games[49].MatchId));
    }

    [Fact]
    public async Task AMatch_ComesWithItsMovesAndTimes()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        const string fen = "7k/P7/8/8/8/8/8/K7 w - - 0 1";
        await AddMatchAsync(server, "m", "Me", "Anna", GameResults.White, Ended, "a7a8r h8g7", fen,
            new MatchTimes(300, "290000 280000", 290_000, 270_000));
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        SavedMatchPayload match = await FindAsync(client, "m");

        Assert.Equal("m", match.Summary.MatchId);
        Assert.Equal(fen, match.StartFen);
        Assert.Equal(new[] { "a7 a8 rook 290000", "h8 g7  280000" },
            match.Moves.Select(move => $"{move.From} {move.To} {move.Promotion} {move.MsLeft}"));
        Assert.Equal((300, 290_000L, 270_000L),
            (match.Times.InitialSeconds, match.Times.WhiteMsLeft, match.Times.BlackMsLeft));
        Assert.NotNull(SavedGame.Create(match));
    }

    [Fact]
    public async Task AMatchSavedWithoutTimes_HasNone()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        await AddMatchAsync(server, "m", "Me", "Anna", GameResults.White, Ended, "e2e4 e7e5");
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        SavedMatchPayload match = await FindAsync(client, "m");

        Assert.Equal(Variant.Standard.StartFen, match.StartFen);
        Assert.Null(match.Times);
        Assert.All(match.Moves, move => Assert.Null(move.MsLeft));
        SavedGame game = SavedGame.Create(match);
        Assert.Null(game.Clocks);
        Assert.Equal(2, game.Line.MainLine.Count);
    }

    [Theory]
    [InlineData("others")]
    [InlineData("nothing")]
    [InlineData("")]
    public async Task AMatchOfOtherPlayers_IsRefusedLikeAnUnknownOne(string matchId)
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        await AddMatchAsync(server, "others", "Anna", "Bob", GameResults.Draw, Ended);
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        ErrorPayload error = await AskAsync<ErrorPayload>(client, MessageTypes.SavedMatchRequest, MessageTypes.Error,
            new SavedMatchRequestPayload { MatchId = matchId });

        Assert.Equal(ErrorCodes.NoMatch, error.Code);
        Assert.Equal("You have no finished match with that id.", error.Message);
        await client.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task AskingForAMatchWithoutItsId_IsAnInvalidPayload()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync();

        ErrorPayload error =
            await AskAsync<ErrorPayload>(client, MessageTypes.SavedMatchRequest, MessageTypes.Error, new object());

        Assert.Equal(ErrorCodes.InvalidPayload, error.Code);
    }

    [Theory]
    [InlineData("e2e4", "300000 299000")] // More times than moves.
    [InlineData("e2", null)]
    [InlineData("e7e8x", null)]
    public async Task ARowThatMakesNoSense_FailsOnlyThatRequest(string moves, string? clocks)
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        await AddMatchAsync(server, "m", "Me", "Anna", GameResults.White, Ended, moves, null,
            clocks == null ? null : new MatchTimes(300, clocks, 1, 1));
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        ErrorPayload error = await AskAsync<ErrorPayload>(client, MessageTypes.SavedMatchRequest, MessageTypes.Error,
            new SavedMatchRequestPayload { MatchId = "m" });

        Assert.Equal(ErrorCodes.Unavailable, error.Code);
        await client.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task NoEmailIsSent()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        await AddMatchAsync(server, "m", "Me", "Anna", GameResults.White, Ended, "e2e4");
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.MyGamesRequest, "1"));
        await client.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.SavedMatchRequest, "2", new SavedMatchRequestPayload { MatchId = "m" }));

        for (int i = 0; i < 2; i++)
        {
            string text = ProtocolCodec.Encode(await client.ReceiveMessageAsync());
            Assert.Contains("Anna", text);
            Assert.DoesNotContain("@", text);
        }
    }

    [Fact]
    public async Task AMatchJustPlayed_IsInTheListAndCanBeReplayed()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using ClientWebSocket second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        await first.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        await second.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        MatchFoundPayload found = Read<MatchFoundPayload>(await ReadUntilAsync(first, MessageTypes.MatchFound));
        await ReadUntilAsync(second, MessageTypes.MatchState);
        ClientWebSocket white = found.Color == MatchColors.White ? first : second;
        await white.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Move, null, new MovePayload { MatchId = found.MatchId, From = "e2", To = "e4" }));

        // Still being played.
        await ReadUntilAsync(first, MessageTypes.MoveApplied);
        Assert.Equal(ErrorCodes.NoMatch, (await AskAsync<ErrorPayload>(
            first, MessageTypes.SavedMatchRequest, MessageTypes.Error,
            new SavedMatchRequestPayload { MatchId = found.MatchId })).Code);

        await first.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, null, new MatchActionPayload { MatchId = found.MatchId }));
        await ReadUntilAsync(second, MessageTypes.GameOver);

        SavedMatchSummaryPayload summary = Assert.Single(
            (await AskAsync<MyGamesPayload>(second, MessageTypes.MyGamesRequest, MessageTypes.MyGames)).Games);
        Assert.Equal("First", summary.OpponentName);
        Assert.True(MyGamesTexts.IsWon(summary));

        SavedGame game = SavedGame.Create(await FindAsync(second, summary.MatchId));
        Assert.Equal("e4", Assert.Single(game.Line.MainLine).San);
        Assert.Equal(0, game.Line.Ply);
        Assert.NotNull(game.Clocks);
        Assert.Equal("You win\nResignation\nElo 1216 (+16)", game.Status);
    }

    // ---- The client alone. ----

    [Fact]
    public void ASavedGame_IsReplayedFromTheStart_WithItsClocks()
    {
        SavedGame game = SavedGame.Create(Match(new[] { "e2e4", "e7e5", "g1f3" }, new long[] { 299_000, 298_000, 290_000 }));

        Assert.Equal(PlayerColor.Black, game.MyColor);
        Assert.Equal(0, game.Line.Ply);
        Assert.Equal(300, game.Clocks.SecondsLeft(PlayerColor.White, game.Line));
        game.Line.GoToMainLine(2);
        Assert.Equal((299, 298),
            (game.Clocks.SecondsLeft(PlayerColor.White, game.Line), game.Clocks.SecondsLeft(PlayerColor.Black, game.Line)));
        game.Line.GoToEnd();
        Assert.Equal((290, 0),
            (game.Clocks.SecondsLeft(PlayerColor.White, game.Line), game.Clocks.SecondsLeft(PlayerColor.Black, game.Line)));
        Assert.Equal("You lose\nTime ran out\nElo 1184 (-16)", game.Status);
    }

    [Fact]
    public void ASavedGame_WithoutMoves_CanBeOpened()
    {
        SavedGame game = SavedGame.Create(Match(Array.Empty<string>(), Array.Empty<long>()));
        Assert.False(game.Line.CanGoForward);
        Assert.Equal(0, game.Clocks.SecondsLeft(PlayerColor.Black, game.Line));
    }

    [Theory]
    [InlineData("e2e5", null, null)]
    [InlineData("zz", null, null)]
    [InlineData("e2e4", "dragon", null)]
    [InlineData("e2e4", null, "not a position")]
    public void ASavedGame_ThatMakesNoSense_IsNotOpened(string move, string? promotion, string? fen)
    {
        SavedMatchPayload match = Match(new[] { move }, new long[] { 1 });
        match.Moves[0].Promotion = promotion;
        if (fen != null) match.StartFen = fen;

        Assert.Null(SavedGame.Create(match));
    }

    [Theory]
    [InlineData(GameResults.White, MatchColors.White, "Won")]
    [InlineData(GameResults.White, MatchColors.Black, "Lost")]
    [InlineData(GameResults.Black, MatchColors.Black, "Won")]
    [InlineData(GameResults.Black, MatchColors.White, "Lost")]
    [InlineData(GameResults.Draw, MatchColors.Black, "Draw")]
    public void ARow_SaysHowItWentForThePlayer(string result, string color, string expected)
    {
        SavedMatchSummaryPayload game = Match(Array.Empty<string>(), Array.Empty<long>()).Summary;
        game.Result = result;
        game.Color = color;
        Assert.Equal(expected, MyGamesTexts.Result(game));
    }

    [Theory]
    [InlineData(1200, 1216, "+16")]
    [InlineData(1200, 1184, "-16")]
    [InlineData(1200, 1200, "+0")]
    public void ARow_HasTheChangeOfElo(int before, int after, string expected)
    {
        SavedMatchSummaryPayload game = Match(Array.Empty<string>(), Array.Empty<long>()).Summary;
        game.Elo = new EloChangePayload { Before = before, After = after };
        Assert.Equal(expected, MyGamesTexts.EloChange(game));
        Assert.Equal("vs Anna (1210)", MyGamesTexts.Opponent(game));
        Assert.Equal("Black", MyGamesTexts.Color(game));
    }

    [Fact]
    public void TheYear_IsWrittenOnlyIfItIsNotThisOne()
    {
        var date = new DateTime(2026, 12, 8);
        Assert.Equal("8 Dec", MyGamesTexts.Date(date, new DateTime(2026, 12, 29)));
        Assert.Equal("8 Dec 2026", MyGamesTexts.Date(date, new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void Texts_SayWhyThereAreNoRows()
    {
        var none = new MyGamesPayload { Games = Array.Empty<SavedMatchSummaryPayload>() };
        var one = new MyGamesPayload { Games = new[] { Match(Array.Empty<string>(), Array.Empty<long>()).Summary } };

        Assert.Equal(MyGamesTexts.NotConnected, MyGamesTexts.Message(false, QueryState.Failed, null));
        Assert.Equal(MyGamesTexts.Failed, MyGamesTexts.Message(true, QueryState.Failed, null));
        Assert.Equal(MyGamesTexts.Loading, MyGamesTexts.Message(true, QueryState.Loading, null));
        Assert.Equal(MyGamesTexts.Empty, MyGamesTexts.Message(true, QueryState.Loaded, none));
        Assert.Null(MyGamesTexts.Message(true, QueryState.Loaded, one));
        Assert.Null(MyGamesTexts.Message(false, QueryState.Loaded, one));
    }

    // Lost on time as Black.
    private static SavedMatchPayload Match(string[] moves, long[] msLeft) => new()
    {
        Summary = new SavedMatchSummaryPayload
        {
            MatchId = "m", Color = MatchColors.Black, OpponentName = "Anna", OpponentElo = 1210,
            Result = GameResults.White, Reason = GameOverReasons.Timeout,
            Elo = new EloChangePayload { Before = 1200, After = 1184 }, EndedAt = 0
        },
        StartFen = Variant.Standard.StartFen,
        Moves = moves.Select((move, i) => new PlayedMovePayload
        {
            From = move[..(move.Length / 2)], To = move[(move.Length / 2)..], MsLeft = msLeft[i]
        }).ToList(),
        Times = new SavedMatchTimesPayload { InitialSeconds = 300, WhiteMsLeft = 290_000, BlackMsLeft = 0 }
    };

    // White has 1300 before the match and gets 10 points; Black has 1100 and loses them.
    private static Task AddMatchAsync(
        RunningServer server, string id, string white, string black, string result, DateTimeOffset ended,
        string moves = "", string? startFen = null, MatchTimes? times = null) => server.QueryAsync(async db =>
    {
        User whiteUser = await FindOrAddAsync(db, white);
        User blackUser = await FindOrAddAsync(db, black);
        await db.SaveChangesAsync();
        var match = new FinishedMatch(
            id, whiteUser.Id, blackUser.Id, result, GameOverReasons.Resignation, startFen, moves,
            ended.AddMinutes(-5), ended, times);
        db.Matches.Add(new MatchRecord(match, 1300, 1100, 1310, 1090));
        return await db.SaveChangesAsync();
    });

    private static async Task<User> FindOrAddAsync(ChessDbContext db, string name)
    {
        string normalized = AccountNormalizer.Username(name);
        User? user = await db.Users.SingleOrDefaultAsync(u => u.UsernameNormalized == normalized);
        if (user == null)
        {
            user = new User(name, normalized + "@example.com", Ended);
            db.Users.Add(user);
        }

        return user;
    }

    private static Task<SavedMatchPayload> FindAsync(ClientWebSocket client, string matchId) =>
        AskAsync<SavedMatchPayload>(client, MessageTypes.SavedMatchRequest, MessageTypes.SavedMatch,
            new SavedMatchRequestPayload { MatchId = matchId });

    private static async Task<T> AskAsync<T>(
        ClientWebSocket client, string request, string reply, object? payload = null) where T : class
    {
        string id = Guid.NewGuid().ToString("N");
        await client.SendTextAsync(ProtocolCodec.Encode(request, id, payload));
        MessageEnvelope message = await ReadUntilAsync(client, reply);
        Assert.Equal(id, message.Id);
        return Read<T>(message);
    }

    private static T Read<T>(MessageEnvelope message) where T : class
    {
        Assert.True(ProtocolCodec.TryReadPayload(message, out T payload));
        return payload;
    }

    private static async Task<MessageEnvelope> ReadUntilAsync(ClientWebSocket client, string type)
    {
        while (true)
        {
            MessageEnvelope message = await client.ReceiveMessageAsync();
            if (message.Type == type) return message;
        }
    }
}
