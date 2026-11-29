using ChessClient.Net;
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
        }

        public void LogIn(PlayerSession session)
        {
            Session = session;
            GoToMain();
        }

        public void LogOut()
        {
            Session = null;
            Network.Disconnect();
            GoToLogin();
        }

        public void GoToLogin() => SceneManager.LoadScene(SceneNames.Login);

        public void GoToMain() => SceneManager.LoadScene(SceneNames.Main);

        public void GoToGame() => SceneManager.LoadScene(SceneNames.Game);
    }
}
