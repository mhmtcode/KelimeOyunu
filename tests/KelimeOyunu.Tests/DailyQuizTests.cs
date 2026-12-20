using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-18 günlük seri / hedef ve KEL-17 artikel bonus turu.</summary>
[Collection("app")]
public class DailyQuizTests(TestApp app)
{
    private DailyGoals Daily => app.Services.GetRequiredService<DailyGoals>();

    [Fact]
    public async Task Streak_grows_on_consecutive_days_and_resets_after_a_gap()
    {
        var (_, id, _) = await app.PlayerAsync();
        var day1 = new DateTime(2030, 3, 10, 9, 0, 0, DateTimeKind.Utc);
        async Task<DailyGoals.Outcome> Play(DateTime at) => await WithPlayer(id, async (db, p) =>
        {
            var o = await Daily.OnLevelCompletedAsync(db, p, 3, at);
            await db.SaveChangesAsync();
            return o;
        });

        var a = await Play(day1);
        Assert.Equal(1, a.Streak); Assert.True(a.StreakUp);
        var b = await Play(day1.AddHours(3));                 // aynı gün: seri değişmez
        Assert.Equal(1, b.Streak); Assert.False(b.StreakUp);
        var c = await Play(day1.AddDays(1));
        Assert.Equal(2, c.Streak); Assert.True(c.StreakUp);
        var d = await Play(day1.AddDays(3));                  // bir gün atlandı
        Assert.Equal(1, d.Streak);
        Assert.Equal(2, d.BestStreak);
    }

    [Fact]
    public async Task Daily_reward_is_given_once_when_goal_is_reached()
    {
        var (_, id, _) = await app.PlayerAsync();
        var at = new DateTime(2030, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        var coins0 = app.WithDb(db => db.Players.Find(id)!.Coins);
        var outcomes = new List<DailyGoals.Outcome>();
        for (var i = 0; i < 4; i++)
            outcomes.Add(await WithPlayer(id, async (db, p) => { var o = await Daily.OnLevelCompletedAsync(db, p, 5, at.AddMinutes(i)); await db.SaveChangesAsync(); return o; }));

        // Varsayılan hedef: 3 bölüm ya da 15 kelime → 3. bölümde 30 + 1 gün × 5 = 35 altın
        Assert.Equal(0, outcomes[1].RewardGranted);
        Assert.Equal(35, outcomes[2].RewardGranted);
        Assert.True(outcomes[2].Claimed);
        Assert.Equal(0, outcomes[3].RewardGranted);
        Assert.Equal(coins0 + 35, app.WithDb(db => db.Players.Find(id)!.Coins));
    }

    [Fact]
    public async Task Daily_goal_is_reached_by_words_alone()
    {
        var (_, id, _) = await app.PlayerAsync();
        var at = new DateTime(2030, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var o = await WithPlayer(id, async (db, p) => { var r = await Daily.OnLevelCompletedAsync(db, p, 15, at); await db.SaveChangesAsync(); return r; });
        Assert.True(o.Reached);
        Assert.Equal(35, o.RewardGranted);
    }

    [Fact]
    public async Task Level_complete_returns_daily_progress_and_daily_endpoint_matches()
    {
        var (c, _, _) = await app.PlayerAsync();
        var lvl = await (await c.GetAsync("/api/levels/1")).ReadJson();
        var words = lvl.GetProperty("words").EnumerateArray().Select(w => w.GetProperty("id").GetInt32()).ToList();
        var r = await c.PostAsJsonAsync("/api/levels/1/complete", new
        {
            sessionId = lvl.GetProperty("sessionId").GetString(), hintsUsed = 0, seconds = 20,
            results = words.Select(w => new { wordId = w, hinted = false, seconds = 5 }),
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await r.ReadJson();
        var daily = j.GetProperty("daily");
        Assert.Equal(1, daily.GetProperty("levels").GetInt32());
        Assert.Equal(words.Count, daily.GetProperty("words").GetInt32());
        Assert.Equal(1, daily.GetProperty("streak").GetInt32());
        Assert.False(j.GetProperty("quiz").GetBoolean());     // 1. bölümde bonus tur yok

        var s = await (await c.GetAsync("/api/players/me/daily")).ReadJson();
        Assert.Equal(1, s.GetProperty("streak").GetInt32());
        Assert.Equal(1, s.GetProperty("levels").GetInt32());
        Assert.False(s.GetProperty("claimed").GetBoolean());
    }

    [Fact]
    public async Task Article_quiz_checks_answers_on_server_and_pays_once()
    {
        var (c, id, _) = await app.PlayerAsync();
        var nouns = await PrepareQuizAsync(id, level: 5);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/players/me/quiz", new { level = 4 })).StatusCode);   // bonus bölüm değil
        var start = await c.PostAsJsonAsync("/api/players/me/quiz", new { level = 5 });
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var raw = await start.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"article\"", raw);                                     // doğru cevap istemciye gitmez
        var q = JsonDocument.Parse(raw).RootElement;
        var quizId = q.GetProperty("quizId").GetString();
        var ids = q.GetProperty("words").EnumerateArray().Select(w => w.GetProperty("id").GetInt32()).ToList();
        Assert.Equal(5, ids.Count);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/players/me/quiz", new { level = 5 })).StatusCode);   // tur bir kez

        var coins0 = app.WithDb(db => db.Players.Find(id)!.Coins);
        JsonElement last = default;
        for (var i = 0; i < ids.Count; i++)
        {
            var correct = nouns[ids[i]];
            var answer = i < 4 ? correct : (correct == "der" ? "das" : "der");      // 4 doğru, 1 yanlış
            var res = await c.PostAsJsonAsync($"/api/players/me/quiz/{quizId}/answer", new { wordId = ids[i], article = answer });
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            last = await res.ReadJson();
            Assert.Equal(i < 4, last.GetProperty("ok").GetBoolean());
            Assert.Equal(correct, last.GetProperty("article").GetString());
            if (i == 0)   // aynı kelime ikinci kez cevaplanamaz
                Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/api/players/me/quiz/{quizId}/answer", new { wordId = ids[0], article = correct })).StatusCode);
        }
        Assert.True(last.GetProperty("finished").GetBoolean());
        Assert.Equal(4, last.GetProperty("correct").GetInt32());
        Assert.Equal(20, last.GetProperty("coins").GetInt32());       // 4 × 5, hepsi doğru değil → bonus yok
        Assert.Equal(40, last.GetProperty("points").GetInt32());      // 4 × 10
        Assert.Equal(coins0 + 20, app.WithDb(db => db.Players.Find(id)!.Coins));

        // Yanlış bilinen kelime aralıklı tekrarda 0. kutuya düştü
        var wrongId = ids[4];
        Assert.Equal(0, app.WithDb(db => db.LearnedWords.Find(id, wrongId)!.Box));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/api/players/me/quiz/{quizId}/answer", new { wordId = ids[4], article = "der" })).StatusCode);
    }

    [Fact]
    public async Task Quiz_rejects_invalid_article_and_foreign_word()
    {
        var (c, id, _) = await app.PlayerAsync();
        await PrepareQuizAsync(id, level: 10);
        var q = await (await c.PostAsJsonAsync("/api/players/me/quiz", new { level = 10 })).ReadJson();
        var quizId = q.GetProperty("quizId").GetString();
        var first = q.GetProperty("words")[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/api/players/me/quiz/{quizId}/answer", new { wordId = first, article = "den" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/api/players/me/quiz/{quizId}/answer", new { wordId = -1, article = "der" })).StatusCode);
        // Başka oyuncu bu turu cevaplayamaz
        var (other, _, _) = await app.PlayerAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/players/me/quiz/{quizId}/answer", new { wordId = first, article = "der" })).StatusCode);
    }

    /// <summary>Oyuncuya 8 isim öğretir ve bölümü bitmiş sayar; (kelime id → doğru artikel).</summary>
    private async Task<Dictionary<int, string>> PrepareQuizAsync(int playerId, int level)
    {
        var nouns = new Dictionary<int, string>();
        await app.WithDbAsync(async db =>
        {
            var words = await db.Words.Where(w => w.Article == "der" || w.Article == "die" || w.Article == "das").OrderBy(w => w.Id).Take(8).ToListAsync();
            foreach (var w in words)
            {
                nouns[w.Id] = w.Article!;
                db.LearnedWords.Add(new LearnedWord { PlayerId = playerId, WordId = w.Id, Box = 3 });
            }
            db.LevelResults.Add(new LevelResult { PlayerId = playerId, LevelNo = level, Stars = 3, BestScore = 100 });
            await db.SaveChangesAsync();
        });
        return nouns;
    }

    private async Task<T> WithPlayer<T>(int id, Func<KelimeOyunu.Data.GameDbContext, Player, Task<T>> f)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KelimeOyunu.Data.GameDbContext>();
        var p = await db.Players.FirstAsync(x => x.Id == id);
        return await f(db, p);
    }
}
