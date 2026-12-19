using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Data;

/// <summary>Data/kelimeler.txt dosyasındaki kelimeleri SQLite veritabanına yükler.
/// Dosyaya yeni kelime eklerseniz uygulama açılışında otomatik eklenir.</summary>
public static class WordSeeder
{
    public static async Task SeedAsync(GameDbContext db, string filePath, ILogger logger)
    {
        if (!File.Exists(filePath)) { logger.LogWarning("Kelime dosyası bulunamadı: {Path}", filePath); return; }

        var existing = (await db.Words.Select(w => w.German).ToListAsync()).ToHashSet();
        var added = 0;

        foreach (var raw in await File.ReadAllLinesAsync(filePath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var p = line.Split(';');
            if (p.Length < 5) continue;

            var german = p[2].Trim();
            if (german.Contains(' ') || german.Length < 2) continue;   // karolarla yazılamayanları atla
            if (!existing.Add(german)) continue;                       // tekrar edenleri atla

            db.Words.Add(new Word
            {
                Cefr = p[0].Trim().ToUpperInvariant(),
                Article = string.IsNullOrWhiteSpace(p[1]) ? null : p[1].Trim(),
                German = german,
                Turkish = p[3].Trim(),
                Type = p[4].Trim().ToUpperInvariant()
            });
            added++;
        }

        if (added > 0)
        {
            await db.SaveChangesAsync();
            logger.LogInformation("{Count} yeni kelime veritabanına eklendi.", added);
        }
    }
}
