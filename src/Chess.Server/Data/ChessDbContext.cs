using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Data;

public sealed class ChessDbContext : DbContext
{
    public ChessDbContext(DbContextOptions<ChessDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();

    public DbSet<LoginRequest> LoginRequests => Set<LoginRequest>();

    public DbSet<Session> Sessions => Set<Session>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UnixMillisecondsConverter>();
    }

    // SQLite does not enforce maximum lengths. Input has to be validated before it is saved.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(user =>
        {
            user.Property(u => u.Username).HasMaxLength(User.MaxUsernameLength);
            user.Property(u => u.UsernameNormalized).HasMaxLength(User.MaxUsernameLength);
            user.Property(u => u.Email).HasMaxLength(User.MaxEmailLength);
            user.HasIndex(u => u.UsernameNormalized).IsUnique();
            user.HasIndex(u => u.Email).IsUnique();
        });

        modelBuilder.Entity<LoginRequest>(request =>
        {
            request.Property(r => r.Email).HasMaxLength(User.MaxEmailLength);
            request.Property(r => r.Username).HasMaxLength(User.MaxUsernameLength);
            request.HasIndex(r => new { r.Email, r.CreatedAt });
        });

        modelBuilder.Entity<Session>(session =>
        {
            session.HasIndex(s => s.TokenHash).IsUnique();
            session.HasOne(s => s.User)
                .WithMany()
                .HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
