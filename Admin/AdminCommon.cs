using System.Text.Encodings.Web;
using System.Text.Json;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Admin;

/// <summary>Veritabanı klasörü (yedekler ve cookie anahtarları burada).</summary>
public sealed record AppPaths(string DataDir)
{
    public string BackupDir => Path.Combine(DataDir, "backups");
}

/// <summary>KEL-60: denetim kaydı. Kayıtlar panelden silinemez, 1 yıl sonra otomatik temizlenir.</summary>
public static class Audit
{
    public static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // ä, ö, ş okunur kalsın (panelde textContent ile gösterilir)
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string? ToJson(object? o) => o is null ? null : JsonSerializer.Serialize(o, Json);

    /// <summary>Kaydı ekler; çağıran SaveChanges yapar (değişiklikle aynı işlemde yazılsın).</summary>
    public static void Add(GameDbContext db, HttpContext ctx, string action, string? entityType = null, object? entityId = null,
                           object? before = null, object? after = null, string? admin = null)
    {
        db.AdminAudits.Add(new AdminAudit
        {
            At = DateTime.UtcNow,
            Admin = admin ?? ctx.User.Identity?.Name ?? "?",
            Action = action,
            EntityType = entityType,
            EntityId = entityId?.ToString(),
            Before = ToJson(before),
            After = ToJson(after),
            Ip = ctx.Connection.RemoteIpAddress?.ToString(),
        });
    }

    public static Task<int> PurgeAsync(GameDbContext db, int days = 365, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-days);
        return db.AdminAudits.Where(a => a.At < cutoff).ExecuteDeleteAsync(ct);
    }
}

/// <summary>Kelimenin panelde/dışa aktarmada kullanılan görünümü.</summary>
public static class WordView
{
    public static object Of(Word w) => new
    {
        w.Id, w.Cefr, w.Article, w.German, w.Turkish, w.Type, w.Plural, w.Example, w.Topic,
        w.IsActive, w.Source, w.CreatedAt, w.UpdatedAt, w.UpdatedBy, w.ImportBatchId,
    };
}

/// <summary>KEL-55: SQLite yedeği (VACUUM INTO: açık bağlantı varken de tutarlı). Son 14 yedek tutulur.</summary>
public static class Backups
{
    public const int Keep = 14;
    static readonly System.Text.RegularExpressions.Regex NameRx = new(@"^kelimeoyunu-\d{8}-\d{6}-(manual|import|auto)\.db$");

    public static bool IsValidName(string name) => NameRx.IsMatch(name);

    public static async Task<FileInfo> CreateAsync(GameDbContext db, AppPaths paths, string reason, CancellationToken ct = default)
    {
        Directory.CreateDirectory(paths.BackupDir);
        var name = $"kelimeoyunu-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{reason}.db";
        var path = Path.Combine(paths.BackupDir, name);
        if (File.Exists(path)) { await Task.Delay(1100, ct); return await CreateAsync(db, paths, reason, ct); }
        await db.Database.ExecuteSqlAsync($"VACUUM INTO {path}", ct);   // yol parametre olarak gider
        foreach (var old in List(paths).Skip(Keep)) File.Delete(old.FullName);
        return new FileInfo(path);
    }

    public static List<FileInfo> List(AppPaths paths) =>
        !Directory.Exists(paths.BackupDir) ? [] :
        new DirectoryInfo(paths.BackupDir).GetFiles("kelimeoyunu-*.db").Where(f => IsValidName(f.Name))
            .OrderByDescending(f => f.Name[12..27]).ToList();

    public static string Reason(string name) => name.Contains("-import.") ? "içe aktarma öncesi" : name.Contains("-auto.") ? "otomatik" : "elle";
}
