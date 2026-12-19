using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Data;

/// <summary>
/// EnsureCreated var olan veritabanını güncellemez. Eski bir kelimeoyunu.db varsa
/// yeni sütunları burada ekliyoruz, böylece oyuncu ilerlemesi kaybolmuyor.
/// </summary>
public static class DbUpgrader
{
    public static async Task UpgradeAsync(GameDbContext db)
    {
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info('LearnedWords');";
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) columns.Add(r.GetString(1));
        }

        var adds = new List<string>();
        if (!columns.Contains("Box")) adds.Add("ALTER TABLE LearnedWords ADD COLUMN Box INTEGER NOT NULL DEFAULT 1;");
        if (!columns.Contains("HardCount")) adds.Add("ALTER TABLE LearnedWords ADD COLUMN HardCount INTEGER NOT NULL DEFAULT 0;");
        if (!columns.Contains("NextReview")) adds.Add("ALTER TABLE LearnedWords ADD COLUMN NextReview TEXT NOT NULL DEFAULT '2000-01-01 00:00:00';");

        foreach (var sql in adds) await db.Database.ExecuteSqlRawAsync(sql);
    }
}
