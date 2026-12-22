using System.Globalization;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Admin;

/// <summary>KEL-92: iyileştirme önerileri (IY-n), onay düğmeleri ve oyuncu mesajları (MSJ-n).</summary>
public static class AdminImprovementsApi
{
    public sealed record CreateBody(ImprovementFields? Fields, List<int>? FeedbackIds);
    public sealed record UpdateBody(ImprovementFields? Fields, string? AddNote, int? Rev);
    /// <param name="TextHash">Onaylarken zorunlu: yöneticinin ekranda gördüğü metnin özeti.</param>
    public sealed record StatusBody(string? Status, DateOnly? Until, string? Note, string? Version, string? TextHash, int? Rev);
    public sealed record LinkBody(int? ImprovementId);
    public sealed record FeedbackStatusBody(string? Status);

    const int PageSize = 50;
    static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/improvements", async (GameDbContext db, IConfiguration cfg) =>
        {
            var today = DateOnly.FromDateTime(LocalNow(cfg));
            var counts = (await db.Feedbacks.Where(f => f.ImprovementId != null)
                    .GroupBy(f => f.ImprovementId!.Value)
                    .Select(g => new { g.Key, Messages = g.Count(), Players = g.Select(f => f.PlayerId).Distinct().Count() }).ToListAsync())
                .ToDictionary(g => g.Key);
            var list = await db.Improvements.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync();
            return Results.Ok(new
            {
                newMessages = await db.Feedbacks.CountAsync(f => f.Status == FeedbackStatus.New),
                items = list.Select(x => new
                {
                    x.Id, x.Code, x.Title, x.Priority, x.Kind, x.Size, x.Timing, x.Status, x.DeferUntil, x.JiraKey, x.ReleasedVersion, x.CreatedAt, x.Rev,
                    waiting = Waiting(x, today),
                    messages = counts.GetValueOrDefault(x.Id)?.Messages ?? 0,
                    players = counts.GetValueOrDefault(x.Id)?.Players ?? 0,
                }),
            });
        });

        api.MapGet("/improvements/{id:int}", async (int id, GameDbContext db) =>
            await db.Improvements.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is not { } x ? Results.NotFound() : Results.Ok(new
            {
                item = x,
                textHash = Improvements.TextHash(x),
                next = Improvements.NextStatuses(x.Status),
                messages = await Messages(db, db.Feedbacks.Where(f => f.ImprovementId == id).OrderByDescending(f => f.Id)).ToListAsync(),
                history = await db.AdminAudits.Where(a => a.EntityType == "improvement" && a.EntityId == id.ToString())
                    .OrderByDescending(a => a.Id).Take(50).ToListAsync(),
            }));

        api.MapPost("/improvements", async (CreateBody body, HttpContext ctx, GameDbContext db) =>
        {
            var x = new Improvement { CreatedBy = Admin(ctx) };
            var fields = body.Fields;
            if (fields?.Title is null) return Bad("Başlık yaz.");
            if (Improvements.Apply(x, fields) is { } err) return Bad(err);
            await using var tx = await db.Database.BeginTransactionAsync();
            db.Improvements.Add(x);
            await db.SaveChangesAsync();
            var ids = (body.FeedbackIds ?? []).Distinct().ToList();
            foreach (var f in await db.Feedbacks.Where(f => ids.Contains(f.Id)).ToListAsync()) { f.ImprovementId = x.Id; f.Status = FeedbackStatus.Processed; }
            Audit.Add(db, ctx, "improvement.create", "improvement", x.Id, null, Snapshot(x));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(new { x.Id, x.Code });
        });

        api.MapPut("/improvements/{id:int}", async (int id, UpdateBody body, HttpContext ctx, GameDbContext db, IConfiguration cfg) =>
        {
            if (await db.Improvements.FirstOrDefaultAsync(i => i.Id == id) is not { } x) return Results.NotFound();
            if (body.Rev is { } rev && rev != x.Rev) return Stale();
            var before = Snapshot(x);
            var hash = Improvements.TextHash(x);
            if (body.Fields is { } fields && Improvements.Apply(x, fields) is { } err) return Bad(err);
            if (x.Status == ImprovementStatus.Released && Improvements.TextHash(x) != hash) return Bad("Yayınlanmış iyileştirmenin metni değiştirilemez. Yeni bir öneri aç.");
            if (Improvements.AddNote(x, body.AddNote, LocalNow(cfg)) is { } noteErr) return Bad(noteErr);
            var dropped = Improvements.DropStaleApproval(x);
            Audit.Add(db, ctx, dropped ? "improvement.approval-dropped" : "improvement.update", "improvement", id, before, Snapshot(x));
            return await SaveAsync(db, x) ? Results.Ok(new { x.Status, approvalDropped = dropped }) : Stale();
        });

        api.MapPost("/improvements/{id:int}/status", async (int id, StatusBody body, HttpContext ctx, GameDbContext db, IConfiguration cfg) =>
        {
            if (await db.Improvements.FirstOrDefaultAsync(i => i.Id == id) is not { } x) return Results.NotFound();
            if (body.Rev is { } rev && rev != x.Rev) return Stale();
            // Onay, yöneticinin gördüğü metne verilir: arada metin değiştiyse kabul edilmez
            if (body.Status == ImprovementStatus.Approved && body.TextHash != Improvements.TextHash(x)) return Stale();
            var before = new { x.Status, x.DeferUntil };
            var now = LocalNow(cfg);
            if (Improvements.Move(x, body.Status ?? "", Admin(ctx), body.Until, body.Version, DateOnly.FromDateTime(now)) is { } err) return Bad(err);
            if (Improvements.AddNote(x, body.Note, now) is { } noteErr) return Bad(noteErr);
            Audit.Add(db, ctx, "improvement." + x.Status, "improvement", id, before,
                new { x.Status, x.DeferUntil, x.ReleasedVersion, x.ApprovedHash, note = string.IsNullOrWhiteSpace(body.Note) ? null : body.Note.Trim() });
            return await SaveAsync(db, x) ? Results.Ok(new { x.Status }) : Stale();
        });

        // ---- Oyuncu mesajları ----
        api.MapGet("/feedback", async (string? status, string? q, int? page, GameDbContext db) =>
        {
            var query = db.Feedbacks.AsNoTracking();
            if (!string.IsNullOrEmpty(status)) query = query.Where(f => f.Status == status);
            var list = await Messages(db, query.OrderByDescending(f => f.Id)).ToListAsync();
            if (!string.IsNullOrWhiteSpace(q))   // Türkçe büyük/küçük harf SQLite'ta doğru karşılaştırılmaz
            {
                var k = q.Trim();
                list = list.Where(m => Tr.CompareInfo.IndexOf(m.Text, k, CompareOptions.IgnoreCase) >= 0 || m.Code.Equals(k, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            var pg = Math.Max(1, page ?? 1);
            return Results.Ok(new
            {
                total = list.Count, page = pg, items = list.Skip((pg - 1) * PageSize).Take(PageSize),
                newMessages = await db.Feedbacks.CountAsync(f => f.Status == FeedbackStatus.New),
            });
        });

        api.MapPost("/feedback/{id:int}/link", async (int id, LinkBody body, HttpContext ctx, GameDbContext db) =>
        {
            if (await db.Feedbacks.FirstOrDefaultAsync(f => f.Id == id) is not { } f) return Results.NotFound();
            if (body.ImprovementId is { } to && !await db.Improvements.AnyAsync(x => x.Id == to)) return Bad("Bu kodda bir iyileştirme yok.");
            var before = new { f.ImprovementId, f.Status };
            f.ImprovementId = body.ImprovementId;
            f.Status = body.ImprovementId is null ? FeedbackStatus.New : FeedbackStatus.Processed;
            Audit.Add(db, ctx, "feedback.link", "feedback", id, before, new { f.ImprovementId, f.Status });
            await db.SaveChangesAsync();
            return Results.Ok();
        });

        api.MapPost("/feedback/{id:int}/status", async (int id, FeedbackStatusBody body, HttpContext ctx, GameDbContext db) =>
        {
            if (body.Status is not (FeedbackStatus.New or FeedbackStatus.Junk)) return Bad("Geçersiz durum.");
            if (await db.Feedbacks.FirstOrDefaultAsync(f => f.Id == id) is not { } f) return Results.NotFound();
            var before = new { f.ImprovementId, f.Status };
            f.Status = body.Status; f.ImprovementId = null;
            Audit.Add(db, ctx, "feedback.status", "feedback", id, before, new { f.ImprovementId, f.Status });
            await db.SaveChangesAsync();
            return Results.Ok();
        });

        api.MapDelete("/feedback/{id:int}", async (int id, HttpContext ctx, GameDbContext db) =>
        {
            if (await db.Feedbacks.FirstOrDefaultAsync(f => f.Id == id) is not { } f) return Results.NotFound();
            db.Feedbacks.Remove(f);
            Audit.Add(db, ctx, "feedback.delete", "feedback", id);   // metin denetim kaydına yazılmaz: silinen mesaj gerçekten silinsin
            await db.SaveChangesAsync();
            return Results.Ok();
        });
    }

    sealed record MessageView(int Id, string Text, string AppVersion, int LevelNo, string? Screen, string? Platform, DateTime CreatedAt,
                              string Status, int? ImprovementId, int PlayerId, string PlayerName)
    {
        public string Code => $"MSJ-{Id}";
    }

    static IQueryable<MessageView> Messages(GameDbContext db, IQueryable<Feedback> q) =>
        q.Select(f => new MessageView(f.Id, f.Text, f.AppVersion, f.LevelNo, f.Screen, f.Platform, f.CreatedAt, f.Status, f.ImprovementId, f.PlayerId,
            db.Players.Where(p => p.Id == f.PlayerId).Select(p => p.Name).First()));

    /// <summary>Karar bekliyor: yeni öneri ya da erteleme günü gelmiş öneri.</summary>
    static bool Waiting(Improvement x, DateOnly today) =>
        x.Status == ImprovementStatus.Proposed || (x.Status == ImprovementStatus.Deferred && x.DeferUntil <= today);

    internal static object Snapshot(Improvement x) => new { x.Status, x.Title, x.Rationale, x.Idea, x.Plan, x.Risks, x.Priority, x.Kind, x.Size, x.Timing, x.JiraKey, x.Notes };

    internal static DateTime LocalNow(IConfiguration cfg) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, StatsService.FindZone(cfg.GetValue("Stats:TimeZone", "Europe/Berlin")!));

    static string Admin(HttpContext ctx) => ctx.User.Identity?.Name ?? "?";
    static IResult Bad(string error) => Results.BadRequest(new { error });
    internal static IResult Stale() => Results.Conflict(new { error = "Bu öneri sen bakarken değişti. Son halini oku ve yeniden dene." });

    /// <summary>Rev eşzamanlılık anahtarıdır: aynı anda gelen iki değişiklikten biri reddedilir, onay ile metin birbirinden kopmaz.</summary>
    internal static async Task<bool> SaveAsync(GameDbContext db, Improvement x)
    {
        x.Rev++; x.UpdatedAt = DateTime.UtcNow;
        try { await db.SaveChangesAsync(); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
    }
}
