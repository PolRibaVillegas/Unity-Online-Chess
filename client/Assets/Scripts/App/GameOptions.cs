using ChessClient.Net;
using UnityEngine;

namespace ChessClient.App
{
    /// <summary>What the player chose in the options menu. It is saved on this PC, for all accounts.</summary>
    public static class GameOptions
    {
        private const string VolumeKey = "volume-cell";

        /// <summary>A cell of <see cref="VolumeSteps"/>.</summary>
        public static int VolumeCell
        {
            get => VolumeSteps.Clamp(PlayerPrefs.GetInt(VolumeKey, VolumeSteps.Full));
            set
            {
                PlayerPrefs.SetInt(VolumeKey, VolumeSteps.Clamp(value));
                PlayerPrefs.Save();
                Apply();
            }
        }

        /// <summary>Puts the saved options into effect. Call it when the game starts.</summary>
        public static void Apply() => AudioListener.volume = VolumeSteps.Volume(VolumeCell);
    }
}
