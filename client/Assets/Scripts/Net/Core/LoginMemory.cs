// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.IO;
using Chess.Protocol;
using Newtonsoft.Json;

namespace ChessClient.Net
{
    /// <summary>
    /// The current login's session token, in memory and in a file, so that the next start can use it.
    /// The file is not encrypted. File problems are reported and never thrown, and no report
    /// contains the token.
    /// </summary>
    public sealed class LoginMemory
    {
        private readonly string _path;
        private readonly string _server;
        private readonly Action<string> _reportProblem;

        private string _token;

        // A crash while saving can leave it behind, token and all.
        private string TemporaryPath => WholeFile.TemporaryPath(_path);

        /// <param name="server">The server in use. A login saved for another one is not used.</param>
        public LoginMemory(string path, string server, Action<string> reportProblem)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _server = server ?? throw new ArgumentNullException(nameof(server));
            _reportProblem = reportProblem ?? throw new ArgumentNullException(nameof(reportProblem));
        }

        /// <summary>True from a new or restored login until it is forgotten or ended.</summary>
        public bool HasLogin => _token != null;

        /// <summary>
        /// Whether the next start would use the current login. False if it could not be saved, or if
        /// another copy of the game has saved its own login since.
        /// </summary>
        public bool IsSaved()
        {
            if (_token == null) return false;

            try
            {
                return File.Exists(_path)
                    && ProtocolCodec.TryDecodeBody(File.ReadAllText(_path), out SavedLogin saved)
                    && saved.Token == _token;
            }
            catch (Exception exception) when (IsFileProblem(exception))
            {
                return false;
            }
        }

        /// <summary>Returns the saved token and takes it as the current login, or returns null.</summary>
        public string Restore()
        {
            SavedLogin saved = null;
            try
            {
                if (!File.Exists(_path)) return null;

                if (!ProtocolCodec.TryDecodeBody(File.ReadAllText(_path), out saved)
                    || string.IsNullOrEmpty(saved.Token))
                {
                    _reportProblem("The saved login is damaged and was ignored.");
                    return null;
                }
            }
            catch (Exception exception) when (IsFileProblem(exception))
            {
                _reportProblem("The saved login could not be read: " + exception.Message);
                return null;
            }

            if (saved.Server != _server) return null;

            _token = saved.Token;
            return _token;
        }

        /// <summary>
        /// Takes a new login and saves it. If saving fails, the login still works until the game
        /// closes, and an older saved login is removed so that it cannot come back instead.
        /// </summary>
        public void Remember(string token, long expiresAt)
        {
            if (string.IsNullOrEmpty(token)) throw new ArgumentException("A session token is needed.", nameof(token));

            _token = token;
            try
            {
                WholeFile.Write(
                    _path,
                    ProtocolCodec.EncodeBody(
                        new SavedLogin { Server = _server, Token = token, ExpiresAt = expiresAt }));
            }
            catch (Exception exception) when (IsFileProblem(exception))
            {
                _reportProblem(
                    "The login could not be saved, so the next start will ask again: " + exception.Message);
                Delete(TemporaryPath);
                Delete(_path);
            }
        }

        /// <summary>
        /// For a logout by the player. Removes the saved login and returns the token, so that the
        /// server can be told. Returns null when there is no current login.
        /// </summary>
        public string Forget()
        {
            string token = _token;
            _token = null;
            if (token != null) DeleteSaved(token);

            return token;
        }

        /// <summary>
        /// For a login that the server ended. After <see cref="DisconnectCause.Replaced"/> the session
        /// is still valid, so the saved login stays for the next start.
        /// </summary>
        public void ServerEnded(DisconnectCause cause)
        {
            string token = _token;
            _token = null;
            if (token != null && cause != DisconnectCause.Replaced) DeleteSaved(token);
        }

        private void DeleteSaved(string token)
        {
            DeleteUnlessAnothers(_path, token);
            DeleteUnlessAnothers(TemporaryPath, token);
        }

        // Another copy of the game may have saved its own login since. That one is left alone.
        private void DeleteUnlessAnothers(string path, string token)
        {
            try
            {
                if (!File.Exists(path)) return;

                if (ProtocolCodec.TryDecodeBody(File.ReadAllText(path), out SavedLogin saved)
                    && saved.Token != token)
                {
                    return;
                }
            }
            // When the file cannot be read, removing it is the safe choice.
            catch (Exception exception) when (IsFileProblem(exception))
            {
                _reportProblem("The saved login could not be read: " + exception.Message);
            }

            Delete(path);
        }

        private void Delete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception exception) when (IsFileProblem(exception))
            {
                _reportProblem($"The file \"{path}\" could not be deleted: {exception.Message}");
            }
        }

        private static bool IsFileProblem(Exception exception) => WholeFile.IsProblem(exception);

        private sealed class SavedLogin
        {
            [JsonProperty("server", Required = Required.Always)]
            public string Server { get; set; }

            [JsonProperty("token", Required = Required.Always)]
            public string Token { get; set; }

            /// <summary>For information only: the server decides whether the session has ended.</summary>
            [JsonProperty("expiresAt", Required = Required.Always)]
            public long ExpiresAt { get; set; }
        }
    }
}
