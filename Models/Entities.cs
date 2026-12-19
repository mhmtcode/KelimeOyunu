namespace KelimeOyunu.Models;

/// <summary>Almanca kelime (DTZ / Goethe A1–B2 listelerinden günlük hayat kelimeleri).</summary>
public class Word
{
    public int Id { get; set; }
    public string Cefr { get; set; } = "A1";      // A1, A2, B1, B2
    public string? Article { get; set; }          // der / die / das (sadece isimlerde)
    public string German { get; set; } = "";      // Tisch
    public string Turkish { get; set; } = "";     // masa
    public string Type { get; set; } = "N";       // N, V, A, O

    // KEL-52: veritabanı asıl kaynak, kelimeler.txt sadece başlangıç paketi.
    /// <summary>Kelimenin nereden geldiği: <see cref="WordSources"/>.</summary>
    public string Source { get; set; } = WordSources.Seed;
    /// <summary>Pasif kelime yeni bölümlerde çıkmaz, oyuncunun öğrendikleri listesinde kalır.</summary>
    public bool IsActive { get; set; } = true;
    public string? Plural { get; set; }           // Tische (KEL-15)
    public string? Example { get; set; }          // örnek cümle (KEL-15)
    public string? Topic { get; set; }            // DTZ konusu: Arbeit, Wohnen, Behörden … (KEL-45)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Dolu ise kelime panelden düzenlenmiştir; kelimeler.txt artık bu kayda dokunmaz.</summary>
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public static class WordSources
{
    public const string Seed = "Seed";      // Data/kelimeler.txt
    public const string Admin = "Admin";    // yönetim panelinden eklendi
    public const string Import = "Import";  // toplu içe aktarma
}

public class Player
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Score { get; set; }
    public int Coins { get; set; } = 150;
    public int UnlockedLevel { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Benzersizlik için büyük/küçük harf ve boşluktan bağımsız isim anahtarı.</summary>
    public string NameKey { get; set; } = "";
    /// <summary>Kurtarma kodunun SHA-256 özeti (kodun kendisi saklanmaz).</summary>
    public string? RecoveryHash { get; set; }
    public DateTime? LastPlayedAt { get; set; }

    public List<LevelResult> LevelResults { get; set; } = [];
    public List<PlayerToken> Tokens { get; set; } = [];
    public List<LearnedWord> LearnedWords { get; set; } = [];
}

/// <summary>KEL-46: kazanılan her puan (haftalık skor tablosu için).</summary>
/// <summary>KEL-22: sunucunun verdiği bölüm. Puan sadece bu kayıttaki kelimelerden hesaplanır,
/// her oturum bir kez tamamlanabilir.</summary>
public class LevelSession
{
    public string Id { get; set; } = "";            // rastgele, tahmin edilemez
    public int PlayerId { get; set; }
    public int LevelNo { get; set; }
    public string WordIds { get; set; } = "";       // "12,57,301"
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public int HintsUsed { get; set; }              // altınla alınan ipuçları (sunucu sayar)
}

public class ScoreEvent
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public int Points { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public class LevelResult
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public int LevelNo { get; set; }
    public int Stars { get; set; }
    public int BestScore { get; set; }
    public DateTime PlayedAt { get; set; } = DateTime.UtcNow;
}

public class LearnedWord
{
    public int PlayerId { get; set; }
    public int WordId { get; set; }
    public Word? Word { get; set; }
    public int TimesFound { get; set; }
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;

    // ---- Aralıklı tekrar (Leitner kutusu) ----
    /// <summary>0 = zorlanılan / yeni, 5 = iyice öğrenilmiş.</summary>
    public int Box { get; set; }
    /// <summary>Kaç kez ipucuyla veya uzun sürede bulundu.</summary>
    public int HardCount { get; set; }
    /// <summary>Bu tarihten sonra tekrar olarak bölümlere gelir.</summary>
    public DateTime NextReview { get; set; } = DateTime.UtcNow;
}

/// <summary>Bir cihazın oturum anahtarı. Sadece SHA-256 özeti saklanır.</summary>
public class PlayerToken
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public Player? Player { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastUsedAt { get; set; } = DateTime.UtcNow;
}
