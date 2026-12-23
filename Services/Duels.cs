using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-141: iki arkadaş aynı 5 kelimeyi aynı karolarla oynar; aynı anda çevrimiçi olmaları gerekmez.
/// Kazananı hız değil hatırlamak belirler: önce ipucusuz kelime, sonra doğru artikel, en son süre.
/// Rakibin sonucu, oyuncu kendi turunu bitirmeden hiçbir cevapta yer almaz.
/// </summary>
public static class Duels
{
    public const int WordCount = 5, ReviewWords = 3, MaxOpen = 10;
    public static readonly TimeSpan PlayTime = TimeSpan.FromHours(48), RematchAfter = TimeSpan.FromDays(3), RematchUntil = TimeSpan.FromDays(14);
    public const int KeepDays = 180;
    public static readonly string[] Reactions = ["👏", "😄", "💪", "🔥"];

    public sealed record StartRequest(int? FriendId);
    public sealed record ClaimRequest(string? Token);
    public sealed record CompleteRequest(int DurationMs, List<RoundWord>? Results);
    public sealed record ReactionRequest(string? Emoji);
    /// <summary>Oyuncunun bir kelimedeki sonucu (DuelResult.Words içinde "12:1:der:0").</summary>
    public sealed record Answer(int WordId, bool Hinted, string? Article, bool IsNew);

    public static string Pack(IEnumerable<Answer> a) => string.Join(',', a.Select(x => $"{x.WordId}:{(x.Hinted ? 1 : 0)}:{x.Article}:{(x.IsNew ? 1 : 0)}"));
    public static List<Answer> Unpack(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':'))
        .Select(x => new Answer(int.Parse(x[0]), x[1] == "1", x[2] == "" ? null : x[2], x[3] == "1")).ToList();

    static bool HasArticle(Word w) => ArticleQuizService.Articles.Contains(w.Article);

    // ---- Kelime seçimi ----

    /// <summary>
    /// 3 tekrar kelimesi (ikisinin de gördüğü, en az birinin zorlandığı ya da tekrar zamanı gelen) ve ikisi için de yeni kelimeler.
    /// Seviye karışımı ve zorunlu kolay kelimeler (<paramref name="easy"/>, KEL-137) geride olan oyuncunun bölümüne göre. Yalnız birinin bildiği kelime adil olmadığı için son çaredir.
    /// </summary>
    public static List<Word> PickWords(WordCache.Snapshot active, IReadOnlyDictionary<int, LearnedWord> a, IReadOnlyDictionary<int, LearnedWord> b,
                                       IReadOnlyDictionary<string, int> mix, IReadOnlyDictionary<string, int> easy, IReadOnlySet<int> recent, DateTime now, Random rnd)
    {
        var levels = mix.Where(m => m.Value > 0).Select(m => m.Key).Union(easy.Keys).ToHashSet();
        var chosen = new List<Word>();
        bool Fits(Word w) => WordRound.Fits(w, chosen, WordCount - 1 - chosen.Count);
        int Missing(string cefr) => Math.Max(0, easy.GetValueOrDefault(cefr) - chosen.Count(w => w.Cefr == cefr));
        bool HasRoom(Word w) => Missing(w.Cefr) > 0 || WordCount - chosen.Count > easy.Keys.Sum(Missing);

        bool Weak(LearnedWord l) => l.HardCount > 0 && l.Box < SpacedRepetition.MaxBox || l.NextReview <= now;
        var review = a.Keys.Where(id => b.ContainsKey(id) && !recent.Contains(id) && active.ById.ContainsKey(id) && (Weak(a[id]) || Weak(b[id])))
            .OrderBy(id => Math.Min(a[id].Box, b[id].Box)).ThenByDescending(id => a[id].HardCount + b[id].HardCount).ThenBy(_ => rnd.Next())
            .Select(id => active.ById[id]).Where(w => levels.Contains(w.Cefr));
        foreach (var w in review)
        {
            if (chosen.Count == ReviewWords) break;
            if (Fits(w) && HasRoom(w)) chosen.Add(w);
        }

        foreach (var cefr in LevelGenerator.Reserve(LevelGenerator.Distribute(mix, WordCount - chosen.Count, rnd), easy.Keys.ToDictionary(c => c, Missing)))
        {
            var pool = active.ByCefr[cefr].Where(Fits).ToList();
            if (pool.Count == 0) pool = levels.SelectMany(c => active.ByCefr[c]).Where(Fits).ToList();
            if (pool.Count == 0) pool = active.ById.Values.Where(Fits).ToList();   // liste çok küçükse
            if (pool.Count == 0) break;
            int Unfair(Word w) => (a.ContainsKey(w.Id), b.ContainsKey(w.Id)) switch { (false, false) => 0, (true, true) => 1, _ => 2 };
            var best = pool.Min(Unfair);
            pool.RemoveAll(w => Unfair(w) != best);
            var nouns = pool.Where(HasArticle).ToList();   // artikel de yarışın parçası
            if (nouns.Count > 0 && rnd.Next(100) < 75) pool = nouns;
            chosen.Add(pool[rnd.Next(pool.Count)]);
        }
        if (chosen.Count == 0) throw new InvalidOperationException("Düello için uygun kelime yok.");
        return chosen.OrderBy(w => w.German.Length).ToList();
    }

    static async Task<Duel> CreateAsync(GameDbContext db, WordCache cache, GameSettings settings, Player me, Player? other, DateTime now)
    {
        async Task<Dictionary<int, LearnedWord>> Learned(int? id) => await db.LearnedWords.AsNoTracking().Where(l => l.PlayerId == id).ToDictionaryAsync(l => l.WordId);
        var since = now - RematchAfter - PlayTime;   // rövanşı beklenen kelimeler araya girmesin
        var recent = other is null ? [] : (await Between(db, me.Id, other.Id).AsNoTracking().Where(d => d.CreatedAt > since).Select(d => d.WordIds).ToListAsync()).SelectMany(Ids).ToHashSet();
        var level = Math.Min(me.UnlockedLevel, other?.UnlockedLevel ?? 1);   // bağlantıyı kimin açacağı bilinmez: kolay kelimeler
        var words = PickWords(await cache.GetAsync(), await Learned(me.Id), await Learned(other?.Id), settings.MixFor(level), settings.EasyWordsFor(level), recent, now, Random.Shared);
        return New(me.Id, other?.Id, string.Join(',', words.Select(w => w.Id)), now);
    }

    static Duel New(int me, int? other, string wordIds, DateTime now) => new()
    {
        Token = Auth.NewCode(10), ChallengerId = me, OpponentId = other, WordIds = wordIds,
        Seed = Random.Shared.Next(1, int.MaxValue), CreatedAt = now, ExpiresAt = now + PlayTime,
    };

    // ---- Ortak sorgular ----

    static IEnumerable<int> Ids(string wordIds) => wordIds.Split(',').Select(int.Parse);
    static IQueryable<Duel> Between(GameDbContext db, int x, int y) =>
        db.Duels.Where(d => (d.ChallengerId == x && d.OpponentId == y) || (d.ChallengerId == y && d.OpponentId == x));
    static Task<Duel?> MineAsync(GameDbContext db, int id, int me) =>
        db.Duels.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && (d.ChallengerId == me || d.OpponentId == me));

    static async Task<List<Word>> WordsAsync(GameDbContext db, Duel d)
    {
        var order = Ids(d.WordIds).ToList();
        return (await db.Words.AsNoTracking().Where(w => order.Contains(w.Id)).ToListAsync()).OrderBy(w => order.IndexOf(w.Id)).ToList();
    }

    /// <summary>Süresi dolan düelloları kapatır; kimse kaybetmiş sayılmaz. Listede ve arka plan işinde çağrılır.</summary>
    public static async Task CloseExpiredAsync(GameDbContext db, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        await db.Duels.Where(d => d.Status == DuelStatus.Open && d.ExpiresAt < now).ExecuteUpdateAsync(u => u.SetProperty(d => d.Status, DuelStatus.Expired), ct);
    }
    public static async Task PurgeAsync(GameDbContext db, CancellationToken ct = default)
    {
        await CloseExpiredAsync(db, ct);
        var old = DateTime.UtcNow.AddDays(-KeepDays);
        await db.Duels.Where(d => d.CreatedAt < old).ExecuteDeleteAsync(ct);
    }
    public static Task DeletePlayerAsync(GameDbContext db, int id) => db.Duels.Where(d => d.ChallengerId == id || d.OpponentId == id).ExecuteDeleteAsync();
    /// <summary>Arkadaşlık bitince aralarındaki düellolar da silinir.</summary>
    public static Task DeleteBetweenAsync(GameDbContext db, int x, int y) => Between(db, x, y).ExecuteDeleteAsync();

    // ---- Sonuç ----

    /// <summary>Artı: x önde, eksi: y önde, 0: berabere.</summary>
    public static int Compare(DuelResult x, DuelResult y) =>
        x.Unaided != y.Unaided ? x.Unaided.CompareTo(y.Unaided)
        : x.ArticlesRight != y.ArticlesRight ? x.ArticlesRight.CompareTo(y.ArticlesRight)
        : y.DurationMs.CompareTo(x.DurationMs);

    static string? Outcome(Duel d, int me) => d.Status != DuelStatus.Done ? null : d.WinnerId is null ? "draw" : d.WinnerId == me ? "win" : "lose";
    static int HoursLeft(Duel d) => Math.Max(1, (int)Math.Ceiling((d.ExpiresAt - DateTime.UtcNow).TotalHours));
    static bool RematchReady(Duel d, bool taken, DateTime now) =>
        !taken && d.Status == DuelStatus.Done && d.RematchOfId is null && d.DecidedAt + RematchAfter <= now && d.DecidedAt + RematchUntil > now;

    /// <summary>Oyuncu kendi turunu bitirdikten sonra gördüğü sonuç.</summary>
    static async Task<object> ViewAsync(GameDbContext db, Duel d, int me)
    {
        var results = await db.DuelResults.AsNoTracking().Where(r => r.DuelId == d.Id && r.CompletedAt != null).ToListAsync();
        var mine = results.First(r => r.PlayerId == me);
        var theirs = results.FirstOrDefault(r => r.PlayerId != me);
        var otherId = d.ChallengerId == me ? d.OpponentId : d.ChallengerId;
        var other = await db.Players.AsNoTracking().FirstOrDefaultAsync(p => p.Id == otherId);
        var words = await WordsAsync(db, d);
        var (my, their) = (Unpack(mine.Words).ToDictionary(x => x.WordId), theirs is null ? null : Unpack(theirs.Words).ToDictionary(x => x.WordId));
        object? Cell(Dictionary<int, Answer>? a, Word w) => a?.GetValueOrDefault(w.Id) is { } x ? new { ok = !x.Hinted && (!HasArticle(w) || x.Article == w.Article), x.Hinted, x.Article } : null;
        static object? Side(DuelResult? r) => r is null ? null : new { r.Unaided, r.ArticlesRight, r.DurationMs, r.Reaction };
        // Hafıza rövanşı: aynı kelimelerde ilk seferle karşılaştırma
        var before = d.RematchOfId is null ? null : await db.DuelResults.AsNoTracking().Where(r => r.DuelId == d.RematchOfId && r.PlayerId == me).Select(r => (int?)r.Unaided).FirstOrDefaultAsync();
        var taken = await db.Duels.AnyAsync(x => x.RematchOfId == d.Id);
        return new
        {
            d.Id, state = d.Status == DuelStatus.Open ? "waiting" : d.Status, outcome = Outcome(d, me), hoursLeft = HoursLeft(d),
            opponent = other is null ? null : new { other.Name, avatar = Shop.AvatarIcon(other.Avatar) },
            friendId = await FriendshipIdAsync(db, me, otherId), token = d.OpponentId is null ? d.Token : null,
            total = words.Count, nouns = words.Count(HasArticle), mine = Side(mine), theirs = Side(theirs),
            isRematch = d.RematchOfId is not null, before, rematchReady = RematchReady(d, taken, DateTime.UtcNow),
            rematchLater = d.Status == DuelStatus.Done && d.RematchOfId is null && !taken && d.DecidedAt + RematchAfter > DateTime.UtcNow,
            newWords = my.Values.Count(x => x.IsNew),
            words = words.Select(w => new { w.Id, w.Article, w.German, w.Turkish, mine = Cell(my, w), theirs = Cell(their, w) }),
        };
    }

    static async Task<int?> FriendshipIdAsync(GameDbContext db, int me, int? other) => other is null ? null
        : await db.Friendships.Where(f => f.Status == FriendshipStatus.Friends && ((f.PlayerAId == me && f.PlayerBId == other) || (f.PlayerAId == other && f.PlayerBId == me)))
            .Select(f => (int?)f.Id).FirstOrDefaultAsync();

    /// <summary>Turu başlatır ya da kaldığı yerden sürdürür; süre başlayınca işler.</summary>
    static async Task<IResult> PlayAsync(GameDbContext db, Duel d, Player p)
    {
        var now = DateTime.UtcNow;
        var mine = await db.DuelResults.AsNoTracking().FirstOrDefaultAsync(x => x.DuelId == d.Id && x.PlayerId == p.Id);
        if (mine?.CompletedAt is not null) return Results.Conflict(new { error = "Bu düelloda sıranı oynadın.", done = true, d.Id });
        if (d.Status != DuelStatus.Open || d.ExpiresAt < now) return Results.BadRequest(new { error = "Bu düellonun süresi doldu. Yenisini başlat!" });
        if (mine is null)
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "DuelResults" ("DuelId", "PlayerId", "StartedAt", "DurationMs", "Unaided", "ArticlesRight", "HintsUsed", "Words", "Paid")
                VALUES ({d.Id}, {p.Id}, {now}, 0, 0, 0, 0, '', 0) ON CONFLICT DO NOTHING
                """);
            mine = await db.DuelResults.AsNoTracking().FirstAsync(x => x.DuelId == d.Id && x.PlayerId == p.Id);
        }
        var words = await WordsAsync(db, d);
        var ids = words.Select(w => w.Id).ToList();
        var boxes = await db.LearnedWords.AsNoTracking().Where(l => l.PlayerId == p.Id && ids.Contains(l.WordId)).ToDictionaryAsync(l => l.WordId, l => l.Box);
        var otherId = d.ChallengerId == p.Id ? d.OpponentId : d.ChallengerId;
        return Results.Ok(new
        {
            duelId = d.Id, kind = "duel", stage = "Düello", themeIndex = d.Id % 8, d.Seed,
            opponent = await db.Players.Where(x => x.Id == otherId).Select(x => x.Name).FirstOrDefaultAsync(),
            elapsedMs = Math.Max(0, (long)(now - mine.StartedAt).TotalMilliseconds),
            words = words.Select(w => new LevelWordDto(w.Id, w.Cefr, w.Article, w.German, w.Turkish, w.Type, LevelGenerator.ToLetters(w.German),
                                                       boxes.ContainsKey(w.Id), boxes.TryGetValue(w.Id, out var box) && box == 0, ShowMeaning: true)),
            tiles = WordRound.Tiles(words, new Random(d.Seed)),   // iki oyuncuya aynı karolar
        });
    }

    public static void MapDuels(this RouteGroupBuilder api, Func<GameDbContext, Player, Task<object>> playerView)
    {
        var g = api.MapGroup("/duels");

        g.MapGet("", async (HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            ctx.Response.Headers.CacheControl = "private, no-store";
            await CloseExpiredAsync(db);
            var now = DateTime.UtcNow;
            var from = now - RematchUntil - PlayTime - PlayTime;
            var duels = await db.Duels.AsNoTracking().Where(d => (d.ChallengerId == p.Id || d.OpponentId == p.Id) && d.CreatedAt > from)
                .OrderByDescending(d => d.Id).Take(100).ToListAsync();
            var ids = duels.Select(d => d.Id).ToList();
            var results = (await db.DuelResults.AsNoTracking().Where(r => ids.Contains(r.DuelId)).ToListAsync()).ToLookup(r => r.DuelId);
            var others = duels.Select(d => d.ChallengerId == p.Id ? d.OpponentId : d.ChallengerId).OfType<int>().Distinct().ToList();
            var players = await db.Players.AsNoTracking().Where(x => others.Contains(x.Id) && x.Status == PlayerStatus.Active).ToDictionaryAsync(x => x.Id);
            var friends = (await db.Friendships.AsNoTracking().Where(f => f.Status == FriendshipStatus.Friends && (f.PlayerAId == p.Id || f.PlayerBId == p.Id)).ToListAsync())
                .ToDictionary(f => f.PlayerAId == p.Id ? f.PlayerBId : f.PlayerAId, f => f.Id);
            var rematched = duels.Select(d => d.RematchOfId).OfType<int>().ToHashSet();

            var items = new List<object>();
            foreach (var d in duels)
            {
                var otherId = d.ChallengerId == p.Id ? d.OpponentId : d.ChallengerId;
                if (otherId is { } o && !players.ContainsKey(o)) continue;   // engelli hesap
                var mine = results[d.Id].FirstOrDefault(r => r.PlayerId == p.Id);
                var theirsDone = results[d.Id].Any(r => r.PlayerId != p.Id && r.CompletedAt is not null);
                var state = (d.Status, mine) switch
                {
                    (DuelStatus.Open, { CompletedAt: not null }) => "waiting",
                    (DuelStatus.Open, not null) => "started",
                    (DuelStatus.Open, null) => theirsDone ? "your_turn" : null,   // arkadaşı daha oynamadı: henüz haber verilmez
                    (_, { CompletedAt: not null }) => d.Status,
                    _ => null,
                };
                if (state is null) continue;
                var other = otherId is null ? null : players[otherId.Value];
                items.Add(new
                {
                    d.Id, state, friendId = otherId is null ? null : friends.TryGetValue(otherId.Value, out var f) ? f : (int?)null,
                    name = other?.Name, avatar = Shop.AvatarIcon(other?.Avatar), hoursLeft = HoursLeft(d), token = d.OpponentId is null ? d.Token : null,
                    outcome = Outcome(d, p.Id), isNew = d.Status != DuelStatus.Open && mine!.SeenAt is null,
                    isRematch = d.RematchOfId is not null, rematchReady = RematchReady(d, rematched.Contains(d.Id), now),
                });
            }
            return Results.Ok(items);
        });

        // Yeni düello. Aynı arkadaşla açık düello varsa o sürer. friendId yoksa bağlantıyla davet: ilk açan rakip olur.
        g.MapPost("", async (StartRequest req, HttpContext ctx, GameDbContext db, WordCache cache, GameSettings settings) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            await CloseExpiredAsync(db);
            Player? other = null;
            if (req.FriendId is { } fid)
            {
                var f = await db.Friendships.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fid && x.Status == FriendshipStatus.Friends && (x.PlayerAId == p.Id || x.PlayerBId == p.Id));
                var otherId = f is null ? 0 : f.PlayerAId == p.Id ? f.PlayerBId : f.PlayerAId;
                other = await db.Players.AsNoTracking().FirstOrDefaultAsync(x => x.Id == otherId && x.Status == PlayerStatus.Active);
                if (other is null) return Results.NotFound(new { error = "Bu oyuncu artık arkadaş listende değil." });
            }
            await using var tx = await db.Database.BeginTransactionAsync();   // iki dokunuş iki düello açmasın
            var duel = other is not null
                ? await Between(db, p.Id, other.Id).AsNoTracking().FirstOrDefaultAsync(d => d.Status == DuelStatus.Open)
                : await db.Duels.AsNoTracking().FirstOrDefaultAsync(d => d.ChallengerId == p.Id && d.OpponentId == null && d.Status == DuelStatus.Open
                                                                        && !db.DuelResults.Any(r => r.DuelId == d.Id && r.CompletedAt != null));
            if (duel is null)
            {
                if (await db.Duels.CountAsync(d => d.ChallengerId == p.Id && d.Status == DuelStatus.Open) >= MaxOpen)
                    return Results.BadRequest(new { error = $"Aynı anda en fazla {MaxOpen} düello açabilirsin. Önce arkadaşlarının oynamasını bekle." });
                db.Duels.Add(duel = await CreateAsync(db, cache, settings, p, other, DateTime.UtcNow));
                await db.SaveChangesAsync();
            }
            await tx.CommitAsync();
            return await PlayAsync(db, duel, p);
        });

        g.MapPost("/{id:int}/start", async (int id, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            return await MineAsync(db, id, p.Id) is { } d ? await PlayAsync(db, d, p) : Gone();
        });

        // Hafıza rövanşı: 3 gün sonra aynı kelimeler, düello başına bir kez
        g.MapPost("/{id:int}/rematch", async (int id, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            if (await MineAsync(db, id, p.Id) is not { } d) return Gone();
            await using var tx = await db.Database.BeginTransactionAsync();
            var again = await db.Duels.AsNoTracking().FirstOrDefaultAsync(x => x.RematchOfId == id);
            if (again is null)
            {
                if (!RematchReady(d, false, DateTime.UtcNow)) return Results.BadRequest(new { error = "Rövanş, düellodan 3 gün sonra açılır." });
                again = New(p.Id, d.ChallengerId == p.Id ? d.OpponentId : d.ChallengerId, d.WordIds, DateTime.UtcNow);
                again.RematchOfId = id;
                db.Duels.Add(again);
                await db.SaveChangesAsync();
            }
            await tx.CommitAsync();
            return await PlayAsync(db, again, p);
        });

        // Düello bağlantısını açan arkadaş rakip olur; yalnız ilk açan
        g.MapPost("/claim", async (ClaimRequest req, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var now = DateTime.UtcNow;
            var d = await db.Duels.AsNoTracking().FirstOrDefaultAsync(x => x.Token == req.Token);
            if (d is null || d.ChallengerId == p.Id || await FriendshipIdAsync(db, p.Id, d.ChallengerId) is null) return Gone();
            if (d.OpponentId == p.Id) return Results.Ok(new { d.Id });
            await using var tx = await db.Database.BeginTransactionAsync();
            if (await Between(db, p.Id, d.ChallengerId).AsNoTracking().FirstOrDefaultAsync(x => x.Status == DuelStatus.Open && x.ExpiresAt > now) is { } open) return Results.Ok(new { open.Id });
            var won = await db.Duels.Where(x => x.Id == d.Id && x.OpponentId == null && x.Status == DuelStatus.Open && x.ExpiresAt > now)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.OpponentId, p.Id));
            await tx.CommitAsync();
            return won == 1 ? Results.Ok(new { d.Id }) : Gone();
        }).RequireRateLimiting("auth");

        g.MapPost("/{id:int}/complete", async (int id, CompleteRequest req, HttpContext ctx, GameDbContext db, DailyGoals daily, GameSettings settings) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            if (await MineAsync(db, id, p.Id) is not { } found) return Gone();
            var words = await WordsAsync(db, found);
            var now = DateTime.UtcNow;
            await using var tx = await db.Database.BeginTransactionAsync();   // iki oyuncu aynı anda bitirirse sırayla işlenir
            await db.Entry(p).ReloadAsync();
            var d = await db.Duels.FirstAsync(x => x.Id == id);
            var results = await db.DuelResults.Where(r => r.DuelId == id).ToListAsync();
            if (results.FirstOrDefault(r => r.PlayerId == p.Id) is not { } mine) return Results.BadRequest(new { error = "Bu düelloya başlanmamış." });
            if (mine.CompletedAt is not null)   // cevap yolda kaybolduysa kayıtlı sonuç döner
                return Results.Ok(new { result = await ViewAsync(db, d, p.Id), coins = 0, player = await playerView(db, p) });
            var (sent, error) = WordRound.Check(words, req.Results, req.DurationMs, mine.StartedAt, now);
            if (error is not null) return Results.BadRequest(new { error });

            bool ArticleRight(Word w) => HasArticle(w) && sent[w.Id].Article == w.Article;
            var (repeats, fresh) = await WordRound.LearnAsync(db, p.Id, words,
                w => SpacedRepetition.IsHard(sent[w.Id].Hinted, sent[w.Id].Seconds) || (HasArticle(w) && !ArticleRight(w)), now);
            mine.CompletedAt = now;
            mine.DurationMs = req.DurationMs;
            mine.Unaided = WordRound.Unaided(words, sent, mine.HintsUsed);
            mine.ArticlesRight = words.Count(ArticleRight);
            mine.Words = Pack(words.Select(w => new Answer(w.Id, sent[w.Id].Hinted,
                ArticleQuizService.Articles.Contains(sent[w.Id].Article) ? sent[w.Id].Article : null, fresh.Contains(w.Id))));
            // Altın günde ilk birkaç düelloda; düello sınırsız oynanır
            var dayStart = daily.StartOfDayUtc(daily.Today(now));
            mine.Paid = await db.DuelResults.CountAsync(r => r.PlayerId == p.Id && r.Paid && r.CompletedAt >= dayStart) < settings.Int("duel.paidPerDay");
            var coins = mine.Paid ? settings.Int("duel.coins") : 0;
            p.LastPlayedAt = now;

            if (results.FirstOrDefault(r => r.PlayerId != p.Id && r.CompletedAt is not null) is { } theirs)
            {
                // Süresi dolmuş olsa da internetsiz oynanan sonuç sonradan gelebilir: ikisi de oynadıysa sonuç bellidir
                var c = Compare(mine, theirs);
                (d.Status, d.DecidedAt, d.WinnerId) = (DuelStatus.Done, now, c == 0 ? null : c > 0 ? p.Id : theirs.PlayerId);
                mine.SeenAt = now;
                theirs.SeenAt = null;
                var prize = settings.Int("duel.winCoins");
                if (c > 0 && mine.Paid) coins += prize;
                if (c < 0 && theirs.Paid) await db.Players.Where(x => x.Id == theirs.PlayerId).ExecuteUpdateAsync(u => u.SetProperty(x => x.Coins, x => x.Coins + prize));
            }
            else if (d.Status == DuelStatus.Open) d.ExpiresAt = now + PlayTime;   // arkadaşının 48 saati şimdi başlar
            p.Coins += coins;
            var goal = await daily.OnLevelCompletedAsync(db, p, words.Count, repeats: repeats);   // seri ve günlük hedef için bir bölüm sayılır
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(new { result = await ViewAsync(db, d, p.Id), coins, daily = goal, player = await playerView(db, p) });
        });

        g.MapGet("/{id:int}", async (int id, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            ctx.Response.Headers.CacheControl = "private, no-store";
            if (await MineAsync(db, id, p.Id) is not { } d) return Gone();
            if (!await db.DuelResults.AnyAsync(r => r.DuelId == id && r.PlayerId == p.Id && r.CompletedAt != null))
                return Results.BadRequest(new { error = "Sonucu görmek için önce sen oyna." });
            if (d.Status != DuelStatus.Open)
                await db.DuelResults.Where(r => r.DuelId == id && r.PlayerId == p.Id && r.SeenAt == null).ExecuteUpdateAsync(u => u.SetProperty(r => r.SeenAt, DateTime.UtcNow));
            return Results.Ok(await ViewAsync(db, d, p.Id));
        });

        // Serbest mesaj yok, sadece hazır tepkiler
        g.MapPost("/{id:int}/reaction", async (int id, ReactionRequest req, HttpContext ctx, GameDbContext db) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            if (!Reactions.Contains(req.Emoji)) return Results.BadRequest(new { error = "Hazır tepkilerden birini seç." });
            return await db.DuelResults.Where(r => r.DuelId == id && r.PlayerId == p.Id && r.CompletedAt != null)
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Reaction, req.Emoji)) == 1 ? Results.NoContent() : Gone();
        });
    }

    static IResult Gone() => Results.NotFound(new { error = "Bu düello artık yok ya da başkası kabul etti." });
}
