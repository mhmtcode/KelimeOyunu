using System.Collections.Concurrent;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-143: arkadaş ve düello bildirimleri. Ayrı bir kuyruk yok: son bildirimden (PushSubscription.DuelFrom) sonra olan
/// ve hâlâ geçerli olan olaylar düello ve arkadaşlık kayıtlarından okunur. Böylece geri alınan davet ya da görülen sonuç için yazılmaz.
/// Gece biriken ve günlük sınırı aşan olaylar sonraki uygun saatte tek bildirimde birleşir.
/// </summary>
public sealed class DuelNotices(IServiceScopeFactory scopes, WebPush push, GameSettings settings, DailyGoals daily, ILogger<DuelNotices> log) : BackgroundService
{
    public const int FirstHour = 9, EndHour = 21, MaxPerDay = 3;   // Almanya saatiyle 9:00–20:59
    /// <summary>Henüz kaydedilmekte olan olay kaçmasın diye en yeni olaylar bir sonraki tura kalır.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<int, DateTime> _seen = new();

    /// <summary>Önem sırasıyla: birleşen bildirimde önce bunlar yazılır.</summary>
    public enum Kind { Invite, RematchInvite, Turn, Accepted, Result, Rematch, Friend }
    public sealed record Notice(Kind Kind, string Name, DateTime At);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                try { await RunAsync(DateTime.UtcNow, stop); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Düello bildirimleri gönderilemedi."); }
            }
        }
        catch (OperationCanceledException) { /* uygulama kapanıyor */ }
    }

    /// <summary>Oyuncu düello listesini ekranda gördü: o ana kadarki düello olayları için bildirim gerekmez.</summary>
    public void Seen(int playerId) => _seen[playerId] = DateTime.UtcNow;

    /// <summary>Bekleyen bildirimleri gönderir; gönderilen sayısını döner.</summary>
    public async Task<int> RunAsync(DateTime utcNow, CancellationToken ct = default)
    {
        foreach (var old in _seen.Where(x => x.Value < utcNow.AddDays(-3))) _seen.TryRemove(old);
        var local = daily.LocalTime(utcNow);
        if (!settings.Bool("duel.push") || local.Hour is < FirstHour or >= EndHour) return 0;
        var today = daily.Today(utcNow);
        var until = utcNow - Settle;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var subs = await (from s in db.PushSubscriptions.AsNoTracking()
                          join p in db.Players.AsNoTracking() on s.PlayerId equals p.Id
                          where s.Duels && p.Status == PlayerStatus.Active && (s.DuelSentOn != today || s.DuelSentCount < MaxPerDay)
                          select s).ToListAsync(ct);
        var sent = 0;
        foreach (var device in subs.GroupBy(s => s.PlayerId))
        {
            var all = await PendingAsync(db, device.Key, device.Min(s => s.DuelFrom), until, ct);
            foreach (var sub in device)
            {
                var mine = all.Where(n => n.At > sub.DuelFrom).ToList();
                if (mine.Count == 0) continue;
                var count = sub.DuelSentOn == today ? sub.DuelSentCount + 1 : 1;
                // Önce işaretle: gönderim yarıda kalırsa aynı olay ikinci kez yazılmasın
                await db.PushSubscriptions.Where(s => s.Id == sub.Id).ExecuteUpdateAsync(u => u
                    .SetProperty(s => s.DuelFrom, until).SetProperty(s => s.DuelSentOn, today).SetProperty(s => s.DuelSentCount, count), ct);
                // Telefon kapalıysa sessiz saatte değil, hiç gelmesin
                if (await push.DeliverAsync(db, sub, Message(mine), local.Date.AddHours(EndHour) - local, log, ct, urgent: true)) sent++;
            }
        }
        if (sent > 0) log.LogInformation("{Count} düello bildirimi gönderildi.", sent);
        return sent;
    }

    private async Task<List<Notice>> PendingAsync(GameDbContext db, int me, DateTime from, DateTime until, CancellationToken ct)
    {
        var list = new List<Notice>();
        var requests = await (from f in db.Friendships.AsNoTracking()
                              where (f.PlayerAId == me || f.PlayerBId == me) && f.Status == FriendshipStatus.Pending && f.ActorId != me && f.CreatedAt > @from && f.CreatedAt <= until
                              join p in db.Players on f.ActorId equals p.Id
                              where p.Status == PlayerStatus.Active
                              select new { p.Name, f.CreatedAt }).ToListAsync(ct);
        list.AddRange(requests.Select(r => new Notice(Kind.Friend, r.Name, r.CreatedAt)));

        var seen = _seen.GetValueOrDefault(me);
        if (seen > from) from = seen;
        var oldest = until - Duels.RematchUntil - Duels.PlayTime * 3;   // davet + iki tur
        var duels = await db.Duels.AsNoTracking().Where(d => (d.ChallengerId == me || d.OpponentId == me) && d.OpponentId != null
            && d.Status != DuelStatus.Expired && d.CreatedAt > oldest).ToListAsync(ct);
        if (duels.Count == 0) return list;
        var ids = duels.Select(d => d.Id).ToList();
        var results = (await db.DuelResults.AsNoTracking().Where(r => ids.Contains(r.DuelId)).ToListAsync(ct)).ToLookup(r => r.DuelId);
        var others = duels.Select(d => Other(d, me)).Distinct().ToList();
        var names = await db.Players.Where(p => others.Contains(p.Id) && p.Status == PlayerStatus.Active).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var rematched = duels.Select(d => d.RematchOfId).OfType<int>().ToHashSet();
        foreach (var d in duels)
        {
            if (!names.TryGetValue(Other(d, me), out var name)) continue;
            var mine = results[d.Id].FirstOrDefault(r => r.PlayerId == me);
            var theirs = results[d.Id].FirstOrDefault(r => r.PlayerId != me);
            (Kind Kind, DateTime At)? e = d.Status switch
            {
                DuelStatus.Invited when d.OpponentId == me && d.ExpiresAt > until => (d.RematchOfId is null ? Kind.Invite : Kind.RematchInvite, d.CreatedAt),
                DuelStatus.Open when mine is null && d.ExpiresAt > until =>
                    theirs?.CompletedAt is { } played ? (Kind.Turn, played)
                    : d.ChallengerId == me ? (Kind.Accepted, d.ExpiresAt - Duels.PlayTime) : null,   // kabul eden zaten biliyor
                DuelStatus.Done when mine is { SeenAt: null } => (Kind.Result, d.DecidedAt!.Value),
                DuelStatus.Done when Duels.RematchReady(d, rematched.Contains(d.Id), until) => (Kind.Rematch, d.DecidedAt!.Value + Duels.RematchAfter),
                _ => null,
            };
            if (e is { } x && x.At > from && x.At <= until) list.Add(new(x.Kind, name, x.At));
        }
        return list;
    }

    private static int Other(Duel d, int me) => d.ChallengerId == me ? d.OpponentId!.Value : d.ChallengerId;

    /// <summary>Tek olay kendi cümlesiyle, birden çok olay tek bildirimde. Sonuçta kimin kazandığı yazmaz.</summary>
    public static object Message(IReadOnlyCollection<Notice> notices)
    {
        var list = notices.OrderBy(n => n.Kind).ThenBy(n => n.At).ToList();
        const string tag = "duel";
        if (list is [var one])
        {
            var (title, body) = one.Kind switch
            {
                Kind.Invite => ($"⚔️ {one.Name} seni düelloya çağırıyor", "Kabul edersen aynı 5 kelimeyi oynarsınız. Kim daha iyi hatırlar?"),
                Kind.RematchInvite => ($"🧠 {one.Name} seni hafıza rövanşına çağırıyor", "Aynı kelimeleri hâlâ hatırlıyor musun?"),
                Kind.Turn => ("⚔️ Sıra sende", $"{one.Name} düelloyu oynadı. Şimdi sen oyna, sonuç açılsın."),
                Kind.Accepted => ($"✅ {one.Name} düellonu kabul etti", "5 kelime seni bekliyor. 48 saat içinde istediğin zaman oyna."),
                Kind.Result => ("🏁 Düello sonucu hazır", $"{one.Name} ile düellonuz bitti. Sonucu görmek için dokun."),
                Kind.Rematch => ("🧠 Rövanş zamanı", $"{one.Name} ile oynadığın kelimeleri hâlâ hatırlıyor musun?"),
                _ => ($"👋 {one.Name} seni arkadaş olarak eklemek istiyor", "Cevaplamak için dokun."),
            };
            return new { title, body, tag };
        }
        var lines = list.Take(3).Select(n => n.Kind switch
        {
            Kind.Invite => $"⚔️ {n.Name} çağırıyor",
            Kind.RematchInvite => $"🧠 {n.Name} rövanşa çağırıyor",
            Kind.Turn => $"⚔️ {n.Name}: sıra sende",
            Kind.Accepted => $"✅ {n.Name} kabul etti",
            Kind.Result => $"🏁 {n.Name}: sonuç hazır",
            Kind.Rematch => $"🧠 {n.Name}: rövanş zamanı",
            _ => $"👋 {n.Name} arkadaş olmak istiyor",
        });
        return new { title = $"⚔️ Arkadaşlarından {list.Count} haber var", body = string.Join("\n", lines) + (list.Count > 3 ? $"\n… ve {list.Count - 3} haber daha" : ""), tag };
    }
}
