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

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (Instance != null) return;

            var host = new GameObject(nameof(AppFlow));
            Instance = host.AddComponent<AppFlow>();
            DontDestroyOnLoad(host);
        }

        public void LogIn(PlayerSession session)
        {
            Session = session;
            GoToMain();
        }

        public void LogOut()
        {
            Session = null;
            GoToLogin();
        }

        public void GoToLogin() => SceneManager.LoadScene(SceneNames.Login);

        public void GoToMain() => SceneManager.LoadScene(SceneNames.Main);

        public void GoToGame() => SceneManager.LoadScene(SceneNames.Game);
    }
}
