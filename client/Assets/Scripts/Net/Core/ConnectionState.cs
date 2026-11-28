// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

namespace ChessClient.Net
{
    public enum ConnectionState
    {
        Disconnected,
        Connecting,
        Connected,
        WaitingToReconnect
    }
}
