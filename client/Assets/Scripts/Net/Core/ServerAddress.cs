// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Globalization;
using System.IO;

namespace ChessClient.Net
{
    /// <summary>
    /// Where the server is: its WebSocket endpoint and its HTTP address for the login requests.
    /// <c>https://host</c> or <c>https://host:port</c> uses encrypted connections, as a tunnel needs.
    /// <c>host</c> or <c>host:port</c> uses plain ones, for this PC and the local network.
    /// </summary>
    public sealed class ServerAddress
    {
        public const string DefaultHost = "localhost";
        public const int DefaultPort = 5260;
        public const string Option = "-server";

        /// <summary>The configuration file. It is next to the game's .exe and holds only the address.</summary>
        public const string FileName = "server.txt";

        private const string SecurePrefix = "https://";
        private const int DefaultSecurePort = 443;
        private const int LongestQuote = 80;

        private ServerAddress(bool secure, string host, int port)
        {
            // The usual port is left out, so that the same server always gives the same text.
            string authority = secure && port == DefaultSecurePort ? host : $"{host}:{port}";
            Socket = (secure ? "wss://" : "ws://") + authority + "/ws";
            Http = (secure ? "https://" : "http://") + authority;
        }

        public static ServerAddress Default { get; } = new ServerAddress(false, DefaultHost, DefaultPort);

        /// <summary>For example ws://localhost:5260/ws or wss://chess.example.com/ws.</summary>
        public string Socket { get; }

        /// <summary>
        /// For example http://localhost:5260, with no slash at the end: a saved login is kept for
        /// exactly this text.
        /// </summary>
        public string Http { get; }

        /// <summary>
        /// Takes the address from <c>-server</c> on the command line, else from the file, else
        /// <see cref="Default"/>. A value that cannot be read is never replaced by another one:
        /// the player would be told that the wrong server does not answer.
        /// </summary>
        /// <param name="args">All the arguments, as Environment.GetCommandLineArgs gives them.</param>
        /// <param name="file">The path of the file, which may not exist. Null to use no file.</param>
        /// <param name="problem">What to tell the player when this returns null. Otherwise null.</param>
        public static ServerAddress Choose(string[] args, string file, out string problem)
        {
            problem = null;

            for (int i = 0; args != null && i < args.Length; i++)
            {
                if (!string.Equals(args[i], Option, StringComparison.OrdinalIgnoreCase)) continue;

                return Read(i + 1 < args.Length ? args[i + 1] : "", $"after \"{Option}\"", out problem);
            }

            if (file == null || !File.Exists(file)) return Default;

            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                problem = $"The file {FileName} could not be opened. Close other programs that use it, " +
                          "then start the game again.";
                return null;
            }

            return Read(text, "in " + FileName, out problem);
        }

        /// <summary>Reads "https://host[:port]" or "host[:port]". One slash at the end is ignored.</summary>
        public static bool TryParse(string text, out ServerAddress address)
        {
            address = null;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string host = text.Trim();
            bool secure = host.StartsWith(SecurePrefix, StringComparison.OrdinalIgnoreCase);
            if (secure) host = host.Substring(SecurePrefix.Length);
            // Copied from a browser, an address ends with one.
            if (host.EndsWith("/", StringComparison.Ordinal)) host = host.Substring(0, host.Length - 1);

            int port = secure ? DefaultSecurePort : DefaultPort;
            int colon = host.LastIndexOf(':');
            if (colon >= 0)
            {
                if (!int.TryParse(host.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port)
                    || port < 1 || port > 65535)
                {
                    return false;
                }

                host = host.Substring(0, colon);
            }

            if (Uri.CheckHostName(host) == UriHostNameType.Unknown) return false;

            address = new ServerAddress(secure, host.ToLowerInvariant(), port);
            return true;
        }

        private static ServerAddress Read(string text, string where, out string problem)
        {
            if (TryParse(text, out ServerAddress address))
            {
                problem = null;
                return address;
            }

            string found = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (found.Length > LongestQuote) found = found.Substring(0, LongestQuote) + "...";

            problem = (found.Length == 0
                          ? $"The server address {where} is missing."
                          : $"The server address {where} is not valid: {found}") +
                      "\nIt must look like https://chess.example.com or 192.168.1.20:5260. " +
                      "Correct it, then start the game again.";
            return null;
        }
    }
}
