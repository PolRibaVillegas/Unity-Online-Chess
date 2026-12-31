using System.Runtime.CompilerServices;
using Chess.Core;

namespace Chess.Server.Tests;

/// <summary>The client falls back to a disc with a letter, so a missing image would be easy to overlook.</summary>
public class PieceImageTests
{
    [Fact]
    public void EveryStandardPiece_HasAnImageInBothColors()
    {
        string folder = Path.Combine(
            Path.GetDirectoryName(ThisFile())!, "..", "..", "client", "Assets", "Resources", "Sprites", "Pieces");

        string[] missing = StandardPieces.All
            .SelectMany(piece => new[] { $"white-{piece.Id}.png", $"black-{piece.Id}.png" })
            .Where(name => !File.Exists(Path.Combine(folder, name)))
            .ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public void TheViewers_HaveAnIcon() => Assert.True(File.Exists(Path.Combine(
        Path.GetDirectoryName(ThisFile())!, "..", "..", "client", "Assets", "Resources", "Sprites", "Icons", "eye.png")));

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
