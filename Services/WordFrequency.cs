namespace KelimeOyunu.Services;

/// <summary>
/// KEL-122: kelimenin günlük hayattaki kullanım sıklığı, 1 (en sık) – 5 (seyrek). Kaynak: Data/siklik.txt (Kelime;Sıklık).
/// Dosyada olmayan kelime (ör. panelden eklenen) <see cref="Default"/> sayılır.
/// </summary>
public static class WordFrequency
{
    public const int Default = 3;

    private static Dictionary<string, int> _bands = [];

    public static void Load(string filePath, ILogger logger)
    {
        if (!File.Exists(filePath)) { logger.LogWarning("Sıklık dosyası bulunamadı: {Path}", filePath); return; }
        var bands = new Dictionary<string, int>();
        foreach (var line in File.ReadLines(filePath))
        {
            var p = line.Split(';');
            if (line.StartsWith('#') || p.Length < 2 || !int.TryParse(p[1], out var band) || band is < 1 or > 5) continue;
            bands[p[0].Trim().ToLowerInvariant()] = band;
        }
        _bands = bands;
    }

    public static int Of(string german) => _bands.GetValueOrDefault(german.ToLowerInvariant(), Default);

    /// <summary>
    /// En sık kullanılan adaylar: gruplar en sıktan başlayarak eklenir, en az <paramref name="min"/> aday olunca durur.
    /// Böylece seçim yine rastgele kalır, iki oyuncunun bölümleri aynı olmaz.
    /// </summary>
    public static List<T> MostUsed<T>(IReadOnlyCollection<T> words, Func<T, string> german, int min)
    {
        var result = new List<T>();
        foreach (var band in words.GroupBy(w => Of(german(w))).OrderBy(g => g.Key))
        {
            result.AddRange(band);
            if (result.Count >= min) break;
        }
        return result;
    }
}
