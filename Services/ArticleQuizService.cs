using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-17: artikel bonus turu. Her N bölümde bir (quiz.every), oyuncunun o ana kadar bulduğu isimlerden
/// kısa bir der/die/das testi. Doğru artikeller istemciye gönderilmez; her cevap sunucuda kontrol edilir.
/// Yanlış bilinen kelime aralıklı tekrarda 0. kutuya düşer ve sonraki bölümlerde tekrar gelir.
/// </summary>
public sealed class ArticleQuizService(GameSettings settings)
{
    public const int MinNouns = 3;
    public static readonly string[] Articles = ["der", "die", "das"];

    public bool IsQuizLevel(int level)
    {
        var every = settings.Int("quiz.every");
        return every > 0 && level > 0 && level % every == 0;
    }

    /// <summary>Bölüm sonunda tur önerilsin mi? (bu bölüm için tur yapılmadı ve yeterli isim var)</summary>
    public async Task<bool> IsAvailableAsync(GameDbContext db, int playerId, int level) =>
        IsQuizLevel(level)
        && !await db.ArticleQuizzes.AnyAsync(q => q.PlayerId == playerId && q.LevelNo == level)
        && await NounQuery(db, playerId).CountAsync() >= MinNouns;

    private static IQueryable<LearnedWord> NounQuery(GameDbContext db, int playerId) =>
        db.LearnedWords.Where(l => l.PlayerId == playerId && l.Word!.Article != null
                                   && (l.Word.Article == "der" || l.Word.Article == "die" || l.Word.Article == "das"));

    /// <summary>Turu başlatır. Önce bu bölümde bulunan isimler, sonra zorlanılan / az tekrar edilenler, kalanı rastgele.</summary>
    public async Task<(ArticleQuiz? Quiz, List<Word> Words, string? Error)> StartAsync(GameDbContext db, Player p, int level)
    {
        if (!IsQuizLevel(level)) return (null, [], "Bu bölümde bonus tur yok.");
        if (!await db.LevelResults.AnyAsync(r => r.PlayerId == p.Id && r.LevelNo == level)) return (null, [], "Önce bölümü bitir.");
        if (await db.ArticleQuizzes.AnyAsync(q => q.PlayerId == p.Id && q.LevelNo == level)) return (null, [], "Bu bölümün bonus turu zaten oynandı.");

        var size = settings.Int("quiz.size");
        var lastSession = await db.LevelSessions.Where(s => s.PlayerId == p.Id && s.LevelNo == level && s.CompletedAt != null)
            .OrderByDescending(s => s.CompletedAt).Select(s => s.WordIds).FirstOrDefaultAsync();
        var fresh = (lastSession ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();

        var pool = await NounQuery(db, p.Id).Select(l => new { l.WordId, l.Box, l.HardCount }).ToListAsync();
        if (pool.Count < MinNouns) return (null, [], "Bonus tur için henüz yeterli isim yok.");
        var rnd = Random.Shared;
        var pick = pool
            .OrderByDescending(x => fresh.Contains(x.WordId) ? 1 : 0)
            .ThenBy(x => x.Box * 10 - x.HardCount * 5 + rnd.Next(25))   // zorlanılanlar ve az tekrarlananlar önce, biraz rastgele
            .Take(size).Select(x => x.WordId).OrderBy(_ => rnd.Next()).ToList();
        var words = await db.Words.Where(w => pick.Contains(w.Id)).ToDictionaryAsync(w => w.Id);
        var quiz = new ArticleQuiz { Id = Auth.NewToken(), PlayerId = p.Id, LevelNo = level, WordIds = string.Join(',', pick) };
        db.ArticleQuizzes.Add(quiz);
        await db.SaveChangesAsync();
        return (quiz, pick.Select(id => words[id]).ToList(), null);
    }

    public record AnswerResult(bool Ok, string Article, bool Finished, int Correct, int Total, int Coins, int Points, string? Error = null);

    /// <summary>Bir kelimenin cevabı. Son kelime cevaplanınca altın ve puan verilir (SaveChanges çağıran yapar).</summary>
    public async Task<AnswerResult> AnswerAsync(GameDbContext db, Player p, ArticleQuiz q, int wordId, string? article)
    {
        AnswerResult Fail(string e) => new(false, "", false, 0, 0, 0, 0, e);
        if (q.CompletedAt is not null) return Fail("Bu tur bitti.");
        var ids = q.WordIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
        if (!ids.Contains(wordId)) return Fail("Bu kelime turda yok.");
        var answers = ParseAnswers(q.Answers);
        if (answers.ContainsKey(wordId)) return Fail("Bu kelime zaten cevaplandı.");
        var chosen = (article ?? "").Trim().ToLowerInvariant();
        if (!Articles.Contains(chosen)) return Fail("der, die veya das seç.");

        var word = await db.Words.FindAsync(wordId);
        var correctArticle = word?.Article?.ToLowerInvariant() ?? "";
        var ok = chosen == correctArticle;
        answers[wordId] = chosen;
        q.Answers = string.Join(',', answers.Select(a => $"{a.Key}:{a.Value}"));
        if (ok) q.Correct++;
        else if (await db.LearnedWords.FindAsync(p.Id, wordId) is { } lw)
            SpacedRepetition.Apply(lw, hard: true, DateTime.UtcNow);   // yanlış artikel → kelime tekrar gelsin

        var finished = answers.Count == ids.Count;
        if (finished)
        {
            q.CompletedAt = DateTime.UtcNow;
            q.CoinsEarned = q.Correct * settings.Int("quiz.coinsPerCorrect") + (q.Correct == ids.Count ? settings.Int("quiz.perfectBonus") : 0);
            q.PointsEarned = q.Correct * settings.Int("quiz.pointsPerCorrect");
            p.Coins += q.CoinsEarned;
            if (q.PointsEarned > 0)
            {
                p.Score += q.PointsEarned;
                db.ScoreEvents.Add(new ScoreEvent { PlayerId = p.Id, Points = q.PointsEarned, At = DateTime.UtcNow });
            }
        }
        return new AnswerResult(ok, correctArticle, finished, q.Correct, ids.Count, q.CoinsEarned, q.PointsEarned);
    }

    public static Dictionary<int, string> ParseAnswers(string s) =>
        s.Split(',', StringSplitOptions.RemoveEmptyEntries)
         .Select(x => x.Split(':'))
         .Where(x => x.Length == 2 && int.TryParse(x[0], out _))
         .ToDictionary(x => int.Parse(x[0]), x => x[1]);
}
