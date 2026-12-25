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

    public DbSet<MatchRecord> Matches => Set<MatchRecord>();

    public DbSet<OpenMatch> OpenMatches => Set<OpenMatch>();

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

        // A user with matches cannot be deleted, so that no history disappears with them.
        modelBuilder.Entity<MatchRecord>(match =>
        {
            match.Property(m => m.Id).HasMaxLength(MatchRecord.MaxIdLength);
            match.Property(m => m.Result).HasMaxLength(MatchRecord.MaxResultLength);
            match.Property(m => m.Reason).HasMaxLength(MatchRecord.MaxReasonLength);
            match.HasOne<User>()
                .WithMany()
                .HasForeignKey(m => m.WhiteId)
                .OnDelete(DeleteBehavior.Restrict);
            match.HasOne<User>()
                .WithMany()
                .HasForeignKey(m => m.BlackId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Only a notice for the players, so unlike a saved match it does not outlive them.
        modelBuilder.Entity<OpenMatch>(match =>
        {
            match.Property(m => m.Id).HasMaxLength(MatchRecord.MaxIdLength);
            match.HasOne<User>()
                .WithMany()
                .HasForeignKey(m => m.WhiteId)
                .OnDelete(DeleteBehavior.Cascade);
            match.HasOne<User>()
                .WithMany()
                .HasForeignKey(m => m.BlackId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
