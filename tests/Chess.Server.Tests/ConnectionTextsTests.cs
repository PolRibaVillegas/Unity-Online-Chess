using ChessClient.Net;

namespace Chess.Server.Tests;

public class ConnectionTextsTests
{
    [Theory]
    [InlineData(ConnectionState.Connecting, false, "Logging in...")]
    [InlineData(ConnectionState.WaitingToReconnect, false, "Cannot reach the server. Trying again...")]
    [InlineData(ConnectionState.Disconnected, true,
        "Cannot reach the server. Check your internet connection or try again later.\nYour saved login was kept.")]
    // Before the first attempt, or while a refusal is being handled: nothing to blame on the network.
    [InlineData(ConnectionState.Disconnected, false, "Logging in...")]
    public void Start_SaysWhatIsHappening(ConnectionState state, bool gaveUp, string expected) =>
        Assert.Equal(expected, ConnectionTexts.Start(state, gaveUp));

    [Theory]
    [InlineData(ConnectionState.Connected, false, false, "Server: Connected")]
    [InlineData(ConnectionState.Connecting, false, false, "Server: Connecting...")]
    [InlineData(ConnectionState.WaitingToReconnect, false, false, "Cannot reach the server. Trying again...")]
    [InlineData(ConnectionState.WaitingToReconnect, true, false, "Server: Reconnecting (in a match)")]
    [InlineData(ConnectionState.Disconnected, false, true,
        "Cannot reach the server. Check your internet connection or try again later.")]
    [InlineData(ConnectionState.Disconnected, false, false, "Server: Not connected")]
    public void Panel_SaysWhatIsHappening(ConnectionState state, bool inMatch, bool gaveUp, string expected) =>
        Assert.Equal(expected, ConnectionTexts.Panel(state, inMatch, gaveUp));

    [Fact]
    public void WrongVersion_SaysWhichSideIsOld()
    {
        Assert.Contains("Please update", ConnectionTexts.WrongVersion(DisconnectCause.ClientOutdated));
        Assert.Contains("server has not been updated", ConnectionTexts.WrongVersion(DisconnectCause.ServerOutdated));
    }

    [Fact]
    public void EveryCause_HasAtMostOneMessage()
    {
        // A refused version keeps the login, so it must not also send the player to the login screen.
        foreach (DisconnectCause cause in Enum.GetValues<DisconnectCause>())
        {
            Assert.False(ConnectionTexts.WrongVersion(cause) != null && LoginTexts.LoginEnded(cause) != null);
        }
    }
}
