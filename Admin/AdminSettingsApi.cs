using KelimeOyunu.Data;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Admin;

/// <summary>KEL-60: denetim kaydı ve oyun ayarları.</summary>
public static class AdminSettingsApi
{
    public sealed record SettingBody(string? Value);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/audit", async (string? action, string? entity, string? entityId, string? from, string? to, int? page, GameDbContext db, IConfiguration cfg) =>
        {
            var q = db.AdminAudits.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action.StartsWith(action));
            if (!string.IsNullOrWhiteSpace(entity)) q = q.Where(a => a.EntityType == entity);
            if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(a => a.EntityId == entityId);
            if (!string.IsNullOrWhiteSpace(from) || !string.IsNullOrWhiteSpace(to))
            {
                var r = AdminStatsApi.ParseRange(from, to, AdminStatsApi.Zone(cfg), 3650);
                q = q.Where(a => a.At >= r.FromUtc && a.At < r.ToUtc);
            }
            var total = await q.CountAsync();
            var p = Math.Max(1, page ?? 1);
            return Results.Ok(new
            {
                total, page = p,
                items = await q.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Skip((p - 1) * 50).Take(50).ToListAsync(),
                actions = await db.AdminAudits.Select(a => a.Action).Distinct().OrderBy(a => a).ToListAsync(),
            });
        });

        api.MapGet("/settings", (GameSettings s) => Results.Ok(GameSettings.Defs.Select(d => new
        {
            d.Key, d.Group, d.Label, kind = d.Kind.ToString().ToLowerInvariant(), d.Default, d.Min, d.Max, d.Help,
            options = d.OptionList.Select(o => new { value = o.Value, label = o.Label }),
            value = s.Get(d.Key), isDefault = s.IsDefault(d.Key),
        })));

        api.MapPut("/settings/{key}", async (string key, SettingBody body, HttpContext ctx, GameDbContext db, GameSettings s) =>
        {
            var def = GameSettings.Find(key);
            if (def is null) return Results.NotFound();
            var value = (body.Value ?? "").Trim();
            if (def.Kind == GameSettings.Kind.Lines) value = string.Join("\n", value.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
            var textLike = def.Kind is GameSettings.Kind.Text or GameSettings.Kind.Lines;
            if (value.Length > 0 || textLike)
                if (GameSettings.Validate(def, value) is { } err) return Results.BadRequest(new { error = err });
            var before = s.Get(key);
            await s.SetAsync(db, key, value.Length == 0 && !textLike ? null : value);
            Audit.Add(db, ctx, "setting.update", "setting", key, new { value = before }, new { value = s.Get(key) });
            await db.SaveChangesAsync();
            return Results.Ok(new { value = s.Get(key), isDefault = s.IsDefault(key) });
        });
    }
}
