using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// Kelime değiştirme kuralları (KEL-52). Yönetim paneli (KEL-49..51) kelimeleri sadece buradan değiştirmeli:
/// düzenlenen kelimeye UpdatedAt yazılır, böylece kelimeler.txt onu bir daha ezmez.
/// </summary>
public static class WordStore
{
    public enum RemoveResult { NotFound, Deactivated, Deleted }

    /// <summary>Kelimeyi düzenlenmiş olarak işaretler. Alanları değiştirdikten sonra çağır, ardından SaveChanges.</summary>
    public static void MarkEdited(Word w, string? by)
    {
        w.UpdatedAt = DateTime.UtcNow;
        w.UpdatedBy = by;
    }

    /// <summary>Panelden yeni kelime. Almanca + artikel zaten varsa null döner.</summary>
    public static async Task<Word?> AddAsync(GameDbContext db, Word w, string? by, string source = WordSources.Admin)
    {
        var key = WordSeeder.Key(w.German, w.Article);
        var candidates = await db.Words.Where(x => x.German.ToLower() == w.German.Trim().ToLower()).ToListAsync();
        if (candidates.Any(x => WordSeeder.Key(x.German, x.Article) == key)) return null;
        w.German = w.German.Trim();
        w.Source = source;
        w.CreatedAt = DateTime.UtcNow;
        MarkEdited(w, by);
        db.Words.Add(w);
        await db.SaveChangesAsync();
        return w;
    }

    /// <summary>Oyuncuların öğrendiği kelime fiziksel olarak silinmez, pasif yapılır.
    /// kelimeler.txt'den gelen (Seed) kelime de pasif yapılır; silinse bir sonraki açılışta dosyadan geri eklenirdi.
    /// Hiç kullanılmamış panel/içe aktarma kelimesi gerçekten silinir.</summary>
    public static async Task<RemoveResult> RemoveAsync(GameDbContext db, int wordId, string? by)
    {
        var w = await db.Words.FindAsync(wordId);
        if (w is null) return RemoveResult.NotFound;
        if (w.Source == WordSources.Seed || await db.LearnedWords.AnyAsync(l => l.WordId == wordId))
        {
            w.IsActive = false;
            MarkEdited(w, by);
            await db.SaveChangesAsync();
            return RemoveResult.Deactivated;
        }
        db.Words.Remove(w);
        await db.SaveChangesAsync();
        return RemoveResult.Deleted;
    }
}
