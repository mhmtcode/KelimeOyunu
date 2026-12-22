using KelimeOyunu.Models;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-22: bölüm puanı sunucuda hesaplanır. İstemciden sadece kelimelerin bulunma anları
/// (combo için) ve toplam süre gelir; bunlar sunucunun ölçtüğü süreyle sınırlanır.
///  • Kelime puanı = harf puanları × 10 × combo çarpanı (oyundaki hesapla aynı).
///  • Combo: bir önceki kelimenin penceresi kapandıktan sonra 12 sn içinde bulunan kelime, en fazla ×2.
///  • Süre, sunucunun gördüğü süreden uzun olamaz ve harf başına 0,15 sn'den kısa olamaz.
///  • Yıldız (KEL-84): bölümü bitirmek, ipucu satın almamak ve en fazla 2 yanlış deneme birer yıldızdır. Süre etkilemez.
///    Satın alınan ipuçlarını sunucu sayar (istemcinin söylediğinden az olamaz).
/// </summary>
public static class ScoreCalculator
{
    public const int ComboWindowMs = 14_600;   // 12 sn + bulunan kelimenin penceresi (2,6 sn) süresi: pencere açıkken kombo süresi işlemez (KEL-81)
    public const int MaxWrongForStar = 2;
    const int MinMsPerLetter = 80;        // bundan hızlı bulunan kelimeye combo verilmez
    const int MinTotalMsPerLetter = 150;  // bölümün en kısa makul süresi
    const int ClockToleranceMs = 5_000;   // istemci ile sunucu saati arasındaki pay

    public record Result(int Score, int Stars, int Coins, int LevelBonus, int SpeedBonus, int WordPoints, string? Error = null,
                                int RecallBonus = 0);

    public static Result Calculate(int level, IReadOnlyList<int> sessionIds, IReadOnlyDictionary<int, Word> words,
                                   IReadOnlyList<WordResultInput>? results, int clientSeconds, int hintsUsed, TimeSpan serverElapsed,
                                   ScoreRules? rules = null, int recalledWords = 0, IReadOnlySet<int>? doubled = null, int wrongTries = 0)
    {
        static Result Fail(string e) => new(0, 0, 0, 0, 0, 0, e);
        var elapsedMs = (long)serverElapsed.TotalMilliseconds;
        var byId = (results ?? []).GroupBy(r => r.WordId).ToDictionary(g => g.Key, g => g.First());

        if (sessionIds.Count == 0 || sessionIds.Any(id => !words.ContainsKey(id)))
            return Fail("Bölüm kelimeleri bulunamadı. Bölümü yeniden başlat.");
        if (byId.Keys.Any(id => !sessionIds.Contains(id)))
            return Fail("Bu bölümde olmayan bir kelime gönderildi.");

        // Bulunma sırası: istemcinin verdiği anlara göre; anı olmayanlar sona
        var solved = sessionIds.Select(id => (Id: id, At: byId.TryGetValue(id, out var r) ? r.SolvedAtMs : null))
                               .OrderBy(x => x.At ?? long.MaxValue).ToList();
        if (solved.Any(x => x.At is < 0 || x.At > elapsedMs + ClockToleranceMs))
            return Fail("Bölüm süresi geçersiz.");

        int wordPoints = 0, combo = 0;
        long? last = null;
        foreach (var (id, at) in solved)
        {
            var w = words[id];
            var letters = LevelGenerator.ToLetters(w.German);
            var basePts = letters.Sum(LevelGenerator.PointsFor) * 10;
            if (at is { } t && last is { } prev)
            {
                var gap = t - prev;
                combo = gap < ComboWindowMs && gap >= letters.Length * MinMsPerLetter ? combo + 1 : 0;
            }
            else combo = 0;
            if (at is not null) last = at;
            var pts = (int)Math.Round(basePts * (1 + Math.Min(combo, 4) * 0.25));
            wordPoints += doubled?.Contains(id) == true ? pts * 2 : pts;   // KEL-82: artikel avında doğru artikel
        }

        var totalLetters = solved.Sum(x => words[x.Id].German.Length);
        var minSeconds = (int)Math.Ceiling(totalLetters * MinTotalMsPerLetter / 1000.0);
        var lastSolvedSeconds = (int)Math.Ceiling((solved.Max(x => x.At) ?? 0) / 1000.0);
        var maxSeconds = (int)Math.Ceiling((elapsedMs + ClockToleranceMs) / 1000.0);
        var seconds = Math.Clamp(Math.Max(clientSeconds, Math.Max(minSeconds, lastSolvedSeconds)), 0, Math.Max(maxSeconds, minSeconds));

        var stars = 1 + (hintsUsed == 0 ? 1 : 0) + (wrongTries <= MaxWrongForStar ? 1 : 0);
        rules ??= new ScoreRules();   // KEL-60: katsayılar panelden değiştirilebilir
        var levelBonus = rules.LevelBonusBase + level * rules.LevelBonusPerLevel;
        var speedBonus = Math.Max(0, rules.SpeedBonusMax - seconds);
        var recallBonus = Math.Clamp(recalledWords, 0, sessionIds.Count) * rules.RecallBonus;   // KEL-79
        var score = wordPoints + levelBonus + speedBonus + stars * 20 + recallBonus;
        var coins = 10 + stars * 5 + sessionIds.Count;
        return new Result(score, stars, coins, levelBonus, speedBonus, wordPoints, RecallBonus: recallBonus);
    }
}

/// <summary>Hesap için gereken alanlar (Program.cs'deki WordResult'tan bağımsız, test edilebilir).</summary>
public record WordResultInput(int WordId, long? SolvedAtMs);
