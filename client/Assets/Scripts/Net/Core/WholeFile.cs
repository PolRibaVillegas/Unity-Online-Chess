// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.IO;
using System.Text;

namespace ChessClient.Net
{
    /// <summary>Small files that are written whole: a crash cannot leave half of one.</summary>
    internal static class WholeFile
    {
        /// <summary>Written first and then swapped in. A crash in between can leave it behind.</summary>
        public static string TemporaryPath(string path) => path + ".tmp";

        /// <summary>Writes the file, and its folder if needed. Throws an <see cref="IsProblem"/> exception.</summary>
        public static void Write(string path, string text)
        {
            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            string temporary = TemporaryPath(path);
            File.WriteAllText(temporary, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }

        /// <summary>Whether the exception is about the file or the disk, and not a bug.</summary>
        public static bool IsProblem(Exception exception) =>
            exception is IOException || exception is UnauthorizedAccessException;
    }
}
