using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-139/140: arkadaşlık. İki yolla kurulur: davet bağlantısı (gönderen zaten onaylamıştır, açan kişi kabul eder)
/// ya da elle yazılan arkadaş kodu (karşı taraf onaylar). Oyuncular isimle aranamaz.
/// Arkadaş sadece adı, profil simgesini, bölümü ve seriyi görür; oyuncu id'si dışarı verilmez.
/// </summary>
public static class Friends
{
    public const string InvitePath = "/davet/";
    public const int MaxFriends = 100, MaxRequestsPerDay = 20, MaxInviteRewards = 10;
    /// <summary>Davet edilen yeni oyuncu bu bölümü bitirince ikisi de ödül alır.</summary>
    public const int InviteRewardLevel = 3;
    const int FriendCodeLength = 8, InviteCodeLength = 10;

    public sealed record CodeRequest(string? Code);
    /// <summary>Bir isteğin sonucu: friends, pending ya da hata.</summary>
    sealed record Outcome(string? Status, string? Error = null);

    /// <summary>Boşluk, tire ve küçük harf fark etmez.</summary>
    static string Clean(string? code) => new((code ?? "").ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).Take(20).ToArray());

    static string Pretty(string code) => $"{code[..4]}-{code[4..]}";

    static async Task EnsureCodesAsync(GameDbContext db, Player p, bool renew = false)
    {
        if (!renew && p.FriendCode is not null && p.InviteCode is not null) return;
        string friend, invite;
        do friend = Auth.NewCode(FriendCodeLength); while (await db.Players.AnyAsync(x => x.FriendCode == friend));
        do invite = Auth.NewCode(InviteCodeLength); while (await db.Players.AnyAsync(x => x.InviteCode == invite));
        (p.FriendCode, p.InviteCode) = (friend, invite);
        await db.SaveChangesAsync();
    }

    static (int A, int B) Pair(int x, int y) => x < y ? (x, y) : (y, x);

    static Task<Friendship?> FindAsync(GameDbContext db, int me, int other)
    {
        var (a, b) = Pair(me, other);
        return db.Friendships.AsNoTracking().FirstOrDefaultAsync(f => f.PlayerAId == a && f.PlayerBId == b);
    }

    static Task<int> CountAsync(GameDbContext db, int id) =>
        db.Friendships.CountAsync(f => (f.PlayerAId == id || f.PlayerBId == id) && f.Status == FriendshipStatus.Friends);

    /// <param name="approved">Davet bağlantısı: karşı tarafın onayı gerekmez.</param>
    static async Task<Outcome> ConnectAsync(GameDbContext db, Player me, Player other, bool approved)
    {
        if (other.Id == me.Id) return new(null, approved ? "Bu senin kendi davetin. Arkadaşına gönder." : "Bu senin kendi kodun. Arkadaşının kodunu yaz.");
        var old = await FindAsync(db, me.Id, other.Id);
        if (old?.Status == FriendshipStatus.Friends) return new(FriendshipStatus.Friends);
        if (old?.Status == FriendshipStatus.Blocked)   // engelleyene söylenir, engellenene belli edilmez
            return old.ActorId == me.Id ? new(null, "Bu oyuncuyu engelledin. Önce engeli kaldır.") : new(FriendshipStatus.Pending);
        if (old is not null && old.ActorId == me.Id && !approved) return new(FriendshipStatus.Pending);
        if (await CountAsync(db, me.Id) >= MaxFriends) return new(null, $"En fazla {MaxFriends} arkadaşın olabilir.");
        if (await CountAsync(db, other.Id) >= MaxFriends) return new(null, "Bu oyuncunun arkadaş listesi dolu.");

        var status = approved || old is not null ? FriendshipStatus.Friends : FriendshipStatus.Pending;   // ikisi de istediyse onay tamamdır
        var ((a, b), now) = (Pair(me.Id, other.Id), DateTime.UtcNow);
        // İki istek aynı anda gelirse tek kayıt kalır; araya giren engel bozulmaz
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Friendships" ("PlayerAId", "PlayerBId", "Status", "ActorId", "CreatedAt") VALUES ({a}, {b}, {status}, {me.Id}, {now})
            ON CONFLICT ("PlayerAId", "PlayerBId") DO UPDATE SET "Status" = 'friends'
            WHERE "Friendships"."Status" = 'pending' AND (excluded."Status" = 'friends' OR "Friendships"."ActorId" <> excluded."ActorId")
            """);
        var saved = await FindAsync(db, me.Id, other.Id);
        return new(saved?.Status == FriendshipStatus.Friends ? FriendshipStatus.Friends : FriendshipStatus.Pending);
    }

    /// <summary>Davetle gelen yeni oyuncu 3. bölümü ilk kez bitirdi: ikisine de altın. Kazanılan altını döner.</summary>
    public static async Task<int> RewardInviteAsync(GameDbContext db, GameSettings settings, Player p, int level)
    {
        if (level != InviteRewardLevel || p.InvitedById is not { } inviter || p.InviteRewardAt is not null) return 0;
        var coins = settings.Int("invite.coins");
        p.InviteRewardAt = DateTime.UtcNow;
        p.Coins += coins;
        if (await db.Players.CountAsync(x => x.InvitedById == inviter && x.InviteRewardAt != null) < MaxInviteRewards)
            await db.Players.Where(x => x.Id == inviter).ExecuteUpdateAsync(u => u.SetProperty(x => x.Coins, x => x.Coins + coins));
        return coins;
    }

    public static async Task DeletePlayerAsync(GameDbContext db, int id)
    {
        await Duels.DeletePlayerAsync(db, id);
        await db.Friendships.Where(f => f.PlayerAId == id || f.PlayerBId == id).ExecuteDeleteAsync();
        await db.Players.Where(p => p.InvitedById == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.InvitedById, (int?)null));
    }

    static async Task<object> ListAsync(GameDbContext db, Player me, DailyGoals daily)
    {
        var rows = await (from f in db.Friendships.AsNoTracking()
                          where f.PlayerAId == me.Id || f.PlayerBId == me.Id
                          join p in db.Players.AsNoTracking() on (f.PlayerAId == me.Id ? f.PlayerBId : f.PlayerAId) equals p.Id
                          where p.Status == PlayerStatus.Active
                          orderby f.CreatedAt descending
                          select new { f, p }).ToListAsync();
        var today = daily.Today();
        object[] Pick(string status, bool? mine) => [.. rows.Where(x => x.f.Status == status && (mine is null || x.f.ActorId == me.Id == mine))
            .Select(x => new { x.f.Id, x.p.Name, avatar = Shop.AvatarIcon(x.p.Avatar) })];
        return new
        {
            code = Pretty(me.FriendCode!), invitePath = InvitePath + me.InviteCode,
            friends = rows.Where(x => x.f.Status == FriendshipStatus.Friends)
                .OrderBy(x => x.p.Name, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), true))
                .Select(x => new { x.f.Id, x.p.Name, avatar = Shop.AvatarIcon(x.p.Avatar), level = x.p.UnlockedLevel, streak = DailyGoals.EffectiveStreak(x.p, today) }),
            incoming = Pick(FriendshipStatus.Pending, mine: false),
            outgoing = Pick(FriendshipStatus.Pending, mine: true),
            blocked = Pick(FriendshipStatus.Blocked, mine: true),   // beni engelleyen görünmez
        };
    }

    public static void MapFriends(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/friends");

        g.MapGet("", async (HttpContext ctx, GameDbContext db, DailyGoals daily, GameSettings settings) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            ctx.Response.Headers.CacheControl = "private, no-store";
            await EnsureCodesAsync(db, p);
            return Results.Ok(new { list = await ListAsync(db, p, daily), inviteCoins = settings.Int("invite.coins") });
        });

        // Haritadaki sayı: cevap bekleyen istekler
        g.MapGet("/count", async (HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            return Results.Ok(new
            {
                incoming = await (from f in db.Friendships
                                  where (f.PlayerAId == p.Id || f.PlayerBId == p.Id) && f.Status == FriendshipStatus.Pending && f.ActorId != p.Id
                                  join x in db.Players on f.ActorId equals x.Id
                                  where x.Status == PlayerStatus.Active
                                  select f.Id).CountAsync(),
            });
        });

        // Davet sayfası: kim davet ediyor? Hesabı olmayan da görür. Hiçbir şey kaydetmez (WhatsApp önizlemesi de adresi açar).
        g.MapGet("/invite/{code}", async (string code, HttpContext ctx, GameDbContext db) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            if (await InviterAsync(db, code) is not { } inviter) return InviteGone();
            var me = await Auth.CurrentPlayerAsync(ctx, db);
            var relation = me is null ? null : me.Id == inviter.Id ? "self"
                : (await FindAsync(db, me.Id, inviter.Id))?.Status == FriendshipStatus.Friends ? "friends" : null;
            return Results.Ok(new { inviter.Name, avatar = Shop.AvatarIcon(inviter.Avatar), code = Pretty(inviter.FriendCode!), relation });
        }).RequireRateLimiting("auth");

        g.MapPost("/invite", async (CodeRequest req, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            if (await InviterAsync(db, req.Code) is not { } inviter) return InviteGone();
            var r = await ConnectAsync(db, p, inviter, approved: true);
            if (r.Error is not null) return Results.BadRequest(new { error = r.Error });
            // Davet ödülü sadece yeni oyuncu için: henüz hiç bölüm bitirmemiş
            if (r.Status == FriendshipStatus.Friends && p.InvitedById is null && p.UnlockedLevel == 1)
            {
                p.InvitedById = inviter.Id;
                await db.SaveChangesAsync();
            }
            return Results.Ok(new { status = r.Status, inviter.Name });
        }).RequireRateLimiting("auth");

        g.MapPost("/request", async (CodeRequest req, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var key = $"friend-requests:{p.Id}:{DateTime.UtcNow:yyyyMMdd}";
            var used = cache.Get<int>(key);
            if (used >= MaxRequestsPerDay) return Results.Json(new { error = "Bugün çok fazla istek gönderdin. Yarın tekrar dene." }, statusCode: 429);
            cache.Set(key, used + 1, TimeSpan.FromDays(1));
            var code = Clean(req.Code);
            var other = code.Length != FriendCodeLength ? null
                : await db.Players.AsNoTracking().FirstOrDefaultAsync(x => x.FriendCode == code && x.Status == PlayerStatus.Active);
            if (other is null) return Results.BadRequest(new { error = "Bu kodla oyuncu bulunamadı. Harfleri kontrol et." });
            var r = await ConnectAsync(db, p, other, approved: false);
            return r.Error is not null ? Results.BadRequest(new { error = r.Error }) : Results.Ok(new { status = r.Status, other.Name });
        }).RequireRateLimiting("auth");

        // Yeni kod ve bağlantı: eskileri o anda geçersiz olur
        g.MapPost("/code", async (HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            await EnsureCodesAsync(db, p, renew: true);
            return Results.NoContent();
        });

        // accept: gelen isteği kabul · remove: arkadaşı çıkar, isteği reddet ya da geri çek · block / unblock
        g.MapPost("/{id:int}/{action}", async (int id, string action, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var mine = db.Friendships.Where(f => f.Id == id && (f.PlayerAId == p.Id || f.PlayerBId == p.Id));
            var row = await mine.AsNoTracking().FirstOrDefaultAsync();
            int changed;
            switch (action)
            {
                case "accept":
                    if (row is not null && await CountAsync(db, p.Id) >= MaxFriends) return Results.BadRequest(new { error = $"En fazla {MaxFriends} arkadaşın olabilir." });
                    if (row is not null && await CountAsync(db, row.ActorId) >= MaxFriends) return Results.BadRequest(new { error = "Bu oyuncunun arkadaş listesi dolu." });
                    changed = await mine.Where(f => f.Status == FriendshipStatus.Pending && f.ActorId != p.Id)
                        .ExecuteUpdateAsync(u => u.SetProperty(f => f.Status, FriendshipStatus.Friends));
                    break;
                case "remove":
                    changed = await mine.Where(f => f.Status != FriendshipStatus.Blocked).ExecuteDeleteAsync();
                    break;
                case "block":
                    changed = await mine.Where(f => f.Status != FriendshipStatus.Blocked)
                        .ExecuteUpdateAsync(u => u.SetProperty(f => f.Status, FriendshipStatus.Blocked).SetProperty(f => f.ActorId, p.Id));
                    break;
                case "unblock":
                    changed = await mine.Where(f => f.Status == FriendshipStatus.Blocked && f.ActorId == p.Id).ExecuteDeleteAsync();
                    break;
                default: return Results.NotFound();
            }
            if (changed == 1 && action is ("remove" or "block")) await Duels.DeleteBetweenAsync(db, row!.PlayerAId, row.PlayerBId);
            return changed == 1 ? Results.NoContent() : Results.NotFound(new { error = "Bu istek artık yok. Listeyi yenile." });
        });
    }

    static IResult InviteGone() => Results.NotFound(new { error = "Bu davet artık geçerli değil. Arkadaşından yeni bir bağlantı iste." });

    static async Task<Player?> InviterAsync(GameDbContext db, string? code)
    {
        var c = Clean(code);
        return c.Length != InviteCodeLength ? null
            : await db.Players.AsNoTracking().FirstOrDefaultAsync(x => x.InviteCode == c && x.Status == PlayerStatus.Active);
    }
}
