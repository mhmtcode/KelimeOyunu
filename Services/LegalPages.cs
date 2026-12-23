using System.Net;
using System.Text;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-63: Impressum (§ 5 DDG) ve Datenschutzerklärung (DSGVO). Kişisel bilgiler (ad, adres, e-posta ...) koda yazılmaz,
/// panelden girilir (Ayarlar → Impressum). Metin Almancadır (hukuken geçerli olan); başta kısa bir Türkçe özet vardır.
/// Kullanıcıdan gelen her değer HTML'e çevrilerek yazılır. baseUrl parametresi çağıran tarafından zaten HTML'e çevrilmiş gelir.
/// </summary>
public static class LegalPages
{
    /// <summary>Metinlerin son gözden geçirildiği tarih. Metin değişince güncellenir.</summary>
    public const string Updated = "23.12.2026";

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string Lines(string s) => string.Join("<br>", s.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(E));

    /// <summary>Zorunlu alanlar (ad, adres, e-posta) doluysa sayfalar tamamdır; değilse arama motorlarına kapalı ve uyarılıdır.</summary>
    public static bool Complete(GameSettings s) =>
        s.Get("legal.name").Trim().Length > 0 && s.Get("legal.address").Trim().Length > 0 && s.Get("legal.email").Trim().Length > 0;

    private static string Missing(string label) => $"<span class=\"missing\">[{E(label)} fehlt]</span>";

    private static string Controller(GameSettings s)
    {
        var name = s.Get("legal.name").Trim();
        var addr = s.Get("legal.address").Trim();
        return (name.Length > 0 ? E(name) : Missing("Name")) + "<br>" + (addr.Length > 0 ? Lines(addr) : Missing("Anschrift"));
    }

    private static string Mail(GameSettings s)
    {
        var m = s.Get("legal.email").Trim();
        return m.Length > 0 ? $"<a href=\"mailto:{E(m)}\">{E(m)}</a>" : Missing("E-Mail");
    }

    private static string Shell(string title, string body, string baseUrl, string path, bool complete)
    {
        const string footer = "<footer><a href=\"/\">← Zum Spiel</a><a href=\"/impressum\">Impressum</a><a href=\"/datenschutz\">Datenschutz</a></footer>";
        var warning = complete ? "" : "<div class=\"warn\"><b>Hinweis für den Betreiber:</b> Pflichtangaben fehlen. Bitte im Adminbereich unter <i>Einstellungen → Impressum</i> Name, Anschrift und E-Mail eintragen. Bis dahin ist diese Seite für Suchmaschinen gesperrt.</div>\n";
        return Document("de", title, warning + body, baseUrl, path, complete, footer);
    }

    /// <summary>Oyun dışındaki sayfaların ortak iskeleti (yasal sayfalar ve ContentPages). body ve footer hazır HTML'dir.</summary>
    internal static string Document(string lang, string title, string body, string baseUrl, string path, bool index, string footer, string? description = null, string? css = null)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"" + lang + "\">\n<head>\n<meta charset=\"utf-8\">\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append($"<title>{E(title)} – Wordfinde</title>\n");
        sb.Append($"<meta name=\"robots\" content=\"{(index ? "index, follow" : "noindex, nofollow")}\">\n");
        sb.Append($"<link rel=\"canonical\" href=\"{baseUrl}{path}\">\n");
        if (description is not null)
            sb.Append($"<meta name=\"description\" content=\"{E(description)}\">\n<meta property=\"og:title\" content=\"{E(title)}\">\n<meta property=\"og:description\" content=\"{E(description)}\">\n<meta property=\"og:url\" content=\"{baseUrl}{path}\">\n<meta property=\"og:image\" content=\"{baseUrl}/icons/og-image.png\">\n");
        sb.Append("<meta name=\"theme-color\" content=\"#d957d9\">\n<link rel=\"icon\" href=\"/favicon.ico\" sizes=\"any\">\n<style>\n");
        sb.Append("""
            *{box-sizing:border-box}
            body{margin:0;font-family:system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;line-height:1.6;color:#1f1640;background:linear-gradient(135deg,#ff6ad5,#a64fd0 45%,#3813c2) fixed;min-height:100vh}
            header{padding:18px 16px 4px;text-align:center}
            header a{color:#fff;font-weight:900;font-size:22px;letter-spacing:3px;text-decoration:none;text-shadow:0 2px 0 rgba(0,0,0,.2)}
            main{max-width:760px;margin:14px auto;padding:22px 20px 26px;background:#fff;border-radius:18px;box-shadow:0 8px 0 rgba(0,0,0,.18)}
            h1{font-size:26px;margin:0 0 6px}h2{font-size:18px;margin:24px 0 6px}p,li{font-size:15px}
            a{color:#3813c2}.muted{color:#6b6490;font-size:13px}.warn{background:#fff3cd;border:2px solid #ffc107;border-radius:10px;padding:10px 12px;margin:12px 0}
            .missing{background:#ffe3e3;color:#b00020;font-weight:700;padding:0 4px;border-radius:4px}
            .tr{background:#f3efff;border-radius:10px;padding:10px 14px;margin:12px 0}
            footer{text-align:center;padding:6px 16px 26px}footer a{color:#fff;margin:0 8px}
            """);
        if (css is not null) sb.Append('\n').Append(css);
        sb.Append("\n</style>\n</head>\n<body>\n<header><a href=\"/\">WORDFINDE</a></header>\n<main>\n");
        sb.Append(body);
        sb.Append("\n</main>\n" + footer + "\n</body>\n</html>\n");
        return sb.ToString();
    }

    public static string Impressum(GameSettings s, string baseUrl)
    {
        var phone = s.Get("legal.phone").Trim();
        var extra = s.Get("legal.extra").Trim();
        var b = new StringBuilder();
        b.Append("<h1>Impressum</h1>\n<p class=\"muted\">Angaben gemäß § 5 DDG (Digitale-Dienste-Gesetz)</p>\n");
        b.Append($"<h2>Anbieter</h2>\n<p>{Controller(s)}</p>\n");
        b.Append($"<h2>Kontakt</h2>\n<p>E-Mail: {Mail(s)}");
        if (phone.Length > 0) b.Append($"<br>Telefon: {E(phone)}");
        b.Append("</p>\n");
        if (extra.Length > 0) b.Append($"<h2>Weitere Angaben</h2>\n<p>{Lines(extra)}</p>\n");
        b.Append($"<h2>Verantwortlich für den Inhalt (§ 18 Abs. 2 MStV)</h2>\n<p>{Controller(s)}</p>\n");
        b.Append("<h2>Über Wordfinde</h2>\n<p>Wordfinde ist ein kostenloses Wortspiel zum Lernen deutscher Wörter (A1–B2, DTZ). Die Wortlisten und Übersetzungen wurden sorgfältig erstellt, können aber Fehler enthalten. Für die Richtigkeit wird keine Gewähr übernommen.</p>\n");
        b.Append("<h2>Haftung für Links</h2>\n<p>Diese Seite verlinkt teilweise auf externe Websites Dritter. Auf deren Inhalte haben wir keinen Einfluss und übernehmen dafür keine Gewähr. Für die Inhalte verlinkter Seiten ist stets der jeweilige Anbieter verantwortlich. Bei Bekanntwerden von Rechtsverletzungen entfernen wir solche Links umgehend.</p>\n");
        b.Append("<h2>Streitbeilegung</h2>\n<p>Wir sind nicht bereit und nicht verpflichtet, an Streitbeilegungsverfahren vor einer Verbraucherschlichtungsstelle teilzunehmen.</p>\n");
        b.Append("<p class=\"muted\">Siehe auch die <a href=\"/datenschutz\">Datenschutzerklärung</a>.</p>");
        return Shell("Impressum", b.ToString(), baseUrl, "/impressum", Complete(s));
    }

    public static string Datenschutz(GameSettings s, string baseUrl, int retentionDays)
    {
        var ads = s.Bool("ads.enabled");
        var hosting = s.Get("legal.hosting").Trim();
        var b = new StringBuilder();
        b.Append("<h1>Datenschutzerklärung</h1>\n");
        b.Append($"<p class=\"muted\">Stand: {Updated}</p>\n");
        b.Append("<div class=\"tr\" lang=\"tr\"><b>Kısaca (Türkçe):</b> Oyun için hesap açmana gerek yok; isim vermeden başlayabilir, istersen sonra bir oyuncu adı seçersin (gerçek adını yazma). Adın, puanın ve ilerlemen sunucuda saklanır, cihazında da bir giriş anahtarı tutulur. Oyun istatistikleri IP adresin olmadan, takma adla kaydedilir ve "
                 + retentionDays + " gün sonra silinir. Reklamlar açıksa Google'ın reklam çerezleri yalnızca senin iznin ile kullanılır; izni istediğin zaman Ayarlar'dan değiştirebilirsin. Oyunda yazdığın geri bildirimler 12 ay sonra silinir ve oyuncu adın olmadan yapay zekâ hizmeti Claude ile değerlendirilebilir; mesajına kişisel bilgi yazma. Seri hatırlatmasını ya da arkadaş ve düello bildirimlerini kendin açarsan tarayıcının bildirim adresi saklanır, ikisini de kapatınca silinir. Arkadaş eklersen arkadaşların adını, simgeni, bölümünü, serini ve birlikte oynadığınız düelloların sonucunu görür; davet bağlantını açan kişi adını ve simgeni görür. Verilerinin silinmesini e-posta ile isteyebilirsin. Hukuken geçerli olan metin aşağıdaki Almanca metindir.</div>\n");

        b.Append($"<h2>1. Verantwortlicher</h2>\n<p>{Controller(s)}<br>E-Mail: {Mail(s)}</p>\n");

        b.Append("<h2>2. Hosting und Server-Logfiles</h2>\n<p>Beim Aufruf dieser Website verarbeitet der Server technisch notwendige Daten: IP-Adresse, Datum und Uhrzeit, aufgerufene Adresse, Statuscode, übertragene Datenmenge sowie Browser- und Betriebssystemangaben (User-Agent). Die Verarbeitung ist für den sicheren und stabilen Betrieb erforderlich (Art. 6 Abs. 1 lit. f DSGVO). Die Logdateien werden automatisch rotiert und nach kurzer Zeit gelöscht.</p>\n");
        if (hosting.Length > 0) b.Append($"<p>Hosting-Anbieter (Auftragsverarbeiter): {E(hosting)}. Mit dem Anbieter besteht ein Vertrag zur Auftragsverarbeitung nach Art. 28 DSGVO.</p>\n");

        b.Append("<h2>3. Cloudflare (Content Delivery Network und Schutz)</h2>\n<p>Unsere Website wird über Cloudflare, Inc. (101 Townsend St, San Francisco, CA 94107, USA) ausgeliefert. Cloudflare leitet Anfragen über seine weltweiten Server, beschleunigt das Laden und schützt vor Angriffen und Missbrauch. Dabei wird deine IP-Adresse verarbeitet. Rechtsgrundlage ist unser berechtigtes Interesse an einem sicheren und schnellen Angebot (Art. 6 Abs. 1 lit. f DSGVO). Für die Übermittlung in die USA stützt sich Cloudflare auf das EU-US Data Privacy Framework und Standardvertragsklauseln. Cloudflare kann technisch notwendige Cookies zur Sicherheit setzen und nutzt, soweit aktiviert, eine cookielose, datensparsame Reichweitenmessung. Mehr: <a href=\"https://www.cloudflare.com/privacypolicy/\" rel=\"noopener\" target=\"_blank\">cloudflare.com/privacypolicy</a>.</p>\n");

        b.Append("<h2>4. Spielername und Spielfortschritt</h2>\n<p>Du brauchst kein Konto mit E-Mail oder Passwort. Du kannst sofort als Gast mit einem automatisch vergebenen Namen (z. B. „Oyuncu4821“) spielen und später einen freien Spielernamen wählen (bitte keinen Klarnamen verwenden). Wir speichern auf dem Server: Spielername, Punktestand, Münzen, freigeschaltete Level, gelernte Wörter, Wiederholungsrunden, Abzeichen, Tagesziele, Ergebnisse des Tagesrätsels (Zeit, Hilfen und ob du auf „Teilen“ getippt hast) und Einstellungen sowie einen Wiederherstellungscode und einen Anmeldeschlüssel (nur als Hash). Sobald du einen Spielernamen gewählt hast, sind er und dein Punktestand in der Rangliste sowie dein Ergebnis in der Tagesrangliste für andere angemeldete Spieler sichtbar; Gastkonten erscheinen dort nicht. Rechtsgrundlage ist die Bereitstellung des Spiels (Art. 6 Abs. 1 lit. b DSGVO). Die Daten werden gespeichert, bis du die Löschung verlangst. Gastkonten ohne abgeschlossenes Level oder Tagesrätsel werden nach 30 Tagen automatisch gelöscht.</p>\n");
        b.Append("<p><b>Freunde (freiwillig):</b> Du kannst andere Spieler über einen Einladungslink oder einen Freundescode als Freunde hinzufügen. Dafür speichern wir deine beiden Codes, deine Freundschaften, offene Anfragen und Blockierungen sowie, ob du über eine Einladung ins Spiel gekommen bist. Wer deinen Einladungslink öffnet, sieht deinen Spielernamen, dein Profilsymbol und deinen Freundescode. Bestätigte Freunde sehen deinen Spielernamen, dein Profilsymbol, dein Level, deine Serie und eure gemeinsamen Duellergebnisse (gefundene Wörter, Artikel, Zeit), jedoch nicht dein Wörterbuch oder deine übrigen Statistiken. Duelle werden nach 180 Tagen oder beim Entfernen des Freundes gelöscht. Du kannst Freunde jederzeit entfernen oder blockieren und deine Codes erneuern. Rechtsgrundlage ist die Bereitstellung dieser Funktion (Art. 6 Abs. 1 lit. b DSGVO). Mit deinem Spielerkonto werden auch diese Daten gelöscht.</p>\n");
        b.Append("<p><b>Lokale Speicherung im Browser:</b> Dein Browser speichert (localStorage) deinen Anmeldeschlüssel, den Wiederherstellungscode, Einstellungen wie Ton und Sprechgeschwindigkeit, noch nicht übertragene Level-Ergebnisse, einen Entwurf deines Feedbacks sowie kleine Hinweise (z. B. ob eine Ankündigung geschlossen wurde). Das ist technisch erforderlich, damit du dich nicht jedes Mal neu anmelden musst (§ 25 Abs. 2 Nr. 2 TDDDG). Es werden keine Tracking-Cookies gesetzt.</p>\n");

        b.Append("<p><b>Erinnerungen (Push-Mitteilungen, freiwillig):</b> Du kannst zwei Arten von Mitteilungen getrennt voneinander einschalten: die <i>Serien-Erinnerung</i> (höchstens eine pro Tag) und <i>Mitteilungen zu Freunden und Duellen</i> (Freundschaftsanfrage, Einladung, dein Zug, Ergebnis und Revanche; höchstens drei pro Tag, zwischen 9 und 21 Uhr deutscher Zeit). Dafür speichern wir die Mitteilungsadresse deines Browsers mit zwei Schlüsseln, deine Auswahl sowie Datum und Anzahl der letzten Mitteilungen, verknüpft mit deinem Spielerkonto. Mitteilungen zu Freunden und Duellen enthalten den Spielernamen des Freundes. Die Zustellung übernimmt verschlüsselt der Push-Dienst deines Browserherstellers (z. B. Google, Apple, Mozilla oder Microsoft, teils in den USA). Rechtsgrundlage ist deine Einwilligung (Art. 6 Abs. 1 lit. a DSGVO, § 25 Abs. 1 TDDDG). Du kannst sie jederzeit im Spiel unter <i>Einstellungen</i> für jede Art einzeln oder im Browser widerrufen; sind beide ausgeschaltet, wird die Adresse gelöscht.</p>\n");

        b.Append($"<h2>5. Spielstatistiken</h2>\n<p>Zur Verbesserung des Spiels (z. B. zu schwere Wörter erkennen) speichern wir pseudonymisierte Spielereignisse: abgeschlossene Level, Dauer, gefundene und falsch eingegebene Wörter, verwendete Tipps. Sie sind nur mit deinem Spielernamen verknüpft. Wir speichern dabei <b>keine IP-Adresse und keine Geräte-ID</b>. Die Einzelereignisse werden nach {retentionDays} Tagen automatisch gelöscht; nur zusammengefasste Tageswerte ohne Personenbezug bleiben bestehen (Art. 6 Abs. 1 lit. f DSGVO).</p>\n");

        b.Append("<h2>6. Feedback</h2>\n<p>Im Spiel kannst du uns freiwillig eine Nachricht schreiben (Fehler, Ideen, falsche Wörter). Wir speichern den Text zusammen mit deinem Spielerkonto, Datum, App-Version, Level, geöffneter Ansicht und grober Plattform (Android, iOS, Desktop), jedoch <b>keine IP-Adresse und keine Geräte-ID</b>. Zweck ist die Verbesserung des Spiels (Art. 6 Abs. 1 lit. f DSGVO). Bitte schreibe keine persönlichen Daten in die Nachricht.</p>\n");
        b.Append("<p>Zum Sortieren und Auswerten kann der Nachrichtentext <b>ohne deinen Spielernamen</b> mit dem KI-Dienst Claude (Anthropic, USA) verarbeitet werden. Nachrichten werden nach 12 Monaten automatisch gelöscht, bei Löschung deines Spielerkontos sofort.</p>\n");

        if (ads)
        {
            b.Append("<h2>7. Werbung (Google AdSense / H5 Games Ads)</h2>\n<p>Wir blenden Werbung von Google ein (Google Ireland Limited, Gordon House, Barrow Street, Dublin 4, Irland; Google LLC, USA). Dabei können Google und Werbepartner Cookies und ähnliche Technologien nutzen und Daten wie IP-Adresse, Geräte- und Browserinformationen und Interaktionen verarbeiten, um Anzeigen auszuspielen, zu messen und Missbrauch zu verhindern.</p>\n");
            b.Append("<p><b>Einwilligung:</b> Cookies und Zugriffe auf dein Endgerät für Werbung setzen wir nur nach deiner Einwilligung ein (Art. 6 Abs. 1 lit. a DSGVO, § 25 Abs. 1 TDDDG). Dafür nutzen wir ein von Google zertifiziertes Einwilligungsbanner nach dem IAB-TCF-Standard. Ohne Einwilligung werden, soweit zulässig, nur nicht personalisierte Anzeigen gezeigt. Du kannst deine Entscheidung jederzeit im Spiel unter <i>Einstellungen → Cookie-Einstellungen</i> ändern oder widerrufen; die Rechtmäßigkeit der bis dahin erfolgten Verarbeitung bleibt unberührt.</p>\n");
            b.Append("<p>Weitere Informationen: <a href=\"https://policies.google.com/technologies/partner-sites\" rel=\"noopener\" target=\"_blank\">policies.google.com/technologies/partner-sites</a> und <a href=\"https://policies.google.com/privacy\" rel=\"noopener\" target=\"_blank\">policies.google.com/privacy</a>.</p>\n");
        }
        else
        {
            b.Append("<h2>7. Werbung</h2>\n<p>Derzeit wird keine Werbung eingeblendet und es werden keine Werbe-Cookies gesetzt. Sollte sich das ändern, informieren wir hier und holen vorher deine Einwilligung ein.</p>\n");
        }

        b.Append("<h2>8. Empfänger</h2>\n<p>Empfänger deiner Daten sind nur die oben genannten Dienstleister (Hosting, Cloudflare, Anthropic für die Auswertung von Feedback, bei eingeschalteten Mitteilungen der Push-Dienst deines Browsers" + (ads ? ", Google" : "") + ") im Rahmen ihrer Aufgaben. Eine darüber hinausgehende Weitergabe findet nicht statt.</p>\n");

        b.Append($"<h2>9. Deine Rechte</h2>\n<p>Du hast das Recht auf Auskunft (Art. 15), Berichtigung (Art. 16), Löschung (Art. 17), Einschränkung der Verarbeitung (Art. 18), Datenübertragbarkeit (Art. 20) und Widerspruch gegen die Verarbeitung auf Grundlage berechtigter Interessen (Art. 21 DSGVO). Eine erteilte Einwilligung kannst du jederzeit mit Wirkung für die Zukunft widerrufen. Um deine Daten löschen oder auskunftsweise erhalten zu lassen, schreibe an {Mail(s)} und nenne deinen Spielernamen (zur Zuordnung gern auch deinen Wiederherstellungscode).</p>\n");
        b.Append("<p>Du hast außerdem das Recht, dich bei einer Datenschutz-Aufsichtsbehörde zu beschweren, z. B. bei der Behörde deines Wohnorts oder am Sitz des Verantwortlichen. Eine Liste findest du unter <a href=\"https://www.bfdi.bund.de/DE/Service/Anschriften/Laender/Laender-node.html\" rel=\"noopener\" target=\"_blank\">bfdi.bund.de</a>.</p>\n");

        b.Append("<h2>10. Änderungen</h2>\n<p>Wir passen diese Erklärung an, wenn sich das Spiel oder die Rechtslage ändert. Es gilt die jeweils hier veröffentlichte Fassung.</p>\n");
        b.Append("<p class=\"muted\">Siehe auch das <a href=\"/impressum\">Impressum</a>.</p>");
        return Shell("Datenschutzerklärung", b.ToString(), baseUrl, "/datenschutz", Complete(s));
    }
}
