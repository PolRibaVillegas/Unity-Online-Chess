using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;
using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>The player's last match on the PC: its file, whose it is, and when the server is asked.</summary>
public sealed class LastGameTests : IDisposable
{
    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "chess-last-game-tests", Guid.NewGuid().ToString("N"));

    private readonly List<string> _problems = new();
    private readonly List<(string Type, string? MatchId)> _sent = new();
    private MessageRouter _router = null!;
    private bool _connected = true;
    private bool _loginSaved = true;

    private string FilePath => Path.Combine(_folder, "last-game.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void AfterConnecting_TheLastMatchIsAskedForAndKept()
    {
        LastGame last = Start();
        last.Begin("token");
        int changes = 0;
        last.Changed += () => changes++;

        last.OnConnectionStateChanged(ConnectionState.Connected);
        Assert.Equal((MessageTypes.MyGamesRequest, null), Assert.Single(_sent));
        ReplyList("new", "old");
        Assert.Equal((MessageTypes.SavedMatchRequest, "new"), _sent[1]);
        Assert.False(last.Exists);
        ReplyMatch("new");

        Assert.True(last.Exists);
        Assert.Equal(1, changes);
        SavedGame game = last.Open();
        Assert.Equal(("new", 0, 2), (game.Summary.MatchId, game.Line.Ply, game.Line.MainLine.Count));
        Assert.Equal(300, game.Clocks.SecondsLeft(PlayerColor.White, game.Line));
        Assert.Equal(FilePath, Assert.Single(Directory.GetFiles(_folder)));
        Assert.Empty(_problems);
    }

    [Fact]
    public void AfterARestart_TheMatchIsThereWithoutAConnection_WithEverything()
    {
        Saved("token", "m");

        LastGame restarted = Start();
        _connected = false;
        restarted.Restore("token");

        SavedGame game = restarted.Open();
        Assert.Equal("m", game.Summary.MatchId);
        Assert.Equal("You lose\nTime ran out\nElo 1184 (-16)", game.Status);
        game.Line.GoToEnd();
        Assert.Equal("e5", game.Line.MainLine[1].San);
        Assert.Equal(0, game.Clocks.SecondsLeft(PlayerColor.Black, game.Line));
        Assert.Empty(_problems);
    }

    [Fact]
    public void EachReplay_StartsAtTheBeginning()
    {
        LastGame last = Saved("token", "m");
        last.Open().Line.GoToEnd();

        Assert.Equal(0, last.Open().Line.Ply);
    }

    [Fact]
    public void AMatchThatIsAlreadyHere_IsNotAskedForAgain()
    {
        Saved("token", "m");
        LastGame last = Start();
        last.Restore("token");

        last.Update();
        ReplyList("m");
        Assert.Equal(MessageTypes.MyGamesRequest, Assert.Single(_sent).Type);

        // One more match was played.
        last.Update();
        ReplyList("next", "m");
        ReplyMatch("next");
        Assert.Equal("next", last.Open().Summary.MatchId);
    }

    [Fact]
    public void TheServerHasTheFinalWord_AlsoWhenThereIsNoMatch()
    {
        LastGame last = Saved("token", "m");

        last.Update();
        ReplyList();

        Assert.False(last.Exists);
        Assert.Null(last.Open());
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void WithoutAnAnswer_TheMatchStays()
    {
        LastGame last = Saved("token", "m");

        _connected = false;
        last.Update();
        _connected = true;
        last.Update();
        Receive(MessageTypes.Error, new ErrorPayload { Code = ErrorCodes.Unavailable, Message = "Later." });
        last.Update();
        ReplyList("next");
        last.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        ReplyMatch("next");

        Assert.Equal("m", last.Open().Summary.MatchId);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void AMatchThatMakesNoSense_DoesNotReplaceTheOneHere()
    {
        LastGame last = Saved("token", "m");

        last.Update();
        ReplyList("bad");
        SavedMatchPayload bad = Match("bad");
        bad.Moves[0].To = "e5";
        Receive(MessageTypes.SavedMatch, bad);

        Assert.Equal("m", last.Open().Summary.MatchId);
        Assert.Single(_problems);
    }

    [Fact]
    public void LoggingOut_RemovesIt()
    {
        LastGame last = Saved("token", "m");
        // As if an earlier save had stopped before swapping the file in.
        File.Copy(FilePath, FilePath + ".tmp");

        last.End(keepFile: false);

        Assert.False(last.Exists);
        Assert.Empty(Directory.GetFiles(_folder));

        // Nobody is logged in.
        _sent.Clear();
        last.Update();
        Assert.Empty(_sent);
    }

    [Fact]
    public void AReplyAfterLoggingOut_IsNotKept()
    {
        LastGame last = Start();
        last.Begin("token");
        last.Update();
        ReplyList("m");
        last.End(keepFile: false);
        ReplyMatch("m");

        Assert.False(last.Exists);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void ALoginThatStaysSaved_KeepsTheFile()
    {
        LastGame last = Saved("token", "m");

        last.End(keepFile: true);

        Assert.False(last.Exists);
        last.Restore("token");
        Assert.True(last.Exists);
    }

    [Fact]
    public void AnotherLogin_NeverSeesIt()
    {
        Saved("token", "m");

        // As when another copy of the game saved the match of its own login.
        LastGame other = Start();
        other.Restore("other");
        Assert.False(other.Exists);
        other.End(keepFile: false);
        Assert.True(File.Exists(FilePath));

        // A new login takes the place of the saved one.
        other.Begin("other");
        Assert.False(other.Exists);
        Assert.False(File.Exists(FilePath));
        Assert.Empty(_problems);
    }

    [Fact]
    public void ACopyWhoseLoginIsNotTheSavedOne_LeavesTheFileAlone()
    {
        Saved("saved", "m");
        LastGame other = Start();
        other.Restore("other");
        _loginSaved = false;

        other.Update();
        ReplyList();
        other.Update();
        ReplyList("theirs");
        ReplyMatch("theirs");

        Assert.Equal("theirs", other.Open().Summary.MatchId);
        LastGame restarted = Start();
        restarted.Restore("saved");
        Assert.Equal("m", restarted.Open().Summary.MatchId);
    }

    [Fact]
    public void TheFile_DoesNotHaveTheToken()
    {
        Saved("secret-token", "m");
        Assert.DoesNotContain("secret-token", File.ReadAllText(FilePath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"login\":\"x\",\"match\":null}")]
    [InlineData("{\"login\":\"x\",\"match\":{}}")]
    public void ADamagedFile_IsReportedAndIgnored_AndReplaced(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, content);
        LastGame last = Start();

        last.Restore("token");
        Assert.False(last.Exists);
        Assert.Single(_problems);

        last.Update();
        ReplyList("m");
        ReplyMatch("m");
        LastGame restarted = Start();
        restarted.Restore("token");
        Assert.True(restarted.Exists);
    }

    [Fact]
    public void WhenItCannotBeSaved_ItIsStillShown()
    {
        // A folder in the place of the file.
        Directory.CreateDirectory(FilePath);
        LastGame last = Start();
        last.Restore("token");
        last.Update();
        ReplyList("m");
        ReplyMatch("m");

        Assert.True(last.Exists);
        Assert.NotEmpty(_problems);
    }

    [Theory]
    [InlineData(true, true, "My games")]
    [InlineData(true, false, "My games")]
    [InlineData(false, true, "My last game")]
    [InlineData(false, false, "My games")]
    public void TheCaption_SaysWhatTheBoardOpens(bool isConnected, bool hasLastGame, string expected) =>
        Assert.Equal(expected, MyGamesTexts.BoardCaption(isConnected, hasLastGame));

    // A new start of the game.
    private LastGame Start()
    {
        _sent.Clear();
        _router = new MessageRouter(_problems.Add);
        return new LastGame(FilePath, () => _loginSaved, _router, Send, _problems.Add);
    }

    private LastGame Saved(string token, string matchId)
    {
        LastGame last = Start();
        last.Begin(token);
        last.Update();
        ReplyList(matchId);
        ReplyMatch(matchId);
        Assert.True(File.Exists(FilePath));
        return last;
    }

    private string? Send(string type, object? payload)
    {
        if (!_connected) return null;

        _sent.Add((type, (payload as SavedMatchRequestPayload)?.MatchId));
        return "r" + _sent.Count;
    }

    private void ReplyList(params string[] matchIds) => Receive(
        MessageTypes.MyGames, new MyGamesPayload { Games = matchIds.Select(id => Match(id).Summary).ToArray() });

    private void ReplyMatch(string matchId) => Receive(MessageTypes.SavedMatch, Match(matchId));

    // The reply to the latest request.
    private void Receive(string type, object payload)
    {
        Assert.True(ProtocolCodec.TryDecode(
            ProtocolCodec.Encode(type, "r" + _sent.Count, payload), out MessageEnvelope envelope, out string error), error);
        _router.Dispatch(envelope);
    }

    // Lost on time as Black.
    private static SavedMatchPayload Match(string id) => new()
    {
        Summary = new SavedMatchSummaryPayload
        {
            MatchId = id, Color = MatchColors.Black, OpponentName = "Anna", OpponentElo = 1210,
            Result = GameResults.White, Reason = GameOverReasons.Timeout,
            Elo = new EloChangePayload { Before = 1200, After = 1184 }, EndedAt = 0
        },
        StartFen = Variant.Standard.StartFen,
        Moves = new List<PlayedMovePayload>
        {
            new() { From = "e2", To = "e4", MsLeft = 299_000 }, new() { From = "e7", To = "e5", MsLeft = 298_000 }
        },
        Times = new SavedMatchTimesPayload { InitialSeconds = 300, WhiteMsLeft = 290_000, BlackMsLeft = 0 }
    };
}
