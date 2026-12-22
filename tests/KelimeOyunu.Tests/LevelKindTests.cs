using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Tests;

/// <summary>KEL-82: özel bölümler (dinle ve bul, artikel avı, sınav).</summary>
[Collection("app")]
public class LevelKindTests(TestApp app)
{
    private async Task<(HttpClient C, int Id)> PlayerAt(int level)
    {
        var (c, id, _) = await app.PlayerAsync();
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.UnlockedLevel, level)));
        return (c, id);
    }

    private static async Task<JsonElement> Get(HttpClient c, int level) =>
        await (await c.GetAsync($"/api/levels/{level}")).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    private static List<JsonElement> Words(JsonElement level) => level.GetProperty("words").EnumerateArray().ToList();

    private static async Task<JsonElement> Finish(HttpClient c, int level, JsonElement dto, Func<JsonElement, string?>? article = null, bool muted = false)
    {
        var results = Words(dto).Select((w, i) => new { wordId = w.GetProperty("id").GetInt32(), hinted = false, seconds = 1, solvedAtMs = 10 + i, article = article?.Invoke(w) });
        var r = await c.PostAsJsonAsync($"/api/levels/{level}/complete", new { sessionId = dto.GetProperty("sessionId").GetString(), hintsUsed = 0, seconds = 5, results, muted });
        return await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public void First_twenty_levels_have_all_kinds()
    {
        var kinds = Enumerable.Range(1, 20).Select(l => LevelKinds.Of(l, 4, 7, 10)).ToList();
        Assert.Equal(["normal", "normal", "normal", "listen", "normal", "normal", "article", "listen", "normal", "exam"], kinds.Take(10));
        Assert.All([LevelKinds.Listen, LevelKinds.Article, LevelKinds.Exam], k => Assert.True(kinds.Count(x => x == k) >= 2));
        Assert.All(Enumerable.Range(1, 50), l => Assert.Equal(LevelKinds.Normal, LevelKinds.Of(l, 0, 0, 0)));   // panelden kapatılabilir
    }

    [Fact]
    public async Task Listen_level_hides_meanings_and_rewards_once()
    {
        var (c, _) = await PlayerAt(4);
        var dto = await Get(c, 4);
        Assert.Equal("listen", dto.GetProperty("kind").GetString());
        Assert.All(Words(dto), w => Assert.False(w.GetProperty("showMeaning").GetBoolean()));
        Assert.Equal(10, (await Finish(c, 4, dto)).GetProperty("kindReward").GetInt32());
        Assert.Equal(0, (await Finish(c, 4, await Get(c, 4))).GetProperty("kindReward").GetInt32());   // tekrar oynayınca ödül yok
    }

    [Fact]
    public async Task Reading_a_listen_level_gives_no_recall_bonus()
    {
        var (c, id) = await PlayerAt(75);
        async Task<int> Recall(bool muted)
        {
            var dto = await Get(c, 76);
            await app.WithDbAsync(async db =>
            {
                foreach (var w in Words(dto).Select(w => w.GetProperty("id").GetInt32()))
                    if (await db.LearnedWords.FindAsync(id, w) is null) db.LearnedWords.Add(new LearnedWord { PlayerId = id, WordId = w });
                await db.SaveChangesAsync();
            });
            return (await Finish(c, 76, dto, muted: muted)).GetProperty("recallBonus").GetInt32();
        }
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.UnlockedLevel, 76)));
        Assert.True(await Recall(false) > 0);
        Assert.Equal(0, await Recall(true));
    }

    [Fact]
    public async Task Article_hunt_has_only_nouns_and_doubles_right_answers()
    {
        var (c, id) = await PlayerAt(7);
        for (var i = 0; i < 10; i++)
            Assert.All(Words(await Get(c, 7)), w => Assert.Contains(w.GetProperty("article").GetString(), ArticleQuizService.Articles));

        var dto = await Get(c, 7);
        var plain = Words(dto).ToDictionary(w => w.GetProperty("id").GetInt32(),
            w => w.GetProperty("letters").EnumerateArray().Sum(l => LevelGenerator.PointsFor(l.GetString()!)) * 10);
        var wrongId = Words(dto)[0].GetProperty("id").GetInt32();
        var r = await Finish(c, 7, dto, w =>
        {
            var right = w.GetProperty("article").GetString();
            return w.GetProperty("id").GetInt32() == wrongId ? ArticleQuizService.Articles.First(a => a != right) : right;
        });
        Assert.Equal(plain.Sum(p => p.Key == wrongId ? p.Value : p.Value * 2), r.GetProperty("wordPoints").GetInt32());
        Assert.Equal(0, app.WithDb(db => db.LearnedWords.Single(l => l.PlayerId == id && l.WordId == wrongId).Box));   // yanlış artikel tekrar gelir
    }

    [Fact]
    public async Task Article_answers_are_ignored_outside_the_hunt()
    {
        var (c, _) = await PlayerAt(6);
        var dto = await Get(c, 6);
        var plain = Words(dto).Sum(w => w.GetProperty("letters").EnumerateArray().Sum(l => LevelGenerator.PointsFor(l.GetString()!)) * 10);
        var r = await Finish(c, 6, dto, w => w.GetProperty("article").GetString());
        Assert.Equal(plain, r.GetProperty("wordPoints").GetInt32());
    }

    [Fact]
    public async Task Exam_asks_hard_words_of_the_last_levels_and_opens_a_chest()
    {
        var (c, id) = await PlayerAt(8);
        var seen = new HashSet<int>();
        for (var level = 8; level <= 9; level++)
        {
            var dto = await Get(c, level);
            seen.UnionWith(Words(dto).Select(w => w.GetProperty("id").GetInt32()));
            await Finish(c, level, dto);
        }
        var hard = seen.First();
        await app.WithDbAsync(db => db.LearnedWords.Where(l => l.PlayerId == id && l.WordId == hard).ExecuteUpdateAsync(u => u.SetProperty(l => l.Box, 0)));
        var exam = await Get(c, 10);
        Assert.Equal("exam", exam.GetProperty("kind").GetString());
        var ids = Words(exam).Select(w => w.GetProperty("id").GetInt32()).ToList();
        Assert.Contains(hard, ids);
        Assert.True(ids.Count(seen.Contains) >= ids.Count - 1, "sınav kelimeleri son bölümlerden gelmeli");
        Assert.Equal(60, (await Finish(c, 10, exam)).GetProperty("kindReward").GetInt32());

        var admin = await app.AdminAsync();
        var stats = await admin.GetFromJsonAsync<JsonElement>("/api/admin/stats/kinds");
        Assert.Contains(stats.EnumerateArray(), x => x.GetProperty("kind").GetString() == "exam");
    }
}
