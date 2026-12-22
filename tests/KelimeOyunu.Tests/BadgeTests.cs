using System.Net;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-87: rozetler.</summary>
[Collection("app")]
public class BadgeTests(TestApp app)
{
    private static async Task<JsonElement> Check(HttpClient c) => await (await c.PostAsync("/api/players/me/badges", null)).EnsureSuccessStatusCode().ReadJson();
    private static string[] Fresh(JsonElement d) => d.GetProperty("fresh").EnumerateArray().Select(x => x.GetString()!).Order().ToArray();
    private static JsonElement One(JsonElement d, string id) => d.GetProperty("badges").EnumerateArray().Single(b => b.GetProperty("id").GetString() == id);

    [Fact]
    public async Task New_player_sees_all_badges_locked()
    {
        var (c, _, _) = await app.PlayerAsync();
        var d = await Check(c);
        Assert.Empty(Fresh(d));
        Assert.True(Badges.All.Length >= 10);
        Assert.Equal(Badges.All.Length, d.GetProperty("badges").GetArrayLength());
        Assert.Equal(Badges.All.Length, Badges.All.Select(b => b.Id).Distinct().Count());
        Assert.All(d.GetProperty("badges").EnumerateArray(), b => Assert.False(b.GetProperty("earned").GetBoolean()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().PostAsync("/api/players/me/badges", null)).StatusCode);
    }

    [Fact]
    public async Task Badges_are_paid_once_and_never_taken_back()
    {
        var (c, id, _) = await app.PlayerAsync();
        var words = (await app.Services.GetRequiredService<WordCache>().GetAsync()).ByCefr["A1"].Take(50).ToList();   // sadece aktif kelimeler
        await app.WithDbAsync(async db =>
        {
            db.LearnedWords.AddRange(words.Select((w, i) => new LearnedWord { PlayerId = id, WordId = w.Id, TimesFound = 1, Box = 3, HardCount = i < 20 ? 1 : 0 }));
            await db.SaveChangesAsync();
        });
        var before = app.WithDb(db => db.Players.Find(id)!.Coins);
        var both = await Task.WhenAll(Check(c), Check(c));   // iki sekme aynı anda
        Assert.Equal(new[] { "badge-mastered-20", "badge-words-50" }, both.SelectMany(Fresh).Order());
        Assert.Equal(before + 50, app.WithDb(db => db.Players.Find(id)!.Coins));
        Assert.Equal(50, One(both[0], "badge-dtz-500").GetProperty("have").GetInt32());

        await app.WithDbAsync(db => db.LearnedWords.Where(l => l.PlayerId == id).ExecuteUpdateAsync(u => u.SetProperty(l => l.Box, 0)));
        var again = await Check(c);
        Assert.Empty(Fresh(again));
        Assert.True(One(again, "badge-mastered-20").GetProperty("earned").GetBoolean());
        Assert.Equal(before + 50, app.WithDb(db => db.Players.Find(id)!.Coins));
    }

    [Fact]
    public async Task Streak_world_article_star_and_puzzle_badges_follow_real_progress()
    {
        var (c, id, _) = await app.PlayerAsync();
        await app.WithDbAsync(async db =>
        {
            await db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.UnlockedLevel, 11).SetProperty(p => p.BestStreak, 7));
            for (var i = 1; i <= 6; i++)   // beşi tam puan, biri değil
                db.ArticleQuizzes.Add(new ArticleQuiz { Id = $"b{id}-{i}", PlayerId = id, LevelNo = i * 5, WordIds = "1,2,3", Correct = i == 6 ? 2 : 3, CompletedAt = DateTime.UtcNow });
            for (var i = 1; i <= 30; i++) db.LevelResults.Add(new LevelResult { PlayerId = id, LevelNo = i, Stars = i == 30 ? 2 : 3 });
            for (var i = 1; i <= 7; i++) db.DailyPuzzleResults.Add(new DailyPuzzleResult { PlayerId = id, Date = new DateOnly(2031, 1, i), StartedAt = DateTime.UtcNow, CompletedAt = i == 7 ? null : DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        var d = await Check(c);
        Assert.Equal(new[] { "badge-article-5", "badge-streak-7", "badge-world-1" }, Fresh(d));
        Assert.Equal((29, 6, 1), (One(d, "badge-perfect-30").GetProperty("have").GetInt32(), One(d, "badge-puzzle-7").GetProperty("have").GetInt32(), One(d, "badge-world-6").GetProperty("have").GetInt32()));
    }
}
