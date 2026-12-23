using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>KEL-78: isim sormadan açılan misafir hesapları ve dolu isim için öneriler.</summary>
public static class Guests
{
    public const int DeleteAfterDays = 30;

    /// <summary>Boş bir "Oyuncu4821" adı bulur; dört haneliler dolarsa hane sayısı artar.</summary>
    public static async Task<string> FreeNameAsync(GameDbContext db)
    {
        for (var digits = 4; ; digits++)
        {
            var from = (int)Math.Pow(10, digits - 1);
            var names = Enumerable.Range(0, 20).Select(_ => "Oyuncu" + Random.Shared.Next(from, from * 10)).Distinct().ToList();
            if ((await FreeAsync(db, names)).FirstOrDefault() is { } free) return free;
        }
    }

    /// <summary>Dolu isim için boş olan en fazla 3 öneri (Ahmet27).</summary>
    public static async Task<List<string>> SuggestAsync(GameDbContext db, string name)
    {
        var stem = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (stem.Length < 2) stem = name;
        if (stem.Length > 16) stem = stem[..16].TrimEnd();
        var names = Enumerable.Range(0, 8).Select(_ => stem + Random.Shared.Next(10, 100))
            .Concat(Enumerable.Range(0, 8).Select(_ => stem + Random.Shared.Next(100, 10_000))).Distinct().ToList();
        return (await FreeAsync(db, names)).Take(3).ToList();
    }

    private static async Task<List<string>> FreeAsync(GameDbContext db, List<string> names)
    {
        var keys = names.Select(Auth.NameKey).ToList();
        var taken = await db.Players.Where(p => keys.Contains(p.NameKey)).Select(p => p.NameKey).ToListAsync();
        return names.Where(n => !taken.Contains(Auth.NameKey(n))).ToList();
    }

    /// <summary>Hiç bölüm, günün bulmacası ya da düello bitirmemiş, 30 günden eski misafir hesaplarını siler.</summary>
    public static async Task<int> PurgeAsync(GameDbContext db, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-DeleteAfterDays);
        var old = await db.Players.Where(p => p.IsGuest && p.CreatedAt < cutoff && !db.LevelResults.Any(r => r.PlayerId == p.Id)
                                                && !db.DailyPuzzleResults.Any(r => r.PlayerId == p.Id && r.CompletedAt != null)
                                                && !db.DuelResults.Any(r => r.PlayerId == p.Id && r.CompletedAt != null)).ToListAsync(ct);
        foreach (var p in old) await Admin.AdminPlayersApi.DeletePlayerAsync(db, p);
        await db.SaveChangesAsync(ct);
        return old.Count;
    }
}
