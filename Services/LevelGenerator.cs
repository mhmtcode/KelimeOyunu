using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

public record TileDto(int Id, string Letter, int Points);
public record LevelWordDto(int Id, string Cefr, string? Article, string German, string Turkish, string Type,
                           string[] Letters, bool IsReview);
public record LevelDto(int Level, string Stage, int ThemeIndex, bool ShowClues,
                       Dictionary<string, int> Mix, List<LevelWordDto> Words, List<TileDto> Tiles);

/// <summary>
/// Bölüm üretici. Bölüm numarası büyüdükçe:
///  - kelime sayısı ve kelime uzunluğu artar,
///  - A1 oranı azalır, A2 / B1 / B2 oranı artar (ama her bölümde kolay kelime de kalır).
/// Karolar = bölümdeki kelimelerin harflerinin tamamı. Böylece oyuncu hiçbir zaman
/// "harf kalmadı" diye tıkanmaz: her doğru kelime kalan kelimeleri hâlâ mümkün bırakır.
/// </summary>
public class LevelGenerator(GameDbContext db)
{
    // Almanca harf frekansına göre karo puanları (sık harf = az puan)
    private static readonly Dictionary<char, int> LetterPoints = new()
    {
        ['E'] = 1, ['N'] = 1, ['S'] = 1, ['I'] = 1, ['R'] = 1, ['T'] = 1, ['U'] = 1, ['A'] = 1, ['D'] = 1,
        ['H'] = 2, ['G'] = 2, ['L'] = 2, ['O'] = 2,
        ['M'] = 3, ['B'] = 3, ['W'] = 3, ['Z'] = 3,
        ['C'] = 4, ['F'] = 4, ['K'] = 4, ['P'] = 4,
        ['Ä'] = 6, ['J'] = 6, ['Ü'] = 6, ['V'] = 6,
        ['Ö'] = 8, ['X'] = 8, ['ß'] = 8, ['Q'] = 10, ['Y'] = 10,
    };

    public static int PointsFor(string letter) =>
        letter.Length == 1 && LetterPoints.TryGetValue(letter[0], out var p) ? p : 2;

    /// <summary>Almanca büyük harfe çevirir; ß olduğu gibi kalır (SS'e dönüşmez).</summary>
    public static string[] ToLetters(string german) =>
        german.Select(c => c == 'ß' ? "ß" : char.ToUpperInvariant(c).ToString()).ToArray();

    public static string StageName(int level) => level switch
    {
        <= 10 => "A1 · Başlangıç",
        <= 20 => "A1–A2 · Temel",
        <= 35 => "A2–B1 · Günlük Hayat",
        <= 50 => "B1 · DTZ Hazırlık",
        _ => "B1–B2 · İleri"
    };

    /// <summary>Bölüme göre seviye karışımı (yüzde).</summary>
    public static Dictionary<string, int> MixFor(int level) => level switch
    {
        <= 10 => new() { ["A1"] = 100 },
        <= 20 => new() { ["A1"] = 65, ["A2"] = 35 },
        <= 35 => new() { ["A1"] = 25, ["A2"] = 50, ["B1"] = 25 },
        <= 50 => new() { ["A1"] = 10, ["A2"] = 30, ["B1"] = 50, ["B2"] = 10 },
        <= 70 => new() { ["A2"] = 20, ["B1"] = 50, ["B2"] = 30 },
        _ => new() { ["A2"] = 15, ["B1"] = 40, ["B2"] = 45 }
    };

    public static int WordCountFor(int level) => level switch
    {
        <= 3 => 3,
        <= 12 => 4,
        <= 30 => 5,
        _ => 6
    };

    public static int MaxWordLength(int level) => Math.Min(4 + (level + 1) / 2, 12);
    public static int MaxTotalLetters(int level) => Math.Min(12 + level, 30);

    public async Task<LevelDto> GenerateAsync(int level, int? playerId)
    {
        var rng = new Random(Environment.TickCount ^ level * 7919);
        var mix = MixFor(level);
        var wordCount = WordCountFor(level);
        var maxLen = MaxWordLength(level);
        var maxTotal = MaxTotalLetters(level);

        var learned = playerId is null
            ? new Dictionary<int, int>()
            : await db.LearnedWords.Where(l => l.PlayerId == playerId)
                                   .ToDictionaryAsync(l => l.WordId, l => l.TimesFound);

        var pool = await db.Words.Where(w => mix.Keys.Contains(w.Cefr)).ToListAsync();
        pool = pool.Where(w => w.German.Length >= 2 && w.German.Length <= maxLen).ToList();

        // Hangi seviyeden kaç kelime? (oranlı dağılım, en az 1 kolay kelime)
        var plan = new List<string>();
        foreach (var (cefr, pct) in mix.OrderBy(k => k.Key))
            plan.AddRange(Enumerable.Repeat(cefr, (int)Math.Round(wordCount * pct / 100.0)));
        while (plan.Count < wordCount) plan.Add(mix.MaxBy(k => k.Value).Key);
        while (plan.Count > wordCount) plan.RemoveAt(plan.Count - 1);

        var chosen = new List<Word>();
        var totalLetters = 0;
        var reviewUsed = false;

        foreach (var cefr in plan)
        {
            var candidates = pool.Where(w => w.Cefr == cefr && chosen.All(c => c.Id != w.Id)
                                             && totalLetters + w.German.Length <= maxTotal).ToList();
            if (candidates.Count == 0)
                candidates = pool.Where(w => chosen.All(c => c.Id != w.Id)
                                             && totalLetters + w.German.Length <= maxTotal).ToList();
            if (candidates.Count == 0) break;

            // Öğrenme: çoğunlukla yeni kelimeler, bölüm başına 1 tekrar kelimesi
            var fresh = candidates.Where(w => !learned.ContainsKey(w.Id)).ToList();
            var review = candidates.Where(w => learned.ContainsKey(w.Id)).OrderBy(w => learned[w.Id]).ToList();
            Word pick;
            if (!reviewUsed && review.Count > 0 && (fresh.Count == 0 || rng.NextDouble() < 0.35))
            {
                pick = review[rng.Next(Math.Min(5, review.Count))];
                reviewUsed = true;
            }
            else
            {
                var list = fresh.Count > 0 ? fresh : candidates;
                // Artikel öğrenmek için isimlere öncelik (~%60)
                var nouns = list.Where(w => w.Type == "N").ToList();
                if (nouns.Count > 0 && rng.NextDouble() < 0.6) list = nouns;
                pick = list[rng.Next(list.Count)];
            }

            chosen.Add(pick);
            totalLetters += pick.German.Length;
        }

        // Kısa kelimeler üstte, uzunlar altta (referans türdeki gibi merdiven görünüm)
        chosen = chosen.OrderBy(w => w.German.Length).ThenBy(_ => rng.Next()).ToList();

        var words = chosen.Select(w => new LevelWordDto(w.Id, w.Cefr, w.Article, w.German, w.Turkish, w.Type,
                                                         ToLetters(w.German), learned.ContainsKey(w.Id))).ToList();

        var letters = words.SelectMany(w => w.Letters).OrderBy(_ => rng.Next()).ToList();
        var tiles = letters.Select((l, i) => new TileDto(i, l, PointsFor(l))).ToList();

        return new LevelDto(level, StageName(level), (level - 1) % 8, level <= 3, mix, words, tiles);
    }
}
