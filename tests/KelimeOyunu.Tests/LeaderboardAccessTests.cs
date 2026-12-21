using System.Net;
using System.Net.Http.Json;

namespace KelimeOyunu.Tests;

/// <summary>KEL-74: skor tablosu sadece giriş yapmış oyunculara açık.</summary>
[Collection("app")]
public class LeaderboardAccessTests(TestApp app)
{
    [Theory]
    [InlineData("/api/leaderboard")]
    [InlineData("/api/leaderboard?period=week&take=3")]
    [InlineData("/api/leaderboard/me")]
    public async Task Anonymous_gets_401_and_no_names(string url)
    {
        var name = "Sichtbar" + Random.Shared.Next(100000, 999999);
        await app.PlayerAsync(name);
        var r = await app.Anonymous().GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.DoesNotContain(name, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Invalid_token_gets_401()
    {
        var c = app.Anonymous();
        c.DefaultRequestHeaders.Authorization = new("Bearer", "not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/leaderboard")).StatusCode);
    }

    [Fact]
    public async Task Signed_in_player_still_sees_the_board_and_is_not_cached()
    {
        var (c, _, _) = await app.PlayerAsync("Liste" + Random.Shared.Next(100000, 999999));
        var r = await c.GetAsync("/api/leaderboard?take=100");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("no-store", r.Headers.CacheControl!.ToString());
        Assert.IsType<System.Text.Json.JsonElement>(await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>());
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/leaderboard/me")).StatusCode);
    }

    [Fact]
    public async Task Login_screen_has_no_player_names_or_board_box()
    {
        var name = "Startseite" + Random.Shared.Next(100000, 999999);
        await app.PlayerAsync(name);
        var html = await app.Anonymous().GetStringAsync("/");
        Assert.DoesNotContain(name, html);
        Assert.DoesNotContain("id=\"leaderboard\"", html);
        Assert.Contains("Skor tablosunu görmek için oyuna gir", html);
        var js = await app.Anonymous().GetStringAsync("/js/game.js");
        Assert.DoesNotContain("take=3", js);
    }
}
