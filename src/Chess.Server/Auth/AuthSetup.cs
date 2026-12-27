namespace Chess.Server.Auth;

public static class AuthSetup
{
    public static IServiceCollection AddChessAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .Validate(options => options.IsValid(), "Every value in the Auth section must be greater than zero, and codes must last at least a second.")
            .ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LoginSecrets>();
        services.AddSingleton<AuthGate>();
        services.AddSingleton<RequestLimiter>();
        services.AddSingleton(provider => EmailSetup.Create(
            configuration,
            provider.GetRequiredService<IHostEnvironment>().IsDevelopment(),
            provider.GetRequiredService<ILoggerFactory>()));
        services.AddScoped<AuthService>();

        return services;
    }
}
