using System;
using ChessClient.Net;
using UnityEngine;

namespace ChessClient.App
{
    public enum VolumeKind
    {
        /// <summary>Of everything. The other volumes are a part of this one.</summary>
        General,
        Effects,
        Music
    }

    /// <summary>What the player chose in the settings. It is saved on this PC, for all accounts.</summary>
    public static class GameOptions
    {
        /// <summary>The cell of <see cref="VolumeSteps"/> that the player chose for this volume.</summary>
        public static int VolumeCell(VolumeKind kind) =>
            VolumeSteps.Clamp(PlayerPrefs.GetInt(KeyOf(kind), VolumeSteps.Full));

        public static void SetVolumeCell(VolumeKind kind, int cell)
        {
            PlayerPrefs.SetInt(KeyOf(kind), VolumeSteps.Clamp(cell));
            PlayerPrefs.Save();
            Apply();
        }

        /// <summary>
        /// From 0 to 1, for the sources of this kind. Unity already lowers all of them by the general
        /// volume, so do not multiply by it.
        /// </summary>
        public static float Volume(VolumeKind kind) => VolumeSteps.Volume(VolumeCell(kind));

        /// <summary>Puts the saved options into effect. Call it when the game starts.</summary>
        public static void Apply() => AudioListener.volume = Volume(VolumeKind.General);

        // Saved on the players' PCs, so do not change them.
        private static string KeyOf(VolumeKind kind)
        {
            switch (kind)
            {
                case VolumeKind.General: return "volume-cell";
                case VolumeKind.Effects: return "volume-cell-effects";
                case VolumeKind.Music: return "volume-cell-music";
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
    }
}
