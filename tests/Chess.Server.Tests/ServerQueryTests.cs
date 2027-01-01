using Chess.Protocol;
using Chess.Protocol.Messages;
using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>The client's side of the leaderboard: asking for it, and what is shown.</summary>
public class ServerQueryTests
{
    private readonly List<string> _problems = new();
    private readonly List<string> _sent = new();
    private readonly MessageRouter _router;
    private readonly ServerQuery<LeaderboardPayload> _query;
    private bool _connected = true;
    private int _changes;

    public ServerQueryTests()
    {
        _router = new MessageRouter(_problems.Add);
        _query = new ServerQuery<LeaderboardPayload>(
            _router, Send, _problems.Add, MessageTypes.LeaderboardRequest, MessageTypes.Leaderboard);
        _query.Changed += () => _changes++;
    }

    [Fact]
    public void AReply_IsTheResult()
    {
        _query.Load();
        Assert.Equal(new[] { MessageTypes.LeaderboardRequest }, _sent);
        Assert.Equal(QueryState.Loading, _query.State);

        Reply("r1", Leaderboard(null, Entry(1, "Anna")));

        Assert.Equal(QueryState.Loaded, _query.State);
        Assert.Equal("Anna", Assert.Single(_query.Result.Entries).Username);
        Assert.Equal(2, _changes);
        Assert.Empty(_problems);
    }

    [Fact]
    public void OnlyTheReplyToTheLatestRequest_Counts()
    {
        _query.Load();
        _query.Load();

        Reply("r1", Leaderboard(null, Entry(1, "Old")));
        Assert.Equal(QueryState.Loading, _query.State);

        Reply("r2", Leaderboard(null, Entry(1, "New")));
        Assert.Equal("New", Assert.Single(_query.Result.Entries).Username);
    }

    [Fact]
    public void LoadingAgain_DropsTheEarlierResult()
    {
        _query.Load();
        Reply("r1", Leaderboard(null));

        _query.Load();

        Assert.Equal(QueryState.Loading, _query.State);
        Assert.Null(_query.Result);
    }

    [Fact]
    public void Refreshing_KeepsTheEarlierResult_UntilTheNewOneComes()
    {
        _query.Load();
        Reply("r1", Leaderboard(null, Entry(1, "Old")));

        _query.Refresh();
        // One at a time.
        _query.Refresh();
        Assert.Equal(2, _sent.Count);
        Assert.Equal(QueryState.Loaded, _query.State);
        Assert.Equal("Old", Assert.Single(_query.Result.Entries).Username);
        Assert.Equal(2, _changes);

        Reply("r2", Leaderboard(null, Entry(1, "New")));
        Assert.Equal("New", Assert.Single(_query.Result.Entries).Username);
        Assert.Equal(3, _changes);
    }

    [Fact]
    public void Refreshing_WithoutAConnection_Fails()
    {
        _query.Load();
        Reply("r1", Leaderboard(null, Entry(1, "Old")));
        _query.Refresh();
        _query.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        Assert.Equal(QueryState.Failed, _query.State);

        _connected = false;
        _query.Refresh();
        Assert.Equal(QueryState.Failed, _query.State);

        // It works again afterwards.
        _connected = true;
        _query.Refresh();
        Reply("r3", Leaderboard(null, Entry(1, "New")));
        Assert.Equal(QueryState.Loaded, _query.State);
    }

    [Fact]
    public void WithoutAConnection_ItFailsAtOnce()
    {
        _connected = false;
        _query.Load();
        Assert.Equal(QueryState.Failed, _query.State);
    }

    [Fact]
    public void ALostConnection_FailsWhatIsLoading_ButKeepsWhatIsLoaded()
    {
        _query.Load();
        _query.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        Assert.Equal(QueryState.Failed, _query.State);

        _query.Load();
        Reply("r2", Leaderboard(null));
        _query.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        Assert.Equal(QueryState.Loaded, _query.State);
    }

    [Fact]
    public void AnError_FailsOnlyItsOwnRequest()
    {
        _query.Load();
        var error = new ErrorPayload { Code = ErrorCodes.Unavailable, Message = "text" };

        Receive(MessageTypes.Error, "other", error);
        Assert.Equal(QueryState.Loading, _query.State);

        Receive(MessageTypes.Error, "r1", error);
        Assert.Equal(QueryState.Failed, _query.State);
        Assert.Contains(ErrorCodes.Unavailable, Assert.Single(_problems));
    }

    [Fact]
    public void AReplyThatCannotBeRead_Fails()
    {
        _query.Load();
        Receive(MessageTypes.Leaderboard, "r1", new object());
        Assert.Equal(QueryState.Failed, _query.State);
        Assert.Single(_problems);
    }

    [Fact]
    public void Texts_SayWhyThereAreNoRows()
    {
        Assert.Equal(LeaderboardTexts.NotLoggedIn, LeaderboardTexts.Message(false, false, QueryState.Failed, null));
        Assert.Equal(LeaderboardTexts.NotConnected, LeaderboardTexts.Message(true, false, QueryState.Failed, null));
        Assert.Equal(LeaderboardTexts.Loading, LeaderboardTexts.Message(true, true, QueryState.Loading, null));
        Assert.Equal(LeaderboardTexts.Failed, LeaderboardTexts.Message(true, true, QueryState.Failed, null));
        Assert.Equal(LeaderboardTexts.NoPlace,
            LeaderboardTexts.Message(true, true, QueryState.Loaded, Leaderboard(null)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rows_AreShown_AlsoWhenTheConnectionIsLostAfterwards(bool isConnected)
    {
        Assert.Null(LeaderboardTexts.Message(
            true, isConnected, QueryState.Loaded, Leaderboard(null, Entry(1, "Anna"))));
    }

    [Fact]
    public void You_AreMarkedInTheList_OrGoBelowIt()
    {
        LeaderboardEntryPayload anna = Entry(1, "Anna");
        LeaderboardEntryPayload bob = Entry(2, "Bob");

        LeaderboardPayload inside = Leaderboard(Entry(2, "Bob"), anna, bob);
        Assert.False(LeaderboardTexts.IsYou(inside, anna));
        Assert.True(LeaderboardTexts.IsYou(inside, bob));
        Assert.False(LeaderboardTexts.IsYouBelow(inside));

        Assert.True(LeaderboardTexts.IsYouBelow(Leaderboard(Entry(12, "Zoe"), anna, bob)));

        LeaderboardPayload unplaced = Leaderboard(null, anna, bob);
        Assert.False(LeaderboardTexts.IsYou(unplaced, anna));
        Assert.False(LeaderboardTexts.IsYouBelow(unplaced));
    }

    private string? Send(string type, object? payload)
    {
        if (!_connected) return null;

        _sent.Add(type);
        return "r" + _sent.Count;
    }

    private void Reply(string id, LeaderboardPayload leaderboard) => Receive(MessageTypes.Leaderboard, id, leaderboard);

    private void Receive(string type, string id, object payload)
    {
        Assert.True(ProtocolCodec.TryDecode(
            ProtocolCodec.Encode(type, id, payload), out MessageEnvelope envelope, out string error), error);
        _router.Dispatch(envelope);
    }

    private static LeaderboardPayload Leaderboard(LeaderboardEntryPayload? you, params LeaderboardEntryPayload[] entries) =>
        new() { Entries = entries, You = you };

    private static LeaderboardEntryPayload Entry(int place, string username) =>
        new() { Place = place, Username = username, Elo = 1200 };
}
