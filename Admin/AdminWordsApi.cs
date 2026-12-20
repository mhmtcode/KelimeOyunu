using System.Text;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace KelimeOyunu.Admin;

/// <summary>Kelime listesi filtresi (liste, dışa aktarma ve toplu işlemlerde aynı).</summary>
public sealed record WordFilter(string? Q, string? Cefr, string? Article, string? Type, string? Topic, string? Active, string? Source, int? Batch)
{
    public static WordFilter From(HttpRequest r)
    {
        string? Q(string k) => r.Query.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
        return new(Q("q"), Q("cefr"), Q("article"), Q("type"), Q("topic"), Q("active"), Q("source"),
                   int.TryParse(Q("batch"), out var b) ? b : null);
    }

    public IEnumerable<Word> Apply(IEnumerable<Word> words)
    {
        if (Cefr is not null) words = words.Where(w => w.Cefr == Cefr);
        if (Article is not null) words = Article == "none" ? words.Where(w => w.Article == null) : words.Where(w => w.Article == Article);
        if (Type is not null) words = words.Where(w => w.Type == Type);
        if (Topic is not null) words = Topic == "none" ? words.Where(w => w.Topic == null) : words.Where(w => w.Topic == Topic);
        if (Active is "1" or "true") words = words.Where(w => w.IsActive);
        if (Active is "0" or "false") words = words.Where(w => !w.IsActive);
        if (Source is not null) words = words.Where(w => w.Source == Source);
        if (Batch is not null) words = words.Where(w => w.ImportBatchId == Batch);
        if (Q is not null)
        {
            var q = TextFold.Fold(Q);
            words = words.Where(w => TextFold.Fold(w.German).Contains(q) || TextFold.Fold(w.Turkish).Contains(q)
                                     || (w.Article is not null && TextFold.Fold(w.Article + " " + w.German).Contains(q)));
        }
        return words;
    }
}

/// <summary>KEL-53 (kelime listesi, ekleme, düzenleme, silme, toplu işlem) ve KEL-55 (dışa aktarma, yedek).</summary>
public static class AdminWordsApi
{
    public sealed record WordBody(string? Cefr, string? Type, string? Article, string? German, string? Turkish,
                                  string? Plural, string? Example, string? Topic, bool? IsActive);
    public sealed record BulkBody(List<int>? Ids, string? Action, string? Value);

    static string AdminName(HttpContext ctx) => ctx.User.Identity?.Name ?? "admin";

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/words", async (HttpRequest req, GameDbContext db, int? page, int? size, string? sort, string? dir) =>
        {
            var all = await db.Words.AsNoTracking().ToListAsync();
            var found = await FoundCountsAsync(db);
            var list = WordFilter.From(req).Apply(all).ToList();
            var desc = dir == "desc";
            IEnumerable<Word> sorted = sort switch
            {
                "cefr" => desc ? list.OrderByDescending(w => w.Cefr) : list.OrderBy(w => w.Cefr),
                "turkish" => desc ? list.OrderByDescending(w => w.Turkish) : list.OrderBy(w => w.Turkish),
                "found" => desc ? list.OrderByDescending(w => found.GetValueOrDefault(w.Id)) : list.OrderBy(w => found.GetValueOrDefault(w.Id)),
                "updated" => desc ? list.OrderByDescending(w => w.UpdatedAt ?? w.CreatedAt) : list.OrderBy(w => w.UpdatedAt ?? w.CreatedAt),
                "type" => desc ? list.OrderByDescending(w => w.Type) : list.OrderBy(w => w.Type),
                "topic" => desc ? list.OrderByDescending(w => w.Topic) : list.OrderBy(w => w.Topic),
                _ => desc ? list.OrderByDescending(w => w.German, StringComparer.OrdinalIgnoreCase) : list.OrderBy(w => w.German, StringComparer.OrdinalIgnoreCase),
            };
            var n = Math.Clamp(size ?? 50, 10, 200);
            var p = Math.Max(1, page ?? 1);
            return Results.Ok(new
            {
                total = list.Count,
                page = p,
                size = n,
                items = sorted.Skip((p - 1) * n).Take(n).Select(w => new
                {
                    w.Id, w.Cefr, w.Article, w.German, w.Turkish, w.Type, w.Topic, w.IsActive, w.Source,
                    found = found.GetValueOrDefault(w.Id), updated = w.UpdatedAt ?? w.CreatedAt,
                }),
                topics = all.Where(w => w.Topic != null).Select(w => w.Topic!).Distinct().Order(),
            });
        });

        api.MapGet("/words/{id:int}", async (int id, GameDbContext db) =>
        {
            var w = await db.Words.FindAsync(id);
            if (w is null) return Results.NotFound();
            var learned = await db.LearnedWords.CountAsync(l => l.WordId == id);
            var history = await db.AdminAudits.Where(a => a.EntityType == "word" && a.EntityId == id.ToString())
                .OrderByDescending(a => a.At).Take(50).ToListAsync();
            return Results.Ok(new { word = WordView.Of(w), learnedBy = learned, canDelete = w.Source != WordSources.Seed && learned == 0, history });
        });

        api.MapPost("/words", async (WordBody body, HttpContext ctx, GameDbContext db) =>
        {
            var v = WordValidator.Validate(new(body.Cefr, body.Type, body.Article, body.German, body.Turkish, body.Plural, body.Example, body.Topic));
            if (!v.Ok) return Results.Json(new { error = string.Join(" · ", v.Errors), errors = v.Errors }, statusCode: 400);
            if (await FindDuplicateAsync(db, v.German, v.Article, null) is { } dup)
                return Results.Json(new { error = "Bu kelime zaten var.", existingId = dup.Id }, statusCode: 409);
            var w = new Word
            {
                Cefr = v.Cefr, Type = v.Type, Article = v.Article, German = v.German, Turkish = v.Turkish,
                Plural = v.Plural, Example = v.Example, Topic = v.Topic, IsActive = body.IsActive ?? true,
            };
            var saved = await WordStore.AddAsync(db, w, AdminName(ctx));
            if (saved is null) return Results.Json(new { error = "Bu kelime zaten var." }, statusCode: 409);
            Audit.Add(db, ctx, "word.create", "word", saved.Id, null, WordView.Of(saved));
            await db.SaveChangesAsync();
            return Results.Ok(WordView.Of(saved));
        });

        api.MapPut("/words/{id:int}", async (int id, WordBody body, HttpContext ctx, GameDbContext db) =>
        {
            var w = await db.Words.FindAsync(id);
            if (w is null) return Results.NotFound();
            var v = WordValidator.Validate(new(body.Cefr, body.Type, body.Article, body.German, body.Turkish, body.Plural, body.Example, body.Topic));
            if (!v.Ok) return Results.Json(new { error = string.Join(" · ", v.Errors), errors = v.Errors }, statusCode: 400);
            if (await FindDuplicateAsync(db, v.German, v.Article, id) is { } dup)
                return Results.Json(new { error = "Bu kelime zaten var.", existingId = dup.Id }, statusCode: 409);
            var before = WordView.Of(w);
            (w.Cefr, w.Type, w.Article, w.German, w.Turkish, w.Plural, w.Example, w.Topic) =
                (v.Cefr, v.Type, v.Article, v.German, v.Turkish, v.Plural, v.Example, v.Topic);
            if (body.IsActive is { } a) w.IsActive = a;
            WordStore.MarkEdited(w, AdminName(ctx));
            Audit.Add(db, ctx, "word.update", "word", id, before, WordView.Of(w));
            await db.SaveChangesAsync();
            return Results.Ok(WordView.Of(w));
        });

        api.MapDelete("/words/{id:int}", async (int id, HttpContext ctx, GameDbContext db) =>
        {
            var w = await db.Words.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (w is null) return Results.NotFound();
            var r = await WordStore.RemoveAsync(db, id, AdminName(ctx));
            Audit.Add(db, ctx, r == WordStore.RemoveResult.Deleted ? "word.delete" : "word.deactivate", "word", id, WordView.Of(w), null);
            await db.SaveChangesAsync();
            return Results.Ok(new
            {
                result = r.ToString().ToLowerInvariant(),
                message = r == WordStore.RemoveResult.Deleted ? "Kelime silindi."
                    : "Kelime oyuncular tarafından öğrenildiği veya kelimeler.txt'den geldiği için silinmedi, pasif yapıldı.",
            });
        });

        api.MapPost("/words/bulk", async (BulkBody body, HttpContext ctx, GameDbContext db) =>
        {
            var ids = (body.Ids ?? []).Distinct().Take(5000).ToList();
            if (ids.Count == 0) return Results.BadRequest(new { error = "Kelime seçilmedi." });
            var value = body.Value?.Trim();
            switch (body.Action)
            {
                case "activate" or "deactivate": break;
                case "setCefr" when WordValidator.Levels.Contains(value?.ToUpperInvariant()): value = value!.ToUpperInvariant(); break;
                case "setTopic" when (value ?? "").Length <= 40: break;
                default: return Results.BadRequest(new { error = "Geçersiz toplu işlem." });
            }
            var words = await db.Words.Where(w => ids.Contains(w.Id)).ToListAsync();
            foreach (var w in words)
            {
                switch (body.Action)
                {
                    case "activate": w.IsActive = true; break;
                    case "deactivate": w.IsActive = false; break;
                    case "setCefr": w.Cefr = value!; break;
                    case "setTopic": w.Topic = string.IsNullOrEmpty(value) ? null : value; break;
                }
                WordStore.MarkEdited(w, AdminName(ctx));
            }
            Audit.Add(db, ctx, "word.bulk", "word", null, null, new { action = body.Action, value, count = words.Count, ids = words.Select(w => w.Id) });
            await db.SaveChangesAsync();
            return Results.Ok(new { count = words.Count });
        });

        // ---- KEL-55: dışa aktarma ----
        api.MapGet("/words/export", async (HttpRequest req, GameDbContext db, string? format, string? stats) =>
        {
            var words = WordFilter.From(req).Apply(await db.Words.AsNoTracking().ToListAsync())
                .OrderBy(w => WordValidator.Levels.ToList().IndexOf(w.Cefr)).ThenBy(w => w.German, StringComparer.OrdinalIgnoreCase).ToList();
            var withStats = stats is "1" or "true";
            var ws = withStats ? await AdminStatsApi.WordStatsAsync(db) : new();
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmm");

            if (format == "txt")
            {
                var sb = new StringBuilder();
                sb.AppendLine("# KelimeOyunu kelime listesi (admin panelinden dışa aktarıldı " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") + " UTC)");
                sb.AppendLine("# Biçim: Seviye;Artikel;Kelime;Türkçe;Tür[;Konu[;Çoğul[;Örnek]]]");
                foreach (var w in words.Where(w => w.IsActive))
                    sb.AppendLine(TrimEnd(string.Join(';', w.Cefr, w.Article, w.German, Txt(w.Turkish), w.Type, Txt(w.Topic), Txt(w.Plural), Txt(w.Example))));
                return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/plain; charset=utf-8", "kelimeler.txt");
            }

            var rows = words.Select(w =>
            {
                var r = new Dictionary<string, object?>
                {
                    ["Seviye"] = w.Cefr, ["Artikel"] = w.Article, ["Almanca"] = w.German, ["Türkçe"] = Safe(w.Turkish),
                    ["Tür"] = w.Type, ["Çoğul"] = Safe(w.Plural), ["Örnek"] = Safe(w.Example), ["Konu"] = Safe(w.Topic),
                    ["Aktif"] = w.IsActive ? "evet" : "hayır", ["Kaynak"] = w.Source,
                };
                if (withStats)
                {
                    var s = ws.GetValueOrDefault(w.Id);
                    r["Çıkma"] = s?.Seen ?? 0;
                    r["İpucu oranı %"] = s is null ? null : Math.Round(s.HintRate * 100);
                    r["Ort. süre (sn)"] = s?.AvgSeconds;
                    r["Zorluk"] = s?.Difficulty;
                }
                return r;
            }).ToList();

            if (format == "csv")
                return Results.File(Csv.Write(rows), "text/csv; charset=utf-8", $"kelimeler-{stamp}.csv");
            var ms = new MemoryStream();
            await ms.SaveAsAsync(rows.Count == 0 ? [new Dictionary<string, object?> { ["Seviye"] = null }] : rows);
            return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"kelimeler-{stamp}.xlsx");
        });

        // ---- KEL-55: veritabanı yedeği ----
        api.MapGet("/backups", (AppPaths paths) => Results.Ok(Backups.List(paths).Select(f => new
        {
            name = f.Name, size = f.Length, at = f.LastWriteTimeUtc, reason = Backups.Reason(f.Name),
        })));
        api.MapPost("/backups", async (HttpContext ctx, GameDbContext db, AppPaths paths) =>
        {
            var f = await Backups.CreateAsync(db, paths, "manual");
            Audit.Add(db, ctx, "backup.create", "backup", f.Name);
            await db.SaveChangesAsync();
            return Results.Ok(new { name = f.Name, size = f.Length });
        });
        api.MapGet("/backups/{name}", (string name, AppPaths paths) =>
        {
            if (!Backups.IsValidName(name)) return Results.NotFound();
            var path = Path.Combine(paths.BackupDir, name);
            return File.Exists(path) ? Results.File(path, "application/vnd.sqlite3", name) : Results.NotFound();
        });
    }

    static string? Txt(string? s) => s?.Replace(';', ',').Replace('\n', ' ').Replace('\r', ' ');
    static string TrimEnd(string line) => line.TrimEnd(';');

    /// <summary>Formül enjeksiyonu: = + - @ ile başlayan hücre Excel'de formül olarak çalışmasın (KEL-54/61).</summary>
    public static string? Safe(string? s) => s is { Length: > 0 } && "=+-@\t\r".Contains(s[0]) ? "'" + s : s;

    public static async Task<Dictionary<int, int>> FoundCountsAsync(GameDbContext db) =>
        await db.LearnedWords.GroupBy(l => l.WordId).Select(g => new { g.Key, N = g.Sum(l => l.TimesFound) })
            .ToDictionaryAsync(x => x.Key, x => x.N);

    public static async Task<Word?> FindDuplicateAsync(GameDbContext db, string german, string? article, int? exceptId)
    {
        var key = WordSeeder.Key(german, article);
        var same = await db.Words.Where(x => x.German.ToLower() == german.ToLower() && x.Id != (exceptId ?? 0)).ToListAsync();
        return same.FirstOrDefault(x => WordSeeder.Key(x.German, x.Article) == key);
    }
}

/// <summary>CSV yazma: UTF-8 BOM'lu, ';' ayırıcı (Excel'de Türkçe/Almanca karakterler doğru açılır).</summary>
public static class Csv
{
    public static byte[] Write(IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyList<string>? headers = null)
    {
        headers ??= rows.Count > 0 ? rows[0].Keys.ToList() : [];
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', headers.Select(Quote)));
        foreach (var r in rows)
            sb.AppendLine(string.Join(';', headers.Select(h => Quote(Convert.ToString(r.GetValueOrDefault(h), System.Globalization.CultureInfo.InvariantCulture) ?? ""))));
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    static string Quote(string s) => s.IndexOfAny([';', '"', '\n', '\r', ',']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
