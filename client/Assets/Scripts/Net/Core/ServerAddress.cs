// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;

namespace ChessClient.Net
{
    /// <summary>
    /// Where the server is: its WebSocket endpoint and its HTTP address for the login requests.
    /// By default it is this PC. For testing with another machine, the game can be started with
    /// <c>-server host</c> or <c>-server host:port</c>, for example <c>client.exe -server 192.168.1.20:5260</c>.
    /// A configuration file replaces this in Phase 10.
    /// </summary>
    public sealed class ServerAddress
    {
        public const string DefaultHost = "localhost";
        public const int DefaultPort = 5260;
        public const string Option = "-server";

        private ServerAddress(string host, int port)
        {
            Host = host;
            Port = port;
            Socket = $"ws://{host}:{port}/ws";
            Http = $"http://{host}:{port}";
        }

        public static ServerAddress Default { get; } = new ServerAddress(DefaultHost, DefaultPort);

        public string Host { get; }

        public int Port { get; }

        /// <summary>For example ws://localhost:5260/ws.</summary>
        public string Socket { get; }

        /// <summary>
        /// For example http://localhost:5260, with no slash at the end: a saved login is kept for
        /// exactly this text.
        /// </summary>
        public string Http { get; }

        /// <summary>
        /// Reads <c>-server host[:port]</c> from the command line. Returns <see cref="Default"/> without it.
        /// A value that cannot be read is reported and ignored.
        /// </summary>
        /// <param name="args">All the arguments, as Environment.GetCommandLineArgs gives them.</param>
        public static ServerAddress FromCommandLine(string[] args, Action<string> reportProblem)
        {
            if (args == null) return Default;

            for (int i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], Option, StringComparison.OrdinalIgnoreCase)) continue;

                if (i + 1 < args.Length && TryParse(args[i + 1], out ServerAddress address)) return address;

                reportProblem?.Invoke(
                    $"\"{Option}\" needs a value such as 192.168.1.20 or 192.168.1.20:5260. Using {Default.Host}.");
                return Default;
            }

            return Default;
        }

        /// <summary>Reads "host" or "host:port". No scheme or path.</summary>
        public static bool TryParse(string text, out ServerAddress address)
        {
            address = null;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string host = text.Trim();
            int port = DefaultPort;
            int colon = host.LastIndexOf(':');
            if (colon >= 0)
            {
                if (!int.TryParse(host.Substring(colon + 1), out port) || port < 1 || port > 65535) return false;
                host = host.Substring(0, colon);
            }

            if (Uri.CheckHostName(host) == UriHostNameType.Unknown) return false;

            address = new ServerAddress(host, port);
            return true;
        }
    }
}
