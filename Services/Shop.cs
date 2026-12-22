using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-84: altınla alınan görünümler, seri koruma ve yıldız sandıkları. Gerçek parayla satış yok.
/// Fiyatlar panelden değişir (Oyun ayarları → Dükkân); altın ve sahiplik sadece sunucuda kontrol edilir.
/// </summary>
public static class Shop
{
    public const string Tiles = "tiles", Background = "bg", Avatar = "avatar", Shield = "shield";
    /// <summary>Oyuncu en fazla bu kadar seri koruma taşır.</summary>
    public const int MaxShields = 2;

    public sealed record Item(string Id, string Type, string Name, string Icon, int Price)
    {
        public string PriceKey => "shop." + Id;
    }

    /// <summary>Kimlikler veritabanında saklanır, değiştirilmez. Görünümleri wwwroot/css/game.css içinde.</summary>
    public static readonly Item[] Items =
    [
        new(Shield, Shield, "Seri koruma", "❄️", 400),
        new("tiles-wood", Tiles, "Ahşap karolar", "🪵", 600),
        new("tiles-winter", Tiles, "Kış karoları", "⛄", 900),
        new("tiles-neon", Tiles, "Neon karolar", "💡", 1200),
        new("bg-sea", Background, "Deniz", "🌊", 500),
        new("bg-forest", Background, "Orman", "🌲", 500),
        new("bg-night", Background, "Gece", "🌙", 700),
        new("avatar-fox", Avatar, "Tilki", "🦊", 300),
        new("avatar-bear", Avatar, "Ayı", "🐻", 300),
        new("avatar-owl", Avatar, "Baykuş", "🦉", 500),
        new("avatar-unicorn", Avatar, "Unicorn", "🦄", 1000),
        new("avatar-crown", Avatar, "Taç", "👑", 2000),
    ];

    public static Item? Find(string? id) => Items.FirstOrDefault(i => i.Id == id);
    public static string? AvatarIcon(string? id) => Find(id) is { Type: Avatar } i ? i.Icon : null;

    static string ChestId(int stage) => "chest-" + stage;

    /// <summary>Haritadaki her dünya için sandık: kaç yıldız gerekir, açıldı mı? (Yıldız sayısını oyun, haritadan bilir.)</summary>
    public static async Task<object> ChestsAsync(GameDbContext db, GameSettings settings, int playerId)
    {
        var opened = await db.PlayerItems.Where(i => i.PlayerId == playerId && i.ItemId.StartsWith("chest-")).Select(i => i.ItemId).ToListAsync();
        return LevelGenerator.Stages.Select((s, i) => new { stage = i + 1, need = StarsNeeded(settings, s), opened = opened.Contains(ChestId(i + 1)) });
    }

    static int StarsNeeded(GameSettings settings, (int From, int To) s) =>
        (int)Math.Ceiling((s.To - s.From + 1) * 3 * settings.Int("chest.starPercent") / 100.0);

    /// <summary>Altını düşer; yetmezse false. Koşul veritabanında: aynı anda iki istek altını eksiye düşüremez.</summary>
    static async Task<bool> PayAsync(GameDbContext db, int playerId, int price) =>
        await db.Players.Where(p => p.Id == playerId && p.Coins >= price)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.Coins, p => p.Coins - price)) == 1;

    static Task<int> AddItemAsync(GameDbContext db, int playerId, string itemId, int price)
    {
        var now = DateTime.UtcNow;
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO "PlayerItems" ("PlayerId", "ItemId", "Price", "At") VALUES ({playerId}, {itemId}, {price}, {now}) ON CONFLICT DO NOTHING
            """);
    }

    static void Wear(Player p, string type, string? itemId)
    {
        switch (type)
        {
            case Tiles: p.TileSkin = itemId; break;
            case Background: p.Background = itemId; break;
            case Avatar: p.Avatar = itemId; break;
        }
    }

    public static void MapShop(this RouteGroupBuilder me, Func<GameDbContext, Player, Task<object>> playerView)
    {
        me.MapGet("/shop", async (HttpContext ctx, GameDbContext db, GameSettings settings) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var owned = await db.PlayerItems.Where(i => i.PlayerId == p.Id).Select(i => i.ItemId).ToListAsync();
            return Results.Ok(new
            {
                p.Coins, shields = p.StreakShields, maxShields = MaxShields,
                items = Items.Select(i => new
                {
                    i.Id, i.Type, i.Name, i.Icon, price = settings.Int(i.PriceKey), owned = owned.Contains(i.Id),
                    active = i.Id == p.TileSkin || i.Id == p.Background || i.Id == p.Avatar,
                }),
            });
        });

        // Satın al; görünümler alınınca hemen kullanılır
        me.MapPost("/shop/buy", async (ShopRequest req, HttpContext ctx, GameDbContext db, GameSettings settings) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            if (Find(req.ItemId) is not { } item) return Results.BadRequest("Ürün bulunamadı.");
            var price = settings.Int(item.PriceKey);
            await using var tx = await db.Database.BeginTransactionAsync();
            if (item.Type == Shield)
            {
                if (await db.Players.Where(x => x.Id == p.Id && x.StreakShields < MaxShields)
                        .ExecuteUpdateAsync(u => u.SetProperty(x => x.StreakShields, x => x.StreakShields + 1)) == 0)
                    return Results.BadRequest($"En fazla {MaxShields} seri koruma taşıyabilirsin.");
            }
            else if (await AddItemAsync(db, p.Id, item.Id, price) == 0) return Results.BadRequest("Bu zaten senin.");
            if (!await PayAsync(db, p.Id, price)) return Results.BadRequest("Yeterli altın yok.");   // işlem geri alınır
            await db.Entry(p).ReloadAsync();
            Wear(p, item.Type, item.Id);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(await playerView(db, p));
        });

        // Sahip olunan görünümü seç; itemId boşsa o türün varsayılanı
        me.MapPost("/shop/use", async (ShopRequest req, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var type = req.Type;
            if (!string.IsNullOrEmpty(req.ItemId))
            {
                if (!await db.PlayerItems.AnyAsync(i => i.PlayerId == p.Id && i.ItemId == req.ItemId)) return Results.BadRequest("Bu ürün sende yok.");
                type = Find(req.ItemId)?.Type;
            }
            if (type is not (Tiles or Background or Avatar)) return Results.BadRequest("Ürün bulunamadı.");
            Wear(p, type, string.IsNullOrEmpty(req.ItemId) ? null : req.ItemId);
            await db.SaveChangesAsync();
            return Results.Ok(await playerView(db, p));
        });

        // Dünyanın yıldız sandığı: her sandık bir kez açılır
        me.MapPost("/chests/{stage:int}/open", async (int stage, HttpContext ctx, GameDbContext db, GameSettings settings) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            if (stage < 1 || stage > LevelGenerator.Stages.Length) return Results.BadRequest("Sandık bulunamadı.");
            var s = LevelGenerator.Stages[stage - 1];
            var stars = await db.LevelResults.Where(r => r.PlayerId == p.Id && r.LevelNo >= s.From && r.LevelNo <= s.To).SumAsync(r => r.Stars);
            var need = StarsNeeded(settings, s);
            if (stars < need) return Results.BadRequest($"Bu sandık için {need - stars} yıldız daha gerekli.");
            var coins = settings.Int("chest.coins");
            await using var tx = await db.Database.BeginTransactionAsync();
            if (await AddItemAsync(db, p.Id, ChestId(stage), 0) == 0) return Results.BadRequest("Bu sandığı zaten açtın.");
            await db.Players.Where(x => x.Id == p.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Coins, x => x.Coins + coins));
            await tx.CommitAsync();
            await db.Entry(p).ReloadAsync();
            return Results.Ok(new { coins, player = await playerView(db, p) });
        });
    }
}

public record ShopRequest(string? ItemId, string? Type = null);
