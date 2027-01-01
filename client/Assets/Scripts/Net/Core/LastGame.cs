// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Newtonsoft.Json;

namespace ChessClient.Net
{
    /// <summary>
    /// The player's last finished match, in memory and in a file, so that it can be shown and replayed
    /// without a connection. The server has the final word: it is asked after every connection and
    /// after every match. The file belongs to one login, and goes away with it. File problems are
    /// reported and never thrown. It must live as long as the connection.
    /// </summary>
    public sealed class LastGame : IDisposable
    {
        private readonly string _path;
        private readonly Func<bool> _isLoginSaved;
        private readonly Action<string> _reportProblem;
        private readonly ServerQuery<MyGamesPayload> _list;
        private readonly ServerQuery<SavedMatchPayload> _find;

        // Which login the match belongs to. Null while there is none.
        private string _login;
        private SavedMatchPayload _match;

        /// <param name="isLoginSaved">
        /// Whether the next start would use the current login. If not, the file is for the login of
        /// another copy of the game, and is left alone. <c>LoginMemory.IsSaved</c> fits.
        /// </param>
        /// <param name="send">Sends a message and returns its id, or null when nothing was sent.</param>
        public LastGame(
            string path, Func<bool> isLoginSaved,
            MessageRouter router, Func<string, object, string> send, Action<string> reportProblem)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _isLoginSaved = isLoginSaved ?? throw new ArgumentNullException(nameof(isLoginSaved));
            _reportProblem = reportProblem ?? throw new ArgumentNullException(nameof(reportProblem));
            _list = new ServerQuery<MyGamesPayload>(
                router, send, reportProblem, MessageTypes.MyGamesRequest, MessageTypes.MyGames);
            _find = new ServerQuery<SavedMatchPayload>(
                router, send, reportProblem, MessageTypes.SavedMatchRequest, MessageTypes.SavedMatch);
            _list.Changed += OnList;
            _find.Changed += OnFound;
        }

        /// <summary>Whether there is a match to show.</summary>
        public bool Exists => _match != null;

        /// <summary>Raised after the match changed.</summary>
        public event Action Changed;

        /// <summary>Returns the match, ready to be replayed from its start, or null. Each call returns a new one.</summary>
        public SavedGame Open() => _match == null ? null : SavedGame.Create(_match);

        /// <summary>For a login that was saved before: takes the match in the file, if it belongs to it.</summary>
        public void Restore(string token)
        {
            _login = LoginOf(token);
            Set(Read());
        }

        /// <summary>For a new login. It takes the place of the saved one, so an older match is removed.</summary>
        public void Begin(string token)
        {
            _login = LoginOf(token);
            Delete();
            Set(null);
        }

        /// <summary>For a login that ended.</summary>
        /// <param name="keepFile">Whether the login stays saved for the next start.</param>
        public void End(bool keepFile)
        {
            // Another copy of the game may have saved the match of its own login since. That one is left alone.
            if (!keepFile && _login != null && !IsAnothers()) Delete();

            _login = null;
            Set(null);
        }

        /// <summary>Asks the server for the last match. Without a connection, nothing changes.</summary>
        public void Update()
        {
            if (_login != null) _list.Load();
        }

        /// <summary>Tells it how the connection changed.</summary>
        public void OnConnectionStateChanged(ConnectionState state)
        {
            _list.OnConnectionStateChanged(state);
            _find.OnConnectionStateChanged(state);
            if (state == ConnectionState.Connected) Update();
        }

        /// <summary>Stops listening to the router.</summary>
        public void Dispose()
        {
            _list.Dispose();
            _find.Dispose();
        }

        private void OnList()
        {
            if (_login == null || _list.State != QueryState.Loaded) return;

            SavedMatchSummaryPayload[] games = _list.Result.Games;
            if (games.Length == 0)
            {
                if (_isLoginSaved()) Delete();
                if (_match != null) Set(null);
            }
            // A finished match never changes.
            else if (_match == null || games[0].MatchId != _match.Summary.MatchId)
            {
                _find.Load(new SavedMatchRequestPayload { MatchId = games[0].MatchId });
            }
        }

        private void OnFound()
        {
            if (_login == null || _find.State != QueryState.Loaded) return;

            SavedMatchPayload match = _find.Result;
            if (SavedGame.Create(match) == null)
            {
                _reportProblem("The last match makes no sense and was ignored.");
                return;
            }

            if (_isLoginSaved()) Save(match);
            Set(match);
        }

        private void Set(SavedMatchPayload match)
        {
            _match = match;
            Changed?.Invoke();
        }

        private SavedMatchPayload Read()
        {
            try
            {
                if (!File.Exists(_path)) return null;

                if (!ProtocolCodec.TryDecodeBody(File.ReadAllText(_path), out SavedFile saved)
                    || SavedGame.Create(saved.Match) == null)
                {
                    _reportProblem("The saved last match is damaged and was ignored.");
                    return null;
                }

                return saved.Login == _login ? saved.Match : null;
            }
            catch (Exception exception) when (WholeFile.IsProblem(exception))
            {
                _reportProblem("The saved last match could not be read: " + exception.Message);
                return null;
            }
        }

        private void Save(SavedMatchPayload match)
        {
            try
            {
                WholeFile.Write(_path, ProtocolCodec.EncodeBody(new SavedFile { Login = _login, Match = match }));
            }
            catch (Exception exception) when (WholeFile.IsProblem(exception))
            {
                _reportProblem("The last match could not be saved: " + exception.Message);
                // An older one must not come back instead.
                Delete();
            }
        }

        private bool IsAnothers()
        {
            try
            {
                return File.Exists(_path)
                    && ProtocolCodec.TryDecodeBody(File.ReadAllText(_path), out SavedFile saved)
                    && saved.Login != _login;
            }
            // When the file cannot be read, removing it is the safe choice.
            catch (Exception exception) when (WholeFile.IsProblem(exception))
            {
                return false;
            }
        }

        private void Delete()
        {
            foreach (string path in new[] { _path, WholeFile.TemporaryPath(_path) })
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                }
                catch (Exception exception) when (WholeFile.IsProblem(exception))
                {
                    _reportProblem($"The file \"{path}\" could not be deleted: {exception.Message}");
                }
            }
        }

        // The token itself must not be in a second file, so the login is recognized by its hash.
        private static string LoginOf(string token)
        {
            using (SHA256 hash = SHA256.Create())
            {
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(token)));
            }
        }

        private sealed class SavedFile
        {
            [JsonProperty("login", Required = Required.Always)]
            public string Login { get; set; }

            [JsonProperty("match", Required = Required.Always)]
            public SavedMatchPayload Match { get; set; }
        }
    }
}
