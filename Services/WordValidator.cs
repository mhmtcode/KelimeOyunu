using System.Text;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-53: kelime kuralları tek yerde. Panel formu, içe aktarma ve kelimeler.txt aynı kuralları kullanır.
/// Almanca kelime karolarla yazılabilmeli: 2–15 harf, sadece harf (ä ö ü ß dahil), boşluk ve tire yok.
/// </summary>
public static class WordValidator
{
    public static readonly string[] Levels = ["A1", "A2", "B1", "B2"];
    public static readonly string[] Types = ["N", "V", "A", "O"];
    public static readonly string[] Articles = ["der", "die", "das"];
    public const int MinLength = 2, MaxLength = 15;

    public sealed record Input(string? Cefr, string? Type, string? Article, string? German, string? Turkish,
                               string? Plural = null, string? Example = null, string? Topic = null);

    public sealed record Result(string Cefr, string Type, string? Article, string German, string Turkish,
                                string? Plural, string? Example, string? Topic, List<string> Errors)
    {
        public bool Ok => Errors.Count == 0;
    }

    static bool IsGermanLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or 'ä' or 'ö' or 'ü' or 'Ä' or 'Ö' or 'Ü' or 'ß' or 'é' or 'É';   // é: Café

    /// <summary>Karolarla yazılabilir mi (uzunluk ve harfler).</summary>
    public static bool IsPlayableGerman(string german) =>
        german.Length is >= MinLength and <= MaxLength && german.All(IsGermanLetter);

    /// <summary>Tür adlarını (isim, Nomen, noun, fiil, Verb…) N / V / A / O'ya çevirir.</summary>
    public static string? NormalizeType(string? raw)
    {
        var t = TextFold.Fold(raw ?? "").Trim();
        return t switch
        {
            "n" or "isim" or "ad" or "nomen" or "noun" or "substantiv" => "N",
            "v" or "fiil" or "verb" or "eylem" => "V",
            "a" or "sifat" or "adj" or "adjektiv" or "adjective" => "A",
            "o" or "diger" or "other" or "andere" or "adverb" or "zarf" or "edat" => "O",
            "" => null,
            _ => "?",
        };
    }

    public static Result Validate(Input i)
    {
        var errors = new List<string>();
        string Clean(string? s) => (s ?? "").Trim();

        var german = Clean(i.German);
        var article = Clean(i.Article).ToLowerInvariant();
        // "der Tisch" gibi gelirse artikeli ayır
        var sp = german.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (sp.Length == 2 && Articles.Contains(sp[0].ToLowerInvariant()))
        {
            if (article.Length == 0) article = sp[0].ToLowerInvariant();
            german = sp[1];
        }

        var cefr = Clean(i.Cefr).ToUpperInvariant();
        if (!Levels.Contains(cefr)) errors.Add(cefr.Length == 0 ? "Seviye boş" : $"Seviye '{cefr}' geçersiz (A1, A2, B1, B2)");

        var type = NormalizeType(i.Type) ?? (article.Length > 0 ? "N" : null);
        if (type is null) errors.Add("Tür boş");
        else if (type == "?") { errors.Add($"Tür '{Clean(i.Type)}' geçersiz (isim, fiil, sıfat, diğer)"); type = "O"; }

        if (german.Length == 0) errors.Add("Almanca boş");
        else if (german.Contains(' ')) errors.Add("Almanca kelime boşluk içeriyor");
        else if (german.Contains('-')) errors.Add("Almanca kelime tire içeriyor");
        else if (german.Length > MaxLength) errors.Add($"Kelime {german.Length} harf, en fazla {MaxLength}");
        else if (german.Length < MinLength) errors.Add($"Kelime en az {MinLength} harf olmalı");
        else if (!german.All(IsGermanLetter)) errors.Add("Almanca kelimede sadece harf olabilir (ä ö ü ß dahil)");

        // Büyük/küçük harf: isimler büyük harfle, fiil ve sıfatlar küçük harfle başlar
        if (german.Length > 0 && errors.Count(e => e.StartsWith("Almanca") || e.StartsWith("Kelime")) == 0)
        {
            if (type == "N") german = char.ToUpperInvariant(german[0]) + german[1..];
            else if (type is "V" or "A") german = german.ToLowerInvariant();
        }

        if (type == "N")
        {
            if (article.Length == 0) errors.Add("İsimde artikel zorunlu (der, die, das)");
            else if (!Articles.Contains(article)) errors.Add($"Artikel '{article}' geçersiz");
        }
        else if (article.Length > 0)
        {
            if (!Articles.Contains(article)) errors.Add($"Artikel '{article}' geçersiz");
            else errors.Add("Artikel sadece isimlerde olur");
        }

        var turkish = Clean(i.Turkish);
        if (turkish.Length == 0) errors.Add("Türkçe boş");
        else if (turkish.Length > 80) errors.Add("Türkçe en fazla 80 karakter");

        string? Opt(string? s, int max, string name)
        {
            var v = Clean(s);
            if (v.Length > max) errors.Add($"{name} en fazla {max} karakter");
            return v.Length == 0 ? null : v;
        }
        var plural = Opt(i.Plural, 40, "Çoğul");
        var example = Opt(i.Example, 200, "Örnek cümle");
        var topic = Opt(i.Topic, 40, "Konu");

        return new Result(cefr, type ?? "O", type == "N" && article.Length > 0 ? article : null, german, turkish, plural, example, topic, errors);
    }
}

/// <summary>Aramada büyük/küçük harf ve ä/ö/ü/ß, Türkçe ı/ş/ç/ğ farkını yok sayar ("strasse" → "Straße").</summary>
public static class TextFold
{
    public static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length + 4);
        foreach (var ch in s)
        {
            switch (ch)
            {
                case 'ä' or 'Ä': sb.Append('a'); break;
                case 'ö' or 'Ö': sb.Append('o'); break;
                case 'ü' or 'Ü': sb.Append('u'); break;
                case 'ß' or 'ẞ': sb.Append("ss"); break;
                case 'ı' or 'İ' or 'I': sb.Append('i'); break;
                case 'ş' or 'Ş': sb.Append('s'); break;
                case 'ç' or 'Ç': sb.Append('c'); break;
                case 'ğ' or 'Ğ': sb.Append('g'); break;
                case 'â' or 'Â': sb.Append('a'); break;
                default: sb.Append(char.ToLowerInvariant(ch)); break;
            }
        }
        return sb.ToString();
    }
}
