using Chess.Protocol;
using Chess.Protocol.Auth;
using Chess.Protocol.Messages;
using ChessClient.Net;
using System;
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

        /// <summary>Null while nobody is logged in.</summary>
        public PlayerSession Session { get; private set; }

        /// <summary>The server connection. It stays across scene changes.</summary>
        public NetworkClient Network { get; private set; }

        /// <summary>The login requests.</summary>
        public AuthClient Auth { get; private set; }

        /// <summary>Raised when the username or Elo of the current session is updated.</summary>
        public event Action SessionUpdated;

        // Why the server ended the last login, until the login screen shows it.
        private string _loginNotice;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (Instance != null) return;

            var host = new GameObject(nameof(AppFlow));
            Instance = host.AddComponent<AppFlow>();
            DontDestroyOnLoad(host);

            // It connects only once there is a session token. The login screen will provide one.
            // The local game works with or without a server.
            Instance.Network = host.AddComponent<NetworkClient>();
            Instance.Auth = new AuthClient(new Uri(NetworkClient.DefaultHttpAddress));

            // The connection lives as long as this object, so these are never removed.
            Instance.Network.StateChanged += Instance.OnConnectionStateChanged;
            Instance.Network.Messages.On<AuthOkPayload>(MessageTypes.AuthOk, Instance.OnAuthenticated);
        }

        /// <summary>Opens the main screen right away. The connection is made in the background.</summary>
        public void LogIn(LoginResult login)
        {
            _loginNotice = null;
            Session = new PlayerSession(login.Username, login.Elo);
            // The token is kept only in memory for now.
            Network.Connect(NetworkClient.DefaultServerAddress, login.Token);
            GoToMain();
        }

        /// <summary>Returns the message for the login screen once, or null.</summary>
        public string TakeLoginNotice()
        {
            string notice = _loginNotice;
            _loginNotice = null;
            return notice;
        }

        // The server's values are newer than the ones that came with the login.
        private void OnAuthenticated(AuthOkPayload player, MessageEnvelope envelope)
        {
            if (Session == null) return;

            Session = new PlayerSession(player.Username, player.Elo);
            SessionUpdated?.Invoke();
        }

        // When the server ends the login for good, the player returns to the login screen from any scene.
        private void OnConnectionStateChanged(ConnectionState state)
        {
            if (state != ConnectionState.Disconnected || Session == null) return;

            // Null for a deliberate disconnect and when the retries ran out: the player stays logged in.
            string notice = LoginTexts.LoginEnded(Network.DisconnectCause);
            if (notice == null) return;

            LogOut();
            _loginNotice = notice;
        }

        private void OnDestroy() => Auth?.Dispose();

        public void LogOut()
        {
            _loginNotice = null;
            Session = null;
            Network.Disconnect();
            GoToLogin();
        }

        public void GoToLogin() => SceneManager.LoadScene(SceneNames.Login);

        public void GoToMain() => SceneManager.LoadScene(SceneNames.Main);

        public void GoToGame() => SceneManager.LoadScene(SceneNames.Game);
    }
}
