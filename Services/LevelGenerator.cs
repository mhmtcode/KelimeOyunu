using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

public record TileDto(int Id, string Letter, int Points);
public record LevelWordDto(int Id, string Cefr, string? Article, string German, string Turkish, string Type,
                           string[] Letters, bool IsReview, bool IsHard, bool ShowMeaning);
public record LevelDto(int Level, string Stage, int ThemeIndex, bool ShowClues,
                       Dictionary<string, int> Mix, List<LevelWordDto> Words, List<TileDto> Tiles,
                       string? SessionId = null, string Kind = LevelKinds.Normal,
                       int? TimeLimit = null);

/// <summary>
/// Bölüm üretici. Bölüm numarası büyüdükçe:
///  - kelime sayısı ve kelime uzunluğu artar,
///  - A1 oranı azalır, A2 / B1 / B2 oranı artar (ama her bölümde kolay kelime de kalır).
/// Karolar = bölümdeki kelimelerin harflerinin tamamı. Böylece oyuncu hiçbir zaman
/// "harf kalmadı" diye tıkanmaz: her doğru kelime kalan kelimeleri hâlâ mümkün bırakır.
/// </summary>
public class LevelGenerator(GameDbContext db, GameSettings settings, WordCache cache)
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

    /// <summary>Bu bölümden sonra tek bir kelime harf bütçesinin daha büyük kısmını kullanabilir (KEL-126).</summary>
    private const int LongWordsFrom = 135;

    public static int PointsFor(string letter) =>
        letter.Length == 1 && LetterPoints.TryGetValue(letter[0], out var p) ? p : 2;

    /// <summary>Almanca büyük harfe çevirir; ß olduğu gibi kalır (SS'e dönüşmez).</summary>
    public static string[] ToLetters(string german) =>
        german.Select(c => c == 'ß' ? "ß" : char.ToUpperInvariant(c).ToString()).ToArray();

    /// <summary>Oyun ekranının başlığı: bölümün konu dünyası (KEL-83).</summary>
    public static string StageName(int level) => Worlds.Of(level)?.Name ?? "Sonsuz";
    /// <summary>Renk teması: her dünyanın kendi rengi var; "Sonsuz"da sırayla değişir.</summary>
    public static int ThemeOf(int level) => Worlds.IndexOf(level) is >= 0 and var i ? i : (level - 1) % Worlds.All.Length;

    /// <summary>Oyuncunun o bölümdeki dil seviyesi rozeti (skor tablosu, admin istatistikleri).</summary>
    public static string CefrOf(int level) => level <= 20 ? "A1" : level <= 150 ? "A2" : level <= 300 ? "B1" : "B2";

    /// <summary>
    /// Zorluk eğrisi için "eski numara": A1/A2 aşamaları 2 katına çıkınca kelime uzunluğu ve harf sayısı da
    /// 2 kat yavaş artar, B1 ve sonrası eskisi gibi (35 bölüm kayar).
    /// </summary>
    public static int DifficultyLevel(int level) => level switch
    {
        <= 20 => (level + 1) / 2,                  // 1–20  → 1–10
        <= 40 => 10 + (level - 20 + 1) / 2,        // 21–40 → 11–20
        <= 70 => 20 + (level - 40 + 1) / 2,        // 41–70 → 21–35
        _ => level - 35                            // 71+   → 36+
    };

    /// <summary>Varsayılan seviye karışımı (yüzde). Asıl değer panelden değiştirilebilir (KEL-60, level.mix).</summary>
    public static Dictionary<string, int> MixFor(int level) => level switch
    {
        <= 20 => new() { ["A1"] = 100 },
        <= 60 => new() { ["A1"] = 60, ["A2"] = 40 },
        <= 150 => new() { ["A1"] = 30, ["A2"] = 70 },
        <= 300 => new() { ["A1"] = 15, ["A2"] = 60, ["B1"] = 25 },
        _ => new() { ["A1"] = 5, ["A2"] = 25, ["B1"] = 40, ["B2"] = 30 }
    };

    public static int WordCountFor(int level) => level switch
    {
        <= 3 => 3,
        <= 24 => 4,
        _ => 5
    };

    public static int MaxWordLength(int level) => Math.Min(4 + (DifficultyLevel(level) + 1) / 2, 15);
    public static int MaxTotalLetters(int level) => LetterBudget(level, WordCountFor(level), 36);

    /// <summary>Bölümdeki en fazla harf. Kelime başına en az 4 harf ayrılır, böylece ayardaki kelime sayısı sığar (KEL-80).</summary>
    public static int LetterBudget(int level, int wordCount, int max) =>
        Math.Min(Math.Max(12 + DifficultyLevel(level), wordCount * 4), max);

    /// <summary>
    /// KEL-80: sıradaki kelimenin en fazla uzunluğu. Sonraki her kelime için kısa bir kelimelik yer (4 harf, yetmezse 3) ayrılır;
    /// uzun kelimeler harf bütçesini bitirip bölümü eksik kelimeyle bırakamaz.
    /// </summary>
    public static int LengthCap(int remainingLetters, int remainingWords)
    {
        var reserve = remainingLetters >= remainingWords * 4 ? 4 : 3;
        return remainingLetters - (remainingWords - 1) * reserve;
    }

    /// <summary>
    /// KEL-104: kelime yerlerini seviyelere dağıtır. Toplam her zaman <paramref name="count"/>; tam sayıya bölünmeyen paylar
    /// rastgele dağılır, böylece ortalama ayardaki yüzdeye eşittir (6 kelimede %10 B2 = bölümlerin %60'ında bir B2 kelimesi).
    /// </summary>
    public static List<string> Distribute(IReadOnlyDictionary<string, int> mix, int count, Random rng)
    {
        var plan = new List<string>();
        var sum = mix.Values.Sum();
        // Seviyeler uç uca bir cetvele dizilir, cetvel rastgele kaydırılır; her tam çizgi bir kelimedir
        var pos = rng.Next(sum);
        foreach (var (cefr, pct) in mix.OrderBy(k => k.Key))
        {
            var next = pos + pct * count;
            plan.AddRange(Enumerable.Repeat(cefr, next / sum - pos / sum));
            pos = next;
        }
        return plan;
    }

    /// <summary>
    /// KEL-137: planda eksik kalan zorunlu kolay kelimeleri (<paramref name="missing"/>) diğer yerlerin yerine koyar.
    /// Zorunlu yerler başa gelir (bütçe daralmadan seçilsin), kalanlar zordan kolaya sıralanır.
    /// </summary>
    public static List<string> Reserve(IEnumerable<string> plan, IReadOnlyDictionary<string, int> missing)
    {
        var rest = plan.OrderByDescending(c => c).ToList();
        var required = missing.OrderBy(m => m.Key).SelectMany(m => Enumerable.Repeat(m.Key, m.Value)).Take(rest.Count).ToList();
        // Planda zaten olanlar yerini korur. Olmayanlara, en çok kelimesi olan seviye yer açar (eşitse en zoru);
        // böylece payı az olan seviye (71–85'te %10 B2) tamamen kaybolmaz.
        for (var absent = required.Count(c => !rest.Remove(c)); absent > 0; absent--)
            rest.Remove(rest.GroupBy(c => c).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key);
        return [.. required, .. rest];
    }

    public async Task<LevelDto> GenerateAsync(int level, int? playerId)
    {
        var rng = new Random(Environment.TickCount ^ level * 7919);
        // KEL-60: karışım, kelime sayısı ve harf sınırları panel ayarlarından
        var mix = settings.MixFor(level);
        var wordCount = settings.WordCountFor(level);
        var maxLen = settings.MaxWordLength(level);
        var maxTotal = settings.MaxTotalLetters(level);

        var kind = settings.KindOf(level);   // KEL-82
        if (kind == LevelKinds.Speed) maxLen = Math.Min(maxLen, LevelKinds.SpeedMaxLetters);   // KEL-105
        var topics = Worlds.Of(level)?.Topics ?? [];   // KEL-83
        var topicPercent = settings.Int("level.topicPercent");
        var frequentPercent = settings.Int("level.frequentPercent");   // KEL-122

        var now = DateTime.UtcNow;
        var learned = playerId is null
            ? new Dictionary<int, LearnedWord>()
            : await db.LearnedWords.AsNoTracking().Where(l => l.PlayerId == playerId).ToDictionaryAsync(l => l.WordId);

        var active = await cache.GetAsync();   // sadece aktif kelimeler: pasif kelime çıkmaz (KEL-52)
        // KEL-137: karışımda olmasa bile her bölümde en az bu kadar A1 ve A2 kelimesi
        var easy = settings.EasyWordsFor(level);
        var pool = mix.Keys.Union(easy.Keys).SelectMany(c => active.ByCefr[c]).Where(w => w.German.Length >= 2 && w.German.Length <= maxLen).ToList();

        // Artikel avı: sadece der/die/das alan isimler
        bool Suits(Word w) => kind != LevelKinds.Article || ArticleQuizService.Articles.Contains(w.Article);
        pool = pool.Where(Suits).ToList();

        var chosen = new List<Word>();
        var usedKeys = new HashSet<string>();   // "essen" ve "Essen" aynı bölümde olmasın
        var totalLetters = 0;
        bool Fits(Word w) => !usedKeys.Contains(w.German.ToUpperInvariant())
                             && w.German.Length <= LengthCap(maxTotal - totalLetters, wordCount - chosen.Count);
        int Missing(string cefr) => Math.Max(0, easy.GetValueOrDefault(cefr) - chosen.Count(w => w.Cefr == cefr));
        // Tekrar ve sınav kelimeleri zorunlu kolay kelimelerin yerini alamaz (KEL-137)
        bool HasRoom(Word w) => Missing(w.Cefr) > 0 || wordCount - chosen.Count > easy.Keys.Sum(Missing);
        void Take(Word w) { chosen.Add(w); usedKeys.Add(w.German.ToUpperInvariant()); totalLetters += w.German.Length; }

        // Sınav (KEL-82): son 10 bölümün kelimelerinden en çok zorlanılanlar. Yetmezse kalan yerler aşağıdaki gibi dolar.
        if (kind == LevelKinds.Exam && playerId is not null)
        {
            var recent = await db.LevelSessions.AsNoTracking()
                .Where(s => s.PlayerId == playerId && s.CompletedAt != null && s.LevelNo < level && s.LevelNo >= level - LevelKinds.ExamLookBack)
                .Select(s => s.WordIds).ToListAsync();
            var ids = recent.SelectMany(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(int.Parse).Distinct().Where(learned.ContainsKey);
            foreach (var id in ids.OrderBy(i => learned[i].Box).ThenByDescending(i => learned[i].HardCount).ThenBy(_ => rng.Next()))
            {
                if (chosen.Count == wordCount) break;
                if (active.ById.TryGetValue(id, out var w) && w.German.Length <= maxLen && Fits(w) && HasRoom(w)) Take(w);
            }
        }

        // 1) Aralıklı tekrar: zamanı gelen kelimeler (önce zorlanılanlar). Seviye karışımından bağımsız:
        //    B1 bölümünde de zorlandığın bir A1 kelimesi tekrar gelebilir.
        var dueIds = learned.Values.Where(l => l.NextReview <= now)
                                   .OrderBy(l => l.Box).ThenBy(l => l.NextReview).Select(l => l.WordId).ToList();
        if (dueIds.Count > 0 && kind != LevelKinds.Exam)
        {
            var hardDue = learned.Values.Count(l => l.Box == 0 && l.NextReview <= now);
            var slots = hardDue >= 3 && wordCount >= 4 ? 2 : 1;
            foreach (var id in dueIds.Take(20))
            {
                if (slots == 0) break;
                if (!active.ById.TryGetValue(id, out var w) || w.German.Length > maxLen || !Suits(w) || !Fits(w) || !HasRoom(w)) continue;
                Take(w);
                slots--;
            }
        }

        // 2) Kalan yerler: seviye karışımına göre (oranlı dağılım), yeni kelimelere öncelik
        // Önce zor seviyeler: B1/B2'de kısa kelime az, bütçe daralınca yeri kısa A1/A2 kelimeleri doldurur (KEL-80)
        // KEL-137: eksik A1/A2 yerleri önce ayrılır
        var plan = Reserve(Distribute(mix, wordCount, rng).OrderBy(_ => rng.Next()).Take(wordCount - chosen.Count),
                           easy.Keys.ToDictionary(c => c, Missing));
        // Son 10 bölüm kadar kelime: yeni kelime bitince bunlar hemen tekrar gelmesin
        var justSeen = learned.Values.OrderByDescending(l => l.LastSeen).Take(10 * wordCount).Select(l => l.WordId).ToHashSet();

        foreach (var cefr in plan)
        {
            var candidates = pool.Where(w => w.Cefr == cefr && Fits(w)).ToList();
            if (candidates.Count == 0) candidates = pool.Where(Fits).ToList();
            if (candidates.Count == 0) break;
            // KEL-83: ilk kelime bütçeyi yemesin; "Bewerbung" gibi uzun konu kelimelerine her sırada yer kalsın
            // KEL-126: haritanın ikinci yarısında kısa kelimeler azalır, "Führerschein" gibi uzunlara daha çok yer var
            var fair = (maxTotal - totalLetters) * (level > LongWordsFrom ? 4 : 3) / (2 * (wordCount - chosen.Count));
            if (candidates.Any(w => w.German.Length <= fair)) candidates.RemoveAll(w => w.German.Length > fair);

            var fresh = candidates.Where(w => !learned.ContainsKey(w.Id)).ToList();
            // Yeni kelime kalmadıysa, en uzun süredir görülmeyen öğrenilmiş kelimeler
            var list = fresh.Count > 0
                ? fresh
                : candidates.OrderBy(w => justSeen.Contains(w.Id)).ThenBy(w => learned[w.Id].LastSeen).Take(10).ToList();
            // KEL-83: çoğu kelime dünyanın konusundan; o seviyede konudan yeni kelime kalmadıysa diğer yeni kelimeler gelir
            if (topics.Length > 0 && rng.Next(100) < topicPercent)
            {
                var onTopic = list.Where(w => w.Topic is not null && topics.Contains(w.Topic)).ToList();
                if (onTopic.Count > 0) list = onTopic;
            }
            // Artikel öğrenmek için isimlere öncelik (~%60)
            var nouns = list.Where(w => w.Type == "N").ToList();
            if (nouns.Count > 0 && rng.NextDouble() < 0.6) list = nouns;
            // KEL-122: önce günlük hayatta en çok kullanılan kelimeler
            if (rng.Next(100) < frequentPercent) list = WordFrequency.MostUsed(list, w => w.German, 12);
            Take(list[rng.Next(list.Count)]);
        }

        // Kısa kelimeler üstte, uzunlar altta (referans türdeki gibi merdiven görünüm)
        chosen = chosen.OrderBy(w => w.German.Length).ThenBy(_ => rng.Next()).ToList();

        var words = chosen.Select(w => new LevelWordDto(w.Id, w.Cefr, w.Article, w.German, w.Turkish, w.Type,
                                                         ToLetters(w.German), learned.ContainsKey(w.Id),
                                                         learned.TryGetValue(w.Id, out var lw) && lw.Box == 0,
                                                         kind == LevelKinds.Speed || (kind != LevelKinds.Listen && settings.ShowsMeaning(level, !learned.ContainsKey(w.Id))))).ToList();

        var letters = words.SelectMany(w => w.Letters).OrderBy(_ => rng.Next()).ToList();
        var tiles = letters.Select((l, i) => new TileDto(i, l, PointsFor(l))).ToList();

        return new LevelDto(level, StageName(level), ThemeOf(level), words.All(w => w.ShowMeaning), mix, words, tiles, Kind: kind,
                            TimeLimit: kind == LevelKinds.Speed ? settings.SpeedLimit(words.Count) : null);
    }
}
