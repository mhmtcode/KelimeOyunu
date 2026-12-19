using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<GameDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Game") ?? "Data Source=kelimeoyunu.db"));
builder.Services.AddScoped<LevelGenerator>();

var app = builder.Build();

// Veritabanını oluştur ve kelimeleri yükle
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
    await db.Database.EnsureCreatedAsync();
    await DbUpgrader.UpgradeAsync(db);
    await WordSeeder.SeedAsync(db, Path.Combine(app.Environment.ContentRootPath, "Data", "kelimeler.txt"), app.Logger);
}

app.UseDefaultFiles();
app.UseStaticFiles();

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
