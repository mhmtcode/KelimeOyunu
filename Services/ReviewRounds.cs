using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-88: sözlükten başlatılan kısa tekrar turu. Zorlanılan ve tekrar zamanı gelen kelimelerden 10 soru:
/// Türkçesini seç, artikelini seç, dinle ve bul. Doğru cevap istemciye gönderilmez, her cevap sunucuda kontrol edilir.
/// </summary>
public static class ReviewRounds
{
    public const int MinWords = 3;
    public const int Options = 4;

    /// <summary>Bir soru. Choices: seçeneklerin kelime numaraları (artikel sorusunda boş).</summary>
    public sealed record Question(int WordId, string Kind, int[] Choices);

    public sealed record StartRequest(bool Listen, int[]? WordIds = null);   // WordIds: düelloda zorlanılan kelimeler (KEL-142)
    public sealed record AnswerRequest(int WordId, string? Answer);

    public static string Pack(IEnumerable<Question> qs) => string.Join(';', qs.Select(q => $"{q.WordId}:{q.Kind}:{string.Join('|', q.Choices)}"));
    public static List<Question> Unpack(string s) => s.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':'))
        .Select(x => new Question(int.Parse(x[0]), x[1], x[2].Split('|', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray())).ToList();

    /// <summary>
    /// Önce tekrar zamanı gelenler (zorlanılanlar en önde), sonra en az öğrenilmiş olanlar.
    /// </summary>
    public static List<LearnedWord> Pick(IEnumerable<LearnedWord> learned, int size, DateTime now, Random rnd) =>
        learned.OrderBy(l => l.NextReview <= now ? 0 : 1).ThenBy(l => l.Box).ThenByDescending(l => l.HardCount).ThenBy(_ => rnd.Next())
               .Take(size).OrderBy(_ => rnd.Next()).ToList();

    static readonly char[] Separators = [',', '/', ';', '(', ')'];
    static HashSet<string> Meanings(Word w) => w.Turkish.ToLowerInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();

    /// <summary>Yanlış seçenekler: aynı tür ve seviyeden, anlamı ve yazılışı doğru cevapla çakışmayan kelimeler.</summary>
    public static int[] Choices(Word word, IReadOnlyCollection<Word> all, string kind, Random rnd)
    {
        var taken = Meanings(word);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { word.German };
        var picked = new List<int> { word.Id };
        var pool = all.Where(w => w.Id != word.Id && w.Type == word.Type)
            .OrderBy(w => w.Cefr == word.Cefr ? 0 : 1)
            // Dinlemede benzer uzunluk, anlamda aynı konu: seçenekler ilk bakışta elenmesin
            .ThenBy(w => kind == "listen" ? Math.Abs(w.German.Length - word.German.Length) / 2 : w.Topic is not null && w.Topic == word.Topic && rnd.Next(3) > 0 ? 0 : 1)
            .ThenBy(_ => rnd.Next());
        foreach (var w in pool)
        {
            if (picked.Count == Options) break;
            var m = Meanings(w);
            if (m.Overlaps(taken) || !names.Add(w.German)) continue;
            taken.UnionWith(m);
            picked.Add(w.Id);
        }
        return picked.OrderBy(_ => rnd.Next()).ToArray();
    }

    static bool HasArticle(Word w) => w.Article is not null && ArticleQuizService.Articles.Contains(w.Article);

    public static List<Question> Build(IReadOnlyList<Word> words, IReadOnlyCollection<Word> all, bool listen, Random rnd)
    {
        var list = new List<Question>();
        var turn = rnd.Next(3);
        foreach (var w in words)
        {
            // Tipler sırayla döner: hepsi turda aşağı yukarı eşit gelir
            var kind = (turn++ % 3) switch { 0 when HasArticle(w) => "article", 1 when listen => "listen", _ => "meaning" };
            list.Add(new Question(w.Id, kind, kind == "article" ? [] : Choices(w, all, kind, rnd)));
        }
        return list;
    }

    static object View(Question q, IReadOnlyDictionary<int, Word> words)
    {
        var w = words[q.WordId];
        return q.Kind switch
        {
            "article" => new { wordId = w.Id, kind = q.Kind, german = (string?)w.German, turkish = (string?)w.Turkish, article = (string?)null, options = Array.Empty<object>() },
            // Dinlemede yazı ekrana gelmez, sadece seslendirilir
            "listen" => new { wordId = w.Id, kind = q.Kind, german = (string?)w.German, turkish = (string?)null, article = (string?)w.Article, options = q.Choices.Select(c => (object)new { id = c, text = words[c].German }).ToArray() },
            _ => new { wordId = w.Id, kind = q.Kind, german = (string?)w.German, turkish = (string?)null, article = (string?)w.Article, options = q.Choices.Select(c => (object)new { id = c, text = words[c].Turkish }).ToArray() },
        };
    }

    public static void MapReviewRounds(this RouteGroupBuilder me, Func<GameDbContext, Player, Task<object>> playerView)
    {
        me.MapPost("/review", async (StartRequest req, HttpContext ctx, GameDbContext db, GameSettings settings, WordCache cache) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            var active = await cache.GetAsync();
            var now = DateTime.UtcNow;
            var learned = (await db.LearnedWords.AsNoTracking().Where(l => l.PlayerId == p.Id).ToListAsync()).Where(l => active.ById.ContainsKey(l.WordId)).ToList();
            if (req.WordIds is { Length: > 0 } only) learned = learned.Where(l => only.Contains(l.WordId)).ToList();
            if (learned.Count < (req.WordIds is { Length: > 0 } ? 1 : MinWords)) return Results.BadRequest("Tekrar turu için önce birkaç kelime bul.");
            var words = Pick(learned, settings.Int("review.size"), now, Random.Shared).Select(l => active.ById[l.WordId]).ToList();
            var questions = Build(words, active.ById.Values.ToList(), req.Listen, Random.Shared);
            // Yarım kalmış turlar bir işe yaramaz; bitenler günlük ödül sınırı için 2 gün durur
            await db.ReviewRounds.Where(r => r.PlayerId == p.Id && (r.CompletedAt == null || r.CompletedAt < now.AddDays(-2))).ExecuteDeleteAsync();
            var round = new ReviewRound { Id = Auth.NewToken(), PlayerId = p.Id, Questions = Pack(questions), StartedAt = now };
            db.ReviewRounds.Add(round);
            await db.SaveChangesAsync();
            return Results.Ok(new { roundId = round.Id, questions = questions.Select(q => View(q, active.ById)) });
        });

        me.MapPost("/review/{id}/answer", async (string id, AnswerRequest req, HttpContext ctx, GameDbContext db, GameSettings settings, WordCache cache, DailyGoals daily) =>
        {
            if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
            await using var tx = await db.Database.BeginTransactionAsync();
            var round = await db.ReviewRounds.FirstOrDefaultAsync(r => r.Id == id && r.PlayerId == p.Id);
            if (round is null) return Results.NotFound("Tekrar turu bulunamadı.");
            if (round.CompletedAt is not null) return Results.BadRequest("Bu tur bitti.");
            var questions = Unpack(round.Questions);
            var index = round.Answered;
            if (index >= questions.Count || questions[index].WordId != req.WordId) return Results.BadRequest("Bu soru zaten cevaplandı.");
            var q = questions[index];
            var word = (await cache.GetAsync()).ById.GetValueOrDefault(q.WordId) ?? await db.Words.AsNoTracking().FirstOrDefaultAsync(w => w.Id == q.WordId);
            if (word is null) return Results.BadRequest("Bu kelime artık yok.");

            var right = q.Kind == "article" ? word.Article! : word.Id.ToString();
            var answer = (req.Answer ?? "").Trim();
            if (q.Kind == "article" ? !ArticleQuizService.Articles.Contains(answer) : !q.Choices.Any(c => c.ToString() == answer))
                return Results.BadRequest("Seçeneklerden birini seç.");
            var ok = answer == right;

            // Aralıklı tekrar. Zamanı gelmemiş kelimeyi bilmek kutuyu ilerletmez (aynı gün üst üste tur açıp 5. kutuya çıkılmasın)
            var now = DateTime.UtcNow;
            int before = 0, box = 0;
            var gold = 0;
            if (await db.LearnedWords.FindAsync(p.Id, q.WordId) is { } lw)
            {
                before = lw.Box;
                if (DailyGoals.IsRepeat(lw, !ok, now)) gold = await daily.OnRepeatAsync(db, p, now);
                if (!ok || lw.NextReview <= now) SpacedRepetition.Apply(lw, hard: !ok, now);
                lw.LastSeen = now;
                box = lw.Box;
            }
            round.Answered++;
            if (ok) round.Correct++;
            var finished = round.Answered == questions.Count;
            var paid = true;
            if (finished)
            {
                // Altın günde ilk birkaç turda verilir: tekrar her zaman serbest, ama altın kasmak için değil
                var since = now.AddHours(-24);
                paid = await db.ReviewRounds.CountAsync(r => r.PlayerId == p.Id && r.CompletedAt > since && r.CoinsEarned > 0) < settings.Int("review.paidRounds");
                round.CompletedAt = now;
                round.CoinsEarned = paid ? round.Correct * settings.Int("review.coinsPerCorrect") : 0;
                p.Coins += round.CoinsEarned;
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Ok(new
            {
                ok, right, finished, correct = round.Correct, total = questions.Count, coins = round.CoinsEarned, paid, goldReward = gold, before, box,
                word = new { word.Id, word.Article, word.German, word.Turkish },
                player = finished || gold > 0 ? await playerView(db, p) : null,
            });
        });
    }
}
