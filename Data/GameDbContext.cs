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
    public DbSet<LevelSession> LevelSessions => Set<LevelSession>();
    public DbSet<WordAttempt> WordAttempts => Set<WordAttempt>();
    public DbSet<WrongGuess> WrongGuesses => Set<WrongGuess>();
    public DbSet<DailyStat> DailyStats => Set<DailyStat>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<AdminAudit> AdminAudits => Set<AdminAudit>();
    public DbSet<GameSetting> GameSettings => Set<GameSetting>();
    public DbSet<IgnoredGuess> IgnoredGuesses => Set<IgnoredGuess>();
    public DbSet<DailyProgress> DailyProgress => Set<DailyProgress>();
    public DbSet<ArticleQuiz> ArticleQuizzes => Set<ArticleQuiz>();
    public DbSet<ReviewRound> ReviewRounds => Set<ReviewRound>();
    public DbSet<DailyPuzzle> DailyPuzzles => Set<DailyPuzzle>();
    public DbSet<DailyPuzzleResult> DailyPuzzleResults => Set<DailyPuzzleResult>();
    public DbSet<PlayerItem> PlayerItems => Set<PlayerItem>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<Feedback> Feedbacks => Set<Feedback>();
    public DbSet<Improvement> Improvements => Set<Improvement>();
    public DbSet<Friendship> Friendships => Set<Friendship>();
    public DbSet<Duel> Duels => Set<Duel>();
    public DbSet<DuelResult> DuelResults => Set<DuelResult>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // KEL-52: benzersizlik Almanca + artikel üzerinde, büyük/küçük harf duyarsız
        // ("der See" / "die See" ayrı kelime). Bu index ifade içerdiği için DbUpgrader'da
        // ham SQL ile kurulur (UX_Words_German_Article); burada sadece arama index'i var.
        b.Entity<Word>().HasIndex(w => w.German);
        b.Entity<Word>().HasIndex(w => w.Cefr);
        b.Entity<Word>().HasIndex(w => w.IsActive);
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
        // Sunucu tarafı puan doğrulama (KEL-22)
        b.Entity<LevelSession>().HasKey(x => x.Id);
        b.Entity<LevelSession>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<LevelSession>().HasIndex(x => new { x.PlayerId, x.StartedAt });
        // İstatistik (KEL-56)
        b.Entity<LevelSession>().HasIndex(x => x.StartedAt);
        b.Entity<WordAttempt>().HasOne<LevelSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WordAttempt>().HasIndex(x => x.WordId);
        b.Entity<WordAttempt>().HasIndex(x => x.SessionId);
        b.Entity<WrongGuess>().HasOne<LevelSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WrongGuess>().HasIndex(x => x.SessionId);
        b.Entity<DailyStat>().HasKey(x => x.Date);
        // Admin paneli (KEL-54, 58, 60)
        b.Entity<AdminAudit>().HasIndex(x => x.At);
        b.Entity<AdminAudit>().HasIndex(x => new { x.EntityType, x.EntityId });
        b.Entity<GameSetting>().HasKey(x => x.Key);
        b.Entity<IgnoredGuess>().HasKey(x => x.Text);
        b.Entity<Word>().HasIndex(x => x.ImportBatchId);
        // Günlük seri ve artikel bonus turu (KEL-17, KEL-18)
        b.Entity<DailyProgress>().HasKey(x => new { x.PlayerId, x.Date });
        b.Entity<DailyProgress>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ArticleQuiz>().HasKey(x => x.Id);
        b.Entity<ArticleQuiz>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ArticleQuiz>().HasIndex(x => new { x.PlayerId, x.LevelNo }).IsUnique();
        // Tekrar turu (KEL-88)
        b.Entity<ReviewRound>().Property(x => x.Answered).IsConcurrencyToken();   // çift dokunuş aynı soruyu iki kez saymasın
        b.Entity<ReviewRound>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ReviewRound>().HasIndex(x => x.PlayerId);
        // Günün bulmacası (KEL-86)
        b.Entity<DailyPuzzle>().HasKey(x => x.Date);
        b.Entity<DailyPuzzleResult>().HasKey(x => new { x.PlayerId, x.Date });
        b.Entity<DailyPuzzleResult>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DailyPuzzleResult>().HasIndex(x => x.Date);
        // Dükkân (KEL-84)
        b.Entity<PlayerItem>().HasKey(x => new { x.PlayerId, x.ItemId });
        b.Entity<PlayerItem>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        // Seri hatırlatması (KEL-85)
        b.Entity<PushSubscription>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PushSubscription>().HasIndex(x => x.Endpoint).IsUnique();
        b.Entity<PushSubscription>().HasIndex(x => x.PlayerId);
        // Arkadaşlar (KEL-139)
        b.Entity<Player>().HasIndex(p => p.FriendCode).IsUnique();
        b.Entity<Player>().HasIndex(p => p.InviteCode).IsUnique();
        b.Entity<Player>().HasIndex(p => p.InvitedById);
        b.Entity<Friendship>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerAId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Friendship>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerBId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Friendship>().HasIndex(x => new { x.PlayerAId, x.PlayerBId }).IsUnique();
        b.Entity<Friendship>().HasIndex(x => x.PlayerBId);
        // Düello (KEL-141)
        b.Entity<Duel>().HasOne<Player>().WithMany().HasForeignKey(x => x.ChallengerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Duel>().HasOne<Player>().WithMany().HasForeignKey(x => x.OpponentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Duel>().HasIndex(x => x.Token).IsUnique();
        b.Entity<Duel>().HasIndex(x => x.ChallengerId);
        b.Entity<Duel>().HasIndex(x => x.OpponentId);
        b.Entity<Duel>().HasIndex(x => x.RematchOfId).IsUnique();
        b.Entity<Duel>().HasIndex(x => new { x.Status, x.ExpiresAt });
        b.Entity<DuelResult>().HasKey(x => new { x.DuelId, x.PlayerId });
        b.Entity<DuelResult>().HasOne<Duel>().WithMany().HasForeignKey(x => x.DuelId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DuelResult>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DuelResult>().HasIndex(x => new { x.PlayerId, x.CompletedAt });
        // Geri bildirim (KEL-75)
        b.Entity<Feedback>().Ignore(x => x.Code);
        b.Entity<Feedback>().HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Feedback>().HasIndex(x => new { x.PlayerId, x.CreatedAt });
        b.Entity<Feedback>().HasIndex(x => x.Status);
        b.Entity<Feedback>().HasIndex(x => x.ImprovementId);
        b.Entity<Improvement>().Ignore(x => x.Code);
        b.Entity<Improvement>().Property(x => x.Rev).IsConcurrencyToken();
    }
}
