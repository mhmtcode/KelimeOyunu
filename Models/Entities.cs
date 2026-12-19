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
}

public class Player
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Score { get; set; }
    public int Coins { get; set; } = 150;
    public int UnlockedLevel { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<LevelResult> LevelResults { get; set; } = [];
    public List<LearnedWord> LearnedWords { get; set; } = [];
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
