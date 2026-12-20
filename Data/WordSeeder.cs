using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Data;

/// <summary>
/// Data/kelimeler.txt = başlangıç paketi. Asıl kaynak veritabanıdır (KEL-52).
/// Kural:
///  • Dosyadaki kelime veritabanında yoksa eklenir (Source = Seed).
///  • Varsa, sadece Source = Seed ve UpdatedAt boşsa (panelden hiç düzenlenmemişse) dosyadaki
///    artikel / Türkçe / seviye / tür / konu / çoğul / örnek bilgisiyle güncellenir.
///  • Panelden düzenlenen, panelden eklenen veya pasif yapılan kelimeye dokunulmaz.
///  • Dosyadan silinen kelime veritabanından silinmez.
/// Eşleştirme: Almanca + artikel (büyük/küçük harf duyarsız). Dosyada sadece artikel
/// düzeltilmişse aynı yazılışlı tek bir dokunulmamış kayıt güncellenir, kopya eklenmez.
/// Dosya biçimi: Seviye;Artikel;Kelime;Türkçe;Tür[;Konu[;Çoğul[;Örnek]]]
/// </summary>
public static class WordSeeder
{
    public static string Key(string german, string? article) =>
        german.Trim().ToLowerInvariant() + "|" + (article ?? "").Trim().ToLowerInvariant();

    static string? Opt(string[] p, int i) => p.Length > i && !string.IsNullOrWhiteSpace(p[i]) ? p[i].Trim() : null;

    public static async Task SeedAsync(GameDbContext db, string filePath, ILogger logger)
    {
        if (!File.Exists(filePath)) { logger.LogWarning("Kelime dosyası bulunamadı: {Path}", filePath); return; }

        var all = await db.Words.ToListAsync();
        var byKey = new Dictionary<string, Word>();
        foreach (var w in all) byKey.TryAdd(Key(w.German, w.Article), w);
        var byGerman = all.GroupBy(w => w.German).ToDictionary(g => g.Key, g => g.ToList());

        var seen = new HashSet<string>();
        int added = 0, updated = 0, kept = 0;

        foreach (var raw in await File.ReadAllLinesAsync(filePath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var p = line.Split(';');
            if (p.Length < 5) continue;

            var german = p[2].Trim();
            if (!KelimeOyunu.Services.WordValidator.IsPlayableGerman(german)) continue;      // karolarla yazılamaz (KEL-53: ortak kural)

            var cefr = p[0].Trim().ToUpperInvariant();
            var article = Opt(p, 1);
            var turkish = p[3].Trim();
            var type = p[4].Trim().ToUpperInvariant();
            var topic = Opt(p, 5);
            var plural = Opt(p, 6);
            var example = Opt(p, 7);

            var key = Key(german, article);
            if (!seen.Add(key)) continue;                                                     // dosyada tekrar

            if (!byKey.TryGetValue(key, out var w)
                && byGerman.TryGetValue(german, out var same)
                && same.Count == 1 && IsUntouchedSeed(same[0])
                && !seen.Contains(Key(same[0].German, same[0].Article)))
            {
                w = same[0];   // dosyada sadece artikel düzeltilmiş
            }

            if (w is not null)
            {
                if (!IsUntouchedSeed(w)) { kept++; continue; }
                if (w.Cefr != cefr || w.Article != article || w.Turkish != turkish || w.Type != type
                    || (topic is not null && w.Topic != topic) || (plural is not null && w.Plural != plural)
                    || (example is not null && w.Example != example))
                {
                    w.Cefr = cefr; w.Article = article; w.Turkish = turkish; w.Type = type;
                    w.Topic = topic ?? w.Topic; w.Plural = plural ?? w.Plural; w.Example = example ?? w.Example;
                    updated++;
                }
                byKey[key] = w;
                continue;
            }

            w = new Word
            {
                Cefr = cefr, Article = article, German = german, Turkish = turkish, Type = type,
                Topic = topic, Plural = plural, Example = example, Source = WordSources.Seed,
            };
            db.Words.Add(w);
            byKey[key] = w;
            added++;
        }

        if (added + updated > 0) await db.SaveChangesAsync();
        logger.LogInformation("Kelimeler (kelimeler.txt): {Added} yeni, {Updated} güncellendi, {Kept} panelden düzenlendiği için korundu.",
            added, updated, kept);
    }

    static bool IsUntouchedSeed(Word w) => w.Source == WordSources.Seed && w.UpdatedAt is null;
}
