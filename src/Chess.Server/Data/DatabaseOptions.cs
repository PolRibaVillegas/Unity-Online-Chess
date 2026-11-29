namespace Chess.Server.Data;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>The SQLite file. A relative path starts at the content root.</summary>
    public string Path { get; set; } = "App_Data/chess.db";
}
