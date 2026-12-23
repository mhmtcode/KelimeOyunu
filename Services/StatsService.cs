using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-56: istatistik kayıtları. Bölüm başında oturum bilgisi, bölüm sonunda kelime sonuçları
/// yazılır; arka plan servisi her saat bugünün ve dünün özetini (DailyStats) yeniden hesaplar ve
/// günde bir kez (gece 03:00'ten sonra) saklama süresi dolan ham kayıtları siler.
/// IP adresi ve cihaz kimliği saklanmaz; sadece kaba platform (android / ios / desktop).
/// </summary>
public sealed class StatsService(IServiceScopeFactory scopes, IConfiguration config, ILogger<StatsService> log) : BackgroundService
{
    /// <summary>Bu süreden eski ve bitmemiş oturum "yarım bırakıldı" sayılır.</summary>
    public static readonly TimeSpan AbandonAfter = TimeSpan.FromMinutes(30);
    public const int MaxWrongGuesses = 30;

    private int RetentionDays => Math.Max(7, config.GetValue("Stats:RetentionDays", 180));
    private TimeZoneInfo Zone => FindZone(config.GetValue("Stats:TimeZone", "Europe/Berlin")!);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        DateOnly? lastPurge = null;
        try { await Task.Delay(TimeSpan.FromSeconds(30), stop); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
                var zone = Zone;
                var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
                var today = DateOnly.FromDateTime(local);
                await RecomputeAsync(db, today.AddDays(-1), zone, stop);
                await RecomputeAsync(db, today, zone, stop);
                if (local.Hour >= 3 && lastPurge != today)
                {
                    var n = await PurgeAsync(db, RetentionDays, stop);
                    lastPurge = today;
                    if (n > 0) log.LogInformation("İstatistik: {Count} eski oturum silindi ({Days} günden eski).", n, RetentionDays);
                    var guests = await Guests.PurgeAsync(db, stop);   // KEL-78
                    if (guests > 0) log.LogInformation("{Count} kullanılmamış misafir hesabı silindi.", guests);
                    await FeedbackApi.PurgeAsync(db, stop);   // KEL-75
                    await Duels.PurgeAsync(db, stop);   // KEL-141
                    // KEL-55: gece yedeği (bugün henüz otomatik yedek yoksa)
                    var paths = scope.ServiceProvider.GetRequiredService<KelimeOyunu.Admin.AppPaths>();
                    var stamp = DateTime.UtcNow.ToString("yyyyMMdd");
                    if (!KelimeOyunu.Admin.Backups.List(paths).Any(f => f.Name.Contains("-auto.") && f.Name[12..20] == stamp))
                        await KelimeOyunu.Admin.Backups.CreateAsync(db, paths, "auto", stop);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { log.LogWarning(ex, "İstatistik özeti hesaplanamadı."); }
        }
        while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false));
    }

    /// <summary>Bir günün özetini baştan hesaplar (yönetim paneli "şimdi hesapla" için de kullanılır).</summary>
    public static async Task<DailyStat> RecomputeAsync(GameDbContext db, DateOnly date, TimeZoneInfo zone, CancellationToken ct = default)
    {
        var from = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), zone);
        var to = TimeZoneInfo.ConvertTimeToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);
        var abandonBefore = DateTime.UtcNow - AbandonAfter;

        var day = db.LevelSessions.AsNoTracking().Where(s => s.StartedAt >= from && s.StartedAt < to);
        var sessions = await day.CountAsync(ct);
        var completed = await day.CountAsync(s => s.CompletedAt != null, ct);
        var abandoned = await day.CountAsync(s => s.CompletedAt == null && s.StartedAt < abandonBefore, ct);
        var active = await day.Select(s => s.PlayerId).Distinct().CountAsync(ct);
        var avg = await day.Where(s => s.CompletedAt != null && s.DurationSec != null)
                           .AverageAsync(s => (double?)s.DurationSec, ct) ?? 0;
        var hints = await day.SumAsync(s => s.HintsUsed, ct);
        var found = await day.SumAsync(s => s.WordsFound, ct);
        var newPlayers = await db.Players.CountAsync(p => p.CreatedAt >= from && p.CreatedAt < to, ct);

        var row = await db.DailyStats.FindAsync([date], ct);
        if (row is null) { row = new DailyStat { Date = date }; db.DailyStats.Add(row); }
        row.Sessions = sessions;
        row.CompletedSessions = completed;
        row.AbandonedSessions = abandoned;
        row.ActivePlayers = active;
        row.NewPlayers = newPlayers;
        row.AvgDurationSec = Math.Round(avg, 1);
        row.HintsUsed = hints;
        row.WordsFound = found;
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return row;
    }

    /// <summary>Saklama süresi dolan ham kayıtları siler; günlük özetler kalır.</summary>
    public static async Task<int> PurgeAsync(GameDbContext db, int retentionDays, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        var old = db.LevelSessions.Where(s => s.StartedAt < cutoff).Select(s => s.Id);
        await db.WordAttempts.Where(a => old.Contains(a.SessionId)).ExecuteDeleteAsync(ct);
        await db.WrongGuesses.Where(g => old.Contains(g.SessionId)).ExecuteDeleteAsync(ct);
        await KelimeOyunu.Admin.Audit.PurgeAsync(db, 365, ct);   // denetim kaydı 1 yıl (KEL-60)
        return await db.LevelSessions.Where(s => s.StartedAt < cutoff).ExecuteDeleteAsync(ct);
    }

    /// <summary>Kaba platform: istemcinin ipucu (iPadOS kendini Mac gibi tanıtır) yoksa User-Agent.</summary>
    public static string Platform(string? hint, string? userAgent)
    {
        if (hint is "android" or "ios" or "desktop") return hint;
        var ua = userAgent ?? "";
        if (ua.Contains("Android", StringComparison.OrdinalIgnoreCase)) return "android";
        if (ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase) || ua.Contains("iPad", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("iPod", StringComparison.OrdinalIgnoreCase)) return "ios";
        return "desktop";
    }

    /// <summary>Bölümdeki seviye karışımı, örn. "A1:4,A2:2".</summary>
    public static string CefrMix(IEnumerable<string> levels) =>
        string.Join(',', levels.GroupBy(c => c).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}"));

    /// <summary>Yanlış denemeyi temizler: sadece harfler, büyük harf, en fazla 15 karakter.</summary>
    public static string? CleanGuess(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var letters = new string(text.Where(char.IsLetter).Take(15).ToArray()).ToUpperInvariant();
        return letters.Length >= 2 ? letters : null;
    }

    public static TimeZoneInfo FindZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception) { return TimeZoneInfo.Utc; }
    }
}
