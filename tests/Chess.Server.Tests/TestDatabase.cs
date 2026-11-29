using Chess.Server.Data;
using Microsoft.Data.Sqlite;

namespace Chess.Server.Tests;

/// <summary>A database location of its own in the temporary folder, so tests never touch real data.</summary>
internal sealed class TestDatabase : IDisposable
{
    // GetFullPath matches what the server does, so Dispose clears the same connection pool.
    private readonly string _folder =
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "chess-tests-" + Guid.NewGuid().ToString("N")));

    /// <summary>Neither the file nor its folder exists until a server starts.</summary>
    public string FilePath => Path.Combine(_folder, "chess.db");

    public string ServerArgument => "--Database:Path=" + FilePath;

    public void Dispose()
    {
        // Pooled connections keep the file open, and Windows cannot delete an open file.
        using (var connection = new SqliteConnection(DatabaseSetup.ConnectionString(FilePath)))
        {
            SqliteConnection.ClearPool(connection);
        }

        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}
