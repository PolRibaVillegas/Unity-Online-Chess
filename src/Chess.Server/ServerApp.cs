using Chess.Server.Auth;
using Chess.Server.Data;
using Chess.Server.Matchmaking;
using Chess.Server.Networking;
using Chess.Server.Rating;

namespace Chess.Server;

/// <summary>Builds the server. Program runs it, and the tests start their own copy.</summary>
public static class ServerApp
{
    /// <param name="configureServices">Lets the tests replace services, such as the clock.</param>
    public static WebApplication Create(string[] args, Action<IServiceCollection>? configureServices = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        builder.Services.AddOptions<WebSocketServerOptions>()
            .Bind(builder.Configuration.GetSection(WebSocketServerOptions.SectionName))
            .Validate(options => options.IsValid(), "Every value in the WebSocket section must be greater than zero.")
            .ValidateOnStart();

        builder.Services.AddChessDatabase(builder.Configuration);

        builder.Services.AddSingleton<AccountConnections>();
        builder.Services.AddSingleton<MatchmakingQueue>();
        builder.Services.AddSingleton<IMatchRandom, SystemMatchRandom>();
        // Throws here, before the server starts, if a development start position is not usable.
        builder.Services.AddSingleton(MatchSettings.Create(
            builder.Configuration[MatchSettings.StartFenKey], builder.Environment.IsDevelopment(),
            builder.Configuration[MatchSettings.InitialSecondsKey]));
        builder.Services.AddSingleton<MatchRecorder>();
        builder.Services.AddSingleton<Matchmaker>();
        builder.Services.AddSingleton<SocketAuthenticator>();
        builder.Services.AddSingleton<MessageDispatcher>();
        builder.Services.AddSingleton<ConnectionManager>();

        builder.Services.AddChessAuth(builder.Configuration);

        configureServices?.Invoke(builder.Services);

        WebApplication app = builder.Build();

        app.UseWebSockets();
        app.MapGet("/", () => "Chess server is running.");
        app.MapAuthEndpoints();
        app.Map("/ws", (HttpContext context, ConnectionManager connections) => connections.HandleAsync(context));

        // Close the sockets before the web server stops, so clients are told why.
        ConnectionManager manager = app.Services.GetRequiredService<ConnectionManager>();
        // The matchmaker goes first, so a match ending because of the shutdown is not reported to the opponent.
        Matchmaker matchmaker = app.Services.GetRequiredService<Matchmaker>();
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            matchmaker.BeginShutdown();
            manager.CloseAll();
        });

        return app;
    }
}
