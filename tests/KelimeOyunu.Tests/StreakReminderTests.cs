using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace KelimeOyunu.Tests;

/// <summary>KEL-85: kademeli günlük hedef, hediye seri koruma, kutlama ve seri hatırlatması.</summary>
[Collection("app")]
public class StreakReminderTests(TestApp app)
{
    private DailyGoals Daily => app.Services.GetRequiredService<DailyGoals>();

    private async Task<T> With<T>(Func<GameDbContext, Task<T>> f)
    {
        using var scope = app.Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<GameDbContext>());
    }

    // ---------- Kademeler ve kutlama ----------
    [Fact]
    public async Task Silver_and_gold_are_paid_once_next_to_bronze()
    {
        var (_, id, _) = await app.PlayerAsync();
        await With(async db =>
        {
            var p = db.Players.Single(x => x.Id == id);
            var start = p.Coins;
            var granted = new List<(string, int)>();
            for (var i = 1; i <= 10; i++)
            {
                var o = await Daily.OnLevelCompletedAsync(db, p, 1, repeats: i <= 6 ? 1 : 0);
                if (o.RewardGranted > 0) granted.Add(("bronze" + i, o.RewardGranted));
                granted.AddRange(o.Tiers!.Where(t => t.Granted > 0).Select(t => (t.Key + i, t.Granted)));
                await db.SaveChangesAsync();
            }
            Assert.Equal([("bronze3", 35), ("gold5", 80), ("silver8", 50)], granted);
            Assert.Equal(start + 165, p.Coins);
            var s = await Daily.StatusAsync(db, p);
            Assert.All(s.Tiers!, t => Assert.True(t.Claimed));
            return 0;
        });
    }

    [Fact]
    public void Only_due_words_found_without_trouble_count_as_repeat()
    {
        var now = DateTime.UtcNow;
        var due = new LearnedWord { TimesFound = 1, NextReview = now.AddMinutes(-1) };
        Assert.True(DailyGoals.IsRepeat(due, hard: false, now));
        Assert.False(DailyGoals.IsRepeat(due, hard: true, now));
        Assert.False(DailyGoals.IsRepeat(new LearnedWord { NextReview = now.AddMinutes(-1) }, false, now));                      // yeni kelime
        Assert.False(DailyGoals.IsRepeat(new LearnedWord { TimesFound = 2, NextReview = now.AddHours(1) }, false, now));   // henüz zamanı değil
    }

    [Fact]
    public async Task Seventh_day_gives_a_shield_up_to_two_and_milestones_are_marked()
    {
        var (_, id, _) = await app.PlayerAsync();
        await With(async db =>
        {
            var p = db.Players.Single(x => x.Id == id);
            var day0 = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            var gifts = new List<int>();
            var milestones = new List<int>();
            for (var d = 1; d <= 30; d++)
            {
                var o = await Daily.OnLevelCompletedAsync(db, p, 1, day0.AddDays(d));
                if (o.GiftShield) gifts.Add(d);
                if (o.Milestone) milestones.Add(d);
                Assert.False((await Daily.OnLevelCompletedAsync(db, p, 1, day0.AddDays(d))).Milestone);   // aynı gün ikinci kez kutlanmaz
            }
            Assert.Equal([7, 14], gifts);   // en fazla 2 tane taşınır
            Assert.Equal(2, p.StreakShields);
            Assert.Equal([3, 7, 14, 30], milestones);
            return 0;
        });
    }

    [Fact]
    public async Task Playing_a_due_word_moves_the_gold_goal()
    {
        var (c, id, _) = await app.PlayerAsync();
        var dto = await c.GetFromJsonAsync<JsonElement>("/api/levels/1");
        var ids = dto.GetProperty("words").EnumerateArray().Select(w => w.GetProperty("id").GetInt32()).ToList();
        await app.WithDbAsync(async db =>
        {
            db.LearnedWords.Add(new LearnedWord { PlayerId = id, WordId = ids[0], TimesFound = 1, HardCount = 1, NextReview = DateTime.UtcNow.AddMinutes(-5) });
            await db.SaveChangesAsync();
        });
        var r = await c.PostAsJsonAsync("/api/levels/1/complete", new
        {
            sessionId = dto.GetProperty("sessionId").GetString(), hintsUsed = 0, seconds = 5,
            results = ids.Select((w, i) => new { wordId = w, hinted = false, seconds = 1, solvedAtMs = 10 + i }),
        });
        var gold = (await r.EnsureSuccessStatusCode().ReadJson()).GetProperty("daily").GetProperty("tiers").EnumerateArray().Single(t => t.GetProperty("key").GetString() == "gold");
        Assert.Equal(1, gold.GetProperty("have").GetInt32());
    }

    // ---------- Şifreleme ----------
    [Fact]
    public void Encryption_matches_the_example_in_rfc_8291()
    {
        var asPublic = WebPush.FromB64("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        using var server = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = WebPush.FromB64("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw"),
            Q = new ECPoint { X = asPublic[1..33], Y = asPublic[33..] },
        });
        var body = WebPush.Encrypt("When I grow up, I want to be a watermelon"u8.ToArray(),
            WebPush.FromB64("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"),
            WebPush.FromB64("BTBZMqHH6r4Tts7J_aSIgg"), server, WebPush.FromB64("DGv6ra1nlYgDCS1FRnbzlw"));
        Assert.Equal("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN",
            WebPush.B64(body));
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://db5p.notify.windows.com/w/?token=abc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://fcm.googleapis.com:8443/x", false)]
    [InlineData("https://fcm.googleapis.com@127.0.0.1/x", false)]
    [InlineData("https://127.0.0.1/x", false)]
    [InlineData("https://evil-push.apple.com.example.org/x", false)]
    [InlineData("https://fcm.googleapis.com.example.org/x", false)]
    [InlineData(null, false)]
    public void Only_known_push_services_are_contacted(string? url, bool ok) => Assert.Equal(ok, WebPush.IsAllowedEndpoint(url));

    // ---------- Abonelik ve gönderim ----------
    private static object NewSub(string endpoint)
    {
        using var k = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var q = k.ExportParameters(false).Q;
        return new { endpoint, p256dh = WebPush.B64([4, .. q.X!, .. q.Y!]), auth = WebPush.B64(RandomNumberGenerator.GetBytes(16)) };
    }
    internal static string NewEndpoint() => "https://fcm.googleapis.com/fcm/send/" + Guid.NewGuid().ToString("N");

    internal sealed class FakePush : HttpMessageHandler, IHttpClientFactory
    {
        public Func<string, HttpStatusCode> Answer = _ => HttpStatusCode.Created;
        public readonly List<HttpRequestMessage> Requests = [];
        public readonly List<(string Endpoint, byte[] Body)> Bodies = [];
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Requests.Add(r);
            Bodies.Add((r.RequestUri!.ToString(), await r.Content!.ReadAsByteArrayAsync(ct)));
            return new HttpResponseMessage(Answer(r.RequestUri!.ToString()));
        }
        public int To(string endpoint) => Requests.Count(r => r.RequestUri!.ToString() == endpoint);
    }

    private (Reminders, FakePush) NewReminders()
    {
        var fake = new FakePush();
        var scopes = app.Services.GetRequiredService<IServiceScopeFactory>();
        return (new Reminders(scopes, new WebPush(fake, scopes), app.Services.GetRequiredService<GameSettings>(), Daily, NullLogger<Reminders>.Instance), fake);
    }

    private async Task<(HttpClient C, int Id, string Endpoint)> Subscriber(int streak, int daysAgo, DateOnly today, int shields = 0)
    {
        var (c, id, _) = await app.PlayerAsync();
        var ep = NewEndpoint();
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/players/me/push", NewSub(ep))).StatusCode);
        var last = today.AddDays(-daysAgo);
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u
            .SetProperty(p => p.StreakDays, streak).SetProperty(p => p.LastStreakDate, last).SetProperty(p => p.StreakShields, shields)));
        return (c, id, ep);
    }

    [Fact]
    public async Task Reminder_goes_once_in_the_evening_to_players_whose_streak_ends()
    {
        var evening = new DateTime(2027, 1, 12, 18, 10, 0, DateTimeKind.Utc);   // Berlin 19:10
        var today = Daily.Today(evening);
        var waiting = await Subscriber(5, 1, today);
        var played = await Subscriber(5, 0, today);
        var broken = await Subscriber(5, 3, today);
        var gone = await Subscriber(2, 1, today);
        var off = await Subscriber(4, 1, today);
        Assert.Equal(HttpStatusCode.NoContent, (await off.C.PostAsJsonAsync("/api/players/me/push/off", new { endpoint = off.Endpoint })).StatusCode);

        var (rem, fake) = NewReminders();
        fake.Answer = u => u == gone.Endpoint ? HttpStatusCode.Gone : HttpStatusCode.Created;
        Assert.Equal(0, await rem.RunAsync(evening.AddHours(-2)));   // 17:10: henüz erken
        Assert.Empty(fake.Requests);
        await rem.RunAsync(evening);
        await rem.RunAsync(evening.AddMinutes(5));
        Assert.Equal((1, 0, 0, 1, 0), (fake.To(waiting.Endpoint), fake.To(played.Endpoint), fake.To(broken.Endpoint), fake.To(gone.Endpoint), fake.To(off.Endpoint)));
        Assert.False(app.WithDb(db => db.PushSubscriptions.Any(s => s.Endpoint == gone.Endpoint)));

        var req = fake.Requests.Single(r => r.RequestUri!.ToString() == waiting.Endpoint);
        Assert.Equal("aes128gcm", req.Content!.Headers.ContentEncoding.Single());
        var jwt = req.Headers.Authorization!.Parameter!.Split(',')[0][2..].Split('.');
        var claims = JsonSerializer.Deserialize<JsonElement>(WebPush.FromB64(jwt[1]));
        Assert.Equal("https://fcm.googleapis.com", claims.GetProperty("aud").GetString());
        var pub = WebPush.FromB64((await (await waiting.C.GetAsync("/api/players/me/push")).ReadJson()).GetProperty("publicKey").GetString()!);
        using var ec = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = pub[1..33], Y = pub[33..] } });
        Assert.True(ec.VerifyData(Encoding.ASCII.GetBytes(jwt[0] + "." + jwt[1]), WebPush.FromB64(jwt[2]), HashAlgorithmName.SHA256));

        // Ertesi gün seri koptu: artık yazılmaz
        await rem.RunAsync(evening.AddDays(1));
        Assert.Equal(1, fake.To(waiting.Endpoint));
    }

    [Fact]
    public void Message_tells_whether_a_shield_would_help()
    {
        var today = new DateOnly(2027, 1, 12);
        string Title(int shields) => JsonSerializer.SerializeToElement(Reminders.Message(new Player { StreakDays = 5, LastStreakDate = today.AddDays(-1), StreakShields = shields }, 5, today)).GetProperty("title").GetString()!;
        Assert.Contains("bu gece bitiyor", Title(0));
        Assert.DoesNotContain("bitiyor", Title(1));
    }

    [Fact]
    public async Task Subscriptions_are_checked_moved_and_deleted_with_the_player()
    {
        var (a, idA, _) = await app.PlayerAsync();
        var (b, idB, _) = await app.PlayerAsync();
        var ep = NewEndpoint();
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/players/me/push", NewSub("https://127.0.0.1/x"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/players/me/push", new { endpoint = ep, p256dh = "AAAA", auth = "AAAA" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().PostAsJsonAsync("/api/players/me/push", NewSub(ep))).StatusCode);
        await a.PostAsJsonAsync("/api/players/me/push", NewSub(ep));
        await b.PostAsJsonAsync("/api/players/me/push", NewSub(ep));   // aynı cihaz, başka hesap
        Assert.Equal([idB], app.WithDb(db => db.PushSubscriptions.Where(s => s.Endpoint == ep).Select(s => s.PlayerId).ToList()));
        await a.PostAsJsonAsync("/api/players/me/push/off", new { endpoint = ep });   // başkasının kaydını kapatamaz
        Assert.True(app.WithDb(db => db.PushSubscriptions.Any(s => s.Endpoint == ep)));
        for (var i = 0; i < 7; i++) await a.PostAsJsonAsync("/api/players/me/push", NewSub(NewEndpoint()));
        Assert.Equal(Reminders.MaxDevices, app.WithDb(db => db.PushSubscriptions.Count(s => s.PlayerId == idA)));

        var admin = await app.AdminAsync();
        Assert.DoesNotContain("vapid", await admin.GetStringAsync("/api/admin/settings"), StringComparison.OrdinalIgnoreCase);
    }
}
