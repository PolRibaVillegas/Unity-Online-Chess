using Chess.Protocol;
using Chess.Protocol.Auth;
using Chess.Protocol.Messages;
using ChessClient.Net;
using ChessClient.Screens;
using System;
using System.Collections;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ChessClient.App
{
    /// <summary>
    /// The persistent object: it loads scenes and holds the state shared between them.
    /// It creates itself before the first scene, so Play works from any scene in the editor.
    /// </summary>
    public sealed class AppFlow : MonoBehaviour
    {
        public static AppFlow Instance { get; private set; }

        /// <summary>Closes the game. In the editor, it stops Play mode.</summary>
        public static void Quit()
        {
            if (Instance._quitting) return;

            Instance._quitting = true;
            Instance.StartCoroutine(QuitAfterSound());
        }

        // Otherwise the sound of the button would be cut.
        private static IEnumerator QuitAfterSound()
        {
            float limit = Time.realtimeSinceStartup + LongestQuitSeconds;
            while (GameSounds.IsButtonPressPlaying && Time.realtimeSinceStartup < limit) yield return null;

#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>Null while nobody is logged in.</summary>
        public PlayerSession Session { get; private set; }

        /// <summary>Where the server is. Not to be used while <see cref="ServerProblem"/> is set.</summary>
        public ServerAddress Server { get; private set; }

        /// <summary>
        /// What is wrong with the configured server address, or null. The login screen shows it,
        /// and nobody can log in until it is corrected and the game is started again.
        /// </summary>
        public string ServerProblem { get; private set; }

        /// <summary>The server connection. It stays across scene changes.</summary>
        public NetworkClient Network { get; private set; }

        /// <summary>The login requests.</summary>
        public AuthClient Auth { get; private set; }

        /// <summary>Searching for a match and the current match. It stays across scene changes.</summary>
        public MatchmakingClient Matchmaking { get; private set; }

        /// <summary>The game of the online match. It stays across scene changes.</summary>
        public OnlineGame Online { get; private set; }

        /// <summary>The match of other players that is being watched. It stays across scene changes.</summary>
        public WatchedGame Watched { get; private set; }

        /// <summary>The leaderboard, as last loaded. It stays across scene changes.</summary>
        public ServerQuery<LeaderboardPayload> Leaderboard { get; private set; }

        /// <summary>The best matches being played, as last loaded.</summary>
        public ServerQuery<LiveMatchesPayload> LiveMatches { get; private set; }

        /// <summary>The list of the player's finished matches, as last loaded.</summary>
        public ServerQuery<MyGamesPayload> MyGames { get; private set; }

        /// <summary>The finished match that was opened last.</summary>
        public ServerQuery<SavedMatchPayload> SavedMatch { get; private set; }

        /// <summary>The player's last finished match, also without a connection.</summary>
        public LastGame LastGame { get; private set; }

        /// <summary>The finished match that the Game scene must replay, or null. An online match goes first.</summary>
        public SavedGame SavedGameRequested { get; private set; }

        /// <summary>Whether <see cref="SavedGameRequested"/> was opened from the list, and goes back to it.</summary>
        public bool SavedGameIsFromList { get; private set; }

        /// <summary>
        /// True when the Game scene was opened for an online match, false for the local game.
        /// The Game scene reads it when it starts.
        /// </summary>
        public bool OnlineGameRequested { get; private set; }

        /// <summary>True if the Game scene must open as the analysis board. An online match goes first.</summary>
        public bool AnalysisRequested { get; private set; }

        /// <summary>True if the Game scene must show <see cref="Watched"/>. An online match goes first.</summary>
        public bool WatchRequested { get; private set; }

        /// <summary>Raised when the username or Elo of the current session is updated.</summary>
        public event Action SessionUpdated;

        // The current session token, and the file that keeps it for the next start.
        private LoginMemory _memory;

        // Why the server ended the last login, until the login screen shows it.
        private string _loginNotice;

        // Why the last match ended, until the main screen shows it.
        private string _matchNotice;

        // A saved login was accepted: the main screen opens at the end of the frame, unless a match
        // given back in the same batch of messages has opened the Game scene.
        private bool _mainPending;

        // However long the sound of the button is, the game closes after this time.
        private const float LongestQuitSeconds = 1.5f;

        private bool _quitting;

        // Coming back from a replay, until the main screen has opened the list again.
        private bool _myGamesPending;

        // Until a match is found or the search ends.
        private bool _searching;

        // The server refused this version of the game. Its screen stays until the game is closed.
        private bool _versionRefused;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (Instance != null) return;

            GameOptions.Apply();

            var host = new GameObject(nameof(AppFlow));
            Instance = host.AddComponent<AppFlow>();
            DontDestroyOnLoad(host);
            GameSounds.AddTo(host);

            // "-server", then server.txt next to the .exe, then this PC. The editor has no such file.
            string serverFile = Application.isEditor
                ? null
                : Path.Combine(Path.GetDirectoryName(Application.dataPath), ServerAddress.FileName);
            ServerAddress server = ServerAddress.Choose(
                Environment.GetCommandLineArgs(), serverFile, out string serverProblem);
            Instance.ServerProblem = serverProblem;
            Instance.Server = server ?? ServerAddress.Default;
            if (serverProblem != null)
                Debug.LogWarning("[Net] " + serverProblem);
            else if (Instance.Server != ServerAddress.Default)
                Debug.Log("[Net] Using the server at " + Instance.Server.Http + ".");

            // It connects only once there is a session token, which comes from the login screen.
            Instance.Network = host.AddComponent<NetworkClient>();
            Instance.Auth = new AuthClient(new Uri(Instance.Server.Http));

            // The editor has its own file, so it and a build can use different logins.
            // A login saved for another server is not used.
            string file = Application.isEditor ? "saved-login-editor.json" : "saved-login.json";
            Instance._memory = new LoginMemory(
                Path.Combine(Application.persistentDataPath, file),
                Instance.Server.Http,
                problem => Debug.LogWarning("[Login] " + problem));

            Instance.Matchmaking = new MatchmakingClient(
                Instance.Network.Messages, Instance.Network.Send, problem => Debug.LogWarning("[Matchmaking] " + problem));

            Instance.Online = new OnlineGame(
                Instance.Network.Messages, Instance.Network.Send,
                problem => Debug.LogWarning("[Game] " + problem), () => Time.realtimeSinceStartupAsDouble);

            Instance.Watched = new WatchedGame(
                Instance.Network.Messages, Instance.Network.Send,
                problem => Debug.LogWarning("[Watch] " + problem), () => Time.realtimeSinceStartupAsDouble);

            Instance.Leaderboard = new ServerQuery<LeaderboardPayload>(
                Instance.Network.Messages, Instance.Network.Send,
                problem => Debug.LogWarning("[Leaderboard] " + problem),
                MessageTypes.LeaderboardRequest, MessageTypes.Leaderboard);

            Instance.LiveMatches = new ServerQuery<LiveMatchesPayload>(
                Instance.Network.Messages, Instance.Network.Send,
                problem => Debug.LogWarning("[Live matches] " + problem),
                MessageTypes.LiveMatchesRequest, MessageTypes.LiveMatches);

            Instance.MyGames = new ServerQuery<MyGamesPayload>(
                Instance.Network.Messages, Instance.Network.Send,
                problem => Debug.LogWarning("[My games] " + problem),
                MessageTypes.MyGamesRequest, MessageTypes.MyGames);
            Instance.SavedMatch = new ServerQuery<SavedMatchPayload>(
                Instance.Network.Messages, Instance.Network.Send,
                problem => Debug.LogWarning("[My games] " + problem),
                MessageTypes.SavedMatchRequest, MessageTypes.SavedMatch);

            string lastGameFile = Application.isEditor ? "last-game-editor.json" : "last-game.json";
            Instance.LastGame = new LastGame(
                Path.Combine(Application.persistentDataPath, lastGameFile), Instance._memory.IsSaved,
                Instance.Network.Messages, Instance.Network.Send,
                problem => Debug.LogWarning("[Last game] " + problem));

            // The connection lives as long as this object, so these are never removed.
            // Matchmaking comes first, so that it has changed before anything else reacts to a lost connection.
            Instance.Network.StateChanged += Instance.Matchmaking.OnConnectionStateChanged;
            Instance.Network.StateChanged += Instance.Online.OnConnectionStateChanged;
            Instance.Network.StateChanged += Instance.Watched.OnConnectionStateChanged;
            Instance.Network.StateChanged += Instance.Leaderboard.OnConnectionStateChanged;
            Instance.Network.StateChanged += Instance.LiveMatches.OnConnectionStateChanged;
            Instance.Network.StateChanged += Instance.MyGames.OnConnectionStateChanged;
            Instance.Network.StateChanged += Instance.SavedMatch.OnConnectionStateChanged;
            Instance.Network.StateChanged += Instance.LastGame.OnConnectionStateChanged;
            Instance.Network.StateChanged += Instance.OnConnectionStateChanged;
            // The game starts before the scene changes, because "match_state" follows at once.
            Instance.Matchmaking.MatchFound += Instance.Online.Begin;
            Instance.Matchmaking.MatchFound += Instance.OnMatchFound;
            Instance.Matchmaking.Changed += Instance.OnMatchmakingChanged;
            Instance.Matchmaking.MatchEnded += Instance.OnMatchEnded;
            Instance.Matchmaking.MissedResult += Instance.OnMissedResult;
            Instance.Matchmaking.EloChanged += Instance.OnEloChanged;
            Instance.Watched.Started += Instance.OnWatchStarted;
            Instance.Watched.Refused += Instance.OnWatchRefused;
            // During a match, also a watched one, a lost connection is retried quickly and without a limit.
            Instance.Matchmaking.Changed += Instance.ChooseReconnecting;
            Instance.Watched.Changed += Instance.ChooseReconnecting;
            Instance.Network.Messages.On<AuthOkPayload>(MessageTypes.AuthOk, Instance.OnAuthenticated);
        }

        /// <summary>
        /// Starts logging in with the saved login, if there is one. <see cref="Session"/> is set and
        /// the main screen opens once the server accepts it.
        /// </summary>
        public bool TryRestoreLogin()
        {
            if (ServerProblem != null) return false;

            string token = _memory.Restore();
            if (token == null) return false;

            LastGame.Restore(token);
            Network.Connect(Server.Socket, token);
            return true;
        }

        /// <summary>
        /// Whether there is a login, also while the server has not accepted it yet and
        /// <see cref="Session"/> is still null.
        /// </summary>
        public bool HasLogin => _memory.HasLogin;

        /// <summary>
        /// Opens the main screen without a session, for what does not need the server. With a saved
        /// login, the connection is still tried in the background.
        /// </summary>
        public void PlayOffline() => GoToMain();

        /// <summary>Opens the main screen right away. The connection is made in the background.</summary>
        public void LogIn(LoginResult login)
        {
            _loginNotice = null;
            _matchNotice = null;
            Session = new PlayerSession(login.Username, login.Elo);
            _memory.Remember(login.Token, login.ExpiresAt);
            LastGame.Begin(login.Token);
            Network.Connect(Server.Socket, login.Token);
            GoToMain();
        }

        /// <summary>Returns the message for the login screen once, or null.</summary>
        public string TakeLoginNotice()
        {
            string notice = _loginNotice;
            _loginNotice = null;
            return notice;
        }

        /// <summary>Returns why the last match ended, once, or null.</summary>
        public string TakeMatchNotice()
        {
            string notice = _matchNotice;
            _matchNotice = null;
            return notice;
        }

        /// <summary>Raised when a notice for the main screen is stored. <see cref="TakeMatchNotice"/> reads it.</summary>
        public event Action MatchNoticeChanged;

        /// <summary>
        /// Stops following the online match while the connection is down, and opens the main screen.
        /// The match goes on on the server; if it is still there after reconnecting, it opens again.
        /// </summary>
        public void LeaveMatch()
        {
            if (!Matchmaking.LeaveMatch()) return;

            Online.Clear();
            GoToMain();
        }

        /// <summary>Leaves the match that is being watched, and opens the main screen.</summary>
        public void StopWatching()
        {
            Watched.Stop();
            GoToMain();
        }

        private void ChooseReconnecting() =>
            Network.KeepReconnecting =
                Matchmaking.WantsToKeepReconnecting || Watched.Phase == WatchPhase.Watching;

        private void OnWatchStarted()
        {
            OpenGameScene(false, null);
            WatchRequested = true;
        }

        private void OnWatchRefused(string code)
        {
            _matchNotice = WatchTexts.Refused(code);
            MatchNoticeChanged?.Invoke();
        }

        // Both players go to the Game scene as soon as they are paired, or given back their match.
        private void OnMatchFound(MatchInfo match)
        {
            // Not for a match that is given back after a disconnection.
            if (_searching) GameSounds.Play(GameSounds.MatchFound);
            _searching = false;

            _matchNotice = null;
            _mainPending = false;
            _myGamesPending = false;
            // Nobody can play and watch at once.
            Watched.Stop();
            WatchRequested = false;
            OnlineGameRequested = true;
            SceneManager.LoadScene(SceneNames.Game);
        }

        // When a match is found, the state changes first, so the search is remembered until then.
        private void OnMatchmakingChanged()
        {
            if (Matchmaking.State == MatchmakingState.InMatch) return;

            // Busy: with an opponent already waiting, the match can arrive before the search is confirmed.
            _searching = Matchmaking.State == MatchmakingState.Searching || Matchmaking.IsBusy;
        }

        // The result of a game that ended while the player was away.
        private void OnMissedResult(GameOverPayload over)
        {
            _matchNotice = MatchmakingTexts.MissedResult(over);
            MatchNoticeChanged?.Invoke();
        }

        // A game was rated. The main screen shows the new Elo, now or when it opens next.
        private void OnEloChanged(int elo)
        {
            // There is a new last match. Asked for now, because the game can be closed before the menu opens.
            LastGame.Update();
            if (Session == null) return;

            Session = new PlayerSession(Session.Username, elo);
            SessionUpdated?.Invoke();
        }

        // After the network has handled this frame's messages.
        private void LateUpdate()
        {
            if (!_mainPending) return;

            _mainPending = false;
            if (Session != null && !OnlineGameRequested) GoToMain();
        }

        private void OnMatchEnded(MatchEndCause cause)
        {
            _matchNotice = MatchmakingTexts.MatchEnded(cause);

            // News of an older match must not close the result of the last game. The main screen shows it later.
            if (Online.Phase == OnlineGamePhase.Over) return;

            // No result: there is nothing left to show.
            Online.Clear();

            // Back to the menu from the online game. If the Game scene has not started yet,
            // it sees that the match is over and does this itself. If the server is ending the login,
            // OnConnectionStateChanged sends the player to the login screen instead.
            if (Session != null && OnlineGameRequested && SceneManager.GetActiveScene().name == SceneNames.Game
                && !LoginIsEnding())
            {
                GoToMain();
            }
        }

        // True while the connection is down because the server ended the login for good.
        private bool LoginIsEnding()
        {
            return Network.State == ConnectionState.Disconnected
                && _memory.HasLogin
                && LoginTexts.LoginEnded(Network.DisconnectCause) != null;
        }

        // The server's values are the newest. After a saved login, they are the first ones.
        private void OnAuthenticated(AuthOkPayload player, MessageEnvelope envelope)
        {
            if (!_memory.HasLogin) return;

            bool restored = Session == null;
            Session = new PlayerSession(player.Username, player.Elo);
            // Playing offline, the player stays where they are: they could be in a local game.
            if (restored && SceneManager.GetActiveScene().name == SceneNames.Boot) _mainPending = true;
            else SessionUpdated?.Invoke();
        }

        // When the server ends the login for good, the player returns to the login screen from any scene.
        private void OnConnectionStateChanged(ConnectionState state)
        {
            if (state != ConnectionState.Disconnected) return;

            // The login is kept, so the player is still logged in after updating.
            string wrongVersion = ConnectionTexts.WrongVersion(Network.DisconnectCause);
            if (wrongVersion != null && !_versionRefused)
            {
                _versionRefused = true;
                VersionScreen.Show(wrongVersion);
            }

            if (!_memory.HasLogin) return;

            // Null for a deliberate disconnect and when the retries ran out: the login is kept.
            DisconnectCause cause = Network.DisconnectCause;
            string notice = LoginTexts.LoginEnded(cause);
            if (notice == null) return;

            _memory.ServerEnded(cause);
            // The file stays exactly when the saved login does.
            LastGame.End(keepFile: cause == DisconnectCause.Replaced);
            LeaveSession();
            _loginNotice = notice;
        }

        private void OnDestroy()
        {
            Matchmaking?.Dispose();
            Online?.Dispose();
            Watched?.Dispose();
            Leaderboard?.Dispose();
            LiveMatches?.Dispose();
            MyGames?.Dispose();
            SavedMatch?.Dispose();
            LastGame?.Dispose();
            Auth?.Dispose();
        }

        /// <summary>
        /// Logs out at once and removes the saved login. The server is told in the background,
        /// once; if that fails, the session stays valid there until it expires.
        /// </summary>
        public void LogOut()
        {
            string token = _memory.Forget();
            LastGame.End(keepFile: false);
            LeaveSession();
            if (token != null) TellServerAboutLogout(token);
        }

        private void LeaveSession()
        {
            _loginNotice = null;
            _mainPending = false;
            Session = null;
            Network.Disconnect();

            // A finished game is still held after "game_over"; the next user must not see it.
            Online.Clear();
            Watched.Stop();

            // Disconnecting ends a match, which sets this notice. Nobody will read it.
            _matchNotice = null;
            GoToLogin();
        }

        private async void TellServerAboutLogout(string token)
        {
            try
            {
                if (!await Auth.LogoutAsync(token, CancellationToken.None))
                {
                    Debug.LogWarning("[Login] The server did not confirm the logout. " +
                                     "The session may stay valid there until it expires.");
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        public void GoToLogin()
        {
            _myGamesPending = false;
            OnlineGameRequested = false;
            WatchRequested = false;
            SceneManager.LoadScene(SceneNames.Login);
        }

        public void GoToMain()
        {
            OnlineGameRequested = false;
            WatchRequested = false;
            SceneManager.LoadScene(SceneNames.Main);
        }

        /// <summary>Opens the local game. An online match opens the Game scene by itself.</summary>
        public void GoToGame() => OpenGameScene(false, null);

        public void GoToAnalysis() => OpenGameScene(true, null);

        /// <summary>Opens the replay of a finished match.</summary>
        /// <param name="fromList">Whether it goes back to the list, and not only to the menu.</param>
        public void GoToSavedGame(SavedGame game, bool fromList)
        {
            SavedGameIsFromList = fromList;
            OpenGameScene(false, game);
        }

        /// <summary>Opens the main screen with the list of finished matches over it.</summary>
        public void GoToMyGames()
        {
            _myGamesPending = true;
            GoToMain();
        }

        /// <summary>Returns once whether the main screen must open the list of finished matches.</summary>
        public bool TakeMyGamesRequest()
        {
            bool pending = _myGamesPending;
            _myGamesPending = false;
            return pending;
        }

        private void OpenGameScene(bool analysis, SavedGame saved)
        {
            OnlineGameRequested = false;
            WatchRequested = false;
            AnalysisRequested = analysis;
            SavedGameRequested = saved;
            SceneManager.LoadScene(SceneNames.Game);
        }
    }
}
