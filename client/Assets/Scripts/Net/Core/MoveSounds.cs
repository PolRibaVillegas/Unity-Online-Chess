// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Chess.Core;

namespace ChessClient.Net
{
    /// <summary>
    /// Chooses the sounds of a move. A move has an action, such as "capture", and can also be a
    /// "promotion" and give "check" or "checkmate". The sound of all of it is named with these parts:
    /// "capture-promotion-check". If it does not exist, it is built from sounds of fewer parts, which
    /// are played together. Each is looked for in the folder of the piece and then in the default one.
    /// </summary>
    public static class MoveSounds
    {
        public const string DefaultFolder = "Default";
        public const string Move = "move";

        private const string Capture = "capture";
        private const string EnPassant = "en-passant";
        private const string Castle = "castle";
        private const string LongCastle = "long-castle";
        private const string Promotion = "promotion";
        private const string Check = "check";
        private const string Checkmate = "checkmate";

        /// <summary>The sounds of the last move of the game, to play together. Empty if there are none.</summary>
        /// <param name="exists">Whether a folder, which is a piece id or the default one, has a sound.</param>
        public static List<SoundFile> Choose(GameState game, Func<string, string, bool> exists)
        {
            MoveRecord move = game.History[game.History.Count - 1];
            string ending = game.Status == GameStatus.Checkmate ? Checkmate : game.IsCheck ? Check : null;
            return Choose(move.Piece.Type.Id, ActionOf(move), move.Move.Promotion != null, ending, exists);
        }

        /// <summary>The sound of a plain move of this piece, or of any piece if it is null.</summary>
        public static List<SoundFile> ChoosePlain(string pieceId, Func<string, string, bool> exists) =>
            Choose(pieceId ?? DefaultFolder, Move, false, null, exists);

        /// <summary>
        /// The sound that a file is for: "move-1" and "move-2" are two versions of "move", and one of
        /// them is chosen each time.
        /// </summary>
        public static string NameOf(string fileName) => Regex.Replace(fileName, @"-\d+$", "").ToLowerInvariant();

        private static string ActionOf(MoveRecord move)
        {
            if (move.San.StartsWith("O-O-O", StringComparison.Ordinal)) return LongCastle;
            if (move.San.StartsWith("O-O", StringComparison.Ordinal)) return Castle;
            if (!move.CapturedSquare.HasValue) return Move;
            return move.CapturedSquare == move.Move.To ? Capture : EnPassant;
        }

        // What is heard for an action that has no sound at all.
        private static string FallbackOf(string action)
        {
            switch (action)
            {
                case LongCastle: return Castle;
                case Castle: return Move;
                case EnPassant: return Capture;
                default: return null;
            }
        }

        private static List<SoundFile> Choose(
            string piece, string action, bool promotion, string ending, Func<string, string, bool> exists)
        {
            for (string name = action; name != null; name = FallbackOf(name))
            {
                foreach (string[][] sounds in Groupings(name, promotion, ending))
                {
                    SoundFile? first = Find(piece, sounds[0], exists);
                    if (first == null) continue;

                    var chosen = new List<SoundFile> { first.Value };
                    chosen.AddRange(FindAll(piece, sounds.Skip(1).Select(sound => sound[0]), exists));
                    return chosen;
                }
            }

            // The action is silent, but the rest can still be heard.
            var rest = new List<string>();
            if (promotion) rest.Add(Promotion);
            if (ending != null) rest.Add(ending);
            return FindAll(piece, rest, exists);
        }

        // The ways to split the parts into sounds, with the most complete ones first. Only the first
        // sound of each can have several parts.
        private static IEnumerable<string[][]> Groupings(string action, bool promotion, string ending)
        {
            if (promotion && ending != null)
            {
                yield return new[] { new[] { action, Promotion, ending } };
                yield return new[] { new[] { action, Promotion }, new[] { ending } };
                yield return new[] { new[] { action, ending }, new[] { Promotion } };
                yield return new[] { new[] { action }, new[] { Promotion }, new[] { ending } };
            }
            else if (promotion || ending != null)
            {
                string other = promotion ? Promotion : ending;
                yield return new[] { new[] { action, other } };
                yield return new[] { new[] { action }, new[] { other } };
            }
            else
            {
                yield return new[] { new[] { action } };
            }
        }

        private static List<SoundFile> FindAll(
            string piece, IEnumerable<string> names, Func<string, string, bool> exists)
        {
            var found = new List<SoundFile>();
            foreach (string name in names)
            {
                SoundFile? file = Find(piece, new[] { name }, exists);
                if (file == null && name == Checkmate) file = Find(piece, new[] { Check }, exists);
                if (file != null) found.Add(file.Value);
            }

            return found;
        }

        private static SoundFile? Find(string piece, string[] parts, Func<string, string, bool> exists)
        {
            string name = string.Join("-", parts);
            if (exists(piece, name)) return new SoundFile(piece, name);

            // A piece with its own sound for one of the parts is heard with it, not with a default
            // sound for all of them.
            if (parts.Length > 1 && piece != DefaultFolder && parts.Any(part => exists(piece, part))) return null;

            return exists(DefaultFolder, name) ? new SoundFile(DefaultFolder, name) : (SoundFile?)null;
        }
    }

    public readonly struct SoundFile
    {
        public SoundFile(string folder, string name)
        {
            Folder = folder;
            Name = name;
        }

        public string Folder { get; }

        public string Name { get; }

        public override string ToString() => Folder + "/" + Name;
    }
}
