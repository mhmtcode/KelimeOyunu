using System.Net;
using System.Text;
using KelimeOyunu.Models;

namespace KelimeOyunu.Services;

/// <summary>
/// Oyuna girmeden okunabilen Türkçe sayfalar: Hakkımızda, İletişim ve konu konu kelime listeleri.
/// Kelimeler veritabanından gelir (WordCache): panelde düzeltilen ya da pasife alınan kelime burada da değişir.
/// Reklam kodu bu sayfalara yüklenmez.
/// </summary>
public static class ContentPages
{
    public const string WordsPath = "/almanca-kelimeler";

    public sealed record Example(string German, string Turkish);

    /// <summary>Topics: Word.Topic değerleri. Slug adresin son parçasıdır; yayınlandıktan sonra değiştirilmez.</summary>
    public sealed record TopicPage(string Slug, string Icon, string Title, string German, string[] Topics, string Intro, string Tip, Example[] Examples);

    public static readonly TopicPage[] Topics =
    [
        new("resmi-daireler", "🏛️", "Resmî daireler", "Behörden", ["Behörden"],
            "Adres kaydı, oturum izni, form doldurma: Almanya'da yeni bir hayata başlarken en çok gereken kelimeler bunlar. DTZ'de de resmî mektup okurken ve form anlarken karşına çıkarlar.",
            "-ung ile biten isimler neredeyse her zaman die alır: die Anmeldung, die Bescheinigung, die Mahnung.",
            [
                new("Ich möchte mich anmelden.", "Kaydımı yaptırmak istiyorum."),
                new("Welche Unterlagen brauche ich?", "Hangi belgelere ihtiyacım var?"),
                new("Bitte füllen Sie dieses Formular aus.", "Lütfen bu formu doldurun."),
                new("Haben Sie einen Termin?", "Randevunuz var mı?"),
                new("Wo muss ich unterschreiben?", "Nereyi imzalamam gerekiyor?"),
            ]),
        new("is-hayati", "💼", "İş hayatı", "Arbeit", ["Arbeit"],
            "İş arama, başvuru, çalışma saatleri ve maaş üzerine kelimeler. İş ilanı okurken, görüşmede ve iş arkadaşlarınla konuşurken kullanırsın.",
            "Erkek meslek adı der, kadın meslek adı die alır ve çoğunlukla -in ile biter: der Elektriker, die Elektrikerin.",
            [
                new("Ich suche eine Stelle als Elektriker.", "Elektrikçi olarak iş arıyorum."),
                new("Wann kann ich anfangen?", "Ne zaman başlayabilirim?"),
                new("Ich arbeite von Montag bis Freitag.", "Pazartesiden cumaya kadar çalışıyorum."),
                new("Ich bin krank und kann heute nicht kommen.", "Hastayım, bugün gelemiyorum."),
                new("Wie hoch ist der Stundenlohn?", "Saat ücreti ne kadar?"),
            ]),
        new("ev-ve-kiralama", "🏠", "Ev ve kiralama", "Wohnen", ["Wohnen"],
            "Odalar, eşyalar, kira ve komşuluk. Ev ararken, ev sahibine yazarken ve evde bir şey bozulduğunda bu kelimeler gerekir.",
            "Birleşik isimlerde artikeli son kelime belirler: das Haus + die Tür = die Haustür.",
            [
                new("Ist die Wohnung noch frei?", "Daire hâlâ boş mu?"),
                new("Wie hoch ist die Miete?", "Kira ne kadar?"),
                new("Die Heizung funktioniert nicht.", "Kalorifer çalışmıyor."),
                new("Wann ist die Besichtigung?", "Evi ne zaman gezebilirim?"),
                new("Unser Nachbar ist sehr nett.", "Komşumuz çok nazik."),
            ]),
        new("saglik", "🩺", "Sağlık", "Gesundheit", ["Gesundheit", "Körper"],
            "Doktorda, eczanede ve acil durumda gereken kelimeler, vücudun bölümleriyle birlikte. Şikâyetini anlatabilmek için önce buradan başlamak iyi olur.",
            "Schmerzen kelimesi bu anlamda çoğul kullanılır: \"Ich habe Kopfschmerzen\" (başım ağrıyor).",
            [
                new("Ich habe seit gestern Fieber.", "Dünden beri ateşim var."),
                new("Mein Rücken tut weh.", "Sırtım ağrıyor."),
                new("Ich brauche einen Termin beim Arzt.", "Doktordan randevu almam gerekiyor."),
                new("Wie oft muss ich das Medikament nehmen?", "İlacı ne sıklıkla almam gerekiyor?"),
                new("Ich bin gegen Nüsse allergisch.", "Kuruyemişe alerjim var."),
            ]),
        new("alisveris", "🛒", "Alışveriş", "Einkaufen", ["Einkaufen"],
            "Fiyat sorma, ödeme, iade ve indirim. Mağazada konuşurken de reklam broşürü okurken de işine yarar.",
            "Kasada sık duyacağın soru: \"Bar oder mit Karte?\" Bar nakit demektir.",
            [
                new("Was kostet das?", "Bu ne kadar?"),
                new("Kann ich mit Karte bezahlen?", "Kartla ödeyebilir miyim?"),
                new("Ich möchte diese Hose umtauschen.", "Bu pantolonu değiştirmek istiyorum."),
                new("Haben Sie das eine Nummer größer?", "Bunun bir beden büyüğü var mı?"),
                new("Ich brauche den Kassenbon.", "Kasa fişine ihtiyacım var."),
            ]),
        new("yemek-ve-icecek", "🍎", "Yemek ve içecek", "Essen und Trinken", ["Essen"],
            "Meyve, sebze, içecek ve mutfak kelimeleri. Çoğu A1 seviyesinde, yani Almancaya yeni başlayanlar için iyi bir ilk konu.",
            "-e ile biten meyve ve sebzelerin çoğu die alır: die Banane, die Tomate, die Bohne. der Apfel ise der alır.",
            [
                new("Ich hätte gern einen Kaffee.", "Bir kahve rica ediyorum."),
                new("Die Rechnung, bitte.", "Hesap lütfen."),
                new("Ich esse kein Schweinefleisch.", "Domuz eti yemiyorum."),
                new("Das Essen schmeckt sehr gut.", "Yemek çok lezzetli."),
                new("Möchten Sie etwas trinken?", "Bir şey içmek ister misiniz?"),
            ]),
        new("aile", "👨‍👩‍👧", "Aile", "Familie", ["Familie"],
            "Akrabalar, çocuklar ve aile hayatı. DTZ'nin konuşma bölümünde kendini tanıtırken ailenden de söz edebilirsin.",
            "Kişilerde artikel çoğunlukla cinsiyete uyar: der Vater, die Mutter. Ama das Mädchen das alır, çünkü küçültme eki -chen kelimeyi das yapar.",
            [
                new("Ich habe zwei Kinder.", "İki çocuğum var."),
                new("Meine Schwester wohnt in Köln.", "Kız kardeşim Köln'de oturuyor."),
                new("Sind Sie verheiratet?", "Evli misiniz?"),
                new("Mein Sohn geht in die Kita.", "Oğlum kreşe gidiyor."),
                new("Am Wochenende besuchen wir die Großeltern.", "Hafta sonu büyükanne ve büyükbabayı ziyaret ediyoruz."),
            ]),
        new("okul-ve-kurs", "🎓", "Okul ve kurs", "Schule", ["Schule"],
            "Almanca kursunda ve çocuğunun okulunda duyacağın kelimeler: ders, sınav, veli toplantısı, karne.",
            "Prüfung (sınav) fiiliyle birlikte öğrenilir: eine Prüfung machen (sınava girmek), eine Prüfung bestehen (sınavı geçmek).",
            [
                new("Können Sie das bitte wiederholen?", "Bunu tekrar eder misiniz lütfen?"),
                new("Ich habe die Prüfung bestanden.", "Sınavı geçtim."),
                new("Wann beginnt der Kurs?", "Kurs ne zaman başlıyor?"),
                new("Heute Abend ist Elternabend.", "Bu akşam veli toplantısı var."),
                new("Ich lerne jeden Tag zehn neue Wörter.", "Her gün on yeni kelime öğreniyorum."),
            ]),
        new("ulasim-ve-yolculuk", "🚆", "Ulaşım ve yolculuk", "Verkehr und Reisen", ["Verkehr", "Reisen"],
            "Tren, otobüs, araba ve seyahat. DTZ'nin dinleme bölümünde istasyon ve trafik anonslarında bu kelimelerle karşılaşabilirsin.",
            "Ayrılabilen fiillere dikkat et: einsteigen, \"Ich steige ein\" olur (biniyorum). aussteigen ve umsteigen de böyledir.",
            [
                new("Der Zug hat zehn Minuten Verspätung.", "Trenin on dakika gecikmesi var."),
                new("Wo muss ich umsteigen?", "Nerede aktarma yapmam gerekiyor?"),
                new("Eine Fahrkarte nach Berlin, bitte.", "Berlin'e bir bilet lütfen."),
                new("Von welchem Gleis fährt der Zug ab?", "Tren hangi perondan kalkıyor?"),
                new("Ich fahre mit dem Bus zur Arbeit.", "İşe otobüsle gidiyorum."),
            ]),
        new("konusma-ve-yazisma", "💬", "Konuşma ve yazışma", "Kommunikation", ["Kommunikation"],
            "Telefon, mektup, e-posta ve günlük konuşma kelimeleri. DTZ'nin yazma bölümünde kısa bir mektup ya da e-posta yazarsın, bu liste orada da işine yarar.",
            "Resmî yazışma \"Sehr geehrte Damen und Herren\" ile başlar, \"Mit freundlichen Grüßen\" ile biter.",
            [
                new("Können Sie bitte langsamer sprechen?", "Daha yavaş konuşur musunuz lütfen?"),
                new("Ich habe eine Frage.", "Bir sorum var."),
                new("Ich rufe Sie morgen an.", "Sizi yarın ararım."),
                new("Was bedeutet dieses Wort?", "Bu kelime ne demek?"),
                new("Vielen Dank für Ihre Antwort.", "Cevabınız için çok teşekkürler."),
            ]),
        new("zaman", "⏰", "Zaman", "Zeit", ["Zeit"],
            "Günler, aylar, saat ve sıklık bildiren kelimeler. Randevu alırken bunlar olmadan olmaz.",
            "Günler, aylar ve mevsimler der alır: der Montag, der Januar, der Sommer.",
            [
                new("Wie spät ist es?", "Saat kaç?"),
                new("Der Termin ist am Montag um neun Uhr.", "Randevu pazartesi saat dokuzda."),
                new("Ich habe heute keine Zeit.", "Bugün vaktim yok."),
                new("Im Sommer fahren wir in die Türkei.", "Yazın Türkiye'ye gidiyoruz."),
                new("Ich lerne seit einem Jahr Deutsch.", "Bir yıldır Almanca öğreniyorum."),
            ]),
        new("kiyafet", "👕", "Kıyafet", "Kleidung", ["Kleidung"],
            "Giysiler, ayakkabılar ve aksesuarlar. Renkler ve bedenlerle birlikte çalışırsan mağazada hemen kullanabilirsin.",
            "die Hose (pantolon) ve die Brille (gözlük) Almancada tekildir: \"Die Hose ist zu lang.\"",
            [
                new("Die Jacke ist mir zu klein.", "Ceket bana küçük geliyor."),
                new("Kann ich das anprobieren?", "Bunu deneyebilir miyim?"),
                new("Welche Größe haben Sie?", "Kaç beden giyiyorsunuz?"),
                new("Im Winter brauche ich warme Schuhe.", "Kışın sıcak tutan ayakkabıya ihtiyacım var."),
                new("Das Kleid steht dir gut.", "Elbise sana yakışıyor."),
            ]),
    ];

    private static readonly (string Cefr, string Name)[] Levels = [("A1", "başlangıç"), ("A2", "temel"), ("B1", "orta, DTZ hedefi"), ("B2", "orta üstü")];

    /// <summary>Site haritası ve bağlantılar için bütün adresler. İletişim sayfası e-posta girilince eklenir.</summary>
    public static IEnumerable<string> Paths(GameSettings s)
    {
        yield return WordsPath;
        foreach (var t in Topics) yield return WordsPath + "/" + t.Slug;
        yield return "/hakkimizda";
        if (HasMail(s)) yield return "/iletisim";
    }

    public static void MapContentPages(this WebApplication app)
    {
        string[] get = ["GET", "HEAD"];
        app.MapMethods("/hakkimizda", get, (HttpContext c, GameSettings s) => Html(c, About(s, Base(c, s))));
        app.MapMethods("/iletisim", get, (HttpContext c, GameSettings s) => Html(c, Contact(s, Base(c, s))));
        app.MapMethods(WordsPath, get, async (HttpContext c, GameSettings s, WordCache words) =>
            Html(c, Index((await words.GetAsync()).ById.Values, Base(c, s))));
        app.MapMethods(WordsPath + "/{slug}", get, async (string slug, HttpContext c, GameSettings s, WordCache words) =>
            Topics.FirstOrDefault(t => t.Slug == slug) is { } topic
                ? Html(c, Topic(topic, (await words.GetAsync()).ById.Values, Base(c, s)))
                : Results.NotFound());
    }

    private static string Base(HttpContext c, GameSettings s) => E(s.BaseUrl(c.Request));
    private static IResult Html(HttpContext c, string html)
    {
        c.Response.Headers.CacheControl = "no-cache";
        return Results.Content(html, "text/html; charset=utf-8");
    }

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static bool HasMail(GameSettings s) => s.Get("legal.email").Trim().Length > 0;
    private static List<Word> Of(TopicPage t, IEnumerable<Word> words) => words.Where(w => w.Topic is not null && t.Topics.Contains(w.Topic)).ToList();

    private const string PlayButton = "<p class=\"center\"><a class=\"play\" href=\"/\">Bu kelimeleri oynayarak öğren ▶</a></p>\n";

    private static string About(GameSettings s, string baseUrl)
    {
        var owner = s.Get("legal.name").Trim();
        var b = new StringBuilder("<h1>Hakkımızda</h1>\n");
        b.Append("<p>Wordfinde, Almanca öğrenen Türkçe konuşanlar için ücretsiz bir kelime oyunudur. Amacı tek: Almanca kelimeleri artikeliyle birlikte öğretmek ve akılda kalmasını sağlamak.</p>\n");
        b.Append("<h2>Neden bir oyun?</h2>\n<p>Uzun kelime listelerini ezberlemek çabuk sıkar, sıkılınca da tekrar yarım kalır. Wordfinde'de harf karolarını birleştirip kelimeyi kendin bulursun. Bulduğun anda artikeli, Almancası ve Türkçesi ekrana gelir.</p>\n");
        b.Append("<h2>Nasıl öğretiyor?</h2>\n<ul>\n<li><b>Artikel hep yanında:</b> <span class=\"a-der\">der</span> <span class=\"a-die\">die</span> <span class=\"a-das\">das</span> her isimle birlikte ve kendi rengiyle gösterilir.</li>\n<li><b>Kolaydan zora:</b> İlk bölümlerde A1 kelimeleri var, ilerledikçe A2, B1 ve B2 kelimeleri karışır.</li>\n<li><b>Aralıklı tekrar:</b> Zorlandığın kelimeler daha sık, bildiklerin daha seyrek karşına çıkar.</li>\n<li><b>Takılmak yok:</b> Bir süre ilerleyemezsen oyun ipucu verir.</li>\n</ul>\n");
        b.Append("<h2>Hangi kelimeler var?</h2>\n<p>Günlük hayatta ve Deutsch-Test für Zuwanderer (DTZ) hazırlığında gereken A1–B2 kelimeleri: iş, ev, resmî daireler, sağlık, alışveriş ve daha fazlası. Bir kısmını oyuna girmeden <a href=\"" + WordsPath + "\">konu konu kelime listelerinde</a> okuyabilirsin. Wordfinde bağımsız bir projedir, sınavı düzenleyen kurumlarla bağlantısı yoktur.</p>\n");
        b.Append("<h2>Kim yapıyor?</h2>\n<p>" + (owner.Length > 0 ? $"Siteyi {E(owner)} işletiyor. " : "") + "Yasal bilgiler <a href=\"/impressum\">Impressum</a> sayfasında. Yanlış bir çeviri görürsen ya da bir fikrin varsa <a href=\"/iletisim\">bize yaz</a>.</p>\n");
        b.Append("<p class=\"center\"><a class=\"play\" href=\"/\">Hemen oyna ▶</a></p>");
        return Page("Hakkımızda", "Wordfinde nedir, Almanca kelimeleri nasıl öğretir ve kim yapıyor?", b.ToString(), baseUrl, "/hakkimizda");
    }

    private static string Contact(GameSettings s, string baseUrl)
    {
        var mail = s.Get("legal.email").Trim();
        var b = new StringBuilder("<h1>İletişim</h1>\n<p>Soru, öneri, yanlış çeviri ya da teknik sorun: hepsini yazabilirsin. Türkçe veya Almanca yazman yeterli.</p>\n");
        if (mail.Length > 0) b.Append($"<h2>E-posta</h2>\n<p><a href=\"mailto:{E(mail)}\">{E(mail)}</a></p>\n");
        b.Append("<h2>Oyunun içinden</h2>\n<p>Haritada ya da Ayarlar'da <b>💬 Fikrini yaz</b> düğmesine dokun. Mesajın bir kod alır. Bu mesajlara kişisel bilgi yazma.</p>\n");
        b.Append("<h2>Yanlış kelime bildirirken</h2>\n<p>Almanca kelimeyi, gördüğün çeviriyi ve sence doğrusunu yaz. Böylece hatayı hızlıca bulabiliriz.</p>\n");
        b.Append("<h2>Hesap ve veriler</h2>\n<p>Verilerinin silinmesini" + (mail.Length > 0 ? " e-postayla" : "") + " isteyebilirsin, oyuncu adını yazman yeterli. Ayrıntılar <a href=\"/datenschutz\">Datenschutz</a> sayfasında, posta adresi ve sorumlu kişi <a href=\"/impressum\">Impressum</a> sayfasında.</p>");
        return Page("İletişim", "Wordfinde'ye ulaş: soru, öneri, yanlış çeviri bildirimi ve veri silme isteği.", b.ToString(), baseUrl, "/iletisim", index: mail.Length > 0);
    }

    private static string Index(IEnumerable<Word> words, string baseUrl)
    {
        var all = words.ToList();
        var b = new StringBuilder("<h1>Konu konu Almanca kelimeler</h1>\n<p>DTZ hazırlığında ve günlük hayatta gereken A1–B2 kelimeleri, artikelleri ve Türkçe anlamlarıyla. Her konuda örnek cümleler ve küçük bir artikel ipucu da var.</p>\n<div class=\"topics\">\n");
        foreach (var t in Topics)
            b.Append($"<a href=\"{WordsPath}/{t.Slug}\"><span class=\"ico\" aria-hidden=\"true\">{t.Icon}</span><b>{E(t.Title)}</b><small><span lang=\"de\">{E(t.German)}</span> · {Of(t, all).Count} kelime</small></a>\n");
        b.Append("</div>\n<h2>der, die, das: sona bakarak tahmin et</h2>\n<p>Almancada artikel çoğu zaman ezberlenir, ama kelimenin sonu sık sık ipucu verir:</p>\n<ul>\n");
        b.Append("<li><span class=\"a-die\">die</span> -ung, -heit, -keit, -schaft, -tion: die Wohnung, die Gesundheit, die Information</li>\n");
        b.Append("<li><span class=\"a-der\">der</span> günler, aylar, mevsimler ve -ling: der Montag, der Mai, der Frühling</li>\n");
        b.Append("<li><span class=\"a-das\">das</span> küçültme eki -chen, -lein ve isim olarak kullanılan fiiller: das Mädchen, das Essen</li>\n</ul>\n");
        b.Append("<h2>Nasıl çalışmalı?</h2>\n<p>Bir konu seç, önce örnek cümleleri sesli oku. Sonra listeden on kelime al ve artikeliyle birlikte söyle. Ertesi gün aynı on kelimeyi listeye bakmadan hatırlamayı dene. Oyun bu tekrarı senin yerine planlar.</p>\n");
        b.Append(PlayButton);
        return Page("Konu konu Almanca kelimeler (A1–B2, DTZ)", "Resmî daireler, iş, ev, sağlık ve daha fazlası: DTZ için Almanca kelimeler, der/die/das artikelleri ve Türkçe anlamlarıyla.", b.ToString(), baseUrl, WordsPath);
    }

    private static string Topic(TopicPage t, IEnumerable<Word> words, string baseUrl)
    {
        var list = Of(t, words);
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var b = new StringBuilder($"<p class=\"muted\"><a href=\"{WordsPath}\">← Bütün konular</a></p>\n<h1>{t.Icon} {E(t.Title)} <span class=\"de\" lang=\"de\">{E(t.German)}</span></h1>\n<p>{E(t.Intro)}</p>\n");
        b.Append($"<div class=\"tr\"><b>İpucu:</b> {E(t.Tip)}</div>\n<h2>Örnek cümleler</h2>\n<ul class=\"ex\">\n");
        foreach (var x in t.Examples) b.Append($"<li><b lang=\"de\">{E(x.German)}</b><br>{E(x.Turkish)}</li>\n");
        b.Append("</ul>\n");
        foreach (var (cefr, name) in Levels)
        {
            var part = list.Where(w => w.Cefr == cefr).OrderBy(w => w.German, StringComparer.Create(de, ignoreCase: true)).ToList();
            if (part.Count == 0) continue;
            b.Append($"<h2>{cefr} kelimeleri <span class=\"muted\">({name}, {part.Count} kelime)</span></h2>\n<table>\n<thead><tr><th scope=\"col\">Almanca</th><th scope=\"col\">Türkçe</th></tr></thead>\n<tbody>\n");
            foreach (var w in part)
            {
                var article = w.Article is "der" or "die" or "das" ? $"<span class=\"a-{w.Article}\">{w.Article}</span> " : "";
                var plural = string.IsNullOrWhiteSpace(w.Plural) ? "" : $"<small>çoğul: <span lang=\"de\">die {E(w.Plural)}</span></small>";
                b.Append($"<tr><td><span lang=\"de\">{article}{E(w.German)}</span>{plural}</td><td>{E(w.Turkish)}</td></tr>\n");
            }
            b.Append("</tbody>\n</table>\n");
        }
        b.Append(PlayButton + "<h2>Diğer konular</h2>\n<p class=\"more\">");
        b.Append(string.Join(" · ", Topics.Where(o => o != t).Select(o => $"<a href=\"{WordsPath}/{o.Slug}\">{E(o.Title)}</a>")));
        b.Append("</p>");
        return Page($"{t.Title}: Almanca kelimeler ({t.German})", $"{t.Title} konusunda {list.Count} Almanca kelime: der/die/das artikelleri, Türkçe anlamları ve örnek cümleler. A1–B2 ve DTZ hazırlığı.", b.ToString(), baseUrl, WordsPath + "/" + t.Slug);
    }

    private const string Css = """
        .a-der,.a-die,.a-das{color:#fff;font-weight:800;padding:0 6px;border-radius:6px}
        .a-der{background:#1f5fd1}.a-die{background:#c8184a}.a-das{background:#0a7a42}
        .center{text-align:center;margin:24px 0}.play{display:inline-block;background:#3813c2;color:#fff;font-weight:800;text-decoration:none;padding:12px 22px;border-radius:14px}
        .topics{display:grid;grid-template-columns:repeat(auto-fill,minmax(150px,1fr));gap:10px;margin:16px 0}
        .topics a{display:block;background:#f3efff;border-radius:14px;padding:12px;text-decoration:none;color:#1f1640}
        .topics .ico{font-size:26px;display:block}.topics b,.topics small{display:block}.topics small{color:#5b5480}
        .de{color:#5b5480;font-weight:600;font-size:.7em}.ex{padding-left:18px}.ex li{margin:0 0 8px}
        table{width:100%;border-collapse:collapse;font-size:15px}th{text-align:left;font-size:13px;color:#5b5480}
        th,td{padding:7px 6px;border-bottom:1px solid #e7e1f7;vertical-align:top;overflow-wrap:anywhere}td:first-child,th:first-child{width:52%}td small{display:block;color:#5b5480}
        .more{line-height:2}footer{line-height:2}
        """;

    private const string Footer = "<footer><a href=\"/\">Oyun</a> <a href=\"" + WordsPath + "\">Kelimeler</a> <a href=\"/hakkimizda\">Hakkımızda</a> <a href=\"/iletisim\">İletişim</a> <a href=\"/impressum\">Impressum</a> <a href=\"/datenschutz\">Datenschutz</a></footer>";

    private static string Page(string title, string description, string body, string baseUrl, string path, bool index = true) =>
        LegalPages.Document("tr", title, body, baseUrl, path, index, Footer, description, Css);
}
