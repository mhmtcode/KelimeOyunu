using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-86: günün bulmacası. Her gün herkese aynı 5 isim (der/die/das), oyuncu başına tek deneme.
/// Kelimeler günün ilk isteğinde seçilip kaydedilir: gün içinde kelime listesi değişse de herkes aynısını görür.
/// Gün, Stats:TimeZone saatine göre (varsayılan Almanya) gece yarısı değişir.
/// </summary>
public static class DailyPuzzles
{
    /// <summary>1 numaralı bulmacanın günü.</summary>
    public static readonly DateOnly FirstDay = new(2026, 12, 22);
    /// <summary>Günün kelimelerinin seviyeleri: kolaydan zora.</summary>
    public static readonly string[] Plan = ["A1", "A1", "A2", "A2", "B1"];
    const int MinLetters = 3, MaxLetters = 7;
    const int MaxTotalLetters = 26;             // küçük telefonda da rahat sığar
    const int NoRepeatDays = 60;                // bir kelime bu kadar gün geçmeden yine çıkmaz
    const int MinMsPerLetter = 80;              // bundan hızlı sonuç kabul edilmez
    const int RankingSize = 20;

    public static int NumberOf(DateOnly day) => Math.Max(1, day.DayNumber - FirstDay.DayNumber + 1);

    /// <summary>Günün kelimelerini getirir, ilk istekte seçer.</summary>
    public static async Task<List<Word>> WordsAsync(GameDbContext db, WordCache cache, DateOnly day)
    {
        var puzzle = await db.DailyPuzzles.AsNoTracking().FirstOrDefaultAsync(x => x.Date == day);
        if (puzzle is null)
        {
            var ids = string.Join(',', (await PickAsync(db, cache, day)).Select(w => w.Id));
            // İki istek aynı anda gelirse ilk yazan kazanır, ikisi de onu okur
            await db.Database.ExecuteSqlAsync($"INSERT INTO \"DailyPuzzles\" (\"Date\", \"WordIds\") VALUES ({day}, {ids}) ON CONFLICT DO NOTHING");
            puzzle = await db.DailyPuzzles.AsNoTracking().FirstAsync(x => x.Date == day);
        }
        var order = puzzle.WordIds.Split(',').Select(int.Parse).ToList();
        var words = await db.Words.AsNoTracking().Where(w => order.Contains(w.Id)).ToListAsync();
        return words.OrderBy(w => order.IndexOf(w.Id)).ToList();
    }

    static async Task<List<Word>> PickAsync(GameDbContext db, WordCache cache, DateOnly day)
    {
        var since = day.AddDays(-NoRepeatDays);
        var used = (await db.DailyPuzzles.AsNoTracking().Where(x => x.Date >= since && x.Date < day).Select(x => x.WordIds).ToListAsync())
            .SelectMany(s => s.Split(',')).Select(int.Parse).ToHashSet();
        var active = await cache.GetAsync();
        var chosen = new List<Word>();
        for (var i = 0; i < Plan.Length; i++)
        {
            var room = MaxTotalLetters - chosen.Sum(w => w.German.Length) - (Plan.Length - 1 - i) * 4;
            bool Fits(Word w) => ArticleQuizService.Articles.Contains(w.Article) && w.German.Length >= MinLetters
                && w.German.Length <= Math.Min(MaxLetters, room) && w.German.All(char.IsLetter)
                && chosen.All(c => !c.German.Equals(w.German, StringComparison.OrdinalIgnoreCase));
            var pool = active.ByCefr[Plan[i]].Where(Fits).ToList();
            if (pool.Count == 0) pool = active.ById.Values.Where(Fits).ToList();   // liste çok küçükse
            var fresh = pool.Where(w => !used.Contains(w.Id)).ToList();
            if (fresh.Count > 0) pool = fresh;
            if (pool.Count == 0) break;
            chosen.Add(pool[Random.Shared.Next(pool.Count)]);
        }
        if (chosen.Count == 0) throw new InvalidOperationException("Günün bulmacası için uygun kelime yok.");
        return chosen.OrderBy(w => w.German.Length).ToList();
    }

    /// <summary>Sıralama: önce ipucusuz bulunan kelime sayısı, sonra süre, eşitse önce bitiren.</summary>
    static IQueryable<DailyPuzzleResult> Better(IQueryable<DailyPuzzleResult> all, DailyPuzzleResult r) =>
        all.Where(x => x.Unaided > r.Unaided || (x.Unaided == r.Unaided && (x.DurationMs < r.DurationMs
                       || (x.DurationMs == r.DurationMs && x.CompletedAt < r.CompletedAt))));

    /// <summary>Skor tablosuyla aynı kural: misafir, gizli ve engelli hesaplar listede ve sırada sayılmaz.</summary>
    static IQueryable<DailyPuzzleResult> Ranked(GameDbContext db, DateOnly day) =>
        from r in db.DailyPuzzleResults.AsNoTracking()
        join p in db.Players on r.PlayerId equals p.Id
        where r.Date == day && r.CompletedAt != null && !p.IsGuest && !p.HiddenFromLeaderboard && p.Status == PlayerStatus.Active
        select r;

    /// <summary>Oyuncunun bir gündeki sonucu; Articles paylaşılan renk satırıdır (kelimeleri açık etmez).</summary>
    static async Task<object> ResultViewAsync(GameDbContext db, WordCache cache, DailyPuzzleResult r)
    {
        var words = await WordsAsync(db, cache, r.Date);
        return new
        {
            r.Unaided, total = words.Count, r.DurationMs, articles = words.Select(w => w.Article),
            rank = await Better(Ranked(db, r.Date), r).CountAsync() + 1,
            words = words.Select(w => new { w.Article, w.German, w.Turkish }),
        };
    }

    public static void MapDailyPuzzle(this RouteGroupBuilder api, Func<GameDbContext, Player, Task<object>> playerView)
    {
        var g = api.MapGroup("/daily-puzzle");

        // Haritadaki kart ve sonuç ekranı
        g.MapGet("", async (HttpContext ctx, GameDbContext db, WordCache cache, DailyGoals daily, IConfiguration cfg) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var day = daily.Today();
            var mine = await db.DailyPuzzleResults.AsNoTracking().FirstOrDefaultAsync(x => x.PlayerId == p.Id && x.Date == day);
            var zone = StatsService.FindZone(cfg.GetValue("Stats:TimeZone", "Europe/Berlin")!);
            var next = TimeZoneInfo.ConvertTimeToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);
            return Results.Ok(new
            {
                date = day, no = NumberOf(day), secondsLeft = Math.Max(0, (int)(next - DateTime.UtcNow).TotalSeconds),
                state = mine is null ? "new" : mine.CompletedAt is null ? "started" : "done",
                finishers = await db.DailyPuzzleResults.CountAsync(x => x.Date == day && x.CompletedAt != null),
                result = mine?.CompletedAt is null ? null : await ResultViewAsync(db, cache, mine),
            });
        });

        // Tek deneme: başlayınca süre işler; yarıda çıkan aynı bulmacaya, geçen süreyle döner
        g.MapPost("/start", async (HttpContext ctx, GameDbContext db, WordCache cache, DailyGoals daily) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var day = daily.Today();
            var words = await WordsAsync(db, cache, day);
            var startedAt = DateTime.UtcNow;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "DailyPuzzleResults" ("PlayerId", "Date", "StartedAt", "HintsUsed", "Unaided", "DurationMs")
                VALUES ({p.Id}, {day}, {startedAt}, 0, 0, 0) ON CONFLICT DO NOTHING
                """);
            var mine = await db.DailyPuzzleResults.AsNoTracking().FirstAsync(x => x.PlayerId == p.Id && x.Date == day);
            if (mine.CompletedAt is not null)
                return Results.Conflict(new { error = "Bugünün bulmacasını çözdün. Yenisi gece yarısı gelir.", done = true });

            var letters = words.SelectMany(w => LevelGenerator.ToLetters(w.German)).ToArray();
            Random.Shared.Shuffle(letters);
            return Results.Ok(new
            {
                date = day, no = NumberOf(day), kind = "puzzle", stage = "Günün bulmacası", themeIndex = day.DayNumber % 8,
                elapsedMs = Math.Max(0, (long)(DateTime.UtcNow - mine.StartedAt).TotalMilliseconds),
                words = words.Select(w => new LevelWordDto(w.Id, w.Cefr, w.Article, w.German, w.Turkish, w.Type,
                                                           LevelGenerator.ToLetters(w.German), false, false, ShowMeaning: true)),
                tiles = letters.Select((l, i) => new TileDto(i, l, LevelGenerator.PointsFor(l))),
            });
        });

        // Süreyi oyun ölçer (bağlantı koparsa sonuç sonradan da gelebilir); sunucu üst ve alt sınırı kontrol eder
        g.MapPost("/complete", async (DailyPuzzleRequest req, HttpContext ctx, GameDbContext db, WordCache cache, DailyGoals daily,
                                      GameSettings settings, Microsoft.Extensions.Caching.Memory.IMemoryCache mem) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var mine = await db.DailyPuzzleResults.AsNoTracking().FirstOrDefaultAsync(x => x.PlayerId == p.Id && x.Date == req.Date);
            if (mine is null) return Results.BadRequest("Bu bulmacaya başlanmamış.");
            if (mine.CompletedAt is not null)   // cevap yolda kaybolduysa kayıtlı sonuç döner
                return Results.Ok(new { result = await ResultViewAsync(db, cache, mine), points = 0, coins = 0, player = await playerView(db, p) });

            var words = await WordsAsync(db, cache, req.Date);
            var results = (req.Results ?? []).GroupBy(r => r.WordId).ToDictionary(x => x.Key, x => x.First());
            if (words.Any(w => !results.ContainsKey(w.Id))) return Results.BadRequest("Bulmacanın bütün kelimeleri bulunmadı.");
            var now = DateTime.UtcNow;
            var max = (long)(now - mine.StartedAt).TotalMilliseconds + 5_000;
            var min = words.Sum(w => w.German.Length) * (long)MinMsPerLetter;
            if (req.DurationMs < min || req.DurationMs > max) return Results.BadRequest("Bulmaca süresi geçersiz.");

            var hinted = Math.Max(words.Count(w => results[w.Id].Hinted), Math.Min(mine.HintsUsed, 1));
            var unaided = words.Count - hinted;
            await using var tx = await db.Database.BeginTransactionAsync();
            if (await db.DailyPuzzleResults.Where(x => x.PlayerId == p.Id && x.Date == req.Date && x.CompletedAt == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.CompletedAt, now).SetProperty(x => x.DurationMs, req.DurationMs)
                                              .SetProperty(x => x.Unaided, unaided)) == 0)
                return Results.Conflict(new { error = "Bulmaca zaten kaydedildi.", done = true });

            var coins = settings.Int("puzzle.coins");
            var points = unaided * settings.Int("puzzle.wordPoints");
            p.Coins += coins;
            p.Score += points;
            p.LastPlayedAt = now;
            if (points > 0) db.ScoreEvents.Add(new ScoreEvent { PlayerId = p.Id, Points = points, At = now });
            var repeats = 0;   // KEL-85
            foreach (var w in words)   // kelimeler sözlüğe ve tekrar listesine girer
            {
                var lw = await db.LearnedWords.FindAsync(p.Id, w.Id);
                if (lw is null) db.LearnedWords.Add(lw = new LearnedWord { PlayerId = p.Id, WordId = w.Id });
                var hard = SpacedRepetition.IsHard(results[w.Id].Hinted, results[w.Id].Seconds);
                if (DailyGoals.IsRepeat(lw, hard, now)) repeats++;
                lw.TimesFound++;
                lw.LastSeen = now;
                SpacedRepetition.Apply(lw, hard, now);
            }
            var goal = await daily.OnLevelCompletedAsync(db, p, words.Count, repeats: repeats);   // seri ve günlük hedef için bir bölüm sayılır
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            mem.Remove("lb:all"); mem.Remove("lb:week");
            mine = await db.DailyPuzzleResults.AsNoTracking().FirstAsync(x => x.PlayerId == p.Id && x.Date == req.Date);
            return Results.Ok(new { result = await ResultViewAsync(db, cache, mine), points, coins, daily = goal, player = await playerView(db, p) });
        });

        // Günün sıralaması: ad ve sonuç, sadece giriş yapanlara (KEL-74 ile aynı kural)
        g.MapGet("/ranking", async (HttpContext ctx, GameDbContext db, DailyGoals daily) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            ctx.Response.Headers.CacheControl = "private, no-store";
            var day = daily.Today();
            var rows = await (from r in Ranked(db, day)
                              join x in db.Players on r.PlayerId equals x.Id
                              orderby r.Unaided descending, r.DurationMs, r.CompletedAt
                              select new { r.PlayerId, x.Name, x.Avatar, r.Unaided, r.DurationMs }).Take(RankingSize).ToListAsync();
            return Results.Ok(rows.Select((r, i) => new { rank = i + 1, r.Name, avatar = Shop.AvatarIcon(r.Avatar), r.Unaided, r.DurationMs, me = r.PlayerId == p.Id }));
        });

        // Paylaş düğmesine basıldı (panelde sayılır; kime paylaşıldığı bilinmez)
        g.MapPost("/share", async (HttpContext ctx, GameDbContext db, DailyGoals daily) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var (day, now) = (daily.Today(), DateTime.UtcNow);
            await db.DailyPuzzleResults.Where(x => x.PlayerId == p.Id && x.Date == day && x.CompletedAt != null && x.SharedAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.SharedAt, now));
            return Results.NoContent();
        });
    }
}

public record DailyPuzzleWord(int WordId, bool Hinted, int Seconds);
public record DailyPuzzleRequest(DateOnly Date, int DurationMs, List<DailyPuzzleWord>? Results);
