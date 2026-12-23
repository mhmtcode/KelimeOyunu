using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace KelimeOyunu.Admin;

/// <summary>KEL-59: oyuncu listesi, detay ve işlemler. Her işlem denetim kaydına yazılır (KEL-60).</summary>
public static class AdminPlayersApi
{
    public const string DeletedPlayerKey = "__SILINMIS_OYUNCU__";
    public sealed record NameBody(string? Name);
    public sealed record AdjustBody(int? Score, int? Coins, string? Reason);
    public sealed record IdsBody(List<int>? Ids);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/players", async (string? q, string? status, string? sort, string? dir, int? page, GameDbContext db) =>
        {
            var now = DateTime.UtcNow;
            var query = db.Players.AsNoTracking().Where(p => p.Status != PlayerStatus.System);
            switch (status)
            {
                case "active7": var d7 = now.AddDays(-7); query = query.Where(p => p.LastPlayedAt >= d7); break;
                case "never": query = query.Where(p => !db.LevelResults.Any(r => r.PlayerId == p.Id)); break;
                case "banned": query = query.Where(p => p.Status == PlayerStatus.Banned); break;
                case "hidden": query = query.Where(p => p.HiddenFromLeaderboard); break;
            }
            var list = await query.Select(p => new
            {
                p.Id, p.Name, p.NameKey, p.Score, p.Coins, p.UnlockedLevel, p.CreatedAt, p.LastPlayedAt, p.Status, p.HiddenFromLeaderboard,
                Learned = db.LearnedWords.Count(l => l.PlayerId == p.Id),
            }).ToListAsync();
            if (!string.IsNullOrWhiteSpace(q)) { var k = Auth.NameKey(q.Trim()); list = list.Where(p => p.NameKey.Contains(k)).ToList(); }
            var suspicious = await SuspiciousAsync(db);
            var desc = dir != "asc";
            var sorted = sort switch
            {
                "name" => desc ? list.OrderByDescending(p => p.Name) : list.OrderBy(p => p.Name),
                "level" => desc ? list.OrderByDescending(p => p.UnlockedLevel) : list.OrderBy(p => p.UnlockedLevel),
                "created" => desc ? list.OrderByDescending(p => p.CreatedAt) : list.OrderBy(p => p.CreatedAt),
                "last" => desc ? list.OrderByDescending(p => p.LastPlayedAt) : list.OrderBy(p => p.LastPlayedAt),
                "learned" => desc ? list.OrderByDescending(p => p.Learned) : list.OrderBy(p => p.Learned),
                _ => desc ? list.OrderByDescending(p => p.Score) : list.OrderBy(p => p.Score),
            };
            var pg = Math.Max(1, page ?? 1);
            return Results.Ok(new
            {
                total = list.Count, page = pg,
                items = sorted.Skip((pg - 1) * 50).Take(50).Select(p => new
                {
                    p.Id, p.Name, p.Score, p.Coins, level = Math.Max(1, p.UnlockedLevel - 1), cefr = AdminStatsApi.CefrOf(p.UnlockedLevel),
                    p.Learned, p.CreatedAt, p.LastPlayedAt, p.Status, hidden = p.HiddenFromLeaderboard,
                    suspicious = suspicious.GetValueOrDefault(p.Id),
                }),
            });
        });

        api.MapGet("/players/{id:int}", async (int id, GameDbContext db) =>
        {
            var p = await db.Players.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Status != PlayerStatus.System);
            if (p is null) return Results.NotFound();
            var suspicious = await SuspiciousAsync(db, id);
            return Results.Ok(new
            {
                player = new
                {
                    p.Id, p.Name, p.Score, p.Coins, level = Math.Max(1, p.UnlockedLevel - 1), cefr = AdminStatsApi.CefrOf(p.UnlockedLevel),
                    p.CreatedAt, p.LastPlayedAt, p.Status, hidden = p.HiddenFromLeaderboard,
                    hasRecoveryCode = p.RecoveryHash != null,   // kodun kendisi asla gösterilmez
                    totalStars = await db.LevelResults.Where(r => r.PlayerId == id).SumAsync(r => (int?)r.Stars) ?? 0,
                    completedLevels = await db.LevelResults.CountAsync(r => r.PlayerId == id),
                    suspicious = suspicious.GetValueOrDefault(id),
                },
                learnedByCefr = await db.LearnedWords.Where(l => l.PlayerId == id).GroupBy(l => l.Word!.Cefr)
                    .Select(g => new { cefr = g.Key, count = g.Count() }).ToListAsync(),
                sessions = await db.LevelSessions.Where(s => s.PlayerId == id).OrderByDescending(s => s.StartedAt).Take(100)
                    .Select(s => new { s.StartedAt, s.LevelNo, s.CompletedAt, s.DurationSec, s.Stars, s.HintsUsed, s.Score, s.Platform, s.IsPwa }).ToListAsync(),
                scores = await db.ScoreEvents.Where(e => e.PlayerId == id).OrderByDescending(e => e.At).Take(100)
                    .Select(e => new { e.At, e.Points }).ToListAsync(),
                learned = await db.LearnedWords.Where(l => l.PlayerId == id).OrderByDescending(l => l.LastSeen).Take(300)
                    .Select(l => new { l.WordId, l.Word!.Cefr, l.Word.Article, l.Word.German, l.Word.Turkish, l.Box, l.TimesFound, l.LastSeen }).ToListAsync(),
                tokens = await db.PlayerTokens.Where(t => t.PlayerId == id).OrderByDescending(t => t.LastUsedAt)
                    .Select(t => new { t.CreatedAt, t.LastUsedAt }).ToListAsync(),
                history = await db.AdminAudits.Where(a => a.EntityType == "player" && a.EntityId == id.ToString())
                    .OrderByDescending(a => a.At).Take(50).ToListAsync(),
            });
        });

        api.MapPut("/players/{id:int}/name", async (int id, NameBody body, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
        {
            var p = await Find(db, id);
            if (p is null) return Results.NotFound();
            // Admin isim düzeltirken de oyuncu kuralları geçerli (KEL-40): 2–20 karakter, benzersiz, küfür yok
            if (Auth.ValidateName(body.Name, out var name) is { } err) return Results.BadRequest(new { error = err });
            var key = Auth.NameKey(name);
            if (await db.Players.AnyAsync(x => x.NameKey == key && x.Id != id)) return Results.Conflict(new { error = "Bu isim kullanılıyor." });
            Audit.Add(db, ctx, "player.rename", "player", id, new { p.Name }, new { Name = name });
            p.Name = name; p.NameKey = key; p.IsGuest = false;
            await db.SaveChangesAsync();
            ClearLeaderboard(cache);
            return Results.Ok();
        });

        api.MapPost("/players/{id:int}/{action}", async (int id, string action, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
        {
            var p = await Find(db, id);
            if (p is null) return Results.NotFound();
            object? result = null;
            switch (action)
            {
                case "ban": p.Status = PlayerStatus.Banned; break;          // anahtarlar kalır: oyuncu "askıya alındı" mesajını görür
                case "unban": p.Status = PlayerStatus.Active; break;
                case "hide": p.HiddenFromLeaderboard = true; break;
                case "show": p.HiddenFromLeaderboard = false; break;
                case "revoke-tokens":
                    var n = await db.PlayerTokens.Where(t => t.PlayerId == id).ExecuteDeleteAsync();
                    result = new { revoked = n };
                    break;
                case "recovery":
                    var code = Auth.NewRecoveryCode();
                    p.RecoveryHash = Auth.RecoveryHash(code);
                    result = new { recoveryCode = code };              // sadece bu cevapta bir kez görünür
                    break;
                default: return Results.NotFound();
            }
            Audit.Add(db, ctx, "player." + action, "player", id, null, action == "recovery" ? new { note = "yeni kurtarma kodu oluşturuldu" } : result);
            await db.SaveChangesAsync();
            ClearLeaderboard(cache);
            return Results.Ok(result ?? new { ok = true });
        });

        api.MapPost("/players/{id:int}/adjust", async (int id, AdjustBody body, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
        {
            var p = await Find(db, id);
            if (p is null) return Results.NotFound();
            var reason = body.Reason?.Trim() ?? "";
            if (reason.Length < 3) return Results.BadRequest(new { error = "Sebep yazmak zorunlu." });
            var ds = Math.Clamp(body.Score ?? 0, -1_000_000, 1_000_000);
            var dc = Math.Clamp(body.Coins ?? 0, -100_000, 100_000);
            if (ds == 0 && dc == 0) return Results.BadRequest(new { error = "Puan veya altın değişikliği girin." });
            var before = new { p.Score, p.Coins };
            p.Score = Math.Max(0, p.Score + ds);
            p.Coins = Math.Max(0, p.Coins + dc);
            if (ds != 0) db.ScoreEvents.Add(new ScoreEvent { PlayerId = id, Points = ds, At = DateTime.UtcNow });   // geçmiş silinmez
            Audit.Add(db, ctx, "player.adjust", "player", id, before, new { p.Score, p.Coins, reason });
            await db.SaveChangesAsync();
            ClearLeaderboard(cache);
            return Results.Ok(new { p.Score, p.Coins });
        });

        // DSGVO silme talebi: oyuncu ve bağlı kayıtları silinir; istatistikler anonim hesaba aktarılır
        api.MapDelete("/players/{id:int}", async (int id, string? confirm, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
        {
            if (confirm != "SIL") return Results.BadRequest(new { error = "Onay için SIL yazın." });
            var p = await Find(db, id);
            if (p is null) return Results.NotFound();
            await DeletePlayerAsync(db, p);
            Audit.Add(db, ctx, "player.delete", "player", id, new { p.Name, p.Score, p.CreatedAt }, null);
            await db.SaveChangesAsync();
            ClearLeaderboard(cache);
            return Results.Ok();
        });

        // Toplu temizlik: 6 aydan uzun süredir oynamamış ve 0 puanlı hesaplar
        api.MapGet("/players/cleanup", async (GameDbContext db) => Results.Ok(await CleanupCandidates(db).Select(p => new { p.Id, p.Name, p.CreatedAt, p.LastPlayedAt }).ToListAsync()));
        api.MapPost("/players/cleanup", async (IdsBody body, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
        {
            var ids = (body.Ids ?? []).ToHashSet();
            var players = await CleanupCandidates(db).Where(p => ids.Contains(p.Id)).ToListAsync();   // kriter tekrar kontrol edilir
            foreach (var p in players) await DeletePlayerAsync(db, p);
            Audit.Add(db, ctx, "player.cleanup", "player", null, null, new { count = players.Count, ids = players.Select(p => p.Id) });
            await db.SaveChangesAsync();
            ClearLeaderboard(cache);
            return Results.Ok(new { deleted = players.Count });
        });
    }

    static IQueryable<Player> CleanupCandidates(GameDbContext db)
    {
        var cutoff = DateTime.UtcNow.AddDays(-182);
        return db.Players.Where(p => p.Status == PlayerStatus.Active && p.Score == 0 && (p.LastPlayedAt ?? p.CreatedAt) < cutoff);
    }

    static Task<Player?> Find(GameDbContext db, int id) => db.Players.FirstOrDefaultAsync(p => p.Id == id && p.Status != PlayerStatus.System);

    static void ClearLeaderboard(IMemoryCache cache) { cache.Remove("lb:all"); cache.Remove("lb:week"); }

    /// <summary>Oyuncuyu siler. Oturum ve kelime kayıtları silinmez, "silinmiş oyuncu" anonim hesabına aktarılır.</summary>
    public static async Task DeletePlayerAsync(GameDbContext db, Player p)
    {
        var anon = await db.Players.FirstOrDefaultAsync(x => x.NameKey == DeletedPlayerKey);
        if (anon is null)
        {
            anon = new Player { Name = "[silinmiş oyuncu]", NameKey = DeletedPlayerKey, Status = PlayerStatus.System, HiddenFromLeaderboard = true, Coins = 0 };
            db.Players.Add(anon);
            await db.SaveChangesAsync();
        }
        await db.LevelSessions.Where(s => s.PlayerId == p.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.PlayerId, anon.Id));
        await db.WordAttempts.Where(a => a.PlayerId == p.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.PlayerId, anon.Id));
        await db.PlayerTokens.Where(t => t.PlayerId == p.Id).ExecuteDeleteAsync();
        await db.LearnedWords.Where(l => l.PlayerId == p.Id).ExecuteDeleteAsync();
        await db.LevelResults.Where(r => r.PlayerId == p.Id).ExecuteDeleteAsync();
        await db.ScoreEvents.Where(e => e.PlayerId == p.Id).ExecuteDeleteAsync();
        await db.DailyProgress.Where(d => d.PlayerId == p.Id).ExecuteDeleteAsync();
        await db.DailyPuzzleResults.Where(r => r.PlayerId == p.Id).ExecuteDeleteAsync();
        await db.PlayerItems.Where(i => i.PlayerId == p.Id).ExecuteDeleteAsync();
        await db.PushSubscriptions.Where(s => s.PlayerId == p.Id).ExecuteDeleteAsync();   // KEL-85
        await db.ArticleQuizzes.Where(q => q.PlayerId == p.Id).ExecuteDeleteAsync();
        await db.ReviewRounds.Where(r => r.PlayerId == p.Id).ExecuteDeleteAsync();   // KEL-88
        await db.Feedbacks.Where(f => f.PlayerId == p.Id).ExecuteDeleteAsync();   // KEL-75
        await Friends.DeletePlayerAsync(db, p.Id);   // KEL-139
        db.Players.Remove(p);
    }

    /// <summary>Şüpheli işareti: imkansız bölüm süresi (kelime başına ≤ 1 sn) veya son 24 saatte 500+ bölüm.</summary>
    static async Task<Dictionary<int, string>> SuspiciousAsync(GameDbContext db, int? playerId = null)
    {
        var day = DateTime.UtcNow.AddDays(-1);
        var q = db.LevelSessions.AsNoTracking().Where(s => playerId == null || s.PlayerId == playerId);
        var fast = await q.Where(s => s.CompletedAt != null && s.DurationSec != null && s.WordsTotal > 0 && s.DurationSec <= s.WordsTotal)
            .GroupBy(s => s.PlayerId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        var many = await q.Where(s => s.StartedAt >= day).GroupBy(s => s.PlayerId).Select(g => new { g.Key, N = g.Count() })
            .Where(x => x.N >= 500).ToListAsync();
        var r = new Dictionary<int, string>();
        foreach (var f in fast) r[f.Key] = $"{f.N} bölüm imkansız hızda (kelime başına ≤ 1 sn)";
        foreach (var m in many) r[m.Key] = (r.TryGetValue(m.Key, out var e) ? e + " · " : "") + $"son 24 saatte {m.N} bölüm";
        return r;
    }
}
