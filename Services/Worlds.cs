using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-83: haritadaki konu dünyaları. Bölümün kelimelerinin çoğu dünyanın konularından gelir, seviye karışımı değişmez.
/// Ad, simge ve sınırlar wwwroot/js/game.js içindeki WORLDS ile aynı olmalı (WorldTests denetler).
/// </summary>
public static class Worlds
{
    public sealed record World(int From, int To, string Name, string[] Topics);

    /// <summary>Topics: Word.Topic değerleri (Data/kelimeler.txt ve panel). Sıra değişirse açılmış sandıklar da kayar.</summary>
    public static readonly World[] All =
    [
        new(1, 10, "Ailem ve evim", ["Familie", "Wohnen", "Körper"]),
        new(11, 20, "Yemek ve alışveriş", ["Essen", "Einkaufen", "Kleidung"]),
        new(21, 30, "Zaman ve doğa", ["Zeit", "Wetter", "Natur", "Zahlen"]),
        new(31, 40, "Okul ve boş zaman", ["Schule", "Freizeit", "Feste"]),
        new(41, 50, "Şehir ve yolculuk", ["Stadt", "Verkehr", "Reisen"]),
        new(51, 60, "Sağlık ve duygular", ["Gesundheit", "Körper", "Gefühle"]),
        new(61, 70, "Ev ve komşular", ["Wohnen", "Umwelt", "Familie"]),
        new(71, 85, "İş hayatı", ["Arbeit"]),
        new(86, 95, "Resmî daireler", ["Behörden", "Gesellschaft"]),
        new(96, 105, "İletişim ve medya", ["Kommunikation", "Medien"]),
        new(106, 120, "Toplum ve çevre", ["Gesellschaft", "Umwelt", "Kultur"]),
        new(121, 135, "Kariyer ve eğitim", ["Arbeit", "Schule", "Kommunikation"]),
        // KEL-126: haritanın ikinci yarısı, aynı konular yeni kelimelerle
        new(136, 149, "Günlük hayat", ["Alltag"]),
        new(150, 163, "Mutfakta", ["Essen", "Wohnen"]),
        new(164, 177, "Doktorda", ["Gesundheit", "Körper"]),
        new(178, 191, "Ev arıyorum", ["Wohnen", "Behörden"]),
        new(192, 205, "Alışveriş ve para", ["Einkaufen", "Kleidung"]),
        new(206, 219, "Yolda", ["Verkehr", "Reisen"]),
        new(220, 233, "Arkadaşlar ve duygular", ["Gefühle", "Familie"]),
        new(234, 247, "Kurs ve sınav", ["Schule", "Kommunikation"]),
        new(248, 261, "İş arıyorum", ["Arbeit", "Behörden", "Kommunikation"]),
        new(262, 274, "Boş zaman ve kutlama", ["Freizeit", "Feste", "Kultur"]),
        new(275, 287, "Telefon ve internet", ["Medien", "Kommunikation"]),
        new(288, 300, "Hava, doğa, çevre", ["Wetter", "Natur", "Umwelt"]),
    ];

    /// <summary>Bölümün dünyası (0'dan başlar); son dünyadan (300) sonra yok (-1, "Sonsuz").</summary>
    public static int IndexOf(int level) => Array.FindIndex(All, w => level >= w.From && level <= w.To);
    public static World? Of(int level) => IndexOf(level) is >= 0 and var i ? All[i] : null;

    static string ChestId(int world) => "world-" + world;
    static int StarsNeeded(GameSettings settings, World w) => (int)Math.Ceiling((w.To - w.From + 1) * 3 * settings.Int("chest.starPercent") / 100.0);

    /// <summary>
    /// "Öğrenildi" = kelime en son zorlanmadan bulundu (kutu ≥ 1). Sadece bir kez ipucuyla bulunan kelime sayılmaz.
    /// </summary>
    static async Task<HashSet<int>> KnownAsync(GameDbContext db, int playerId) =>
        (await db.LearnedWords.Where(l => l.PlayerId == playerId && l.Box >= 1).Select(l => l.WordId).ToListAsync()).ToHashSet();

    public static void MapWorlds(this RouteGroupBuilder me, Func<GameDbContext, Player, Task<object>> playerView)
    {
        // Harita: dünya başına öğrenilen kelime ve sandık, bir de DTZ ilerlemesi (A1–B1 kelimeleri)
        me.MapGet("/worlds", async (HttpContext ctx, GameDbContext db, GameSettings settings, WordCache cache) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var active = await cache.GetAsync();
            var known = (await KnownAsync(db, p.Id)).Where(active.ById.ContainsKey).Select(id => active.ById[id]).ToList();
            var opened = await db.PlayerItems.Where(i => i.PlayerId == p.Id && i.ItemId.StartsWith("world-")).Select(i => i.ItemId).ToListAsync();
            string[] dtz = ["A1", "A2", "B1"];
            return Results.Ok(new
            {
                dtz = new { known = known.Count(w => dtz.Contains(w.Cefr)), total = dtz.Sum(c => active.ByCefr[c].Count()) },
                worlds = All.Select((w, i) => new
                {
                    no = i + 1, words = known.Count(k => k.Topic is not null && w.Topics.Contains(k.Topic)),
                    need = StarsNeeded(settings, w), opened = opened.Contains(ChestId(i + 1)),
                }),
            });
        });

        // Dünyanın yıldız sandığı (KEL-84): her sandık bir kez açılır
        me.MapPost("/worlds/{no:int}/chest", async (int no, HttpContext ctx, GameDbContext db, GameSettings settings) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            if (no < 1 || no > All.Length) return Results.BadRequest("Sandık bulunamadı.");
            var w = All[no - 1];
            var stars = await db.LevelResults.Where(r => r.PlayerId == p.Id && r.LevelNo >= w.From && r.LevelNo <= w.To).SumAsync(r => r.Stars);
            var need = StarsNeeded(settings, w);
            if (stars < need) return Results.BadRequest($"Bu sandık için {need - stars} yıldız daha gerekli.");
            var coins = settings.Int("chest.coins");
            await using var tx = await db.Database.BeginTransactionAsync();
            if (await Shop.AddItemAsync(db, p.Id, ChestId(no), 0) == 0) return Results.BadRequest("Bu sandığı zaten açtın.");
            await db.Players.Where(x => x.Id == p.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Coins, x => x.Coins + coins));
            await tx.CommitAsync();
            await db.Entry(p).ReloadAsync();
            return Results.Ok(new { coins, player = await playerView(db, p) });
        });
    }
}
