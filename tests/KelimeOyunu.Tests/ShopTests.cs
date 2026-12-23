using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-84: dükkân, seri koruma, yıldız kuralı ve yıldız sandıkları.</summary>
[Collection("app")]
public class ShopTests(TestApp app)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    private static Task<HttpResponseMessage> Buy(HttpClient c, string id) => c.PostAsJsonAsync("/api/players/me/shop/buy", new { itemId = id });
    private static Task<HttpResponseMessage> Use(HttpClient c, string? id, string? type = null) => c.PostAsJsonAsync("/api/players/me/shop/use", new { itemId = id, type });
    private Player Load(int id) => app.WithDb(db => db.Players.AsNoTracking().Single(p => p.Id == id));

    private async Task<(HttpClient C, int Id)> PlayerWith(int coins)
    {
        var (c, id, _) = await app.PlayerAsync();
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.Coins, coins)));
        return (c, id);
    }

    [Fact]
    public async Task Buying_takes_the_coins_once_and_wears_the_item()
    {
        var (c, id) = await PlayerWith(1000);
        var p = await Json(await Buy(c, "tiles-wood"));
        Assert.Equal(400, p.GetProperty("coins").GetInt32());
        Assert.Equal("tiles-wood", p.GetProperty("tileSkin").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Buy(c, "tiles-wood")).StatusCode);    // zaten sahip
        Assert.Equal(HttpStatusCode.BadRequest, (await Buy(c, "tiles-neon")).StatusCode);    // altın yetmez
        Assert.Equal(HttpStatusCode.BadRequest, (await Buy(c, "chest-1")).StatusCode);       // sandık satılmaz
        Assert.Equal(400, Load(id).Coins);
        Assert.Equal(1, app.WithDb(db => db.PlayerItems.Count(i => i.PlayerId == id)));

        Assert.Equal(HttpStatusCode.BadRequest, (await Use(c, "tiles-neon")).StatusCode);
        await Json(await Use(c, null, "tiles"));
        Assert.Null(Load(id).TileSkin);
        await Json(await Use(c, "tiles-wood"));
        Assert.Equal("tiles-wood", Load(id).TileSkin);
        Assert.True(Shop.Items.Length >= 8);
    }

    [Fact]
    public async Task Leaderboard_shows_the_chosen_avatar_at_once()
    {
        var (c, id) = await PlayerWith(1000);
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.Score, 5_000_000).SetProperty(p => p.IsGuest, false)));
        var name = Load(id).Name;
        async Task<string?> Icon() => (await c.GetFromJsonAsync<JsonElement>("/api/leaderboard?take=100")).EnumerateArray()
            .Where(r => r.GetProperty("name").GetString() == name).Select(r => r.GetProperty("avatar").GetString()).FirstOrDefault();
        await Icon();   // liste önbelleğe girer
        await Json(await Buy(c, "avatar-wolf"));
        Assert.Equal("🐺", await Icon());
        await Json(await Use(c, null, "avatar"));
        Assert.Null(await Icon());
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.Score, 0)));
    }

    [Fact]
    public async Task Parallel_purchases_never_overspend()
    {
        var (c, id) = await PlayerWith(700);
        await Task.WhenAll(new[] { "avatar-fox", "avatar-bear", "avatar-owl", "bg-sea", "bg-forest" }.Select(i => Buy(c, i)));
        var p = Load(id);
        Assert.InRange(p.Coins, 0, 400);
        Assert.Equal(700 - p.Coins, app.WithDb(db => db.PlayerItems.Where(i => i.PlayerId == id).Sum(i => i.Price)));
    }

    [Fact]
    public async Task Shield_is_limited_and_saves_the_streak()
    {
        var (c, id) = await PlayerWith(5000);
        await Json(await Buy(c, "shield"));
        await Json(await Buy(c, "shield"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Buy(c, "shield")).StatusCode);
        Assert.Equal(5000 - 2 * 400, Load(id).Coins);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KelimeOyunu.Data.GameDbContext>();
        var daily = scope.ServiceProvider.GetRequiredService<DailyGoals>();
        var p = db.Players.Single(x => x.Id == id);
        var today = daily.Today();
        (p.StreakDays, p.LastStreakDate) = (5, today.AddDays(-2));   // dün oynamadı
        Assert.Equal(5, DailyGoals.EffectiveStreak(p, today));
        var o = await daily.OnLevelCompletedAsync(db, p, 3);
        Assert.Equal((6, 1, 1), (o.Streak, o.ShieldsUsed, o.Shields));

        (p.StreakDays, p.LastStreakDate) = (6, today.AddDays(-4));   // 3 gün atladı, 1 koruma yetmez
        Assert.Equal(0, DailyGoals.EffectiveStreak(p, today));
        o = await daily.OnLevelCompletedAsync(db, p, 3);
        Assert.Equal((1, 0, 1), (o.Streak, o.ShieldsUsed, o.Shields));   // koruma boşa harcanmaz
    }

    [Theory]
    [InlineData(0, 0, 3)]
    [InlineData(0, 2, 3)]
    [InlineData(0, 3, 2)]
    [InlineData(1, 0, 2)]
    [InlineData(4, 9, 1)]
    public async Task Stars_follow_the_new_rule(int hints, int wrong, int stars)
    {
        var (c, _) = await PlayerWith(0);
        var dto = await c.GetFromJsonAsync<JsonElement>("/api/levels/1");
        var results = dto.GetProperty("words").EnumerateArray()
            .Select((w, i) => new { wordId = w.GetProperty("id").GetInt32(), hinted = false, seconds = 1, solvedAtMs = 10 + i, wrongBefore = i == 0 ? wrong : 0 });
        var r = await Json(await c.PostAsJsonAsync("/api/levels/1/complete",
            new { sessionId = dto.GetProperty("sessionId").GetString(), hintsUsed = hints, seconds = 5, results }));
        Assert.Equal(stars, r.GetProperty("stars").GetInt32());
        Assert.Equal(wrong, r.GetProperty("wrongTries").GetInt32());
    }

    [Fact]
    public async Task Star_chest_opens_once_when_enough_stars_are_collected()
    {
        var (c, id) = await PlayerWith(0);
        async Task Levels(int from, int to) => await app.WithDbAsync(async db =>
        {
            for (var l = from; l <= to; l++) db.LevelResults.Add(new LevelResult { PlayerId = id, LevelNo = l, Stars = 3 });
            await db.SaveChangesAsync();
        });
        await Levels(1, 7);   // 21 yıldız, 24 gerekli
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/players/me/worlds/1/chest", null)).StatusCode);
        await Levels(8, 8);
        Assert.Equal(200, (await Json(await c.PostAsync("/api/players/me/worlds/1/chest", null))).GetProperty("coins").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/players/me/worlds/1/chest", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/players/me/worlds/99/chest", null)).StatusCode);
        Assert.Equal(200, Load(id).Coins);
        var chests = (await c.GetFromJsonAsync<JsonElement>("/api/players/me/worlds")).GetProperty("worlds");
        Assert.Equal(Worlds.All.Length, chests.GetArrayLength());
        Assert.True(chests[0].GetProperty("opened").GetBoolean());
        Assert.False(chests[1].GetProperty("opened").GetBoolean());
    }

    [Fact]
    public async Task Prices_come_from_the_panel_and_sales_are_shown_there()
    {
        var admin = await app.AdminAsync();
        await Json(await admin.GetAsync("/api/admin/stats/shop"));
        var settings = app.Services.GetRequiredService<GameSettings>();
        var (c, id) = await PlayerWith(50);
        try
        {
            await app.WithDbAsync(db => settings.SetAsync(db, "shop.avatar-fox", "50"));
            await Json(await Buy(c, "avatar-fox"));
        }
        finally { await app.WithDbAsync(db => settings.SetAsync(db, "shop.avatar-fox", null)); }
        Assert.Equal(0, Load(id).Coins);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().GetAsync("/api/players/me/shop")).StatusCode);
    }
}
