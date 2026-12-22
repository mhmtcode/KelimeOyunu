using System.Security.Cryptography;
using System.Text;
using KelimeOyunu.Admin;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-93: Claude'un dar yetkili API'si (/api/agent). Mesajları oyuncu bilgisi olmadan okur, öneri yazar,
/// onaylanmış işin durumunu ilerletir. Onay veremez; oyuncu, kelime, ayar ve yedek uçlarına erişemez, mesaj silemez.
/// Sunucuda sadece anahtarın özeti durur (Agent__KeyHash). Panelden kapatılınca bütün çağrılar 403 alır.
/// </summary>
public static class AgentApi
{
    public const string Actor = "claude";
    public const string RatePolicy = "agent";
    public const string EnabledSetting = "agent.enabled";
    private const string KeyPrefix = "wfa_";

    /// <summary>Claude'un geçebileceği durumlar. "approved" bilerek yok: onay sadece panelden verilir.</summary>
    private static readonly string[] AllowedStatuses = [ImprovementStatus.InProgress, ImprovementStatus.AwaitingPush, ImprovementStatus.Released];

    public sealed record LinkBody(int? ImprovementId);

    public static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    /// <summary><c>dotnet KelimeOyunu.dll --new-agent-key</c>: yeni anahtar ve özetini yazar. Anahtar bir daha görülemez.</summary>
    public static int NewKeyCli()
    {
        var key = KeyPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));   // 256 bit rastgele: hızlı özet yeterli
        Console.WriteLine("Anahtar (sadece Claude ortamına gizli değer olarak kaydet, sohbete yapıştırma):");
        Console.WriteLine(key);
        Console.WriteLine();
        Console.WriteLine("Sunucudaki servis ayarına eklenecek satır:");
        Console.WriteLine($"Environment=\"Agent__KeyHash={Hash(key)}\"");
        return 0;
    }

    public static bool KeyValid(HttpContext ctx, IConfiguration cfg)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var stored = cfg["Agent:KeyHash"]?.Trim().ToLowerInvariant();
        if (stored is not { Length: 64 } || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(header[7..].Trim())), Encoding.ASCII.GetBytes(stored));
    }

    public static void MapAgent(this WebApplication app)
    {
        var api = app.MapGroup("/api/agent").RequireRateLimiting(RatePolicy);
        api.AddEndpointFilter(async (c, next) =>
        {
            var ctx = c.HttpContext;
            ctx.Response.Headers.CacheControl = "no-store";
            if (!KeyValid(ctx, ctx.RequestServices.GetRequiredService<IConfiguration>())) return Results.Unauthorized();
            if (!ctx.RequestServices.GetRequiredService<GameSettings>().Bool(EnabledSetting)) return Error("Claude erişimi panelden kapatılmış.", 403);
            return await next(c);
        });

        // ---- Okuma ----
        api.MapGet("/feedback", async (string? status, int? take, HttpContext ctx, GameDbContext db) =>
        {
            var s = status ?? FeedbackStatus.New;
            // Oyuncu adı ve kimliği hiç seçilmez
            var items = (await db.Feedbacks.AsNoTracking().Where(f => f.Status == s).OrderBy(f => f.Id).Take(Math.Clamp(take ?? 200, 1, 500)).ToListAsync())
                .Select(f => new { f.Id, f.Code, f.Text, f.AppVersion, f.LevelNo, f.Screen, f.Platform, f.CreatedAt, f.ImprovementId }).ToList();
            await LogReadAsync(db, ctx, "feedback", null, new { status = s, count = items.Count });
            return Results.Ok(new { total = await db.Feedbacks.CountAsync(f => f.Status == s), items });
        });

        api.MapGet("/improvements", async (string? status, HttpContext ctx, GameDbContext db) =>
        {
            var players = await PlayerCountsAsync(db);
            var list = await db.Improvements.AsNoTracking().Where(x => status == null || x.Status == status).OrderBy(x => x.Id).ToListAsync();
            await LogReadAsync(db, ctx, "improvement", null, new { status, count = list.Count });
            return Results.Ok(new { items = list.Select(x => View(x, players.GetValueOrDefault(x.Id))) });
        });

        api.MapGet("/improvements/{id:int}", async (int id, HttpContext ctx, GameDbContext db) =>
        {
            if (await db.Improvements.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) is not { } x) return Results.NotFound();
            var messages = (await db.Feedbacks.AsNoTracking().Where(f => f.ImprovementId == id).OrderBy(f => f.Id).ToListAsync())
                .Select(f => new { f.Id, f.Code, f.Text, f.AppVersion, f.LevelNo, f.Screen, f.Platform, f.CreatedAt }).ToList();
            await LogReadAsync(db, ctx, "improvement", id, null);
            return Results.Ok(new { item = View(x, (await PlayerCountsAsync(db)).GetValueOrDefault(id)), messages });
        });

        // ---- Öneri yazma ----
        api.MapPost("/improvements", async (AdminImprovementsApi.CreateBody body, HttpContext ctx, GameDbContext db) =>
        {
            var x = new Improvement { CreatedBy = Actor };
            if (body.Fields?.Title is null) return Error("Başlık yaz.");
            if (Improvements.Apply(x, body.Fields) is { } err) return Error(err);
            var ids = (body.FeedbackIds ?? []).Distinct().ToList();
            var messages = await db.Feedbacks.Where(f => ids.Contains(f.Id) && f.Status == FeedbackStatus.New).ToListAsync();
            if (messages.Count != ids.Count) return Error("Mesajlardan biri yok ya da daha önce işlenmiş.");
            await using var tx = await db.Database.BeginTransactionAsync();
            db.Improvements.Add(x);
            await db.SaveChangesAsync();
            foreach (var f in messages) { f.ImprovementId = x.Id; f.Status = FeedbackStatus.Processed; }
            Audit.Add(db, ctx, "improvement.create", "improvement", x.Id, null, AdminImprovementsApi.Snapshot(x), Actor);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(new { x.Id, x.Code, x.Rev });
        });

        api.MapPut("/improvements/{id:int}", async (int id, AdminImprovementsApi.UpdateBody body, HttpContext ctx, GameDbContext db, IConfiguration cfg) =>
        {
            if (await db.Improvements.FirstOrDefaultAsync(i => i.Id == id) is not { } x) return Results.NotFound();
            if (body.Rev != x.Rev) return AdminImprovementsApi.Stale();
            var f = body.Fields;
            // Onaylanmış, reddedilmiş ya da yayınlanmış öneride sadece Jira kodu yazılabilir
            if (x.Status is not (ImprovementStatus.Proposed or ImprovementStatus.Deferred) && f is not null && f != new ImprovementFields(JiraKey: f.JiraKey))
                return Error("Bu öneri artık karar beklemiyor, metni ve önceliği değiştirilemez.", 409);
            var before = AdminImprovementsApi.Snapshot(x);
            if (f is not null && Improvements.Apply(x, f) is { } err) return Error(err);
            if (!string.IsNullOrWhiteSpace(body.AddNote) && Improvements.AddNote(x, "Claude: " + body.AddNote, AdminImprovementsApi.LocalNow(cfg)) is { } noteErr) return Error(noteErr);
            Audit.Add(db, ctx, "improvement.update", "improvement", id, before, AdminImprovementsApi.Snapshot(x), Actor);
            return await AdminImprovementsApi.SaveAsync(db, x) ? Results.Ok(new { x.Rev }) : AdminImprovementsApi.Stale();
        });

        api.MapPost("/improvements/{id:int}/status", async (int id, AdminImprovementsApi.StatusBody body, HttpContext ctx, GameDbContext db) =>
        {
            if (!AllowedStatuses.Contains(body.Status)) return Error("Bu durumu sadece yönetici verebilir.", 403);
            if (await db.Improvements.FirstOrDefaultAsync(i => i.Id == id) is not { } x) return Results.NotFound();
            if (body.Rev != x.Rev) return AdminImprovementsApi.Stale();
            var before = new { x.Status };
            if (Improvements.Move(x, body.Status!, Actor, version: body.Version) is { } err) return Error(err);
            Audit.Add(db, ctx, "improvement." + x.Status, "improvement", id, before, new { x.Status, x.ReleasedVersion }, Actor);
            return await AdminImprovementsApi.SaveAsync(db, x) ? Results.Ok(new { x.Status, x.Rev }) : AdminImprovementsApi.Stale();
        });

        // ---- Mesajı bağlama / gereksiz işareti: sadece yeni mesajda, yöneticinin kararı değiştirilemez ----
        api.MapPost("/feedback/{id:int}/link", async (int id, LinkBody body, HttpContext ctx, GameDbContext db) =>
        {
            if (!await db.Improvements.AnyAsync(x => x.Id == body.ImprovementId)) return Error("Bu kodda bir iyileştirme yok.");
            return await MarkAsync(db, ctx, id, FeedbackStatus.Processed, body.ImprovementId);
        });
        api.MapPost("/feedback/{id:int}/junk", (int id, HttpContext ctx, GameDbContext db) => MarkAsync(db, ctx, id, FeedbackStatus.Junk, null));
    }

    private static async Task<IResult> MarkAsync(GameDbContext db, HttpContext ctx, int id, string status, int? improvementId)
    {
        if (await db.Feedbacks.FirstOrDefaultAsync(f => f.Id == id) is not { } f) return Results.NotFound();
        if (f.Status != FeedbackStatus.New) return Error("Bu mesaj daha önce işlenmiş.", 409);
        f.Status = status; f.ImprovementId = improvementId;
        Audit.Add(db, ctx, improvementId is null ? "feedback.status" : "feedback.link", "feedback", id,
            new { Status = FeedbackStatus.New }, new { f.ImprovementId, f.Status }, Actor);
        await db.SaveChangesAsync();
        return Results.Ok();
    }

    private static object View(Improvement x, int players) => new
    {
        x.Id, x.Code, x.Title, x.Rationale, x.Idea, x.Plan, x.Risks, x.Notes, x.Priority, x.Kind, x.Size, x.Timing, x.Status, x.DeferUntil,
        x.JiraKey, x.ReleasedVersion, x.CreatedBy, x.CreatedAt, x.UpdatedAt, x.Rev, players,
        approvalValid = Improvements.ApprovalValid(x),   // işe başlamadan önce bakılır
    };

    private static async Task<Dictionary<int, int>> PlayerCountsAsync(GameDbContext db) =>
        await db.Feedbacks.Where(f => f.ImprovementId != null).GroupBy(f => f.ImprovementId!.Value)
            .Select(g => new { g.Key, N = g.Select(f => f.PlayerId).Distinct().Count() }).ToDictionaryAsync(g => g.Key, g => g.N);

    private static Task LogReadAsync(GameDbContext db, HttpContext ctx, string type, int? id, object? detail)
    {
        Audit.Add(db, ctx, "agent.read", type, id, null, detail, Actor);
        return db.SaveChangesAsync();
    }

    private static IResult Error(string message, int status = 400) => Results.Json(new { error = message }, statusCode: status);
}
