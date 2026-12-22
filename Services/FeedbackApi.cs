using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-75: tek kutulu geri bildirim. Oturumu olan her oyuncu (misafir hesap dahil) yazabilir.
/// Sürüm, bölüm, ekran ve kaba platform kendiliğinden eklenir; IP ve cihaz kimliği saklanmaz.
/// </summary>
public static class FeedbackApi
{
    public const int MinLength = 5;
    public const int MaxLength = 1000;
    public const int PerDay = 5;
    /// <summary>Mesajlar bu kadar gün sonra silinir (StatsService her gece temizler).</summary>
    public const int RetentionDays = 365;

    private static readonly string[] Screens = ["map", "game", "account", "dict", "lb"];

    public sealed record Body(string? Text, string? Screen, string? Platform);

    public static void MapFeedback(this RouteGroupBuilder api, string appVersion) =>
        api.MapPost("/feedback", async (Body body, HttpContext ctx, GameDbContext db, IConfiguration cfg) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var text = Clean(body.Text);
            if (text.Length < MinLength) return Error($"Biraz daha yaz (en az {MinLength} karakter).", 400);
            if (text.Length > MaxLength) return Error($"Mesaj en fazla {MaxLength} karakter olabilir.", 400);

            var dayStart = DayStartUtc(DateTime.UtcNow, StatsService.FindZone(cfg.GetValue("Stats:TimeZone", "Europe/Berlin")!));
            if (await db.Feedbacks.CountAsync(f => f.PlayerId == p.Id && f.CreatedAt >= dayStart) >= PerDay)
                return Error($"Bugün {PerDay} mesaj gönderdin, teşekkürler! Yarın yine yazabilirsin.", 429);

            var f = new Feedback
            {
                PlayerId = p.Id, Text = text, AppVersion = appVersion, LevelNo = p.UnlockedLevel,
                Screen = Screens.Contains(body.Screen) ? body.Screen : null,
                Platform = StatsService.Platform(body.Platform, ctx.Request.Headers.UserAgent.ToString()),
            };
            db.Feedbacks.Add(f);
            await db.SaveChangesAsync();
            return Results.Ok(new { code = f.Code });
        }).RequireRateLimiting("auth");

    private static IResult Error(string message, int status) => Results.Json(new { error = message }, statusCode: status);

    /// <summary>Satır sonlarını birleştirir, görünmez denetim karakterlerini atar.</summary>
    public static string Clean(string? text) =>
        new string((text ?? "").Replace("\r\n", "\n").Where(c => c == '\n' || !char.IsControl(c)).ToArray()).Trim();

    public static DateTime DayStartUtc(DateTime utcNow, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone).Date, DateTimeKind.Unspecified), zone);

    public static Task<int> PurgeAsync(GameDbContext db, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
        return db.Feedbacks.Where(f => f.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
    }
}
