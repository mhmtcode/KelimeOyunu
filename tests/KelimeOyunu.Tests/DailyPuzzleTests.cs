using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-86: günün bulmacası.</summary>
[Collection("app")]
public class DailyPuzzleTests(TestApp app)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    private static async Task<JsonElement> Start(HttpClient c) => await Json(await c.PostAsync("/api/daily-puzzle/start", null));
    private static List<int> Ids(JsonElement dto) => dto.GetProperty("words").EnumerateArray().Select(w => w.GetProperty("id").GetInt32()).ToList();

    /// <summary>Oyuncu bulmacaya bir dakika önce başlamış gibi yapar.</summary>
    private Task Earlier(int id) => app.WithDbAsync(db => db.DailyPuzzleResults.Where(r => r.PlayerId == id)
        .ExecuteUpdateAsync(u => u.SetProperty(r => r.StartedAt, DateTime.UtcNow.AddMinutes(-1))));

    private static Task<HttpResponseMessage> Complete(HttpClient c, JsonElement dto, int ms, int hinted = 0, int skip = 0) =>
        c.PostAsJsonAsync("/api/daily-puzzle/complete", new
        {
            date = dto.GetProperty("date").GetString(), durationMs = ms,
            results = Ids(dto).Skip(skip).Select((id, i) => new { wordId = id, hinted = i < hinted, seconds = 3 }),
        });

    [Fact]
    public async Task Everyone_gets_the_same_five_nouns()
    {
        var (a, _, _) = await app.PlayerAsync();
        var (b, _, _) = await app.PlayerAsync();
        var both = await Task.WhenAll(Start(a), Start(b));
        Assert.Equal(Ids(both[0]), Ids(both[1]));
        var words = both[0].GetProperty("words").EnumerateArray().ToList();
        Assert.Equal(5, words.Count);
        Assert.All(words, w => Assert.Contains(w.GetProperty("article").GetString(), ArticleQuizService.Articles));
        Assert.All(words, w => Assert.Contains(w.GetProperty("cefr").GetString(), new[] { "A1", "A2", "B1" }));
        Assert.Equal(words.Sum(w => w.GetProperty("letters").GetArrayLength()), both[0].GetProperty("tiles").GetArrayLength());
    }

    [Fact]
    public async Task Words_change_every_day_and_do_not_repeat_soon()
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KelimeOyunu.Data.GameDbContext>();
        var cache = scope.ServiceProvider.GetRequiredService<WordCache>();
        var day = new DateOnly(2030, 1, 1);
        var seen = new HashSet<int>();
        for (var i = 0; i < 30; i++)
        {
            var words = await DailyPuzzles.WordsAsync(db, cache, day.AddDays(i));
            Assert.Equal(5, words.Count);
            Assert.InRange(words.Sum(w => w.German.Length), 15, 26);
            Assert.All(words, w => Assert.True(seen.Add(w.Id), $"{w.German} tekrar geldi"));
        }
        Assert.Equal(1, DailyPuzzles.NumberOf(DailyPuzzles.FirstDay));
        Assert.Equal(11, DailyPuzzles.NumberOf(DailyPuzzles.FirstDay.AddDays(10)));
    }

    [Fact]
    public async Task One_attempt_rewards_once_and_counts_for_the_streak()
    {
        var (c, id, _) = await app.PlayerAsync();
        var dto = await Start(c);
        Assert.Equal(HttpStatusCode.BadRequest, (await Complete(c, dto, 20_000)).StatusCode);    // başlayalı 20 sn olmadı
        await Earlier(id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Complete(c, dto, 200)).StatusCode);       // imkânsız hız
        Assert.Equal(HttpStatusCode.BadRequest, (await Complete(c, dto, 40_000, skip: 1)).StatusCode);   // eksik kelime
        var before = app.WithDb(db => db.Players.Single(p => p.Id == id));

        var r = await Json(await Complete(c, dto, 40_000, hinted: 1));
        Assert.Equal(4, r.GetProperty("result").GetProperty("unaided").GetInt32());
        Assert.Equal(1, r.GetProperty("daily").GetProperty("streak").GetInt32());
        await Json(await Complete(c, dto, 10_000));   // aynı sonuç yeniden gelirse ilk kayıt kalır, ödül yok
        var after = app.WithDb(db => db.Players.Single(p => p.Id == id));
        Assert.Equal(before.Score + 4 * 50, after.Score);
        Assert.Equal(before.Coins + 25, after.Coins);
        Assert.Equal(5, app.WithDb(db => db.LearnedWords.Count(l => l.PlayerId == id)));

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync("/api/daily-puzzle/start", null)).StatusCode);
        var status = await c.GetFromJsonAsync<JsonElement>("/api/daily-puzzle");
        Assert.Equal("done", status.GetProperty("state").GetString());
        Assert.Equal(40_000, status.GetProperty("result").GetProperty("durationMs").GetInt32());
        Assert.Equal(before.UnlockedLevel, after.UnlockedLevel);
    }

    [Fact]
    public async Task A_bought_hint_cannot_be_hidden()
    {
        var (c, id, _) = await app.PlayerAsync();
        var dto = await Start(c);
        await Earlier(id);
        (await c.PostAsJsonAsync("/api/players/me/spend", new { amount = 25, sessionId = "puzzle" })).EnsureSuccessStatusCode();
        var r = await Json(await Complete(c, dto, 30_000, hinted: 0));
        Assert.Equal(4, r.GetProperty("result").GetProperty("unaided").GetInt32());
    }

    [Fact]
    public async Task Ranking_orders_by_unaided_then_time_and_hides_guests()
    {
        var names = new List<string>();
        foreach (var (ms, hinted) in new[] { (9_000, 1), (8_000, 0), (7_000, 0) })
        {
            var (c, id, _) = await app.PlayerAsync();
            var dto = await Start(c);
            await Earlier(id);
            await Json(await Complete(c, dto, ms, hinted));
            names.Add(app.WithDb(db => db.Players.Single(p => p.Id == id).Name));
        }
        var guest = app.Anonymous();
        var g = await Json(await guest.PostAsync("/api/players/guest", null));
        guest.DefaultRequestHeaders.Authorization = new("Bearer", g.GetProperty("token").GetString());
        var gdto = await Start(guest);
        await Earlier(g.GetProperty("player").GetProperty("id").GetInt32());
        await Json(await Complete(guest, gdto, 6_000));

        var rows = (await guest.GetFromJsonAsync<JsonElement>("/api/daily-puzzle/ranking")).EnumerateArray().Select(r => r.GetProperty("name").GetString()!).ToList();
        Assert.Equal([names[2], names[1], names[0]], rows.Where(names.Contains));
        Assert.DoesNotContain(g.GetProperty("player").GetProperty("name").GetString(), rows);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().GetAsync("/api/daily-puzzle/ranking")).StatusCode);

        await guest.PostAsync("/api/daily-puzzle/share", null);
        var admin = await app.AdminAsync();
        var stats = await admin.GetFromJsonAsync<JsonElement>("/api/admin/stats/puzzle");
        Assert.True(stats[0].GetProperty("shared").GetInt32() >= 1);
        Assert.True(stats[0].GetProperty("finished").GetInt32() >= 4);
    }

    [Fact]
    public async Task A_guest_who_only_solved_the_puzzle_is_not_deleted()
    {
        var guest = app.Anonymous();
        var g = await Json(await guest.PostAsync("/api/players/guest", null));
        guest.DefaultRequestHeaders.Authorization = new("Bearer", g.GetProperty("token").GetString());
        var id = g.GetProperty("player").GetProperty("id").GetInt32();
        var dto = await Start(guest);
        await Earlier(id);
        await Json(await Complete(guest, dto, 50_000));
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.CreatedAt, DateTime.UtcNow.AddDays(-40))));
        await app.WithDbAsync(db => Guests.PurgeAsync(db));
        Assert.True(app.WithDb(db => db.Players.Any(p => p.Id == id)));
    }

    [Fact]
    public async Task Shared_link_opens_the_game_with_its_own_preview()
    {
        var html = await app.Anonymous().GetStringAsync("/gunluk");
        Assert.Contains("id=\"btn-guest\"", html);
        Assert.Contains("og:title\" content=\"Wordfinde – Günün bulmacası", WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("Wordfinde – Günün bulmacası", WebUtility.HtmlDecode(await app.Anonymous().GetStringAsync("/")));
    }
}
