using System.Text;
using System.Text.Json;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MiniExcelLibs;

namespace KelimeOyunu.Admin;

/// <summary>
/// KEL-54: CSV / Excel (.xlsx) / kelimeler.txt dosyasından toplu kelime içe aktarma.
/// Önce önizleme (veritabanına yazılmaz), sonra tek transaction'da uygulama; yükleme geri alınabilir.
/// </summary>
public static class AdminImportApi
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxRows = 10_000;

    public static readonly string[] Fields = ["cefr", "article", "german", "turkish", "type", "plural", "example", "topic"];
    public static readonly Dictionary<string, string> FieldNames = new()
    {
        ["cefr"] = "Seviye", ["article"] = "Artikel", ["german"] = "Almanca", ["turkish"] = "Türkçe",
        ["type"] = "Tür", ["plural"] = "Çoğul", ["example"] = "Örnek", ["topic"] = "Konu",
    };
    static readonly Dictionary<string, string[]> Synonyms = new()
    {
        ["cefr"] = ["seviye", "level", "cefr", "niveau", "stufe"],
        ["article"] = ["artikel", "article", "artikal"],
        ["german"] = ["almanca", "deutsch", "german", "wort", "kelime", "word"],
        ["turkish"] = ["turkce", "turkish", "turkisch", "anlam", "meaning"],
        ["type"] = ["tur", "type", "wortart", "kelimeturu"],
        ["plural"] = ["cogul", "plural", "mehrzahl"],
        ["example"] = ["ornek", "ornekcumle", "beispiel", "example", "beispielsatz"],
        ["topic"] = ["konu", "thema", "topic", "kategori"],
    };

    public enum RowStatus { New, Update, Same, Error, Duplicate }

    public sealed record Row(int Line, string[] Cells, RowStatus Status, WordValidator.Result? Word, List<string> Errors,
                             int? ExistingId, Dictionary<string, string[]>? Changes);

    public sealed record Preview(string Id, string FileName, string[] Headers, Dictionary<int, string> Mapping, List<Row> Rows,
                                 string? DefaultCefr, string? DefaultTopic, DateTime At);

    public sealed record ApplyBody(string? Existing, string? OnErrors, bool? Active);

    static string AdminName(HttpContext ctx) => ctx.User.Identity?.Name ?? "admin";

    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/import/preview", async (HttpRequest req, GameDbContext db, IMemoryCache cache) =>
        {
            if (!req.HasFormContentType) return Err("Dosya seçilmedi.");
            var form = await req.ReadFormAsync();
            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0) return Err("Dosya seçilmedi.");
            if (file.Length > MaxBytes) return Err("Dosya en fazla 5 MB olabilir.");
            var name = Path.GetFileName(file.FileName);
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".xls") return Err("Eski Excel biçimi (.xls) desteklenmiyor. Dosyayı Excel'de \"Farklı kaydet → .xlsx\" ile kaydedin.");
            if (ext is not (".csv" or ".xlsx" or ".txt")) return Err("Sadece .csv, .xlsx veya kelimeler.txt yüklenebilir.");

            byte[] bytes;
            using (var ms = new MemoryStream()) { await file.CopyToAsync(ms); bytes = ms.ToArray(); }   // diske yazılmaz

            List<string[]> table;
            try { table = Read(bytes, ext); }
            catch (InvalidDataException e) { return Err(e.Message); }
            catch (Exception) { return Err("Dosya okunamadı. Biçimini kontrol edin."); }
            if (table.Count == 0) return Err("Dosya boş.");
            if (table.Count > MaxRows + 1) return Err($"En fazla {MaxRows:N0} satır yüklenebilir.");

            Dictionary<int, string>? manual = null;
            if (form.TryGetValue("mapping", out var mj) && !string.IsNullOrWhiteSpace(mj))
            {
                try { manual = JsonSerializer.Deserialize<Dictionary<int, string>>(mj.ToString()); }
                catch (JsonException) { return Err("Sütun eşleştirmesi okunamadı."); }
            }
            string? Opt(string k) => form.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
            var preview = await BuildPreviewAsync(db, name, table, manual, Opt("defaultCefr")?.ToUpperInvariant(), Opt("defaultTopic"));
            cache.Set("import:" + preview.Id, preview, TimeSpan.FromMinutes(30));
            return Results.Ok(View(preview));
        }).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(MaxBytes + 512 * 1024));

        api.MapPost("/import/{previewId}/apply", async (string previewId, ApplyBody body, HttpContext ctx, GameDbContext db, IMemoryCache cache, AppPaths paths) =>
        {
            if (!cache.TryGetValue("import:" + previewId, out Preview? p) || p is null)
                return Err("Önizleme süresi doldu. Dosyayı tekrar yükleyin.");
            var errors = p.Rows.Count(r => r.Status is RowStatus.Error or RowStatus.Duplicate);
            if (errors > 0 && body.OnErrors == "abort")
                return Err($"{errors} hatalı satır var; \"Hiçbirini yükleme\" seçildiği için hiçbir şey yazılmadı.");
            var mode = body.Existing is "update" or "fill" ? body.Existing : "skip";
            var active = body.Active ?? true;

            var backup = await Backups.CreateAsync(db, paths, "import");   // uygulamadan önce otomatik yedek (KEL-55)
            var admin = AdminName(ctx);
            await using var tx = await db.Database.BeginTransactionAsync();
            var batch = new ImportBatch { FileName = p.FileName, Admin = admin, At = DateTime.UtcNow };
            db.ImportBatches.Add(batch);
            await db.SaveChangesAsync();

            var previous = new List<object>();
            int added = 0, updated = 0, skipped = 0;
            var now = DateTime.UtcNow;
            var ids = p.Rows.Where(r => r.ExistingId != null).Select(r => r.ExistingId!.Value).ToList();
            var existing = await db.Words.Where(w => ids.Contains(w.Id)).ToDictionaryAsync(w => w.Id);
            foreach (var r in p.Rows)
            {
                var v = r.Word;
                switch (r.Status)
                {
                    case RowStatus.New when v is not null:
                        db.Words.Add(new Word
                        {
                            Cefr = v.Cefr, Article = v.Article, German = v.German, Turkish = v.Turkish, Type = v.Type,
                            Plural = v.Plural, Example = v.Example, Topic = v.Topic, IsActive = active,
                            Source = WordSources.Import, ImportBatchId = batch.Id, CreatedAt = now, UpdatedAt = now, UpdatedBy = admin,
                        });
                        added++;
                        break;
                    case RowStatus.Update when v is not null && mode != "skip" && existing.TryGetValue(r.ExistingId!.Value, out var w):
                        var before = WordView.Of(w);
                        var changed = false;
                        void Set(string? val, Func<string?> get, Action<string?> set)
                        {
                            if (val is null || val == get()) return;
                            if (mode == "fill" && !string.IsNullOrEmpty(get())) return;
                            set(val); changed = true;
                        }
                        Set(v.Cefr, () => w.Cefr, x => w.Cefr = x!);
                        Set(v.Turkish, () => w.Turkish, x => w.Turkish = x!);
                        Set(v.Type, () => w.Type, x => w.Type = x!);
                        Set(v.Plural, () => w.Plural, x => w.Plural = x);
                        Set(v.Example, () => w.Example, x => w.Example = x);
                        Set(v.Topic, () => w.Topic, x => w.Topic = x);
                        if (changed)
                        {
                            previous.Add(before);
                            WordStore.MarkEdited(w, admin);
                            updated++;
                        }
                        else skipped++;
                        break;
                    default:
                        skipped++;
                        break;
                }
            }
            batch.Added = added; batch.Updated = updated; batch.Skipped = skipped; batch.Errors = errors;
            batch.Previous = Audit.ToJson(previous) ?? "[]";
            Audit.Add(db, ctx, "import.apply", "import", batch.Id, null, new { p.FileName, added, updated, skipped, errors, backup = backup.Name });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            cache.Remove("import:" + previewId);
            return Results.Ok(new { batchId = batch.Id, added, updated, skipped, errors, backup = backup.Name });
        });

        api.MapGet("/import/{previewId}/errors", (string previewId, string? format, IMemoryCache cache) =>
        {
            if (!cache.TryGetValue("import:" + previewId, out Preview? p) || p is null) return Results.NotFound();
            var headers = p.Headers.Append("Hata").ToList();
            var rows = p.Rows.Where(r => r.Status is RowStatus.Error or RowStatus.Duplicate).Select(r =>
            {
                var d = new Dictionary<string, object?>();
                for (var i = 0; i < p.Headers.Length; i++) d[headers[i]] = AdminWordsApi.Safe(i < r.Cells.Length ? r.Cells[i] : "");
                d["Hata"] = $"Satır {r.Line}: " + string.Join(" · ", r.Errors);
                return d;
            }).ToList();
            return File(rows, headers, format, "hatali-satirlar");
        });

        api.MapGet("/import/history", async (GameDbContext db) =>
            Results.Ok(await db.ImportBatches.OrderByDescending(b => b.At).Take(100)
                .Select(b => new { b.Id, b.At, b.FileName, b.Admin, b.Added, b.Updated, b.Skipped, b.Errors, b.RevertedAt }).ToListAsync()));

        api.MapPost("/import/{batchId:int}/revert", async (int batchId, HttpContext ctx, GameDbContext db) =>
        {
            var batch = await db.ImportBatches.FindAsync(batchId);
            if (batch is null) return Results.NotFound();
            if (batch.RevertedAt is not null) return Err("Bu yükleme zaten geri alındı.");
            await using var tx = await db.Database.BeginTransactionAsync();
            var words = await db.Words.Where(w => w.ImportBatchId == batchId && w.Source == WordSources.Import).ToListAsync();
            var wordIds = words.Select(w => w.Id).ToList();
            var learned = (await db.LearnedWords.Where(l => wordIds.Contains(l.WordId)).Select(l => l.WordId).Distinct().ToListAsync()).ToHashSet();
            int deleted = 0, deactivated = 0, restored = 0;
            foreach (var w in words)
            {
                if (learned.Contains(w.Id)) { w.IsActive = false; WordStore.MarkEdited(w, AdminName(ctx)); deactivated++; }   // oynanmış: sadece pasif
                else { db.Words.Remove(w); deleted++; }
            }
            foreach (var prev in JsonSerializer.Deserialize<List<PrevWord>>(batch.Previous, Audit.Json) ?? [])
            {
                var w = await db.Words.FindAsync(prev.Id);
                if (w is null) continue;
                (w.Cefr, w.Turkish, w.Type, w.Plural, w.Example, w.Topic) = (prev.Cefr, prev.Turkish, prev.Type, prev.Plural, prev.Example, prev.Topic);
                WordStore.MarkEdited(w, AdminName(ctx));
                restored++;
            }
            batch.RevertedAt = DateTime.UtcNow;
            Audit.Add(db, ctx, "import.revert", "import", batchId, null, new { deleted, deactivated, restored });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(new { deleted, deactivated, restored });
        });

        api.MapGet("/import/template", (string? format) =>
        {
            var headers = new List<string> { "Seviye", "Artikel", "Almanca", "Türkçe", "Tür", "Çoğul", "Örnek", "Konu" };
            List<Dictionary<string, object?>> rows =
            [
                new() { ["Seviye"] = "A1", ["Artikel"] = "der", ["Almanca"] = "Tisch", ["Türkçe"] = "masa", ["Tür"] = "isim", ["Çoğul"] = "Tische", ["Örnek"] = "Der Tisch ist neu.", ["Konu"] = "Wohnen" },
                new() { ["Seviye"] = "A2", ["Artikel"] = "", ["Almanca"] = "bezahlen", ["Türkçe"] = "ödemek", ["Tür"] = "fiil", ["Çoğul"] = "", ["Örnek"] = "Ich bezahle mit Karte.", ["Konu"] = "Einkaufen" },
                new() { ["Seviye"] = "B1", ["Artikel"] = "", ["Almanca"] = "zuverlässig", ["Türkçe"] = "güvenilir", ["Tür"] = "sıfat", ["Çoğul"] = "", ["Örnek"] = "Er ist sehr zuverlässig.", ["Konu"] = "Arbeit" },
            ];
            return File(rows, headers, format, "kelime-sablon");
        });
    }

    sealed record PrevWord(int Id, string Cefr, string Turkish, string Type, string? Plural, string? Example, string? Topic);

    static IResult Err(string message) => Results.Json(new { error = message }, statusCode: 400);

    static IResult File(List<Dictionary<string, object?>> rows, List<string> headers, string? format, string name)
    {
        if (format == "csv") return Results.File(Csv.Write(rows, headers), "text/csv; charset=utf-8", name + ".csv");
        var ms = new MemoryStream();
        // Başlıkların hep görünmesi için satır yoksa boş bir satır
        IEnumerable<Dictionary<string, object?>> data = rows.Count > 0 ? rows : [headers.ToDictionary(h => h, _ => (object?)null)];
        ms.SaveAs(data.Select(r => headers.ToDictionary(h => h, h => r.GetValueOrDefault(h))));
        return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
    }

    static object View(Preview p)
    {
        int C(RowStatus s) => p.Rows.Count(r => r.Status == s);
        return new
        {
            previewId = p.Id, fileName = p.FileName, headers = p.Headers,
            mapping = p.Mapping, fields = FieldNames,
            summary = new { @new = C(RowStatus.New), update = C(RowStatus.Update), same = C(RowStatus.Same), error = C(RowStatus.Error), duplicate = C(RowStatus.Duplicate), total = p.Rows.Count },
            rows = p.Rows.Select(r => new
            {
                line = r.Line, status = r.Status.ToString().ToLowerInvariant(), errors = r.Errors, existingId = r.ExistingId,
                word = r.Word is null ? null : new { r.Word.Cefr, r.Word.Article, r.Word.German, r.Word.Turkish, r.Word.Type, r.Word.Topic },
                changes = r.Changes,
            }),
        };
    }

    // ---------------- Okuma ----------------

    /// <summary>Dosyayı satır/hücre tablosuna çevirir (ilk satır başlık).</summary>
    public static List<string[]> Read(byte[] bytes, string ext)
    {
        var isZip = bytes.Length > 4 && bytes[0] == 'P' && bytes[1] == 'K' && bytes[2] == 3 && bytes[3] == 4;
        if (ext == ".xlsx")
        {
            if (!isZip) throw new InvalidDataException("Dosya gerçek bir .xlsx değil.");
            using var ms = new MemoryStream(bytes);
            var rows = ms.Query(useHeaderRow: false).Cast<IDictionary<string, object?>>()
                .Select(r => r.Values.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)?.Trim() ?? "").ToArray())
                .ToList();
            return TrimEmpty(rows);
        }
        if (isZip || bytes.Take(4096).Any(b => b == 0)) throw new InvalidDataException("Dosya metin (CSV) değil. Excel dosyasıysa .xlsx olarak yükleyin.");
        var text = DecodeText(bytes);
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        // kelimeler.txt biçimi: başlıksız, # yorumlu, "A1;der;Tisch;masa;N"
        var dataLines = lines.Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')).ToList();
        if (dataLines.Count > 0 && IsSeedLine(dataLines[0]))
        {
            var t = new List<string[]> { new[] { "Seviye", "Artikel", "Almanca", "Türkçe", "Tür", "Konu", "Çoğul", "Örnek" } };
            t.AddRange(dataLines.Select(l => l.Split(';').Select(c => c.Trim()).ToArray()));
            return t;
        }
        var sep = DetectSeparator(dataLines.Take(10));
        return TrimEmpty(ParseCsv(text, sep));
    }

    static bool IsSeedLine(string line)
    {
        var p = line.Split(';');
        return p.Length >= 5 && WordValidator.Levels.Contains(p[0].Trim().ToUpperInvariant());
    }

    static List<string[]> TrimEmpty(List<string[]> rows) => rows.Where(r => r.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();

    /// <summary>UTF-8 (BOM'lu/BOM'suz) değilse Windows-1252 (Excel'in Almanca/Türkçe kaydettiği).</summary>
    public static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    static char DetectSeparator(IEnumerable<string> lines)
    {
        var sample = lines.ToList();
        char best = ';'; var bestScore = -1;
        foreach (var c in new[] { ';', '\t', ',' })
        {
            var counts = sample.Select(l => CountOutsideQuotes(l, c)).ToList();
            if (counts.Count == 0 || counts[0] == 0) continue;
            var score = counts.Count(n => n == counts[0]) * 100 + counts[0];
            if (score > bestScore) { best = c; bestScore = score; }
        }
        return best;
    }

    static int CountOutsideQuotes(string line, char c)
    {
        var n = 0; var q = false;
        foreach (var ch in line) { if (ch == '"') q = !q; else if (ch == c && !q) n++; }
        return n;
    }

    /// <summary>Tırnak içindeki ayırıcı ve satır sonlarını doğru okuyan CSV ayrıştırıcı.</summary>
    public static List<string[]> ParseCsv(string text, char sep)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var q = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (q)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else q = false;
                }
                else cell.Append(ch);
                continue;
            }
            if (ch == '"' && cell.Length == 0) q = true;
            else if (ch == sep) { row.Add(cell.ToString().Trim()); cell.Clear(); }
            else if (ch is '\n' or '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString().Trim()); cell.Clear();
                rows.Add([.. row]); row.Clear();
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString().Trim()); rows.Add([.. row]); }
        return rows;
    }

    /// <summary>Başlıkları bilinen alanlara eşler (Seviye/Level/CEFR, Almanca/Deutsch/Wort …).</summary>
    public static Dictionary<int, string> AutoMap(string[] headers)
    {
        var map = new Dictionary<int, string>();
        for (var i = 0; i < headers.Length; i++)
        {
            var h = new string(TextFold.Fold(headers[i]).Where(char.IsLetter).ToArray());
            var f = Synonyms.FirstOrDefault(kv => kv.Value.Contains(h) && !map.ContainsValue(kv.Key)).Key;
            if (f is not null) map[i] = f;
        }
        return map;
    }

    /// <summary>Excel'de formül sayılmasın diye başına ' eklenmiş hücreyi geri çevirir.</summary>
    static string Unsafe(string s) => s.Length > 1 && s[0] == '\'' && "=+-@".Contains(s[1]) ? s[1..] : s;

    public static async Task<Preview> BuildPreviewAsync(GameDbContext db, string fileName, List<string[]> table,
                                                        Dictionary<int, string>? manual, string? defaultCefr, string? defaultTopic)
    {
        var headers = table[0].Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"Sütun {i + 1}" : h).ToArray();
        var mapping = manual?.Where(kv => kv.Key >= 0 && kv.Key < headers.Length && Fields.Contains(kv.Value))
                             .GroupBy(kv => kv.Value).ToDictionary(g => g.First().Key, g => g.Key)
                      ?? AutoMap(headers);

        var all = await db.Words.AsNoTracking().ToListAsync();
        var byKey = new Dictionary<string, Word>();
        foreach (var w in all) byKey.TryAdd(WordSeeder.Key(w.German, w.Article), w);

        var seen = new HashSet<string>();
        var rows = new List<Row>();
        for (var r = 1; r < table.Count; r++)
        {
            var cells = table[r];
            string? Get(string field)
            {
                var col = mapping.FirstOrDefault(kv => kv.Value == field);
                if (col.Value is null || col.Key >= cells.Length) return null;
                var v = Unsafe(cells[col.Key].Trim());
                return v.Length == 0 ? null : v;
            }
            var v = WordValidator.Validate(new(Get("cefr") ?? defaultCefr, Get("type"), Get("article"), Get("german"), Get("turkish"),
                                               Get("plural"), Get("example"), Get("topic") ?? defaultTopic));
            if (!mapping.ContainsValue("german")) v.Errors.Insert(0, "Almanca sütunu eşleştirilmedi");
            if (!v.Ok) { rows.Add(new(r + 1, cells, RowStatus.Error, v, v.Errors, null, null)); continue; }

            var key = WordSeeder.Key(v.German, v.Article);
            if (!seen.Add(key)) { rows.Add(new(r + 1, cells, RowStatus.Duplicate, v, ["Dosya içinde tekrar"], null, null)); continue; }

            if (byKey.TryGetValue(key, out var ex))
            {
                var changes = new Dictionary<string, string[]>();
                void Diff(string name, string? oldV, string? newV) { if (newV is not null && newV != oldV) changes[name] = [oldV ?? "", newV]; }
                Diff("Seviye", ex.Cefr, v.Cefr); Diff("Türkçe", ex.Turkish, v.Turkish); Diff("Tür", ex.Type, v.Type);
                Diff("Çoğul", ex.Plural, v.Plural); Diff("Örnek", ex.Example, v.Example); Diff("Konu", ex.Topic, v.Topic);
                rows.Add(new(r + 1, cells, changes.Count > 0 ? RowStatus.Update : RowStatus.Same, v, [], ex.Id, changes.Count > 0 ? changes : null));
            }
            else rows.Add(new(r + 1, cells, RowStatus.New, v, [], null, null));
        }
        return new Preview(Auth.NewToken()[..16], fileName, headers, mapping, rows, defaultCefr, defaultTopic, DateTime.UtcNow);
    }
}
