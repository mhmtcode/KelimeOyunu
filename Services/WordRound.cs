using KelimeOyunu.Data;
using KelimeOyunu.Models;

namespace KelimeOyunu.Services;

public record RoundWord(int WordId, bool Hinted, int Seconds, string? Article = null);

/// <summary>Günün bulmacası (KEL-86) ile düellonun (KEL-141) ortak kısmı: herkese aynı kelimeler, tek deneme, süre ölçümü.</summary>
public static class WordRound
{
    public const int MinLetters = 3, MaxLetters = 7;
    public const int MaxTotalLetters = 26;      // küçük telefonda da rahat sığar
    const int MinMsPerLetter = 80;              // bundan hızlı sonuç kabul edilmez

    /// <summary>Sıradaki kelime için kalan harf; sonraki kelimelerin her birine 4 harf ayrılır.</summary>
    public static int Room(IEnumerable<Word> chosen, int wordsAfter) =>
        Math.Min(MaxLetters, MaxTotalLetters - chosen.Sum(w => w.German.Length) - wordsAfter * 4);

    public static bool Fits(Word w, IReadOnlyCollection<Word> chosen, int wordsAfter) =>
        w.German.Length >= MinLetters && w.German.Length <= Room(chosen, wordsAfter) && w.German.All(char.IsLetter)
        && chosen.All(c => !c.German.Equals(w.German, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<TileDto> Tiles(IEnumerable<Word> words, Random rnd)
    {
        var letters = words.SelectMany(w => LevelGenerator.ToLetters(w.German)).ToArray();
        rnd.Shuffle(letters);
        return letters.Select((l, i) => new TileDto(i, l, LevelGenerator.PointsFor(l)));
    }

    /// <summary>Sonucu kontrol eder. Süreyi oyun ölçer (bağlantı koparsa sonuç sonradan da gelebilir); sunucu alt ve üst sınıra bakar.</summary>
    public static (Dictionary<int, RoundWord> Results, string? Error) Check(IReadOnlyList<Word> words, IEnumerable<RoundWord>? sent, int durationMs, DateTime startedAt, DateTime now)
    {
        var results = (sent ?? []).GroupBy(r => r.WordId).ToDictionary(x => x.Key, x => x.First());
        if (words.Any(w => !results.ContainsKey(w.Id))) return (results, "Bütün kelimeler bulunmadı.");
        var max = (long)(now - startedAt).TotalMilliseconds + 5_000;
        var min = words.Sum(w => w.German.Length) * (long)MinMsPerLetter;
        return (results, durationMs < min || durationMs > max ? "Süre geçersiz." : null);
    }

    /// <summary>İpucusuz bulunan kelime sayısı; altınla alınan ipucunu sunucu da sayar.</summary>
    public static int Unaided(IReadOnlyList<Word> words, IReadOnlyDictionary<int, RoundWord> results, int hintsBought) =>
        words.Count - Math.Max(words.Count(w => results[w.Id].Hinted), Math.Min(hintsBought, 1));

    /// <summary>Kelimeleri sözlüğe ve tekrar listesine işler. Altın kademeye sayılan tekrarları ve ilk kez görülen kelimeleri döner.</summary>
    public static async Task<(int Repeats, HashSet<int> Fresh)> LearnAsync(GameDbContext db, int playerId, IEnumerable<Word> words, Func<Word, bool> isHard, DateTime now)
    {
        var (repeats, fresh) = (0, new HashSet<int>());
        foreach (var w in words)
        {
            var lw = await db.LearnedWords.FindAsync(playerId, w.Id);
            if (lw is null)
            {
                db.LearnedWords.Add(lw = new LearnedWord { PlayerId = playerId, WordId = w.Id });
                fresh.Add(w.Id);
            }
            var hard = isHard(w);
            if (DailyGoals.IsRepeat(lw, hard, now)) repeats++;
            lw.TimesFound++;
            lw.LastSeen = now;
            SpacedRepetition.Apply(lw, hard, now);
        }
        return (repeats, fresh);
    }
}
