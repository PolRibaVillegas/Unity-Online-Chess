using ChessClient.App;
using UnityEngine;

namespace ChessClient.Screens
{
    /// <summary>First scene of a build. Start-up work (such as restoring a session) will go here.</summary>
    public sealed class BootScreen : MonoBehaviour
    {
        private void Start() => AppFlow.Instance.GoToLogin();
    }
}
