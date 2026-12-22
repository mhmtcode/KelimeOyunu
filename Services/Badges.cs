using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-87: rozetler. İlerleme var olan kayıtlardan hesaplanır; kazanılan rozet PlayerItems tablosunda "badge-…" olarak durur
/// ve ilerleme sonradan düşse bile (ör. kelime tekrar zor olsa) geri alınmaz.
/// </summary>
public static class Badges
{
    public sealed record Badge(string Id, string Icon, string Name, string Text, int Need, Func<Progress, int> Have);
    public sealed record Progress(int Words, int BestStreak, int PerfectQuizzes, int Worlds, int Mastered, int Puzzles, int PerfectLevels, int Dtz);

    /// <summary>"Zorlandığı kelimeyi öğrendi" = en az bir kez zorlanmış ve bu kutuya kadar çıkmış.</summary>
    public const int MasteredBox = 3;

    /// <summary>Kimlikler veritabanında saklanır, değiştirilmez.</summary>
    public static readonly Badge[] All =
    [
        new("badge-words-50", "🌱", "İlk adım", "50 kelime öğren", 50, p => p.Words),
        new("badge-words-250", "📗", "Kelime avcısı", "250 kelime öğren", 250, p => p.Words),
        new("badge-words-1000", "📚", "Yürüyen sözlük", "1000 kelime öğren", 1000, p => p.Words),
        new("badge-streak-7", "🔥", "Bir hafta", "7 gün üst üste oyna", 7, p => p.BestStreak),
        new("badge-streak-30", "🌋", "Volkan gibi", "30 gün üst üste oyna", 30, p => p.BestStreak),
        new("badge-article-5", "🎨", "Artikel ustası", "Artikel turunda 5 kez hepsini bil", 5, p => p.PerfectQuizzes),
        new("badge-world-1", "🗺️", "Kâşif", "Bir konu dünyasını bitir", 1, p => p.Worlds),
        new("badge-world-6", "🌍", "Gezgin", "6 konu dünyasını bitir", 6, p => p.Worlds),
        new("badge-mastered-20", "💪", "Pes etmeyen", "Zorlandığın 20 kelimeyi iyice öğren", 20, p => p.Mastered),
        new("badge-puzzle-7", "📅", "Bulmacacı", "7 günün bulmacasını bitir", 7, p => p.Puzzles),
        new("badge-perfect-30", "⭐", "Yıldız koleksiyonu", "30 bölümde 3 yıldız al", 30, p => p.PerfectLevels),
        new("badge-dtz-500", "🎓", "DTZ yolcusu", "A1–B1'den 500 kelimeyi zorlanmadan bul", 500, p => p.Dtz),
        new("badge-dtz-1500", "🏆", "DTZ'ye hazırlanıyor", "A1–B1'den 1500 kelimeyi zorlanmadan bul", 1500, p => p.Dtz),
    ];

    public static async Task<Progress> ProgressAsync(GameDbContext db, WordCache cache, Player p)
    {
        var active = await cache.GetAsync();
        var words = await db.LearnedWords.Where(l => l.PlayerId == p.Id).Select(l => new { l.WordId, l.Box, l.HardCount }).ToListAsync();
        var quizzes = await db.ArticleQuizzes.Where(q => q.PlayerId == p.Id && q.CompletedAt != null && q.Correct > 0).Select(q => new { q.WordIds, q.Correct }).ToListAsync();
        return new Progress(
            words.Count, p.BestStreak,
            quizzes.Count(q => q.Correct == q.WordIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Length),
            Worlds.All.Count(w => p.UnlockedLevel > w.To),
            words.Count(w => w.HardCount > 0 && w.Box >= MasteredBox),
            await db.DailyPuzzleResults.CountAsync(r => r.PlayerId == p.Id && r.CompletedAt != null),
            await db.LevelResults.CountAsync(r => r.PlayerId == p.Id && r.Stars >= 3),
            words.Count(w => w.Box >= 1 && active.ById.TryGetValue(w.WordId, out var word) && word.Cefr is ("A1" or "A2" or "B1")));
    }

    public static void MapBadges(this RouteGroupBuilder me)
    {
        // Yeni kazanılanları kaydeder ve bütün rozetleri döner. Haritada ve Hesabım'da çağrılır.
        me.MapPost("/badges", async (HttpContext ctx, GameDbContext db, GameSettings settings, WordCache cache) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var progress = await ProgressAsync(db, cache, p);
            var earned = (await db.PlayerItems.Where(i => i.PlayerId == p.Id && i.ItemId.StartsWith("badge-")).Select(i => i.ItemId).ToListAsync()).ToHashSet();
            var fresh = new List<string>();
            var coins = 0;
            var due = All.Where(b => !earned.Contains(b.Id) && b.Have(progress) >= b.Need).ToList();
            if (due.Count > 0)
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                foreach (var b in due)
                    if (await Shop.AddItemAsync(db, p.Id, b.Id, 0) == 1) fresh.Add(b.Id);   // aynı anda iki istek: ödülü biri alır
                coins = fresh.Count * settings.Int("badge.coins");
                if (coins > 0) await db.Players.Where(x => x.Id == p.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Coins, x => x.Coins + coins));
                await tx.CommitAsync();
                earned.UnionWith(due.Select(b => b.Id));
            }
            return Results.Ok(new
            {
                fresh, coins, total = await db.Players.Where(x => x.Id == p.Id).Select(x => x.Coins).FirstAsync(),
                badges = All.Select(b => new { b.Id, b.Icon, b.Name, b.Text, b.Need, have = Math.Min(b.Need, b.Have(progress)), earned = earned.Contains(b.Id) }),
            });
        });
    }
}
