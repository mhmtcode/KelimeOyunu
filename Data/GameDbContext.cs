using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Data;

public class GameDbContext(DbContextOptions<GameDbContext> options) : DbContext(options)
{
    public DbSet<Word> Words => Set<Word>();
    public DbSet<Player> Players => Set<Player>();
    public DbSet<LevelResult> LevelResults => Set<LevelResult>();
    public DbSet<LearnedWord> LearnedWords => Set<LearnedWord>();
    public DbSet<PlayerToken> PlayerTokens => Set<PlayerToken>();
    public DbSet<ScoreEvent> ScoreEvents => Set<ScoreEvent>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Word>().HasIndex(w => w.German).IsUnique();
        b.Entity<Word>().HasIndex(w => w.Cefr);
        b.Entity<Player>().HasIndex(p => p.Name).IsUnique();
        b.Entity<Player>().HasIndex(p => p.NameKey).IsUnique();
        b.Entity<Player>().HasIndex(p => p.RecoveryHash);
        b.Entity<PlayerToken>().HasIndex(t => t.TokenHash).IsUnique();
        b.Entity<LevelResult>().HasIndex(r => new { r.PlayerId, r.LevelNo }).IsUnique();
        b.Entity<LearnedWord>().HasKey(l => new { l.PlayerId, l.WordId });
        // Skor tablosu (KEL-46)
        b.Entity<Player>().HasIndex(p => p.Score);
        b.Entity<ScoreEvent>().HasOne<Player>().WithMany().HasForeignKey(e => e.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ScoreEvent>().HasIndex(e => e.At);
    }
}
