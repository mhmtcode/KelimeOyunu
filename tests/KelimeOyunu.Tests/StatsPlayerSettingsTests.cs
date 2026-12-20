using System.Net;
using System.Net.Http.Json;
using KelimeOyunu.Admin;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Tests;

public class StatsUnitTests
{
    [Fact]
    public void Difficulty_score_weights()
    {
        Assert.Equal(0, AdminStatsApi.DifficultyScore(0, 0, 0));
        Assert.Equal(100, AdminStatsApi.DifficultyScore(1, 60, 3));
        Assert.Equal(50, AdminStatsApi.DifficultyScore(1, 0, 0));        // ipucu %50
        Assert.Equal(15, AdminStatsApi.DifficultyScore(0, 30, 0));       // süre %30
        Assert.Equal(100, AdminStatsApi.DifficultyScore(1, 600, 30));    // üst sınır
    }

    [Fact]
    public void Level_mix_setting_is_validated()
    {
        var def = GameSettings.Find("level.mix")!;
        Assert.Null(GameSettings.Validate(def, def.Default));
        Assert.NotNull(GameSettings.Validate(def, "10:A1=90; *:B2=100"));   // toplam 100 değil
        Assert.NotNull(GameSettings.Validate(def, "10:C1=100; *:B2=100"));  // geçersiz seviye
        Assert.NotNull(GameSettings.Validate(GameSettings.Find("hint.letterCost")!, "-5"));
    }
}

[Collection("app")]
public class StatsApiTests(TestApp app)
{
    [Fact]
    public async Task Overview_counts_active_players_and_completion_rate()
    {
        var (_, p1, _) = await app.PlayerAsync();
        var (_, p2, _) = await app.PlayerAsync();
        var c = await app.AdminAsync();
        var before = (await (await c.GetAsync("/api/admin/stats/overview?from=2001-02-01&to=2001-02-01")).ReadJson()).GetProperty("current");   // (sonuçlar 5 dk önbellekte: farklı gün)
        Assert.Equal(0, before.GetProperty("sessions").GetInt32());

        // 2001-01-01 (Almanya saati) için 3 oturum: 2 bitmiş, 1 yarım
        var day = new DateTime(2001, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        await app.WithDbAsync(async db =>
        {
            db.LevelSessions.AddRange(
                new LevelSession { Id = Guid.NewGuid().ToString(), PlayerId = p1, LevelNo = 1, StartedAt = day, CompletedAt = day.AddMinutes(1), DurationSec = 60, WordsTotal = 3, WordsFound = 3, HintsUsed = 1 },
                new LevelSession { Id = Guid.NewGuid().ToString(), PlayerId = p1, LevelNo = 2, StartedAt = day.AddHours(1), CompletedAt = day.AddHours(1).AddMinutes(2), DurationSec = 120, WordsTotal = 3, WordsFound = 3 },
                new LevelSession { Id = Guid.NewGuid().ToString(), PlayerId = p2, LevelNo = 1, StartedAt = day.AddHours(2), WordsTotal = 3, WordsFound = 1 });
            await db.SaveChangesAsync();
        });
        var o = (await (await c.GetAsync("/api/admin/stats/overview?from=2001-01-01&to=2001-01-01")).ReadJson()).GetProperty("current");
        Assert.Equal(2, o.GetProperty("activePlayers").GetInt32());
        Assert.Equal(3, o.GetProperty("sessions").GetInt32());
        Assert.Equal(66.7, o.GetProperty("completionRate").GetDouble());
        Assert.Equal(1, o.GetProperty("abandoned").GetInt32());
        Assert.Equal(90, o.GetProperty("avgDuration").GetDouble());
        Assert.Equal(14.3, o.GetProperty("hintRate").GetDouble());   // 1 ipucu / 7 kelime
    }
}

[Collection("app")]
public class PlayerAdminTests(TestApp app)
{
    [Fact]
    public async Task Banned_player_gets_403_and_unban_restores()
    {
        var (player, id, _) = await app.PlayerAsync();
        var c = await app.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync($"/api/admin/players/{id}/ban", null)).StatusCode);
        var r = await player.GetAsync("/api/players/me");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("askıya", (await r.ReadJson()).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await player.GetAsync("/api/levels/1")).StatusCode);
        await c.PostAsync($"/api/admin/players/{id}/unban", null);
        Assert.Equal(HttpStatusCode.OK, (await player.GetAsync("/api/players/me")).StatusCode);
    }

    [Fact]
    public async Task Revoking_tokens_signs_the_player_out()
    {
        var (player, id, _) = await app.PlayerAsync();
        var c = await app.AdminAsync();
        await c.PostAsync($"/api/admin/players/{id}/revoke-tokens", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await player.GetAsync("/api/players/me")).StatusCode);
    }

    [Fact]
    public async Task Recovery_code_is_never_listed_in_player_detail()
    {
        var (_, id, _) = await app.PlayerAsync();
        var c = await app.AdminAsync();
        var code = (await (await c.PostAsync($"/api/admin/players/{id}/recovery", null)).ReadJson()).GetProperty("recoveryCode").GetString()!;
        Assert.StartsWith("KELI-", code);
        var detail = await (await c.GetAsync($"/api/admin/players/{id}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(code, detail);
        Assert.DoesNotContain("recoveryHash", detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Delete_requires_confirmation_and_keeps_stats_anonymously()
    {
        var (player, id, _) = await app.PlayerAsync();
        var level = await (await player.GetAsync("/api/levels/1")).ReadJson();
        var session = level.GetProperty("sessionId").GetString();
        var c = await app.AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.DeleteAsync($"/api/admin/players/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.DeleteAsync($"/api/admin/players/{id}?confirm=SIL")).StatusCode);
        Assert.False(app.WithDb(db => db.Players.Any(p => p.Id == id)));
        var anon = app.WithDb(db => db.LevelSessions.AsNoTracking().Where(s => s.Id == session).Select(s => s.PlayerId).Single());
        Assert.Equal(PlayerStatus.System, app.WithDb(db => db.Players.Single(p => p.Id == anon).Status));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/admin/players/{anon}")).StatusCode);   // anonim hesap listelenmez
        Assert.Equal(HttpStatusCode.Unauthorized, (await player.GetAsync("/api/players/me")).StatusCode);
    }

    [Fact]
    public async Task Score_adjustment_needs_a_reason_and_is_audited()
    {
        var (_, id, _) = await app.PlayerAsync();
        var c = await app.AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/api/admin/players/{id}/adjust", new { score = 50 })).StatusCode);
        var r = await (await c.PostAsJsonAsync($"/api/admin/players/{id}/adjust", new { score = 50, coins = -1000, reason = "test düzeltmesi" })).ReadJson();
        Assert.Equal((50, 0), (r.GetProperty("score").GetInt32(), r.GetProperty("coins").GetInt32()));
        Assert.True(app.WithDb(db => db.AdminAudits.Any(a => a.Action == "player.adjust" && a.EntityId == id.ToString() && a.After!.Contains("test düzeltmesi"))));
    }
}

[Collection("app")]
public class SettingsTests(TestApp app)
{
    [Fact]
    public async Task Hint_price_change_reaches_the_game_and_old_price_is_refused()
    {
        var c = await app.AdminAsync();
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/api/admin/settings/hint.meaningCost", new { value = "15" })).StatusCode);
            var cfg = await (await app.Anonymous().GetAsync("/api/config")).ReadJson();
            Assert.Equal(15, cfg.GetProperty("hintMeaningCost").GetInt32());

            var (player, _, _) = await app.PlayerAsync();
            var session = (await (await player.GetAsync("/api/levels/1")).ReadJson()).GetProperty("sessionId").GetString();
            Assert.Equal(HttpStatusCode.BadRequest, (await player.PostAsJsonAsync("/api/players/me/spend", new { amount = 10, sessionId = session })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await player.PostAsJsonAsync("/api/players/me/spend", new { amount = 15, sessionId = session })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/admin/settings/level.mix", new { value = "10:A1=50" })).StatusCode);
        }
        finally { await c.PutAsJsonAsync("/api/admin/settings/hint.meaningCost", new { value = "" }); }
    }

    [Fact]
    public async Task Word_count_setting_changes_new_levels()
    {
        var c = await app.AdminAsync();
        try
        {
            await c.PutAsJsonAsync("/api/admin/settings/level.wordCount", new { value = "*:2" });   // 1. bölümde varsayılan 3; harf sınırı (12 + bölüm) yüzünden 4 sığmayabilir
            var (player, _, _) = await app.PlayerAsync();
            var level = await (await player.GetAsync("/api/levels/1")).ReadJson();
            Assert.Equal(2, level.GetProperty("words").GetArrayLength());
        }
        finally { await c.PutAsJsonAsync("/api/admin/settings/level.wordCount", new { value = "" }); }
    }
}
