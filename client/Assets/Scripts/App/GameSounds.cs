using System;
using System.Collections.Generic;
using Chess.Core;
using ChessClient.Net;
using UnityEngine;

namespace ChessClient.App
{
    /// <summary>
    /// Plays the sound effects, from Assets/Resources/Sounds. A sound is found by the name of its
    /// file, and one that has no file is silent. It outlives the scenes, so changing them cuts nothing.
    /// </summary>
    public sealed class GameSounds : MonoBehaviour
    {
        public const string MatchFound = "Game/match-found";
        public const string GameEnd = "Game/game-end";
        public const string LowTime = "Game/low-time";
        public const string ButtonPress = "Menu/button-press";
        public const string ButtonHover = "Menu/button-hover";
        public const string SearchStart = "Menu/search-start";

        // A sound is heard a moment after it is played, in seconds.
        private const float OutputDelay = 0.1f;

        private const string Root = "Sounds/";
        private const string PiecesFolder = "Pieces/";

        private static GameSounds _instance;

        // By folder and then by the name of the sound, with all its versions.
        private readonly Dictionary<string, Dictionary<string, List<AudioClip>>> _folders =
            new Dictionary<string, Dictionary<string, List<AudioClip>>>();

        private AudioSource _source;

        /// <summary>When the last button sound ends, in real time since the start.</summary>
        public static float ButtonPressEnd { get; private set; }

        /// <summary>Whether a button can still be heard. Not when the effects are muted.</summary>
        public static bool IsButtonPressPlaying =>
            Time.realtimeSinceStartup < ButtonPressEnd + OutputDelay
            && GameOptions.Volume(VolumeKind.General) * GameOptions.Volume(VolumeKind.Effects) > 0f;

        /// <summary>Call it once, with an object that is never destroyed.</summary>
        public static void AddTo(GameObject host)
        {
            _instance = host.AddComponent<GameSounds>();
            _instance._source = host.AddComponent<AudioSource>();
            _instance._source.playOnAwake = false;
            ButtonPressEnd = 0f;
        }

        /// <summary>Plays one of the constants of this class.</summary>
        public static void Play(string sound)
        {
            if (_instance == null) return;

            int slash = sound.LastIndexOf('/');
            float length = _instance.PlayFile(sound.Substring(0, slash), sound.Substring(slash + 1));
            if (sound == ButtonPress) ButtonPressEnd = Time.realtimeSinceStartup + length;
        }

        /// <summary>
        /// The sound of the last move of this game, to be played later: the game can change until then.
        /// </summary>
        public static Action OfLastMove(GameState game)
        {
            if (_instance == null) return () => { };

            List<SoundFile> files = MoveSounds.Choose(game, _instance.PieceHas);
            return () => _instance.PlayPieces(files);
        }

        /// <summary>The sound of a plain move of this piece, to be played later. Null for the default one.</summary>
        public static Action OfPlainMove(PieceType piece = null)
        {
            if (_instance == null) return () => { };

            List<SoundFile> files = MoveSounds.ChoosePlain(piece?.Id, _instance.PieceHas);
            return () => _instance.PlayPieces(files);
        }

        private bool PieceHas(string folder, string name) => Folder(PiecesFolder + folder).ContainsKey(name);

        private void PlayPieces(List<SoundFile> files)
        {
            foreach (SoundFile file in files) PlayFile(PiecesFolder + file.Folder, file.Name);
        }

        // Returns how long it lasts, in seconds.
        private float PlayFile(string folder, string name)
        {
            if (!Folder(folder).TryGetValue(name, out List<AudioClip> versions)) return 0f;

            AudioClip clip = versions[UnityEngine.Random.Range(0, versions.Count)];
            _source.PlayOneShot(clip, GameOptions.Volume(VolumeKind.Effects));
            return clip.length;
        }

        private Dictionary<string, List<AudioClip>> Folder(string folder)
        {
            if (_folders.TryGetValue(folder, out Dictionary<string, List<AudioClip>> sounds)) return sounds;

            sounds = new Dictionary<string, List<AudioClip>>();
            foreach (AudioClip clip in Resources.LoadAll<AudioClip>(Root + folder))
            {
                string name = MoveSounds.NameOf(clip.name);
                if (!sounds.TryGetValue(name, out List<AudioClip> versions)) sounds[name] = versions = new List<AudioClip>();
                versions.Add(clip);
            }

            _folders[folder] = sounds;
            return sounds;
        }
    }
}
