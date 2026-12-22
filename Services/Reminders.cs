using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

public record PushSubscribeRequest(string? Endpoint, string? P256dh, string? Auth);

/// <summary>
/// KEL-85: seri hatırlatması. Bildirimi açan ve bugün henüz oynamayan oyuncuya akşam bir kez
/// "serin bu gece bitiyor" yazar. Serisi olmayana yazmaz, bu yüzden oyunu bırakanı rahatsız etmez.
/// </summary>
public sealed class Reminders(IServiceScopeFactory scopes, WebPush push, GameSettings settings, DailyGoals daily, ILogger<Reminders> log) : BackgroundService
{
    public const int MaxDevices = 5;
    private const int LastHour = 22;   // bundan sonra kimseye yazılmaz

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                try { await RunAsync(DateTime.UtcNow, stop); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Seri hatırlatmaları gönderilemedi."); }
            }
        }
        catch (OperationCanceledException) { /* uygulama kapanıyor */ }
    }

    /// <summary>Saati geldiyse bekleyen hatırlatmaları gönderir; gönderilen sayısını döner.</summary>
    public async Task<int> RunAsync(DateTime utcNow, CancellationToken ct = default)
    {
        var hour = daily.LocalTime(utcNow).Hour;
        if (!settings.Bool("push.enabled") || hour < settings.Int("push.hour") || hour > LastHour) return 0;
        var today = daily.Today(utcNow);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var due = await (from s in db.PushSubscriptions.AsNoTracking()
                         join p in db.Players.AsNoTracking() on s.PlayerId equals p.Id
                         where (s.LastSentOn == null || s.LastSentOn < today) && p.Status == PlayerStatus.Active
                               && p.StreakDays > 0 && p.LastStreakDate != null && p.LastStreakDate < today
                         select new { Sub = s, Player = p }).ToListAsync(ct);
        var sent = 0;
        foreach (var x in due)
        {
            var streak = DailyGoals.EffectiveStreak(x.Player, today);
            if (streak == 0) continue;
            // Önce işaretle: gönderim yarıda kalırsa aynı gün ikinci kez yazılmasın
            await db.PushSubscriptions.Where(s => s.Id == x.Sub.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.LastSentOn, today), ct);
            try
            {
                var midnight = 24 - daily.LocalTime(utcNow).Hour;
                var r = await push.SendAsync(x.Sub, Message(x.Player, streak, today), TimeSpan.FromHours(midnight), ct);
                if (r == WebPush.Result.Sent) sent++;
                else if (r == WebPush.Result.Gone) await db.PushSubscriptions.Where(s => s.Id == x.Sub.Id).ExecuteDeleteAsync(ct);
                else log.LogWarning("Hatırlatma reddedildi: {Host}", new Uri(x.Sub.Endpoint).Host);
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                log.LogWarning("Hatırlatma gönderilemedi: {Host}", new Uri(x.Sub.Endpoint).Host);
            }
        }
        if (sent > 0) log.LogInformation("{Count} seri hatırlatması gönderildi.", sent);
        return sent;
    }

    public static object Message(Player p, int streak, DateOnly today)
    {
        // Bugün de atlanırsa seri koruma yetiyor mu?
        var safe = DailyGoals.EffectiveStreak(p, today.AddDays(1)) > 0;
        return new
        {
            title = safe ? $"🔥 {streak} günlük serin seni bekliyor" : $"🔥 {streak} günlük serin bu gece bitiyor",
            body = safe ? "Bugün oynamazsan bir ❄️ seri koruman harcanır." : "Bir bölüm yeter, bir dakika sürer.",
        };
    }

    public static void Map(RouteGroupBuilder me)
    {
        me.MapGet("/push", async (HttpContext ctx, GameDbContext db, WebPush push, GameSettings settings) =>
            await Auth.CurrentPlayerAsync(ctx, db) is null ? Results.Unauthorized()
                : Results.Ok(new { enabled = settings.Bool("push.enabled"), hour = settings.Int("push.hour"), publicKey = await push.PublicKeyAsync(ctx.RequestAborted) }));

        me.MapPost("/push", async (PushSubscribeRequest req, HttpContext ctx, GameDbContext db, GameSettings settings) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            if (!WebPush.IsAllowedEndpoint(req.Endpoint) || !WebPush.ValidKeys(req.P256dh, req.Auth))
                return Results.BadRequest("Bu tarayıcıda bildirim açılamadı.");
            var sub = await db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == req.Endpoint);
            if (sub is null) db.PushSubscriptions.Add(sub = new PushSubscription { Endpoint = req.Endpoint! });
            // Aynı cihazda hesap değiştiyse hatırlatma yeni hesaba ait olur
            (sub.PlayerId, sub.P256dh, sub.Auth, sub.Site) = (p.Id, req.P256dh!, req.Auth!, settings.BaseUrl(ctx.Request));
            await db.SaveChangesAsync();
            var old = await db.PushSubscriptions.Where(s => s.PlayerId == p.Id).OrderByDescending(s => s.Id).Skip(MaxDevices).Select(s => s.Id).ToListAsync();
            if (old.Count > 0) await db.PushSubscriptions.Where(s => old.Contains(s.Id)).ExecuteDeleteAsync();
            return Results.NoContent();
        });

        me.MapPost("/push/off", async (PushSubscribeRequest req, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            await db.PushSubscriptions.Where(s => s.PlayerId == p.Id && s.Endpoint == req.Endpoint).ExecuteDeleteAsync();
            return Results.NoContent();
        });
    }
}
