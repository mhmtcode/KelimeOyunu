using System.Collections.Concurrent;
using System.Globalization;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-60: panelden değiştirilebilen oyun ayarları. Değerler GameSettings tablosunda durur,
/// yoksa varsayılan kullanılır. Değişiklik sadece yeni başlayan bölümleri etkiler.
/// </summary>
public sealed class GameSettings(IServiceScopeFactory scopes)
{
    public enum Kind { Int, Text, Mix, Counts, Bool, Lines, Choice }

    public sealed record Def(string Key, string Group, string Label, Kind Kind, string Default, int Min = 0, int Max = 0, string Help = "", string Options = "")
    {
        /// <summary>Choice türünün seçenekleri: "değer=etiket|değer=etiket".</summary>
        public IEnumerable<(string Value, string Label)> OptionList =>
            Options.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(o => o.Split('=', 2)).Select(p => (p[0], p[1]));
    }

    public static readonly Def[] Defs =
    [
        new("game.startCoins", "Ekonomi", "Başlangıç altını", Kind.Int, "150", 0, 10_000, "Yeni oyuncunun ilk altını."),
        new("invite.coins", "Ekonomi", "Davet ödülü (altın)", Kind.Int, "50", 0, 1000, "Davetle gelen yeni oyuncu 3. bölümü bitirince ikisine de verilir. Davet eden en fazla 10 kez alır (KEL-140)."),
        new("hint.meaningCost", "Ekonomi", "Anlam ipucu fiyatı (altın)", Kind.Int, "10", 0, 500),
        new("hint.letterCost", "Ekonomi", "Harf ipucu fiyatı (altın)", Kind.Int, "25", 0, 500),
        new("hint.autoSeconds", "İpucu", "Otomatik ipucu (sn)", Kind.Int, "25", 5, 300, "Oyuncu bu kadar saniye ilerleyemezse ücretsiz ipucu gelir."),
        new("hint.autoRepeatSeconds", "İpucu", "Sonraki otomatik ipuçları (sn)", Kind.Int, "20", 5, 300),
        new("hint.showNewMeaning", "İpucu", "Yeni kelimenin Türkçesi baştan görünsün", Kind.Choice, "a1a2",
            Help: "Oyuncunun ilk kez gördüğü kelimede Türkçe anlam bölüm açılınca yazar. Tekrar gelen kelimede gizli kalır. Kapalıyken sadece ilk 3 bölümde görünür.",
            Options: "off=Kapalı|a1a2=A1 ve A2 bölümleri (1–150)|all=Bütün bölümler"),
        new("score.recallBonus", "Puan", "Hatırlama bonusu", Kind.Int, "20", 0, 500, "Anlamı gizli gelen tekrar kelimesini ipucusuz bulunca verilen ek puan (kelime başına)."),
        new("score.levelBonusBase", "Puan", "Bölüm bonusu (sabit)", Kind.Int, "50", 0, 1000, "Bölüm bonusu = sabit + bölüm × katsayı"),
        new("score.levelBonusPerLevel", "Puan", "Bölüm bonusu (bölüm başına)", Kind.Int, "10", 0, 100),
        new("score.speedBonusMax", "Puan", "En yüksek hız bonusu", Kind.Int, "120", 0, 600, "Hız bonusu = bu değer − saniye (en az 0)"),
        new("level.mix", "Bölüm", "Seviye karışımı", Kind.Mix,
            "20:A1=100; 60:A1=60,A2=40; 150:A1=30,A2=70; 300:A1=15,A2=60,B1=25; *:A1=5,A2=25,B1=40,B2=30",
            Help: "\"20:A1=100\" = 20. bölüme kadar %100 A1. Son aralık * ile biter, her aralığın toplamı 100."),
        new("level.minA1", "Bölüm", "Bölüm başına en az A1 kelimesi", Kind.Int, "1", 0, 3, "Zor bölümlerde de kolay kelime olsun. Karışımı sadece A1 olan bölümlerde (1–20) geçerli değildir. 0 = kapalı."),
        new("level.minA2", "Bölüm", "Bölüm başına en az A2 kelimesi", Kind.Int, "1", 0, 3, "Karışımı sadece A1 olan bölümlerde (1–20) geçerli değildir. 0 = kapalı."),
        new("level.topicPercent", "Bölüm", "Dünyanın konusundan gelen kelimeler (%)", Kind.Int, "80", 0, 100, "Yeni kelimelerin bu kadarı haritadaki dünyanın konusundan seçilir (o seviyede kaldıysa). 0 = konu dikkate alınmaz."),
        new("level.frequentPercent", "Bölüm", "Sık kullanılan kelimelere öncelik (%)", Kind.Int, "80", 0, 100, "Yeni kelimelerin bu kadarı, uygun kelimeler içinde günlük hayatta en çok kullanılanlardan seçilir (Data/siklik.txt). 0 = kapalı."),
        new("level.wordCount", "Bölüm", "Bölüm başına kelime sayısı", Kind.Counts, "3:3; 24:4; *:5", 2, 8,
            "\"24:4\" = 24. bölüme kadar 4 kelime. Son aralık * ile biter (2–8 kelime)."),
        new("level.wordLengthStart", "Bölüm", "İlk bölümlerde en uzun kelime (harf)", Kind.Int, "4", 3, 10,
            "En uzun kelime = bu değer + (zorluk bölümü+1)/2, en fazla 15. Zorluk bölümü: A1/A2 aşamalarında bölüm numarasının yarısı gibi yavaş artar."),
        new("level.totalLettersMax", "Bölüm", "Bölümdeki en fazla harf", Kind.Int, "30", 12, 40, "Ekrandaki karo sayısının üst sınırı. 30'un altında 6 kelimelik bölümler eksik kalabilir, üstünde küçük telefonlarda karolar ekrana sığmayabilir."),
        // KEL-82: özel bölümler (4. bölümden sonra; çakışırsa önce sınav, sonra artikel avı)
        new("kind.listenEvery", "Özel bölümler", "🎧 Dinle ve bul sıklığı", Kind.Int, "4", 0, 50, "Her N bölümde bir: kelime sesli okunur, anlamı yazmaz. 0 = kapalı."),
        new("kind.articleEvery", "Özel bölümler", "🎨 Artikel avı sıklığı", Kind.Int, "7", 0, 50, "Her N bölümde bir: bulunan ismin artikeli de seçilir, doğruysa kelime puanı iki kat. 0 = kapalı."),
        new("kind.examEvery", "Özel bölümler", "👑 Sınav sıklığı", Kind.Int, "10", 0, 50, "Her N bölümde bir: son 10 bölümde zorlanılan kelimeler. 0 = kapalı."),
        new("kind.speedEvery", "Özel bölümler", "⏱️ Hız bölümü sıklığı", Kind.Int, "9", 0, 50, "Her N bölümde bir: kısa kelimeler ve geri sayım. Süre bitince ceza yok, sadece ödül kaçar. 0 = kapalı."),
        new("kind.speedSeconds", "Özel bölümler", "Hız bölümü: kelime başına saniye", Kind.Int, "15", 5, 120, "Geri sayım = kelime sayısı × bu süre."),
        new("kind.bonusCoins", "Özel bölümler", "Özel bölüm ödülü (altın)", Kind.Int, "10", 0, 1000, "Dinleme ve artikel bölümü ilk kez, hız bölümü ilk kez zamanında bitirilince."),
        new("kind.examChest", "Özel bölümler", "Sınav sandığı (altın)", Kind.Int, "60", 0, 5000, "Sınav bölümü ilk kez bitirilince."),
        new("daily.levels", "Günlük hedef", "🥉 Bronz: bölüm", Kind.Int, "3", 1, 20, "Bronz ödül: bu kadar bölüm bitirmek ya da aşağıdaki kadar kelime bulmak (hangisi önce olursa)."),
        new("daily.words", "Günlük hedef", "🥉 Bronz: kelime", Kind.Int, "15", 1, 200, "Bronz ödül için bir günde bulunacak kelime sayısı (bölüm hedefinin alternatifi)."),
        new("daily.reward", "Günlük hedef", "🥉 Bronz ödülü (altın)", Kind.Int, "30", 0, 1000),
        new("daily.streakBonus", "Günlük hedef", "Seri bonusu (gün başına altın)", Kind.Int, "5", 0, 100, "Ödüle eklenir: seri günü × bu değer (en fazla 7 gün)."),
        new("daily.silverLevels", "Günlük hedef", "🥈 Gümüş: bölüm", Kind.Int, "8", 1, 50, "Aynı gün bitirilecek toplam bölüm (KEL-85)."),
        new("daily.silverReward", "Günlük hedef", "🥈 Gümüş ödülü (altın)", Kind.Int, "50", 0, 1000),
        new("daily.goldWords", "Günlük hedef", "🥇 Altın: tekrar kelimesi", Kind.Int, "5", 1, 50, "Zorlanılan ya da tekrar zamanı gelen kelimelerden ipucusuz bulunacak sayı."),
        new("daily.goldReward", "Günlük hedef", "🥇 Altın ödülü (altın)", Kind.Int, "80", 0, 1000),
        new("push.enabled", "Günlük hedef", "🔔 Seri hatırlatması", Kind.Bool, "1", Help: "Bildirimi kendisi açan oyuncuya, serisi o gece bitecekse günde bir kez yazar. Kapatınca kimseye gitmez."),
        new("push.hour", "Günlük hedef", "🔔 Hatırlatma saati", Kind.Int, "19", 8, 22, "Almanya saatiyle; o gün oynayanlara gitmez."),
        new("quiz.every", "Artikel turu", "Bonus tur sıklığı (bölüm)", Kind.Int, "5", 0, 50, "Her N bölümde bir der/die/das turu. 0 = kapalı."),
        new("quiz.size", "Artikel turu", "Turdaki kelime sayısı", Kind.Int, "5", 3, 10),
        new("quiz.coinsPerCorrect", "Artikel turu", "Doğru cevap başına altın", Kind.Int, "5", 0, 100),
        new("quiz.pointsPerCorrect", "Artikel turu", "Doğru cevap başına puan", Kind.Int, "10", 0, 200),
        new("quiz.perfectBonus", "Artikel turu", "Hepsi doğru bonusu (altın)", Kind.Int, "10", 0, 200),
        new("review.size", "Tekrar turu", "Turdaki kelime sayısı", Kind.Int, "10", 3, 20, "Sözlükteki 🔁 Tekrar et düğmesi (KEL-88)."),
        new("review.coinsPerCorrect", "Tekrar turu", "Doğru cevap başına altın", Kind.Int, "2", 0, 50),
        new("review.paidRounds", "Tekrar turu", "24 saatte altın veren tur sayısı", Kind.Int, "3", 0, 50, "Sonraki turlar da oynanır, sadece altın vermez."),
        // KEL-86: günün bulmacası
        new("duel.coins", "Düello", "Bitirme ödülü (altın)", Kind.Int, "15", 0, 500, "Arkadaşla düello (KEL-141). Genel skor tablosuna puan yazmaz."),
        new("duel.winCoins", "Düello", "Kazanana ek ödül (altın)", Kind.Int, "10", 0, 500),
        new("duel.paidPerDay", "Düello", "Günde altın veren düello sayısı", Kind.Int, "5", 0, 50, "Sonraki düellolar da oynanır, sadece altın vermez."),
        new("duel.push", "Düello", "🔔 Arkadaş ve düello bildirimleri", Kind.Bool, "1", Help: "Bildirimi kendisi açan oyuncuya davet, sıra ve sonuç haberi: 9–21 arası, günde en fazla 3 (KEL-143). Kapatınca kimseye gitmez."),
        new("puzzle.coins", "Günün bulmacası", "Bitirme ödülü (altın)", Kind.Int, "25", 0, 500),
        new("puzzle.wordPoints", "Günün bulmacası", "İpucusuz bulunan kelime başına puan", Kind.Int, "50", 0, 500),
        // KEL-84: dükkân fiyatları ve yıldız sandıkları
        .. Shop.Items.Select(i => new Def(i.PriceKey, "Dükkân", $"{i.Icon} {i.Name} (altın)", Kind.Int, i.Price.ToString(CultureInfo.InvariantCulture), 0, 100_000)),
        new("chest.starPercent", "Dükkân", "Yıldız sandığı: gereken yıldız (%)", Kind.Int, "80", 10, 100, "Haritadaki her dünyanın yıldızlarının bu kadarı toplanınca sandık açılır."),
        new("chest.coins", "Dükkân", "Yıldız sandığındaki altın", Kind.Int, "200", 0, 10_000),
        new("badge.coins", "Rozetler", "Rozet başına altın", Kind.Int, "25", 0, 10_000, "Hesabım sayfasındaki rozetler (KEL-87)."),
        new("agent.enabled", "Claude", "Claude erişimi", Kind.Bool, "0",
            Help: "Açıkken Claude oyuncu mesajlarını (oyuncu adı olmadan) okuyup İyileştirmeler sayfasına öneri yazabilir. Onay veremez, oyunculara, kelimelere ve ayarlara dokunamaz. Kapatınca erişim hemen kesilir."),
        // KEL-62: alan adı koda gömülmez; yeni adrese geçerken sadece bu ayar değişir
        new("site.baseUrl", "Site", "Sitenin adresi", Kind.Text, "", 0, 200,
            "Örnek: https://wordfinde.de (sonunda / olmadan). Canonical, paylaşım kartları, sitemap.xml ve robots.txt bunu kullanır. Boş = isteğin geldiği adres."),
        // KEL-65: reklam ayarları (reklamlar varsayılan olarak kapalı ve test modunda)
        new("ads.enabled", "Reklam", "Reklamlar açık", Kind.Bool, "0", Help: "Ana anahtar. Kapalıyken Google'ın reklam kodu hiç yüklenmez. Açmadan önce AdSense > Gizlilik ve mesajlaşma'da AB (GDPR) izin mesajını yayınla (KEL-64)."),
        new("ads.testMode", "Reklam", "Test modu", Kind.Bool, "1", Help: "Açıkken Google test reklamı gösterir (data-adbreak-test=\"on\"), gelir ve sayım olmaz. Onay gelene kadar açık kalmalı."),
        new("ads.client", "Reklam", "AdSense yayıncı kimliği", Kind.Text, "", 0, 30, "ca-pub- ile başlayan 16 haneli kimlik (AdSense > Hesap > Hesap bilgileri)."),
        new("ads.txt", "Reklam", "ads.txt içeriği", Kind.Lines, "", 0, 5000,
            "Sitenin /ads.txt adresinde yayınlanır. Örnek: google.com, pub-0000000000000000, DIRECT, f08c47fec0942fa0. Boş = /ads.txt 404 döner."),
        new("ads.freeLevels", "Reklam", "Reklamsız ilk bölümler", Kind.Int, "10", 0, 1000, "Yeni oyuncu bu bölüme kadar hiç ara reklam görmez."),
        new("ads.interstitialEvery", "Reklam", "Ara reklam sıklığı (bölüm)", Kind.Int, "3", 1, 50, "Her N bölümde en fazla bir ara reklam (bölümler arasında)."),
        new("ads.minMinutesBetween", "Reklam", "İki ara reklam arası en az (dakika)", Kind.Int, "4", 0, 120),
        new("ads.rewardedEnabled", "Reklam", "Ödüllü reklam (izle, altın kazan)", Kind.Bool, "1"),
        new("ads.rewardCoins", "Reklam", "Ödüllü reklam altını", Kind.Int, "20", 1, 500),
        new("ads.rewardDailyLimit", "Reklam", "Günde en fazla ödüllü reklam", Kind.Int, "5", 0, 50),
        new("ads.bannerEnabled", "Reklam", "Banner (harita ve sözlükte)", Kind.Bool, "0"),
        // KEL-63: Impressum / Datenschutz bilgileri (koda yazılmaz, /impressum ve /datenschutz sayfaları bunlardan üretilir)
        new("legal.name", "Impressum", "Ad soyad (veya firma)", Kind.Text, "", 0, 120, "Impressum'da görünen sağlayıcı adı. Almanya'da zorunlu."),
        new("legal.address", "Impressum", "Posta adresi", Kind.Lines, "", 0, 300, "Sokak ve numara, posta kodu ve şehir, ülke (satır satır). Posta kutusu olmaz, çağrılabilir bir adres gerekir."),
        new("legal.email", "Impressum", "İletişim e-postası", Kind.Text, "", 0, 120, "Impressum ve Datenschutz'da görünür; veri silme istekleri de buraya gelir."),
        new("legal.phone", "Impressum", "Telefon (isteğe bağlı)", Kind.Text, "", 0, 40, "Hukuk için e-posta yeterli sayılabilir; telefon yazarsan görünür."),
        new("legal.extra", "Impressum", "Ek bilgiler (isteğe bağlı)", Kind.Lines, "", 0, 600, "Örnek: USt-IdNr., ticaret sicili. Boş bırakılabilir."),
        new("legal.hosting", "Impressum", "Sunucu (hosting) sağlayıcısı", Kind.Text, "", 0, 200, "Datenschutz'da yazılır. Örnek: Hetzner Online GmbH, Industriestr. 25, 91710 Gunzenhausen."),
        new("announcement", "Duyuru", "Duyuru / bakım mesajı", Kind.Text, "", 0, 200, "Oyunun üstünde gösterilir. Boş bırakılırsa görünmez."),
    ];

    private readonly ConcurrentDictionary<string, string> _values = new();
    private volatile bool _loaded;

    public static Def? Find(string key) => Defs.FirstOrDefault(d => d.Key == key);

    private void EnsureLoaded()
    {
        if (_loaded) return;
        lock (_values)
        {
            if (_loaded) return;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            foreach (var s in db.GameSettings.AsNoTracking().ToList()) _values[s.Key] = s.Value;
            _loaded = true;
        }
    }

    public string Get(string key)
    {
        EnsureLoaded();
        return _values.TryGetValue(key, out var v) ? v : Find(key)?.Default ?? "";
    }

    public bool IsDefault(string key) { EnsureLoaded(); return !_values.ContainsKey(key); }

    public bool Bool(string key) => Get(key) == "1";

    /// <summary>Sitenin kök adresi: ayar boşsa isteğin geldiği adres (Nginx arkasında https, ForwardedHeaders ile).</summary>
    public string BaseUrl(HttpRequest req)
    {
        var b = Get("site.baseUrl");
        return b.Length > 0 ? b : $"{req.Scheme}://{req.Host}";
    }

    public int Int(string key) => int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : int.Parse(Find(key)!.Default);

    /// <summary>Değeri doğrular; hata varsa Türkçe mesaj döner. Boş değer = varsayılana dön.</summary>
    public static string? Validate(Def d, string value)
    {
        switch (d.Kind)
        {
            case Kind.Int:
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return "Tam sayı olmalı.";
                if (n < d.Min || n > d.Max) return $"{d.Min} ile {d.Max} arasında olmalı.";
                return null;
            case Kind.Bool:
                return value is "0" or "1" ? null : "Açık (1) ya da kapalı (0) olmalı.";
            case Kind.Choice:
                return d.OptionList.Any(o => o.Value == value) ? null : "Listeden bir seçenek seç.";
            case Kind.Text or Kind.Lines:
                if (value.Length > d.Max) return $"En fazla {d.Max} karakter.";
                if (value.Length == 0) return null;
                if (d.Key == "site.baseUrl" && !IsBaseUrl(value))
                    return "Tam adres olmalı: https://alanadi.de (yol, ? ve # olmadan, sonunda / yok).";
                if (d.Key == "legal.email" && !System.Text.RegularExpressions.Regex.IsMatch(value, @"^[^@\s<>]+@[^@\s<>]+\.[^@\s<>]{2,}$"))
                    return "Geçerli bir e-posta adresi olmalı (ör. ad@alanadi.de).";
                if (d.Key == "ads.client" && !System.Text.RegularExpressions.Regex.IsMatch(value, @"^ca-pub-\d{16}$"))
                    return "ca-pub- ve 16 rakam olmalı (ör. ca-pub-1234567890123456).";
                return null;
            case Kind.Mix:
                try { ParseMix(value); return null; } catch (FormatException e) { return e.Message; }
            case Kind.Counts:
                try { ParseCounts(value, d.Min, d.Max); return null; } catch (FormatException e) { return e.Message; }
        }
        return null;
    }

    private static bool IsBaseUrl(string v) =>
        Uri.TryCreate(v, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")
        && !v.EndsWith('/') && u.AbsolutePath == "/" && u.Query.Length == 0 && u.Fragment.Length == 0 && u.UserInfo.Length == 0;

    public async Task SetAsync(GameDbContext db, string key, string? value)
    {
        var row = await db.GameSettings.FindAsync(key);
        if (string.IsNullOrEmpty(value) && Find(key)?.Kind is not (Kind.Text or Kind.Lines) || value == Find(key)?.Default)
        {
            if (row is not null) db.GameSettings.Remove(row);
            await db.SaveChangesAsync();
            _values.TryRemove(key, out _);
            return;
        }
        if (row is null) db.GameSettings.Add(row = new GameSetting { Key = key });
        row.Value = value ?? "";
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        _values[key] = row.Value;
    }

    // ---------- Bölüm ayarları ----------
    public Dictionary<string, int> MixFor(int level) => Pick(ParseMix(Get("level.mix")), level);
    /// <summary>KEL-137: bölümde en az kaç A1 ve A2 kelimesi olmalı. Sadece A1 olan ilk bölümlerde boş; toplam, kelime sayısını aşmaz.</summary>
    public Dictionary<string, int> EasyWordsFor(int level)
    {
        if (MixFor(level).All(m => m.Key == "A1" || m.Value == 0)) return [];
        var count = WordCountFor(level);
        var a1 = Math.Min(Int("level.minA1"), count);
        var a2 = Math.Min(Int("level.minA2"), count - a1);
        return new() { ["A1"] = a1, ["A2"] = a2 };
    }
    public int WordCountFor(int level) => Pick(ParseCounts(Get("level.wordCount"), 2, 8), level);
    public int MaxWordLength(int level) => Math.Min(Int("level.wordLengthStart") + (LevelGenerator.DifficultyLevel(level) + 1) / 2, 15);
    public int MaxTotalLetters(int level) => LevelGenerator.LetterBudget(level, WordCountFor(level), Int("level.totalLettersMax"));

    /// <summary>KEL-82: bölümün türü (<see cref="LevelKinds"/>).</summary>
    public string KindOf(int level) => LevelKinds.Of(level, Int("kind.listenEvery"), Int("kind.articleEvery"), Int("kind.examEvery"), Int("kind.speedEvery"));
    /// <summary>KEL-105: hız bölümünün geri sayımı (saniye).</summary>
    public int SpeedLimit(int words) => words * Int("kind.speedSeconds");
    public int KindReward(string kind) => kind switch
    {
        LevelKinds.Exam => Int("kind.examChest"),
        LevelKinds.Listen or LevelKinds.Article or LevelKinds.Speed => Int("kind.bonusCoins"),
        _ => 0,
    };

    /// <summary>KEL-79: bu bölümde kelimenin Türkçesi baştan görünür mü? Yeni kelimede ayara göre, tekrar kelimesinde hayır.</summary>
    public bool ShowsMeaning(int level, bool isNew) => Get("hint.showNewMeaning") switch
    {
        "all" => isNew,
        "a1a2" => isNew && LevelGenerator.CefrOf(level) is ("A1" or "A2"),
        _ => level <= 3,
    };
    public ScoreRules ScoreRules => new(Int("score.levelBonusBase"), Int("score.levelBonusPerLevel"), Int("score.speedBonusMax"), Int("score.recallBonus"));

    private static T Pick<T>(List<(int Upto, T Value)> ranges, int level) =>
        ranges.First(r => level <= r.Upto).Value;

    private static readonly string[] Levels = ["A1", "A2", "B1", "B2"];

    public static List<(int Upto, Dictionary<string, int> Value)> ParseMix(string text)
    {
        var list = new List<(int, Dictionary<string, int>)>();
        foreach (var (upto, body) in Ranges(text))
        {
            var mix = new Dictionary<string, int>();
            foreach (var part in body.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var kv = part.Split('=', StringSplitOptions.TrimEntries);
                var cefr = kv[0].ToUpperInvariant();
                if (kv.Length != 2 || !Levels.Contains(cefr) || !int.TryParse(kv[1], out var pct) || pct < 0 || pct > 100)
                    throw new FormatException($"\"{part}\" anlaşılamadı (örnek: A1=60).");
                if (pct > 0) mix[cefr] = pct;
            }
            if (mix.Values.Sum() != 100) throw new FormatException($"{(upto == int.MaxValue ? "*" : upto.ToString())} aralığının toplamı 100 olmalı.");
            list.Add((upto, mix));
        }
        return list;
    }

    public static List<(int Upto, int Value)> ParseCounts(string text, int min, int max)
    {
        var list = new List<(int, int)>();
        foreach (var (upto, body) in Ranges(text))
        {
            if (!int.TryParse(body, out var n) || n < min || n > max) throw new FormatException($"Kelime sayısı {min}–{max} arasında olmalı (\"{body}\").");
            list.Add((upto, n));
        }
        return list;
    }

    private static List<(int Upto, string Body)> Ranges(string text)
    {
        var list = new List<(int, string)>();
        var last = 0;
        foreach (var seg in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = seg.IndexOf(':');
            if (i <= 0) throw new FormatException($"\"{seg}\" anlaşılamadı (örnek: 10:A1=100).");
            var head = seg[..i].Trim();
            int upto;
            if (head == "*") upto = int.MaxValue;
            else if (!int.TryParse(head, out upto) || upto <= last) throw new FormatException("Bölüm sınırları küçükten büyüğe sıralı olmalı.");
            if (list.Count > 0 && list[^1].Item1 == int.MaxValue) throw new FormatException("* son aralık olmalı.");
            list.Add((upto, seg[(i + 1)..].Trim()));
            last = upto;
        }
        if (list.Count == 0 || list[^1].Item1 != int.MaxValue) throw new FormatException("Son aralık * ile bitmeli.");
        return list;
    }
}

public record ScoreRules(int LevelBonusBase = 50, int LevelBonusPerLevel = 10, int SpeedBonusMax = 120, int RecallBonus = 20);
