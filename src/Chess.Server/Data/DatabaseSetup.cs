using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Chess.Server.Data;

public static class DatabaseSetup
{
    public static IServiceCollection AddChessDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Path), "Database:Path must not be empty.")
            .ValidateOnStart();

        services.AddDbContext<ChessDbContext>((provider, builder) =>
            builder.UseSqlite(ConnectionString(FullPath(provider))));

        services.AddSingleton<OpenMatchStore>();

        // A hosted service runs after the settings are validated and before the server accepts
        // requests. The dotnet-ef tool builds the app without starting it, so it does not run then.
        services.AddHostedService<DatabaseInitializer>();

        // After it, because hosted services start in this order and the cleanup needs the tables.
        services.AddHostedService<DatabaseCleanup>();

        return services;
    }

    public static string ConnectionString(string fullPath) =>
        new SqliteConnectionStringBuilder { DataSource = fullPath, ForeignKeys = true }.ToString();

    internal static string FullPath(IServiceProvider provider)
    {
        string configured = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.Path;
        string contentRoot = provider.GetRequiredService<IHostEnvironment>().ContentRootPath;
        return Path.GetFullPath(configured, contentRoot);
    }
}
