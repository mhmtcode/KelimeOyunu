using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace KelimeOyunu.Admin;

/// <summary>
/// KEL-57 (gösterge paneli, oyun istatistikleri) ve KEL-58 (kelime istatistikleri).
/// Veriler KEL-56 kayıtlarından (LevelSessions, WordAttempts, WrongGuesses) gelir; ağır sorgular 5 dk önbellekte.
/// Gün sınırları Stats:TimeZone (Europe/Berlin) saatine göre.
/// </summary>
public static class AdminStatsApi
{
    static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);

    public sealed record Range(DateTime FromUtc, DateTime ToUtc, DateOnly From, DateOnly To, TimeZoneInfo Zone)
    {
        public TimeSpan Length => ToUtc - FromUtc;
        public Range Previous => new(FromUtc - Length, FromUtc, From.AddDays(-(To.DayNumber - From.DayNumber + 1)), From.AddDays(-1), Zone);
        public DateOnly LocalDate(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone));
    }

    public static TimeZoneInfo Zone(IConfiguration cfg) => StatsService.FindZone(cfg.GetValue("Stats:TimeZone", "Europe/Berlin")!);

    /// <summary>?from=2026-12-01&amp;to=2026-12-20 (yerel gün, ikisi dahil). Varsayılan son 30 gün.</summary>
    public static Range ParseRange(string? from, string? to, TimeZoneInfo zone, int defaultDays = 30)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
        var t = DateOnly.TryParse(to, System.Globalization.CultureInfo.InvariantCulture, out var tt) ? tt : today;
        var f = DateOnly.TryParse(from, System.Globalization.CultureInfo.InvariantCulture, out var ff) ? ff : t.AddDays(-(defaultDays - 1));
        if (f > t) (f, t) = (t, f);
        if (t.DayNumber - f.DayNumber > 366) f = t.AddDays(-366);
        DateTime Utc(DateOnly d) => TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(TimeOnly.MinValue), zone);
        return new Range(Utc(f), Utc(t.AddDays(1)), f, t, zone);
    }

    sealed record S(string Id, int PlayerId, int LevelNo, DateTime StartedAt, DateTime? CompletedAt, int? DurationSec, int? Stars,
                    int HintsUsed, int WordsFound, int WordsTotal, string? Platform, bool IsPwa, string? Kind);

    static Task<List<S>> SessionsAsync(GameDbContext db, DateTime from, DateTime to) =>
        db.LevelSessions.AsNoTracking().Where(s => s.StartedAt >= from && s.StartedAt < to)
            .Select(s => new S(s.Id, s.PlayerId, s.LevelNo, s.StartedAt, s.CompletedAt, s.DurationSec, s.Stars, s.HintsUsed, s.WordsFound, s.WordsTotal, s.Platform, s.IsPwa, s.Kind))
            .ToListAsync();

    static async Task<T> Cached<T>(IMemoryCache cache, string key, Func<Task<T>> f) =>
        (await cache.GetOrCreateAsync("adminstats:" + key, e => { e.AbsoluteExpirationRelativeToNow = CacheFor; return f(); }))!;

    static bool Abandoned(S s) => s.CompletedAt is null && s.StartedAt < DateTime.UtcNow - StatsService.AbandonAfter;

    public static void Map(RouteGroupBuilder api)
    {
        // Üst çubuk için küçük özet
        api.MapGet("/summary", async (GameDbContext db) => Results.Ok(new
        {
            version = AppInfo.Version,
            words = await db.Words.CountAsync(w => w.IsActive),
            players = await db.Players.CountAsync(p => p.Status != PlayerStatus.System),
            newMessages = await db.Feedbacks.CountAsync(f => f.Status == FeedbackStatus.New),
        }));

        api.MapGet("/stats/overview", async (string? from, string? to, GameDbContext db, IMemoryCache cache, IConfiguration cfg) =>
        {
            var r = ParseRange(from, to, Zone(cfg));
            return Results.Ok(await Cached(cache, $"overview:{r.From}:{r.To}", async () =>
            {
                async Task<object> Period(Range p)
                {
                    var ss = await SessionsAsync(db, p.FromUtc, p.ToUtc);
                    var completed = ss.Count(s => s.CompletedAt != null);
                    var found = ss.Sum(s => s.WordsFound);
                    var hints = ss.Sum(s => s.HintsUsed);
                    return new
                    {
                        activePlayers = ss.Select(s => s.PlayerId).Distinct().Count(),
                        newPlayers = await db.Players.CountAsync(x => x.CreatedAt >= p.FromUtc && x.CreatedAt < p.ToUtc && x.Status != PlayerStatus.System),
                        sessions = ss.Count,
                        completed,
                        completionRate = ss.Count == 0 ? 0 : Math.Round(100.0 * completed / ss.Count, 1),
                        abandoned = ss.Count(Abandoned),
                        avgDuration = Math.Round(ss.Where(s => s.CompletedAt != null && s.DurationSec != null).Select(s => (double)s.DurationSec!).DefaultIfEmpty(0).Average(), 1),
                        wordsFound = found,
                        hints,
                        hintRate = found == 0 ? 0 : Math.Round(100.0 * hints / found, 1),
                    };
                }
                var now = DateTime.UtcNow;
                async Task<int> Active(int days) => await db.LevelSessions.Where(s => s.StartedAt >= now.AddDays(-days)).Select(s => s.PlayerId).Distinct().CountAsync();
                var words = await db.Words.GroupBy(w => new { w.Cefr, w.IsActive }).Select(g => new { g.Key.Cefr, g.Key.IsActive, N = g.Count() }).ToListAsync();
                return new
                {
                    from = r.From, to = r.To,
                    current = await Period(r), previous = await Period(r.Previous),
                    dau = await Active(1), wau = await Active(7), mau = await Active(30),
                    totalPlayers = await db.Players.CountAsync(p => p.Status != PlayerStatus.System),
                    words = WordValidator.Levels.Select(c => new
                    {
                        cefr = c,
                        active = words.Where(x => x.Cefr == c && x.IsActive).Sum(x => x.N),
                        passive = words.Where(x => x.Cefr == c && !x.IsActive).Sum(x => x.N),
                    }),
                    trackingSince = await db.LevelSessions.Where(s => s.WordsTotal > 0).MinAsync(s => (DateTime?)s.StartedAt),
                };
            }));
        });

        api.MapGet("/stats/daily", async (string? from, string? to, GameDbContext db, IMemoryCache cache, IConfiguration cfg) =>
        {
            var r = ParseRange(from, to, Zone(cfg));
            return Results.Ok(await Cached(cache, $"daily:{r.From}:{r.To}", async () =>
            {
                var ss = await SessionsAsync(db, r.FromUtc, r.ToUtc);
                var newP = await db.Players.Where(p => p.CreatedAt >= r.FromUtc && p.CreatedAt < r.ToUtc && p.Status != PlayerStatus.System)
                    .Select(p => p.CreatedAt).ToListAsync();
                var byDay = ss.GroupBy(s => r.LocalDate(s.StartedAt)).ToDictionary(g => g.Key);
                var newByDay = newP.GroupBy(r.LocalDate).ToDictionary(g => g.Key, g => g.Count());
                var days = new List<object>();
                for (var d = r.From; d <= r.To; d = d.AddDays(1))
                {
                    byDay.TryGetValue(d, out var g);
                    days.Add(new
                    {
                        date = d, active = g?.Select(s => s.PlayerId).Distinct().Count() ?? 0, newPlayers = newByDay.GetValueOrDefault(d),
                        sessions = g?.Count() ?? 0, completed = g?.Count(s => s.CompletedAt != null) ?? 0,
                        wordsFound = g?.Sum(s => s.WordsFound) ?? 0, hints = g?.Sum(s => s.HintsUsed) ?? 0,
                    });
                }
                return days;
            }));
        });

        api.MapGet("/stats/heatmap", async (string? from, string? to, GameDbContext db, IMemoryCache cache, IConfiguration cfg) =>
        {
            var r = ParseRange(from, to, Zone(cfg));
            return Results.Ok(await Cached(cache, $"heat:{r.From}:{r.To}", async () =>
            {
                var grid = new int[7, 24];
                foreach (var s in await SessionsAsync(db, r.FromUtc, r.ToUtc))
                {
                    var l = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(s.StartedAt, DateTimeKind.Utc), r.Zone);
                    grid[((int)l.DayOfWeek + 6) % 7, l.Hour]++;   // 0 = pazartesi
                }
                return Enumerable.Range(0, 7).Select(d => Enumerable.Range(0, 24).Select(h => grid[d, h]).ToArray()).ToArray();
            }));
        });

        api.MapGet("/stats/platforms", async (string? from, string? to, GameDbContext db, IMemoryCache cache, IConfiguration cfg) =>
        {
            var r = ParseRange(from, to, Zone(cfg));
            return Results.Ok(await Cached(cache, $"plat:{r.From}:{r.To}", async () =>
                (await SessionsAsync(db, r.FromUtc, r.ToUtc)).GroupBy(s => new { Platform = s.Platform ?? "bilinmiyor", s.IsPwa })
                    .Select(g => new { g.Key.Platform, g.Key.IsPwa, sessions = g.Count(), players = g.Select(s => s.PlayerId).Distinct().Count() })
                    .OrderByDescending(x => x.sessions).ToList()));
        });

        // KEL-82: bölüm türleri. Özel bölümler oyuncuyu tutuyor mu, yoksa yarıda mı bırakılıyor?
        api.MapGet("/stats/kinds", async (string? from, string? to, GameDbContext db, IMemoryCache cache, IConfiguration cfg) =>
        {
            var r = ParseRange(from, to, Zone(cfg), 90);
            return Results.Ok(await Cached(cache, $"kinds:{r.From}:{r.To}", async () =>
                (await SessionsAsync(db, r.FromUtc, r.ToUtc)).Where(s => s.LevelNo >= LevelKinds.FirstSpecialLevel)
                    .GroupBy(s => s.Kind ?? LevelKinds.Normal).Select(g =>
                    {
                        var done = g.Where(s => s.CompletedAt != null).ToList();
                        return new
                        {
                            kind = g.Key, plays = g.Count(), players = g.Select(s => s.PlayerId).Distinct().Count(),
                            completionRate = Math.Round(100.0 * done.Count / g.Count(), 1),
                            abandonRate = Math.Round(100.0 * g.Count(Abandoned) / g.Count(), 1),
                            avgDuration = Math.Round(done.Select(s => (double)(s.DurationSec ?? 0)).DefaultIfEmpty(0).Average(), 1),
                            avgHints = Math.Round(done.Select(s => (double)s.HintsUsed).DefaultIfEmpty(0).Average(), 2),
                        };
                    }).OrderByDescending(x => x.plays).ToList()));
        });

        // KEL-84: dükkânda ne satılıyor, oyuncularda ne kadar altın birikiyor?
        api.MapGet("/stats/shop", async (string? from, string? to, GameDbContext db, IMemoryCache cache, IConfiguration cfg) =>
        {
            var r = ParseRange(from, to, Zone(cfg), 30);
            return Results.Ok(await Cached(cache, $"shop:{r.From}:{r.To}", async () =>
            {
                var sold = await db.PlayerItems.AsNoTracking().Where(x => x.At >= r.FromUtc && x.At < r.ToUtc).ToListAsync();
                var coins = await db.Players.Where(p => p.Status == PlayerStatus.Active && p.LastPlayedAt >= r.FromUtc && p.LastPlayedAt < r.ToUtc)
                    .Select(p => p.Coins).OrderBy(c => c).ToListAsync();
                return new
                {
                    players = coins.Count, avgCoins = Math.Round(coins.DefaultIfEmpty(0).Average()), medianCoins = coins.Count == 0 ? 0 : coins[coins.Count / 2],
                    chests = sold.Count(x => x.ItemId.StartsWith("chest-") || x.ItemId.StartsWith("world-")),
                    // Seri koruma tekrar tekrar alındığı için burada sayılmaz
                    items = Shop.Items.Where(i => i.Type != Shop.Shield)
                        .Select(i => new { name = $"{i.Icon} {i.Name}", sold = sold.Count(x => x.ItemId == i.Id), coins = sold.Where(x => x.ItemId == i.Id).Sum(x => x.Price) })
                        .OrderByDescending(x => x.sold).ToList(),
                };
            }));
        });

        // KEL-86: günün bulmacası, gün gün
        api.MapGet("/stats/puzzle", async (string? from, string? to, GameDbContext db, IMemoryCache cache, IConfiguration cfg) =>
        {
            var r = ParseRange(from, to, Zone(cfg), 30);
            return Results.Ok(await Cached(cache, $"puzzle:{r.From}:{r.To}", async () =>
                (await db.DailyPuzzleResults.AsNoTracking().Where(x => x.Date >= r.From && x.Date <= r.To).ToListAsync())
                    .GroupBy(x => x.Date).OrderByDescending(g => g.Key).Select(g =>
                    {
                        var done = g.Where(x => x.CompletedAt != null).ToList();
                        return new
                        {
                            date = g.Key, no = DailyPuzzles.NumberOf(g.Key), started = g.Count(), finished = done.Count,
                            shared = g.Count(x => x.SharedAt != null),
                            avgSeconds = Math.Round(done.Select(x => x.DurationMs / 1000.0).DefaultIfEmpty(0).Average()),
                            avgUnaided = Math.Round(done.Select(x => (double)x.Unaided).DefaultIfEmpty(0).Average(), 1),
                        };
                    }).ToList()));
        });

        // Oyuncuların ulaştığı bölüm ve seviye dağılımı
        api.MapGet("/stats/reached", async (GameDbContext db, IMemoryCache cache) => Results.Ok(await Cached(cache, "reached", async () =>
        {
            var levels = await db.Players.Where(p => p.Status != PlayerStatus.System).Select(p => p.UnlockedLevel).ToListAsync();
            int Bucket(int l) => (l - 1) / 5;
            return new
            {
                buckets = levels.GroupBy(l => Bucket(Math.Max(1, l))).OrderBy(g => g.Key)
                    .Select(g => new { label = $"{g.Key * 5 + 1}–{g.Key * 5 + 5}", players = g.Count() }),
                cefr = WordValidator.Levels.Select(c => new { cefr = c, players = levels.Count(l => CefrOf(l) == c) }),
            };
        })));

        api.MapGet("/stats/levels", async (string? from, string? to, GameDbContext db, IMemoryCache cache, IConfiguration cfg) =>
        {
            var r = ParseRange(from, to, Zone(cfg), 90);
            return Results.Ok(await Cached(cache, $"levels:{r.From}:{r.To}", async () =>
            {
                var ss = await SessionsAsync(db, r.FromUtc, r.ToUtc);
                var weekAgo = DateTime.UtcNow.AddDays(-7);
                var stopped = await db.Players.Where(p => p.Status == PlayerStatus.Active && (p.LastPlayedAt ?? p.CreatedAt) < weekAgo)
                    .GroupBy(p => p.UnlockedLevel).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
                return ss.GroupBy(s => s.LevelNo).OrderBy(g => g.Key).Select(g =>
                {
                    var done = g.Where(s => s.CompletedAt != null).ToList();
                    var abandoned = g.Count(Abandoned);
                    var plays = g.Count();
                    var avgHints = done.Count == 0 ? 0 : done.Average(s => s.HintsUsed);
                    var abandonRate = plays == 0 ? 0 : 100.0 * abandoned / plays;
                    return new
                    {
                        level = g.Key, plays, players = g.Select(s => s.PlayerId).Distinct().Count(),
                        completionRate = Math.Round(100.0 * done.Count / plays, 1),
                        abandonRate = Math.Round(abandonRate, 1),
                        avgDuration = done.Count == 0 ? 0 : Math.Round(done.Average(s => s.DurationSec ?? 0), 1),
                        avgHints = Math.Round(avgHints, 2),
                        avgStars = done.Count == 0 ? 0 : Math.Round(done.Average(s => s.Stars ?? 0), 2),
                        stoppedHere = stopped.GetValueOrDefault(g.Key),
                        flagged = abandonRate > 40 || avgHints > 3,   // tıkanma noktası: zorluk ayarı gerekebilir
                    };
                }).ToList();
            }));
        });

        api.MapGet("/stats/funnel", async (GameDbContext db, IMemoryCache cache) => Results.Ok(await Cached(cache, "funnel", async () =>
        {
            var players = await db.Players.CountAsync(p => p.Status != PlayerStatus.System);
            var played = await db.LevelSessions.Select(s => s.PlayerId).Distinct().CountAsync();
            async Task<int> Done(int n) => await db.LevelResults.Where(x => x.LevelNo == n).Select(x => x.PlayerId).Distinct().CountAsync();
            return new object[]
            {
                new { step = "Kayıt (Hemen oyna ya da isimle)", players },
                new { step = "Bir bölüme başladı", players = Math.Max(played, await Done(1)) },
                new { step = "1. bölümü bitirdi", players = await Done(1) },
                new { step = "5. bölümü bitirdi", players = await Done(5) },
                new { step = "10. bölümü bitirdi", players = await Done(10) },
                new { step = "20. bölümü bitirdi", players = await Done(20) },
            };
        })));

        // Kayıt haftasına göre geri dönüş: kayıttan N gün sonra (veya daha sonra) en az bir bölüm oynayanlar
        api.MapGet("/stats/retention", async (GameDbContext db, IMemoryCache cache, IConfiguration cfg) => Results.Ok(await Cached(cache, "retention", async () =>
        {
            var zone = Zone(cfg);
            var since = DateTime.UtcNow.AddDays(-7 * 12);
            var players = await db.Players.Where(p => p.CreatedAt >= since && p.Status != PlayerStatus.System).Select(p => new { p.Id, p.CreatedAt }).ToListAsync();
            var ids = players.Select(p => p.Id).ToList();
            var last = await db.LevelSessions.Where(s => ids.Contains(s.PlayerId)).GroupBy(s => s.PlayerId)
                .Select(g => new { g.Key, Last = g.Max(s => s.StartedAt) }).ToDictionaryAsync(x => x.Key, x => x.Last);
            DateOnly WeekOf(DateTime utc)
            {
                var d = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));
                return d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
            }
            var now = DateTime.UtcNow;
            return players.GroupBy(p => WeekOf(p.CreatedAt)).OrderByDescending(g => g.Key).Select(g =>
            {
                double? Rate(int days)
                {
                    var eligible = g.Where(p => now - p.CreatedAt >= TimeSpan.FromDays(days)).ToList();
                    if (eligible.Count == 0) return null;   // henüz o kadar gün geçmedi
                    return Math.Round(100.0 * eligible.Count(p => last.TryGetValue(p.Id, out var l) && l - p.CreatedAt >= TimeSpan.FromDays(days)) / eligible.Count, 1);
                }
                return new { week = g.Key, players = g.Count(), day1 = Rate(1), day7 = Rate(7), day30 = Rate(30) };
            }).ToList();
        })));

        // ---------------- KEL-58: kelime istatistikleri ----------------
        api.MapGet("/stats/words", async (string? cefr, string? sort, string? list, int? page, GameDbContext db, IMemoryCache cache) =>
        {
            var stats = await Cached(cache, "wordstats", () => WordStatsAsync(db));
            var words = await db.Words.AsNoTracking().Where(w => cefr == null || w.Cefr == cefr).ToListAsync();
            var learned = await Cached(cache, "learnedbox", async () =>
                await db.LearnedWords.Where(l => l.Box >= 4).GroupBy(l => l.WordId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N));
            var avgByCefr = AvgDifficultyByCefr(stats, await db.Words.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Cefr));

            var rows = words.Select(w =>
            {
                var s = stats.GetValueOrDefault(w.Id);
                return new
                {
                    w.Id, w.Cefr, w.Article, w.German, w.Turkish, w.IsActive,
                    seen = s?.Seen ?? 0, hintRate = s is null ? 0 : Math.Round(s.HintRate * 100, 1),
                    avgSeconds = s?.AvgSeconds ?? 0, avgWrong = s?.AvgWrong ?? 0, learnedBy = learned.GetValueOrDefault(w.Id),
                    difficulty = s?.Difficulty, warning = s is { Seen: >= 5 } ? LevelWarning(w.Cefr, s.Difficulty, avgByCefr) : null,
                };
            });
            rows = list switch
            {
                "easiest" => rows.Where(x => x.seen >= 3).OrderBy(x => x.difficulty),
                "unseen" => rows.Where(x => x.IsActive && x.seen <= 1).OrderBy(x => x.seen).ThenBy(x => x.German),
                "hinted" => rows.Where(x => x.seen >= 3).OrderByDescending(x => x.hintRate),
                "mismatch" => rows.Where(x => x.warning != null).OrderByDescending(x => x.difficulty),
                _ => sort switch
                {
                    "seen" => rows.OrderByDescending(x => x.seen),
                    "time" => rows.Where(x => x.seen > 0).OrderByDescending(x => x.avgSeconds),
                    "hint" => rows.Where(x => x.seen > 0).OrderByDescending(x => x.hintRate),
                    _ => rows.Where(x => x.seen >= 3).OrderByDescending(x => x.difficulty),
                },
            };
            var all = rows.ToList();
            var p = Math.Max(1, page ?? 1);
            return Results.Ok(new
            {
                total = all.Count, page = p, items = all.Skip((p - 1) * 50).Take(50),
                avgDifficulty = avgByCefr,
                trackingSince = await db.LevelSessions.Where(s => s.WordsTotal > 0).MinAsync(s => (DateTime?)s.StartedAt),
            });
        });

        api.MapGet("/stats/words/{id:int}", async (int id, GameDbContext db, IConfiguration cfg) =>
        {
            var zone = Zone(cfg);
            var rows = await (from a in db.WordAttempts.AsNoTracking()
                              join s in db.LevelSessions.AsNoTracking() on a.SessionId equals s.Id
                              where a.WordId == id
                              select new { s.StartedAt, a.Hinted, a.SecondsToFind, a.WrongTriesBefore }).ToListAsync();
            return Results.Ok(rows.GroupBy(x => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(x.StartedAt, DateTimeKind.Utc), zone)))
                .OrderBy(g => g.Key).Select(g => new
                {
                    date = g.Key, seen = g.Count(), hinted = g.Count(x => x.Hinted),
                    avgSeconds = Math.Round(g.Average(x => (double)(x.SecondsToFind ?? 0)), 1),
                    avgWrong = Math.Round(g.Average(x => (double)x.WrongTriesBefore), 2),
                }));
        });

        api.MapGet("/stats/wrong-guesses", async (int? minPlayers, GameDbContext db) =>
        {
            var min = Math.Max(1, minPlayers ?? 1);
            var ignored = (await db.IgnoredGuesses.Select(i => i.Text).ToListAsync()).ToHashSet();
            var existing = (await db.Words.Select(w => w.German.ToUpper()).ToListAsync()).ToHashSet();
            var rows = await (from g in db.WrongGuesses.AsNoTracking()
                              join s in db.LevelSessions.AsNoTracking() on g.SessionId equals s.Id
                              select new { g.Text, s.PlayerId, g.At }).ToListAsync();
            return Results.Ok(rows.Where(r => !ignored.Contains(r.Text))
                .GroupBy(r => r.Text).Select(g => new
                {
                    text = g.Key, tries = g.Count(), players = g.Select(x => x.PlayerId).Distinct().Count(), last = g.Max(x => x.At),
                    inList = existing.Contains(g.Key),
                })
                .Where(x => x.players >= min).OrderByDescending(x => x.players).ThenByDescending(x => x.tries).Take(200));
        });

        api.MapPost("/stats/wrong-guesses/{text}/ignore", async (string text, HttpContext ctx, GameDbContext db) =>
        {
            var t = StatsService.CleanGuess(text);
            if (t is null) return Results.BadRequest(new { error = "Geçersiz metin." });
            if (await db.IgnoredGuesses.FindAsync(t) is null) db.IgnoredGuesses.Add(new IgnoredGuess { Text = t });
            Audit.Add(db, ctx, "guess.ignore", "guess", t);
            await db.SaveChangesAsync();
            return Results.Ok();
        });

        // Öğrenme ve tekrar sistemi sağlığı
        api.MapGet("/stats/learning", async (GameDbContext db, IMemoryCache cache) => Results.Ok(await Cached(cache, "learning", async () =>
        {
            var now = DateTime.UtcNow;
            var lw = await db.LearnedWords.AsNoTracking().Select(l => new { l.PlayerId, l.Box, l.NextReview, l.Word!.Cefr }).ToListAsync();
            var players = Math.Max(1, lw.Select(l => l.PlayerId).Distinct().Count());
            return new
            {
                players = lw.Select(l => l.PlayerId).Distinct().Count(),
                learnedPerPlayer = WordValidator.Levels.Select(c => new { cefr = c, avg = Math.Round(lw.Count(l => l.Cefr == c && l.Box >= 4) / (double)players, 1) }),
                boxes = Enumerable.Range(0, 6).Select(b => new { box = b, words = lw.Count(l => l.Box == b) }),
                due = lw.Count(l => l.NextReview <= now),
            };
        })));
    }

    public static string CefrOf(int unlockedLevel) => LevelGenerator.CefrOf(unlockedLevel);

    public sealed record WordStat(int Seen, double HintRate, double AvgSeconds, double AvgWrong, int Difficulty);

    /// <summary>Zorluk puanı (0–100): ipucu oranı %50, bulma süresi %30, yanlış deneme %20 ağırlıklı.</summary>
    public static int DifficultyScore(double hintRate, double avgSeconds, double avgWrong) =>
        (int)Math.Round(hintRate * 50 + Math.Min(avgSeconds / 60.0, 1) * 30 + Math.Min(avgWrong / 3.0, 1) * 20);

    public static async Task<Dictionary<int, WordStat>> WordStatsAsync(GameDbContext db)
    {
        var rows = await db.WordAttempts.AsNoTracking().GroupBy(a => a.WordId).Select(g => new
        {
            g.Key, Seen = g.Count(), Hinted = g.Count(a => a.Hinted),
            Sec = g.Average(a => (double?)a.SecondsToFind) ?? 0, Wrong = g.Average(a => (double)a.WrongTriesBefore),
        }).ToListAsync();
        return rows.ToDictionary(r => r.Key, r =>
        {
            var hr = r.Seen == 0 ? 0 : (double)r.Hinted / r.Seen;
            return new WordStat(r.Seen, hr, Math.Round(r.Sec, 1), Math.Round(r.Wrong, 2), DifficultyScore(hr, r.Sec, r.Wrong));
        });
    }

    static Dictionary<string, double> AvgDifficultyByCefr(Dictionary<int, WordStat> stats, Dictionary<int, string> cefrOf) =>
        stats.Where(kv => kv.Value.Seen >= 5 && cefrOf.ContainsKey(kv.Key)).GroupBy(kv => cefrOf[kv.Key])
             .ToDictionary(g => g.Key, g => Math.Round(g.Average(kv => kv.Value.Difficulty), 1));

    /// <summary>"A1 olarak işaretli ama B1 kelimeleri kadar zor" uyarısı: kelimenin zorluğu daha üst
    /// bir seviyenin ortalamasına ulaşıyorsa (ve o seviye kendi seviyesinden belirgin zorsa).</summary>
    public static string? LevelWarning(string cefr, int difficulty, Dictionary<string, double> avg)
    {
        var idx = Array.IndexOf(WordValidator.Levels, cefr);
        if (idx < 0) return null;
        var own = avg.GetValueOrDefault(cefr, double.NaN);
        for (var i = WordValidator.Levels.Length - 1; i > idx; i--)
        {
            var lvl = WordValidator.Levels[i];
            if (avg.TryGetValue(lvl, out var a) && difficulty >= a && (double.IsNaN(own) || a >= own + 5))
                return $"{cefr} olarak işaretli ama {lvl} kelimeleri kadar zor";
        }
        return null;
    }
}
