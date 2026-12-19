using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Data;

/// <summary>Data/kelimeler.txt dosyasını SQLite veritabanıyla eşitler.
/// Yeni kelimeler eklenir; dosyada düzeltilen artikel / Türkçe / seviye / tür bilgisi
/// veritabanındaki kayda da yansıtılır (oyuncu ilerlemesi korunur).</summary>
public static class WordSeeder
{
    public static async Task SeedAsync(GameDbContext db, string filePath, ILogger logger)
    {
        if (!File.Exists(filePath)) { logger.LogWarning("Kelime dosyası bulunamadı: {Path}", filePath); return; }

        var existing = await db.Words.ToDictionaryAsync(w => w.German);
        var seen = new HashSet<string>();
        int added = 0, updated = 0;

        foreach (var raw in await File.ReadAllLinesAsync(filePath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var p = line.Split(';');
            if (p.Length < 5) continue;

            var german = p[2].Trim();
            if (german.Contains(' ') || german.Contains('-') || german.Length < 2) continue; // karolarla yazılamaz
            if (!seen.Add(german)) continue;                                                  // dosyada tekrar

            var cefr = p[0].Trim().ToUpperInvariant();
            var article = string.IsNullOrWhiteSpace(p[1]) ? null : p[1].Trim();
            var turkish = p[3].Trim();
            var type = p[4].Trim().ToUpperInvariant();

            if (existing.TryGetValue(german, out var w))
            {
                if (w.Cefr != cefr || w.Article != article || w.Turkish != turkish || w.Type != type)
                {
                    w.Cefr = cefr; w.Article = article; w.Turkish = turkish; w.Type = type;
                    updated++;
                }
                continue;
            }

            db.Words.Add(new Word { Cefr = cefr, Article = article, German = german, Turkish = turkish, Type = type });
            added++;
        }

        if (added + updated > 0)
        {
            await db.SaveChangesAsync();
            logger.LogInformation("Kelimeler: {Added} yeni eklendi, {Updated} güncellendi.", added, updated);
        }
    }
}
