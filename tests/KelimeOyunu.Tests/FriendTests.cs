using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Tests;

/// <summary>KEL-139 arkadaşlık, KEL-140 davet bağlantısı ve ödülü.</summary>
[Collection("app")]
public class FriendTests(TestApp app)
{
    static async Task<JsonElement> ListAsync(HttpClient c) => (await c.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("list");
    static async Task<string> CodeAsync(HttpClient c) => (await ListAsync(c)).GetProperty("code").GetString()!;
    static async Task<string> InviteAsync(HttpClient c) => (await ListAsync(c)).GetProperty("invitePath").GetString()![Friends.InvitePath.Length..];
    static Task<HttpResponseMessage> RequestAsync(HttpClient c, string code) => c.PostAsJsonAsync("/api/friends/request", new { code });
    static Task<HttpResponseMessage> AcceptInviteAsync(HttpClient c, string code) => c.PostAsJsonAsync("/api/friends/invite", new { code });
    static async Task<int> OnlyId(HttpClient c, string group) => Assert.Single((await ListAsync(c)).GetProperty(group).EnumerateArray()).GetProperty("id").GetInt32();
    static async Task<int> CountOf(HttpClient c, string group) => (await ListAsync(c)).GetProperty(group).GetArrayLength();
    static async Task<string?> Status(HttpResponseMessage r) => (await r.EnsureSuccessStatusCode().ReadJson()).GetProperty("status").GetString();

    async Task<(HttpClient Client, int Id)> GuestAsync()
    {
        var c = app.Anonymous();
        var j = await (await c.PostAsync("/api/players/guest", null)).EnsureSuccessStatusCode().ReadJson();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", j.GetProperty("token").GetString());
        return (c, j.GetProperty("player").GetProperty("id").GetInt32());
    }

    static async Task<JsonElement> PlayAsync(HttpClient c, int level)
    {
        var l = await c.GetFromJsonAsync<JsonElement>($"/api/levels/{level}");
        var body = new
        {
            sessionId = l.GetProperty("sessionId").GetString(), hintsUsed = 0, seconds = 3,
            results = l.GetProperty("words").EnumerateArray().Select((w, i) => new { wordId = w.GetProperty("id").GetInt32(), hinted = false, seconds = 1, solvedAtMs = 500 + i * 500 }).ToArray(),
        };
        return await (await c.PostAsJsonAsync($"/api/levels/{level}/complete", body)).EnsureSuccessStatusCode().ReadJson();
    }

    [Fact]
    public async Task Typed_code_needs_approval_and_shows_only_public_fields()
    {
        var (a, aId, _) = await app.PlayerAsync();
        var (b, bId, _) = await app.PlayerAsync();
        var typed = " " + (await CodeAsync(b)).ToLowerInvariant().Replace("-", " ");
        Assert.Equal("pending", await Status(await RequestAsync(a, typed)));
        Assert.Equal("pending", await Status(await RequestAsync(a, typed)));   // ikinci istek yeni kayıt açmaz
        Assert.Equal(1, app.WithDb(db => db.Friendships.Count(f => f.PlayerAId == Math.Min(aId, bId) && f.PlayerBId == Math.Max(aId, bId))));
        Assert.Equal(1, (await b.GetFromJsonAsync<JsonElement>("/api/friends/count")).GetProperty("incoming").GetInt32());
        Assert.Equal(0, (await a.GetFromJsonAsync<JsonElement>("/api/friends/count")).GetProperty("incoming").GetInt32());

        // İsteği gönderen kendi isteğini, yabancı da başkasınınkini kabul edemez
        var id = await OnlyId(b, "incoming");
        var (stranger, _, _) = await app.PlayerAsync();
        foreach (var c in new[] { a, stranger })
            Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/api/friends/{id}/accept", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/friends/{id}/block", null)).StatusCode);

        (await b.PostAsync($"/api/friends/{id}/accept", null)).EnsureSuccessStatusCode();
        var friend = Assert.Single((await ListAsync(a)).GetProperty("friends").EnumerateArray());
        Assert.Equal(["avatar", "id", "level", "name", "streak"], friend.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(1, await CountOf(b, "friends"));

        (await a.PostAsync($"/api/friends/{id}/remove", null)).EnsureSuccessStatusCode();
        Assert.Equal(0, await CountOf(b, "friends"));
    }

    [Fact]
    public async Task Requests_in_both_directions_make_friends()
    {
        var (a, _, _) = await app.PlayerAsync();
        var (b, _, _) = await app.PlayerAsync();
        await RequestAsync(a, await CodeAsync(b));
        Assert.Equal("friends", await Status(await RequestAsync(b, await CodeAsync(a))));
    }

    [Fact]
    public async Task Wrong_own_and_renewed_codes_are_refused()
    {
        var (a, _, _) = await app.PlayerAsync();
        var (b, _, _) = await app.PlayerAsync();
        var (code, invite) = (await CodeAsync(b), await InviteAsync(b));
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAsync(b, code)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAsync(a, "ABC")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAsync(a, invite)).StatusCode);   // iki kod birbirinin yerine geçmez
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptInviteAsync(a, code)).StatusCode);

        (await b.PostAsync("/api/friends/code", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAsync(a, code)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptInviteAsync(a, invite)).StatusCode);
        Assert.Equal("pending", await Status(await RequestAsync(a, await CodeAsync(b))));
    }

    [Fact]
    public async Task Blocked_player_cannot_connect_and_is_not_told()
    {
        var (a, _, _) = await app.PlayerAsync();
        var (b, _, _) = await app.PlayerAsync();
        await AcceptInviteAsync(a, await InviteAsync(b));
        (await b.PostAsync($"/api/friends/{await OnlyId(b, "friends")}/block", null)).EnsureSuccessStatusCode();

        Assert.Equal("pending", await Status(await RequestAsync(a, await CodeAsync(b))));
        Assert.Equal("pending", await Status(await AcceptInviteAsync(a, await InviteAsync(b))));
        Assert.Equal(0, await CountOf(b, "incoming"));
        foreach (var group in new[] { "friends", "incoming", "outgoing", "blocked" }) Assert.Equal(0, await CountOf(a, group));
        var id = await OnlyId(b, "blocked");
        foreach (var action in new[] { "unblock", "remove", "block" })   // engellenen, kaydı değiştiremez
            Assert.Equal(HttpStatusCode.NotFound, (await a.PostAsync($"/api/friends/{id}/{action}", null)).StatusCode);

        (await b.PostAsync($"/api/friends/{id}/unblock", null)).EnsureSuccessStatusCode();
        Assert.Equal("friends", await Status(await AcceptInviteAsync(a, await InviteAsync(b))));
    }

    [Fact]
    public async Task Invite_link_shows_who_invites_and_saves_nothing_until_accepted()
    {
        var name = "Davet" + Random.Shared.Next(100000, 999999);
        var (a, aId, _) = await app.PlayerAsync(name);
        var invite = await InviteAsync(a);
        var page = await app.Anonymous().GetAsync(Friends.InvitePath + invite);
        page.EnsureSuccessStatusCode();
        Assert.Contains("noindex", page.Headers.GetValues("X-Robots-Tag"));
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("<meta name=\"robots\" content=\"noindex\">", html);
        Assert.Contains("Arkadaş daveti", html);
        Assert.DoesNotContain(name, html);

        var info = await app.Anonymous().GetFromJsonAsync<JsonElement>($"/api/friends/invite/{invite}");
        Assert.Equal(name, info.GetProperty("name").GetString());
        Assert.Equal("self", (await a.GetFromJsonAsync<JsonElement>($"/api/friends/invite/{invite}")).GetProperty("relation").GetString());
        Assert.False(app.WithDb(db => db.Friendships.Any(f => f.PlayerAId == aId || f.PlayerBId == aId)));

        var (guest, _) = await GuestAsync();
        Assert.Equal("friends", await Status(await AcceptInviteAsync(guest, invite)));
        Assert.Equal("friends", (await guest.GetFromJsonAsync<JsonElement>($"/api/friends/invite/{invite}")).GetProperty("relation").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await app.Anonymous().GetAsync("/api/friends/invite/YOKBOYLE22")).StatusCode);
        foreach (var path in new[] { "/api/friends", "/api/friends/count" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Both_get_coins_once_when_the_invited_new_player_finishes_level_3()
    {
        var (a, _, _) = await app.PlayerAsync();
        async Task<int> Coins(HttpClient c) => (await c.GetFromJsonAsync<JsonElement>("/api/players/me")).GetProperty("coins").GetInt32();
        var (guest, _) = await GuestAsync();
        await AcceptInviteAsync(guest, await InviteAsync(a));
        var before = await Coins(a);
        for (var level = 1; level <= 3; level++)
            Assert.Equal(level == 3 ? 50 : 0, (await PlayAsync(guest, level)).GetProperty("inviteReward").GetInt32());
        Assert.Equal(before + 50, await Coins(a));
        Assert.Equal(0, (await PlayAsync(guest, 3)).GetProperty("inviteReward").GetInt32());
        Assert.Equal(before + 50, await Coins(a));

        // Zaten oynayan biri daveti kabul ederse ödül yok
        var (old, _) = await GuestAsync();
        await PlayAsync(old, 1);
        await AcceptInviteAsync(old, await InviteAsync(a));
        await PlayAsync(old, 2);
        Assert.Equal(0, (await PlayAsync(old, 3)).GetProperty("inviteReward").GetInt32());
    }

    [Fact]
    public async Task Simultaneous_requests_leave_one_record()
    {
        var (a, aId, _) = await app.PlayerAsync();
        var (b, _, _) = await app.PlayerAsync();
        var invite = await InviteAsync(b);
        var all = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => AcceptInviteAsync(a, invite)));
        Assert.All(all, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, app.WithDb(db => db.Friendships.Count(f => f.PlayerAId == aId || f.PlayerBId == aId)));
    }

    [Fact]
    public async Task Daily_request_limit_and_full_list()
    {
        var (a, aId, _) = await app.PlayerAsync();
        for (var i = 0; i < Friends.MaxRequestsPerDay; i++) Assert.Equal(HttpStatusCode.BadRequest, (await RequestAsync(a, "22222222")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await RequestAsync(a, "22222222")).StatusCode);

        await app.WithDbAsync(async db =>
        {
            var others = Enumerable.Range(0, Friends.MaxFriends).Select(_ => { var n = "Dolu" + Guid.NewGuid().ToString("N")[..12]; return new Player { Name = n, NameKey = Auth.NameKey(n) }; }).ToList();
            db.Players.AddRange(others);
            await db.SaveChangesAsync();
            db.Friendships.AddRange(others.Select(o => new Friendship { PlayerAId = aId, PlayerBId = o.Id, ActorId = aId, Status = FriendshipStatus.Friends }));
            await db.SaveChangesAsync();
        });
        var (b, _, _) = await app.PlayerAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await AcceptInviteAsync(b, await InviteAsync(a))).StatusCode);
    }

    [Fact]
    public async Task Banned_players_disappear_and_deleting_a_player_removes_friendships()
    {
        var (a, aId, _) = await app.PlayerAsync();
        var (guest, gId) = await GuestAsync();
        await AcceptInviteAsync(guest, await InviteAsync(a));
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == aId).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PlayerStatus.Banned)));
        Assert.Equal(0, await CountOf(guest, "friends"));

        (await (await app.AdminAsync()).DeleteAsync($"/api/admin/players/{aId}?confirm=SIL")).EnsureSuccessStatusCode();
        Assert.False(app.WithDb(db => db.Friendships.Any(f => f.PlayerAId == aId || f.PlayerBId == aId)));
        Assert.Null(app.WithDb(db => db.Players.Single(p => p.Id == gId).InvitedById));
    }

    [Fact]
    public async Task Old_database_gets_the_new_columns_and_keeps_its_players()
    {
        var file = Path.Combine(app.Dir, $"old-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<GameDbContext>().UseSqlite($"Data Source={file}").Options;
        await using (var db = new GameDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Players.Add(new Player { Name = "Eski", NameKey = "ESKI", Score = 77 });
            await db.SaveChangesAsync();
            foreach (var sql in new[]
            {
                "DROP TABLE \"DuelResults\"", "DROP TABLE \"Duels\"", "DROP TABLE \"Friendships\"", "DROP INDEX \"IX_Players_FriendCode\"", "DROP INDEX \"IX_Players_InviteCode\"", "DROP INDEX \"IX_Players_InvitedById\"",
                "ALTER TABLE Players DROP COLUMN \"FriendCode\"", "ALTER TABLE Players DROP COLUMN \"InviteCode\"",
                "ALTER TABLE Players DROP COLUMN \"InvitedById\"", "ALTER TABLE Players DROP COLUMN \"InviteRewardAt\"",
            }) await db.Database.ExecuteSqlRawAsync(sql);
        }
        for (var i = 0; i < 2; i++)   // ikinci açılışta da sorun çıkmaz
            await using (var db = new GameDbContext(options)) await DbUpgrader.UpgradeAsync(db);
        await using (var db = new GameDbContext(options))
        {
            var p = await db.Players.SingleAsync(x => x.NameKey == "ESKI");
            Assert.Equal(77, p.Score);
            Assert.Null(p.FriendCode);
            Assert.Empty(await db.Friendships.ToListAsync());
            Assert.Empty(await db.Duels.ToListAsync());
            Assert.Empty(await db.DuelResults.ToListAsync());
        }
        SqliteConnection.ClearAllPools();
    }
}
