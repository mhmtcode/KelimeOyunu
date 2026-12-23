using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static KelimeOyunu.Tests.StreakReminderTests;
using Kind = KelimeOyunu.Services.DuelNotices.Kind;

namespace KelimeOyunu.Tests;

/// <summary>KEL-143: arkadaş ve düello bildirimleri.</summary>
[Collection("app")]
public class DuelNoticeTests(TestApp app)
{
    private DailyGoals Daily => app.Services.GetRequiredService<DailyGoals>();
    /// <summary>Yarın, Almanya saatiyle. Testteki olaylar gerçek saatle olur, hepsi bundan önce kalır.</summary>
    private DateTime Tomorrow(int hour, int minute = 0) => Daily.StartOfDayUtc(Daily.Today().AddDays(1)).AddHours(hour).AddMinutes(minute);

    private (DuelNotices, FakePush) NewNotices()
    {
        var fake = new FakePush();
        var scopes = app.Services.GetRequiredService<IServiceScopeFactory>();
        return (new DuelNotices(scopes, new WebPush(fake, scopes), app.Services.GetRequiredService<GameSettings>(), Daily, NullLogger<DuelNotices>.Instance), fake);
    }

    /// <summary>Bildirimi alan telefon: aboneliğin anahtarı bizde, gelen mesajı açabiliriz.</summary>
    private sealed class Phone
    {
        private readonly ECDiffieHellman _key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        private readonly byte[] _auth = RandomNumberGenerator.GetBytes(16);
        public readonly string Endpoint = NewEndpoint();
        private byte[] Public { get { var q = _key.ExportParameters(false).Q; return [4, .. q.X!, .. q.Y!]; } }
        public object Sub(bool? streak = null, bool? duels = null) => new { endpoint = Endpoint, p256dh = WebPush.B64(Public), auth = WebPush.B64(_auth), streak, duels };

        public List<JsonElement> Received(FakePush fake) => fake.Bodies.Where(b => b.Endpoint == Endpoint).Select(b => Open(b.Body)).ToList();

        private JsonElement Open(byte[] b)   // RFC 8291, alıcı tarafı
        {
            byte[] salt = b[..16], server = b[21..86], cipher = b[86..^16], tag = b[^16..], plain = new byte[cipher.Length];
            using var other = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = server[1..33], Y = server[33..] } });
            var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, _key.DeriveRawSecretAgreement(other.PublicKey), 32, _auth, [.. "WebPush: info\0"u8, .. Public, .. server]);
            using var aes = new AesGcm(HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray()), 16);
            aes.Decrypt(HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, "Content-Encoding: nonce\0"u8.ToArray()), cipher, tag, plain);
            return JsonSerializer.Deserialize<JsonElement>(plain.AsSpan(0, plain.Length - 1));
        }
    }

    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var r = await call;
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return r.StatusCode == HttpStatusCode.NoContent ? default : await r.ReadJson();
    }
    private static Task<JsonElement> Subscribe(HttpClient c, Phone phone, bool? streak = null, bool? duels = null) => Ok(c.PostAsJsonAsync("/api/players/me/push", phone.Sub(streak, duels)));
    private static string Title(JsonElement m) => m.GetProperty("title").GetString()!;
    /// <summary>Sonraki olaylar yine gerçek saatle geleceği için izleme anını geri alır.</summary>
    private Task Again(params Phone[] phones)
    {
        var eps = phones.Select(p => p.Endpoint).ToList();
        return app.WithDbAsync(db => db.PushSubscriptions.Where(s => eps.Contains(s.Endpoint)).ExecuteUpdateAsync(u => u.SetProperty(s => s.DuelFrom, DateTime.UtcNow)));
    }

    private sealed record Pair(HttpClient A, int AId, string AName, HttpClient B, int BId, string BName, int FriendId);
    private async Task<Pair> FriendsAsync()
    {
        var (a, aId, _) = await app.PlayerAsync();
        var (b, bId, _) = await app.PlayerAsync();
        var invite = (await a.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("list").GetProperty("invitePath").GetString()!.Split('/')[^1];
        await Ok(b.PostAsJsonAsync("/api/friends/invite", new { code = invite }));
        var fid = (await a.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("list").GetProperty("friends")[0].GetProperty("id").GetInt32();
        var names = app.WithDb(db => db.Players.Where(p => p.Id == aId || p.Id == bId).ToDictionary(p => p.Id, p => p.Name));
        return new(a, aId, names[aId], b, bId, names[bId], fid);
    }
    private static async Task<int> Invite(HttpClient c, int friendId) => (await Ok(c.PostAsJsonAsync("/api/duels", new { friendId }))).GetProperty("id").GetInt32();
    private async Task Play(HttpClient c, int id)
    {
        var dto = await Ok(c.PostAsync($"/api/duels/{id}/start", null));
        await app.WithDbAsync(db => db.DuelResults.Where(r => r.DuelId == id && r.CompletedAt == null).ExecuteUpdateAsync(u => u.SetProperty(r => r.StartedAt, DateTime.UtcNow.AddMinutes(-1))));
        await Ok(c.PostAsJsonAsync($"/api/duels/{id}/complete", new
        {
            durationMs = 20_000,
            results = dto.GetProperty("words").EnumerateArray().Select(w => new { wordId = w.GetProperty("id").GetInt32(), hinted = false, seconds = 3, article = w.GetProperty("article").GetString() }),
        }));
    }

    [Fact]
    public async Task Each_step_of_a_duel_tells_the_player_who_has_to_know()
    {
        var p = await FriendsAsync();
        Phone a = new(), b = new();
        await Subscribe(p.A, a, duels: true);
        await Subscribe(p.B, b, duels: true);
        var (notices, fake) = NewNotices();

        var id = await Invite(p.A, p.FriendId);
        await notices.RunAsync(Tomorrow(10));
        await notices.RunAsync(Tomorrow(10, 1));   // aynı olay ikinci kez yazılmaz
        Assert.Equal($"⚔️ {p.AName} seni düelloya çağırıyor", Title(Assert.Single(b.Received(fake))));
        Assert.Empty(a.Received(fake));
        Assert.Equal("high", fake.Requests.First(r => r.RequestUri!.ToString() == b.Endpoint).Headers.GetValues("Urgency").Single());

        await Again(a, b);
        await Ok(p.B.PostAsync($"/api/duels/{id}/accept", null));
        await notices.RunAsync(Tomorrow(11));
        Assert.Equal($"✅ {p.BName} düellonu kabul etti", Title(Assert.Single(a.Received(fake))));
        Assert.Single(b.Received(fake));   // kabul eden zaten biliyor

        await Again(a, b);
        await Play(p.A, id);
        await notices.RunAsync(Tomorrow(12));
        Assert.Equal("⚔️ Sıra sende", Title(b.Received(fake)[1]));

        await Again(a, b);
        await Play(p.B, id);
        await notices.RunAsync(Tomorrow(13));
        var result = a.Received(fake)[1];
        Assert.Equal("🏁 Düello sonucu hazır", Title(result));
        Assert.Equal("duel", result.GetProperty("tag").GetString());
        Assert.Equal((2, 2), (fake.To(a.Endpoint), fake.To(b.Endpoint)));   // son oynayan sonucu ekranda gördü

        // Üç gün sonra ikisine de rövanş zamanı
        await Ok(p.A.GetAsync($"/api/duels/{id}"));
        await app.WithDbAsync(db => db.Duels.Where(d => d.Id == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.DecidedAt, DateTime.UtcNow - Duels.RematchAfter + TimeSpan.FromMinutes(1))));
        await Again(a, b);
        await notices.RunAsync(Tomorrow(10).AddDays(1));
        foreach (var phone in new[] { a, b }) Assert.Equal("🧠 Rövanş zamanı", Title(phone.Received(fake)[2]));
    }

    [Fact]
    public async Task Quiet_hours_and_the_daily_limit_hold_news_back_and_merge_it()
    {
        var p = await FriendsAsync();
        var phone = new Phone();
        await Subscribe(p.B, phone, duels: true);
        var (notices, fake) = NewNotices();
        var id = await Invite(p.A, p.FriendId);
        foreach (var t in new[] { Tomorrow(0, 30), Tomorrow(8, 59), Tomorrow(21), Tomorrow(23) }) await notices.RunAsync(t);
        Assert.Equal(0, fake.To(phone.Endpoint));

        for (var i = 0; i < DuelNotices.MaxPerDay + 2; i++)
        {
            await notices.RunAsync(Tomorrow(9, i));
            await app.WithDbAsync(db => db.PushSubscriptions.Where(s => s.Endpoint == phone.Endpoint).ExecuteUpdateAsync(u => u.SetProperty(s => s.DuelFrom, DateTime.UtcNow.AddHours(-1))));
        }
        Assert.Equal(DuelNotices.MaxPerDay, fake.To(phone.Endpoint));
        var ttl = int.Parse(fake.Requests.First(r => r.RequestUri!.ToString() == phone.Endpoint).Headers.GetValues("TTL").Single());
        Assert.Equal(12 * 3600, ttl);   // 21:00'den sonra gelmesin

        // Bekleyen iki haber ertesi gün tek bildirimde
        var (c, _, _) = await app.PlayerAsync();
        await Ok(p.B.GetAsync("/api/friends"));
        var code = (await p.B.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("list").GetProperty("code").GetString();
        await Ok(c.PostAsJsonAsync("/api/friends/request", new { code }));
        await app.WithDbAsync(db => db.Duels.Where(d => d.Id == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.ExpiresAt, DateTime.UtcNow.AddDays(5))));
        await notices.RunAsync(Tomorrow(9).AddDays(1));
        var merged = phone.Received(fake)[^1];
        Assert.Equal(DuelNotices.MaxPerDay + 1, fake.To(phone.Endpoint));
        Assert.Contains("2 haber", Title(merged));
        Assert.Contains(p.AName, merged.GetProperty("body").GetString());
    }

    [Fact]
    public async Task Streak_and_duel_switches_are_independent()
    {
        var p = await FriendsAsync();
        var phone = new Phone();
        static (bool, bool) Kinds(JsonElement e) => (e.GetProperty("streak").GetBoolean(), e.GetProperty("duels").GetBoolean());
        Assert.Equal((true, false), Kinds(await Subscribe(p.B, phone)));                          // eski sürüm: sadece seri
        await Invite(p.A, p.FriendId);
        var (notices, fake) = NewNotices();
        await notices.RunAsync(Tomorrow(10));
        Assert.Equal(0, fake.To(phone.Endpoint));

        Assert.Equal((false, true), Kinds(await Subscribe(p.B, phone, streak: false, duels: true)));
        Assert.Equal((false, true), Kinds(await Subscribe(p.B, phone)));                          // açılıştaki eşitleme seçimi bozmaz
        await notices.RunAsync(Tomorrow(10, 5));
        Assert.Equal(0, fake.To(phone.Endpoint));                                                 // izinden önceki davet yazılmaz

        var evening = Tomorrow(19, 10);
        var yesterday = Daily.Today(evening).AddDays(-1);
        await app.WithDbAsync(db => db.Players.Where(x => x.Id == p.BId).ExecuteUpdateAsync(u => u.SetProperty(x => x.StreakDays, 5).SetProperty(x => x.LastStreakDate, yesterday)));
        var scopes = app.Services.GetRequiredService<IServiceScopeFactory>();
        var streak = new Reminders(scopes, new WebPush(fake, scopes), app.Services.GetRequiredService<GameSettings>(), Daily, NullLogger<Reminders>.Instance);
        await streak.RunAsync(evening);
        Assert.Equal(0, fake.To(phone.Endpoint));
        await Subscribe(p.B, phone, streak: true, duels: false);
        await streak.RunAsync(evening);
        Assert.Equal(1, fake.To(phone.Endpoint));

        await Subscribe(p.B, phone, streak: false, duels: true);
        Assert.Equal((true, false), Kinds(await Subscribe(p.A, phone)));                          // aynı cihaz, başka hesap: düello izni geçmez
    }

    [Fact]
    public async Task Withdrawn_or_already_seen_news_is_not_sent_and_gone_devices_are_deleted()
    {
        var p = await FriendsAsync();
        Phone b = new(), gone = new();
        await Subscribe(p.B, b, duels: true);
        var (notices, fake) = NewNotices();
        var id = await Invite(p.A, p.FriendId);
        await Ok(p.A.PostAsync($"/api/duels/{id}/decline", null));
        await notices.RunAsync(Tomorrow(10));
        Assert.Equal(0, fake.To(b.Endpoint));

        await Again(b);
        await Invite(p.A, p.FriendId);
        notices.Seen(p.BId);   // oyun açıktı, kartı gördü
        await notices.RunAsync(Tomorrow(11));
        Assert.Equal(0, fake.To(b.Endpoint));

        await Subscribe(p.B, gone, duels: true);
        await app.WithDbAsync(db => db.PushSubscriptions.Where(s => s.Endpoint == gone.Endpoint).ExecuteUpdateAsync(u => u.SetProperty(s => s.DuelFrom, DateTime.UtcNow.AddHours(-1))));
        var (fresh, fake2) = NewNotices();
        fake2.Answer = u => u == gone.Endpoint ? HttpStatusCode.Gone : HttpStatusCode.Created;
        await fresh.RunAsync(Tomorrow(12));
        Assert.Equal(1, fake2.To(gone.Endpoint));
        Assert.False(app.WithDb(db => db.PushSubscriptions.Any(s => s.Endpoint == gone.Endpoint)));
    }

    [Fact]
    public void Result_message_does_not_tell_who_won_and_long_lists_are_cut()
    {
        static JsonElement Msg(params Kind[] kinds) => JsonSerializer.SerializeToElement(DuelNotices.Message([.. kinds.Select((k, i) => new DuelNotices.Notice(k, "Ayşe" + i, DateTime.UtcNow))]));
        Assert.DoesNotContain("kazan", Msg(Kind.Result).GetRawText());
        var many = Msg(Kind.Friend, Kind.Result, Kind.Invite, Kind.Turn, Kind.Rematch).GetProperty("body").GetString()!.Split('\n');
        Assert.Equal(4, many.Length);
        Assert.StartsWith("⚔️ Ayşe2", many[0]);
        Assert.Contains("2 haber daha", many[3]);
    }

    [Fact]
    public async Task Old_subscriptions_keep_only_the_streak_reminder_after_the_upgrade()
    {
        var file = Path.Combine(app.Dir, $"old-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<GameDbContext>().UseSqlite($"Data Source={file}").Options;
        await using (var db = new GameDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            var player = new Player { Name = "Eski", NameKey = "ESKI" };
            db.Players.Add(player);
            await db.SaveChangesAsync();
            db.PushSubscriptions.Add(new PushSubscription { PlayerId = player.Id, Endpoint = NewEndpoint() });
            await db.SaveChangesAsync();
            foreach (var col in new[] { "Streak", "Duels", "DuelFrom", "DuelSentOn", "DuelSentCount" })
#pragma warning disable EF1002
                await db.Database.ExecuteSqlRawAsync($"ALTER TABLE PushSubscriptions DROP COLUMN \"{col}\"");
#pragma warning restore EF1002
        }
        for (var i = 0; i < 2; i++)
            await using (var db = new GameDbContext(options)) await DbUpgrader.UpgradeAsync(db);
        await using (var db = new GameDbContext(options))
        {
            var s = await db.PushSubscriptions.SingleAsync();
            Assert.Equal((true, false, 0, null), (s.Streak, s.Duels, s.DuelSentCount, s.DuelSentOn));
        }
        SqliteConnection.ClearAllPools();
    }
}
