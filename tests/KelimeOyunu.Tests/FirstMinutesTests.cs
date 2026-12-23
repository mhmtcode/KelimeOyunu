using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-75 geri bildirim, KEL-77 tekrar gönderilen sonuç, KEL-78 misafir oyuncu, KEL-79 anlam ve hatırlama bonusu.</summary>
[Collection("app")]
public class FirstMinutesTests(TestApp app)
{
    async Task<(HttpClient Client, JsonElement Player)> GuestAsync()
    {
        var c = app.Anonymous();
        var j = await (await c.PostAsync("/api/players/guest", null)).EnsureSuccessStatusCode().ReadJson();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", j.GetProperty("token").GetString());
        return (c, j.GetProperty("player"));
    }

    static string Unique(string s) => s + Random.Shared.Next(100000, 999999);

    static object Result(JsonElement level, bool hinted = false) => new
    {
        sessionId = level.GetProperty("sessionId").GetString(), hintsUsed = 0, seconds = 3,
        results = level.GetProperty("words").EnumerateArray()
            .Select((w, i) => new { wordId = w.GetProperty("id").GetInt32(), hinted, seconds = 1, solvedAtMs = 500 + i * 500 }).ToArray(),
    };

    // ---- KEL-78 ----
    [Fact]
    public async Task Guest_plays_immediately_and_is_not_on_the_leaderboard_until_named()
    {
        var (c, player) = await GuestAsync();
        var guestName = player.GetProperty("name").GetString()!;
        Assert.Matches(@"^Oyuncu\d{4,}$", guestName);
        Assert.True(player.GetProperty("isGuest").GetBoolean());

        var level = await c.GetFromJsonAsync<JsonElement>("/api/levels/1");
        (await c.PostAsJsonAsync("/api/levels/1/complete", Result(level))).EnsureSuccessStatusCode();
        Assert.DoesNotContain(guestName, await c.GetStringAsync("/api/leaderboard?take=100"));

        var name = Unique("Ayla");
        var named = await (await c.PutAsJsonAsync("/api/players/me/name", new { name })).EnsureSuccessStatusCode().ReadJson();
        Assert.False(named.GetProperty("isGuest").GetBoolean());
        Assert.Contains(name, await c.GetStringAsync("/api/leaderboard?take=100"));
    }

    [Fact]
    public async Task Taken_name_returns_free_suggestions()
    {
        var name = Unique("Ahmet");
        await app.PlayerAsync(name);
        var (c, _) = await GuestAsync();
        foreach (var r in new[] { await c.PutAsJsonAsync("/api/players/me/name", new { name }), await app.Anonymous().PostAsJsonAsync("/api/players", new { name }) })
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            var j = await r.ReadJson();
            Assert.Contains("kullanılıyor", j.GetProperty("error").GetString());
            var list = j.GetProperty("suggestions").EnumerateArray().Select(x => x.GetString()!).ToList();
            Assert.Equal(3, list.Count);
            Assert.All(list, s => { Assert.StartsWith("Ahmet", s); Assert.Null(Auth.ValidateName(s, out _)); });
        }
    }

    [Fact]
    public async Task Only_old_guests_without_a_finished_level_are_purged()
    {
        var (_, idle) = await GuestAsync();
        var (_, fresh) = await GuestAsync();
        var (c, active) = await GuestAsync();
        (await c.PostAsJsonAsync("/api/levels/1/complete", Result(await c.GetFromJsonAsync<JsonElement>("/api/levels/1")))).EnsureSuccessStatusCode();
        var (_, namedId, _) = await app.PlayerAsync();
        int Id(JsonElement p) => p.GetProperty("id").GetInt32();
        await app.WithDbAsync(async db =>
        {
            var old = new[] { Id(idle), Id(active), namedId };
            await db.Players.Where(p => old.Contains(p.Id)).ExecuteUpdateAsync(u => u.SetProperty(p => p.CreatedAt, DateTime.UtcNow.AddDays(-31)));
            await Guests.PurgeAsync(db);
        });
        bool Exists(int id) => app.WithDb(db => db.Players.Any(p => p.Id == id));
        Assert.False(Exists(Id(idle)));
        Assert.True(Exists(Id(fresh)));
        Assert.True(Exists(Id(active)));
        Assert.True(Exists(namedId));
    }

    // ---- KEL-77 ----
    [Fact]
    public async Task Same_result_sent_again_is_counted_once_and_returns_the_saved_stars()
    {
        var (c, _) = await GuestAsync();
        var body = Result(await c.GetFromJsonAsync<JsonElement>("/api/levels/1"));
        var both = await Task.WhenAll(c.PostAsJsonAsync("/api/levels/1/complete", body), c.PostAsJsonAsync("/api/levels/1/complete", body));
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.Conflict);
        var score = (await both.First(r => r.IsSuccessStatusCode).ReadJson()).GetProperty("score").GetInt32();

        var again = await c.PostAsJsonAsync("/api/levels/1/complete", body);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var j = await again.ReadJson();
        Assert.True(j.GetProperty("saved").GetBoolean());
        Assert.Equal(3, j.GetProperty("stars").GetInt32());
        Assert.Equal(score, j.GetProperty("score").GetInt32());
        Assert.Equal(score, (await c.GetFromJsonAsync<JsonElement>("/api/players/me")).GetProperty("score").GetInt32());
    }

    // ---- KEL-79 ----
    [Fact]
    public async Task New_words_show_their_meaning_and_review_words_give_a_recall_bonus()
    {
        var (c, player) = await GuestAsync();
        var first = await c.GetFromJsonAsync<JsonElement>("/api/levels/1");
        Assert.All(first.GetProperty("words").EnumerateArray(), w => Assert.True(w.GetProperty("showMeaning").GetBoolean()));
        var saved = await (await c.PostAsJsonAsync("/api/levels/1/complete", Result(first, hinted: true))).EnsureSuccessStatusCode().ReadJson();
        Assert.Equal(0, saved.GetProperty("recallBonus").GetInt32());

        // Zorlanılan kelimeler hemen tekrar gelir: anlamı gizli, ipucusuz bulununca bonus
        foreach (var (hinted, perWord) in new[] { (false, 20), (true, 0) })
        {
            await app.WithDbAsync(db => db.LearnedWords.Where(l => l.PlayerId == player.GetProperty("id").GetInt32())
                .ExecuteUpdateAsync(u => u.SetProperty(l => l.Box, 0).SetProperty(l => l.NextReview, DateTime.UtcNow.AddMinutes(-1))));
            var level = await c.GetFromJsonAsync<JsonElement>("/api/levels/2");
            var words = level.GetProperty("words").EnumerateArray().ToList();
            var reviews = words.Count(w => w.GetProperty("isReview").GetBoolean());
            Assert.True(reviews > 0);
            Assert.All(words, w => Assert.Equal(!w.GetProperty("isReview").GetBoolean(), w.GetProperty("showMeaning").GetBoolean()));
            var r = await (await c.PostAsJsonAsync("/api/levels/2/complete", Result(level, hinted))).EnsureSuccessStatusCode().ReadJson();
            Assert.Equal(reviews * perWord, r.GetProperty("recallBonus").GetInt32());
        }
    }

    [Fact]
    public async Task Meaning_setting_can_be_changed_and_is_validated()
    {
        var def = GameSettings.Find("hint.showNewMeaning")!;
        Assert.Null(GameSettings.Validate(def, "all"));
        Assert.NotNull(GameSettings.Validate(def, "bazen"));
        var admin = await app.AdminAsync();
        var settings = app.Services.GetRequiredService<GameSettings>();
        bool Shown(int level) => settings.ShowsMeaning(level, isNew: true);
        Assert.True(Shown(150));
        Assert.False(Shown(151));
        try
        {
            (await admin.PutAsJsonAsync("/api/admin/settings/hint.showNewMeaning", new { value = "all" })).EnsureSuccessStatusCode();
            Assert.True(Shown(220));
            (await admin.PutAsJsonAsync("/api/admin/settings/hint.showNewMeaning", new { value = "off" })).EnsureSuccessStatusCode();
            Assert.True(Shown(3));
            Assert.False(Shown(4));
        }
        finally { await admin.PutAsJsonAsync("/api/admin/settings/hint.showNewMeaning", new { value = "" }); }
    }

    // ---- KEL-75 ----
    [Fact]
    public async Task Feedback_is_stored_with_context_and_gets_a_code()
    {
        var (c, id, _) = await app.PlayerAsync();
        var r = await c.PostAsJsonAsync("/api/feedback", new { text = "  <b>die Tisch</b> yanlış,\r\nder olmalı  ", screen = "game", platform = "ios" });
        var code = (await r.EnsureSuccessStatusCode().ReadJson()).GetProperty("code").GetString();
        var f = app.WithDb(db => db.Feedbacks.Single(x => x.PlayerId == id));
        Assert.Equal($"MSJ-{f.Id}", code);
        Assert.Equal("<b>die Tisch</b> yanlış,\nder olmalı", f.Text);
        Assert.Equal(("game", "ios", 1, FeedbackStatus.New), (f.Screen, f.Platform, f.LevelNo, f.Status));
        Assert.NotEmpty(f.AppVersion);
    }

    [Fact]
    public async Task Feedback_needs_a_session_a_sane_length_and_respects_the_daily_limit()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().PostAsJsonAsync("/api/feedback", new { text = "merhaba" })).StatusCode);
        var (c, _) = await GuestAsync();   // misafir de yazabilir
        foreach (var bad in new[] { null, "    ", "kısa", new string('a', 1001) })
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/feedback", new { text = bad })).StatusCode);
        for (var i = 0; i < FeedbackApi.PerDay; i++)
            (await c.PostAsJsonAsync("/api/feedback", new { text = $"mesaj {i}", screen = "uydurma" })).EnsureSuccessStatusCode();
        var over = await c.PostAsJsonAsync("/api/feedback", new { text = "bir tane daha" });
        Assert.Equal(HttpStatusCode.TooManyRequests, over.StatusCode);
        Assert.Contains("Yarın", (await over.ReadJson()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Feedback_is_deleted_with_the_player_and_after_a_year()
    {
        var (c, id, _) = await app.PlayerAsync();
        (await c.PostAsJsonAsync("/api/feedback", new { text = "eski mesaj" })).EnsureSuccessStatusCode();
        (await c.PostAsJsonAsync("/api/feedback", new { text = "yeni mesaj" })).EnsureSuccessStatusCode();
        await app.WithDbAsync(async db =>
        {
            await db.Feedbacks.Where(f => f.PlayerId == id && f.Text == "eski mesaj").ExecuteUpdateAsync(u => u.SetProperty(f => f.CreatedAt, DateTime.UtcNow.AddDays(-366)));
            await FeedbackApi.PurgeAsync(db);
            Assert.Equal("yeni mesaj", (await db.Feedbacks.AsNoTracking().SingleAsync(f => f.PlayerId == id)).Text);
            await Admin.AdminPlayersApi.DeletePlayerAsync(db, await db.Players.SingleAsync(p => p.Id == id));
            await db.SaveChangesAsync();
            Assert.False(await db.Feedbacks.AnyAsync(f => f.PlayerId == id));
        });
    }

    [Fact]
    public async Task Datenschutz_explains_feedback_and_guest_accounts()
    {
        var html = await app.Anonymous().GetStringAsync("/datenschutz");
        Assert.Contains("6. Feedback", html);
        Assert.Contains("Anthropic", html);
        Assert.Contains("nach 12 Monaten", html);
        Assert.Contains("Gastkonten", html);
    }
}
