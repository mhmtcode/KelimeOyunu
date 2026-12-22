namespace KelimeOyunu.Services;

/// <summary>KEL-82: bölüm türleri. Hepsi aynı karo ve puan altyapısını kullanır; tür bölüm numarasından ve panel ayarlarından çıkar.</summary>
public static class LevelKinds
{
    public const string Normal = "normal";
    public const string Listen = "listen";     // 🎧 kelime sesli okunur, anlamı yazmaz
    public const string Article = "article";   // 🎨 bulunan ismin artikeli de seçilir, doğruysa kelime puanı iki kat
    public const string Exam = "exam";         // 👑 son 10 bölümde zorlanılan kelimeler, ilk geçişte sandık

    public const int FirstSpecialLevel = 4;    // ilk üç bölüm oyunu öğretir, hep normaldir
    public const int ExamLookBack = 10;

    /// <summary>Aynı bölüme birden çok tür denk gelirse: sınav, artikel avı, dinleme.</summary>
    public static string Of(int level, int listenEvery, int articleEvery, int examEvery)
    {
        bool Hit(int every) => every > 0 && level % every == 0;
        if (level < FirstSpecialLevel) return Normal;
        return Hit(examEvery) ? Exam : Hit(articleEvery) ? Article : Hit(listenEvery) ? Listen : Normal;
    }
}
