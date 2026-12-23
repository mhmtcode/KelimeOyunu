using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-141: arkadaşla düello.</summary>
[Collection("app")]
public class DuelTests(TestApp app)
{
    static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await r.ReadJson();
    }
    static Task<JsonElement> ListAsync(HttpClient c) => c.GetFromJsonAsync<JsonElement>("/api/duels");
    static async Task<JsonElement> Only(HttpClient c) => Assert.Single((await ListAsync(c)).EnumerateArray());
    static List<int> Ids(JsonElement dto) => dto.GetProperty("words").EnumerateArray().Select(w => w.GetProperty("id").GetInt32()).ToList();
    static string? Str(JsonElement e, string name) => e.GetProperty(name).GetString();

    async Task<(HttpClient A, int AId, HttpClient B, int BId, int FriendId)> FriendsAsync()
    {
        var (a, aId, _) = await app.PlayerAsync();
        var (b, bId, _) = await app.PlayerAsync();
        var invite = (await a.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("list").GetProperty("invitePath").GetString()!.Split('/')[^1];
        await Json(await b.PostAsJsonAsync("/api/friends/invite", new { code = invite }));
        var fid = (await a.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("list").GetProperty("friends")[0].GetProperty("id").GetInt32();
        return (a, aId, b, bId, fid);
    }
    static async Task<JsonElement> InviteAsync(HttpClient c, int? friendId) => await Json(await c.PostAsJsonAsync("/api/duels", new { friendId }));
    static async Task<JsonElement> PlayAsync(HttpClient c, int id) => await Json(await c.PostAsync($"/api/duels/{id}/start", null));
    /// <summary>Davet eder, arkadaşı kabul eder, davet eden oynamaya başlar.</summary>
    static async Task<JsonElement> StartAsync(HttpClient from, HttpClient to, int friendId)
    {
        var id = (await InviteAsync(from, friendId)).GetProperty("id").GetInt32();
        await Json(await to.PostAsync($"/api/duels/{id}/accept", null));
        return await PlayAsync(from, id);
    }

    /// <summary>Oyuncu bir dakika önce başlamış gibi bitirir.</summary>
    async Task<HttpResponseMessage> FinishAsync(HttpClient c, JsonElement dto, int ms = 20_000, int hinted = 0, bool wrongArticles = false)
    {
        var id = dto.GetProperty("duelId").GetInt32();
        await app.WithDbAsync(db => db.DuelResults.Where(r => r.DuelId == id && r.CompletedAt == null).ExecuteUpdateAsync(u => u.SetProperty(r => r.StartedAt, DateTime.UtcNow.AddMinutes(-1))));
        return await c.PostAsJsonAsync($"/api/duels/{id}/complete", new
        {
            durationMs = ms,
            results = dto.GetProperty("words").EnumerateArray().Select((w, i) => new
            {
                wordId = w.GetProperty("id").GetInt32(), hinted = i < hinted, seconds = 3,
                article = wrongArticles ? (Str(w, "article") == "der" ? "die" : "der") : Str(w, "article"),
            }),
        });
    }
    Task Shift(int duelId, Func<Duel, Duel> change) => app.WithDbAsync(async db => { change(await db.Duels.SingleAsync(d => d.Id == duelId)); await db.SaveChangesAsync(); });
    static async Task<int> Coins(HttpClient c) => (await c.GetFromJsonAsync<JsonElement>("/api/players/me")).GetProperty("coins").GetInt32();

    [Fact]
    public async Task Both_play_the_same_words_and_tiles_and_the_result_stays_hidden_until_both_finish()
    {
        var (a, _, b, _, fid) = await FriendsAsync();
        var id = (await InviteAsync(a, fid)).GetProperty("id").GetInt32();
        Assert.Equal("inviting", Str(await Only(a), "state"));
        Assert.Equal("invited", Str(await Only(b), "state"));
        foreach (var c in new[] { a, b }) Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/api/duels/{id}/start", null)).StatusCode);   // kabul edilmeden oynanmaz
        Assert.Equal(HttpStatusCode.NotFound, (await a.PostAsync($"/api/duels/{id}/accept", null)).StatusCode);   // kendi davetini kabul edemez
        await Json(await b.PostAsync($"/api/duels/{id}/accept", null));
        foreach (var c in new[] { a, b }) Assert.Equal("your_turn", Str(await Only(c), "state"));
        var first = await PlayAsync(a, id);
        Assert.Equal(5, Ids(first).Count);
        Assert.InRange(first.GetProperty("tiles").GetArrayLength(), 15, 26);
        Assert.All(first.GetProperty("words").EnumerateArray(), w => { Assert.Equal("A1", Str(w, "cefr")); Assert.True(w.GetProperty("showMeaning").GetBoolean()); });
        Assert.Equal(id, (await InviteAsync(a, fid)).GetProperty("id").GetInt32());   // açık düello varken yenisi açılmaz

        var mine = await Json(await FinishAsync(a, first));
        Assert.Equal("waiting", Str(mine.GetProperty("result"), "state"));
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("result").GetProperty("theirs").ValueKind);
        Assert.Equal(15, mine.GetProperty("coins").GetInt32());

        var turn = await Only(b);
        Assert.Equal("your_turn", Str(turn, "state"));
        Assert.DoesNotContain("unaided", turn.GetRawText());
        Assert.Equal(HttpStatusCode.BadRequest, (await b.GetAsync($"/api/duels/{id}")).StatusCode);   // oynamadan bakamaz
        var second = await PlayAsync(b, id);
        Assert.Equal(Ids(first), Ids(second));
        Assert.Equal(first.GetProperty("tiles").GetRawText(), second.GetProperty("tiles").GetRawText());
        Assert.Equal(first.GetProperty("seed").GetInt32(), second.GetProperty("seed").GetInt32());
        Assert.DoesNotContain("unaided", second.GetRawText());

        var end = (await Json(await FinishAsync(b, second, hinted: 2, ms: 9_000))).GetProperty("result");   // hızlı ama ipuçlu
        Assert.Equal("lose", Str(end, "outcome"));
        Assert.Equal(5, end.GetProperty("theirs").GetProperty("unaided").GetInt32());
        Assert.Equal(5, end.GetProperty("newWords").GetInt32());
        var row = await Only(a);
        Assert.Equal(("done", "win", true), (Str(row, "state"), Str(row, "outcome"), row.GetProperty("isNew").GetBoolean()));
        Assert.Equal("win", Str(await a.GetFromJsonAsync<JsonElement>($"/api/duels/{id}"), "outcome"));
        Assert.False((await Only(a)).GetProperty("isNew").GetBoolean());

        Assert.Equal(HttpStatusCode.Conflict, (await b.PostAsync($"/api/duels/{id}/start", null)).StatusCode);   // tek deneme
        Assert.Equal(0, (await Json(await FinishAsync(b, second))).GetProperty("coins").GetInt32());
        var (stranger, _, _) = await app.PlayerAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/duels/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/duels/{id}/start", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync("/api/duels", new { friendId = fid })).StatusCode);
    }

    [Fact]
    public async Task Winner_gets_extra_coins_and_no_leaderboard_points()
    {
        var (a, aId, b, bId, fid) = await FriendsAsync();
        var dto = await StartAsync(a, b, fid);
        await Json(await FinishAsync(a, dto));
        var before = await Coins(a);
        await Json(await FinishAsync(b, await PlayAsync(b, dto.GetProperty("duelId").GetInt32()), hinted: 1));
        Assert.Equal(before + 10, await Coins(a));
        Assert.False(app.WithDb(db => db.ScoreEvents.Any(e => e.PlayerId == aId || e.PlayerId == bId)));
        Assert.Equal(1, app.WithDb(db => db.LearnedWords.Count(l => l.PlayerId == bId && l.HardCount == 1)));   // ipuçlu kelime tekrar gelecek
    }

    [Fact]
    public async Task Invitation_can_be_declined_withdrawn_expire_or_cross()
    {
        var (a, _, b, _, fid) = await FriendsAsync();
        async Task<int> Send(HttpClient c) => (await InviteAsync(c, fid)).GetProperty("id").GetInt32();
        foreach (var c in new[] { b, a })   // reddetme, sonra geri alma
        {
            var id = await Send(a);
            Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"/api/duels/{id}/decline", null)).StatusCode);
            Assert.Empty((await ListAsync(a)).EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"/api/duels/{id}/accept", null)).StatusCode);
        }
        var late = await Send(a);
        await Shift(late, d => { d.ExpiresAt = DateTime.UtcNow.AddMinutes(-1); return d; });
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"/api/duels/{late}/accept", null)).StatusCode);
        Assert.Empty((await ListAsync(b)).EnumerateArray());

        var first = await Send(a);
        Assert.Equal(first, await Send(a));   // iki kez dokunmak tek davet
        Assert.Equal("open", Str(await InviteAsync(b, fid), "state"));   // ikisi de çağırdıysa kabul sayılır
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"/api/duels/{first}/decline", null)).StatusCode);   // başlayan düello silinmez
        Assert.Equal(5, Ids(await PlayAsync(b, first)).Count);
    }

    [Fact]
    public void Memory_beats_articles_and_articles_beat_speed()
    {
        static DuelResult R(int unaided, int articles, int ms) => new() { Unaided = unaided, ArticlesRight = articles, DurationMs = ms };
        Assert.True(Duels.Compare(R(5, 0, 90_000), R(4, 5, 5_000)) > 0);
        Assert.True(Duels.Compare(R(4, 3, 90_000), R(4, 2, 5_000)) > 0);
        Assert.True(Duels.Compare(R(4, 3, 9_000), R(4, 3, 8_000)) < 0);
        Assert.Equal(0, Duels.Compare(R(4, 3, 9_000), R(4, 3, 9_000)));
    }

    [Fact]
    public async Task Unanswered_duel_expires_without_a_loser_but_a_late_offline_result_still_counts()
    {
        var (a, _, b, _, fid) = await FriendsAsync();
        var dto = await StartAsync(a, b, fid);
        var id = dto.GetProperty("duelId").GetInt32();
        await Json(await FinishAsync(a, dto));
        var started = await PlayAsync(b, id);
        await Shift(id, d => { d.ExpiresAt = DateTime.UtcNow.AddMinutes(-1); return d; });
        var row = await Only(a);
        Assert.Equal("expired", Str(row, "state"));
        Assert.Equal(JsonValueKind.Null, row.GetProperty("outcome").ValueKind);
        Assert.Empty((await ListAsync(b)).EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsync($"/api/duels/{id}/start", null)).StatusCode);
        Assert.Equal("done", Str((await Json(await FinishAsync(b, started))).GetProperty("result"), "state"));
        Assert.NotEqual(id, (await InviteAsync(a, fid)).GetProperty("id").GetInt32());   // yeni düello açılabilir
    }

    [Fact]
    public async Task Rematch_opens_after_three_days_with_the_same_words_only_once()
    {
        var (a, _, b, _, fid) = await FriendsAsync();
        var dto = await StartAsync(a, b, fid);
        var id = dto.GetProperty("duelId").GetInt32();
        await Json(await FinishAsync(a, dto, hinted: 2));
        await Json(await FinishAsync(b, await PlayAsync(b, id)));
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync($"/api/duels/{id}/rematch", null)).StatusCode);
        await Shift(id, d => { d.DecidedAt = DateTime.UtcNow.AddDays(-3.1); return d; });
        Assert.True((await Only(b)).GetProperty("rematchReady").GetBoolean());

        var sent = await Json(await a.PostAsync($"/api/duels/{id}/rematch", null));
        Assert.Equal("invited", Str(sent, "state"));
        var same = await Json(await b.PostAsync($"/api/duels/{id}/rematch", null));   // öbürü de isterse kabul sayılır
        Assert.Equal((sent.GetProperty("id").GetInt32(), "open"), (same.GetProperty("id").GetInt32(), Str(same, "state")));
        var again = await PlayAsync(a, same.GetProperty("id").GetInt32());
        Assert.Equal(Ids(dto), Ids(again));
        var r = (await Json(await FinishAsync(a, again))).GetProperty("result");
        Assert.Equal((3, 5), (r.GetProperty("before").GetInt32(), r.GetProperty("mine").GetProperty("unaided").GetInt32()));
        Assert.False((await a.GetFromJsonAsync<JsonElement>($"/api/duels/{id}")).GetProperty("rematchReady").GetBoolean());
    }

    [Fact]
    public async Task Link_duel_goes_to_the_first_friend_who_claims_it()
    {
        var (a, _, b, _, _) = await FriendsAsync();
        var link = await InviteAsync(a, null);
        var (id, token) = (link.GetProperty("id").GetInt32(), Str(link, "token"));
        var (stranger, _, _) = await app.PlayerAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync("/api/duels/claim", new { token })).StatusCode);   // önce arkadaşlık
        Assert.Equal(id, (await Json(await b.PostAsJsonAsync("/api/duels/claim", new { token }))).GetProperty("id").GetInt32());

        var invite = (await a.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("list").GetProperty("invitePath").GetString()!.Split('/')[^1];
        await Json(await stranger.PostAsJsonAsync("/api/friends/invite", new { code = invite }));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync("/api/duels/claim", new { token })).StatusCode);   // yer dolu
        Assert.Equal(Ids(await PlayAsync(a, id)), Ids(await PlayAsync(b, id)));
        (await app.Anonymous().GetAsync($"/davet/{invite}/{token}")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Impossible_results_are_refused_and_bought_hints_count()
    {
        var (a, _, b, _, fid) = await FriendsAsync();
        var dto = await StartAsync(a, b, fid);
        var id = dto.GetProperty("duelId").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await FinishAsync(a, dto, ms: 50)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await FinishAsync(a, dto, ms: 600_000)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync($"/api/duels/{id}/complete", new { durationMs = 20_000, results = Array.Empty<object>() })).StatusCode);
        await app.WithDbAsync(db => db.Players.ExecuteUpdateAsync(u => u.SetProperty(p => p.Coins, 500)));
        await Json(await a.PostAsJsonAsync("/api/players/me/spend", new { amount = app.Services.GetRequiredService<GameSettings>().Int("hint.letterCost"), sessionId = $"duel-{id}" }));
        var mine = (await Json(await FinishAsync(a, dto, wrongArticles: true))).GetProperty("result").GetProperty("mine");
        Assert.Equal((4, 0), (mine.GetProperty("unaided").GetInt32(), mine.GetProperty("articlesRight").GetInt32()));
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync($"/api/duels/{id}/reaction", new { emoji = "yazı" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsJsonAsync($"/api/duels/{id}/reaction", new { emoji = "👏" })).StatusCode);
    }

    [Fact]
    public async Task Coins_stop_after_the_daily_limit()
    {
        var (a, aId, b, _, fid) = await FriendsAsync();
        for (var i = 1; i <= 6; i++)
        {
            var dto = await StartAsync(a, b, fid);
            Assert.Equal(i <= 5 ? 15 : 0, (await Json(await FinishAsync(a, dto))).GetProperty("coins").GetInt32());
            await app.WithDbAsync(db => db.Duels.Where(d => d.ChallengerId == aId).ExecuteUpdateAsync(u => u.SetProperty(d => d.Status, DuelStatus.Expired)));
        }
    }

    [Fact]
    public async Task Removing_a_friend_or_a_player_removes_their_duels()
    {
        var (a, aId, b, _, fid) = await FriendsAsync();
        await Json(await FinishAsync(a, await StartAsync(a, b, fid)));
        (await b.PostAsync($"/api/friends/{fid}/remove", null)).EnsureSuccessStatusCode();
        Assert.Empty((await ListAsync(a)).EnumerateArray());

        await InviteAsync(a, null);
        (await (await app.AdminAsync()).DeleteAsync($"/api/admin/players/{aId}?confirm=SIL")).EnsureSuccessStatusCode();
        Assert.False(app.WithDb(db => db.Duels.Any(d => d.ChallengerId == aId) || db.DuelResults.Any(r => r.PlayerId == aId)));
    }

    [Fact]
    public async Task Words_mix_shared_reviews_with_words_new_to_both_and_always_have_easy_ones()
    {
        using var scope = app.Services.CreateScope();
        var active = await scope.ServiceProvider.GetRequiredService<WordCache>().GetAsync();
        var settings = scope.ServiceProvider.GetRequiredService<GameSettings>();
        var (now, rnd) = (DateTime.UtcNow, new Random(5));
        static LearnedWord L(int id, int box, DateTime next, int hard = 0) => new() { WordId = id, Box = box, NextReview = next, HardCount = hard };
        var short_ = active.ById.Values.Where(w => w.German.Length is >= 3 and <= 5 && w.German.All(char.IsLetter)).ToList();
        foreach (var level in new[] { 5, 30, 66, 100, 300 })
            for (var i = 0; i < 40; i++)
            {
                var mix = settings.MixFor(level);
                var pick = short_.Where(w => mix.ContainsKey(w.Cefr)).OrderBy(_ => rnd.Next()).Take(60).ToList();
                var both = pick.Take(20).ToList();
                var a = both.Concat(pick.Skip(20).Take(20)).ToDictionary(w => w.Id, w => L(w.Id, 0, now.AddDays(-1), 1));
                var b = both.Concat(pick.Skip(40)).ToDictionary(w => w.Id, w => L(w.Id, 5, now.AddDays(9)));
                var words = Duels.PickWords(active, a, b, mix, settings.EasyWordsFor(level), new HashSet<int>(), now, rnd);
                Assert.Equal(5, words.Count);
                Assert.InRange(words.Sum(w => w.German.Length), 15, 26);
                Assert.Equal(5, words.Select(w => w.German.ToUpperInvariant()).Distinct().Count());
                var shared = words.Count(w => a.ContainsKey(w.Id) && b.ContainsKey(w.Id));
                Assert.InRange(shared, 2, 3);
                Assert.Equal(5 - shared, words.Count(w => !a.ContainsKey(w.Id) && !b.ContainsKey(w.Id)));   // tek taraflı kelime yok
                if (level <= 20) Assert.All(words, w => Assert.Equal("A1", w.Cefr));
                else { Assert.Contains(words, w => w.Cefr == "A1"); Assert.Contains(words, w => w.Cefr == "A2"); }
            }
    }

    [Fact]
    public async Task Practice_round_uses_only_the_words_from_the_duel()
    {
        var (a, _, b, _, fid) = await FriendsAsync();
        var dto = await StartAsync(a, b, fid);
        await Json(await FinishAsync(a, dto, hinted: 2));
        var ids = Ids(dto).Take(2).ToArray();
        var round = await Json(await a.PostAsJsonAsync("/api/players/me/review", new { listen = false, wordIds = ids }));
        Assert.Equal(ids.Order(), round.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("wordId").GetInt32()).Order());
    }
}
