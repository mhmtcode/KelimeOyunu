using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-88: sözlükten tekrar turu.</summary>
[Collection("app")]
public class ReviewRoundTests(TestApp app)
{
    private Task<WordCache.Snapshot> Cache() => app.Services.GetRequiredService<WordCache>().GetAsync();

    private async Task<List<Word>> Learn(int player, int count, int box, bool due, int skip = 0)
    {
        var words = (await Cache()).ById.Values.OrderBy(w => w.Id).Skip(skip).Take(count).ToList();
        await app.WithDbAsync(async db =>
        {
            db.LearnedWords.AddRange(words.Select(w => new LearnedWord { PlayerId = player, WordId = w.Id, TimesFound = 1, Box = box, NextReview = DateTime.UtcNow.AddHours(due ? -1 : 24) }));
            await db.SaveChangesAsync();
        });
        return words;
    }
    private LearnedWord Load(int player, int word) => app.WithDb(db => db.LearnedWords.AsNoTracking().Single(l => l.PlayerId == player && l.WordId == word));

    private static async Task<JsonElement> Start(HttpClient c, bool listen = true) =>
        await (await c.PostAsJsonAsync("/api/players/me/review", new { listen })).EnsureSuccessStatusCode().ReadJson();

    /// <summary>Turu oynar; <paramref name="right"/> false dönerse yanlış seçenek seçilir. Son cevabı döner.</summary>
    private async Task<JsonElement> Play(HttpClient c, JsonElement round, Func<int, bool> right)
    {
        var words = (await Cache()).ById;
        JsonElement last = default;
        var i = 0;
        foreach (var q in round.GetProperty("questions").EnumerateArray())
        {
            var id = q.GetProperty("wordId").GetInt32();
            var ok = right(i++);
            var answer = q.GetProperty("kind").GetString() == "article"
                ? ok ? words[id].Article! : ArticleQuizService.Articles.First(a => a != words[id].Article)
                : (ok ? id : q.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("id").GetInt32()).First(o => o != id)).ToString();
            last = await (await c.PostAsJsonAsync($"/api/players/me/review/{round.GetProperty("roundId").GetString()}/answer", new { wordId = id, answer })).EnsureSuccessStatusCode().ReadJson();
            Assert.Equal(ok, last.GetProperty("ok").GetBoolean());
        }
        return last;
    }

    [Fact]
    public async Task Round_takes_hard_and_due_words_first_and_moves_their_boxes()
    {
        var (c, id, _) = await app.PlayerAsync();
        var hard = await Learn(id, 4, 0, due: true);
        var due = await Learn(id, 6, 2, due: true, skip: 100);
        await Learn(id, 20, 3, due: false, skip: 300);
        var coins = app.WithDb(db => db.Players.Find(id)!.Coins);
        var round = await Start(c);
        var asked = round.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("wordId").GetInt32()).ToList();
        Assert.Equal(hard.Concat(due).Select(w => w.Id).Order(), asked.Order());

        var end = await Play(c, round, i => i != 0);
        Assert.True(end.GetProperty("finished").GetBoolean());
        Assert.Equal((9, 10, 18), (end.GetProperty("correct").GetInt32(), end.GetProperty("total").GetInt32(), end.GetProperty("coins").GetInt32()));
        Assert.Equal(coins + 18 + 80, app.WithDb(db => db.Players.Find(id)!.Coins));   // 80: beş tekrar kelimesi = günün altın kademesi
        Assert.Equal((0, 1), (Load(id, asked[0]).Box, Load(id, asked[0]).HardCount));
        foreach (var w in hard.Where(w => w.Id != asked[0])) Assert.Equal(1, Load(id, w.Id).Box);
        foreach (var w in due.Where(w => w.Id != asked[0])) Assert.Equal(3, Load(id, w.Id).Box);
        Assert.Equal(0, app.WithDb(db => db.Players.Find(id)!.StreakDays));   // seri bölüm oynayınca artar
    }

    [Fact]
    public async Task Practising_early_does_not_promote_but_a_mistake_counts()
    {
        var (c, id, _) = await app.PlayerAsync();
        await Learn(id, 5, 3, due: false);
        var round = await Start(c);
        var asked = round.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("wordId").GetInt32()).ToList();
        await Play(c, round, i => i > 0);
        Assert.Equal(0, Load(id, asked[0]).Box);
        Assert.All(asked.Skip(1), w => Assert.Equal(3, Load(id, w).Box));
    }

    [Fact]
    public async Task Coins_are_limited_per_day_but_rounds_are_not()
    {
        var (c, id, _) = await app.PlayerAsync();
        await Learn(id, 5, 3, due: false);
        for (var i = 0; i < 4; i++)
        {
            var end = await Play(c, await Start(c), _ => true);
            Assert.Equal(i < 3 ? 10 : 0, end.GetProperty("coins").GetInt32());
            Assert.Equal(i < 3, end.GetProperty("paid").GetBoolean());
        }
    }

    [Fact]
    public async Task Answers_are_checked_once_in_order_and_only_for_the_owner()
    {
        var (c, id, _) = await app.PlayerAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/players/me/review", new { listen = true })).StatusCode);   // kelime yok
        await Learn(id, 5, 0, due: true);
        var round = await Start(c, listen: false);
        var qs = round.GetProperty("questions").EnumerateArray().ToList();
        Assert.DoesNotContain(qs, q => q.GetProperty("kind").GetString() == "listen");
        var url = $"/api/players/me/review/{round.GetProperty("roundId").GetString()}/answer";
        async Task<HttpStatusCode> Send(HttpClient who, int word, string answer) => (await who.PostAsJsonAsync(url, new { wordId = word, answer })).StatusCode;
        int first = qs[0].GetProperty("wordId").GetInt32(), second = qs[1].GetProperty("wordId").GetInt32();
        var article = qs[0].GetProperty("kind").GetString() == "article";
        var good = article ? "der" : first.ToString();
        Assert.Equal(HttpStatusCode.BadRequest, await Send(c, second, second.ToString()));
        Assert.Equal(HttpStatusCode.BadRequest, await Send(c, first, "999999"));
        var (other, _, _) = await app.PlayerAsync();
        Assert.Equal(HttpStatusCode.NotFound, await Send(other, first, good));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send(app.Anonymous(), first, good));
        Assert.Equal(HttpStatusCode.OK, await Send(c, first, good));
        Assert.Equal(HttpStatusCode.BadRequest, await Send(c, first, good));
    }

    [Fact]
    public async Task Every_question_has_four_different_options_with_one_right_answer()
    {
        var all = (await Cache()).ById.Values.ToList();
        var rnd = new Random(7);
        foreach (var w in all.OrderBy(_ => rnd.Next()).Take(150))
            foreach (var kind in new[] { "meaning", "listen" })
            {
                var ids = ReviewRounds.Choices(w, all, kind, rnd);
                var opts = ids.Select(i => all.First(x => x.Id == i)).ToList();
                Assert.Equal(4, opts.Count);
                Assert.Single(opts, o => o.Id == w.Id);
                Assert.Equal(4, opts.Select(o => o.Turkish.ToLowerInvariant()).Distinct().Count());
                Assert.Equal(4, opts.Select(o => o.German.ToLowerInvariant()).Distinct().Count());
            }
        var kinds = ReviewRounds.Build(all.Where(w => w.Article == "die").Take(9).ToList(), all, true, rnd).GroupBy(q => q.Kind).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal((3, 3, 3), (kinds["article"], kinds["listen"], kinds["meaning"]));
    }
}
