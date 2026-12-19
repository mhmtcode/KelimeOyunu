using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<GameDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Game") ?? "Data Source=kelimeoyunu.db"));
builder.Services.AddScoped<LevelGenerator>();
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;   // sayfada gizli veri yok; HTML/CSS/JS/JSON küçülür
    o.MimeTypes = Microsoft.AspNetCore.ResponseCompression.ResponseCompressionDefaults.MimeTypes
        .Concat(["application/manifest+json", "image/svg+xml"]);
});
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

// Nginx arkasında gerçek istemci IP'si ve https bilgisi (127.0.0.1'den gelen başlıklara güvenilir)
builder.Services.Configure<ForwardedHeadersOptions>(o =>
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseResponseCompression();

// Veritabanını oluştur ve kelimeleri yükle
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
    // Veritabanı başka bir klasördeyse (ör. /var/lib/wordtiles) klasörü oluştur
    var dbFile = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
    var dbDir = Path.GetDirectoryName(Path.GetFullPath(dbFile));
    if (!string.IsNullOrEmpty(dbDir)) Directory.CreateDirectory(dbDir);
    await db.Database.EnsureCreatedAsync();
    await DbUpgrader.UpgradeAsync(db);
    await WordSeeder.SeedAsync(db, Path.Combine(app.Environment.ContentRootPath, "Data", "kelimeler.txt"), app.Logger);
}

// index.html ve sw.js içindeki {{v}} yerine dosyaların özetinden üretilen sürüm yazılır.
// Her yayında sürüm kendiliğinden değişir: tarayıcı yeni CSS/JS'i alır, service worker güncellenir.
var assets = new AssetVersion(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"));
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value;
    var file = path switch { "/" or "/index.html" => "index.html", "/sw.js" => "sw.js", _ => null };
    if (file is null || !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)) { await next(); return; }
    ctx.Response.ContentType = file == "sw.js" ? "text/javascript; charset=utf-8" : "text/html; charset=utf-8";
    ctx.Response.Headers.CacheControl = "no-cache";
    if (file == "sw.js") ctx.Response.Headers["Service-Worker-Allowed"] = "/";
    await ctx.Response.WriteAsync(assets.Render(file));
});

var contentTypes = new FileExtensionContentTypeProvider();
contentTypes.Mappings[".webmanifest"] = "application/manifest+json";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = contentTypes,
    OnPrepareResponse = ctx =>
    {
        var h = ctx.Context.Response.Headers;
        if (ctx.Context.Request.Query.ContainsKey("v"))
            h.CacheControl = "public, max-age=31536000, immutable";   // ?v=sürüm ile istenen CSS/JS
        else if (ctx.File.Name.EndsWith(".webmanifest") || ctx.File.Name.EndsWith(".html"))
            h.CacheControl = "no-cache";
        else
            h.CacheControl = "public, max-age=86400";                  // ikonlar, görseller: 1 gün
    }
});

// Sağlık kontrolü: deploy sonrası "uygulama ayakta ve veritabanı açılıyor mu?"
app.MapHealthChecks("/health");

var api = app.MapGroup("/api");

// ---- Oyuncu ----
api.MapPost("/players", async (LoginRequest req, GameDbContext db) =>
{
    var name = (req.Name ?? "").Trim();
    if (name.Length is < 2 or > 30) return Results.BadRequest("İsim 2-30 karakter olmalı.");

    var player = await db.Players.FirstOrDefaultAsync(p => p.Name == name);
    if (player is null)
    {
        player = new Player { Name = name };
        db.Players.Add(player);
        await db.SaveChangesAsync();
    }
    return Results.Ok(await PlayerView(db, player));
});

api.MapGet("/players/{id:int}", async (int id, GameDbContext db) =>
    await db.Players.FindAsync(id) is { } p ? Results.Ok(await PlayerView(db, p)) : Results.NotFound());

// Öğrenilen kelimeler (sözlük ekranı)
api.MapGet("/players/{id:int}/words", async (int id, GameDbContext db) =>
    await db.LearnedWords.Where(l => l.PlayerId == id)
        .OrderByDescending(l => l.LastSeen)
        .Select(l => new { l.Word!.Id, l.Word.Cefr, l.Word.Article, l.Word.German, l.Word.Turkish, l.Word.Type,
                           l.TimesFound, l.Box, l.HardCount, Hard = l.Box == 0 })
        .ToListAsync());

// ---- Bölüm ----
api.MapGet("/levels/{level:int}", async (int level, int? playerId, LevelGenerator gen, GameDbContext db) =>
{
    if (level < 1) return Results.BadRequest();
    if (playerId is int pid && await db.Players.FindAsync(pid) is { } p && level > p.UnlockedLevel)
        return Results.BadRequest("Bu bölüm henüz kilitli.");
    return Results.Ok(await gen.GenerateAsync(level, playerId));
});

// İpucu: altın harcar (sunucu tarafında kontrol edilir)
api.MapPost("/players/{id:int}/spend", async (int id, SpendRequest req, GameDbContext db) =>
{
    var p = await db.Players.FindAsync(id);
    if (p is null) return Results.NotFound();
    if (req.Amount <= 0 || p.Coins < req.Amount) return Results.BadRequest("Yeterli altın yok.");
    p.Coins -= req.Amount;
    await db.SaveChangesAsync();
    return Results.Ok(new { p.Coins });
});

// Bölüm tamamlandı
api.MapPost("/levels/{level:int}/complete", async (int level, CompleteRequest req, GameDbContext db) =>
{
    var p = await db.Players.FindAsync(req.PlayerId);
    if (p is null) return Results.NotFound();

    var stars = req.HintsUsed == 0 ? 3 : req.HintsUsed <= 2 ? 2 : 1;
    var levelBonus = 50 + level * 10;
    var speedBonus = Math.Max(0, 120 - req.Seconds);           // hızlı bitirene ekstra
    var score = Math.Clamp(req.WordPoints, 0, 5000) + levelBonus + speedBonus + stars * 20;
    var coinsEarned = 10 + stars * 5 + req.WordIds.Count;

    var result = await db.LevelResults.FirstOrDefaultAsync(r => r.PlayerId == p.Id && r.LevelNo == level);
    var firstTime = result is null;
    if (result is null)
    {
        result = new LevelResult { PlayerId = p.Id, LevelNo = level };
        db.LevelResults.Add(result);
    }
    result.Stars = Math.Max(result.Stars, stars);
    result.BestScore = Math.Max(result.BestScore, score);
    result.PlayedAt = DateTime.UtcNow;

    p.Score += firstTime ? score : score / 4;   // tekrar oynamak da biraz puan verir
    p.Coins += coinsEarned;
    if (level >= p.UnlockedLevel) p.UnlockedLevel = level + 1;

    // Aralıklı tekrar: her kelime için kolay/zor sonucunu işle
    var now = DateTime.UtcNow;
    var results = (req.Results ?? []).GroupBy(r => r.WordId).ToDictionary(g => g.Key, g => g.First());
    foreach (var wid in req.WordIds.Distinct())
    {
        results.TryGetValue(wid, out var wr);
        var hard = wr is not null && SpacedRepetition.IsHard(wr.Hinted, wr.Seconds);
        var lw = await db.LearnedWords.FindAsync(p.Id, wid);
        if (lw is null)
        {
            lw = new LearnedWord { PlayerId = p.Id, WordId = wid };
            db.LearnedWords.Add(lw);
        }
        lw.TimesFound++;
        lw.LastSeen = now;
        SpacedRepetition.Apply(lw, hard, now);
    }
    await db.SaveChangesAsync();

    return Results.Ok(new { score, stars, coinsEarned, levelBonus, speedBonus, player = await PlayerView(db, p) });
});

api.MapGet("/leaderboard", async (GameDbContext db) =>
    await db.Players.OrderByDescending(p => p.Score).Take(10)
        .Select(p => new { p.Name, p.Score, Level = p.UnlockedLevel - 1 }).ToListAsync());

api.MapGet("/stats", async (GameDbContext db) =>
    await db.Words.GroupBy(w => w.Cefr).Select(g => new { Cefr = g.Key, Count = g.Count() }).ToListAsync());

app.Run();

static async Task<object> PlayerView(GameDbContext db, Player p)
{
    var stars = await db.LevelResults.Where(r => r.PlayerId == p.Id)
        .ToDictionaryAsync(r => r.LevelNo, r => r.Stars);
    var learnedCount = await db.LearnedWords.CountAsync(l => l.PlayerId == p.Id);
    var hardCount = await db.LearnedWords.CountAsync(l => l.PlayerId == p.Id && l.Box == 0);
    return new { p.Id, p.Name, p.Score, p.Coins, p.UnlockedLevel, Stars = stars, LearnedCount = learnedCount, HardCount = hardCount };
}

record LoginRequest(string? Name);
record SpendRequest(int Amount);
record WordResult(int WordId, bool Hinted, int Seconds);
record CompleteRequest(int PlayerId, int WordPoints, int HintsUsed, int Seconds, List<int> WordIds, List<WordResult>? Results);

class DatabaseHealthCheck(GameDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct) && await db.Words.AnyAsync(ct)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Veritabanına ulaşılamıyor ya da kelime yok.");
}

class AssetVersion
{
    private readonly string _root;
    private readonly Dictionary<string, string> _cache = new();
    public string Version { get; }

    public AssetVersion(string webRoot)
    {
        _root = webRoot;
        using var sha = System.Security.Cryptography.SHA256.Create();
        foreach (var f in Directory.EnumerateFiles(webRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(webRoot, f).Replace('\\', '/'));
            sha.TransformBlock(name, 0, name.Length, null, 0);
            var bytes = File.ReadAllBytes(f);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }
        sha.TransformFinalBlock([], 0, 0);
        Version = Convert.ToHexString(sha.Hash!)[..10].ToLowerInvariant();
    }

    public string Render(string file)
    {
        lock (_cache)
        {
            if (!_cache.TryGetValue(file, out var text))
                _cache[file] = text = File.ReadAllText(Path.Combine(_root, file)).Replace("{{v}}", Version);
            return text;
        }
    }
}
